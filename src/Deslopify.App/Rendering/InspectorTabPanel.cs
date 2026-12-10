using Avalonia;
using Avalonia.Controls;

namespace Deslopify.App.Rendering;

/// <summary>
/// Lays the inspector's tabs out in two deliberate groups (SPEC §8.5): the tabs that work
/// offline, then the tabs that need a provider.
///
/// A <c>WrapPanel</c> produced two rows too, but the break landed wherever the width ran out
/// — an artifact that happened to look like a grouping and would stop being one the moment
/// somebody renamed a tab or dragged the splitter. Here the break is the offline/AI boundary
/// itself, stated as <see cref="BreakAfter"/>.
///
/// The first group is a segmented control: equal cells across the width. The second wraps,
/// so narrowing the inspector spills it onto another line rather than clipping it. What
/// cannot happen is the two groups sharing a line.
/// </summary>
public sealed class InspectorTabPanel : Panel
{
    /// <summary>How many children belong to the first (offline) group.</summary>
    public static readonly StyledProperty<int> BreakAfterProperty =
        AvaloniaProperty.Register<InspectorTabPanel, int>(nameof(BreakAfter), 3);

    static InspectorTabPanel()
    {
        AffectsMeasure<InspectorTabPanel>(BreakAfterProperty);
    }

    public int BreakAfter
    {
        get => GetValue(BreakAfterProperty);
        set => SetValue(BreakAfterProperty, value);
    }

    /// <summary>The segment track's padding around the first group.</summary>
    private const double TrackInset = 4;

    private const double RowGap = 8;
    private const double PillSpacing = 7;

    /// <summary>Room at the start of the second group for its "AI" label.</summary>
    private const double LabelInset = 30;

    protected override Size MeasureOverride(Size availableSize)
    {
        var split = Math.Clamp(BreakAfter, 0, Children.Count);
        var width = double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width;
        var cell = split == 0 ? 0 : Math.Max(0, (width - (2 * TrackInset)) / split);

        for (var i = 0; i < Children.Count; i++)
            Children[i].Measure(i < split ? new Size(cell, availableSize.Height) : availableSize);

        var second = Flow(split, width, Rows(split), arrange: false);
        return new Size(width, Rows(split) + second);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var split = Math.Clamp(BreakAfter, 0, Children.Count);
        var cell = split == 0 ? 0 : Math.Max(0, (finalSize.Width - (2 * TrackInset)) / split);
        var height = FirstRowHeight(split);

        for (var i = 0; i < split; i++)
            Children[i].Arrange(new Rect(TrackInset + (i * cell), TrackInset, cell, height));

        var second = Flow(split, finalSize.Width, Rows(split), arrange: true);
        return new Size(finalSize.Width, Rows(split) + second);
    }

    private double FirstRowHeight(int split) =>
        Children.Take(split).Select(c => c.DesiredSize.Height).DefaultIfEmpty(0).Max();

    /// <summary>Where the second group starts: below the track and a gap.</summary>
    private double Rows(int split) => split == 0 ? 0 : FirstRowHeight(split) + (2 * TrackInset) + RowGap;

    /// <summary>Wraps the second group from <paramref name="top"/>; returns its height.</summary>
    private double Flow(int split, double width, double top, bool arrange)
    {
        double x = LabelInset, y = 0, line = 0;

        foreach (var child in Children.Skip(split))
        {
            var size = child.DesiredSize;
            if (x > LabelInset && x + size.Width > width)
            {
                y += line + RowGap;
                x = LabelInset;
                line = 0;
            }

            if (arrange)
                child.Arrange(new Rect(x, top + y, size.Width, size.Height));

            x += size.Width + PillSpacing;
            line = Math.Max(line, size.Height);
        }

        return y + line;
    }
}
