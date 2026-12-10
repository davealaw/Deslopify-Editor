using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Deslopify.App.Services;

namespace Deslopify.App.Tests;

/// <summary>
/// Redirects every persistent store away from the real user's data BEFORE any test runs.
///
/// This is a [ModuleInitializer] rather than a fixture, a base class, or a convention,
/// because the failure it prevents already happened: the suite wrote to
/// ~/Library/Application Support/Deslopify/settings.json and to the developer's macOS
/// Keychain, so running `dotnet test` replaced their own provider configuration with
/// defaults. A module initializer runs before the first test in the assembly and cannot be
/// forgotten by a new test class, which is the property that matters — anything a test author
/// has to remember is something the next test author will not.
///
/// <see cref="SettingsIsolationTests"/> is the other half: this makes the isolation happen,
/// that one proves it happened.
/// </summary>
internal static class TestStorageIsolation
{
    /// <summary>A directory of this run's own, deleted by nobody — the OS reaps temp.</summary>
    public static string Root { get; private set; } = string.Empty;

    /// <summary>
    /// The production settings file's content when the run started, so a test that writes to
    /// it can be caught rather than merely discouraged. Null when there was no file.
    /// </summary>
    public static string? ProductionFingerprintAtStart { get; private set; }

    [ModuleInitializer]
    public static void Redirect()
    {
        ProductionFingerprintAtStart = FingerprintProductionSettings();

        Root = Directory.CreateTempSubdirectory("deslopify-tests-").FullName;
        SettingsStore.DirectoryOverride = Root;

        // The keychain is not a directory, so redirecting the settings root does not cover
        // it. Forcing the plaintext fallback puts the key in Root with everything else.
        ApiKeyStore.UseKeychainOverride = false;
    }

    /// <summary>Hash rather than mtime: it survives a write that happens to restore the same bytes.</summary>
    public static string? FingerprintProductionSettings()
    {
        var path = Path.Combine(SettingsStore.ProductionDirectory, "settings.json");
        try
        {
            if (!File.Exists(path))
                return null;
            return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
