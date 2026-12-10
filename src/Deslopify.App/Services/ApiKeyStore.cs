using System.Diagnostics;
using System.Text.Json;

namespace Deslopify.App.Services;

/// <summary>
/// API-key storage (SPEC §9.2): the OS keychain where available, otherwise a file in the
/// app-data directory. The fallback is deliberately visible in the UI — a key sitting in
/// plaintext is the user's call to make knowingly, not a silent downgrade.
/// </summary>
public static class ApiKeyStore
{
    private const string ServiceName = "Deslopify Editor";

    /// <summary>The one account used before each provider had its own.</summary>
    private const string LegacyAccount = "llm-api-key";

    /// <summary>
    /// Forces the plaintext fallback instead of the OS keychain.
    ///
    /// Same reason <see cref="SettingsStore.DirectoryOverride"/> exists, and found by looking
    /// for the same shape next door: the suite was writing the developer's REAL keychain
    /// entry, because every path that saves provider settings saves the key with them. A test
    /// run must not touch a credential store it did not create. Tests set this false and the
    /// fallback file lands in the redirected settings directory.
    /// </summary>
    public static bool? UseKeychainOverride { get; set; }

    /// <summary>Whether this platform has a keychain at all, ignoring any override.</summary>
    public static bool PlatformIsSecure => OperatingSystem.IsMacOS();

    /// <summary>True when keys go to the OS keychain; false means the plaintext fallback.</summary>
    public static bool IsSecure => UseKeychainOverride ?? PlatformIsSecure;

    public static string StorageDescription => IsSecure
        ? "Stored in your macOS Keychain."
        : "Stored in plain text in the settings folder — this platform has no keychain integration yet.";

    private static string FallbackPath => Path.Combine(SettingsStore.DirectoryPath, "llm-key.json");

    private static string AccountFor(string provider) => $"{LegacyAccount}.{provider}";

    /// <summary>Runs `security` with these arguments. A parameter so tests never reach a real keychain.</summary>
    internal delegate Task<(int ExitCode, string Output)?> SecurityRunner(IReadOnlyList<string> arguments);

    /// <summary>One at a time and in order: the key is saved as it is typed.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// The stored key for each of these providers. A key saved before keys were per provider
    /// belongs to <paramref name="legacyOwner"/>, the provider that was selected with it.
    /// </summary>
    public static async Task<Dictionary<string, string>> LoadAllAsync(
        IReadOnlyList<string> providers, string? legacyOwner)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return IsSecure
                ? await LoadFromKeychainAsync(RunSecurityAsync, providers, legacyOwner).ConfigureAwait(false)
                : await LoadFromFileAsync(legacyOwner).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Stores one provider's key, or forgets it when empty. Other providers are untouched.</summary>
    public static async Task SaveAsync(string provider, string? apiKey)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsSecure)
                await SaveToKeychainAsync(RunSecurityAsync, AccountFor(provider), apiKey).ConfigureAwait(false);
            else
                await SaveToFileAsync(provider, apiKey).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static async Task<Dictionary<string, string>> LoadFromKeychainAsync(
        SecurityRunner run, IReadOnlyList<string> providers, string? legacyOwner)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var provider in providers)
        {
            if (await FindAsync(run, AccountFor(provider)).ConfigureAwait(false) is { } key)
                keys[provider] = key;
        }

        if (legacyOwner is not null && !keys.ContainsKey(legacyOwner)
            && await FindAsync(run, LegacyAccount).ConfigureAwait(false) is { } legacy)
        {
            keys[legacyOwner] = legacy;

            // The old item goes only once the new one is known to exist.
            if (await SaveToKeychainAsync(run, AccountFor(legacyOwner), legacy).ConfigureAwait(false))
            {
                await run(["delete-generic-password", "-s", ServiceName, "-a", LegacyAccount])
                    .ConfigureAwait(false);
            }
        }

        return keys;
    }

    private static async Task<string?> FindAsync(SecurityRunner run, string account)
    {
        var result = await run(["find-generic-password", "-s", ServiceName, "-a", account, "-w"])
            .ConfigureAwait(false);
        if (result is not { ExitCode: 0 } found || string.IsNullOrWhiteSpace(found.Output))
            return null;
        return found.Output.TrimEnd('\r', '\n');
    }

    private static async Task<bool> SaveToKeychainAsync(SecurityRunner run, string account, string? apiKey)
    {
        // -U updates in place when the item already exists.
        var result = await run(string.IsNullOrEmpty(apiKey)
                ? ["delete-generic-password", "-s", ServiceName, "-a", account]
                : ["add-generic-password", "-U", "-s", ServiceName, "-a", account, "-w", apiKey])
            .ConfigureAwait(false);
        return result is { ExitCode: 0 };
    }

    private static async Task<(KeyFile Keys, bool Unreadable)> ReadFileAsync()
    {
        try
        {
            if (!File.Exists(FallbackPath))
                return (new KeyFile(), false);
            var json = await File.ReadAllTextAsync(FallbackPath).ConfigureAwait(false);
            return (JsonSerializer.Deserialize<KeyFile>(json) ?? new KeyFile(), false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return (new KeyFile(), true);
        }
    }

    private static async Task<Dictionary<string, string>> LoadFromFileAsync(string? legacyOwner)
    {
        var (file, _) = await ReadFileAsync().ConfigureAwait(false);

        if (legacyOwner is not null && !file.Keys.ContainsKey(legacyOwner) && !string.IsNullOrEmpty(file.ApiKey))
        {
            file.Keys[legacyOwner] = file.ApiKey;
            file.ApiKey = null;
            await WriteFileAsync(file).ConfigureAwait(false);
        }

        return new Dictionary<string, string>(file.Keys, StringComparer.Ordinal);
    }

    private static async Task SaveToFileAsync(string provider, string? apiKey)
    {
        var (file, unreadable) = await ReadFileAsync().ConfigureAwait(false);
        if (unreadable)
        {
            if (string.IsNullOrEmpty(apiKey))
                return;
            UnreadableFile.SetAside(FallbackPath);
        }

        if (string.IsNullOrEmpty(apiKey))
            file.Keys.Remove(provider);
        else
            file.Keys[provider] = apiKey;

        await WriteFileAsync(file).ConfigureAwait(false);
    }

    private static async Task WriteFileAsync(KeyFile file)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DirectoryPath);
            if (file.Keys.Count == 0 && string.IsNullOrEmpty(file.ApiKey))
            {
                File.Delete(FallbackPath);
                return;
            }

            var temporary = FallbackPath + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(file)).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temporary, FallbackPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Failing to persist a key is a nuisance, not a crash.
        }
    }

    private static async Task<(int ExitCode, string Output)?> RunSecurityAsync(IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "/usr/bin/security",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                return null;

            var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            await process.WaitForExitAsync().ConfigureAwait(false);
            return (process.ExitCode, output);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    private sealed class KeyFile
    {
        /// <summary>The single key written before keys were per provider.</summary>
        public string? ApiKey { get; set; }

        public Dictionary<string, string> Keys { get; set; } = [];
    }
}
