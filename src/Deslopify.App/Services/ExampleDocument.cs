using System.Reflection;

namespace Deslopify.App.Services;

/// <summary>
/// The bundled first-run sample (SPEC §8.6). Someone arriving from a README gets one chance
/// to see what the tool does, and "open a manuscript first" spends it.
///
/// The prose is written for this purpose and is deliberately NOT drawn from the calibration
/// corpus: that text is unredistributable, and a sample cut from the same material the
/// thresholds were fitted to would be measuring itself.
///
/// It is engineered to show both halves of the tool's claim — that density is the problem,
/// not presence. Several patterns fire because they are genuinely overused in it; two more
/// are present once and stay below their gates, visible only when below-threshold findings
/// are shown; and one ungated provenance tell fires on its single occurrence. A document
/// that lit up every rule would teach the opposite lesson.
/// </summary>
public static class ExampleDocument
{
    public const string Title = "Example chapter";

    /// <summary>What the top bar calls the sample, as it would a manuscript.</summary>
    public const string Heading = "The Lighthouse";

    public const string FileName = "example-chapter.md";

    /// <summary>Loaded from the assembly so it travels inside the app bundle.</summary>
    public static string Text { get; } = Load();

    private static string Load()
    {
        var assembly = typeof(ExampleDocument).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("example-chapter.md", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("The example chapter is missing from the assembly.");

        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
