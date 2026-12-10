using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Core.Packs;
using Deslopify.Llm;

namespace Deslopify.App.Tests;

/// <summary>
/// The chapter-level discourse review (SPEC §9.5).
///
/// WHAT IS NOT TESTED HERE, ON PURPOSE: whether a report is any GOOD. This is the first
/// feature in the project whose output is not machine-verifiable. Every other feature has a
/// right answer a fixture can state — this rule matches that span, that pack yields this SDI,
/// this .docx extracts that text. A report card has no such answer: there is no fixture that
/// says "this observation about theme is correct", and an assertion pretending otherwise
/// would only be testing the fixture author's taste while looking like coverage. So the
/// tests below cover the PLUMBING — prompt assembly, parsing, errors, cancellation,
/// staleness, annotations, and the privacy guarantees — and quality is checked the only way
/// it honestly can be: by running it on real chapters against real models and reading the
/// output. That is a gap, and it is stated rather than hidden.
/// </summary>
public class DiscourseReviewTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-discourse").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Chapter = """
        Marta counted the coats by the door and found one too many.

        "You kept it," her brother said. Her heart hammered as the door creaked open.

        She had kept all of them, and the keeping was the only argument she had left.
        """;

    private const string TwoObservations = """
        {"observations":[
          {"itemId":"disc.theme-overexplained",
           "observation":"The chapter names its own meaning in the last line. Was that intended?",
           "citations":["the keeping was the only argument she had left"]},
          {"itemId":"disc.plot-tidiness",
           "observation":"Everything raised here is settled here, and by Marta.",
           "citations":["Marta counted the coats by the door"]}
        ]}
        """;

    private static LlmConfiguration Local => new(
        ProviderKind.LmStudio, "http://localhost:1234/v1", "local-model", null, 180, "fiction");

    private static LlmConfiguration Remote => new(
        ProviderKind.Custom, "https://api.example.com/v1", "big-model", null, 180, "fiction");

    /// <summary>A view model wired to a fake provider, with the shipped checklist.</summary>
    private static DiscourseReviewViewModel NewViewModel(
        out FakeLlmProvider provider, LlmConfiguration? configuration = null)
    {
        provider = new FakeLlmProvider();
        var service = provider.AsService();
        service.Configure(configuration ?? Local);

        var checklist = DiscourseChecklist.From([RulePackLoader.LoadEmbedded("fiction")]);
        var vm = new DiscourseReviewViewModel(service, checklist, new DocumentSession());
        vm.NotifyTextChanged(Chapter);
        return vm;
    }

    // ---- What is sent ----

    [Fact]
    public async Task The_prompt_carries_every_checklist_item_and_the_whole_chapter()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));

        await vm.RunAsync();

        var prompt = Assert.Single(provider.Prompts);
        Assert.Contains(Chapter, prompt.User, StringComparison.Ordinal);
        Assert.All(vm.Checklist, item => Assert.Contains(item.Prompt, prompt.User, StringComparison.Ordinal));
    }

    [Fact]
    public void The_send_panel_reports_the_current_buffer_not_the_last_analysis()
    {
        var vm = NewViewModel(out _);

        Assert.Equal(42, vm.PendingWordCount);
        Assert.Contains("42", vm.SendLabel);
        Assert.True(vm.IsLocal);
        Assert.Equal("LOCAL", vm.LocalityLabel);

        vm.NotifyTextChanged(Chapter + "\n\nAnother paragraph entirely, added afterwards.");
        Assert.Equal(47, vm.PendingWordCount);
        Assert.Contains("47", vm.SendLabel);
    }

    [Fact]
    public void The_remote_send_panel_says_the_whole_document_would_be_transmitted()
    {
        var vm = NewViewModel(out _, Remote);

        Assert.False(vm.IsLocal);
        Assert.Equal("REMOTE", vm.LocalityLabel);
        Assert.Contains("entire", vm.SendDetail);
        Assert.Contains("remote service", vm.SendDetail);
    }

    // ---- The remote confirmation (asked every time) ----

    [Fact]
    public async Task A_local_send_is_never_gated_by_the_confirmation()
    {
        var vm = NewViewModel(out var provider);
        var asked = 0;
        vm.ConfirmRemoteSend = _ => { asked++; return Task.FromResult(true); };

        await vm.RunAsync();

        Assert.Equal(0, asked);
        Assert.Equal(1, provider.CompleteCalls);
    }

    [Fact]
    public async Task A_declined_remote_confirmation_sends_nothing()
    {
        var vm = NewViewModel(out var provider, Remote);
        vm.ConfirmRemoteSend = _ => Task.FromResult(false);

        await vm.RunAsync();

        Assert.Equal(0, provider.CompleteCalls);
        Assert.False(vm.HasReport);
        Assert.Contains("Not sent", vm.ProgressLabel);
    }

    /// <summary>
    /// Every run, not once per session. A remote review is slow and paid, so nobody presses
    /// it ten times in a row and the friction is near zero — while a remembered answer would
    /// buy exactly the click-through blindness that makes confirmations worthless.
    /// </summary>
    [Fact]
    public async Task A_remote_send_is_confirmed_on_every_run()
    {
        var vm = NewViewModel(out var provider, Remote);
        var asked = 0;
        vm.ConfirmRemoteSend = _ => { asked++; return Task.FromResult(true); };
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));

        await vm.RunAsync();
        await vm.RunAsync();
        await vm.RunAsync();

        Assert.Equal(3, asked);
        Assert.Equal(3, provider.CompleteCalls);
    }

    [Fact]
    public async Task The_confirmation_names_the_provider_and_the_size()
    {
        var vm = NewViewModel(out _, Remote);
        DiscourseSendSummary? seen = null;
        vm.ConfirmRemoteSend = summary => { seen = summary; return Task.FromResult(false); };

        await vm.RunAsync();

        Assert.NotNull(seen);
        Assert.Equal("big-model", seen!.Model);
        Assert.False(seen.IsLocal);
        Assert.Equal(42, seen.WordCount);
        Assert.Equal(Chapter.Length, seen.CharacterCount);
    }

    /// <summary>Fail safe: no confirmer means no remote send, not an unconfirmed one.</summary>
    [Fact]
    public async Task A_remote_send_with_no_confirmer_refuses_rather_than_sending()
    {
        var vm = NewViewModel(out var provider, Remote);
        vm.ConfirmRemoteSend = null;

        await vm.RunAsync();

        Assert.Equal(0, provider.CompleteCalls);
        Assert.True(vm.HasError);
        Assert.False(vm.HasReport);
    }

    // ---- Results, errors, cancellation ----

    [Fact]
    public async Task Observations_are_rendered_with_their_citations_and_resolved_names()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));

        await vm.RunAsync();

        Assert.True(vm.HasReport);
        Assert.False(vm.ReportIsEmpty);
        Assert.Equal(2, vm.Observations.Count);
        Assert.Equal("Over-explained themes and moralizing endings", vm.Observations[0].ItemName);
        Assert.Single(vm.Observations[0].Citations);
        Assert.Contains("42 words reviewed", vm.ReportHeader);
    }

    [Fact]
    public async Task A_report_with_no_observations_says_so_instead_of_looking_broken()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) =>
            Task.FromResult(new LlmCompletion("""{"observations":[]}""", "Fake", "fake-model"));

        await vm.RunAsync();

        Assert.True(vm.HasReport);
        Assert.True(vm.ReportIsEmpty);
        Assert.False(vm.HasError);
    }

    [Fact]
    public async Task Unreadable_output_surfaces_the_error_and_the_raw_text()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) =>
            Task.FromResult(new LlmCompletion("I'd rather just tell you in prose.", "Fake", "fake-model"));

        await vm.RunAsync();

        Assert.True(vm.HasError);
        Assert.False(vm.HasReport);
        Assert.Contains("rather just tell you", vm.RawResponse);
    }

    [Fact]
    public async Task Transport_failures_surface_rather_than_throwing()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) =>
            Task.FromException<LlmCompletion>(new LlmTransportException("Could not reach the endpoint."));

        await vm.RunAsync();

        Assert.True(vm.HasError);
        Assert.Contains("Could not reach", vm.Error);
    }

    [Fact]
    public async Task Cancelling_stops_the_run_and_writes_no_report()
    {
        var vm = NewViewModel(out var provider);
        var started = new TaskCompletionSource();
        provider.RawResponder = async (_, token) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);   // a local model, mid-chapter
            return new LlmCompletion(TwoObservations, "Fake", "fake-model");
        };

        var run = vm.RunAsync();
        await started.Task;
        Assert.True(vm.IsRunning);

        vm.Cancel();
        await run;

        Assert.False(vm.IsRunning);
        Assert.False(vm.HasReport);
        Assert.Empty(vm.Observations);
        Assert.Contains("Cancelled", vm.ProgressLabel);
    }

    /// <summary>
    /// Pressing Send drops the old report immediately. Leaving it up during a run invites
    /// reading it as the answer arriving — and after a provider switch it would be the
    /// previous model's report sitting under the new model's progress line.
    /// </summary>
    [Fact]
    public async Task Sending_clears_the_previous_report_before_the_new_one_arrives()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));
        await vm.RunAsync();
        Assert.Equal(2, vm.Observations.Count);

        var reachedTheProvider = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        provider.RawResponder = async (_, _) =>
        {
            reachedTheProvider.SetResult();
            await release.Task;
            return new LlmCompletion("""{"observations":[]}""", "Fake", "other-model");
        };

        var run = vm.RunAsync();
        await reachedTheProvider.Task;

        // Mid-flight: nothing from the previous model is still on screen.
        Assert.Empty(vm.Observations);
        Assert.False(vm.HasReport);
        Assert.Empty(vm.ReportHeader);

        release.SetResult();
        await run;
        Assert.True(vm.ReportIsEmpty);
    }

    [Fact]
    public async Task A_failed_run_leaves_no_report_from_the_previous_one()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));
        await vm.RunAsync();

        provider.RawResponder = (_, _) =>
            Task.FromException<LlmCompletion>(new LlmTransportException("The endpoint refused the request."));
        await vm.RunAsync();

        Assert.True(vm.HasError);
        Assert.False(vm.HasReport);
        Assert.Empty(vm.Observations);
    }

    /// <summary>Declining sends nothing, so it must also destroy nothing.</summary>
    [Fact]
    public async Task Declining_the_remote_confirmation_leaves_the_existing_report_alone()
    {
        var vm = NewViewModel(out var provider, Remote);
        vm.ConfirmRemoteSend = _ => Task.FromResult(true);
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));
        await vm.RunAsync();
        Assert.Equal(2, vm.Observations.Count);

        vm.ConfirmRemoteSend = _ => Task.FromResult(false);
        await vm.RunAsync();

        Assert.Equal(2, vm.Observations.Count);
        Assert.True(vm.HasReport);
        Assert.Equal(1, provider.CompleteCalls);
    }

    // ---- Staleness ----

    [Fact]
    public async Task Editing_the_chapter_marks_the_report_stale_without_discarding_it()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));

        await vm.RunAsync();
        Assert.False(vm.IsStale);

        vm.NotifyTextChanged(Chapter + " She shut the door.");
        Assert.True(vm.IsStale);
        Assert.True(vm.HasReport);          // still readable as history
        Assert.Equal(2, vm.Observations.Count);

        // Typing the edit back out again restores the report's subject, so it is current.
        vm.NotifyTextChanged(Chapter);
        Assert.False(vm.IsStale);

        await vm.RunAsync();
        Assert.False(vm.IsStale);
    }

    [AvaloniaFact]
    public async Task Editing_in_the_editor_stales_the_report()
    {
        var provider = new FakeLlmProvider
        {
            RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model")),
        };
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        await window.SetTextAndAnalyzeAsync(Chapter);

        await window.ViewModel.DiscourseReview.RunAsync();
        Assert.False(window.ViewModel.DiscourseReview.IsStale);

        var editor = window.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        window.KeyTextInput("More prose. ");

        Assert.True(window.ViewModel.DiscourseReview.IsStale);
    }

    /// <summary>
    /// Renders the report for real. The row template is where the observation text, the
    /// citations and the mark button live, and a binding typo there fails silently at
    /// runtime — the tab would simply come up blank after a call the user paid for.
    /// </summary>
    [AvaloniaFact]
    public async Task The_chapter_tab_renders_the_observations_and_their_citations()
    {
        var provider = new FakeLlmProvider
        {
            RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model")),
        };
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        await window.SetTextAndAnalyzeAsync(Chapter);

        var inspector = window.FindControl<TabControl>("Inspector")!;
        inspector.SelectedItem = window.FindControl<TabItem>("AiChapterTab")!;

        await window.ViewModel.DiscourseReview.RunAsync();

        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        var list = window.GetVisualDescendants().OfType<ItemsControl>()
            .First(c => c.Name == "ChapterObservations");
        list.UpdateLayout();

        var rendered = list.GetVisualDescendants().OfType<TextBlock>()
            .Select(t => t.Text ?? string.Empty).ToList();

        Assert.Contains(rendered, t => t.Contains("Over-explained themes"));
        Assert.Contains(rendered, t => t.Contains("names its own meaning"));
        Assert.Contains(rendered, t => t.Contains("the only argument she had left"));   // the citation
        Assert.Contains(list.GetVisualDescendants().OfType<Button>(),
            b => b.Content?.ToString() == "Mark considered — keeping");
    }

    // ---- The report is advisory: it touches nothing ----

    [AvaloniaFact]
    public async Task A_review_changes_neither_the_score_nor_the_findings()
    {
        var provider = new FakeLlmProvider
        {
            RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model")),
        };
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        await window.SetTextAndAnalyzeAsync(Chapter);
        var vm = window.ViewModel;

        var sdi = vm.Sdi;
        var findings = vm.Findings.Count;
        var visible = vm.VisibleFindings.Count;
        var highlights = window.Renderer.Ranges.Count;

        await vm.DiscourseReview.RunAsync();
        vm.DiscourseReview.ToggleKeep(vm.DiscourseReview.Observations[0]);

        Assert.Equal(sdi, vm.Sdi);
        Assert.Equal(findings, vm.Findings.Count);
        Assert.Equal(visible, vm.VisibleFindings.Count);
        Assert.Equal(highlights, window.Renderer.Ranges.Count);
    }

    // ---- "Considered — keeping" ----

    [Fact]
    public async Task Marking_an_observation_survives_a_re_run_that_cites_the_same_passage()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));

        await vm.RunAsync();
        vm.ToggleKeep(vm.Observations[0]);
        Assert.True(vm.Observations[0].IsKept);

        // A second run: the model re-words the note but quotes the same line, with different
        // capitalisation and punctuation around it. The writer already decided about this.
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion("""
            {"observations":[
              {"itemId":"disc.theme-overexplained",
               "observation":"A different sentence saying much the same thing.",
               "citations":["The keeping was the only argument she had left!"]}
            ]}
            """, "Fake", "fake-model"));

        await vm.RunAsync();

        Assert.Single(vm.Observations);
        Assert.True(vm.Observations[0].IsKept);
    }

    [Fact]
    public async Task An_observation_citing_different_prose_arrives_unmarked()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));

        await vm.RunAsync();
        vm.ToggleKeep(vm.Observations[0]);

        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion("""
            {"observations":[
              {"itemId":"disc.theme-overexplained",
               "observation":"A different passage moralizes.",
               "citations":["You kept it, her brother said."]}
            ]}
            """, "Fake", "fake-model"));

        await vm.RunAsync();

        // Same item, different prose: a new note about something the writer has not weighed.
        Assert.False(vm.Observations[0].IsKept);
    }

    [Fact]
    public async Task Marking_is_a_toggle()
    {
        var vm = NewViewModel(out var provider);
        provider.RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model"));
        await vm.RunAsync();

        vm.ToggleKeep(vm.Observations[0]);
        Assert.Single(vm.Annotations);
        Assert.Equal("Considered — keeping", vm.Observations[0].KeepLabel);

        vm.ToggleKeep(vm.Observations[0]);
        Assert.Empty(vm.Annotations);
        Assert.False(vm.Observations[0].IsKept);
    }

    [AvaloniaFact]
    public async Task Annotations_round_trip_through_the_sidecar()
    {
        var path = Path.Combine(_dir, "chapter.txt");
        await File.WriteAllTextAsync(path, Chapter, TestContext.Current.CancellationToken);

        var provider = new FakeLlmProvider
        {
            RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model")),
        };
        var first = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        first.Show();
        await first.OpenDocumentAsync(path);
        await first.ViewModel.DiscourseReview.RunAsync();
        first.ViewModel.DiscourseReview.ToggleKeep(first.ViewModel.DiscourseReview.Observations[1]);

        // The sidecar write is asynchronous. This test used to read the file straight after
        // and pass on the strength of the write happening to be quick — the same shape as the
        // shutdown race, and it broke the moment the write grew a lock and a rename.
        await first.FlushPendingWritesAsync();

        var sidecar = await DismissalStore.LoadDocumentAsync(path);
        var stored = Assert.Single(sidecar.DiscourseKept);
        Assert.Equal("disc.plot-tidiness", stored.ItemId);

        // A fresh window, as after a restart: the mark is applied to the next report.
        await first.QuitAsync();
        var second = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        second.Show();
        await second.OpenDocumentAsync(path);
        Assert.Single(second.ViewModel.DiscourseReview.Annotations);

        await second.ViewModel.DiscourseReview.RunAsync();
        Assert.False(second.ViewModel.DiscourseReview.Observations[0].IsKept);
        Assert.True(second.ViewModel.DiscourseReview.Observations[1].IsKept);
    }

    [AvaloniaFact]
    public async Task Annotations_and_dismissals_share_the_sidecar_without_erasing_each_other()
    {
        var path = Path.Combine(_dir, "shared.txt");
        await File.WriteAllTextAsync(path, Chapter, TestContext.Current.CancellationToken);

        var provider = new FakeLlmProvider
        {
            RawResponder = (_, _) => Task.FromResult(new LlmCompletion(TwoObservations, "Fake", "fake-model")),
        };
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        await window.OpenDocumentAsync(path);

        await window.ViewModel.DiscourseReview.RunAsync();
        window.ViewModel.DiscourseReview.ToggleKeep(window.ViewModel.DiscourseReview.Observations[0]);

        window.PlaceCaretAt(window.Renderer.Ranges[0].Finding.Start + 1);
        await window.DismissSelectedAsync();

        var sidecar = await DismissalStore.LoadDocumentAsync(path);
        Assert.Single(sidecar.DiscourseKept);
        Assert.Single(sidecar.Dismissed);
    }

    [Fact]
    public void Opening_another_document_clears_the_report()
    {
        var provider = new FakeLlmProvider();
        var vm = new MainViewModel(new AnalysisService(), provider.AsService());

        vm.SetOpenFile(Path.Combine(_dir, "next.txt"), DocumentEncoding.Utf8);

        Assert.False(vm.DiscourseReview.HasReport);
        Assert.Empty(vm.DiscourseReview.Observations);
    }

    // ---- Checklist plumbing ----

    [Fact]
    public void The_checklist_comes_from_the_packs()
    {
        var provider = new FakeLlmProvider();
        var vm = new MainViewModel(new AnalysisService(), provider.AsService());

        Assert.Equal(8, vm.DiscourseReview.Checklist.Count);
        Assert.True(vm.DiscourseReview.HasChecklist);
    }

    [Fact]
    public async Task With_no_checklist_the_review_cannot_run_and_sends_nothing()
    {
        var provider = new FakeLlmProvider();
        var vm = new DiscourseReviewViewModel(provider.AsService(), [], new DocumentSession());
        vm.NotifyTextChanged(Chapter);

        Assert.False(vm.HasChecklist);
        Assert.False(vm.CanRun);

        await vm.RunAsync();
        Assert.Equal(0, provider.CompleteCalls);
    }

    [Fact]
    public async Task An_empty_document_is_not_sent()
    {
        var vm = NewViewModel(out var provider);
        vm.NotifyTextChanged("   ");

        Assert.False(vm.CanRun);
        await vm.RunAsync();

        Assert.Equal(0, provider.CompleteCalls);
        Assert.True(vm.HasError);
    }
}
