using System.Text.Json;
using System.Text.Json.Serialization;
using Deslopify.Llm;

namespace Deslopify.App.Services;

public sealed class AppSettings
{
    /// <summary>Rules the user has turned off. Storing the disabled set means new rules ship enabled.</summary>
    [JsonPropertyName("disabledRuleIds")]
    public List<string> DisabledRuleIds { get; set; } = [];

    [JsonPropertyName("autoAnalyze")]
    public bool AutoAnalyze { get; set; }

    /// <summary>Whether below-threshold findings are drawn faintly or hidden entirely (SPEC §4.3).</summary>
    [JsonPropertyName("showSuppressed")]
    public bool ShowSuppressed { get; set; } = true;

    /// <summary>Whether the legend strip is folded away (SPEC §8.6). Expanded by default.</summary>
    [JsonPropertyName("legendCollapsed")]
    public bool LegendCollapsed { get; set; }

    /// <summary>
    /// The user's own filter presets (SPEC §8.4). Built-ins are defined in code and
    /// deliberately absent here: they resolve by category against the packs that are
    /// actually loaded, so freezing them into a file would strand them at today's catalogue.
    /// </summary>
    [JsonPropertyName("filterPresets")]
    public List<StoredFilterPreset> FilterPresets { get; set; } = [];

    /// <summary>Which preset the picker was left showing. Selection state, not the filter itself.</summary>
    [JsonPropertyName("selectedPreset")]
    public string? SelectedPreset { get; set; }

    /// <summary>System, Light or Dark (SPEC §8.3). Unknown values fall back to System.</summary>
    [JsonPropertyName("theme")]
    public string Theme { get; set; } = nameof(AppTheme.System);

    /// <summary>
    /// Recently opened documents, most recent first (SPEC §11).
    ///
    /// This is a list of manuscript PATHS in plain text, which for a tool that makes a point
    /// of not transmitting the writer's prose is a real if minor disclosure — a path names a
    /// working title, a client, a pen name. Hence <c>Clear recent files</c> in the UI, and
    /// hence the cap: a list that grew without bound would be a filing cabinet.
    /// </summary>
    [JsonPropertyName("recentFiles")]
    public List<string> RecentFiles { get; set; } = [];

    /// <summary>
    /// Where the window was and how big (SPEC §11). Null means "never saved", which is not
    /// the same as zero and must not be treated as a position.
    /// </summary>
    [JsonPropertyName("window")]
    public WindowLayout? Window { get; set; }

    // ---- LLM provider configuration (SPEC §9.2). API keys are NOT stored here; see ApiKeyStore. ----

    /// <summary>
    /// Whether the user has actually set up a provider (SPEC §8.5). The provider fields below
    /// all carry plausible defaults, so their presence proves nothing — without this flag the
    /// app believes it has an LM Studio endpoint before the user has opened Settings once,
    /// and the AI tabs would look available on first run.
    ///
    /// Nullable because a settings file written before this key existed says nothing about
    /// intent: <see cref="SettingsStore.LoadAsync"/> resolves absent-file to false (a genuine
    /// first run) and key-missing to true (an existing install, whose tabs must not be taken
    /// away on upgrade).
    /// </summary>
    [JsonPropertyName("llmConfigured")]
    public bool? LlmConfigured { get; set; }

    [JsonPropertyName("llmProvider")]
    public string LlmProvider { get; set; } = nameof(ProviderKind.LmStudio);

    [JsonPropertyName("llmBaseUrl")]
    public string LlmBaseUrl { get; set; } = "http://localhost:1234/v1";

    [JsonPropertyName("llmModel")]
    public string LlmModel { get; set; } = "local-model";

    [JsonPropertyName("llmTimeoutSeconds")]
    public int LlmTimeoutSeconds { get; set; } = 180;

    /// <summary>
    /// The model last used with each provider, so switching away and back restores the
    /// user's choice rather than the preset's generic suggestion.
    /// </summary>
    [JsonPropertyName("llmModelByProvider")]
    public Dictionary<string, string> LlmModelByProvider { get; set; } = [];

    /// <summary>Base URL last used with each provider — chiefly for the Custom preset.</summary>
    [JsonPropertyName("llmBaseUrlByProvider")]
    public Dictionary<string, string> LlmBaseUrlByProvider { get; set; } = [];

    /// <summary>Genre hint injected into every prompt (SPEC §9.3).</summary>
    [JsonPropertyName("genreHint")]
    public string GenreHint { get; set; } = "fiction";

    /// <summary>There is a settings file and it could not be read: these are stand-in defaults.</summary>
    [JsonIgnore]
    public bool Unreadable { get; init; }
}

/// <summary>Which theme the user chose. System follows the OS setting (SPEC §8.3).</summary>
public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>
/// The window's geometry as it sits on disk. Restoring it is subject to
/// <see cref="WindowPlacement"/>: a position saved on a monitor that is no longer attached
/// puts the window somewhere the user cannot see, which is indistinguishable from the app
/// failing to start.
/// </summary>
public sealed class WindowLayout
{
    [JsonPropertyName("x")]
    public int X { get; set; }

    [JsonPropertyName("y")]
    public int Y { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("maximized")]
    public bool Maximized { get; set; }

    /// <summary>The inspector column's width — the splitter position (SPEC §8.1).</summary>
    [JsonPropertyName("inspectorWidth")]
    public double InspectorWidth { get; set; }
}

/// <summary>
/// A user filter preset as it sits on disk: the rules that were enabled when the writer
/// saved it. Stored as the ENABLED set rather than the disabled one, which is the opposite
/// of <see cref="AppSettings.DisabledRuleIds"/> and deliberate — a preset is a snapshot of a
/// chosen pass, so a rule added to a pack afterwards must stay out of it.
/// </summary>
public sealed class StoredFilterPreset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("enabledRuleIds")]
    public List<string> EnabledRuleIds { get; set; } = [];
}

/// <summary>Settings persistence in the per-OS app-data directory (SPEC §11).</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    /// <summary>
    /// Overrides where settings live. Set this and every store that hangs off it — settings,
    /// the API-key fallback file — moves with it.
    ///
    /// It exists because the test suite wrote to the REAL file. Running `dotnet test`
    /// replaced the developer's own provider configuration with defaults, on their own
    /// machine, with no warning and no way to get it back. A test that destroys the data of
    /// whoever runs it is worse than the bug it was written to catch, and "remember to mock
    /// it" is not a mechanism — <c>ProductionDirectory</c> below plus
    /// <c>SettingsIsolationTests</c> make the isolation enforced rather than remembered.
    ///
    /// Also honours DESLOPIFY_SETTINGS_DIR, so a sandbox or a portable install can redirect
    /// it without a code change.
    /// </summary>
    public static string? DirectoryOverride { get; set; }

    /// <summary>Where settings live for a real user. Never written to by a test.</summary>
    public static string ProductionDirectory { get; } = ResolveDirectory();

    public static string DirectoryPath =>
        DirectoryOverride
        ?? Environment.GetEnvironmentVariable("DESLOPIFY_SETTINGS_DIR")
        ?? ProductionDirectory;

    public static string FilePath => Path.Combine(DirectoryPath, "settings.json");

    /// <summary>Settings files that could not be read, which a save must not destroy.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Unread =
        new(StringComparer.Ordinal);

    public static async Task<AppSettings> LoadAsync()
    {
        Unread.TryRemove(FilePath, out _);
        try
        {
            // No file at all is the one state that reliably means "first run".
            if (!File.Exists(FilePath))
                return new AppSettings { LlmConfigured = false };

            var stream = File.OpenRead(FilePath);
            await using var closing = stream.ConfigureAwait(false);
            var settings = await JsonSerializer.DeserializeAsync<AppSettings>(stream, Options).ConfigureAwait(false)
                ?? new AppSettings();

            // Written before the key existed: assume the provider was set up, because the
            // alternative removes AI tabs that worked yesterday on the strength of a guess.
            settings.LlmConfigured ??= true;
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Bad settings must never stop the app from starting. Treated as an existing
            // install rather than a first run: the file was there, we simply could not read it.
            Unread[FilePath] = true;
            return new AppSettings { LlmConfigured = true, Unreadable = true };
        }
    }

    /// <summary>
    /// Serialises writes. Saves are triggered by property changes — a preset applied, a rule
    /// toggled, a provider edited — and several can be in flight at once. Two overlapping
    /// <c>File.Create</c> calls on the same path truncate the file and then interleave their
    /// output into it, which is how a settings.json ends up half-written and unparseable.
    /// </summary>
    private static readonly SemaphoreSlim WriteLock = new(1, 1);

    /// <summary>
    /// Writes preferences atomically.
    ///
    /// Two failures are being fixed here, and they compound: overlapping writes truncating the
    /// live file, and a write interrupted part-way leaving a valid path pointing at invalid
    /// JSON. Serialising through <see cref="WriteLock"/> handles the first; writing a
    /// temporary file and renaming it handles the second, because the rename is atomic — the
    /// old settings stay intact and complete until the new ones are entirely on disk.
    ///
    /// Errors are NOT swallowed any more. "Losing preferences is a nuisance" was true of one
    /// lost preference and false of a settings file that had silently stopped being written:
    /// the user finds out at the next launch, when their provider config is gone. The caller
    /// reports it.
    /// </summary>
    public static async Task SaveAsync(AppSettings settings)
    {
        await WriteLock.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(DirectoryPath);

            if (Unread.ContainsKey(FilePath))
            {
                UnreadableFile.SetAside(FilePath);
                Unread.TryRemove(FilePath, out _);
            }

            var temporary = FilePath + ".tmp";
            // ConfigureAwait on the close too: it flushes, so it really is asynchronous, and
            // resuming on a caller's thread that has gone would hold WriteLock for ever.
            var stream = File.Create(temporary);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, settings, Options).ConfigureAwait(false);
            }

            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            WriteLock.Release();
        }
    }

    private static string ResolveDirectory()
    {
        // SPEC §11: %APPDATA%, ~/Library/Application Support, ~/.config. .NET maps
        // ApplicationData to ~/.config on macOS, so name that platform explicitly.
        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "Deslopify");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Deslopify");
    }
}
