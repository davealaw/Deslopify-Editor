using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.App.Tests;

/// <summary>
/// No LLM path may transmit text from a document the writer has closed.
///
/// This bug class has now appeared three times: the AI tab in Phase 3 (fixed at that tab),
/// the AI Sweep (found in review — the previous manuscript sent after a file switch), and the
/// chapter review's confirmation, which asks about one document and could send another. Each
/// fix was local to its site, so the next feature inherited the bug rather than the fix.
///
/// What is tested here is therefore the SHARED mechanism, not three symptoms:
/// <see cref="DocumentSession"/> issues a token, every <see cref="LlmService"/> send takes one
/// as its first argument, and a token from a superseded document throws. A fourth feature
/// cannot be written without confronting it, because it will not compile without a token.
/// </summary>
public class StaleDocumentSendTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-stale").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string FirstDocument =
        "The room was quiet before it happened.\n\n" +
        "Her heart hammered as the door creaked open. She waited.\n\n" +
        "Outside, the rain kept on as it had all week.";

    private const string SecondDocument =
        "A different chapter, about a different thing.\n\n" +
        "His pulse thundered as the gate swung wide. He lingered.\n\n" +
        "Above, the clouds held their weather in reserve.";

    private static Rule AnyRule => RulePackLoader.LoadEmbedded("general").Rules[0];

    private static Finding AnyFinding(Rule rule, int start = 0) =>
        new(rule.Id, start, 5, "quiet", null, Severity.Minor);

    private string WriteFile(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static MainWindow NewWindow(out FakeLlmProvider provider)
    {
        provider = new FakeLlmProvider();
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        return window;
    }

    // ---- The mechanism ----

    [Fact]
    public void A_token_stops_being_current_when_the_document_is_replaced()
    {
        var session = new DocumentSession();
        var token = session.Capture();
        Assert.True(token.IsCurrent);

        session.Begin();

        Assert.False(token.IsCurrent);
        Assert.True(session.Capture().IsCurrent);
    }

    /// <summary>Editing is not a document change: the same manuscript, further along.</summary>
    [Fact]
    public void Editing_does_not_invalidate_a_token()
    {
        var session = new DocumentSession();
        var token = session.Capture();

        session.SetText("Something entirely different, typed in.");

        Assert.True(token.IsCurrent);
    }

    /// <summary>A token nobody set is not a licence to send. Default must mean "no".</summary>
    [Fact]
    public void A_default_token_is_never_current()
    {
        Assert.False(default(DocumentToken).IsCurrent);
        Assert.Throws<StaleDocumentException>(default(DocumentToken).EnsureCurrent);
    }

    [Fact]
    public async Task The_service_refuses_a_stale_token_before_it_builds_a_request()
    {
        var provider = new FakeLlmProvider();
        var service = provider.AsService();
        var session = new DocumentSession();
        var token = session.Capture();
        session.Begin();

        var rule = AnyRule;

        await Assert.ThrowsAsync<StaleDocumentException>(() => service.ReviewChapterAsync(
            token, [], FirstDocument, CancellationToken.None));

        await Assert.ThrowsAsync<StaleDocumentException>(() => service.AnalyzeFindingAsync(
            token, rule, AnyFinding(rule), FirstDocument, CancellationToken.None));

        Assert.Equal(0, provider.CompleteCalls);
    }

    // ---- The three features ----

    /// <summary>
    /// The reported failure, end to end: select a finding in one manuscript, open another,
    /// then press the sweep. The prose of the closed document must not reach the provider.
    /// </summary>
    [AvaloniaFact]
    public async Task The_ai_sweep_sends_nothing_after_the_document_is_switched()
    {
        var window = NewWindow(out var provider);
        await window.OpenDocumentAsync(WriteFile("first.txt", FirstDocument));
        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
        Assert.NotNull(window.ViewModel.SelectedFinding);

        await window.OpenDocumentAsync(WriteFile("second.txt", SecondDocument));
        await window.RunBatchReviewAsync();

        Assert.DoesNotContain(provider.Requests, r => r.Context.Contains("Her heart hammered"));
    }

    /// <summary>
    /// The narrower version: a sweep already under way when the buffer is replaced stops
    /// instead of working through the rest of a manuscript that is no longer open.
    /// </summary>
    [Fact]
    public async Task A_sweep_in_progress_stops_when_the_document_is_replaced()
    {
        var session = new DocumentSession();

        // The buffer is replaced the instant the first request is served.
        var provider = new FakeLlmProvider((request, _) =>
        {
            session.Begin();
            return Task.FromResult(FakeLlmProvider.Success(request));
        });

        var batch = new BatchReviewViewModel(provider.AsService());
        var rule = AnyRule;
        var findings = Enumerable.Range(0, 4).Select(i => AnyFinding(rule, i)).ToArray();

        await batch.RunAsync(session.Capture(), rule, findings, FirstDocument);

        Assert.Equal(1, provider.CompleteCalls);
        Assert.Contains("a different document", batch.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_sweep_prepared_against_a_closed_document_sends_nothing_at_all()
    {
        var provider = new FakeLlmProvider();
        var session = new DocumentSession();
        var batch = new BatchReviewViewModel(provider.AsService());

        var rule = AnyRule;
        var token = session.Capture();
        session.Begin();

        await batch.RunAsync(token, rule, [AnyFinding(rule)], FirstDocument);

        Assert.Equal(0, provider.CompleteCalls);
    }

    /// <summary>
    /// The AI tab's Phase 3 fix cleared its state when the FINDINGS changed. The token covers
    /// what that fix did not: state surviving because the new document happens to produce an
    /// equal-looking finding.
    /// </summary>
    [AvaloniaFact]
    public async Task The_ai_tab_sends_nothing_about_a_closed_document()
    {
        var window = NewWindow(out var provider);
        await window.OpenDocumentAsync(WriteFile("first.txt", FirstDocument));
        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);

        await window.OpenDocumentAsync(WriteFile("second.txt", SecondDocument));
        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        Assert.DoesNotContain(provider.Requests, r => r.Context.Contains("Her heart hammered"));
    }

    /// <summary>
    /// The chapter review confirms a REMOTE send by naming the provider and the word count.
    /// The writer answers a question about one manuscript; if the buffer changes while the
    /// dialog is open, that answer does not transfer to the next one.
    /// </summary>
    [Fact]
    public async Task A_remote_confirmation_does_not_carry_over_to_a_different_document()
    {
        var provider = new FakeLlmProvider();
        var service = provider.AsService();
        service.Configure(new LlmConfiguration(
            Deslopify.Llm.ProviderKind.Custom, "https://api.example.com/v1", "big", null, 180, "fiction"));

        var session = new DocumentSession();
        var checklist = DiscourseChecklist.From([RulePackLoader.LoadEmbedded("fiction")]);
        var review = new DiscourseReviewViewModel(service, checklist, session);
        review.NotifyTextChanged(FirstDocument);

        // The writer says yes — and while the dialog was up, another document was opened.
        review.ConfirmRemoteSend = _ =>
        {
            session.Begin();
            return Task.FromResult(true);
        };

        await review.RunAsync();

        Assert.Equal(0, provider.CompleteCalls);
        Assert.Contains("changed", review.Error, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Findings and the text they describe are dropped AT the switch, not when the incoming
    /// analysis happens to finish. If the new analysis is slow, cancelled, or never runs, the
    /// window would otherwise be holding the previous document's prose ready to be sent.
    /// </summary>
    [Fact]
    public async Task The_previous_documents_text_is_gone_before_the_new_one_is_analyzed()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        await vm.AnalyzeAsync(FirstDocument);
        Assert.NotEmpty(vm.Findings);

        vm.SetOpenFile(Path.Combine(_dir, "next.txt"), DocumentEncoding.Utf8);

        Assert.Empty(vm.Findings);
        Assert.Empty(vm.AnalyzedText);
        Assert.Null(vm.SelectedFinding);
        Assert.Equal(0, vm.WordCount);
    }
}
