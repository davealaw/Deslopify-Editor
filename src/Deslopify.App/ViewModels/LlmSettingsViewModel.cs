using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Deslopify.App.Services;
using Deslopify.Llm;

namespace Deslopify.App.ViewModels;

/// <summary>
/// Provider configuration (SPEC §9.2) plus the privacy indicator (§9.4). The only network
/// call it can make is <see cref="TestConnectionAsync"/>, driven by an explicit button.
/// </summary>
public sealed partial class LlmSettingsViewModel : ObservableObject
{
    private readonly LlmService _service;
    private bool _applyingPreset;

    // What the user last used with each provider. A preset only supplies its generic
    // suggestion when nothing is remembered — switching provider and back should not
    // silently discard the model you chose.
    private readonly Dictionary<string, string> _modelByProvider = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _baseUrlByProvider = new(StringComparer.Ordinal);

    // A key belongs to the provider it was typed for and is never offered to another.
    private readonly Dictionary<string, string> _apiKeyByProvider = new(StringComparer.Ordinal);

    public LlmSettingsViewModel(LlmService service)
    {
        _service = service;
        SelectedPreset = ProviderPreset.For(ProviderKind.LmStudio);
    }

    public IReadOnlyList<ProviderPreset> Presets { get; } = ProviderPreset.All;

    public ObservableCollection<string> Genres { get; } = ["fiction", "non-fiction", "unspecified"];

    [ObservableProperty]
    private ProviderPreset _selectedPreset;

    [ObservableProperty]
    private string _baseUrl = "http://localhost:1234/v1";

    [ObservableProperty]
    private string _model = "local-model";

    [ObservableProperty]
    private string _apiKey = string.Empty;

    [ObservableProperty]
    private int _timeoutSeconds = 180;

    [ObservableProperty]
    private string _genreHint = "fiction";

    [ObservableProperty]
    private bool _isTesting;

    [ObservableProperty]
    private string _testResult = string.Empty;

    [ObservableProperty]
    private bool _testSucceeded;

    /// <summary>Fires when the user changes provider config, so the host can persist it.</summary>
    public event EventHandler? ConfigurationChanged;

    /// <summary>
    /// Fires only when the user edits the key field. Switching provider is not an edit, so a key
    /// that merely failed to load is never written back as empty.
    /// </summary>
    public event EventHandler<ApiKeyEdit>? ApiKeyEdited;

    /// <summary>The providers that have a key of their own to load.</summary>
    public static IReadOnlyList<string> KeyedProviders { get; } =
        ProviderPreset.All.Where(p => p.NeedsApiKey).Select(p => p.Kind.ToString()).ToArray();

    /// <summary>
    /// Whether the user has set a provider up (SPEC §8.5) — a SETUP question, and the only
    /// one that makes the AI features unavailable. A provider that is configured but
    /// unreachable (Ollama not running) or unauthenticated (expired plan session) is a
    /// TROUBLESHOOTING question: those stay enabled so the existing error path can say what
    /// actually went wrong, which is more use than a grey button.
    /// </summary>
    [ObservableProperty]
    private bool _isConfigured;

    partial void OnIsConfiguredChanged(bool value) => ConfiguredChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Raised when the app crosses the unconfigured/configured line.</summary>
    public event EventHandler? ConfiguredChanged;

    public bool NeedsApiKey => SelectedPreset.NeedsApiKey;

    public bool UsesHttpEndpoint => SelectedPreset.Kind != ProviderKind.ClaudeCli;

    public string PresetHint => SelectedPreset.Hint;

    /// <summary>SPEC §9.4: the user must be able to see whether text leaves the machine.</summary>
    public bool IsLocal => _service.Locality == ProviderLocality.Local;

    public string LocalityLabel => IsLocal ? "LOCAL" : "REMOTE";

    public string LocalityDetail => IsLocal
        ? "Text stays on this machine."
        : "The passage around a finding is sent to this endpoint when you click Analyze.";

    public string KeyStorageNote => ApiKeyStore.StorageDescription;

    public bool KeyStorageIsInsecure => !ApiKeyStore.IsSecure;

    partial void OnSelectedPresetChanged(ProviderPreset value)
    {
        // Save and restore rather than assigning false: when Apply() is loading saved
        // settings it owns the guard, and clobbering it here let the preset's default
        // model overwrite the user's stored one.
        var outer = _applyingPreset;
        _applyingPreset = true;
        if (value.Kind != ProviderKind.ClaudeCli)
        {
            var key = value.Kind.ToString();
            BaseUrl = _baseUrlByProvider.GetValueOrDefault(key) is { Length: > 0 } url ? url : value.BaseUrl;
            Model = _modelByProvider.GetValueOrDefault(key) is { Length: > 0 } model ? model : value.SuggestedModel;
        }
        ApiKey = KeyFor(value);
        _applyingPreset = outer;

        TestResult = string.Empty;
        RaiseDerived();
        Publish();
    }

    partial void OnBaseUrlChanged(string value)
    {
        Remember(_baseUrlByProvider, value);
        Publish();
    }

    partial void OnModelChanged(string value)
    {
        Remember(_modelByProvider, value);
        Publish();
    }

    private void Remember(Dictionary<string, string> map, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            map[SelectedPreset.Kind.ToString()] = value;
    }
    private string KeyFor(ProviderPreset preset) => preset.NeedsApiKey
        ? _apiKeyByProvider.GetValueOrDefault(preset.Kind.ToString()) ?? string.Empty
        : string.Empty;

    partial void OnApiKeyChanged(string value)
    {
        if (!_applyingPreset && SelectedPreset.NeedsApiKey)
        {
            var provider = SelectedPreset.Kind.ToString();
            _apiKeyByProvider[provider] = value;
            ApiKeyEdited?.Invoke(this, new ApiKeyEdit(provider, value));
        }
        Publish();
    }

    partial void OnTimeoutSecondsChanged(int value) => Publish();
    partial void OnGenreHintChanged(string value) => Publish();

    /// <summary>The one user-initiated call in Settings.</summary>
    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        IsTesting = true;
        TestResult = "Testing…";
        try
        {
            var availability = await _service.ProbeAsync(cancellationToken).ConfigureAwait(true);
            TestSucceeded = availability.IsAvailable;
            TestResult = availability.Message;

            // Testing a provider is setting one up, whatever the answer: an unreachable
            // endpoint the user chose is a troubleshooting problem, not an unconfigured app.
            IsConfigured = true;
        }
        catch (OperationCanceledException)
        {
            TestSucceeded = false;
            TestResult = "Cancelled.";
        }
        catch (Exception ex)
        {
            TestSucceeded = false;
            TestResult = ex.Message;
        }
        finally
        {
            IsTesting = false;
        }
    }

    /// <summary>
    /// Loads stored settings. Raises no ConfigurationChanged: writing back what we just
    /// read would race the concurrent saves against each other, and a half-applied state
    /// could win — which is how the preset's default model used to overwrite a saved one.
    /// </summary>
    public void Apply(AppSettings settings, IReadOnlyDictionary<string, string>? apiKeys = null)
    {
        _applyingPreset = true;
        try
        {
            // Restore per-provider memory first, so selecting the preset can consult it.
            _modelByProvider.Clear();
            foreach (var (provider, model) in settings.LlmModelByProvider)
                _modelByProvider[provider] = model;
            _baseUrlByProvider.Clear();
            foreach (var (provider, url) in settings.LlmBaseUrlByProvider)
                _baseUrlByProvider[provider] = url;

            _apiKeyByProvider.Clear();
            foreach (var (provider, key) in apiKeys ?? new Dictionary<string, string>())
                _apiKeyByProvider[provider] = key;

            SelectedPreset = Enum.TryParse<ProviderKind>(settings.LlmProvider, out var kind)
                ? ProviderPreset.For(kind)
                : ProviderPreset.For(ProviderKind.LmStudio);
            // Assigned AFTER the preset, so the stored values win over the preset defaults.
            BaseUrl = settings.LlmBaseUrl;
            Model = settings.LlmModel;
            TimeoutSeconds = settings.LlmTimeoutSeconds;
            GenreHint = settings.GenreHint;
            ApiKey = KeyFor(SelectedPreset);
            IsConfigured = settings.LlmConfigured ?? false;
        }
        finally
        {
            _applyingPreset = false;
        }

        PushToService();
        RaiseDerived();
    }

    public void Capture(AppSettings settings)
    {
        settings.LlmConfigured = IsConfigured;
        settings.LlmProvider = SelectedPreset.Kind.ToString();
        settings.LlmBaseUrl = BaseUrl;
        settings.LlmModel = Model;
        settings.LlmTimeoutSeconds = TimeoutSeconds;
        settings.GenreHint = GenreHint;
        settings.LlmModelByProvider = new Dictionary<string, string>(_modelByProvider, StringComparer.Ordinal);
        settings.LlmBaseUrlByProvider = new Dictionary<string, string>(_baseUrlByProvider, StringComparer.Ordinal);
    }

    public void PushToService() => _service.Configure(new LlmConfiguration(
        SelectedPreset.Kind,
        BaseUrl,
        Model,
        string.IsNullOrWhiteSpace(ApiKey) ? null : ApiKey,
        TimeoutSeconds,
        GenreHint == "unspecified" ? null : GenreHint));

    private void Publish()
    {
        if (_applyingPreset)
            return;

        // Reaching here means the user changed something in Settings themselves — Apply()
        // holds the guard while loading — which is exactly what "configured" means.
        IsConfigured = true;
        PushToService();
        RaiseDerived();
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseDerived()
    {
        OnPropertyChanged(nameof(NeedsApiKey));
        OnPropertyChanged(nameof(UsesHttpEndpoint));
        OnPropertyChanged(nameof(PresetHint));
        OnPropertyChanged(nameof(IsLocal));
        OnPropertyChanged(nameof(LocalityLabel));
        OnPropertyChanged(nameof(LocalityDetail));
    }
}

/// <summary>The user typed or cleared one provider's key.</summary>
public sealed record ApiKeyEdit(string Provider, string Key);
