using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Deslopify.App.Rendering;

/// <summary>
/// A rounded field in a category's highlight tint, to sit behind text. Painted from
/// <see cref="CategoryPalette"/> on every render, so a theme change only needs an invalidate.
/// </summary>
public sealed class CategoryWash : Control
{
    public static readonly StyledProperty<string?> CategoryProperty =
        AvaloniaProperty.Register<CategoryWash, string?>(nameof(Category));

    static CategoryWash()
    {
        AffectsRender<CategoryWash>(CategoryProperty);
    }

    public string? Category
    {
        get => GetValue(CategoryProperty);
        set => SetValue(CategoryProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Category is not { Length: > 0 } category)
            return;

        // Lighter than a highlight: this sits under several lines of text, not one word.
        using (context.PushOpacity(0.5))
            context.DrawRectangle(CategoryPalette.SwatchBrushFor(category), null, new Rect(Bounds.Size), 16, 16);
    }
}
