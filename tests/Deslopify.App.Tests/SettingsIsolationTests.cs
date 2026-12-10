using Deslopify.App.Services;

namespace Deslopify.App.Tests;

/// <summary>
/// The suite must not touch the data of whoever runs it.
///
/// It did. `dotnet test` wrote the real ~/Library/Application Support/Deslopify/settings.json
/// and the real macOS Keychain entry, so a contributor running the tests once lost their
/// provider configuration — a test that destroys the data of whoever runs it is worse than
/// any bug it was written to catch. These tests are the enforcement half of
/// <see cref="TestStorageIsolation"/>: that redirects the stores, this fails if the
/// redirection is ever removed, bypassed, or quietly reset by another test.
///
/// Placed in the settings-file collection so it cannot run alongside the tests that exercise
/// settings persistence, which would make its verdict a matter of timing.
/// </summary>
[Collection("settings-file")]
public class SettingsIsolationTests
{
    [Fact]
    public void Settings_are_redirected_away_from_the_real_user_directory()
    {
        Assert.NotNull(SettingsStore.DirectoryOverride);
        Assert.NotEqual(SettingsStore.ProductionDirectory, SettingsStore.DirectoryPath);
        Assert.StartsWith(TestStorageIsolation.Root, SettingsStore.DirectoryPath, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every store hanging off the settings root moves with it. The API-key fallback is the
    /// one that would otherwise be missed, because on macOS it is not a file at all.
    /// </summary>
    [Fact]
    public void The_api_key_never_reaches_the_real_keychain()
    {
        Assert.False(ApiKeyStore.IsSecure);
        Assert.Contains("plain text", ApiKeyStore.StorageDescription, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The guard proper: the production file is byte-identical to what it was when the run
    /// began. Asserting on the path alone would pass for any test that resolved the path
    /// itself, and one of them will eventually.
    /// </summary>
    [Fact]
    public void The_real_settings_file_is_not_modified_by_the_test_run()
    {
        Assert.Equal(
            TestStorageIsolation.ProductionFingerprintAtStart,
            TestStorageIsolation.FingerprintProductionSettings());
    }

    /// <summary>
    /// Writing through the store lands in the temp root and nowhere near production — the
    /// end-to-end version of the two assertions above.
    /// </summary>
    [Fact]
    public async Task A_save_writes_inside_the_temp_root_and_not_into_production()
    {
        await SettingsStore.SaveAsync(new AppSettings { LlmModel = "isolation-probe" });

        Assert.StartsWith(TestStorageIsolation.Root, SettingsStore.FilePath, StringComparison.Ordinal);
        Assert.Contains("isolation-probe",
            await File.ReadAllTextAsync(SettingsStore.FilePath, TestContext.Current.CancellationToken),
            StringComparison.Ordinal);

        var production = Path.Combine(SettingsStore.ProductionDirectory, "settings.json");
        if (File.Exists(production))
        {
            Assert.DoesNotContain("isolation-probe",
                await File.ReadAllTextAsync(production, TestContext.Current.CancellationToken),
                StringComparison.Ordinal);
        }
    }
}
