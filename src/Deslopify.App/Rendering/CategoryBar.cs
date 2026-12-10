using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Rendering;

/// <summary>
/// The score split by category, in the colours of <see cref="CategoryPalette"/>. It paints
/// from the palette on every render, so a theme change only needs an invalidate.
/// </summary>
public sealed class CategoryBar : Control
{
    public static readonly StyledProperty<IReadOnlyList<CategoryShare>?> SharesProperty =
        AvaloniaProperty.Register<CategoryBar, IReadOnlyList<CategoryShare>?>(nameof(Shares));

    private const double Gap = 3;

    static CategoryBar()
    {
        AffectsRender<CategoryBar>(SharesProperty);
    }

    public CategoryBar()
    {
        Height = 9;
    }

    public IReadOnlyList<CategoryShare>? Shares
    {
        get => GetValue(SharesProperty);
        set => SetValue(SharesProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Shares is not { Count: > 0 } shares)
            return;

        // Every segment gets a sliver of its own first, so a small category stays visible.
        var minimum = Bounds.Height;
        var free = Math.Max(0, Bounds.Width - (Gap * (shares.Count - 1)) - (minimum * shares.Count));
        var x = 0.0;

        foreach (var share in shares)
        {
            var width = minimum + (free * share.Share);
            var brush = CategoryPalette.SwatchPenFor(share.Category).Brush;
            context.DrawRectangle(brush, null, new Rect(x, 0, width, Bounds.Height),
                Bounds.Height / 2, Bounds.Height / 2);
            x += width + Gap;
        }
    }
}
