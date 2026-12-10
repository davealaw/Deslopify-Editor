using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>The highlight layer: findings become anchor-tracked ranges that survive edits (SPEC §8.2).</summary>
public class HighlightTests
{
    private const string SlopText =
        "As an AI language model, I cannot verify this. Let us delve into the myriad factors.";

    [AvaloniaFact]
    public async Task Analysis_produces_highlight_ranges_over_the_matched_text()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);

        Assert.NotEmpty(window.Renderer.Ranges);
        var editor = window.FindControl<TextEditor>("Editor")!;
        foreach (var range in window.Renderer.Ranges)
        {
            Assert.True(range.IsValid);
            var covered = editor.Document.GetText(range.Start.Offset, range.Length);
            Assert.Equal(range.Finding.MatchedText, covered);
        }
    }

    [AvaloniaFact]
    public async Task Highlights_shift_when_text_is_inserted_before_them()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);

        var editor = window.FindControl<TextEditor>("Editor")!;
        var range = window.Renderer.Ranges[0];
        var before = range.Start.Offset;
        var covered = editor.Document.GetText(range.Start.Offset, range.Length);

        editor.Document.Insert(0, "PREFIX. ");

        Assert.True(range.Start.Offset > before);
        Assert.Equal(covered, editor.Document.GetText(range.Start.Offset, range.Length));
    }

    [AvaloniaFact]
    public async Task Deleting_a_highlighted_span_invalidates_its_range_without_crashing()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);

        var editor = window.FindControl<TextEditor>("Editor")!;
        var range = window.Renderer.Ranges[0];
        editor.Document.Remove(range.Start.Offset, range.Length);

        Assert.False(range.IsValid);
    }

    [AvaloniaFact]
    public async Task Editing_marks_stale_and_reanalysis_clears_it()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);
        Assert.False(window.ViewModel.IsStale);

        var editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Insert(0, "New sentence here. ");
        Assert.True(window.ViewModel.IsStale);

        await window.SetTextAndAnalyzeAsync(editor.Document.Text);
        Assert.False(window.ViewModel.IsStale);
    }

    [AvaloniaFact]
    public async Task Document_level_findings_are_scored_but_never_highlighted()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        // Repetitive text trips vocab-diversity, which reports a zero-length document finding.
        await window.SetTextAndAnalyzeAsync(
            string.Join(" ", Enumerable.Repeat("the system checks the data and the system stores the data", 12)) + ".");

        Assert.Contains(window.ViewModel.Findings, f => f.IsDocumentLevel);
        Assert.DoesNotContain(window.Renderer.Ranges, r => r.Finding.IsDocumentLevel);
    }

    // ---- Filtering after an edit, before re-analysis ----

    [AvaloniaFact]
    public async Task Dismissing_after_an_edit_removes_the_highlight()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);
        var editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Insert(0, "New sentence here. ");
        var range = window.Renderer.Ranges[0];
        var target = range.Finding;
        var covered = editor.Document.GetText(range.Start.Offset, range.Length);

        window.PlaceCaretAt(range.Start.Offset + 1);
        window.ViewModel.DismissSelected();

        Assert.DoesNotContain(window.Renderer.Ranges, r => r.Finding == target);

        // Restoring while still stale brings it back over the same words, not the old offsets.
        window.ViewModel.RestoreAllDismissed();
        var restored = Assert.Single(window.Renderer.Ranges, r => r.Finding == target);
        Assert.Equal(covered, editor.Document.GetText(restored.Start.Offset, restored.Length));
    }
}
