using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;

namespace Deslopify.App.Tests;

/// <summary>
/// The app's own name and version, which macOS shows in the menu bar and the About box.
/// Both defaulted to Avalonia's, and the version was being derived from a commit hash.
/// </summary>
public class AppIdentityTests
{
    [AvaloniaFact]
    public void The_menu_bar_name_is_ours_and_not_Avalonias()
    {
        // Application.Name — NOT the bundle's CFBundleName — is what macOS puts in the menu
        // bar, so a correctly named .app still said "Avalonia Application" without this.
        Assert.Equal(AppInfo.MenuBarName, Application.Current!.Name);
    }

    [AvaloniaFact]
    public void The_app_menu_is_ours_and_its_About_item_names_this_app()
    {
        var menu = NativeMenu.GetMenu(Application.Current!);
        Assert.NotNull(menu);

        var headers = menu.Items.OfType<NativeMenuItem>()
            .Select(item => item.Header ?? string.Empty)
            .ToList();

        Assert.Contains($"About {AppInfo.DisplayName}", headers);

        // Avalonia's default app menu is a single "About Avalonia" item pointing at its own
        // about box. Supplying any menu at all replaces it; this asserts we actually did.
        Assert.DoesNotContain(headers, h => h.Contains("Avalonia", StringComparison.OrdinalIgnoreCase));
    }

    [AvaloniaFact]
    public void The_about_box_states_the_version_and_links_to_the_repository()
    {
        var about = new AboutWindow();
        about.Show();

        var texts = about.GetVisualDescendants().OfType<TextBlock>()
            .Select(t => t.Text ?? string.Empty)
            .ToList();

        Assert.Contains(AppInfo.DisplayName, texts);
        Assert.Contains($"Version {AppInfo.VersionLine}", texts);

        var link = about.GetVisualDescendants().OfType<HyperlinkButton>().Single();
        Assert.Equal(new Uri(AppInfo.RepositoryUrl), link.NavigateUri);
        // Shown in full rather than behind link text: the URL is worth reading before clicking.
        Assert.Equal(AppInfo.RepositoryUrl, link.Content);
    }

    [Fact]
    public void The_version_comes_from_the_project_and_is_shaped_for_a_plist()
    {
        // Directory.Build.props is the only place a version is written; this is it arriving
        // back through the assembly. CFBundleShortVersionString accepts one to three
        // integers separated by periods and notarization requires it, so the shape is not
        // a preference — make-app-bundle.sh refuses to build anything else.
        Assert.Matches(@"^\d+(\.\d+){0,2}$", AppInfo.Version);
    }

    [Fact]
    public void The_bundle_script_and_the_app_agree_on_the_names_and_the_version_source()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "make-app-bundle.sh"));

        // CFBundleName is the menu bar name and must match Application.Name, or the two
        // surfaces that name the app on macOS say different things.
        Assert.Equal(AppInfo.MenuBarName, ScriptValue(script, "BUNDLE_NAME"));
        Assert.Equal(AppInfo.DisplayName, ScriptValue(script, "BUNDLE_DISPLAY_NAME"));

        // macOS truncates the app menu title; the long name lives in CFBundleDisplayName.
        Assert.True(
            AppInfo.MenuBarName.Length <= 15,
            $"CFBundleName '{AppInfo.MenuBarName}' is long enough for macOS to truncate it.");

        // The version is asked of MSBuild, never restated in the script.
        Assert.Contains("-getProperty:Version", script, StringComparison.Ordinal);
        Assert.Matches(@"<key>CFBundleShortVersionString</key>\s*<string>\$VERSION</string>", script);
        Assert.Matches(@"<key>CFBundleVersion</key>\s*<string>\$VERSION</string>", script);
    }

    private static string ScriptValue(string script, string variable)
    {
        var match = Regex.Match(script, $@"^{Regex.Escape(variable)}=""([^""]*)""", RegexOptions.Multiline);
        Assert.True(match.Success, $"{variable} is not assigned in make-app-bundle.sh.");
        return match.Groups[1].Value;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Deslopify.slnx")))
            dir = dir.Parent;
        return dir?.FullName
            ?? throw new InvalidOperationException("Could not locate repo root (Deslopify.slnx) above the test bin dir.");
    }
}
