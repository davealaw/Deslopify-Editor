using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Llm;

namespace Deslopify.App.Tests;

/// <summary>
/// Each keyed provider owns its key. Switching provider must neither destroy a key nor hand
/// it to a different host. Driven through the real window so the persistence wiring is covered.
/// </summary>
[Collection("settings-file")]
public class ApiKeyPerProviderTests
{
    private static async Task<MainWindow> LoadedWindowAsync()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        await window.LoadSettingsAsync();
        return window;
    }

    private static async Task ResetAsync()
    {
        await SettingsStore.SaveAsync(new AppSettings { LlmConfigured = false });
        File.Delete(Path.Combine(SettingsStore.DirectoryPath, "llm-key.json"));
    }

    private static void Choose(MainWindow window, ProviderKind kind) =>
        window.ViewModel.LlmSettings.SelectedPreset = ProviderPreset.For(kind);

    [AvaloniaFact]
    public async Task A_key_survives_a_visit_to_a_keyless_provider_and_a_restart()
    {
        await ResetAsync();
        var first = await LoadedWindowAsync();
        Choose(first, ProviderKind.OpenRouter);
        first.ViewModel.LlmSettings.ApiKey = "sk-or-123";
        Choose(first, ProviderKind.Ollama);
        Assert.Null(first.ViewModel.Llm.Configuration.ApiKey);   // never sent to the local one
        await first.FlushPendingWritesAsync();

        var second = await LoadedWindowAsync();
        Choose(second, ProviderKind.OpenRouter);

        Assert.Equal("sk-or-123", second.ViewModel.LlmSettings.ApiKey);
        await second.FlushPendingWritesAsync();
    }

    [AvaloniaFact]
    public async Task One_providers_key_is_never_offered_to_another()
    {
        await ResetAsync();
        var window = await LoadedWindowAsync();
        Choose(window, ProviderKind.OpenRouter);
        window.ViewModel.LlmSettings.ApiKey = "sk-or-123";

        Choose(window, ProviderKind.Anthropic);

        Assert.Equal(string.Empty, window.ViewModel.LlmSettings.ApiKey);
        Assert.Null(window.ViewModel.Llm.Configuration.ApiKey);
        await window.FlushPendingWritesAsync();
    }

    [AvaloniaFact]
    public async Task A_key_saved_by_the_previous_version_goes_to_the_provider_it_was_saved_for()
    {
        await ResetAsync();
        await SettingsStore.SaveAsync(new AppSettings { LlmProvider = nameof(ProviderKind.Anthropic) });
        await File.WriteAllTextAsync(Path.Combine(SettingsStore.DirectoryPath, "llm-key.json"),
            """{"ApiKey":"sk-ant-legacy"}""", TestContext.Current.CancellationToken);

        var window = await LoadedWindowAsync();
        Assert.Equal("sk-ant-legacy", window.ViewModel.LlmSettings.ApiKey);

        Choose(window, ProviderKind.OpenRouter);
        Assert.Equal(string.Empty, window.ViewModel.LlmSettings.ApiKey);
        await window.FlushPendingWritesAsync();
    }

    [AvaloniaFact]
    public async Task Clearing_the_field_forgets_that_providers_key_only()
    {
        await ResetAsync();
        var window = await LoadedWindowAsync();
        Choose(window, ProviderKind.OpenRouter);
        window.ViewModel.LlmSettings.ApiKey = "sk-or-123";
        Choose(window, ProviderKind.Anthropic);
        window.ViewModel.LlmSettings.ApiKey = "sk-ant-456";
        window.ViewModel.LlmSettings.ApiKey = string.Empty;
        await window.FlushPendingWritesAsync();

        var second = await LoadedWindowAsync();
        Assert.Equal(string.Empty, second.ViewModel.LlmSettings.ApiKey);
        Choose(second, ProviderKind.OpenRouter);
        Assert.Equal("sk-or-123", second.ViewModel.LlmSettings.ApiKey);
        await second.FlushPendingWritesAsync();
    }
}
