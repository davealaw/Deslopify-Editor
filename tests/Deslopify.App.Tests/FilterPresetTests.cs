using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Core.Models;

namespace Deslopify.App.Tests;

/// <summary>
/// Named filter presets (SPEC §8.4) and the invariant underneath them: applying a preset is
/// a display-side re-filter and rescore, never a re-analysis.
/// </summary>
public class FilterPresetTests
{
    private const string SlopText =
        "As an AI language model, I cannot verify this. Let us delve into the myriad " +
        "factors — the tapestry of considerations — that shape this. Her heart hammered " +
        "as the door creaked open. She felt a wave of relief wash over her.";

    /// <summary>Counts engine runs so the no-re-analysis claim is measured, not assumed.</summary>
    private sealed class CountingAnalysisService : AnalysisService
    {
        public int Calls { get; private set; }

        public override Task<AnalysisResult> AnalyzeAsync(string text, CancellationToken cancellationToken = default)
        {
            Calls++;
            return base.AnalyzeAsync(text, cancellationToken);
        }
    }

    private static async Task<(MainViewModel Vm, CountingAnalysisService Analysis)> AnalyzedAsync()
    {
        var analysis = new CountingAnalysisService();
        var vm = new MainViewModel(analysis, new FakeLlmProvider().AsService());
        await vm.AnalyzeAsync(SlopText);
        return (vm, analysis);
    }

    [Fact]
    public async Task Applying_presets_never_re_runs_analysis()
    {
        var (vm, analysis) = await AnalyzedAsync();
        Assert.Equal(1, analysis.Calls);

        var userPreset = vm.SaveCurrentFilterAsPreset("Beat sweep")!;

        foreach (var preset in FilterPreset.BuiltIns.Append(userPreset))
            vm.ApplyPreset(preset);

        Assert.Equal(1, analysis.Calls);
    }

    [Fact]
    public async Task Applying_a_preset_re_filters_and_rescores()
    {
        var (vm, _) = await AnalyzedAsync();

        vm.ApplyPreset(FilterPreset.Everything);
        var allFindings = vm.VisibleFindings.Count;
        var allSdi = vm.Sdi;

        vm.ApplyPreset(FilterPreset.BuiltIns.Single(p => p.Name == "Rhythm pass"));

        // The narrowest pass must show strictly less and score strictly lower.
        Assert.True(vm.VisibleFindings.Count < allFindings,
            $"Rhythm pass showed {vm.VisibleFindings.Count} of {allFindings} findings.");
        Assert.True(vm.Sdi < allSdi, $"SDI {vm.Sdi} was not below {allSdi}.");

        // Only rules from the preset's own categories survive.
        Assert.All(vm.VisibleFindings, f => Assert.Equal("rhythm", f.Rule.Category));

        // And it is reversible: Everything restores exactly what we started with.
        vm.ApplyPreset(FilterPreset.Everything);
        Assert.Equal(allFindings, vm.VisibleFindings.Count);
        Assert.Equal(allSdi, vm.Sdi);
    }

    [Fact]
    public void Every_built_in_resolves_to_rules_that_actually_exist()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        var categories = vm.RulesById.Values.Select(r => r.Category).ToHashSet(StringComparer.Ordinal);

        foreach (var preset in FilterPreset.BuiltIns)
        {
            // A category renamed in a pack must fail here, not silently empty a preset.
            foreach (var category in preset.Categories)
                Assert.Contains(category, categories);

            Assert.NotEmpty(preset.Resolve(vm.RulesById.Values));
        }
    }

    [Fact]
    public void Everything_covers_every_loaded_rule()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        Assert.Equal(vm.RulesById.Count, FilterPreset.Everything.Resolve(vm.RulesById.Values).Count);
    }

    [Fact]
    public void Built_ins_pick_up_a_rule_added_to_a_pack_afterwards()
    {
        // The reason built-ins name categories instead of ids: a rule added to a pack later
        // must join the right pass by itself.
        var preset = FilterPreset.BuiltIn("Rhythm pass", "rhythm");
        var before = TestRules.Pack("rhythm", "a", "b");
        var after = TestRules.Pack("rhythm", "a", "b", "c-added-later");

        Assert.Equal(2, preset.Resolve(before).Count);
        Assert.Contains("c-added-later", preset.Resolve(after));
    }

    [Fact]
    public void A_user_preset_pins_the_ids_it_was_saved_with()
    {
        // The mirror image: a hand-built pass is a snapshot of intent and must NOT absorb
        // rules the writer never chose.
        var preset = FilterPreset.User("Beat sweep", ["a", "b"]);
        var after = TestRules.Pack("rhythm", "a", "b", "c-added-later");

        Assert.Equal(["a", "b"], preset.Resolve(after).Order());
    }

    [Fact]
    public void A_user_preset_ignores_ids_whose_rules_no_longer_exist()
    {
        var preset = FilterPreset.User("Stale", ["a", "deleted-rule"]);
        Assert.Equal(["a"], preset.Resolve(TestRules.Pack("rhythm", "a")).Order());
    }

    [Fact]
    public async Task Saving_the_current_filter_captures_exactly_what_is_enabled()
    {
        var (vm, _) = await AnalyzedAsync();
        vm.ApplyPreset(FilterPreset.BuiltIns.Single(p => p.Name == "Line edit"));
        var enabled = vm.RuleTree.EnabledRules.Select(r => r.Id).Order().ToArray();

        var saved = vm.SaveCurrentFilterAsPreset("My line edit")!;

        Assert.False(saved.IsBuiltIn);
        Assert.Equal(enabled, saved.Resolve(vm.RulesById.Values).Order());
        Assert.Contains(saved, vm.Presets);
    }

    [Fact]
    public async Task A_saved_preset_restores_the_exact_filter_it_captured()
    {
        var (vm, _) = await AnalyzedAsync();

        // A hand-tuned state no built-in produces: everything off but two rules.
        var chosen = vm.RulesById.Keys.Order().Take(2).ToHashSet(StringComparer.Ordinal);
        foreach (var node in vm.RuleTree.AllRuleNodes)
            node.SetEnabled(chosen.Contains(node.Rule.Id), notify: false);
        vm.RuleTree.NotifyChanged();

        vm.SaveCurrentFilterAsPreset("Two rules");
        vm.ApplyPreset(FilterPreset.Everything);
        Assert.Equal(vm.RulesById.Count, vm.RuleTree.EnabledRules.Count);

        vm.ApplyPreset(vm.Presets.Single(p => p.Name == "Two rules"));
        Assert.Equal(chosen.Order(), vm.RuleTree.EnabledRules.Select(r => r.Id).Order());
    }

    [Fact]
    public async Task A_preset_cannot_shadow_a_built_in_name()
    {
        var (vm, _) = await AnalyzedAsync();
        var before = vm.Presets.Count;

        Assert.Null(vm.SaveCurrentFilterAsPreset("Rhythm pass"));
        Assert.Null(vm.SaveCurrentFilterAsPreset("  rhythm PASS  "));
        Assert.Null(vm.SaveCurrentFilterAsPreset("   "));
        Assert.Equal(before, vm.Presets.Count);
    }

    [Fact]
    public async Task Re_saving_a_name_replaces_that_preset_rather_than_duplicating_it()
    {
        var (vm, _) = await AnalyzedAsync();
        vm.ApplyPreset(FilterPreset.BuiltIns.Single(p => p.Name == "Rhythm pass"));
        vm.SaveCurrentFilterAsPreset("Mine");

        vm.ApplyPreset(FilterPreset.BuiltIns.Single(p => p.Name == "Line edit"));
        vm.SaveCurrentFilterAsPreset("Mine");

        var mine = Assert.Single(vm.Presets, p => p.Name == "Mine");
        Assert.Equal(vm.RuleTree.EnabledRules.Select(r => r.Id).Order(), mine.Resolve(vm.RulesById.Values).Order());
    }

    [Fact]
    public async Task Deleting_removes_user_presets_and_refuses_built_ins()
    {
        var (vm, _) = await AnalyzedAsync();
        var mine = vm.SaveCurrentFilterAsPreset("Mine")!;

        vm.DeletePreset(FilterPreset.Everything);
        Assert.Contains(FilterPreset.Everything, vm.Presets);

        vm.DeletePreset(mine);
        Assert.DoesNotContain(mine, vm.Presets);
        Assert.Null(vm.SelectedPreset);
    }

    [AvaloniaFact]
    public async Task The_settings_tab_buttons_drive_the_whole_preset_loop()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);
        var vm = window.ViewModel;

        // Save the current (everything) filter under a name.
        vm.NewPresetName = "My pass";
        Click(window, "SavePresetButton");
        Assert.Contains(vm.Presets, p => p.Name == "My pass");
        Assert.Equal(string.Empty, vm.NewPresetName);   // the box clears on save

        // Apply a narrower built-in through the picker.
        vm.SelectedPreset = FilterPreset.BuiltIns.Single(p => p.Name == "Rhythm pass");
        Click(window, "ApplyPresetButton");
        Assert.All(vm.VisibleFindings, f => Assert.Equal("rhythm", f.Rule.Category));

        // Built-ins are not deletable; the user's own is.
        Assert.False(vm.CanDeleteSelectedPreset);
        vm.SelectedPreset = vm.Presets.Single(p => p.Name == "My pass");
        Assert.True(vm.CanDeleteSelectedPreset);
        Click(window, "DeletePresetButton");
        Assert.DoesNotContain(vm.Presets, p => p.Name == "My pass");
    }

    private static void Click(MainWindow window, string name) =>
        window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public async Task Dismissed_findings_stay_dismissed_across_a_preset_change()
    {
        var (vm, _) = await AnalyzedAsync();
        var target = vm.VisibleFindings[0].Finding;
        vm.Dismiss(target);

        vm.ApplyPreset(FilterPreset.BuiltIns.Single(p => p.Name == "Line edit"));
        vm.ApplyPreset(FilterPreset.Everything);

        Assert.Equal(1, vm.DismissedCount);
        Assert.DoesNotContain(vm.VisibleFindings, f => ReferenceEquals(f.Finding, target));
    }
}
