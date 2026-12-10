using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// The writer keeps typing while the app is busy.
///
/// Every persistence path takes a snapshot of the buffer, awaits something — a disk write, an
/// analysis, a sidecar read — and then acts on what it captured. The awaits are where the
/// writer's next forty keystrokes go. These tests cover the window between the snapshot and
/// the completion, which is exactly the window the previous round's fixes left open: the
/// dirty flag was cleared unconditionally when a save finished, so work done DURING the save
/// was declared safe and then discarded on close without a prompt.
/// </summary>
public class ConcurrentEditTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-concurrent").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private const string Prose =
        "The room was quiet before it happened.\n\n" +
        "Her heart hammered as the door creaked open. She waited.";

    private static MainWindow NewWindow()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        return window;
    }

    private string WriteFile(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    // ---- MarkClean ----

    /// <summary>
    /// The reported hazard, at the view model. MarkClean is always handed a snapshot taken
    /// before an await; if the buffer has moved on since, the document is still dirty.
    /// </summary>
    [Fact]
    public void Marking_clean_with_an_older_snapshot_leaves_the_newer_edits_dirty()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());

        vm.NotifyTextChanged("chapter as it was written to disk");
        var snapshot = "chapter as it was written to disk";

        // The writer keeps going while the write is in flight.
        vm.NotifyTextChanged("chapter as it was written to disk, plus a new sentence");

        vm.MarkClean(snapshot);

        Assert.True(vm.IsDirty);
    }

    [Fact]
    public void Marking_clean_with_the_current_buffer_clears_the_flag()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        vm.NotifyTextChanged("chapter as it was written to disk");

        vm.MarkClean("chapter as it was written to disk");

        Assert.False(vm.IsDirty);
    }

    /// <summary>
    /// End to end, and the reason this matters: an edit made while the save was running must
    /// still stop the window closing silently. Getting it wrong loses the newest work — the
    /// keystrokes the writer had least chance to remember.
    /// </summary>
    [AvaloniaFact]
    public async Task An_edit_made_during_a_save_still_counts_as_unsaved()
    {
        var window = NewWindow();
        var path = WriteFile("chapter.txt", Prose);
        await window.OpenDocumentAsync(path);
        var editor = window.FindControl<TextEditor>("Editor")!;

        editor.Document.Insert(0, "First edit.\n\n");

        // Save captures the buffer as it stands, and the writer types on while it is written.
        var saving = window.SaveDocumentAsync();
        editor.Document.Insert(0, "Second edit, typed while saving.\n\n");
        Assert.True(await saving);

        Assert.True(window.ViewModel.IsDirty);

        // And the guard therefore fires rather than letting the buffer go.
        var asked = new Counter();
        window.Cancelling(asked);
        Assert.False(await window.CanReplaceBufferAsync("Closing the window"));
        Assert.Equal(1, asked.Count);
    }

    /// <summary>
    /// The same window during the initial load. The load awaits the analysis before marking
    /// the buffer clean, so the edit has to be injected inside that await — typing before it
    /// would simply be overwritten when the document text is installed.
    /// </summary>
    [AvaloniaFact]
    public async Task An_edit_made_during_the_opening_analysis_is_not_marked_clean()
    {
        MainWindow? window = null;
        var analysis = new HookedAnalysisService(() =>
            window!.FindControl<TextEditor>("Editor")!.Document.Insert(0, "Typed while opening.\n\n"));

        window = new MainWindow(new MainViewModel(analysis, new FakeLlmProvider().AsService()));
        window.Show();

        analysis.HookOnce();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));

        Assert.StartsWith("Typed while opening.",
            window.FindControl<TextEditor>("Editor")!.Document.Text, StringComparison.Ordinal);
        Assert.True(window.ViewModel.IsDirty);
    }

    // ---- Sidecar contamination ----

    /// <summary>
    /// Dismissals are read from disk after an await. Applying them without checking that the
    /// same document is still open would hide findings in the OTHER document under this one's
    /// keys, and write them into that document's sidecar on its first save. DocumentToken
    /// already existed for precisely this; it simply had not been applied at this call site.
    /// </summary>
    [AvaloniaFact]
    public async Task A_sidecar_is_not_applied_to_a_document_that_replaced_it()
    {
        // A first document with a dismissal, so it has a sidecar worth loading.
        var first = NewWindow();
        var firstPath = WriteFile("first.txt", Prose);
        await first.OpenDocumentAsync(firstPath);
        first.PlaceCaretAt(first.Renderer.Ranges[0].Start.Offset + 1);
        await first.DismissSelectedAsync();
        await first.FlushPendingWritesAsync();
        Assert.Equal(1, first.ViewModel.DismissedCount);

        // A fresh window, opening that same document — but another takes the buffer while the
        // open is in flight. The switch has to land after the load has captured its token,
        // which is what the analysis hook arranges.
        var secondPath = WriteFile("second.txt", Prose);

        MainWindow? window = null;
        var analysis = new HookedAnalysisService(() =>
            window!.ViewModel.SetOpenFile(secondPath, DocumentEncoding.Utf8));

        window = new MainWindow(new MainViewModel(analysis, new FakeLlmProvider().AsService()));
        window.Show();

        analysis.HookOnce();
        await window.OpenDocumentAsync(firstPath);

        // The second document is what is open, and it carries none of the first's judgements.
        Assert.Equal(secondPath, window.ViewModel.FilePath);
        Assert.Equal(0, window.ViewModel.DismissedCount);
    }

    /// <summary>
    /// Replacing the buffer does not cancel an analysis already running, so the same shape
    /// exists one level down: a run that finishes after the switch must not publish the
    /// previous document's findings over the state the switch just cleared.
    /// </summary>
    [AvaloniaFact]
    public async Task An_analysis_finishing_after_a_switch_does_not_publish_its_findings()
    {
        var secondPath = WriteFile("second.txt", "Nothing here to flag at all.");

        MainWindow? window = null;
        var analysis = new HookedAnalysisService(() =>
            window!.ViewModel.SetOpenFile(secondPath, DocumentEncoding.Utf8));

        window = new MainWindow(new MainViewModel(analysis, new FakeLlmProvider().AsService()));
        window.Show();

        analysis.HookOnce();
        await window.OpenDocumentAsync(WriteFile("first.txt", Prose));

        Assert.Empty(window.ViewModel.Findings);
        Assert.Empty(window.ViewModel.AnalyzedText);
    }

    /// <summary>
    /// Runs a callback inside the analysis await, so a test can make the world change at the
    /// exact point every load and save path is suspended.
    /// </summary>
    private sealed class HookedAnalysisService(Action duringAnalysis) : AnalysisService
    {
        private bool _armed;

        /// <summary>Fires on the next analysis only; later runs behave normally.</summary>
        public void HookOnce() => _armed = true;

        public override async Task<Core.Models.AnalysisResult> AnalyzeAsync(
            string text, CancellationToken cancellationToken = default)
        {
            var result = await base.AnalyzeAsync(text, cancellationToken);

            if (_armed)
            {
                _armed = false;
                duringAnalysis();
            }

            return result;
        }
    }

    /// <summary>
    /// The sidecar write queues on a semaphore, and the collections handed to it are the view
    /// model's LIVE sets. If the document is replaced while a save is queued, those sets are
    /// cleared — and the save then writes the previous document's sidecar as "nothing to
    /// save", which deletes it. A whole dismissal pass, gone, under the right file path.
    ///
    /// Not the stale-document hazard: the path is correct and the document is correct. What
    /// moved is the CONTENT of a mutable object captured before an await, and the answer to
    /// that is a snapshot, never a re-check.
    /// </summary>
    [AvaloniaFact]
    public async Task A_queued_sidecar_save_writes_what_was_dismissed_not_what_is_left()
    {
        var window = NewWindow();
        var path = WriteFile("chapter.txt", Prose);
        await window.OpenDocumentAsync(path);

        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
        await window.DismissSelectedAsync();
        await window.FlushPendingWritesAsync();
        Assert.Single((await DismissalStore.LoadDocumentAsync(path)).Dismissed);

        // Occupy the per-path lock so the next save genuinely QUEUES. Without contention the
        // semaphore is taken synchronously, the save never yields, and the window this test is
        // about does not open — which is the difference between exercising the race and
        // writing a test that passes either way.
        var occupied = Enumerable.Range(0, 32)
            .Select(_ => DismissalStore.SaveAsync(
                path, [.. window.ViewModel.Dismissals], []))
            .ToArray();

        // Queued behind them; the document is replaced while it waits, which clears the very
        // sets a live reference would be read from when the save finally runs.
        var saving = window.DismissSelectedAsync();
        window.ViewModel.SetOpenFile(WriteFile("second.txt", Prose), DocumentEncoding.Utf8);
        Assert.Equal(0, window.ViewModel.DismissedCount);   // the sets really are empty now

        await Task.WhenAll(occupied);
        await saving;
        await window.FlushPendingWritesAsync();

        // The first document's sidecar still describes the first document, rather than having
        // been deleted as "nothing to save".
        Assert.True(File.Exists(DismissalStore.SidecarPathFor(path)));
        Assert.NotEmpty((await DismissalStore.LoadDocumentAsync(path)).Dismissed);
    }

    /// <summary>
    /// A dismissal made while the sidecar was still loading used to be overwritten by the
    /// older state from disk. Fixed by sequencing rather than reconciliation: the sidecar is
    /// read before the analysis, so there is nothing to dismiss until it has been applied.
    /// </summary>
    [AvaloniaFact]
    public async Task Nothing_is_dismissable_until_the_sidecar_has_been_applied()
    {
        // A document with a stored dismissal to load.
        var seed = NewWindow();
        var path = WriteFile("chapter.txt", Prose);
        await seed.OpenDocumentAsync(path);
        seed.PlaceCaretAt(seed.Renderer.Ranges[0].Start.Offset + 1);
        await seed.DismissSelectedAsync();
        await seed.FlushPendingWritesAsync();

        // Opening it again: at the moment the analysis runs, the stored dismissals must
        // already be in place, because that is the first instant a finding exists to dismiss.
        var dismissalsWhenFindingsAppeared = -1;
        MainWindow? window = null;
        var analysis = new HookedAnalysisService(
            () => dismissalsWhenFindingsAppeared = window!.ViewModel.DismissedCount);

        window = new MainWindow(new MainViewModel(analysis, new FakeLlmProvider().AsService()));
        window.Show();

        analysis.HookOnce();
        await window.OpenDocumentAsync(path);

        Assert.Equal(1, dismissalsWhenFindingsAppeared);
        Assert.Equal(1, window.ViewModel.DismissedCount);
    }

    // ---- False dirty state ----

    /// <summary>
    /// A freshly opened, untouched file read as "edited" until its analysis finished, because
    /// installing the text marked it dirty against a baseline that was still empty. Closing
    /// in that window raised an unsaved-work dialog about changes nobody had made.
    /// </summary>
    [AvaloniaFact]
    public async Task A_freshly_opened_file_is_never_dirty_while_it_is_being_analyzed()
    {
        var dirtyDuringAnalysis = true;
        var titleDuringAnalysis = string.Empty;

        MainWindow? window = null;
        var analysis = new HookedAnalysisService(() =>
        {
            dirtyDuringAnalysis = window!.ViewModel.IsDirty;
            titleDuringAnalysis = window.ViewModel.WindowTitle;
        });

        window = new MainWindow(new MainViewModel(analysis, new FakeLlmProvider().AsService()));
        window.Show();

        analysis.HookOnce();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));

        Assert.False(dirtyDuringAnalysis);
        Assert.DoesNotContain("edited", titleDuringAnalysis, StringComparison.Ordinal);
        Assert.False(window.ViewModel.IsDirty);
    }

    /// <summary>
    /// The consequence that matters: no dialog during an ordinary open. A guard that fires
    /// when nothing is at stake is one the writer learns to click through — and it is the
    /// only thing standing between them and a discarded manuscript.
    /// </summary>
    [AvaloniaFact]
    public async Task Closing_during_the_opening_analysis_asks_nothing()
    {
        MainWindow? window = null;
        var asked = new Counter();
        var canReplaceDuringAnalysis = false;

        var analysis = new HookedAnalysisService(() =>
            canReplaceDuringAnalysis = window!.CanReplaceBufferAsync("Closing the window").Result);

        window = new MainWindow(new MainViewModel(analysis, new FakeLlmProvider().AsService()));
        window.Show();
        window.Cancelling(asked);

        analysis.HookOnce();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));

        Assert.True(canReplaceDuringAnalysis);
        Assert.Equal(0, asked.Count);
    }

    // ---- Shutdown ----

    /// <summary>
    /// Change a provider setting and quit in the same second. The write was fire-and-forget,
    /// so the process ended with it still in flight and the change was simply gone. The
    /// suite did not catch it because it slept for 400ms first — which is why this test
    /// awaits the flush instead, and why those sleeps are gone.
    /// </summary>
    [AvaloniaFact]
    public async Task A_setting_changed_immediately_before_closing_is_still_written()
    {
        var window = NewWindow();
        await window.LoadSettingsAsync();

        window.ViewModel.LlmSettings.Model = "quit-immediately-probe";

        // What closing does, without needing a real window teardown.
        await window.FlushPendingWritesAsync();

        Assert.Equal("quit-immediately-probe", (await SettingsStore.LoadAsync()).LlmModel);
    }

    [AvaloniaFact]
    public async Task Flushing_with_nothing_outstanding_returns_at_once()
    {
        var window = NewWindow();
        await window.FlushPendingWritesAsync();
        Assert.False(window.ViewModel.IsDirty);
    }
}
