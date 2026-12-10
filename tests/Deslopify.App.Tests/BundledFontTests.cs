using System.Buffers.Binary;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Platform;

namespace Deslopify.App.Tests;

/// <summary>
/// A font that fails to load is silent: Avalonia moves on to the fallback and the app merely
/// looks a little different. Headless drawing fakes typefaces, so this reads the shipped
/// files and checks them against the names the theme asks for.
///
/// The files are parsed HERE, from their bytes, not through <c>SKTypeface</c>. On macOS Skia
/// asks CoreText, and the macOS 15 CI runner answered weight 0 for PlusJakartaSans-700 —
/// both through <c>FontWeight</c> and through the OS/2 table CoreText handed back — while
/// the file itself declares 700. The question is what the file declares, not what one OS
/// version's font service makes of it.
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
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                return Describe(buffer.ToArray(), a.AbsolutePath);
            })
            .Where(f => f.Family == first)
            .ToList();

        Assert.All(weights, w => Assert.Contains((first, w, false), shipped));
        if (italics)
            Assert.Contains((first, 400, true), shipped);

        Assert.True(AssetLoader.Exists(new Uri($"{folder}/OFL-{first.Replace(" ", "")}.txt")),
            $"{first} ships without its licence");
    }

    /// <summary>
    /// Family: the typographic family (name id 16) when present, else the legacy family (1),
    /// Windows platform, UTF-16BE — the name a font picker groups weights under. Weight:
    /// OS/2 usWeightClass. Italic: OS/2 fsSelection bit 0.
    /// </summary>
    private static (string Family, int Weight, bool Italic) Describe(byte[] font, string what)
    {
        var os2 = Table(font, "OS/2", what);
        var name = Table(font, "name", what);

        var count = U16(name, 2);
        var strings = name[U16(name, 4)..];
        string? legacy = null, typographic = null;
        for (var i = 0; i < count; i++)
        {
            var rec = name.Slice(6 + 12 * i, 12);
            if (U16(rec, 0) != 3) continue; // Windows platform
            var text = Encoding.BigEndianUnicode.GetString(strings.Slice(U16(rec, 10), U16(rec, 8)));
            switch (U16(rec, 6))
            {
                case 1: legacy ??= text; break;
                case 16: typographic ??= text; break;
            }
        }

        var family = typographic ?? legacy;
        Assert.True(family is not null, $"{what} names no family");
        return (family!, U16(os2, 4), (U16(os2, 62) & 1) != 0);
    }

    private static ReadOnlySpan<byte> Table(byte[] font, string tag, string what)
    {
        var tags = U16(font, 4);
        for (var i = 0; i < tags; i++)
        {
            var entry = font.AsSpan(12 + 16 * i, 16);
            if (Encoding.ASCII.GetString(entry[..4]) != tag) continue;
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
            return font.AsSpan(offset, length);
        }
        Assert.Fail($"{what} has no {tag} table");
        return default;
    }

    private static int U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
}
