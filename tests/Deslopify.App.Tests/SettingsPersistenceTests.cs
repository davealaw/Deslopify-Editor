using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Llm;

namespace Deslopify.App.Tests;

/// <summary>
/// End-to-end settings persistence through the real window wiring. The reported bug was
/// that provider config never survived a restart: applying loaded settings raised
/// PropertyChanged, the save handler fired mid-load, and it captured the LLM section
/// before that section had been applied — writing defaults back over the file.
///
/// These tests exercise the whole path (file → LoadSettingsAsync → view models → file)
/// rather than the view models alone, which is why the earlier unit tests missed it.
/// </summary>
[Collection("settings-file")]
public class SettingsPersistenceTests
{
    private static AppSettings StoredConfiguration() => new()
    {
        LlmProvider = nameof(ProviderKind.Ollama),
        LlmBaseUrl = "http://localhost:11434/v1",
        LlmModel = "gemma3:27b",
        LlmTimeoutSeconds = 240,
        GenreHint = "non-fiction",
        // Both differ from the view-model defaults, so applying them raises PropertyChanged.
        AutoAnalyze = true,
        ShowSuppressed = false,
    };

    private static MainWindow NewWindow()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        return window;
    }

    [AvaloniaFact]
    public async Task Loading_settings_never_writes_defaults_back_over_the_file()
    {
        await SettingsStore.SaveAsync(StoredConfiguration());

        var window = NewWindow();
        await window.LoadSettingsAsync();
        await window.FlushPendingWritesAsync();

        var onDisk = await SettingsStore.LoadAsync();
        Assert.Equal("gemma3:27b", onDisk.LlmModel);
        Assert.Equal(nameof(ProviderKind.Ollama), onDisk.LlmProvider);
        Assert.Equal("http://localhost:11434/v1", onDisk.LlmBaseUrl);
        Assert.Equal(240, onDisk.LlmTimeoutSeconds);
        Assert.Equal("non-fiction", onDisk.GenreHint);
    }

    [AvaloniaFact]
    public async Task Stored_configuration_reaches_the_view_model_and_the_service()
    {
        await SettingsStore.SaveAsync(StoredConfiguration());

        var window = NewWindow();
        await window.LoadSettingsAsync();

        Assert.Equal("gemma3:27b", window.ViewModel.LlmSettings.Model);
        Assert.Equal(ProviderKind.Ollama, window.ViewModel.LlmSettings.SelectedPreset.Kind);
        Assert.Equal(240, window.ViewModel.LlmSettings.TimeoutSeconds);
        // The service is what an actual call would use.
        Assert.Equal("gemma3:27b", window.ViewModel.Llm.Configuration.Model);
        Assert.Equal("http://localhost:11434/v1", window.ViewModel.Llm.Configuration.BaseUrl);
    }

    [AvaloniaFact]
    public async Task A_restart_restores_what_the_previous_session_configured()
    {
        // Session one: the user configures a provider.
        var first = NewWindow();
        await first.LoadSettingsAsync();
        first.ViewModel.LlmSettings.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        first.ViewModel.LlmSettings.Model = "gemma3:27b";
        first.ViewModel.LlmSettings.TimeoutSeconds = 300;
        await first.FlushPendingWritesAsync();

        // Session two: a fresh window loads from disk.
        var second = NewWindow();
        await second.LoadSettingsAsync();

        Assert.Equal(ProviderKind.Ollama, second.ViewModel.LlmSettings.SelectedPreset.Kind);
        Assert.Equal("gemma3:27b", second.ViewModel.LlmSettings.Model);
        Assert.Equal(300, second.ViewModel.LlmSettings.TimeoutSeconds);
    }

    [AvaloniaFact]
    public async Task Re_analyzing_does_not_disturb_stored_settings()
    {
        await SettingsStore.SaveAsync(StoredConfiguration());
        var window = NewWindow();
        await window.LoadSettingsAsync();

        await window.SetTextAndAnalyzeAsync("Her heart hammered as the door creaked open.");
        await window.ReanalyzeAsync();
        await window.FlushPendingWritesAsync();

        Assert.Equal("gemma3:27b", window.ViewModel.LlmSettings.Model);
        var onDisk = await SettingsStore.LoadAsync();
        Assert.Equal("gemma3:27b", onDisk.LlmModel);
        Assert.Equal(nameof(ProviderKind.Ollama), onDisk.LlmProvider);
    }

    [AvaloniaFact]
    public async Task Selecting_the_settings_tab_does_not_reset_the_provider()
    {
        await SettingsStore.SaveAsync(StoredConfiguration());
        var window = NewWindow();
        await window.LoadSettingsAsync();

        // TabControl builds a tab's content only when it is first shown. Selected by header
        // rather than index so adding a tab cannot quietly make this test check nothing.
        var inspector = window.FindControl<TabControl>("Inspector")!;
        inspector.SelectedItem = inspector.Items.OfType<TabItem>()
            .Single(t => t.Header?.ToString() == "Settings");
        await window.FlushPendingWritesAsync();

        Assert.Equal("gemma3:27b", window.ViewModel.LlmSettings.Model);
        Assert.Equal("gemma3:27b", (await SettingsStore.LoadAsync()).LlmModel);
    }

    [AvaloniaFact]
    public async Task Editing_a_field_still_persists()
    {
        var window = NewWindow();
        await window.LoadSettingsAsync();

        window.ViewModel.LlmSettings.Model = "qwen2.5:14b";
        await window.FlushPendingWritesAsync();

        Assert.Equal("qwen2.5:14b", (await SettingsStore.LoadAsync()).LlmModel);
    }

    // ---- Filter presets (SPEC §8.4) ----
    //
    // Presets add state to the file with the load-triggers-save bug, so they are tested
    // through the same full round trip rather than against the view model alone.

    [AvaloniaFact]
    public async Task A_preset_created_in_one_session_applies_identically_in_the_next()
    {
        await SettingsStore.SaveAsync(new AppSettings());

        // Session one: hand-tune a filter no built-in produces, and name it.
        var first = NewWindow();
        await first.LoadSettingsAsync();
        var chosen = first.ViewModel.RulesById.Keys.Order().Take(3).ToHashSet(StringComparer.Ordinal);
        foreach (var node in first.ViewModel.RuleTree.AllRuleNodes)
            node.SetEnabled(chosen.Contains(node.Rule.Id), notify: false);
        first.ViewModel.RuleTree.NotifyChanged();
        first.ViewModel.SaveCurrentFilterAsPreset("Beat sweep");
        await first.FlushPendingWritesAsync();

        // Session two: a fresh window, filter wound back to everything, preset re-applied.
        var second = NewWindow();
        await second.LoadSettingsAsync();
        var restored = second.ViewModel.Presets.Single(p => p.Name == "Beat sweep");
        Assert.False(restored.IsBuiltIn);

        second.ViewModel.ApplyPreset(FilterPreset.Everything);
        second.ViewModel.ApplyPreset(restored);

        Assert.Equal(chosen.Order(), second.ViewModel.RuleTree.EnabledRules.Select(r => r.Id).Order());
    }

    [AvaloniaFact]
    public async Task Loading_settings_does_not_write_the_preset_list_back_empty()
    {
        var settings = StoredConfiguration();
        settings.FilterPresets =
        [
            new StoredFilterPreset { Name = "Beat sweep", EnabledRuleIds = ["gen.em-dash-density"] },
            new StoredFilterPreset { Name = "Openers", EnabledRuleIds = ["gen.rule-of-three"] },
        ];
        settings.SelectedPreset = "Openers";
        await SettingsStore.SaveAsync(settings);

        var window = NewWindow();
        await window.LoadSettingsAsync();
        await window.FlushPendingWritesAsync();

        var onDisk = await SettingsStore.LoadAsync();
        Assert.Equal(["Beat sweep", "Openers"], onDisk.FilterPresets.Select(p => p.Name).Order());
        Assert.Equal(["gen.em-dash-density"], onDisk.FilterPresets.Single(p => p.Name == "Beat sweep").EnabledRuleIds);
        Assert.Equal("Openers", onDisk.SelectedPreset);
        Assert.Equal("Openers", window.ViewModel.SelectedPreset?.Name);
    }

    [AvaloniaFact]
    public async Task Built_ins_are_never_written_to_the_file()
    {
        await SettingsStore.SaveAsync(new AppSettings());

        var window = NewWindow();
        await window.LoadSettingsAsync();
        window.ViewModel.SaveCurrentFilterAsPreset("Mine");
        await window.FlushPendingWritesAsync();

        // Built-ins resolve by category against the loaded packs; freezing them into the
        // file would strand them at today's catalogue.
        var onDisk = await SettingsStore.LoadAsync();
        Assert.Equal(["Mine"], onDisk.FilterPresets.Select(p => p.Name));
    }

    [AvaloniaFact]
    public async Task Applying_a_preset_persists_the_resulting_filter()
    {
        await SettingsStore.SaveAsync(new AppSettings());

        var window = NewWindow();
        await window.LoadSettingsAsync();

        window.ViewModel.ApplyPreset(FilterPreset.BuiltIns.Single(p => p.Name == "Rhythm pass"));
        await window.FlushPendingWritesAsync();

        var onDisk = await SettingsStore.LoadAsync();
        var stillOn = window.ViewModel.RulesById.Values
            .Where(r => !onDisk.DisabledRuleIds.Contains(r.Id))
            .Select(r => r.Category)
            .Distinct();
        Assert.Equal(["rhythm"], stillOn);
        Assert.Equal("Rhythm pass", onDisk.SelectedPreset);
    }

    [AvaloniaFact]
    public async Task A_deleted_preset_stays_deleted_across_a_restart()
    {
        await SettingsStore.SaveAsync(new AppSettings());

        var first = NewWindow();
        await first.LoadSettingsAsync();
        var mine = first.ViewModel.SaveCurrentFilterAsPreset("Temporary")!;
        await first.FlushPendingWritesAsync();
        first.ViewModel.DeletePreset(mine);
        await first.FlushPendingWritesAsync();

        var second = NewWindow();
        await second.LoadSettingsAsync();
        Assert.DoesNotContain(second.ViewModel.Presets, p => p.Name == "Temporary");
    }

    [AvaloniaFact]
    public async Task A_stored_preset_cannot_shadow_a_built_in()
    {
        // Hand-edited or written by an older build: a stored "Rhythm pass" full of frozen
        // ids must not displace the built-in that tracks the packs.
        var settings = StoredConfiguration();
        settings.FilterPresets = [new StoredFilterPreset { Name = "Rhythm pass", EnabledRuleIds = ["gen.em-dash-density"] }];
        await SettingsStore.SaveAsync(settings);

        var window = NewWindow();
        await window.LoadSettingsAsync();

        var rhythm = Assert.Single(window.ViewModel.Presets, p => p.Name == "Rhythm pass");
        Assert.True(rhythm.IsBuiltIn);
    }

    // ---- Concurrent and interrupted writes ----

    /// <summary>
    /// Saves are triggered by property changes, so several are routinely in flight at once —
    /// toggling a category writes once per rule. Overlapping <c>File.Create</c> calls truncate
    /// the live file and interleave their output into it, leaving JSON that will not parse.
    /// Every one of these writes must produce a whole, readable file.
    /// </summary>
    [AvaloniaFact]
    public async Task Overlapping_saves_never_leave_a_truncated_file()
    {
        var settings = StoredConfiguration();
        settings.DisabledRuleIds = [.. Enumerable.Range(0, 400).Select(i => $"gen.rule-{i:000}")];

        await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => SettingsStore.SaveAsync(settings)));

        var onDisk = await SettingsStore.LoadAsync();
        Assert.Equal(400, onDisk.DisabledRuleIds.Count);
        Assert.Equal("gemma3:27b", onDisk.LlmModel);
    }

    /// <summary>
    /// The write goes to a temporary file and is renamed into place, so the settings that are
    /// already on disk stay complete until the new ones are entirely written. A reader during
    /// the write sees the old file, never half of the new one.
    /// </summary>
    [AvaloniaFact]
    public async Task A_save_is_atomic_and_leaves_no_temporary_file_behind()
    {
        await SettingsStore.SaveAsync(StoredConfiguration());

        Assert.False(File.Exists(SettingsStore.FilePath + ".tmp"));

        var reread = await SettingsStore.LoadAsync();
        Assert.Equal("gemma3:27b", reread.LlmModel);
    }

    /// <summary>
    /// A hand edit with a typo loads as defaults. The next save, which a window resize is
    /// enough to trigger, must not be the end of what was in the file.
    /// </summary>
    [AvaloniaFact]
    public async Task Saving_over_unreadable_settings_keeps_a_copy_of_them()
    {
        const string broken = "{ \"llmModel\": \"keep-this-model\", }}} typo";
        Directory.CreateDirectory(SettingsStore.DirectoryPath);
        await File.WriteAllTextAsync(SettingsStore.FilePath, broken, TestContext.Current.CancellationToken);

        var loaded = await SettingsStore.LoadAsync();
        await SettingsStore.SaveAsync(loaded);

        Assert.Contains(Directory.GetFiles(SettingsStore.DirectoryPath),
            f => File.ReadAllText(f) == broken);
    }
}
