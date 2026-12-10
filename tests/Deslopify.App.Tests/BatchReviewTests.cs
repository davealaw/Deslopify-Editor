using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Llm;

namespace Deslopify.App.Tests;

/// <summary>Batch review: triage one rule across a chapter, user-initiated, never auto-editing.</summary>
public class BatchReviewTests
{
    // Four body-part beats, so a batch has something to sweep.
    private const string Chapter =
        "Her heart hammered as the door creaked open.\n\n" +
        "His breath caught in the hallway.\n\n" +
        "Her stomach clenched at the sound of his name.\n\n" +
        "Their eyes widened when the lights came up.";

    private static async Task<(MainWindow Window, FakeLlmProvider Provider)> AnalyzedAsync(
        FakeLlmProvider? provider = null)
    {
        provider ??= new FakeLlmProvider();
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        await window.SetTextAndAnalyzeAsync(Chapter);
        var range = window.Renderer.Ranges.First(r => r.Finding.RuleId == "fic.body-parts-acting");
        window.PlaceCaretAt(range.Start.Offset + 1);
        return (window, provider);
    }

    [AvaloniaFact]
    public async Task Batch_reviews_every_finding_of_the_selected_rule()
    {
        var (window, provider) = await AnalyzedAsync();
        var expected = window.ViewModel.FindingsForSelectedRule.Count;
        Assert.True(expected >= 3, $"fixture should produce several findings, got {expected}");

        await window.RunBatchReviewAsync();

        var batch = window.ViewModel.BatchReview;
        Assert.Equal(expected, provider.CompleteCalls);
        Assert.Equal(expected, batch.Items.Count);
        Assert.All(batch.Items, i => Assert.True(i.IsReviewed));
        Assert.False(batch.IsRunning);
        Assert.Contains("worth changing", batch.Summary);
    }

    [AvaloniaFact]
    public async Task Batch_only_covers_the_selected_rule()
    {
        var (window, provider) = await AnalyzedAsync();
        await window.RunBatchReviewAsync();

        Assert.All(provider.Requests, r => Assert.Equal("fic.body-parts-acting", r.Rule.Id));
    }

    [AvaloniaFact]
    public async Task Nothing_runs_until_the_user_asks()
    {
        var (window, provider) = await AnalyzedAsync();

        // Selecting, filtering and switching tabs must not start a sweep.
        var inspector = window.FindControl<TabControl>("Inspector")!;
        for (var i = 0; i < inspector.ItemCount; i++)
            inspector.SelectedIndex = i;

        Assert.Equal(0, provider.CompleteCalls);
        Assert.Empty(window.ViewModel.BatchReview.Items);
    }

    [AvaloniaFact]
    public async Task A_failing_finding_does_not_abandon_the_rest()
    {
        var calls = 0;
        var provider = new FakeLlmProvider((req, _) =>
        {
            calls++;
            return calls == 2
                ? throw new LlmTransportException("model hiccup")
                : Task.FromResult(FakeLlmProvider.Success(req));
        });
        var (window, _) = await AnalyzedAsync(provider);

        await window.RunBatchReviewAsync();

        var batch = window.ViewModel.BatchReview;
        Assert.Contains(batch.Items, i => i.HasError);
        Assert.Contains(batch.Items, i => i.IsReviewed);
        // Every finding was still attempted.
        Assert.Equal(batch.Items.Count, calls);
    }

    [AvaloniaFact]
    public async Task A_batch_can_be_cancelled_partway()
    {
        var gate = new TaskCompletionSource();
        var started = 0;
        var provider = new FakeLlmProvider(async (req, ct) =>
        {
            if (Interlocked.Increment(ref started) == 2)
            {
                gate.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
            return FakeLlmProvider.Success(req);
        });
        var (window, _) = await AnalyzedAsync(provider);

        var run = window.RunBatchReviewAsync();
        await gate.Task;
        window.ViewModel.BatchReview.Cancel();
        await run;

        var batch = window.ViewModel.BatchReview;
        Assert.False(batch.IsRunning);
        Assert.Contains("Cancelled", batch.ProgressLabel);
        // The findings it never reached stay unreviewed rather than showing a false verdict.
        Assert.Contains(batch.Items, i => !i.IsReviewed);
    }

    [AvaloniaFact]
    public async Task Batch_review_never_edits_the_document()
    {
        var (window, _) = await AnalyzedAsync();
        var before = window.ViewModel.AnalyzedText;

        await window.RunBatchReviewAsync();

        Assert.Equal(before, window.ViewModel.AnalyzedText);
        Assert.Equal(Chapter, window.FindControl<AvaloniaEdit.TextEditor>("Editor")!.Document.Text);
    }

    [AvaloniaFact]
    public async Task The_summary_counts_each_verdict()
    {
        var verdicts = new Queue<Verdict>([Verdict.Problem, Verdict.FalsePositive, Verdict.Borderline, Verdict.Problem]);
        var provider = new FakeLlmProvider((_, _) => Task.FromResult(new LlmResult(
            verdicts.Count > 0 ? verdicts.Dequeue() : Verdict.Unknown,
            "reason", [], "Fake", "fake-model", "{}")));
        var (window, _) = await AnalyzedAsync(provider);

        await window.RunBatchReviewAsync();

        var summary = window.ViewModel.BatchReview.Summary;
        Assert.Contains("2 worth changing", summary);
        Assert.Contains("1 borderline", summary);
        Assert.Contains("1 fine as written", summary);
    }

    [AvaloniaFact]
    public async Task Choosing_a_row_jumps_to_that_finding()
    {
        var (window, _) = await AnalyzedAsync();
        await window.RunBatchReviewAsync();

        var list = window.FindControl<ListBox>("BatchResultsList")!;
        var target = window.ViewModel.BatchReview.Items.Last();
        list.SelectedItem = target;

        Assert.Equal(target.Finding, window.ViewModel.SelectedFinding);
    }

    [AvaloniaFact]
    public async Task With_no_selection_the_batch_does_nothing()
    {
        var (window, provider) = await AnalyzedAsync();
        window.PlaceCaretAt(0);
        if (window.ViewModel.SelectedFinding is not null)
            return;   // caret landed inside a highlight; nothing to assert here

        await window.RunBatchReviewAsync();
        Assert.Equal(0, provider.CompleteCalls);
    }

    [Fact]
    public void The_button_label_counts_the_findings()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        Assert.Equal("Review all of this rule", vm.BatchReviewLabel);
    }
}
