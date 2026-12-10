using Avalonia.Media;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using Deslopify.App.Rendering;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App;

/// <summary>
/// View plumbing only: owns the editor control, turns findings into anchor-tracked
/// highlights, and forwards edits to the view model, which holds all application state.
/// </summary>
public partial class MainWindow : Window
{
    private static readonly TimeSpan AutoAnalyzeDelay = TimeSpan.FromMilliseconds(1500);

    private readonly FindingRenderer _renderer = new();
    private readonly DispatcherTimer _autoAnalyzeTimer;
    private readonly DispatcherTimer _chapterReviewTimer;
    private readonly DispatcherTimer _layoutSaveTimer;
    private readonly TextEditor _editor;
    private readonly ListBox _findingsList;
    private bool _syncingSelection;

    /// <summary>Guards against persisting a half-applied state while settings are loading.</summary>
    private bool _suppressSaves;

    /// <summary>Set once the user has answered for the unsaved buffer and its dismissals.</summary>
    private bool _closeConfirmed;

    public MainWindow() : this(new MainViewModel())
    {
    }

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;

        _editor = this.FindControl<TextEditor>("Editor")!;
        _findingsList = this.FindControl<ListBox>("FindingsList")!;

        _editor.TextArea.TextView.BackgroundRenderers.Add(_renderer);
        _editor.Document.TextChanged += OnDocumentTextChanged;
        _editor.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        _editor.PointerMoved += OnEditorPointerMoved;

        // Every click handler goes through Run: a handler that awaited directly would be
        // `async void`, and an exception escaping one of those is unobserved — it takes the
        // process down with the user's unsaved buffer in it. Saving to a disconnected external
        // volume is the everyday way to produce one.
        this.FindControl<Button>("ReanalyzeButton")!.Click += (_, _) => Run(AnalyzeAsync, "Analysis");
        this.FindControl<Button>("OpenButton")!.Click += (_, _) => Run(PromptAndOpenAsync, "Open");
        this.FindControl<Button>("SaveButton")!.Click += (_, _) => Persist(() => SaveDocumentAsync(), "Save");
        this.FindControl<Button>("OpenExampleButton")!.Click += (_, _) => Run(OpenExampleAsync, "Open example");
        this.FindControl<Button>("SaveAsTextButton")!.Click += (_, _) => Persist(() => SaveDocumentAsync(), "Save");
        this.FindControl<Button>("ClearRecentFilesButton")!.Click += (_, _) => ViewModel.ClearRecentFiles();
        ViewModel.RecentFiles.CollectionChanged += (_, _) => RebuildRecentFilesMenu();
        RebuildRecentFilesMenu();
        this.FindControl<Button>("LegendToggleButton")!.Click += (_, _) =>
            ViewModel.LegendCollapsed = !ViewModel.LegendCollapsed;
        this.FindControl<Button>("NextFindingButton")!.Click += (_, _) => JumpToFinding(forward: true);
        this.FindControl<Button>("PrevFindingButton")!.Click += (_, _) => JumpToFinding(forward: false);

        _editor.SizeChanged += (_, _) => FitManuscript();

        // Opens the tab only: nothing is sent until Analyze is pressed there (SPEC §9.4).
        this.FindControl<Button>("AskAiButton")!.Click += (_, _) =>
            this.FindControl<TabControl>("Inspector")!.SelectedItem = this.FindControl<TabItem>("AiSentenceTab");

        this.FindControl<Button>("ManuscriptButton")!.Click += (_, _) => _editor.Focus();
        this.FindControl<Button>("RailSettingsButton")!.Click += (_, _) => ShowSettingsTab();
        // The quick toggle names the other of light and dark. "Follow the system" stays a
        // choice in Settings, which shows whatever this picks.
        this.FindControl<Button>("ThemeToggleButton")!.Click += (_, _) =>
            ViewModel.Theme = ActualThemeVariant == ThemeVariant.Dark ? AppTheme.Light : AppTheme.Dark;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedFinding))
                UpdateFindingPosition();
        };

        _findingsList.SelectionChanged += OnFindingsListSelectionChanged;
        ViewModel.VisibleFindingsChanged += (_, _) => RebuildHighlights();

        this.FindControl<Button>("DismissButton")!.Click += (_, _) => Persist(DismissSelectedAsync, "Dismiss");
        this.FindControl<MenuItem>("DismissMenuItem")!.Click += (_, _) => Persist(DismissSelectedAsync, "Dismiss");
        this.FindControl<Button>("RestoreDismissedButton")!.Click += (_, _) => Persist(async () =>
        {
            ViewModel.RestoreAllDismissed();
            await SaveSidecarAsync();
        }, "Restore dismissals");

        ConfirmUnsavedChanges = ConfirmUnsavedChangesAsync;
        ConfirmDiscardDismissals = ConfirmDiscardDismissalsAsync;

        KeyDown += OnWindowKeyDown;
        Closing += OnWindowClosing;

        // Persist preferences whenever they change (SPEC §11).
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.AutoAnalyze)
                or nameof(MainViewModel.ShowSuppressed)
                or nameof(MainViewModel.LegendCollapsed)
                or nameof(MainViewModel.SelectedPreset))
                Persist(SaveSettingsAsync, "Saving settings");

            if (e.PropertyName == nameof(MainViewModel.Theme))
            {
                ApplyTheme();
                Persist(SaveSettingsAsync, "Saving settings");
            }
        };
        ViewModel.RecentFilesChanged += (_, _) => Persist(SaveSettingsAsync, "Saving settings");
        ViewModel.RuleTree.SelectionChanged += (_, _) => Persist(SaveSettingsAsync, "Saving settings");
        ViewModel.PresetsChanged += (_, _) => Persist(SaveSettingsAsync, "Saving settings");
        ViewModel.LlmSettings.ConfigurationChanged += (_, _) => Persist(SaveSettingsAsync, "Saving settings");
        // Provider config goes to settings.json; the key goes to the keychain, never both.
        ViewModel.LlmSettings.ApiKeyEdited += (_, edit) =>
        {
            if (!_suppressSaves)
                Persist(() => ApiKeyStore.SaveAsync(edit.Provider, edit.Key), "Saving API key");
        };

        // Filter presets (SPEC §8.4). Applying is explicit rather than on selection change,
        // so browsing the list cannot silently wipe a hand-tuned filter.
        this.FindControl<Button>("ApplyPresetButton")!.Click += (_, _) =>
        {
            if (ViewModel.SelectedPreset is { } preset)
                ViewModel.ApplyPreset(preset);
        };
        this.FindControl<Button>("SavePresetButton")!.Click += (_, _) =>
            ViewModel.SaveCurrentFilterAsPreset(ViewModel.NewPresetName);
        this.FindControl<Button>("DeletePresetButton")!.Click += (_, _) =>
        {
            if (ViewModel.SelectedPreset is { } preset)
                ViewModel.DeletePreset(preset);
        };

        this.FindControl<Button>("TestConnectionButton")!.Click += (_, _) =>
            Run(() => ViewModel.LlmSettings.TestConnectionAsync(), "Test connection");

        // The only trigger for an LLM call about a finding (SPEC §9.1).
        this.FindControl<Button>("AnalyzeWithAiButton")!.Click += (_, _) =>
            Run(() => ViewModel.AiAnalysis.AnalyzeAsync(), "AI analysis");
        this.FindControl<Button>("CancelAiButton")!.Click += (_, _) => ViewModel.AiAnalysis.Cancel();
        AddHandler(Button.ClickEvent, OnAnyButtonClick, handledEventsToo: false);
        ViewModel.AiAnalysis.RewriteRequested += (_, rewrite) => ApplyRewrite(rewrite);

        this.FindControl<Button>("BatchReviewButton")!.Click += (_, _) => Run(RunBatchReviewAsync, "AI sweep");
        this.FindControl<Button>("CancelBatchButton")!.Click += (_, _) => ViewModel.BatchReview.Cancel();

        // Chapter-level discourse review (SPEC §9.5). The button is the only trigger, and a
        // remote provider additionally has to get past the confirmation below.
        this.FindControl<Button>("ChapterReviewButton")!.Click += (_, _) =>
            Run(() => ViewModel.DiscourseReview.RunAsync(), "Chapter review");
        this.FindControl<Button>("CancelChapterReviewButton")!.Click += (_, _) =>
            ViewModel.DiscourseReview.Cancel();
        ViewModel.DiscourseReview.ConfirmRemoteSend = ConfirmRemoteChapterSendAsync;
        ViewModel.DiscourseReview.AnnotationsChanged += (_, _) => Persist(SaveSidecarAsync, "Saving annotations");

        // A chapter against a local model is minutes of work, so the elapsed readout is the
        // only sign the app is still alive. It ticks only while a review is in flight.
        _chapterReviewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _chapterReviewTimer.Tick += (_, _) => ViewModel.DiscourseReview.Tick();
        ViewModel.DiscourseReview.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(DiscourseReviewViewModel.IsRunning))
                return;
            if (ViewModel.DiscourseReview.IsRunning)
                _chapterReviewTimer.Start();
            else
                _chapterReviewTimer.Stop();
        };

        var batchResults = this.FindControl<ListBox>("BatchResultsList")!;
        batchResults.SelectionChanged += (_, _) =>
        {
            if (batchResults.SelectedItem is BatchReviewItem item)
                JumpToFinding(item.Finding);
        };

        // Window geometry (SPEC §11). Debounced: a drag or a resize raises these continuously.
        _layoutSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _layoutSaveTimer.Tick += (_, _) =>
        {
            _layoutSaveTimer.Stop();
            CaptureWindowLayout();
            Persist(SaveSettingsAsync, "Saving window layout");
        };
        Resized += (_, _) => OnLayoutChanged();
        PositionChanged += (_, _) => OnLayoutChanged();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty)
                OnLayoutChanged();
        };

        _autoAnalyzeTimer = new DispatcherTimer { Interval = AutoAnalyzeDelay };
        _autoAnalyzeTimer.Tick += (_, _) =>
        {
            _autoAnalyzeTimer.Stop();
            Run(AnalyzeAsync, "Analysis");
        };
    }

    /// <summary>
    /// Runs an event handler's work with somewhere for a failure to go.
    ///
    /// Avalonia's Click handlers are void, so awaiting inside one makes it `async void`: the
    /// task has no owner, and any exception is rethrown on the thread pool as an unhandled
    /// exception that ends the process. Every one of these paths touches the disk or the
    /// network — a save to a volume that has been unplugged, a settings write to a full disk —
    /// so this is the difference between an error in the status bar and the editor vanishing
    /// with the buffer inside it.
    /// </summary>
    private async void Run(Func<Task> action, string what) => await Guarded(action, what);

    /// <summary>
    /// The same containment as <see cref="Run"/>, but as an awaitable that never faults —
    /// which is what lets a caller wait for the work without having to handle its failure.
    /// </summary>
    private async Task Guarded(Func<Task> action, string what)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Report(what, ex);
        }
    }

    // ---- Pending persistence (SPEC §11) ----

    private readonly Lock _writesGate = new();
    private readonly List<Task> _pendingWrites = [];

    /// <summary>
    /// Starts a persistence write and remembers it until it finishes.
    ///
    /// Preference saves are triggered by property changes and were pure fire-and-forget:
    /// change a provider setting and quit in the same second and the write was still in
    /// flight when the process ended, so the change was simply lost. The tests did not catch
    /// it because they slept for 300-400ms first — a sleep that makes a race pass is hiding
    /// the race, not testing it, and those sleeps are gone.
    /// </summary>
    private void Persist(Func<Task> write, string what)
    {
        var task = Guarded(write, what);
        if (task.IsCompleted)
            return;

        lock (_writesGate)
            _pendingWrites.Add(task);

        _ = task.ContinueWith(
            finished =>
            {
                lock (_writesGate)
                    _pendingWrites.Remove(finished);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private bool HasPendingWrites
    {
        get
        {
            lock (_writesGate)
                return _pendingWrites.Count > 0;
        }
    }

    /// <summary>
    /// Waits for every outstanding preference write. Loops because finishing one can start
    /// another, and terminates because nothing new is triggered once the window is closing.
    /// </summary>
    internal async Task FlushPendingWritesAsync()
    {
        while (true)
        {
            Task[] outstanding;
            lock (_writesGate)
                outstanding = [.. _pendingWrites];

            if (outstanding.Length == 0)
                return;

            // Guarded() never faults, so this cannot throw; failures already reached the
            // status bar on their way through.
            await Task.WhenAll(outstanding);
        }
    }

    /// <summary>
    /// Says what failed and why, in the status bar. Deliberately includes the exception's own
    /// message: "Save failed" alone cannot be acted on, whereas naming a missing volume or a
    /// permission tells the writer exactly what to fix before they try again.
    /// </summary>
    private void Report(string what, Exception ex) =>
        ViewModel.StatusText = $"⚠ {what} failed — {ex.Message}";

    // ---- Theme (SPEC §8.3) ----

    /// <summary>
    /// Switches the theme live, and rebuilds everything that had already resolved a colour
    /// out of <see cref="CategoryPalette"/>.
    ///
    /// That second half is the part it would be easy to leave out and hard to notice.
    /// Highlight brushes and pens are captured into <see cref="FindingRange"/> when the
    /// highlight layer is built, so they survive a variant change and go on painting the old
    /// theme's hues over the new theme's background. The swatches are worse, because they read
    /// as a KEY to those colours: a legend still showing light-theme tints beside dark-theme
    /// highlights is actively misleading about which category is which.
    /// </summary>
    internal void ApplyTheme()
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = ViewModel.Theme switch
            {
                AppTheme.Light => ThemeVariant.Light,
                AppTheme.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }

        RefreshThemedVisuals();
    }

    private void RefreshThemedVisuals()
    {
        // Re-resolves every cached brush and pen against the variant now in force.
        RebuildHighlights();

        // Swatches paint straight from the palette, so they only need telling to paint again.
        foreach (var swatch in this.GetVisualDescendants().OfType<CategorySwatch>())
            swatch.InvalidateVisual();
        foreach (var bar in this.GetVisualDescendants().OfType<CategoryBar>())
            bar.InvalidateVisual();
        foreach (var wash in this.GetVisualDescendants().OfType<CategoryWash>())
            wash.InvalidateVisual();
    }

    // ---- Window layout (SPEC §11) ----

    /// <summary>The inspector column, whose width is where the splitter ended up.</summary>
    private ColumnDefinition InspectorColumn =>
        this.FindControl<Grid>("EditorGrid")!.ColumnDefinitions[2];

    /// <summary>
    /// Puts the window back where it was, unless where it was no longer exists.
    ///
    /// The saved position is validated against the screens ACTUALLY attached
    /// (<see cref="WindowPlacement"/>). Restoring it blindly is how a laptop undocked since
    /// the last session opens its window at x=2400 on a monitor that is not there — no window,
    /// no error, and from the user's side no way to tell that from the app failing to launch.
    /// </summary>
    internal void ApplyWindowLayout()
    {
        if (ViewModel.WindowLayout is not { } layout)
            return;

        if (layout.InspectorWidth > 100)
            InspectorColumn.Width = new GridLength(layout.InspectorWidth, GridUnitType.Pixel);

        if (layout.Width <= 0 || layout.Height <= 0)
            return;

        var wanted = new PixelRect(layout.X, layout.Y, layout.Width, layout.Height);
        var available = Screens?.All.Select(s => s.WorkingArea).ToArray() ?? [];

        if (WindowPlacement.Validate(wanted, available) is { } usable)
        {
            Position = usable.Position;
            Width = usable.Width;
            Height = usable.Height;
        }
        else
        {
            // Size is still worth keeping — it is the position that has become meaningless.
            Width = layout.Width;
            Height = layout.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            if (available.Length > 0)
                Position = WindowPlacement.CenterOn(new PixelSize(layout.Width, layout.Height), available[0]).Position;
        }

        // Applied last: maximising first would have the restore size overwrite it.
        if (layout.Maximized)
            WindowState = WindowState.Maximized;
    }

    /// <summary>
    /// Reads the current geometry back. Position and size are taken from the RESTORE bounds
    /// when maximised, because the maximised rectangle is the screen's, not the window's, and
    /// storing it would make un-maximising land on a window the size of the display.
    /// </summary>
    private void CaptureWindowLayout()
    {
        var maximized = WindowState == WindowState.Maximized;
        var previous = ViewModel.WindowLayout;

        // While maximised (or minimised) the live bounds say nothing about where the window
        // wants to be, so the last known good values are kept.
        var useLive = WindowState == WindowState.Normal;

        ViewModel.WindowLayout = new WindowLayout
        {
            X = useLive ? Position.X : previous?.X ?? 0,
            Y = useLive ? Position.Y : previous?.Y ?? 0,
            Width = useLive ? (int)Width : previous?.Width ?? (int)Width,
            Height = useLive ? (int)Height : previous?.Height ?? (int)Height,
            Maximized = maximized,
            InspectorWidth = InspectorColumn.ActualWidth > 0
                ? InspectorColumn.ActualWidth
                : previous?.InspectorWidth ?? 0,
        };
    }

    /// <summary>
    /// Records the geometry and queues a save. Debounced by the caller's timer: a window drag
    /// raises hundreds of these, and writing settings.json on every frame of one would be a
    /// good way to corrupt it and a certain way to make dragging stutter.
    /// </summary>
    private void OnLayoutChanged()
    {
        if (_suppressSaves)
            return;

        _layoutSaveTimer.Stop();
        _layoutSaveTimer.Start();
    }

    /// <summary>
    /// Takes the geometry one last time as the window closes, turning a debounce that has not
    /// fired yet into a tracked write the close can wait on.
    /// </summary>
    internal void CaptureLayoutForShutdown()
    {
        if (_suppressSaves)
            return;

        var pending = _layoutSaveTimer.IsEnabled;
        _layoutSaveTimer.Stop();

        var before = ViewModel.WindowLayout;
        CaptureWindowLayout();

        if (pending || !SameLayout(before, ViewModel.WindowLayout))
            Persist(SaveSettingsAsync, "Saving window layout");
    }

    private static bool SameLayout(WindowLayout? a, WindowLayout? b) =>
        a is null
            ? b is null
            : b is not null
              && a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height
              && a.Maximized == b.Maximized
              && Math.Abs(a.InspectorWidth - b.InspectorWidth) < 0.5;

    public MainViewModel ViewModel { get; }

    internal FindingRenderer Renderer => _renderer;

    /// <summary>Sets document text and runs a full analysis — the entry point tests drive.</summary>
    public async Task SetTextAndAnalyzeAsync(string text)
    {
        _editor.Document.Text = text;
        await AnalyzeAsync();
    }

    /// <summary>
    /// Re-analyzes the text already in the editor, exactly as the Re-analyze button does.
    /// Unlike <see cref="SetTextAndAnalyzeAsync"/> this leaves the document (and therefore
    /// the caret and the current selection) alone.
    /// </summary>
    internal Task ReanalyzeAsync() => AnalyzeAsync();

    /// <summary>Moves the caret into a finding, as a click would. Exposed for tests.</summary>
    internal void PlaceCaretAt(int offset)
    {
        _editor.CaretOffset = offset;
        SelectFindingAt(offset);
    }

    /// <summary>
    /// Loads saved preferences and the stored API key. Saves are suppressed throughout:
    /// applying settings raises PropertyChanged, and a handler that wrote back mid-load
    /// would persist a half-applied state — which silently reset the provider config to
    /// defaults on every launch.
    /// </summary>
    public async Task LoadSettingsAsync()
    {
        var settings = await SettingsStore.LoadAsync();
        var apiKeys = await ApiKeyStore.LoadAllAsync(
            LlmSettingsViewModel.KeyedProviders,
            LlmSettingsViewModel.KeyedProviders.Contains(settings.LlmProvider) ? settings.LlmProvider : null);

        _suppressSaves = true;
        try
        {
            ViewModel.ApplySettings(settings, apiKeys);

            // Both are view concerns applied from inside the suppression window, so restoring
            // them cannot trigger a save that writes back what was just read.
            ApplyTheme();
            ApplyWindowLayout();
        }
        finally
        {
            _suppressSaves = false;
        }

        if (settings.Unreadable)
        {
            ViewModel.StatusText = "⚠ Settings could not be read, so defaults are in use. "
                                   + "The old file is kept as settings.json.unreadable once anything is saved.";
        }
    }

    /// <summary>Batch review of the selected finding's rule. User-initiated, like every LLM call.</summary>
    internal async Task RunBatchReviewAsync()
    {
        if (ViewModel.SelectedFinding is not { } selected
            || !ViewModel.RulesById.TryGetValue(selected.RuleId, out var rule))
            return;

        await ViewModel.BatchReview.RunAsync(
            ViewModel.DocumentToken, rule, ViewModel.FindingsForSelectedRule, ViewModel.AnalyzedText);
    }

    /// <summary>Moves the caret to a specific finding via its live anchor.</summary>
    private void JumpToFinding(Core.Models.Finding finding)
    {
        var range = _renderer.Ranges.FirstOrDefault(r => r.Finding == finding);
        if (range is not { IsValid: true })
            return;
        _editor.CaretOffset = range.Start.Offset;
        _editor.TextArea.Caret.BringCaretToView();
        SelectFindingAt(range.Start.Offset);
    }

    internal async Task DismissSelectedAsync()
    {
        ViewModel.DismissSelected();
        await SaveSidecarAsync();
    }

    /// <summary>
    /// Writes the sidecar (SPEC §10). Dismissals and discourse annotations go together: they
    /// share one file, and saving one without the other would delete the other.
    ///
    /// Both collections are COPIED before anything is awaited. They are the view model's live
    /// sets, and the write now queues on a per-path semaphore, so a queued save read them
    /// whenever it eventually ran — by which time opening another document had put
    /// ResetForNewDocument through them and left them empty. The save then wrote the previous
    /// document's sidecar as "nothing to save", which deletes it: an entire dismissal pass
    /// gone, with the correct file path and the wrong document's state.
    ///
    /// This is NOT the stale-document hazard and a DocumentToken would not catch it. The
    /// token asks "is this still the right document?"; here it is, and the answer does not
    /// help, because what changed is the CONTENT of a mutable object captured before an await.
    /// The rule for that is different, and it is the general one: snapshot it, do not re-check
    /// it. A re-check only tells you the value moved; a snapshot means it could not.
    /// </summary>
    private Task SaveSidecarAsync()
    {
        if (ViewModel.FilePath is not { } path)
            return Task.CompletedTask;

        return DismissalStore.SaveAsync(
            path,
            [.. ViewModel.Dismissals],
            [.. ViewModel.DiscourseReview.Annotations]);
    }

    /// <summary>
    /// Persists preferences. Failures are no longer swallowed here: they reach the caller's
    /// <see cref="Run"/> and the status bar. A settings file that quietly stopped being
    /// written looks exactly like one that is being written, right up to the next launch.
    /// </summary>
    private Task SaveSettingsAsync() => _suppressSaves
        ? Task.CompletedTask
        : SettingsStore.SaveAsync(ViewModel.CaptureSettings());

    private async Task PromptAndOpenAsync()
    {
        // Asked BEFORE the picker, not after a file has been chosen: a writer who realises
        // they have unsaved work should not have to pick a document first to find that out.
        if (!await CanReplaceBufferAsync("Opening another document"))
            return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open document",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Manuscripts") { Patterns = ["*.txt", "*.md", "*.markdown", "*.docx"] },
                new FilePickerFileType("Word document") { Patterns = ["*.docx"] },
                FilePickerFileTypes.All,
            ],
        });

        var file = files.FirstOrDefault();
        if (file?.TryGetLocalPath() is not { } path)
            return;

        await LoadDocumentAsync(path);
    }

    /// <summary>
    /// Loads the bundled sample (SPEC §8.6) — the first-run answer to an empty window. It is
    /// an ordinary unsaved buffer once loaded: editable, analyzable, and saved wherever the
    /// user chooses if they want to keep their changes.
    /// </summary>
    public async Task OpenExampleAsync()
    {
        // The sample replaces the buffer like any other document, and on a first run the
        // buffer is quite likely to hold prose the user pasted in to try the tool out.
        if (!await CanReplaceBufferAsync("Opening the example"))
            return;

        ViewModel.SetExampleDocument();
        var token = ViewModel.DocumentToken;

        InstallDocumentText(ExampleDocument.Text);

        await AnalyzeAsync();
        if (!token.IsCurrent)
            return;

        ViewModel.StatusText =
            $"{ViewModel.StatusText} · sample chapter — edit it freely, or open your own file";
    }

    /// <summary>
    /// Opens a document by path, asking first if that would discard unsaved work.
    ///
    /// This is the guarded entry point, and it is the public one on purpose. The picker path
    /// above asks earlier — before showing a file chooser, which is the better moment — and so
    /// goes straight to <see cref="LoadDocumentAsync"/>. Anything else that learns how to open
    /// a document later (a dropped file, a recent-files menu) will reach for the public method
    /// and inherit the guard rather than having to remember it.
    /// </summary>
    public async Task OpenDocumentAsync(string path)
    {
        if (!await CanReplaceBufferAsync("Opening another document"))
            return;

        await LoadDocumentAsync(path);
    }

    /// <summary>
    /// Opens an entry from the recent-files menu (SPEC §11).
    ///
    /// Goes through <see cref="OpenDocumentAsync"/> — the GUARDED entry point — and never
    /// through <see cref="LoadDocumentAsync"/>. This is the exact call site CLAUDE.md
    /// anticipated when it said a future recent-files entry would reach for the public method
    /// and inherit the guard: a menu that opened documents directly would walk around the
    /// unsaved-work dialog and reopen the manuscript-loss bug, from a control that exists to
    /// be clicked without thinking.
    /// </summary>
    internal async Task OpenRecentAsync(RecentFile entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        // Checked before the guard, so a writer with unsaved work is not asked to make a
        // decision about replacing it with a file that is not there.
        if (!File.Exists(entry.Path))
        {
            ViewModel.StatusText =
                $"⚠ {entry.FileName} is no longer at {entry.Path} — removed from recent files.";
            ViewModel.ForgetRecentFile(entry.Path);
            return;
        }

        await OpenDocumentAsync(entry.Path);
    }

    /// <summary>
    /// Rebuilds the Recent menu from the view model's list.
    ///
    /// Built in code rather than bound in XAML because every entry has to run through
    /// <see cref="OpenRecentAsync"/>, and a hand-written handler makes that visible at the
    /// point where it matters. A binding that reached the unguarded loader instead would look
    /// identical in the markup.
    /// </summary>
    private void RebuildRecentFilesMenu()
    {
        var flyout = new MenuFlyout();

        foreach (var entry in ViewModel.RecentFiles)
        {
            var captured = entry;
            var item = new MenuItem { Header = captured.Label };
            ToolTip.SetTip(item, captured.Hint);
            item.Click += (_, _) => Run(() => OpenRecentAsync(captured), "Open recent");
            flyout.Items.Add(item);
        }

        if (ViewModel.RecentFiles.Count > 0)
        {
            flyout.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear recent files" };
            clear.Click += (_, _) => ViewModel.ClearRecentFiles();
            flyout.Items.Add(clear);
        }

        this.FindControl<Button>("RecentButton")!.Flyout = flyout;
    }

    /// <summary>Replaces the buffer. The mechanism only — the gate is on the callers above.</summary>
    private async Task LoadDocumentAsync(string path)
    {
        if (Path.GetExtension(path).Equals(".docx", StringComparison.OrdinalIgnoreCase))
        {
            await ImportDocxAsync(path);
            return;
        }

        string text;
        DocumentEncoding encoding;
        try
        {
            (text, encoding) = await DocumentFile.ReadAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or NotSupportedException or ArgumentException)
        {
            // Reported by name and the buffer left alone. Replacing a document the user is
            // working on with an empty one because a read failed is the worse outcome.
            ViewModel.StatusText = $"⚠ Could not open {Path.GetFileName(path)} — {ex.Message}";
            return;
        }

        ViewModel.SetOpenFile(path, encoding);
        ViewModel.RememberRecentFile(path);

        // Taken AFTER SetOpenFile has begun the session, so it identifies the document being
        // loaded here. Everything below runs after an await and must belong to it.
        var token = ViewModel.DocumentToken;

        InstallDocumentText(text);

        // The sidecar is read BEFORE the analysis, and that ordering is the fix rather than a
        // preference. Loading it afterwards left a window in which the findings were already
        // on screen and dismissable while the sidecar was still coming off disk; a dismissal
        // made in that window was then overwritten by LoadDismissals with the older state from
        // the file. The document token does not help — it is the same document, and the writer
        // is right about it. Reconciling the two sets would work and would need a revision
        // counter and a merge rule; sequencing needs neither, because there is nothing to
        // dismiss until the analysis has produced something.
        var sidecar = await DismissalStore.LoadDocumentAsync(path);

        // Reading a sidecar is disk IO, and a writer can open a different file while it
        // happens. Applying it then would hide findings in the OTHER document under keys from
        // this one, and write them into that document's sidecar on its first save.
        if (!token.IsCurrent)
            return;

        // Safe before the analysis: dismissals are matched to findings by key when the
        // findings appear, so loading the set first simply means the first filter pass already
        // knows about them.
        ViewModel.LoadDismissals(sidecar.Dismissed);
        ViewModel.DiscourseReview.LoadAnnotations(sidecar.DiscourseKept);

        await AnalyzeAsync();
        if (!token.IsCurrent)
            return;

        // UTF-8 without a BOM is the norm and needs no announcement; anything else is stated,
        // because the writer is entitled to know their manuscript is being written back the
        // way it arrived rather than converted.
        if (encoding.IsNoteworthy)
            ViewModel.StatusText = $"{ViewModel.StatusText} · {encoding.Name} — saved back as {encoding.Name}";

        if (sidecar.Unreadable)
        {
            ViewModel.StatusText =
                $"{ViewModel.StatusText} · ⚠ its dismissals file could not be read and has not been changed";
        }
    }

    /// <summary>
    /// Puts a document's text in the buffer and records it as the saved baseline in the same
    /// breath.
    ///
    /// The two belong together. Setting the text raises TextChanged, which marks the buffer
    /// dirty against a baseline that is still empty; marking it clean only after the analysis
    /// meant a freshly opened, untouched file read as "edited" for as long as the analysis
    /// took, and closing or opening another document in that time raised an unsaved-work
    /// dialog about changes nobody had made.
    ///
    /// That is worse than the cosmetic bug it looks like. This app deliberately refuses a
    /// "don't ask again" on remote sends (SPEC §9.5) on the grounds that a question asked too
    /// often stops being read — and a dialog that fires on ordinary opens is precisely how
    /// that habit gets trained, against the one dialog now standing between a writer and a
    /// discarded manuscript.
    /// </summary>
    private void InstallDocumentText(string text)
    {
        _editor.Document.Text = text;
        ViewModel.MarkClean(text);
    }

    /// <summary>
    /// Imports a .docx as text (SPEC §10). Read-only: no sidecar is loaded because there is
    /// no save path yet, and none is written until the writer saves as .txt/.md.
    /// </summary>
    private async Task ImportDocxAsync(string path)
    {
        DocxDocument imported;
        try
        {
            imported = await DocxTextExtractor.ExtractAsync(path);
        }
        catch (Exception ex) when (ex is DocxFormatException or IOException or UnauthorizedAccessException)
        {
            // A file we cannot read is reported by name, never silently opened empty.
            ViewModel.StatusText = $"⚠ Could not import {Path.GetFileName(path)} — {ex.Message}";
            return;
        }

        ViewModel.SetImportedFile(path);
        ViewModel.RememberRecentFile(path);
        var token = ViewModel.DocumentToken;

        InstallDocumentText(imported.Text);

        await AnalyzeAsync();
        if (!token.IsCurrent)
            return;

        ViewModel.ReportImport(path, imported.ParagraphCount);
    }

    /// <summary>
    /// Writes the buffer, prompting for a location when there is not one yet. Returns true
    /// only when bytes actually reached the disk — the callers that offer "Save" as a way out
    /// of losing work depend on that distinction, and so does the dirty flag.
    /// </summary>
    internal async Task<bool> SaveDocumentAsync()
    {
        var path = ViewModel.FilePath;
        var chosenPath = false;

        if (path is null)
        {
            // An imported .docx saves as text beside the original, under its own name —
            // the .docx itself is never written back to (SPEC §10).
            var imported = ViewModel.ImportedFromPath;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save document",
                DefaultExtension = "txt",
                SuggestedFileName = imported is null
                    ? ViewModel.DocumentTitle
                    : Path.GetFileNameWithoutExtension(imported),
                SuggestedStartLocation = imported is null
                    ? null
                    : await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(imported)!),
                FileTypeChoices =
                [
                    new FilePickerFileType("Plain text") { Patterns = ["*.txt"] },
                    new FilePickerFileType("Markdown") { Patterns = ["*.md"] },
                ],
            });
            if (file?.TryGetLocalPath() is not { } chosen)
                return false;
            path = chosen;
            chosenPath = true;
        }

        // The write comes FIRST. SetOpenFile used to run before it, so a write that failed —
        // an external volume unplugged mid-save is the ordinary way for that to happen — left
        // the window believing the buffer belonged to a file it had never managed to create.
        // The next Save then wrote silently to that same unreachable path instead of prompting.
        var text = _editor.Document.Text;
        var token = ViewModel.DocumentToken;
        try
        {
            await DocumentFile.WriteAsync(path, text, ViewModel.FileEncoding);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or NotSupportedException or ArgumentException)
        {
            ViewModel.StatusText = $"⚠ Could not save {Path.GetFileName(path)} — {ex.Message}. "
                                   + "Your work is still in the editor.";
            return false;
        }

        // The bytes are on disk either way, so this save succeeded. But if another document
        // took the buffer while the write was in flight, none of the bookkeeping below is
        // about the document that is open now — naming it after this path, or writing this
        // document's dismissals into its sidecar, would corrupt the wrong file.
        if (!token.IsCurrent)
        {
            ViewModel.StatusText = $"Saved {Path.GetFileName(path)} before the document changed.";
            return true;
        }

        // Only now is this document that file.
        if (chosenPath)
            ViewModel.SetOpenFileAfterSave(path);

        ViewModel.MarkClean(text);
        ViewModel.StatusText = $"Saved {Path.GetFileName(path)}";

        // The prose is on disk, so this save SUCCEEDED whatever happens next. A sidecar that
        // cannot be written costs the dismissals, not the manuscript, and reporting it as a
        // failed save would send the caller down the "your work is not safe" path when it is.
        try
        {
            await SaveSidecarAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ViewModel.StatusText = $"Saved {Path.GetFileName(path)} — but its dismissals could "
                                   + $"not be written beside it: {ex.Message}";
        }

        return true;
    }

    private void OnDocumentTextChanged(object? sender, EventArgs e)
    {
        ViewModel.NotifyTextChanged(_editor.Document.Text);

        if (ViewModel.AutoAnalyze)
        {
            _autoAnalyzeTimer.Stop();
            _autoAnalyzeTimer.Start();
        }
    }

    /// <summary>
    /// Applies a suggested rewrite as an ordinary document edit — undoable with Cmd+Z, and
    /// never a network call (SPEC §9.1). Suggestions rewrite whole sentences, so every sentence
    /// the finding touches is replaced, located in the CURRENT text through the live anchors:
    /// Finding.Start is stale the moment the user types.
    /// </summary>
    internal void ApplyRewrite(string rewrite)
    {
        if (string.IsNullOrWhiteSpace(rewrite) || ViewModel.SelectedFinding is not { } finding)
            return;

        var range = _renderer.Ranges.FirstOrDefault(r => r.Finding == finding);
        if (range is not { IsValid: true })
            return;

        var (start, length) = RewriteTarget.Locate(
            _editor.Document.Text, range.Start.Offset, range.End.Offset);

        _editor.Document.Replace(start, length, rewrite.Trim());
        ViewModel.NotifyTextChanged(_editor.Document.Text);
    }

    /// <summary>Buttons inside data templates (rewrites, observation marks) are caught here.</summary>
    private void OnAnyButtonClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button button)
            return;

        if (button is { DataContext: string rewrite } && button.Classes.Contains("apply-rewrite"))
        {
            ViewModel.AiAnalysis.RequestRewrite(rewrite);
        }
        else if (button is { DataContext: DiscourseObservationViewModel observation }
                 && button.Classes.Contains("keep-observation"))
        {
            ViewModel.DiscourseReview.ToggleKeep(observation);
        }
        else if (button is { DataContext: CategoryLegendItemViewModel category }
                 && button.Classes.Contains("legend-entry"))
        {
            // Writes through the rule tree, so the Settings checkboxes move with it (§8.6).
            ViewModel.ToggleCategory(category);
        }
        else if (button.Classes.Contains("open-settings"))
        {
            // The AI tabs' empty states point here (SPEC §8.5). A button of its own rather
            // than repurposing the feature's action button, which means one thing only.
            ShowSettingsTab();
        }
    }

    private void ShowSettingsTab()
    {
        if (this.FindControl<TabItem>("SettingsTab") is { } settings)
            this.FindControl<TabControl>("Inspector")!.SelectedItem = settings;
    }

    /// <summary>
    /// The confirmation a REMOTE chapter review must pass, every time. This is the only
    /// action in the app that transmits a whole unpublished manuscript to a third party and
    /// it cannot be undone, so it names the provider and the size in the question itself.
    /// Asked afresh on each run deliberately: these runs are slow and paid, so the friction
    /// is negligible, while a remembered answer would buy nothing but click-through blindness.
    /// </summary>
    private async Task<bool> ConfirmRemoteChapterSendAsync(DiscourseSendSummary summary)
    {
        var confirmed = false;

        var yes = new Button { Content = $"Send to {summary.ProviderName}", IsDefault = false };
        var no = new Button { Content = "Cancel", IsDefault = true, IsCancel = true };

        var dialog = new Window
        {
            Title = "Send the whole chapter?",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(18),
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"This sends the entire document — {summary.WordCount:N0} words, "
                               + $"{summary.CharacterCount:N0} characters — to {summary.ProviderName} "
                               + $"({summary.Model}), a remote service.",
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    },
                    new TextBlock
                    {
                        Text = "Not a paragraph and not a selection: the whole chapter as it stands "
                               + "in the editor. Once it is sent it cannot be recalled.",
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                        FontSize = 12,
                        Opacity = 0.75,
                    },
                    new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { no, yes },
                    },
                },
            },
        };

        yes.Click += (_, _) => { confirmed = true; dialog.Close(); };
        no.Click += (_, _) => dialog.Close();

        await dialog.ShowDialog(this);
        return confirmed;
    }

    /// <summary>
    /// The one gate in front of every path that replaces what is in the editor — closing the
    /// window, opening another file, importing a .docx, loading the example.
    ///
    /// It is a single method rather than a check at each site because the sites are what keep
    /// being added: the app shipped a careful, well-tested warning about losing DISMISSALS
    /// while the prose those dismissals were about could be discarded by any of four actions
    /// without a word. Annotations were guarded and the manuscript was not.
    ///
    /// Returns false to abandon whatever the caller was about to do.
    /// </summary>
    internal async Task<bool> CanReplaceBufferAsync(string action)
    {
        if (ViewModel.IsDirty)
        {
            switch (await ConfirmUnsavedChanges(action))
            {
                case UnsavedChoice.Cancel:
                    return false;
                case UnsavedChoice.Save when !await SaveDocumentAsync():
                    // The save failed, or the writer backed out of the location picker.
                    // Either way the work is not on disk, so nothing may replace it.
                    return false;
            }
        }

        // Prose is safe or knowingly discarded; dismissals may still be about to go, and for a
        // pathless buffer they cannot be saved at all (SPEC §8.6).
        return !ViewModel.HasUnsavedDismissals || await ConfirmDiscardDismissals(action);
    }

    internal enum UnsavedChoice
    {
        Save,
        Discard,
        Cancel,
    }

    /// <summary>
    /// The two questions the gate above can ask, as replaceable functions.
    ///
    /// They are seams for the same reason <see cref="DiscourseReviewViewModel.ConfirmRemoteSend"/>
    /// is one: a modal dialog cannot be answered by a headless test, so leaving them as direct
    /// calls would mean the close and switch-document paths stayed exactly as untested as they
    /// were when they lost a manuscript. Tests substitute an answer; the app supplies dialogs.
    /// </summary>
    internal Func<string, Task<UnsavedChoice>> ConfirmUnsavedChanges { get; set; }

    internal Func<string, Task<bool>> ConfirmDiscardDismissals { get; set; }

    /// <summary>
    /// Offers the way out as well as the warning. A two-button "lose it or don't" dialog makes
    /// the writer cancel, find Save themselves, and come back — this one saves for them, which
    /// is the answer they wanted in nearly every case.
    /// </summary>
    private async Task<UnsavedChoice> ConfirmUnsavedChangesAsync(string action)
    {
        var choice = UnsavedChoice.Cancel;

        var save = new Button { Content = ViewModel.FilePath is null ? "Save as…" : "Save" };
        var discard = new Button { Content = "Discard changes" };
        // Cancel is the default and the Escape key: of the three, it is the only one that
        // cannot lose anything.
        var cancel = new Button { Content = "Cancel", IsDefault = true, IsCancel = true };

        var dialog = new Window
        {
            Title = "Unsaved changes",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(18),
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = ViewModel.UnsavedChangesPrompt,
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    },
                    new TextBlock
                    {
                        Text = $"{action} replaces what is in the editor. Discarded text cannot be "
                               + "recovered — this app keeps no backup copy of an unsaved buffer.",
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                        FontSize = 12,
                        Opacity = 0.75,
                    },
                    new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { discard, cancel, save },
                    },
                },
            },
        };

        save.Click += (_, _) => { choice = UnsavedChoice.Save; dialog.Close(); };
        discard.Click += (_, _) => { choice = UnsavedChoice.Discard; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();

        await dialog.ShowDialog(this);
        return choice;
    }

    /// <summary>
    /// The banner (SPEC §8.6) says dismissals are not being saved; this is the moment they
    /// would actually be lost, so it asks. Both exist on purpose: the banner is there for the
    /// twenty minutes of work, this is there for the second that ends it.
    /// </summary>
    /// <summary>
    /// TEST TEARDOWN ONLY. Closes the window without asking and without writing anything,
    /// and stops every timer so nothing it armed can fire later.
    ///
    /// Headless tests share one UI thread, so a window a test left open went on living into
    /// the tests after it, and its debounced layout save could land in the middle of one of
    /// them — overwriting the settings file that test had just prepared. Closing alone does
    /// not stop a <see cref="DispatcherTimer"/>; that is why this exists rather than Close().
    /// </summary>
    internal void CloseForTestTeardown()
    {
        _suppressSaves = true;
        _layoutSaveTimer.Stop();
        _autoAnalyzeTimer.Stop();
        _chapterReviewTimer.Stop();
        _closeConfirmed = true;
        Close();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        // Before the fast-path check, so a geometry change still sitting in the debounce timer
        // becomes a pending write and is waited for below. Resizing a window and immediately
        // closing it is the ordinary way to lose that change.
        if (!_closeConfirmed)
            CaptureLayoutForShutdown();

        // Nothing at risk and nothing still being written: close straight through rather than
        // cancelling and re-closing, which would re-enter this handler from inside itself.
        if (_closeConfirmed
            || !(ViewModel.IsDirty || ViewModel.HasUnsavedDismissals || HasPendingWrites))
            return;

        // Cancel first and re-close later. The dialog is asynchronous and the close decision
        // has to be made now, so the only correct answer at this point is "not yet".
        e.Cancel = true;
        Run(async () =>
        {
            if (!await CanReplaceBufferAsync("Closing the window"))
                return;

            // Preferences and the API key are written asynchronously, so quitting a second
            // after changing a provider setting used to end the process with that write still
            // in flight. Waiting is the whole fix — the writes themselves were already correct.
            await FlushPendingWritesAsync();

            _closeConfirmed = true;
            Close();
        }, "Close");
    }

    private async Task<bool> ConfirmDiscardDismissalsAsync(string action)
    {
        var discard = false;

        var close = new Button { Content = "Discard them" };
        var keep = new Button { Content = "Keep editing", IsDefault = true, IsCancel = true };

        var dialog = new Window
        {
            Title = "Unsaved dismissals",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(18),
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = ViewModel.UnsavedDismissalsWarning,
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    },
                    new TextBlock
                    {
                        Text = $"{action} discards them. Dismissals are stored beside the document, "
                               + "and this one has no file on disk yet — save it as .txt or .md and "
                               + "they will be kept.",
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                        FontSize = 12,
                        Opacity = 0.75,
                    },
                    new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { close, keep },
                    },
                },
            },
        };

        close.Click += (_, _) => { discard = true; dialog.Close(); };
        keep.Click += (_, _) => dialog.Close();

        await dialog.ShowDialog(this);
        return discard;
    }

    private void OnCaretPositionChanged(object? sender, EventArgs e) => SelectFindingAt(_editor.CaretOffset);

    /// <summary>Hover shows the rule name and summary without disturbing the caret selection.</summary>
    private void OnEditorPointerMoved(object? sender, PointerEventArgs e)
    {
        var textView = _editor.TextArea.TextView;
        var point = e.GetPosition(textView) + textView.ScrollOffset;
        var position = textView.GetPosition(point);
        if (position is null)
        {
            ToolTip.SetIsOpen(_editor, false);
            return;
        }

        var offset = _editor.Document.GetOffset(position.Value.Location);
        var range = _renderer.Ranges.FirstOrDefault(r => r.Contains(offset));
        if (range is null)
        {
            ToolTip.SetIsOpen(_editor, false);
            return;
        }

        ToolTip.SetTip(_editor, $"{range.Rule.Name} — {range.Rule.Doc.Summary}");
    }

    /// <summary>
    /// The shortcuts the toolbar tooltips have been promising. They were advertised and never
    /// wired, which is worse than not offering them: a writer who trusts ⌘S and gets nothing
    /// believes their work is saved.
    /// </summary>
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F3)
        {
            JumpToFinding(forward: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
            return;
        }

        // Command on macOS, Control elsewhere — and nothing else held down, so ⌘⇧S and the
        // editor's own Ctrl-chords are left alone.
        if (e.KeyModifiers != ShortcutHint.CommandModifier)
            return;

        switch (e.Key)
        {
            case Key.O:
                Run(PromptAndOpenAsync, "Open");
                break;
            case Key.S:
                Persist(() => SaveDocumentAsync(), "Save");
                break;
            case Key.R:
                Run(AnalyzeAsync, "Analysis");
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnFindingsListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection || _findingsList.SelectedItem is not FindingItemViewModel item)
            return;

        var range = _renderer.Ranges.FirstOrDefault(r => ReferenceEquals(r.Finding, item.Finding));
        if (range is { IsValid: true })
        {
            _editor.CaretOffset = range.Start.Offset;
            _editor.TextArea.Caret.BringCaretToView();
        }
        SelectFinding(item.Finding);
    }

    private void SelectFindingAt(int offset)
    {
        var range = _renderer.Ranges.FirstOrDefault(r => r.Contains(offset));
        SelectFinding(range?.Finding);
        _renderer.Selected = range;
        _editor.TextArea.TextView.InvalidateLayer(_renderer.Layer);
    }

    private void SelectFinding(Core.Models.Finding? finding)
    {
        ViewModel.SelectFinding(finding);

        _syncingSelection = true;
        _findingsList.SelectedItem = finding is null
            ? null
            : ViewModel.VisibleFindings.FirstOrDefault(v => ReferenceEquals(v.Finding, finding));
        _syncingSelection = false;
    }

    private void JumpToFinding(bool forward)
    {
        var ordered = RangesInDocumentOrder();
        if (ordered.Count == 0)
            return;

        var caret = _editor.CaretOffset;
        var next = forward
            ? ordered.FirstOrDefault(r => r.Start.Offset > caret) ?? ordered[0]
            : ordered.LastOrDefault(r => r.Start.Offset < caret) ?? ordered[^1];

        _editor.CaretOffset = next.Start.Offset;
        _editor.TextArea.Caret.BringCaretToView();
        SelectFindingAt(next.Start.Offset);
    }

    /// <summary>
    /// Holds the prose to a readable measure in the middle of its card, and sets its line
    /// height. Done here because AvaloniaEdit takes neither from XAML: the margin goes on the
    /// text area so the scrollbar stays at the card's edge, and line height is a multiple of
    /// whatever font actually resolved.
    /// </summary>
    private void FitManuscript()
    {
        const double minimumGutter = 32, topGutter = 36;

        if (!this.TryFindResource("DsManuscriptMaxWidth", out var found) || found is not double measure
            || !this.TryFindResource("DsProseLineHeight", out found) || found is not double lineHeight)
            return;

        var side = Math.Max(minimumGutter, (_editor.Bounds.Width - measure) / 2);
        _editor.TextArea.Margin = new Thickness(side, topGutter, side, 0);

        var natural = new FormattedText("x", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(_editor.FontFamily), _editor.FontSize, null).Height;
        if (natural > 0)
            _editor.Options.LineHeightFactor = lineHeight / natural;
    }

    /// <summary>The order previous/next walk in, and so the order "N of M" counts in.</summary>
    private List<FindingRange> RangesInDocumentOrder() =>
        [.. _renderer.Ranges.Where(r => r.IsValid).OrderBy(r => r.Start.Offset)];

    private void UpdateFindingPosition()
    {
        var ordered = RangesInDocumentOrder();
        ViewModel.SetFindingPosition(
            ordered.FindIndex(r => r.Finding == ViewModel.SelectedFinding), ordered.Count);
    }

    private async Task AnalyzeAsync()
    {
        var snapshot = _editor.Document.Text;
        await ViewModel.AnalyzeAsync(snapshot);

        // Offsets only mean anything against the text that produced them. If the document
        // moved on while we were working, leave the old highlights and stay stale.
        if (!string.Equals(_editor.Document.Text, ViewModel.AnalyzedText, StringComparison.Ordinal))
            ViewModel.NotifyTextChanged(_editor.Document.Text);
    }

    /// <summary>Anchors for every finding of one analysis, shown or not.</summary>
    private readonly Dictionary<Core.Models.Finding, (TextAnchor Start, TextAnchor End)> _anchors = [];

    /// <summary>The analyzed text <see cref="_anchors"/> were placed against.</summary>
    private string? _anchoredText;

    /// <summary>
    /// Offsets only mean anything against the analyzed text, so anchors are placed while the
    /// buffer still matches it. After that they follow the edits, and a filter, a dismissal or
    /// a theme change is applied through them without waiting for a re-analysis.
    /// </summary>
    private void RebuildHighlights()
    {
        if (string.Equals(_editor.Document.Text, ViewModel.AnalyzedText, StringComparison.Ordinal))
            AnchorFindings();
        else if (!ReferenceEquals(_anchoredText, ViewModel.AnalyzedText))
            return;   // edited while that analysis ran: nothing to place it by

        _renderer.Ranges.Clear();
        _renderer.Selected = null;

        foreach (var item in ViewModel.VisibleFindings)
        {
            var finding = item.Finding;
            if (!_anchors.TryGetValue(finding, out var anchor)
                || anchor.Start.IsDeleted || anchor.End.IsDeleted)
                continue;

            _renderer.Ranges.Add(new FindingRange
            {
                Finding = finding,
                Rule = item.Rule,
                Start = anchor.Start,
                End = anchor.End,
                Brush = CategoryPalette.BrushFor(item.Rule, finding.Suppressed),
                Underline = CategoryPalette.PenFor(item.Rule, finding.Suppressed),
            });
        }

        _editor.TextArea.TextView.InvalidateLayer(_renderer.Layer);
        UpdateFindingPosition();
    }

    private void AnchorFindings()
    {
        _anchors.Clear();
        _anchoredText = ViewModel.AnalyzedText;

        var document = _editor.Document;
        foreach (var finding in ViewModel.Findings)
        {
            // Document-level findings score but never highlight (SPEC §4.1).
            if (finding.IsDocumentLevel)
                continue;
            if (finding.Start < 0 || finding.Start + finding.Length > document.TextLength)
                continue;

            var start = document.CreateAnchor(finding.Start);
            start.MovementType = AnchorMovementType.AfterInsertion;
            var end = document.CreateAnchor(finding.Start + finding.Length);
            end.MovementType = AnchorMovementType.BeforeInsertion;
            _anchors[finding] = (start, end);
        }
    }
}
