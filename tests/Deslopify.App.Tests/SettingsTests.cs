using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>Settings capture and restore (SPEC §11), exercised without touching the real app-data dir.</summary>
public class SettingsTests
{
    [Fact]
    public void Capture_records_disabled_rules_and_toggles()
    {
        var vm = new MainViewModel(new AnalysisService());
        var node = vm.RuleTree.AllRuleNodes.First();
        node.IsEnabled = false;
        vm.AutoAnalyze = true;
        vm.ShowSuppressed = false;

        var settings = vm.CaptureSettings();

        Assert.Equal([node.Rule.Id], settings.DisabledRuleIds);
        Assert.True(settings.AutoAnalyze);
        Assert.False(settings.ShowSuppressed);
    }

    [Fact]
    public void Apply_restores_a_captured_state()
    {
        var source = new MainViewModel(new AnalysisService());
        var disabled = source.RuleTree.AllRuleNodes.Take(3).Select(n => n.Rule.Id).ToList();
        foreach (var node in source.RuleTree.AllRuleNodes.Take(3))
            node.IsEnabled = false;
        source.AutoAnalyze = true;

        var restored = new MainViewModel(new AnalysisService());
        restored.ApplySettings(source.CaptureSettings());

        Assert.Equal(disabled.Order(), restored.CaptureSettings().DisabledRuleIds.Order());
        Assert.True(restored.AutoAnalyze);
        Assert.All(disabled, id =>
            Assert.False(restored.RuleTree.AllRuleNodes.First(n => n.Rule.Id == id).IsEnabled));
    }

    [Fact]
    public void Unknown_rule_ids_in_saved_settings_are_ignored()
    {
        var vm = new MainViewModel(new AnalysisService());
        vm.ApplySettings(new AppSettings { DisabledRuleIds = ["gen.rule-that-no-longer-exists"] });

        // Every current rule stays enabled; the stale id simply has no effect.
        Assert.All(vm.RuleTree.AllRuleNodes, n => Assert.True(n.IsEnabled));
        Assert.Empty(vm.CaptureSettings().DisabledRuleIds);
    }

    [Fact]
    public void Rules_added_since_the_settings_were_saved_default_to_enabled()
    {
        var vm = new MainViewModel(new AnalysisService());
        var known = vm.RuleTree.AllRuleNodes.First().Rule.Id;
        vm.ApplySettings(new AppSettings { DisabledRuleIds = [known] });

        Assert.False(vm.RuleTree.AllRuleNodes.First(n => n.Rule.Id == known).IsEnabled);
        Assert.All(vm.RuleTree.AllRuleNodes.Where(n => n.Rule.Id != known),
            n => Assert.True(n.IsEnabled));
    }

    [Fact]
    public async Task Settings_round_trip_through_json()
    {
        var settings = new AppSettings
        {
            DisabledRuleIds = ["gen.em-dash-density", "fic.scent-density"],
            AutoAnalyze = true,
            ShowSuppressed = false,
        };

        var path = Path.Combine(Path.GetTempPath(), $"deslopify-settings-{Guid.NewGuid():N}.json");
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(settings);
            await File.WriteAllTextAsync(path, json, TestContext.Current.CancellationToken);
            var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
                await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!;

            Assert.Equal(settings.DisabledRuleIds, restored.DisabledRuleIds);
            Assert.True(restored.AutoAnalyze);
            Assert.False(restored.ShowSuppressed);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Settings_directory_follows_platform_convention()
    {
        // ProductionDirectory, not DirectoryPath: the latter is redirected to a temp folder
        // for the whole test run so the suite cannot overwrite the developer's own settings
        // (see TestStorageIsolation). The convention being asserted is where a real user's
        // file lands, which is what ProductionDirectory means.
        var dir = SettingsStore.ProductionDirectory;
        Assert.EndsWith("Deslopify", dir);
        if (OperatingSystem.IsMacOS())
            Assert.Contains(Path.Combine("Library", "Application Support"), dir);
    }

    [Fact]
    public void Hiding_suppressed_findings_removes_them_from_view()
    {
        var vm = new MainViewModel(new AnalysisService());
        vm.ShowSuppressed = false;
        Assert.False(vm.ShowSuppressed);
        Assert.DoesNotContain(vm.VisibleFindings, v => v.Finding.Suppressed);
    }
}
