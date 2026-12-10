using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Llm;

namespace Deslopify.App.Tests;

public class LlmSettingsTests
{
    private static LlmSettingsViewModel NewSettings(out FakeLlmProvider provider)
    {
        provider = new FakeLlmProvider();
        return new LlmSettingsViewModel(provider.AsService());
    }

    [Fact]
    public void Default_provider_is_lm_studio_and_reads_as_local()
    {
        var vm = NewSettings(out _);
        Assert.Equal(ProviderKind.LmStudio, vm.SelectedPreset.Kind);
        Assert.Equal("http://localhost:1234/v1", vm.BaseUrl);
        Assert.True(vm.IsLocal);
        Assert.Equal("LOCAL", vm.LocalityLabel);
        Assert.Contains("stays on this machine", vm.LocalityDetail);
    }

    [Fact]
    public void Choosing_a_preset_prefills_url_and_model()
    {
        var vm = NewSettings(out _);
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);

        Assert.Equal("http://localhost:11434/v1", vm.BaseUrl);
        Assert.Equal("llama3.1", vm.Model);
        Assert.False(vm.NeedsApiKey);
    }

    [Fact]
    public void A_remote_preset_reads_as_remote_and_asks_for_a_key()
    {
        var vm = NewSettings(out _);
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.OpenRouter);

        Assert.False(vm.IsLocal);
        Assert.Equal("REMOTE", vm.LocalityLabel);
        Assert.Contains("sent to this endpoint", vm.LocalityDetail);
        Assert.True(vm.NeedsApiKey);
    }

    [Fact]
    public void Switching_to_a_keyless_preset_clears_any_key()
    {
        var vm = NewSettings(out _);
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.OpenRouter);
        vm.ApiKey = "sk-secret";

        vm.SelectedPreset = ProviderPreset.For(ProviderKind.LmStudio);
        Assert.Equal(string.Empty, vm.ApiKey);
    }

    [Fact]
    public void The_claude_cli_preset_hides_the_http_fields_and_is_remote()
    {
        var vm = NewSettings(out _);
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.ClaudeCli);

        Assert.False(vm.UsesHttpEndpoint);
        Assert.False(vm.NeedsApiKey);
        Assert.False(vm.IsLocal);   // the CLI reaches Anthropic
    }

    [Fact]
    public void Settings_round_trip_through_capture_and_apply()
    {
        var vm = NewSettings(out _);
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.Ollama);
        vm.Model = "qwen2.5";
        vm.TimeoutSeconds = 120;
        vm.GenreHint = "non-fiction";

        var settings = new AppSettings();
        vm.Capture(settings);

        var restored = NewSettings(out _);
        restored.Apply(settings);

        Assert.Equal(ProviderKind.Ollama, restored.SelectedPreset.Kind);
        Assert.Equal("qwen2.5", restored.Model);
        Assert.Equal(120, restored.TimeoutSeconds);
        Assert.Equal("non-fiction", restored.GenreHint);
    }

    [Fact]
    public void An_unknown_saved_provider_falls_back_to_the_default()
    {
        var vm = NewSettings(out _);
        vm.Apply(new AppSettings { LlmProvider = "SomeProviderFromTheFuture" }, null);
        Assert.Equal(ProviderKind.LmStudio, vm.SelectedPreset.Kind);
    }

    [Fact]
    public async Task Test_connection_reports_success()
    {
        var vm = NewSettings(out var provider);
        await vm.TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, provider.ProbeCalls);
        Assert.True(vm.TestSucceeded);
        Assert.Contains("ready", vm.TestResult);
        Assert.False(vm.IsTesting);
    }

    [Fact]
    public async Task Test_connection_reports_failure_without_throwing()
    {
        var vm = NewSettings(out var provider);
        provider.Availability = ProviderAvailability.Unavailable("Connection refused — is LM Studio running?");

        await vm.TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.False(vm.TestSucceeded);
        Assert.Contains("LM Studio running", vm.TestResult);
        Assert.False(vm.IsTesting);
    }

    [Fact]
    public void Genre_unspecified_sends_no_hint_to_the_provider()
    {
        var provider = new FakeLlmProvider();
        var service = provider.AsService();
        var vm = new LlmSettingsViewModel(service) { GenreHint = "unspecified" };
        vm.PushToService();

        Assert.Null(service.Configuration.GenreHint);
    }

    [Fact]
    public void Configuration_flows_through_to_the_service()
    {
        var provider = new FakeLlmProvider();
        var service = provider.AsService();
        var vm = new LlmSettingsViewModel(service)
        {
            BaseUrl = "http://localhost:9999/v1",
            Model = "custom",
            TimeoutSeconds = 45,
        };

        Assert.Equal("http://localhost:9999/v1", service.Configuration.BaseUrl);
        Assert.Equal("custom", service.Configuration.Model);
        Assert.Equal(45, service.Configuration.TimeoutSeconds);
    }

    [Fact]
    public void Key_storage_note_is_honest_about_the_platform()
    {
        var vm = NewSettings(out _);
        Assert.False(string.IsNullOrWhiteSpace(vm.KeyStorageNote));

        // The note must describe where the key ACTUALLY goes in this run. Under test that is
        // the plaintext fallback, because the suite must not write the developer's keychain
        // (see TestStorageIsolation) — so the platform policy is asserted separately from the
        // effective one, rather than the test quietly asserting the override.
        Assert.Equal(!ApiKeyStore.IsSecure, vm.KeyStorageIsInsecure);
        Assert.Equal(OperatingSystem.IsMacOS(), ApiKeyStore.PlatformIsSecure);
    }

    [Fact]
    public void Api_keys_never_reach_the_settings_file()
    {
        var vm = NewSettings(out _);
        vm.SelectedPreset = ProviderPreset.For(ProviderKind.OpenRouter);
        vm.ApiKey = "sk-must-not-be-persisted-here";

        var settings = new AppSettings();
        vm.Capture(settings);

        var json = System.Text.Json.JsonSerializer.Serialize(settings);
        Assert.DoesNotContain("sk-must-not-be-persisted-here", json);
    }
}
