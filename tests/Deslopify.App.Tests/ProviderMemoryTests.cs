using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Llm;

namespace Deslopify.App.Tests;

/// <summary>
/// A preset supplies its generic model hint only when nothing is remembered for that
/// provider. Switching provider and back must not discard the model the user chose.
/// </summary>
public class ProviderMemoryTests
{
    private static LlmSettingsViewModel NewSettings() =>
        new(new FakeLlmProvider().AsService());

    [Fact]
    public void Switching_away_and_back_restores_the_users_model()
    {
        var vm = NewSettings();
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        vm.Model = "gemma3:27b";

        vm.SelectedPreset = ProviderPreset.For(ProviderKind.LmStudio);
        Assert.Equal("local-model", vm.Model);          // LM Studio's own suggestion

        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        Assert.Equal("gemma3:27b", vm.Model);           // not the "llama3.1" hint
        Assert.Equal("http://localhost:11434/v1", vm.BaseUrl);
    }

    [Fact]
    public void Each_provider_keeps_its_own_model()
    {
        var vm = NewSettings();
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        vm.Model = "gemma3:27b";
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.LmStudio);
        vm.Model = "openprose-2-flash";

        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        Assert.Equal("gemma3:27b", vm.Model);
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.LmStudio);
        Assert.Equal("openprose-2-flash", vm.Model);
    }

    [Fact]
    public void A_provider_never_used_still_gets_its_preset_hint()
    {
        var vm = NewSettings();
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        vm.Model = "gemma3:27b";

        vm.SelectedPreset = ProviderPreset.For(ProviderKind.OpenRouter);
        Assert.Equal("anthropic/claude-3.5-sonnet", vm.Model);
        Assert.Equal("https://openrouter.ai/api/v1", vm.BaseUrl);
    }

    [Fact]
    public void The_custom_preset_remembers_its_own_url_and_model()
    {
        var vm = NewSettings();
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Custom);
        vm.BaseUrl = "http://192.168.1.50:8080/v1";
        vm.Model = "my-server-model";

        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Custom);

        Assert.Equal("http://192.168.1.50:8080/v1", vm.BaseUrl);
        Assert.Equal("my-server-model", vm.Model);
    }

    [Fact]
    public void Provider_memory_round_trips_through_settings()
    {
        var source = NewSettings();
        source.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        source.Model = "gemma3:27b";
        source.SelectedPreset = ProviderPreset.For(ProviderKind.LmStudio);
        source.Model = "openprose-2-flash";

        var settings = new AppSettings();
        source.Capture(settings);

        var restored = NewSettings();
        restored.Apply(settings);

        // Currently on LM Studio, as captured.
        Assert.Equal("openprose-2-flash", restored.Model);
        // And Ollama's model is still remembered from the previous session.
        restored.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        Assert.Equal("gemma3:27b", restored.Model);
    }

    [AvaloniaFact]
    public async Task Provider_memory_survives_a_restart()
    {
        var first = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        first.Show();
        await first.LoadSettingsAsync();
        first.ViewModel.LlmSettings.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        first.ViewModel.LlmSettings.Model = "gemma3:27b";
        first.ViewModel.LlmSettings.SelectedPreset = ProviderPreset.For(ProviderKind.LmStudio);
        first.ViewModel.LlmSettings.Model = "openprose-2-flash";
        await first.FlushPendingWritesAsync();

        var second = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        second.Show();
        await second.LoadSettingsAsync();

        second.ViewModel.LlmSettings.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        Assert.Equal("gemma3:27b", second.ViewModel.LlmSettings.Model);
    }

    [Fact]
    public void Blank_values_are_not_remembered()
    {
        var vm = NewSettings();
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        vm.Model = "gemma3:27b";
        vm.Model = "   ";

        vm.SelectedPreset = ProviderPreset.For(ProviderKind.LmStudio);
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);

        Assert.Equal("gemma3:27b", vm.Model);
    }
}
