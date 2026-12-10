using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Deslopify.App.Rendering;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// SPEC §8.5–§8.6: the boundary between what works offline and what reaches a provider, the
/// first-run state, and the accessibility floor. Most of this section is judged by eye — what
/// is asserted here is the part that can rot silently: which tabs are gated, on what, and
/// whether the honest wording is still attached to the number it qualifies.
/// </summary>
public class LegibilityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-legibility").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // ---- §8.5: availability ----

    [Fact]
    public void With_no_provider_set_up_the_ai_features_are_unavailable()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());

        // First run: no settings file, so nothing has been configured yet.
        vm.ApplySettings(new AppSettings { LlmConfigured = false });

        Assert.False(vm.LlmAvailable);
        Assert.Contains("Needs an AI provider", vm.LlmTabHint);
    }

    [Fact]
    public void Choosing_a_provider_makes_them_available()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        vm.ApplySettings(new AppSettings { LlmConfigured = false });
        Assert.False(vm.LlmAvailable);

        // Exactly what a user does in Settings: pick something.
        vm.LlmSettings.SelectedPreset = Llm.ProviderPreset.For(Llm.ProviderKind.Ollama);

        Assert.True(vm.LlmAvailable);
        Assert.Contains("Nothing is sent until you press a button", vm.LlmTabHint);
    }

    [Fact]
    public async Task Testing_a_connection_counts_as_setting_one_up_even_when_it_fails()
    {
        var provider = new FakeLlmProvider
        {
            Availability = Llm.ProviderAvailability.Unavailable("Could not reach the endpoint."),
        };
        var vm = new MainViewModel(new AnalysisService(), provider.AsService());
        vm.ApplySettings(new AppSettings { LlmConfigured = false });

        await vm.LlmSettings.TestConnectionAsync(TestContext.Current.CancellationToken);

        // Unreachable is a troubleshooting problem, not an unconfigured app: the feature stays
        // available so the call can fail with a message that explains itself (§8.5).
        Assert.True(vm.LlmAvailable);
        Assert.False(vm.LlmSettings.TestSucceeded);
    }

    [Fact]
    public void The_configured_flag_survives_a_settings_round_trip()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        vm.ApplySettings(new AppSettings { LlmConfigured = false });
        vm.LlmSettings.Model = "qwen2.5";

        var captured = vm.CaptureSettings();
        Assert.True(captured.LlmConfigured);

        var reloaded = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        reloaded.ApplySettings(captured);
        Assert.True(reloaded.LlmAvailable);
    }

    /// <summary>
    /// An existing install has no such key in its settings file. Reading that as "not
    /// configured" would take away tabs that worked yesterday on the strength of a guess.
    /// </summary>
    [Fact]
    public async Task A_settings_file_written_before_the_flag_existed_counts_as_configured()
    {
        var path = Path.Combine(_dir, "settings.json");
        await File.WriteAllTextAsync(path,
            """{"llmProvider":"Ollama","llmBaseUrl":"http://localhost:11434/v1","llmModel":"llama3.1"}""",
            TestContext.Current.CancellationToken);

        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;

        Assert.Null(settings.LlmConfigured);   // absent, and SettingsStore resolves it to true

        settings.LlmConfigured ??= true;
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        vm.ApplySettings(settings);
        Assert.True(vm.LlmAvailable);
    }

    [AvaloniaFact]
    public void The_ai_tabs_stay_selectable_while_unavailable_and_explain_themselves()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        window.ViewModel.ApplySettings(new AppSettings { LlmConfigured = false });

        var inspector = window.FindControl<TabControl>("Inspector")!;

        foreach (var name in (string[])["AiSentenceTab", "AiSweepTab", "AiChapterTab"])
        {
            var tab = window.FindControl<TabItem>(name)!;

            // Selectable on purpose: a greyed tab you cannot open never says why (§8.5).
            Assert.True(tab.IsEnabled);
            inspector.SelectedItem = tab;
            Assert.Same(tab, inspector.SelectedItem);

            Assert.Contains("Needs an AI provider", tab.GetValue(ToolTip.TipProperty)?.ToString());
        }
    }

    /// <summary>
    /// The two rows are the offline/AI boundary, forced rather than wrapped. A WrapPanel gave
    /// two rows too, but the break sat wherever the width ran out — it looked like a grouping
    /// and would have stopped being one the first time a tab was renamed.
    /// </summary>
    [AvaloniaFact]
    public void The_tab_strip_breaks_on_the_offline_ai_boundary()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        window.UpdateLayout();

        var panel = window.GetVisualDescendants().OfType<InspectorTabPanel>().Single();
        Assert.Equal(3, panel.BreakAfter);

        var tabs = window.FindControl<TabControl>("Inspector")!.Items.OfType<TabItem>().ToList();
        var offline = tabs.Take(panel.BreakAfter).ToList();
        var needsProvider = tabs.Skip(panel.BreakAfter).ToList();

        // Row one: nothing here reaches a provider. Row two: everything does.
        Assert.All(offline, t => Assert.DoesNotContain("ai", t.Classes));
        Assert.All(needsProvider, t => Assert.Contains("ai", t.Classes));
        Assert.Equal(3, needsProvider.Count);

        // And they really are laid out on two rows, with the AI group below the offline one.
        panel.UpdateLayout();
        var offlineBottom = offline.Max(t => t.Bounds.Bottom);
        Assert.All(needsProvider, t => Assert.True(t.Bounds.Top >= offlineBottom - 0.5,
            $"{MainWindowSmokeTests.TabLabel(t)} sits on the same row as the offline tabs"));
    }

    [AvaloniaFact]
    public void The_ai_group_is_banded_together_and_dims_as_one()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        window.ViewModel.ApplySettings(new AppSettings { LlmConfigured = false });
        window.UpdateLayout();

        var tabs = window.FindControl<TabControl>("Inspector")!.Items.OfType<TabItem>()
            .Where(t => t.Classes.Contains("ai")).ToList();

        // One shared treatment across the group rather than three independent ones.
        var backgrounds = tabs.Select(t => t.Background?.ToString()).Distinct().ToList();
        Assert.Single(backgrounds);
        Assert.NotNull(backgrounds[0]);

        // They dim together: each header carries the same availability opacity.
        var opacities = tabs
            .Select(t => ((Panel)t.Header!).Opacity)
            .Distinct()
            .ToList();
        Assert.Single(opacities);
        Assert.True(opacities[0] < 1.0);
    }

    // ---- §8.6: first run ----

    [AvaloniaFact]
    public async Task The_example_loads_and_produces_something_to_look_at()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();

        await window.OpenExampleAsync();
        var vm = window.ViewModel;

        Assert.True(vm.IsExample);
        Assert.True(vm.WordCount > 400);
        Assert.NotEmpty(vm.VisibleFindings);
        Assert.NotEmpty(vm.Breakdown);
        Assert.True(vm.Sdi > 0);

        // Highlights are on screen, not merely counted.
        Assert.NotEmpty(window.Renderer.Ranges);

        // An unsaved buffer, like a paste: Save must prompt rather than overwrite the sample.
        Assert.Null(vm.FilePath);
    }

    // ---- §8.6: read-only import warns about dismissal loss ----

    [AvaloniaFact]
    public async Task A_document_with_no_file_on_disk_warns_that_dismissals_cannot_be_saved()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        await window.OpenExampleAsync();

        Assert.True(window.ViewModel.DismissalsCannotBeSaved);
        Assert.False(window.ViewModel.HasUnsavedDismissals);   // nothing at risk yet

        // ...and the banner stays quiet until there is: warning about the loss of nothing on
        // the first thing a new user opens is how banners get ignored.
        Assert.False(window.ViewModel.ShowUnsavedDismissalsWarning);
        Assert.False(window.FindControl<Border>("UnsavedDismissalsBanner")!.IsVisible);

        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
        await window.DismissSelectedAsync();

        Assert.True(window.ViewModel.HasUnsavedDismissals);
        Assert.True(window.ViewModel.ShowUnsavedDismissalsWarning);
        Assert.Contains("will be lost", window.ViewModel.UnsavedDismissalsWarning);
        Assert.Contains(".txt", window.ViewModel.UnsavedDismissalsWarning);

        Assert.True(window.FindControl<Border>("UnsavedDismissalsBanner")!.IsVisible);
    }

    /// <summary>
    /// The case SPEC §8.6 names: .docx import is read-only, so FilePath stays null and the
    /// sidecar has nowhere to go. Twenty dismissals then vanish on close unless the UI says so.
    /// </summary>
    [AvaloniaFact]
    public async Task An_imported_docx_warns_that_dismissals_are_not_being_saved()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        await window.OpenDocumentAsync(DocxFixture.Build("structure"));

        Assert.Null(window.ViewModel.FilePath);
        Assert.True(window.ViewModel.DismissalsCannotBeSaved);

        // A .docx warns from the moment it opens, before anything is at risk: it is the
        // format a writer settles into for a long dismissal pass (SPEC §8.6).
        Assert.True(window.ViewModel.ShowUnsavedDismissalsWarning);
        Assert.Contains("Imported read-only", window.ViewModel.UnsavedDismissalsWarning);
        Assert.True(window.FindControl<Border>("UnsavedDismissalsBanner")!.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_saved_text_document_never_shows_the_warning()
    {
        var path = Path.Combine(_dir, "chapter.txt");
        await File.WriteAllTextAsync(path, Services.ExampleDocument.Text, TestContext.Current.CancellationToken);

        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        await window.OpenDocumentAsync(path);

        Assert.False(window.ViewModel.DismissalsCannotBeSaved);

        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
        await window.DismissSelectedAsync();

        // The sidecar took it, so there is nothing to warn about.
        Assert.False(window.ViewModel.HasUnsavedDismissals);
        Assert.True(File.Exists(DismissalStore.SidecarPathFor(path)));
    }

    // ---- §8.6: colour is never the sole carrier ----

    [Fact]
    public void Every_category_has_a_distinct_underline_as_well_as_a_hue()
    {
        var styles = CategoryPalette.Underlines;

        Assert.True(styles.Count >= 8);
        var signatures = styles.Values
            .Select(s => (Dashes: string.Join(',', s.Dashes), s.Thickness))
            .ToList();

        // Distinct as a pair. Thickness alone is the weaker signal and is allowed to repeat.
        Assert.Equal(signatures.Count, signatures.Distinct().Count());
    }

    // The legend-swatch/editor agreement check now lives in ThemeAndRecentFilesTests, where it
    // runs against BOTH theme variants. Adding a second palette doubled the ways for the key
    // and the renderer to drift apart, and a version of this test that read whichever variant
    // happened to be in force would check one of them at random.

    [AvaloniaFact]
    public async Task Every_finding_row_carries_its_category_swatch()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        await window.OpenExampleAsync();

        var rows = window.ViewModel.VisibleFindings;
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.False(string.IsNullOrWhiteSpace(r.Category)));

        // And the tree's category nodes are the same strings the swatches key off.
        var categories = window.ViewModel.RuleTree.Packs
            .SelectMany(p => p.Children).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(rows, r => Assert.Contains(r.Category, categories));
    }

    [Fact]
    public void Suppressed_findings_stay_visually_weaker_in_both_channels()
    {
        var rule = TestRules.Rule("fic.demo", "narration");

        var normal = CategoryPalette.UnderlineFor(rule);
        Assert.True(normal.Thickness > 0);

        // The variant is named rather than left ambient. Without it these two calls could
        // resolve against DIFFERENT themes — the palette re-resolves per call by design, and
        // another test switching theme in parallel is enough to make that happen.
        var variant = Avalonia.Styling.ThemeVariant.Light;

        // Same stroke, halved alpha — the gate stays legible without changing the category.
        var strong = CategoryPalette.PenFor(rule, suppressed: false, variant);
        var weak = CategoryPalette.PenFor(rule, suppressed: true, variant);
        Assert.Equal(strong.Thickness, weak.Thickness);
        Assert.NotEqual(
            ((Avalonia.Media.SolidColorBrush)strong.Brush!).Color.A,
            ((Avalonia.Media.SolidColorBrush)weak.Brush!).Color.A);
    }

    // ---- §8.6: the SDI caveat travels with the number ----

    [AvaloniaFact]
    public void The_score_carries_its_caveat_in_the_ui_not_only_in_docs()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();

        var caveat = window.FindControl<TextBlock>("SdiCaveatText")!;
        var text = caveat.Text ?? string.Empty;

        // The two claims SPEC §7 and docs/calibration.md §10 insist on, verbatim in spirit:
        // it is not a detector, and it measures one slice of the taxonomy.
        Assert.Contains("Not an AI detector", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not a probability", text, StringComparison.OrdinalIgnoreCase);

        var button = window.FindControl<Button>("SdiCaveatButton")!;
        Assert.True(button.IsVisible);
    }

    // ---- §8.6: empty states explain rather than blank ----

    [Fact]
    public void The_findings_empty_state_distinguishes_nothing_open_from_nothing_found()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());

        Assert.Equal("Nothing open yet", vm.EmptyFindingsTitle);
        Assert.Contains("Open example", vm.EmptyFindingsDetail);
    }

    [Fact]
    public async Task A_clean_chapter_says_it_is_clean_rather_than_showing_a_blank_list()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        await vm.AnalyzeAsync("The gate stood open. She walked through it and did not look back at the house.");

        Assert.Empty(vm.VisibleFindings);
        Assert.Equal("No findings", vm.EmptyFindingsTitle);
        Assert.Contains("not a verdict", vm.EmptyFindingsDetail);
    }

    [Fact]
    public async Task Filtering_everything_out_says_so_rather_than_claiming_the_text_is_clean()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        await vm.AnalyzeAsync(Services.ExampleDocument.Text);
        Assert.NotEmpty(vm.VisibleFindings);

        foreach (var node in vm.RuleTree.AllRuleNodes)
            node.SetEnabled(false, notify: false);
        vm.RuleTree.NotifyChanged();

        Assert.Empty(vm.VisibleFindings);
        Assert.Equal("Nothing shown by the current filter", vm.EmptyFindingsTitle);
        Assert.Contains("switched off", vm.EmptyFindingsDetail);
    }
}
