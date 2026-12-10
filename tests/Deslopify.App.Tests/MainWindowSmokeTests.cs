using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

public class MainWindowSmokeTests
{
    [AvaloniaFact]
    public void Window_shows_the_spec_layout()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();

        Assert.NotNull(window.FindControl<TextEditor>("Editor"));
        Assert.NotNull(window.FindControl<Button>("ReanalyzeButton"));
        Assert.NotNull(window.FindControl<TextBlock>("StatusBarText"));

        var inspector = window.FindControl<TabControl>("Inspector");
        Assert.NotNull(inspector);

        // SPEC §8.5: the offline tabs come first and the LLM-backed ones last, so the strip's
        // two rows ARE the offline/AI boundary rather than wherever the width ran out.
        var labels = inspector.Items.OfType<TabItem>().Select(TabLabel).ToList();
        Assert.Equal(
            ["Rule", "Findings", "Settings", "Sentence", "Sweep", "Chapter"], labels);

        // Every tab that reaches a provider says so in words, not only in a colour: on screen
        // by the label its row shares, and to a screen reader in its own name.
        var aiTabs = inspector.Items.OfType<TabItem>().Where(t => t.Classes.Contains("ai")).ToList();
        Assert.Equal(3, aiTabs.Count);
        Assert.All(aiTabs, t => Assert.Equal($"AI: {TabLabel(t)}", AutomationProperties.GetName(t)));

        window.UpdateLayout();
        var rowLabel = window.FindControl<TextBlock>("AiRowLabel")!;
        Assert.Equal("AI", rowLabel.Text);
        Assert.True(rowLabel.IsEffectivelyVisible);

        var end = rowLabel.TranslatePoint(new Point(rowLabel.Bounds.Width, 0), window)!.Value;
        Assert.All(aiTabs, t =>
        {
            var start = t.TranslatePoint(default, window)!.Value;
            Assert.True(start.X >= end.X, $"{TabLabel(t)} covers the AI label");
            Assert.InRange(end.Y, start.Y, start.Y + t.Bounds.Height);
        });
    }

    /// <summary>
    /// The AI tabs carry composed headers (glyph plus label), so the label is the longest
    /// TextBlock in the header rather than the header itself.
    /// </summary>
    internal static string TabLabel(TabItem tab) => tab.Header switch
    {
        string text => text,
        Panel panel => panel.Children.OfType<TextBlock>()
            .Select(t => t.Text ?? string.Empty)
            .OrderByDescending(t => t.Length)
            .FirstOrDefault() ?? string.Empty,
        _ => string.Empty,
    };

    [AvaloniaFact]
    public void Status_bar_binds_to_the_view_model()
    {
        var viewModel = new MainViewModel();
        var window = new MainWindow(viewModel);
        window.Show();

        viewModel.WordCount = 1234;
        viewModel.Sdi = 42;
        viewModel.UpdateStatus();

        var status = window.FindControl<TextBlock>("StatusBarText")!;
        Assert.Contains("1,234 words", status.Text);
        // Spelled out rather than "SDI 42": the acronym lives in the explanation popover.
        Assert.Contains("slop density 42", status.Text);
        Assert.DoesNotContain("SDI", status.Text, StringComparison.Ordinal);
    }
}
