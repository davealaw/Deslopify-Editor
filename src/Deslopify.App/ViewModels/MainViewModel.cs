using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Deslopify.App.Services;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;
using Deslopify.Core.Scoring;

namespace Deslopify.App.ViewModels;

/// <summary>
/// Application state for the editor window. Holds no Avalonia types: the view owns the text
/// editor and feeds text in, so every transition here is unit-testable without a UI.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly AnalysisService _analysis;
    private CancellationTokenSource? _pending;

    public MainViewModel() : this(new AnalysisService(), new LlmService())
    {
    }

    public MainViewModel(AnalysisService analysis) : this(analysis, new LlmService())
    {
    }

    public MainViewModel(AnalysisService analysis, LlmService llm)
    {
        _analysis = analysis;
        Llm = llm;
        RulesById = analysis.AllRules.Rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        RuleTree = new RuleTreeViewModel(analysis.Packs.Value);
        RuleTree.SelectionChanged += (_, _) => ApplyFilter();
        LlmSettings = new LlmSettingsViewModel(llm);
        AiAnalysis = new AiAnalysisViewModel(llm);
        BatchReview = new BatchReviewViewModel(llm);
        DiscourseReview = new DiscourseReviewViewModel(
            llm, DiscourseChecklist.From(analysis.Packs.Value), Session);

        // ONE place drops per-document state, rather than each of the growing number of
        // methods that swap the buffer remembering to do it. Three of them had already
        // diverged: the imported and example paths cleared the chapter report but left
        // dismissals from the previous document in place.
        Session.DocumentReplaced += (_, _) => ResetForNewDocument();

        // The chapter review publishes the provider it would send to; keep that current when
        // the user changes providers, or the LOCAL/REMOTE badge could describe the old one.
        LlmSettings.ConfigurationChanged += (_, _) => DiscourseReview.RefreshProvider();
        LlmSettings.ConfiguredChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(LlmAvailable));
            OnPropertyChanged(nameof(LlmTabHint));
        };
    }

    /// <summary>
    /// Which document is in the buffer. Every path that sends text to a provider takes a token
    /// from here and it is checked at the send, so a buffer swap cannot leak the previous
    /// document's prose (see <see cref="DocumentSession"/>).
    /// </summary>
    public DocumentSession Session { get; } = new();

    /// <summary>A token for the document open right now — what the view passes to LLM actions.</summary>
    public DocumentToken DocumentToken => Session.Capture();

    /// <summary>
    /// Whether the AI tabs can do anything (SPEC §8.5). False only while no provider has been
    /// set up — a configured provider that is down or signed out stays "available" so the
    /// call can fail with a message that explains itself.
    /// </summary>
    public bool LlmAvailable => LlmSettings.IsConfigured;

    /// <summary>Tooltip on the AI tabs — the same sentence whether or not one is set up.</summary>
    public string LlmTabHint => LlmAvailable
        ? "Reaches the AI provider you configured. Nothing is sent until you press a button."
        : "Needs an AI provider. Open the tab to see what it does and how to set one up.";

    // ---- Toolbar copy (SPEC §8.1). Built from ShortcutHint so the tooltip names the key the
    // window is actually listening for, on whichever platform this is. ----

    public string OpenHint => $"Open a .txt, .md or .docx ({ShortcutHint.Open})";

    public string SaveHint => $"Save this document ({ShortcutHint.Save})";

    public string ReanalyzeHint =>
        $"Run every enabled rule over the document again ({ShortcutHint.Reanalyze}). "
        + "Nothing is sent anywhere — analysis is entirely local.";

    public BatchReviewViewModel BatchReview { get; }

    /// <summary>The chapter-level discourse review (SPEC §9.5). Advisory: never touches the SDI.</summary>
    public DiscourseReviewViewModel DiscourseReview { get; }

    /// <summary>Every visible finding of the selected finding's rule — the batch-review scope.</summary>
    public IReadOnlyList<Finding> FindingsForSelectedRule =>
        SelectedFinding is { } selected
            ? VisibleFindings.Where(v => v.Finding.RuleId == selected.RuleId)
                             .Select(v => v.Finding)
                             .ToArray()
            : [];

    public LlmService Llm { get; }

    public LlmSettingsViewModel LlmSettings { get; }

    public AiAnalysisViewModel AiAnalysis { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusNotice))]
    private string _statusText = "Ready.";

    [ObservableProperty]
    private string _documentTitle = "Untitled";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnalyzed))]
    private bool _isAnalyzing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnalyzed))]
    private bool _isStale;

    partial void OnIsStaleChanged(bool value) => AiAnalysis.DocumentIsStale = value;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnalyzed))]
    private int _wordCount;

    [ObservableProperty]
    private double _sdi;

    /// <summary>Every rule the engine ran, keyed by id — the source of doc text and colors.</summary>
    public IReadOnlyDictionary<string, Rule> RulesById { get; }

    public RuleTreeViewModel RuleTree { get; }

    public InspectorViewModel Inspector { get; } = new();

    /// <summary>Findings from the most recent completed analysis, in document order.</summary>
    public ObservableCollection<Finding> Findings { get; } = [];

    /// <summary>The subset the user has left enabled — what the editor highlights and the list shows.</summary>
    public ObservableCollection<FindingItemViewModel> VisibleFindings { get; } = [];

    /// <summary>Top score contributors for the status-bar breakdown (SPEC §7).</summary>
    public ObservableCollection<RuleContribution> Breakdown { get; } = [];

    // ---- Legend strip (SPEC §8.6) ----

    /// <summary>
    /// The categories THIS document contains, in alphabetical order. Only those: a key to
    /// eight categories when the chapter has four is a key to things that are not on screen,
    /// and the order is alphabetical rather than by count so entries do not swap places under
    /// the pointer as the writer edits.
    /// </summary>
    public ObservableCollection<CategoryLegendItemViewModel> Legend { get; } = [];

    public bool HasLegend => Legend.Count > 0;

    /// <summary>Persisted (SPEC §11): a writer who folds it away keeps it folded away.</summary>
    [ObservableProperty]
    private bool _legendCollapsed;

    public string LegendChevron => LegendCollapsed ? "▸ key" : "▾ key";

    /// <summary>Shown in place of the entries when folded, so the strip still says something.</summary>
    public string LegendSummary =>
        $"{Legend.Count} categor{(Legend.Count == 1 ? "y" : "ies")} highlighted — click to show the key";

    partial void OnLegendCollapsedChanged(bool value)
    {
        OnPropertyChanged(nameof(LegendChevron));
        OnPropertyChanged(nameof(LegendSummary));
    }

    /// <summary>
    /// Turns a whole category on or off. Goes through the rule tree, so the Settings
    /// checkboxes move with it, the score recomputes, and a preset applied afterwards
    /// overrides it — one enablement state, three ways in.
    /// </summary>
    public void ToggleCategory(CategoryLegendItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        // Part-way categories turn fully on; that is the useful half of the toggle.
        RuleTree.SetCategoryEnabled(item.Category, item.IsEnabled != true);
    }

    private void RebuildLegend()
    {
        RuleTree.RefreshGroupStates();

        // The legend is a key to the HIGHLIGHT LAYER, so document-level findings are out of
        // it: they score but never mark the text (SPEC §4.1). That is also what makes the
        // visible counts sum to the status bar's figure, which counts the same way.
        var totals = Findings
            .Where(f => !f.IsDocumentLevel && !IsDismissed(f))
            .Where(f => ShowSuppressed || !f.Suppressed)
            .Select(f => RulesById.GetValueOrDefault(f.RuleId)?.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .GroupBy(c => c!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        // What is actually on screen: the same collection the editor and the Findings list
        // draw from, filtered the same way.
        var visible = VisibleFindings
            .Where(v => !v.Finding.IsDocumentLevel)
            .GroupBy(v => v.Rule.Category, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var wanted = totals.Keys.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();

        // Update in place where the set is unchanged, so clicking an entry does not rebuild
        // the strip under the pointer.
        if (wanted.Count == Legend.Count
            && wanted.Zip(Legend).All(pair => string.Equals(pair.First, pair.Second.Category, StringComparison.OrdinalIgnoreCase))
            && Legend.All(item => totals[item.Category] == item.Total))
        {
            foreach (var item in Legend)
            {
                item.VisibleCount = visible.GetValueOrDefault(item.Category);
                item.IsEnabled = RuleTree.CategoryState(item.Category);
            }
            return;
        }

        Legend.Clear();
        foreach (var category in wanted)
        {
            Legend.Add(new CategoryLegendItemViewModel(
                category,
                visible.GetValueOrDefault(category),
                totals[category],
                RuleTree.CategoryState(category)));
        }

        OnPropertyChanged(nameof(HasLegend));
        OnPropertyChanged(nameof(LegendSummary));
    }

    public SlopScore? Score { get; private set; }

    /// <summary>The exact text the current findings describe; offsets are only valid against it.</summary>
    public string AnalyzedText { get; private set; } = string.Empty;

    /// <summary>Set when a pattern hit its match timeout, so partial results are never silent.</summary>
    public IReadOnlyList<TimedOutPattern> TimedOutPatterns { get; private set; } = [];

    /// <summary>Raised when the filter changes so the view can rebuild its highlight layer.</summary>
    public event EventHandler? VisibleFindingsChanged;

    public async Task AnalyzeAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        _pending?.Cancel();
        var cts = new CancellationTokenSource();
        _pending = cts;

        // Which document this run is about. Cancellation alone does not cover it: replacing
        // the buffer does not cancel an analysis already running, so between the switch and
        // the next AnalyzeAsync call there is a window in which THIS run could complete and
        // publish the previous document's findings — and the text they index into — over the
        // state ResetForNewDocument had just cleared.
        var token = Session.Capture();

        IsAnalyzing = true;
        try
        {
            var result = await _analysis.AnalyzeAsync(text, cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested || !token.IsCurrent)
                return;

            Findings.Clear();
            foreach (var finding in result.Findings)
                Findings.Add(finding);

            WordCount = result.WordCount;
            AnalyzedText = text;
            Session.SetText(text);
            DiscourseReview.NotifyTextChanged(text);
            TimedOutPatterns = result.TimedOutPatterns;
            IsStale = false;
            _dismissalKeys = DismissalStore.BuildKeys(result.Findings);
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer run; the newer run owns the state.
        }
        finally
        {
            if (ReferenceEquals(_pending, cts))
            {
                IsAnalyzing = false;
                _pending = null;
            }
            cts.Dispose();
        }
    }

    /// <summary>
    /// Recomputes what is shown and what is scored from the current rule filter. Cheap by
    /// design: no re-analysis, just a filter over existing findings plus a rescore.
    /// </summary>
    public void ApplyFilter()
    {
        var enabledRules = RuleTree.EnabledRules;
        var enabledIds = enabledRules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

        // Dismissed findings are hidden AND excluded from the score for this document (SPEC §8.2).
        var kept = Findings
            .Where(f => enabledIds.Contains(f.RuleId) && !IsDismissed(f))
            .Where(f => ShowSuppressed || !f.Suppressed)
            .ToList();

        VisibleFindings.Clear();
        foreach (var finding in kept)
        {
            if (RulesById.TryGetValue(finding.RuleId, out var rule))
                VisibleFindings.Add(new FindingItemViewModel(finding, rule));
        }

        Score = SlopScoreCalculator.Compute(kept, enabledRules, WordCount);
        Sdi = Score.Sdi;
        CategoryShares = SharesOf(Score);
        RefreshSaveWarnings();
        RefreshEmptyStates();
        RebuildLegend();

        Breakdown.Clear();
        foreach (var contribution in Score.Breakdown.Take(5))
            Breakdown.Add(contribution);

        RefreshSelectionAfterFilter(enabledIds);
        UpdateStatus();
        VisibleFindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Re-points the inspector panes after findings change. Critical for the AI tab: a
    /// re-analysis replaces both the findings and the text their offsets belong to, so a
    /// pane still holding the previous finding would send stale text — including text the
    /// user has just deleted. Selection is dropped unless the finding survived verbatim.
    /// </summary>
    private void RefreshSelectionAfterFilter(HashSet<string> enabledIds)
    {
        if (SelectedFinding is not { } selected)
            return;

        var survived = Findings.Contains(selected)
                       && enabledIds.Contains(selected.RuleId)
                       && !IsDismissed(selected)
                       && (ShowSuppressed || !selected.Suppressed);

        if (!survived)
        {
            SelectFinding(null);
            return;
        }

        // Same finding, but re-point at the current text so the context hash — and hence
        // the cached verdict — is recomputed against what is actually on screen now.
        // The filter may have changed how many others share the rule.
        Inspector.SetOccurrences(FindingsForSelectedRule.Count);

        if (RulesById.TryGetValue(selected.RuleId, out var rule))
        {
            AiAnalysis.ShowFinding(
                DocumentToken, selected, rule, AnalyzedText, _dismissalKeys.GetValueOrDefault(selected));
        }
    }

    public Finding? SelectedFinding { get; private set; }

    public void SelectFinding(Finding? finding)
    {
        SelectedFinding = finding;
        OnPropertyChanged(nameof(SelectedFinding));
        if (finding is not null && RulesById.TryGetValue(finding.RuleId, out var rule))
        {
            Inspector.Show(finding, rule);
            Inspector.SetOccurrences(FindingsForSelectedRule.Count);
            // Points the AI tab at this finding. Cache lookup only — never a provider call.
            AiAnalysis.ShowFinding(
                DocumentToken, finding, rule, AnalyzedText, _dismissalKeys.GetValueOrDefault(finding));
        }
        else
        {
            Inspector.Clear();
            AiAnalysis.Clear();
        }
        OnPropertyChanged(nameof(CanDismiss));
        OnPropertyChanged(nameof(FindingsForSelectedRule));
        OnPropertyChanged(nameof(BatchReviewLabel));
    }

    /// <summary>Call on every edit: highlights stay put, but the analysis behind them is now old.</summary>
    public void NotifyTextChanged(string text)
    {
        IsStale = !string.Equals(text, AnalyzedText, StringComparison.Ordinal);
        IsDirty = !string.Equals(text, _savedText, StringComparison.Ordinal);

        Session.SetText(text);

        // The chapter review measures the CURRENT buffer, not the last analysis: it sends what
        // is in the editor, so what it advertises must be what is in the editor.
        DiscourseReview.NotifyTextChanged(text);
    }

    // ---- Unsaved prose (SPEC §8.2) ----

    /// <summary>
    /// The buffer as it last matched disk. Everything typed since is work that exists only in
    /// this window.
    /// </summary>
    private string _savedText = string.Empty;

    /// <summary>
    /// True when the buffer holds prose that is not on disk.
    ///
    /// This is the guard the app spent a release without, and the omission was pointed: the
    /// UI warned at length about losing DISMISSALS — annotations about the prose — while the
    /// prose itself could be discarded by opening another file, with no warning at all. The
    /// cheaper thing was carefully protected and the irreplaceable one was not.
    /// </summary>
    [ObservableProperty]
    private bool _isDirty;

    partial void OnIsDirtyChanged(bool value) => OnPropertyChanged(nameof(WindowTitle));

    /// <summary>
    /// Records that <paramref name="savedText"/> is now what is on disk. Called after a load
    /// and after a SUCCESSFUL write — never before one, or a failed save would leave the
    /// window claiming the work is safe.
    ///
    /// It takes the text that was written rather than assuming the buffer, and re-derives
    /// IsDirty from the CURRENT buffer instead of clearing it. Every caller passes a snapshot
    /// taken before an await — the text handed to the writer, the text loaded from the file —
    /// and the writer can be typing throughout. Clearing unconditionally meant a save that
    /// began at keystroke 100 declared the buffer clean at keystroke 140, and those forty
    /// keystrokes were then discarded on close with no prompt, because the window believed
    /// there was nothing to lose. Same hazard as the failed save, one trigger along.
    /// </summary>
    public void MarkClean(string savedText)
    {
        _savedText = savedText ?? string.Empty;
        IsDirty = !string.Equals(Session.Text, _savedText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Says what is open and whether it is saved. The dot is the standard unsaved marker and
    /// is backed by the word "edited" so it does not rely on spotting a 4px glyph.
    /// </summary>
    public string WindowTitle => IsDirty
        ? $"● {DocumentTitle} (edited) — Deslopify Editor"
        : $"{DocumentTitle} — Deslopify Editor";

    partial void OnDocumentTitleChanged(string value) => OnPropertyChanged(nameof(WindowTitle));

    /// <summary>
    /// What the user is asked before unsaved prose is discarded. Names the document, because
    /// "you have unsaved changes" is not enough when several windows' worth of work exists.
    /// </summary>
    public string UnsavedChangesPrompt => FilePath is null
        ? $"“{DocumentTitle}” has never been saved. Closing it or opening another document "
          + "discards everything in the editor."
        : $"“{DocumentTitle}” has changes that are not saved to disk.";

    // ---- Top bar ----

    /// <summary>The document's name as a heading: no extension, no path.</summary>
    public string HeadingTitle => IsExample
        ? ExampleDocument.Heading
        : (FilePath ?? ImportedFromPath) is { } path
            ? Path.GetFileNameWithoutExtension(path)
            : DocumentTitle;

    /// <summary>The line under the heading: which file that is, if it is one.</summary>
    public string HeadingFileName => IsExample
        ? ExampleDocument.FileName
        : FilePath is { } path
            ? Path.GetFileName(path)
            : ImportedFromPath is { } imported
                ? $"{Path.GetFileName(imported)} (imported)"
                : "not saved yet";

    /// <summary>True when the highlights on screen describe the text on screen.</summary>
    public bool IsAnalyzed => WordCount > 0 && !IsStale && !IsAnalyzing;

    /// <summary>"3 of 34" between the previous and next buttons.</summary>
    [ObservableProperty]
    private string _findingPosition = NoFindingPosition;

    private const string NoFindingPosition = "–";

    /// <param name="index">Zero-based place of the selected finding, or -1 for none.</param>
    public void SetFindingPosition(int index, int total) =>
        FindingPosition = total == 0 ? NoFindingPosition
            : index < 0 ? $"– of {total}"
            : $"{index + 1} of {total}";

    /// <summary>Absolute path of the open document, or null for an unsaved buffer.</summary>
    public string? FilePath { get; private set; }

    /// <summary>
    /// How the open file was encoded on disk, so saving writes it back the same way (SPEC §10)
    /// rather than converting the writer's manuscript to UTF-8 behind their back.
    /// </summary>
    public DocumentEncoding FileEncoding { get; private set; } = DocumentEncoding.Utf8;

    /// <summary>The .docx this buffer was imported from, or null. Never written back to.</summary>
    public string? ImportedFromPath { get; private set; }

    public void SetOpenFile(string path, DocumentEncoding encoding)
    {
        Session.Begin();
        FilePath = path;
        FileEncoding = encoding;
        ImportedFromPath = null;
        IsExample = false;
        DocumentTitle = Path.GetFileName(path);
        RefreshSaveWarnings();
    }

    /// <summary>
    /// Gives the CURRENT buffer a home on disk, after a Save As has actually written it.
    ///
    /// Deliberately not <see cref="SetOpenFile"/>: this is the same document the writer has
    /// been working on, so the session is not restarted. Beginning a new one here would throw
    /// away the dismissals and the chapter report belonging to the very prose just saved —
    /// and would do it at the moment the writer took an action to keep their work.
    /// </summary>
    public void SetOpenFileAfterSave(string path)
    {
        FilePath = path;
        ImportedFromPath = null;
        IsExample = false;
        DocumentTitle = Path.GetFileName(path);
        RefreshSaveWarnings();
    }

    /// <summary>
    /// Takes a buffer imported from a .docx. <see cref="FilePath"/> deliberately stays null:
    /// import is read-only (SPEC §10), so Save must always prompt and land on a .txt/.md
    /// beside the original rather than attempting a round-trip we would not do faithfully.
    /// </summary>
    public void SetImportedFile(string path)
    {
        Session.Begin();
        FilePath = null;
        FileEncoding = DocumentEncoding.Utf8;
        ImportedFromPath = path;
        IsExample = false;
        DocumentTitle = $"{Path.GetFileName(path)} (imported)";
        RefreshSaveWarnings();
    }

    /// <summary>
    /// Loads the bundled sample (SPEC §8.6). Treated as an unsaved buffer, like a paste:
    /// no file path, so Save prompts and the user's own copy lands wherever they choose.
    /// </summary>
    public void SetExampleDocument()
    {
        Session.Begin();
        FilePath = null;
        FileEncoding = DocumentEncoding.Utf8;
        ImportedFromPath = null;
        IsExample = true;
        DocumentTitle = ExampleDocument.Title;
        RefreshSaveWarnings();
    }

    /// <summary>
    /// Everything that belonged to the document being replaced. Driven by
    /// <see cref="DocumentSession.DocumentReplaced"/> rather than called from the three
    /// setters above, so a fourth way of opening a document inherits it instead of having to
    /// remember it.
    ///
    /// Findings and <see cref="AnalyzedText"/> are dropped here rather than left to the
    /// incoming analysis to overwrite. If that analysis is slow, cancelled, or fails, the
    /// window would otherwise hold the previous document's findings over the new document's
    /// text — which is how the AI Sweep came to send a manuscript the writer had closed.
    /// </summary>
    private void ResetForNewDocument()
    {
        SelectedFinding = null;
        FindingPosition = NoFindingPosition;
        Findings.Clear();
        VisibleFindings.Clear();
        Breakdown.Clear();
        Legend.Clear();
        AnalyzedText = string.Empty;
        WordCount = 0;
        Score = null;
        Sdi = 0;
        CategoryShares = [];
        RefreshScoreCard();
        TimedOutPatterns = [];
        IsStale = false;

        // Dismissals and kept marks are keyed against THIS document and stored in its own
        // sidecar. Left in place they would hide findings in the next document and be written
        // into its sidecar on the first save.
        _dismissed.Clear();
        _dismissalKeys = [];

        Inspector.Clear();
        AiAnalysis.Clear();
        BatchReview.Clear();
        DiscourseReview.Clear();

        // A buffer that has just been replaced matches the file it came from until the caller
        // says otherwise; MarkClean is called again with the real text once it is loaded.
        MarkClean(string.Empty);

        OnPropertyChanged(nameof(HasLegend));
        OnPropertyChanged(nameof(CanDismiss));
        OnPropertyChanged(nameof(FindingsForSelectedRule));
        OnPropertyChanged(nameof(BatchReviewLabel));
    }

    /// <summary>True while the bundled sample is open, so the UI can say what it is.</summary>
    [ObservableProperty]
    private bool _isExample;

    // ---- Empty states (SPEC §8.6): say which of the possible nothings this is ----

    public string EmptyFindingsTitle => WordCount == 0
        ? "Nothing open yet"
        : AllFindingsFilteredOut ? "Nothing shown by the current filter" : "No findings";

    public string EmptyFindingsDetail => WordCount == 0
        ? "Open a document, paste one in, or press “Open example” to see what this looks like "
          + "on a sample chapter."
        : AllFindingsFilteredOut
            ? $"The analysis found {Findings.Count} finding{(Findings.Count == 1 ? "" : "s")}, but the "
              + "rules producing them are switched off, dismissed, or below the display threshold. "
              + "Check the rule tree and presets in Settings."
            : "This chapter is clean against every enabled rule. The rules cover style patterns only — "
              + "a clean pass is not a verdict on the writing.";

    private bool AllFindingsFilteredOut => Findings.Count > 0 && VisibleFindings.Count == 0;

    /// <summary>
    /// Says out loud that this list and the coloured text are the same findings (SPEC §8.6).
    /// Selection already runs both ways — clicking a row moves the caret, and moving the
    /// caret into a highlight selects the row — but nothing on screen said so.
    /// </summary>
    public string FindingsViewHint =>
        $"The same {VisibleFindings.Count} highlight{(VisibleFindings.Count == 1 ? "" : "s")} "
        + "marked in the text, as a list. Click a row to jump to it; clicking a highlight "
        + "selects its row here.";

    private void RefreshEmptyStates()
    {
        OnPropertyChanged(nameof(EmptyFindingsTitle));
        OnPropertyChanged(nameof(EmptyFindingsDetail));
        OnPropertyChanged(nameof(FindingsViewHint));
    }

    // ---- Read-only import warning (SPEC §8.6, §10) ----

    /// <summary>
    /// True while a document is open that cannot carry a sidecar. Dismissals key off
    /// <see cref="FilePath"/>, and .docx import deliberately leaves it null (import is
    /// read-only), so every dismissal made here is lost on close unless the writer saves as
    /// .txt or .md first. Silently discarding that work is the bug; saying so is the fix.
    /// </summary>
    public bool DismissalsCannotBeSaved => FilePath is null && DocumentIsLoaded;

    /// <summary>Sharper than <see cref="DismissalsCannotBeSaved"/>: work is on the line now.</summary>
    public bool HasUnsavedDismissals => DismissalsCannotBeSaved && DismissedCount > 0;

    /// <summary>
    /// When to actually show the banner. An imported .docx warns from the moment it opens —
    /// SPEC §8.6 asks for that, and it is the format where a writer settles in for a long
    /// dismissal pass. Any other unsaved buffer (a paste, the sample) stays quiet until there
    /// is something real to lose: warning about the loss of nothing is how banners get
    /// ignored, and the sample is the first thing a new user ever opens.
    /// </summary>
    public bool ShowUnsavedDismissalsWarning =>
        (ImportedFromPath is not null && DocumentIsLoaded) || HasUnsavedDismissals;

    public string UnsavedDismissalsWarning => DismissedCount switch
    {
        0 => ImportedFromPath is not null
            ? "Imported read-only: dismissals can't be saved beside a .docx. Save this as .txt or "
              + ".md first and they will be kept."
            : "Dismissals made here can't be saved yet — this document has no file on disk. "
              + "Save it as .txt or .md and they will be kept beside it.",
        1 => "1 dismissal will be lost when this document closes. Save as .txt or .md to keep it.",
        var n => $"{n} dismissals will be lost when this document closes. Save as .txt or .md to keep them.",
    };

    private bool DocumentIsLoaded => WordCount > 0 || AnalyzedText.Length > 0;

    private void RefreshSaveWarnings()
    {
        OnPropertyChanged(nameof(DismissalsCannotBeSaved));
        OnPropertyChanged(nameof(HasUnsavedDismissals));
        OnPropertyChanged(nameof(ShowUnsavedDismissalsWarning));
        OnPropertyChanged(nameof(UnsavedDismissalsWarning));
        OnPropertyChanged(nameof(HeadingTitle));
        OnPropertyChanged(nameof(HeadingFileName));
    }

    /// <summary>
    /// States the size of what was imported, so it can be checked against Word's own count.
    /// Called after analysis, when <see cref="WordCount"/> is known.
    /// </summary>
    public void ReportImport(string path, int paragraphCount) =>
        StatusText = $"Imported {Path.GetFileName(path)} — {WordCount:N0} words · "
                     + $"{paragraphCount:N0} paragraph{(paragraphCount == 1 ? "" : "s")}";

    // ---- Per-instance dismissal (SPEC §8.2, sidecar per §10) ----

    private Dictionary<Finding, DismissalKey> _dismissalKeys = [];
    private HashSet<DismissalKey> _dismissed = [];

    [ObservableProperty]
    private bool _showSuppressed = true;

    partial void OnShowSuppressedChanged(bool value) => ApplyFilter();

    public int DismissedCount => _dismissed.Count;

    public IReadOnlyCollection<DismissalKey> Dismissals => _dismissed;

    public bool IsDismissed(Finding finding) =>
        _dismissalKeys.TryGetValue(finding, out var key) && _dismissed.Contains(key);

    public bool CanDismiss => SelectedFinding is not null;

    public string BatchReviewLabel
    {
        get
        {
            var count = FindingsForSelectedRule.Count;
            return count switch
            {
                0 => "Review all of this rule",
                1 => "Review this rule's 1 finding",
                _ => $"Review all {count} findings of this rule",
            };
        }
    }

    /// <summary>Marks the selected finding intentional: hidden, and out of the score.</summary>
    public void DismissSelected()
    {
        if (SelectedFinding is { } finding && _dismissalKeys.TryGetValue(finding, out var key))
        {
            _dismissed.Add(key);
            SelectFinding(null);
            ApplyFilter();
        }
    }

    public void Dismiss(Finding finding)
    {
        if (!_dismissalKeys.TryGetValue(finding, out var key))
            return;
        _dismissed.Add(key);
        if (SelectedFinding == finding)
            SelectFinding(null);
        ApplyFilter();
    }

    public void RestoreAllDismissed()
    {
        if (_dismissed.Count == 0)
            return;
        _dismissed.Clear();
        ApplyFilter();
    }

    public void LoadDismissals(IEnumerable<DismissalKey> dismissals)
    {
        _dismissed = dismissals.ToHashSet();
        ApplyFilter();
    }

    // ---- Theme (SPEC §8.3) ----

    /// <summary>
    /// System, Light or Dark. Applied live by the view — the highlight palette re-resolves per
    /// variant, so nothing here needs a restart.
    /// </summary>
    [ObservableProperty]
    private AppTheme _theme = AppTheme.System;

    public IReadOnlyList<AppTheme> Themes { get; } = [AppTheme.System, AppTheme.Light, AppTheme.Dark];

    public string ThemeHint =>
        "Follows your operating system unless you choose otherwise. Highlight colours are tuned "
        + "separately for light and dark, so they stay legible either way.";

    // ---- Recent files (SPEC §11) ----

    private const int MaxRecentFiles = 10;

    /// <summary>Most recent first. Imported .docx sources are included: reopening re-imports.</summary>
    public ObservableCollection<RecentFile> RecentFiles { get; } = [];

    public bool HasRecentFiles => RecentFiles.Count > 0;

    /// <summary>Raised when the list changes, so the host can persist it.</summary>
    public event EventHandler? RecentFilesChanged;

    /// <summary>
    /// Records a successfully opened document. Called after the open has worked, never before:
    /// a path that could not be read has no business in a list whose entire purpose is to be
    /// clicked.
    /// </summary>
    public void RememberRecentFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        var existing = RecentFiles.FirstOrDefault(r => PathMatches(r.Path, path));
        if (existing is not null)
            RecentFiles.Remove(existing);

        RecentFiles.Insert(0, new RecentFile(path));

        while (RecentFiles.Count > MaxRecentFiles)
            RecentFiles.RemoveAt(RecentFiles.Count - 1);

        OnPropertyChanged(nameof(HasRecentFiles));
        RecentFilesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Drops one entry — used when a path turns out to have gone.</summary>
    public void ForgetRecentFile(string path)
    {
        var existing = RecentFiles.FirstOrDefault(r => PathMatches(r.Path, path));
        if (existing is null)
            return;

        RecentFiles.Remove(existing);
        OnPropertyChanged(nameof(HasRecentFiles));
        RecentFilesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Erases the list. Offered because this is the one preference that records what the
    /// writer has been working on: paths name working titles, clients and pen names, and a
    /// tool that promises not to transmit the prose should not keep a quiet index of it with
    /// no way to clear it.
    /// </summary>
    public void ClearRecentFiles()
    {
        if (RecentFiles.Count == 0)
            return;

        RecentFiles.Clear();
        OnPropertyChanged(nameof(HasRecentFiles));
        RecentFilesChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool PathMatches(string a, string b) =>
        string.Equals(a, b, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    // ---- Window layout (SPEC §11) ----

    /// <summary>
    /// Geometry carried between the window and the settings file. The view owns reading and
    /// applying it — this type holds no Avalonia types — and validation against the screens
    /// actually attached lives in <see cref="WindowPlacement"/>.
    /// </summary>
    public WindowLayout? WindowLayout { get; set; }

    // ---- Filter presets (SPEC §8.4) ----

    /// <summary>Built-ins first, then the user's own, in creation order.</summary>
    public ObservableCollection<FilterPreset> Presets { get; } = [..FilterPreset.BuiltIns];

    [ObservableProperty]
    private FilterPreset? _selectedPreset;

    [ObservableProperty]
    private string _newPresetName = string.Empty;

    /// <summary>Raised when a preset is added or removed, so the host can persist the list.</summary>
    public event EventHandler? PresetsChanged;

    public bool CanDeleteSelectedPreset => SelectedPreset is { IsBuiltIn: false };

    partial void OnSelectedPresetChanged(FilterPreset? value) =>
        OnPropertyChanged(nameof(CanDeleteSelectedPreset));

    /// <summary>
    /// Switches the rule filter to a preset. Display-side, like every other filter change:
    /// each node is set without notifying, then the tree fires ONCE, so the findings are
    /// filtered and rescored a single time. Analysis is not re-run (SPEC §8.4).
    /// </summary>
    public void ApplyPreset(FilterPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        var enabled = preset.Resolve(RulesById.Values);
        foreach (var node in RuleTree.AllRuleNodes)
            node.SetEnabled(enabled.Contains(node.Rule.Id), notify: false);
        foreach (var pack in RuleTree.Packs)
            pack.RefreshFromDescendants();

        SelectedPreset = preset;
        RuleTree.NotifyChanged();
    }

    /// <summary>
    /// Snapshots the current filter as a named preset. Built-in names are refused — they
    /// resolve by category and would otherwise be shadowed by a frozen list of ids.
    /// </summary>
    public FilterPreset? SaveCurrentFilterAsPreset(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || FilterPreset.BuiltIns.Any(p => NameMatches(p.Name, name)))
            return null;

        var preset = FilterPreset.User(name, RuleTree.AllRuleNodes.Where(n => n.IsEnabled).Select(n => n.Rule.Id));

        // Re-saving under an existing name replaces that preset in place.
        var existing = Presets.FirstOrDefault(p => !p.IsBuiltIn && NameMatches(p.Name, name));
        if (existing is not null)
            Presets[Presets.IndexOf(existing)] = preset;
        else
            Presets.Add(preset);

        SelectedPreset = preset;
        NewPresetName = string.Empty;
        PresetsChanged?.Invoke(this, EventArgs.Empty);
        return preset;
    }

    public void DeletePreset(FilterPreset preset)
    {
        if (preset is null or { IsBuiltIn: true } || !Presets.Remove(preset))
            return;
        if (ReferenceEquals(SelectedPreset, preset))
            SelectedPreset = null;
        PresetsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool NameMatches(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Rebuilds the preset list from stored settings: the code-defined built-ins, then the
    /// user's own. A stored preset whose name collides with a built-in is dropped rather
    /// than shadowing it — the built-in keeps tracking the packs, which is the point of it.
    /// </summary>
    private void LoadPresets(AppSettings settings)
    {
        Presets.Clear();
        foreach (var builtIn in FilterPreset.BuiltIns)
            Presets.Add(builtIn);

        foreach (var stored in settings.FilterPresets)
        {
            if (string.IsNullOrWhiteSpace(stored.Name)
                || FilterPreset.BuiltIns.Any(p => NameMatches(p.Name, stored.Name)))
                continue;
            Presets.Add(FilterPreset.User(stored.Name, stored.EnabledRuleIds));
        }

        SelectedPreset = settings.SelectedPreset is { } name
            ? Presets.FirstOrDefault(p => NameMatches(p.Name, name))
            : null;
    }

    // ---- Settings (SPEC §11) ----

    public void ApplySettings(AppSettings settings, IReadOnlyDictionary<string, string>? apiKeys = null)
    {
        var disabled = settings.DisabledRuleIds.ToHashSet(StringComparer.Ordinal);
        foreach (var node in RuleTree.AllRuleNodes)
            node.SetEnabled(!disabled.Contains(node.Rule.Id), notify: false);
        foreach (var pack in RuleTree.Packs)
            pack.RefreshFromDescendants();

        LoadPresets(settings);

        RecentFiles.Clear();
        foreach (var path in settings.RecentFiles.Where(p => !string.IsNullOrWhiteSpace(p)).Take(MaxRecentFiles))
            RecentFiles.Add(new RecentFile(path));
        OnPropertyChanged(nameof(HasRecentFiles));

        WindowLayout = settings.Window;

        // LLM settings first: AutoAnalyze and ShowSuppressed raise PropertyChanged, and a
        // host that persists on those would otherwise capture the LLM section before it
        // had been loaded, writing defaults over the user's provider config.
        LlmSettings.Apply(settings, apiKeys);
        AutoAnalyze = settings.AutoAnalyze;
        ShowSuppressed = settings.ShowSuppressed;
        LegendCollapsed = settings.LegendCollapsed;

        // An unrecognised value means a settings file from a future build or a hand edit;
        // following the system is the answer that is never wrong.
        Theme = Enum.TryParse<AppTheme>(settings.Theme, ignoreCase: true, out var theme)
            ? theme
            : AppTheme.System;

        ApplyFilter();
    }

    public AppSettings CaptureSettings()
    {
        var settings = new AppSettings
        {
            DisabledRuleIds = RuleTree.AllRuleNodes.Where(n => !n.IsEnabled).Select(n => n.Rule.Id).Order().ToList(),
            AutoAnalyze = AutoAnalyze,
            ShowSuppressed = ShowSuppressed,
            LegendCollapsed = LegendCollapsed,
            // Built-ins resolve by category and are never written out (see LoadPresets).
            FilterPresets = Presets.Where(p => !p.IsBuiltIn)
                .Select(p => new StoredFilterPreset { Name = p.Name, EnabledRuleIds = [..p.RuleIds] })
                .ToList(),
            SelectedPreset = SelectedPreset?.Name,
            Theme = Theme.ToString(),
            RecentFiles = [.. RecentFiles.Select(r => r.Path)],
            Window = WindowLayout,
        };
        LlmSettings.Capture(settings);
        return settings;
    }

    [ObservableProperty]
    private bool _autoAnalyze;

    private int ShownFindingCount => VisibleFindings.Count(f => !f.Finding.IsDocumentLevel);

    private string CountsLine =>
        $"{WordCount:N0} words · {ShownFindingCount} finding{(ShownFindingCount == 1 ? "" : "s")}";

    // Spelled out, not "SDI" (SPEC §8.6): the acronym is jargon until the popover has
    // explained it.
    private string PlainStatus => $"{CountsLine} · slop density {Sdi:0}";

    // ---- The score card ----

    public string ScoreText => WordCount == 0 ? "–" : $"{Sdi:0}";

    public string ScoreSummary => WordCount == 0 ? "Nothing analyzed yet" : CountsLine;

    public bool HasScore => WordCount > 0;

    public string FindingsTabLabel => HasScore ? $"Findings {ShownFindingCount}" : "Findings";

    /// <summary>Each category's part of the score, largest first.</summary>
    public IReadOnlyList<CategoryShare> CategoryShares { get; private set; } = [];

    /// <summary>The bar in words, so it never depends on colour alone.</summary>
    public string CategorySharesDescription => string.Join(", ", CategoryShares.Select(
        s => $"{CategoryLegendItemViewModel.Display(s.Category)} {s.Share * 100:0}%"));

    public string ScoreCaveat
    {
        get
        {
            const string caveat =
                "Not an AI detector: it measures patterns readers associate with machine writing.";
            if (CategoryShares is not [var lead, ..])
                return caveat;

            var much = lead.Share > 0.5 ? "most of the score" : "the largest share";
            return $"{CategoryLegendItemViewModel.Display(lead.Category)} carries {much}. {caveat}";
        }
    }

    /// <summary>Whether the status line says anything the score card does not.</summary>
    public bool HasStatusNotice => StatusText != "Ready." && StatusText != PlainStatus;

    private IReadOnlyList<CategoryShare> SharesOf(SlopScore score)
    {
        var parts = score.Breakdown
            .Where(c => c.Contribution > 0 && RulesById.ContainsKey(c.RuleId))
            .GroupBy(c => RulesById[c.RuleId].Category, StringComparer.Ordinal)
            .Select(g => (Category: g.Key, Amount: g.Sum(c => c.Contribution)))
            .OrderByDescending(p => p.Amount)
            .ThenBy(p => p.Category, StringComparer.Ordinal)
            .ToList();

        var total = parts.Sum(p => p.Amount);
        return [.. parts.Select(p => new CategoryShare(p.Category, p.Amount / total))];
    }

    private void RefreshScoreCard()
    {
        OnPropertyChanged(nameof(ScoreText));
        OnPropertyChanged(nameof(ScoreSummary));
        OnPropertyChanged(nameof(HasScore));
        OnPropertyChanged(nameof(FindingsTabLabel));
        OnPropertyChanged(nameof(CategoryShares));
        OnPropertyChanged(nameof(CategorySharesDescription));
        OnPropertyChanged(nameof(ScoreCaveat));
        OnPropertyChanged(nameof(HasStatusNotice));
    }

    public void UpdateStatus()
    {
        if (WordCount == 0)
        {
            StatusText = "Ready.";
            RefreshScoreCard();
            return;
        }

        var status = PlainStatus;
        if (DismissedCount > 0)
            status += $" · {DismissedCount} dismissed";
        if (TimedOutPatterns.Count > 0)
            status += $" · ⚠ {TimedOutPatterns.Count} pattern(s) timed out — results are partial";
        StatusText = status;
        RefreshScoreCard();
    }
}
