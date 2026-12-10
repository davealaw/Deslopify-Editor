using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit;
using Deslopify.App.Rendering;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// Theme selection (SPEC §8.3) and recent files (SPEC §11).
/// </summary>
[Collection("settings-file")]
public class ThemeAndRecentFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-theme").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);

        // Tests share one Application; leaving it dark would silently retint every test
        // that runs afterwards. Only the Avalonia tests can have changed it, and only they run
        // on the UI thread; a plain [Fact] is disposed on another thread, where Avalonia refuses
        // the write once an earlier test has created the Application.
        if (Application.Current is { } app && app.CheckAccess())
            app.RequestedThemeVariant = ThemeVariant.Default;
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

    private static Color ColorOf(IBrush brush) => ((SolidColorBrush)brush).Color;

    // ---- Theme ----

    [AvaloniaFact]
    public void Choosing_a_theme_switches_the_application_variant()
    {
        var window = NewWindow();

        window.ViewModel.Theme = AppTheme.Dark;
        Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);

        window.ViewModel.Theme = AppTheme.Light;
        Assert.Equal(ThemeVariant.Light, Application.Current.RequestedThemeVariant);

        // System hands the decision back to the OS rather than picking one.
        window.ViewModel.Theme = AppTheme.System;
        Assert.Equal(ThemeVariant.Default, Application.Current.RequestedThemeVariant);
    }

    /// <summary>
    /// The palette is tuned per variant, so the two must actually differ. Identical tables
    /// would make every other assertion here pass while dark mode looked wrong.
    /// </summary>
    [Fact]
    public void Every_category_is_tinted_differently_for_light_and_dark()
    {
        foreach (var category in CategoryPalette.Underlines.Keys)
        {
            var rule = TestRules.Rule($"x.{category}", category);

            Assert.NotEqual(
                ColorOf(CategoryPalette.BrushFor(rule, suppressed: false, ThemeVariant.Light)),
                ColorOf(CategoryPalette.BrushFor(rule, suppressed: false, ThemeVariant.Dark)));
        }
    }

    /// <summary>
    /// The extended version of the swatch/editor agreement check: a key that describes
    /// something the renderer no longer does is worse than no key, and adding a second
    /// palette doubles the number of ways for the two to drift apart.
    /// </summary>
    [Theory]
    [MemberData(nameof(Variants))]
    public void The_legend_swatch_uses_the_same_stroke_the_editor_draws(string variantName)
    {
        var variant = variantName == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

        foreach (var category in CategoryPalette.Underlines.Keys)
        {
            var swatch = CategoryPalette.SwatchPenFor(category, variant);
            var editor = CategoryPalette.PenFor(
                TestRules.Rule($"x.{category}", category), suppressed: false, variant);

            Assert.Equal(editor.Thickness, swatch.Thickness);
            Assert.Equal(ColorOf(editor.Brush!), ColorOf(swatch.Brush!));
            Assert.Equal(editor.DashStyle?.Dashes, swatch.DashStyle?.Dashes);

            var swatchFill = CategoryPalette.SwatchBrushFor(category, variant);
            var editorFill = CategoryPalette.BrushFor(
                TestRules.Rule($"x.{category}", category), suppressed: false, variant);
            Assert.Equal(ColorOf(editorFill), ColorOf(swatchFill));
        }
    }

    public static TheoryData<string> Variants => ["Light", "Dark"];

    /// <summary>
    /// The hazard the reviewer named. Highlight brushes are CAPTURED into the highlight layer
    /// when it is built, so a variant switch that does not rebuild leaves the editor painting
    /// the old theme's hues over the new theme's background.
    /// </summary>
    [AvaloniaFact]
    public async Task Switching_theme_retints_highlights_that_were_already_on_screen()
    {
        var window = NewWindow();
        window.ViewModel.Theme = AppTheme.Light;
        await window.SetTextAndAnalyzeAsync(Prose);

        Assert.NotEmpty(window.Renderer.Ranges);
        var before = window.Renderer.Ranges.Select(r => ColorOf(r.Brush)).ToArray();
        var strokesBefore = window.Renderer.Ranges
            .Select(r => ColorOf(r.Underline.Brush!)).ToArray();

        window.ViewModel.Theme = AppTheme.Dark;

        var after = window.Renderer.Ranges.Select(r => ColorOf(r.Brush)).ToArray();
        var strokesAfter = window.Renderer.Ranges.Select(r => ColorOf(r.Underline.Brush!)).ToArray();

        Assert.Equal(before.Length, after.Length);
        Assert.NotEqual(before, after);
        Assert.NotEqual(strokesBefore, strokesAfter);

        // And the new colours are the dark palette's, not merely different.
        var expected = window.ViewModel.VisibleFindings
            .Where(v => !v.Finding.IsDocumentLevel)
            .Select(v => ColorOf(CategoryPalette.BrushFor(v.Rule, v.Finding.Suppressed, ThemeVariant.Dark)))
            .ToArray();
        Assert.Equal(expected, after);
    }

    [AvaloniaFact]
    public async Task The_theme_choice_survives_a_restart()
    {
        // Start from a known file. Other tests in this collection open documents too,
        // and any window that has not loaded settings still SAVES them — so without this
        // the assertion below counts whatever the previous test left behind.
        await SettingsStore.SaveAsync(new AppSettings());

        var first = NewWindow();
        await first.LoadSettingsAsync();
        first.ViewModel.Theme = AppTheme.Dark;
        await first.FlushPendingWritesAsync();

        var second = NewWindow();
        await second.LoadSettingsAsync();

        Assert.Equal(AppTheme.Dark, second.ViewModel.Theme);
        Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);
    }

    [Fact]
    public void An_unrecognised_stored_theme_falls_back_to_system()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        vm.ApplySettings(new AppSettings { Theme = "Solarized" });
        Assert.Equal(AppTheme.System, vm.Theme);
    }

    // ---- Recent files ----

    [AvaloniaFact]
    public async Task Opening_a_document_puts_it_at_the_top_of_the_recent_list()
    {
        var window = NewWindow();
        var first = WriteFile("first.txt", Prose);
        var second = WriteFile("second.txt", Prose);

        await window.OpenDocumentAsync(first);
        await window.OpenDocumentAsync(second);

        Assert.Equal([second, first], window.ViewModel.RecentFiles.Select(r => r.Path));
    }

    [AvaloniaFact]
    public async Task Reopening_a_document_moves_it_up_rather_than_duplicating_it()
    {
        var window = NewWindow();
        var first = WriteFile("first.txt", Prose);
        var second = WriteFile("second.txt", Prose);

        await window.OpenDocumentAsync(first);
        await window.OpenDocumentAsync(second);
        await window.OpenDocumentAsync(first);

        Assert.Equal([first, second], window.ViewModel.RecentFiles.Select(r => r.Path));
    }

    [Fact]
    public void The_list_is_capped()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        for (var i = 0; i < 25; i++)
            vm.RememberRecentFile($"/tmp/chapter-{i:00}.txt");

        Assert.Equal(10, vm.RecentFiles.Count);
        Assert.Equal("/tmp/chapter-24.txt", vm.RecentFiles[0].Path);
    }

    /// <summary>
    /// The hazard CLAUDE.md anticipated by name: a recent-files entry that reached the
    /// unguarded loader would discard unsaved prose without asking, from a control designed
    /// to be clicked without thinking.
    /// </summary>
    [AvaloniaFact]
    public async Task Opening_a_recent_file_goes_through_the_unsaved_work_guard()
    {
        var window = NewWindow();
        var stored = WriteFile("stored.txt", Prose);
        await window.OpenDocumentAsync(stored);

        // Unsaved work in the buffer, and a recent entry to click.
        await window.SetTextAndAnalyzeAsync("Prose that has never been saved anywhere.");
        Assert.True(window.ViewModel.IsDirty);

        var asked = new Counter();
        window.Cancelling(asked);
        await window.OpenRecentAsync(window.ViewModel.RecentFiles[0]);

        Assert.Equal(1, asked.Count);
        Assert.Equal("Prose that has never been saved anywhere.",
            window.FindControl<TextEditor>("Editor")!.Document.Text);
    }

    [AvaloniaFact]
    public async Task A_recent_file_that_has_been_deleted_is_reported_and_dropped()
    {
        var window = NewWindow();
        var path = WriteFile("gone.txt", Prose);
        await window.OpenDocumentAsync(path);
        Assert.Single(window.ViewModel.RecentFiles);

        File.Delete(path);
        await window.OpenRecentAsync(new RecentFile(path));

        Assert.Empty(window.ViewModel.RecentFiles);
        Assert.Contains("no longer at", window.ViewModel.StatusText, StringComparison.Ordinal);
    }

    /// <summary>
    /// A missing file must not even reach the guard: asking the writer whether to discard
    /// their work, and then failing to open anything, is the worst of both.
    /// </summary>
    [AvaloniaFact]
    public async Task A_missing_recent_file_does_not_ask_about_unsaved_work()
    {
        var window = NewWindow();
        await window.SetTextAndAnalyzeAsync(Prose);

        var asked = new Counter();
        window.Cancelling(asked);
        await window.OpenRecentAsync(new RecentFile(Path.Combine(_dir, "never-existed.txt")));

        Assert.Equal(0, asked.Count);
    }

    [AvaloniaFact]
    public async Task Recent_files_survive_a_restart_and_can_be_cleared()
    {
        // Start from a known file. Other tests in this collection open documents too,
        // and any window that has not loaded settings still SAVES them — so without this
        // the assertion below counts whatever the previous test left behind.
        await SettingsStore.SaveAsync(new AppSettings());

        var first = NewWindow();
        await first.LoadSettingsAsync();
        await first.OpenDocumentAsync(WriteFile("chapter.txt", Prose));
        await first.FlushPendingWritesAsync();

        var second = NewWindow();
        await second.LoadSettingsAsync();
        Assert.Single(second.ViewModel.RecentFiles);

        second.ViewModel.ClearRecentFiles();
        await second.FlushPendingWritesAsync();

        var third = NewWindow();
        await third.LoadSettingsAsync();
        Assert.Empty(third.ViewModel.RecentFiles);
    }

    /// <summary>
    /// The list is a record of what the writer has been working on. For a tool whose pitch is
    /// that the prose stays on the machine, "you can erase it" is part of the promise — and
    /// erasing has to reach the disk, not just the window.
    /// </summary>
    [AvaloniaFact]
    public async Task Clearing_recent_files_removes_the_paths_from_the_settings_file()
    {
        // Start from a known file. Other tests in this collection open documents too,
        // and any window that has not loaded settings still SAVES them — so without this
        // the assertion below counts whatever the previous test left behind.
        await SettingsStore.SaveAsync(new AppSettings());

        var window = NewWindow();
        await window.LoadSettingsAsync();
        await window.OpenDocumentAsync(WriteFile("secret-project.txt", Prose));
        await window.FlushPendingWritesAsync();

        Assert.Contains("secret-project",
            await File.ReadAllTextAsync(SettingsStore.FilePath, TestContext.Current.CancellationToken),
            StringComparison.Ordinal);

        window.ViewModel.ClearRecentFiles();
        await window.FlushPendingWritesAsync();

        Assert.DoesNotContain("secret-project",
            await File.ReadAllTextAsync(SettingsStore.FilePath, TestContext.Current.CancellationToken),
            StringComparison.Ordinal);
    }
}
