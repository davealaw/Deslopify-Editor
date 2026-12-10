using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Deslopify.App.Rendering;

/// <summary>
/// The key to the highlight layer (SPEC §8.6): a category's tint with its actual underline
/// stroke beneath, drawn through <see cref="CategoryPalette"/> — the same brush and the same
/// pen the editor paints with. A legend rendered from a parallel table would eventually
/// describe something the editor no longer does, and a wrong key is worse than none.
/// </summary>
public sealed class CategorySwatch : Control
{
    public static readonly StyledProperty<string?> CategoryProperty =
        AvaloniaProperty.Register<CategorySwatch, string?>(nameof(Category));

    /// <summary>
    /// Draws the category as switched OFF: the stroke keeps its dash pattern, so you can
    /// still tell which category it is, but the tint and the hue are gone. Categorical rather
    /// than a matter of degree — a merely faded swatch among seven pastel ones reads as
    /// "fewer findings", not as "hidden".
    /// </summary>
    public static readonly StyledProperty<bool> IsHiddenProperty =
        AvaloniaProperty.Register<CategorySwatch, bool>(nameof(IsHidden));

    static CategorySwatch()
    {
        AffectsRender<CategorySwatch>(CategoryProperty, IsHiddenProperty);
    }

    public CategorySwatch()
    {
        Width = 26;
        Height = 14;
    }

    public string? Category
    {
        get => GetValue(CategoryProperty);
        set => SetValue(CategoryProperty, value);
    }

    public bool IsHidden
    {
        get => GetValue(IsHiddenProperty);
        set => SetValue(IsHiddenProperty, value);
    }

    private static readonly IPen HiddenOutline = new Pen(new SolidColorBrush(Color.FromArgb(90, 128, 128, 128)), 1);

    private static readonly IBrush HiddenStroke = new SolidColorBrush(Color.FromArgb(150, 128, 128, 128));

    public override void Render(DrawingContext context)
    {
        if (Category is not { Length: > 0 } category)
            return;

        var pen = CategoryPalette.SwatchPenFor(category);
        var block = new Rect(0, 1, Bounds.Width, Bounds.Height - 4);

        if (IsHidden)
        {
            // No tint at all, and the stroke drained to grey: the shape of the category
            // survives so it stays identifiable, the colour does not.
            context.DrawRectangle(null, HiddenOutline, block, 3, 3);
            var greyed = new Pen(HiddenStroke, pen.Thickness, pen.DashStyle, PenLineCap.Flat);
            var hiddenY = Bounds.Height - 3 - (pen.Thickness / 2);
            context.DrawLine(greyed, new Point(0, hiddenY), new Point(Bounds.Width, hiddenY));
            return;
        }

        // A stand-in for a highlighted word: tinted block, category stroke along its foot.
        context.DrawRectangle(CategoryPalette.SwatchBrushFor(category), null, block, 3, 3);

        var y = Bounds.Height - 3 - (pen.Thickness / 2);
        context.DrawLine(pen, new Point(0, y), new Point(Bounds.Width, y));
    }
}
