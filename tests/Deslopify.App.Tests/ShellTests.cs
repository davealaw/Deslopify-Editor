using Deslopify.Llm;
using Deslopify.App.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// The window shell: the heading over the manuscript, the "N of M" counter between previous
/// and next, and the rail's theme button.
/// </summary>
public class ShellTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-shell").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static MainWindow NewWindow()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        return window;
    }

    private static void Press(MainWindow window, string name) =>
        window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public void The_rail_is_headed_by_the_app_icon()
    {
        var window = NewWindow();
        window.Show();

        var mark = window.FindControl<Image>("AppMark");

        Assert.NotNull(mark);
        Assert.NotNull(mark.Source);
        Assert.True(mark.IsEffectivelyVisible);
        Assert.Equal(new Size(44, 44), mark.Bounds.Size);
    }

    [AvaloniaFact]
    public async Task The_counter_follows_previous_and_next()
    {
        var window = NewWindow();
        await window.OpenExampleAsync();
        var total = window.ViewModel.VisibleFindings.Count(f => !f.Finding.IsDocumentLevel);

        Assert.Equal($"– of {total}", window.ViewModel.FindingPosition);

        Press(window, "NextFindingButton");
        Assert.Equal($"1 of {total}", window.ViewModel.FindingPosition);

        Press(window, "NextFindingButton");
        Assert.Equal($"2 of {total}", window.ViewModel.FindingPosition);

        Press(window, "PrevFindingButton");
        Assert.Equal($"1 of {total}", window.ViewModel.FindingPosition);

        await window.FlushPendingWritesAsync();
    }

    /// <summary>Lifecycle: the count belongs to one document and must not outlive it.</summary>
    [AvaloniaFact]
    public async Task Opening_another_document_drops_the_counter_and_renames_the_heading()
    {
        var window = NewWindow();
        await window.OpenExampleAsync();
        Press(window, "NextFindingButton");
        Assert.Equal("The Lighthouse", window.ViewModel.HeadingTitle);
        Assert.Equal("example-chapter.md", window.ViewModel.HeadingFileName);

        var path = Path.Combine(_dir, "chapter-two.txt");
        File.WriteAllText(path, "She walked home.");
        await window.OpenDocumentAsync(path);

        Assert.Equal("chapter-two", window.ViewModel.HeadingTitle);
        Assert.Equal("chapter-two.txt", window.ViewModel.HeadingFileName);
        Assert.Equal("–", window.ViewModel.FindingPosition);

        await window.FlushPendingWritesAsync();
    }

    /// <summary>Failure path: a file that cannot be read must not rename what is on screen.</summary>
    [AvaloniaFact]
    public async Task A_file_that_cannot_be_opened_leaves_the_heading_and_counter_alone()
    {
        var window = NewWindow();
        await window.OpenExampleAsync();
        Press(window, "NextFindingButton");
        var position = window.ViewModel.FindingPosition;

        await window.OpenDocumentAsync(Path.Combine(_dir, "no-such-file.txt"));

        Assert.Equal("The Lighthouse", window.ViewModel.HeadingTitle);
        Assert.Equal(position, window.ViewModel.FindingPosition);

        await window.FlushPendingWritesAsync();
    }

    [AvaloniaFact]
    public async Task The_manuscript_keeps_a_readable_measure_in_a_wide_window()
    {
        var window = NewWindow();
        window.Width = 1700;
        await window.OpenExampleAsync();
        window.UpdateLayout();

        var editor = window.FindControl<TextEditor>("Editor")!;
        Assert.True(editor.Bounds.Width > 900, "the window is not wide enough to test anything");
        Assert.InRange(editor.TextArea.Bounds.Width, 600, 680.5);
        Assert.Equal(editor.TextArea.Margin.Left, editor.TextArea.Margin.Right);

        await window.FlushPendingWritesAsync();
    }

    [AvaloniaFact]
    public async Task A_category_chip_hides_its_category_and_goes_when_the_document_does()
    {
        var window = NewWindow();
        await window.OpenExampleAsync();
        window.UpdateLayout();

        var item = window.ViewModel.Legend.First(i => i.Total > 1);
        var chip = window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Classes.Contains("ds-chip") && b.DataContext == item);
        var shown = window.ViewModel.VisibleFindings.Count;

        chip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Equal(shown - item.Total, window.ViewModel.VisibleFindings.Count);
        Assert.Equal($"0 of {item.Total}", item.CountText);
        Assert.Contains("off", chip.Classes);

        var path = Path.Combine(_dir, "clean.txt");
        File.WriteAllText(path, "The gate stood open. She walked through it and did not look back.");
        await window.OpenDocumentAsync(path);

        Assert.False(window.FindControl<Border>("LegendStrip")!.IsVisible);

        await window.FlushPendingWritesAsync();
    }

    [AvaloniaFact]
    public async Task The_score_card_follows_the_document_and_a_failed_open_still_says_so()
    {
        var window = NewWindow();
        var score = window.FindControl<TextBlock>("ScoreValueText")!;
        var bar = window.FindControl<CategoryBar>("ScoreBar")!;
        var status = window.FindControl<TextBlock>("StatusBarText")!;

        await window.OpenExampleAsync();
        window.UpdateLayout();

        Assert.Equal($"{window.ViewModel.Sdi:0}", score.Text);
        Assert.True(bar.IsVisible);
        Assert.Equal(1.0, bar.Shares!.Sum(s => s.Share), 6);

        var tab = window.FindControl<TabItem>("FindingsTab")!;
        var shown = window.ViewModel.VisibleFindings.Count(f => !f.Finding.IsDocumentLevel);
        var label = tab.GetVisualDescendants().OfType<TextBlock>().First();
        Assert.Equal($"Findings {shown}", label.Text);
        // The label is as wide as its tab allows, not as wide as the word it started as.
        var room = tab.Bounds.Width - tab.Padding.Left - tab.Padding.Right;
        label.Measure(Size.Infinity);
        Assert.Equal(Math.Min(label.DesiredSize.Width, room), label.Bounds.Width, 1.0);

        var clean = Path.Combine(_dir, "clean.txt");
        File.WriteAllText(clean, "The gate stood open. She walked through it and did not look back.");
        await window.OpenDocumentAsync(clean);
        window.UpdateLayout();

        Assert.Equal("0", score.Text);
        Assert.False(bar.IsVisible);
        // Nothing to add to the card, so no line.
        Assert.False(((Control)status.Parent!).IsVisible);

        // A directory where a file should be: the open fails, and the line must come back.
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "folder.txt")).FullName;
        await window.OpenDocumentAsync(folder);
        window.UpdateLayout();

        Assert.True(status.IsEffectivelyVisible);
        Assert.Contains("folder.txt", status.Text);

        await window.FlushPendingWritesAsync();
    }

    [AvaloniaFact]
    public async Task The_locality_badge_shows_only_for_a_configured_provider_and_names_a_remote_one()
    {
        var window = NewWindow();
        var local = window.FindControl<Border>("LocalBadge")!;
        var remote = window.FindControl<Border>("RemoteBadge")!;

        window.ViewModel.ApplySettings(new AppSettings { LlmConfigured = false });
        window.UpdateLayout();
        Assert.False(local.IsEffectivelyVisible);
        Assert.False(remote.IsEffectivelyVisible);

        window.ViewModel.ApplySettings(new AppSettings
        {
            LlmConfigured = true,
            LlmProvider = nameof(ProviderKind.OpenRouter),
            LlmBaseUrl = "https://openrouter.ai/api/v1",
        });
        window.UpdateLayout();
        Assert.True(remote.IsEffectivelyVisible);
        Assert.False(local.IsEffectivelyVisible);

        await window.FlushPendingWritesAsync();
    }

    [AvaloniaFact]
    public async Task The_rule_card_describes_the_selection_and_empties_with_the_document()
    {
        var provider = new FakeLlmProvider();
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        window.ViewModel.ApplySettings(new AppSettings { LlmConfigured = true });
        await window.OpenExampleAsync();

        var range = window.Renderer.Ranges
            .GroupBy(r => r.Rule.Id).First(g => g.Count() > 1).First();
        window.PlaceCaretAt(range.Start.Offset + 1);
        window.UpdateLayout();

        var card = window.ViewModel.Inspector;
        var same = window.ViewModel.VisibleFindings.Count(f => f.Finding.RuleId == range.Rule.Id);
        var occurrences = window.FindControl<TextBlock>("OccurrenceText")!;
        var wash = window.FindControl<CategoryWash>("InstanceWash")!;
        var ask = window.FindControl<Button>("AskAiButton")!;

        Assert.Equal($"One of {same} from this rule in this document", occurrences.Text);
        Assert.Equal(range.Rule.Category, wash.Category);
        Assert.True(ask.IsEffectivelyVisible);

        // Ask AI is a way to the tab. It sends nothing (SPEC §9.4).
        ask.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Same(
            window.FindControl<TabItem>("AiSentenceTab"),
            window.FindControl<TabControl>("Inspector")!.SelectedItem);
        Assert.True(window.ViewModel.AiAnalysis.HasSelection);
        Assert.Equal(0, provider.CompleteCalls);

        window.FindControl<TabControl>("Inspector")!.SelectedItem = window.FindControl<TabItem>("RuleTab");
        var path = Path.Combine(_dir, "clean.txt");
        File.WriteAllText(path, "The gate stood open. She walked through it and did not look back.");
        await window.OpenDocumentAsync(path);
        window.UpdateLayout();

        Assert.Equal("No finding selected", card.RuleName);
        Assert.Equal(string.Empty, card.Occurrences);
        Assert.Equal(string.Empty, wash.Category);
        Assert.False(ask.IsEffectivelyVisible);

        await window.FlushPendingWritesAsync();
    }

    [AvaloniaFact]
    public async Task The_rail_theme_button_swaps_light_and_dark()
    {
        var window = NewWindow();
        var app = Application.Current!;
        var before = app.RequestedThemeVariant;

        try
        {
            window.ViewModel.Theme = AppTheme.Light;
            Press(window, "ThemeToggleButton");
            Assert.Equal(AppTheme.Dark, window.ViewModel.Theme);
            Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);

            Press(window, "ThemeToggleButton");
            Assert.Equal(AppTheme.Light, window.ViewModel.Theme);
        }
        finally
        {
            // The variant is application-wide; other tests share it.
            app.RequestedThemeVariant = before;
            await window.FlushPendingWritesAsync();
        }
    }
}
