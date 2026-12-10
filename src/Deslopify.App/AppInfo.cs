using System.Reflection;

namespace Deslopify.App;

/// <summary>
/// What the app calls itself — to macOS, and to the reader of the About box.
/// </summary>
/// <remarks>
/// The version is deliberately NOT written here. It is read back out of the assembly,
/// which got it from <c>Directory.Build.props</c>, which is also where
/// <c>scripts/make-app-bundle.sh</c> reads it for the bundle's plist. One number, three
/// places it shows up, no chance of them disagreeing.
/// </remarks>
public static class AppInfo
{
    /// <summary>
    /// The name macOS shows in the menu bar, and it must equal <c>CFBundleName</c> in
    /// <c>scripts/make-app-bundle.sh</c>. Short on purpose: macOS truncates the app menu
    /// title past about 15 characters, so the full <see cref="DisplayName"/> would be cut.
    /// Without this, Avalonia's default <c>Application.Name</c> puts "Avalonia Application"
    /// in the menu bar of a correctly named bundle.
    /// </summary>
    public const string MenuBarName = "Deslopify";

    /// <summary>The full name, for the About box, Finder, and anywhere with room for it.</summary>
    public const string DisplayName = "Deslopify Editor";

    /// <summary>One sentence on what the app is, for the About box.</summary>
    public const string Tagline =
        "Highlights AI-writing patterns in prose and lets you fix them one at a time.";

    public const string RepositoryUrl = "https://github.com/davealaw/deslopify-editor";

    /// <summary>The marketing version, e.g. <c>0.9.0</c>.</summary>
    public static string Version { get; } = ReadVersion().Version;

    /// <summary>
    /// The commit the build came from, when there is one. The bundle script passes
    /// <c>SourceRevisionId</c> to publish, and .NET appends it to the informational version;
    /// a <c>dotnet run</c> build has no revision and says nothing rather than guessing.
    /// </summary>
    public static string? SourceRevision { get; } = ReadVersion().Revision;

    /// <summary>The version as the About box states it: "0.9.0" or "0.9.0 (53ddad1)".</summary>
    public static string VersionLine =>
        SourceRevision is null ? Version : $"{Version} ({SourceRevision})";

    private static (string Version, string? Revision) ReadVersion()
    {
        var assembly = typeof(AppInfo).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (string.IsNullOrWhiteSpace(informational))
            return (assembly.GetName().Version?.ToString(3) ?? "0.0.0", null);

        // "0.9.0+53ddad1" — everything after '+' is build metadata, which for us is the commit.
        var plus = informational.IndexOf('+');
        return plus < 0
            ? (informational, null)
            : (informational[..plus], informational[(plus + 1)..] is { Length: > 0 } r ? r : null);
    }
}
