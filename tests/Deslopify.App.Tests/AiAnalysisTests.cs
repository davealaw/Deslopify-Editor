using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Llm;

namespace Deslopify.App.Tests;

/// <summary>The AI Analysis tab: on-demand only, cancellable, cached, and never crashing.</summary>
public class AiAnalysisTests
{
    private const string SlopText =
        "The room was quiet before it happened.\n\n" +
        "Her heart hammered as the door creaked open. She waited.\n\n" +
        "Outside, the rain kept on as it had all week.";

    private static async Task<(MainWindow Window, FakeLlmProvider Provider)> AnalyzedAsync(
        FakeLlmProvider? provider = null)
    {
        provider ??= new FakeLlmProvider();
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);
        return (window, provider);
    }

    private static void SelectFirstFinding(MainWindow window) =>
        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);

    [AvaloniaFact]
    public async Task Selecting_a_finding_prepares_the_tab_without_calling_the_model()
    {
        var (window, provider) = await AnalyzedAsync();
        SelectFirstFinding(window);

        var ai = window.ViewModel.AiAnalysis;
        Assert.True(ai.HasSelection);
        Assert.False(ai.HasResult);
        Assert.Equal(0, provider.CompleteCalls);
        Assert.Contains("—", ai.TargetDescription);
    }

    [AvaloniaFact]
    public async Task Analyze_returns_a_verdict_reasoning_and_rewrites()
    {
        var (window, provider) = await AnalyzedAsync();
        SelectFirstFinding(window);

        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        var ai = window.ViewModel.AiAnalysis;
        Assert.Equal(1, provider.CompleteCalls);
        Assert.True(ai.HasResult);
        Assert.Equal("Problem here", ai.VerdictLabel);
        Assert.Contains("stock beat", ai.Reasoning);
        Assert.Equal(2, ai.Rewrites.Count);
        Assert.Contains("Fake", ai.ProviderLabel);
        Assert.False(ai.IsBusy);
        Assert.False(ai.HasError);
    }

    [AvaloniaFact]
    public async Task The_request_carries_the_rule_doc_and_surrounding_paragraphs()
    {
        var (window, provider) = await AnalyzedAsync();
        SelectFirstFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        var request = Assert.Single(provider.Requests);
        Assert.False(string.IsNullOrWhiteSpace(request.Rule.Doc.WhenItsFine));
        Assert.Contains(request.Finding.MatchedText, request.Context);
        Assert.Equal("fiction", request.GenreHint);
        // Context is the paragraph plus neighbours, not the whole document.
        Assert.Contains("The room was quiet", request.Context);
    }

    [AvaloniaFact]
    public async Task Results_are_cached_per_finding_and_not_re_requested()
    {
        var (window, provider) = await AnalyzedAsync();
        SelectFirstFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();
        Assert.Equal(1, provider.CompleteCalls);

        // Move away and back: the cached verdict returns with no second call.
        window.PlaceCaretAt(0);
        SelectFirstFinding(window);

        Assert.True(window.ViewModel.AiAnalysis.HasResult);
        Assert.True(window.ViewModel.AiAnalysis.IsFromCache);
        Assert.Contains("cached", window.ViewModel.AiAnalysis.ProviderLabel);
        Assert.Equal(1, provider.CompleteCalls);
    }

    [AvaloniaFact]
    public async Task Editing_the_surrounding_text_invalidates_the_cached_verdict()
    {
        var (window, provider) = await AnalyzedAsync();
        SelectFirstFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();
        Assert.Equal(1, provider.CompleteCalls);

        // Change the passage and re-analyze; the old judgement described text that is gone.
        await window.SetTextAndAnalyzeAsync(
            SlopText.Replace("She waited.", "She waited, counting the seconds off on her fingers."));
        SelectFirstFinding(window);

        Assert.False(window.ViewModel.AiAnalysis.HasResult);
        Assert.Equal(1, provider.CompleteCalls);   // still not called implicitly
    }

    [AvaloniaFact]
    public async Task A_transport_failure_is_shown_not_thrown()
    {
        var provider = new FakeLlmProvider((_, _) =>
            throw new LlmTransportException("Could not reach http://localhost:11434/v1 — connection refused"));
        var (window, _) = await AnalyzedAsync(provider);
        SelectFirstFinding(window);

        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        var ai = window.ViewModel.AiAnalysis;
        Assert.True(ai.HasError);
        Assert.Contains("connection refused", ai.Error);
        Assert.False(ai.HasResult);
        Assert.False(ai.IsBusy);
    }

    [AvaloniaFact]
    public async Task A_malformed_response_shows_the_raw_text_for_inspection()
    {
        var provider = new FakeLlmProvider((_, _) =>
            throw new LlmResponseFormatException("No JSON object was found.", "I think it's fine, honestly."));
        var (window, _) = await AnalyzedAsync(provider);
        SelectFirstFinding(window);

        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        Assert.True(window.ViewModel.AiAnalysis.HasError);
        Assert.Contains("honestly", window.ViewModel.AiAnalysis.RawResponse);
    }

    [AvaloniaFact]
    public async Task An_unexpected_provider_bug_does_not_escape()
    {
        var provider = new FakeLlmProvider((_, _) => throw new InvalidOperationException("boom"));
        var (window, _) = await AnalyzedAsync(provider);
        SelectFirstFinding(window);

        await window.ViewModel.AiAnalysis.AnalyzeAsync();   // must not throw

        Assert.Contains("Unexpected error", window.ViewModel.AiAnalysis.Error);
        Assert.False(window.ViewModel.AiAnalysis.IsBusy);
    }

    [AvaloniaFact]
    public async Task A_call_can_be_cancelled_and_leaves_the_tab_idle()
    {
        var gate = new TaskCompletionSource();
        var provider = new FakeLlmProvider(async (_, ct) =>
        {
            gate.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return FakeLlmProvider.Success(null!);
        });
        var (window, _) = await AnalyzedAsync(provider);
        SelectFirstFinding(window);

        var call = window.ViewModel.AiAnalysis.AnalyzeAsync();
        await gate.Task;
        Assert.True(window.ViewModel.AiAnalysis.IsBusy);

        window.ViewModel.AiAnalysis.Cancel();
        await call;

        Assert.False(window.ViewModel.AiAnalysis.IsBusy);
        Assert.False(window.ViewModel.AiAnalysis.HasResult);
    }

    [AvaloniaFact]
    public async Task Changing_selection_clears_the_previous_result()
    {
        var (window, _) = await AnalyzedAsync();
        SelectFirstFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();
        Assert.True(window.ViewModel.AiAnalysis.HasResult);

        window.PlaceCaretAt(0);   // outside every highlight
        if (!window.ViewModel.AiAnalysis.HasSelection)
            Assert.False(window.ViewModel.AiAnalysis.HasResult);
    }

    [AvaloniaFact]
    public async Task Analyze_does_nothing_when_no_finding_is_selected()
    {
        var (window, provider) = await AnalyzedAsync();
        window.ViewModel.AiAnalysis.Clear();

        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        Assert.Equal(0, provider.CompleteCalls);
        Assert.False(window.ViewModel.AiAnalysis.HasResult);
    }

    [AvaloniaFact]
    public async Task Applying_a_rewrite_replaces_the_sentence_and_undoes_cleanly()
    {
        var (window, provider) = await AnalyzedAsync();
        var editor = window.FindControl<TextEditor>("Editor")!;
        SelectFirstFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        var before = editor.Document.Text;
        var callsBefore = provider.CompleteCalls;
        var rewrite = window.ViewModel.AiAnalysis.Rewrites[0];

        window.ApplyRewrite(rewrite);

        Assert.NotEqual(before, editor.Document.Text);
        Assert.Contains(rewrite, editor.Document.Text);
        // The whole sentence goes, not just the flagged phrase.
        Assert.DoesNotContain("Her heart hammered as the door creaked open.", editor.Document.Text);
        // Applying an edit must never contact the model.
        Assert.Equal(callsBefore, provider.CompleteCalls);

        editor.Undo();
        Assert.Equal(before, editor.Document.Text);
    }

    [AvaloniaFact]
    public async Task Applying_a_rewrite_after_edits_still_targets_the_right_sentence()
    {
        var (window, _) = await AnalyzedAsync();
        var editor = window.FindControl<TextEditor>("Editor")!;
        SelectFirstFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        // Push every offset forward; the live anchor must still find the sentence.
        editor.Document.Insert(0, "A brand new opening paragraph.\n\n");

        window.ApplyRewrite("She counted the creaks and reached for the bat.");

        Assert.Contains("A brand new opening paragraph.", editor.Document.Text);
        Assert.Contains("She counted the creaks and reached for the bat.", editor.Document.Text);
        Assert.DoesNotContain("Her heart hammered", editor.Document.Text);
    }

    private static async Task<(MainWindow Window, TextEditor Editor)> SelectedAsync(string text, string matched)
    {
        var (window, _) = await AnalyzedAsync();
        await window.SetTextAndAnalyzeAsync(text);
        var range = window.Renderer.Ranges.First(r => r.Finding.MatchedText.Contains(matched, StringComparison.Ordinal));
        window.PlaceCaretAt(range.Start.Offset + 1);
        Assert.Equal(range.Finding, window.ViewModel.SelectedFinding);
        return (window, window.FindControl<TextEditor>("Editor")!);
    }

    [AvaloniaFact]
    public async Task A_rewrite_replaces_every_sentence_the_finding_touches()
    {
        var (window, editor) = await SelectedAsync(
            "She read it twice. It's not a story. It's a warning. Then she slept.", "story");

        window.ApplyRewrite("The thing reads as a warning.");

        Assert.Equal("She read it twice. The thing reads as a warning. Then she slept.", editor.Document.Text);
    }

    [AvaloniaTheory]
    [InlineData("# Chapter One\n")]
    [InlineData("Chapter One\n")]
    public async Task A_rewrite_leaves_the_heading_above_the_sentence_alone(string heading)
    {
        var (window, editor) = await SelectedAsync(
            heading + "Her heart hammered as the door creaked open. She waited.", "heart hammered");

        window.ApplyRewrite("She froze.");

        Assert.Equal(heading + "She froze. She waited.", editor.Document.Text);
    }

    [AvaloniaFact]
    public async Task A_rewrite_replaces_the_whole_of_a_hard_wrapped_sentence()
    {
        var (window, editor) = await SelectedAsync(
            "The night was long and she had been listening for hours when at last\n"
            + "her heart hammered as the door creaked open. She waited.", "heart hammered");

        window.ApplyRewrite("She froze.");

        Assert.Equal("She froze. She waited.", editor.Document.Text);
    }
}
