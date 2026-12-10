using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Platform;
using SkiaSharp;

namespace Deslopify.App.Tests;

/// <summary>
/// A font that fails to load is silent: Avalonia moves on to the fallback and the app merely
/// looks a little different. Headless drawing fakes typefaces, so this reads the shipped
/// files and checks them against the names the theme asks for.
/// </summary>
public class BundledFontTests
{
    [AvaloniaTheory]
    [InlineData("DsUiFont", new[] { 400, 500, 600, 700, 800 }, false)]
    [InlineData("DsProseFont", new[] { 400, 600, 700 }, true)]
    public void The_theme_names_a_family_the_app_actually_ships(string key, int[] weights, bool italics)
    {
        Assert.True(Application.Current!.TryFindResource(key, out var found));
        var first = Assert.IsType<FontFamily>(found).FamilyNames[0];
        var source = Assert.IsType<FontFamily>(found).Key?.Source;
        Assert.NotNull(source);

        var folder = new Uri("avares://Deslopify.App/Assets/Fonts");
        Assert.Contains("Assets/Fonts", source.ToString());

        var shipped = AssetLoader.GetAssets(folder, null)
            .Where(a => a.AbsolutePath.EndsWith(".ttf", StringComparison.Ordinal))
            .Select(a =>
            {
                using var stream = AssetLoader.Open(a);
                using var face = SKTypeface.FromStream(stream);
                return (face.FamilyName, face.FontWeight, Italic: face.FontSlant != SKFontStyleSlant.Upright);
            })
            .Where(f => f.FamilyName == first)
            .ToList();

        Assert.All(weights, w => Assert.Contains((first, w, false), shipped));
        if (italics)
            Assert.Contains((first, 400, true), shipped);

        Assert.True(AssetLoader.Exists(new Uri($"{folder}/OFL-{first.Replace(" ", "")}.txt")),
            $"{first} ships without its licence");
    }
}
