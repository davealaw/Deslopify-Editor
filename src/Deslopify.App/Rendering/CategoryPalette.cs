using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Deslopify.Core.Models;

namespace Deslopify.App.Rendering;

/// <summary>
/// Highlight colors: hue carries the rule's category, alpha carries severity, and
/// gate-suppressed findings render fainter still (SPEC §8.2, §4.3).
///
/// The hues are tuned PER THEME VARIANT, and every entry point resolves the variant when it
/// is called rather than when the class is first touched. A palette captured once at startup
/// would survive a runtime theme switch and go on painting light-theme hues on a dark
/// background — the tints muddy, the underlines barely visible — while every other part of
/// the window had already changed. Anything that caches a brush or pen from here (the editor
/// highlights do, via <see cref="FindingRange"/>) has to be rebuilt when the variant changes.
/// </summary>
public static class CategoryPalette
{
    /// <summary>
    /// Mid-tone hues, sitting on a near-white page. Dark enough to read as ink.
    /// </summary>
    private static readonly Dictionary<string, Color> LightByCategory = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chatbot-residue"] = Color.FromRgb(220, 50, 50),
        ["language"] = Color.FromRgb(225, 120, 35),
        ["rhetoric"] = Color.FromRgb(70, 130, 240),
        ["typography"] = Color.FromRgb(120, 90, 210),
        ["narration"] = Color.FromRgb(190, 70, 190),
        ["rhythm"] = Color.FromRgb(30, 150, 140),
        ["dialogue"] = Color.FromRgb(200, 150, 30),
        ["description"] = Color.FromRgb(90, 160, 70),
    };

    /// <summary>
    /// The same eight hues lifted for a dark page. Not the light values reused: at these
    /// alphas a mid-tone blue over a near-black background is indistinguishable from the
    /// background, so the whole category-by-hue scheme quietly stops working. Lightened
    /// rather than re-chosen, so a reader who switches themes still recognises each category.
    /// </summary>
    private static readonly Dictionary<string, Color> DarkByCategory = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chatbot-residue"] = Color.FromRgb(255, 105, 97),
        ["language"] = Color.FromRgb(255, 168, 90),
        ["rhetoric"] = Color.FromRgb(120, 175, 255),
        ["typography"] = Color.FromRgb(178, 152, 245),
        ["narration"] = Color.FromRgb(232, 130, 232),
        ["rhythm"] = Color.FromRgb(80, 205, 190),
        ["dialogue"] = Color.FromRgb(240, 200, 90),
        ["description"] = Color.FromRgb(145, 210, 120),
    };

    /// <summary>
    /// The same distinction again, in a channel that survives colour blindness, greyscale
    /// printing and a bad projector (SPEC §8.6). Hue and stroke carry the category together;
    /// neither is load-bearing alone. Dash pattern and thickness vary in pairs so no two
    /// categories are told apart by thickness alone, which is the weaker of the two signals.
    /// </summary>
    private static readonly Dictionary<string, UnderlineStyle> UnderlineByCategory =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["chatbot-residue"] = new([], 2.4),              // solid and heavy: never gated, never subtle
            ["language"] = new([3, 2], 1.6),                 // dashed
            ["rhetoric"] = new([1, 2], 1.6),                 // dotted
            ["typography"] = new([5, 2, 1, 2], 1.4),         // dash-dot
            ["narration"] = new([6, 3], 2.0),                // long dash
            ["rhythm"] = new([1, 3], 2.4),                   // wide dots
            ["dialogue"] = new([2, 2], 1.2),                 // fine dashes
            ["description"] = new([], 1.2),                  // solid and fine
        };

    private static readonly UnderlineStyle FallbackUnderline = new([4, 4], 1.0);

    private static readonly Color LightFallback = Color.FromRgb(130, 130, 130);

    private static readonly Color DarkFallback = Color.FromRgb(170, 170, 170);

    /// <summary>
    /// The variant in force right now, read from the live application. Resolved on every call
    /// so a theme switch takes effect without anything here being reset — see the class
    /// remarks. Falls back to Light when there is no application, which is the case in the
    /// plain unit tests and is the historical default.
    /// </summary>
    public static ThemeVariant CurrentVariant =>
        Application.Current?.ActualThemeVariant == ThemeVariant.Dark
            ? ThemeVariant.Dark
            : ThemeVariant.Light;

    private static Color ColorFor(string category, ThemeVariant variant) =>
        variant == ThemeVariant.Dark
            ? DarkByCategory.GetValueOrDefault(category, DarkFallback)
            : LightByCategory.GetValueOrDefault(category, LightFallback);

    /// <summary>A category's underline: dash pattern in stroke-widths, plus thickness.</summary>
    public readonly record struct UnderlineStyle(IReadOnlyList<double> Dashes, double Thickness);

    public static UnderlineStyle UnderlineFor(Rule rule) =>
        UnderlineByCategory.GetValueOrDefault(rule.Category, FallbackUnderline);

    /// <summary>
    /// The legend's entry points (SPEC §8.6). They take a category name rather than a rule
    /// and answer at Minor severity — the middle of the three — so a swatch stands for the
    /// category rather than for whichever rule happened to be asked. Everything else routes
    /// through the same two methods the editor draws with, so a legend cannot drift from
    /// what it claims to explain.
    /// </summary>
    public static IBrush SwatchBrushFor(string category) => SwatchBrushFor(category, CurrentVariant);

    public static IPen SwatchPenFor(string category) => SwatchPenFor(category, CurrentVariant);

    public static IBrush SwatchBrushFor(string category, ThemeVariant variant) =>
        BrushFor(Representative(category), suppressed: false, variant);

    public static IPen SwatchPenFor(string category, ThemeVariant variant) =>
        PenFor(Representative(category), suppressed: false, variant);

    private static Rule Representative(string category) => new(
        Id: $"legend.{category}",
        Name: category,
        Category: category,
        Severity: Severity.Minor,
        Matcher: new RegexMatcher(["(?!)"]),
        Doc: new RuleDoc(category, category, category, [], []));

    /// <summary>
    /// The underline pen. Opaque where the fill is a tint: the stroke is the part that has to
    /// read at a glance, and a suppressed finding still halves it so the gate stays visible.
    /// </summary>
    public static IPen PenFor(Rule rule, bool suppressed) => PenFor(rule, suppressed, CurrentVariant);

    public static IPen PenFor(Rule rule, bool suppressed, ThemeVariant variant)
    {
        var style = UnderlineFor(rule);
        var color = ColorFor(rule.Category, variant);
        var alpha = rule.Severity switch
        {
            Severity.Major => 235,
            Severity.Minor => 200,
            _ => 160,
        };
        if (suppressed)
            alpha = (byte)(alpha * 0.5);

        return new Pen(
            new SolidColorBrush(Color.FromArgb((byte)alpha, color.R, color.G, color.B)),
            style.Thickness,
            style.Dashes.Count == 0 ? null : new DashStyle(style.Dashes, 0),
            PenLineCap.Flat);
    }

    /// <summary>Every category must be distinguishable without colour — asserted by tests.</summary>
    public static IReadOnlyDictionary<string, UnderlineStyle> Underlines => UnderlineByCategory;

    public static IBrush BrushFor(Rule rule, bool suppressed) => BrushFor(rule, suppressed, CurrentVariant);

    public static IBrush BrushFor(Rule rule, bool suppressed, ThemeVariant variant)
    {
        var color = ColorFor(rule.Category, variant);
        var alpha = rule.Severity switch
        {
            Severity.Major => 110,
            Severity.Minor => 78,
            _ => 52,
        };
        if (suppressed)
            alpha = (byte)(alpha * 0.45);
        return new SolidColorBrush(Color.FromArgb((byte)alpha, color.R, color.G, color.B));
    }
}
