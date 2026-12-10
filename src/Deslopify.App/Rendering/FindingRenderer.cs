using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace Deslopify.App.Rendering;

/// <summary>
/// Paints finding backgrounds under the text. Pattern proven by the Phase 0 spike:
/// IBackgroundRenderer + BackgroundGeometryBuilder over anchor-tracked ranges.
/// </summary>
public sealed class FindingRenderer : IBackgroundRenderer
{
    public List<FindingRange> Ranges { get; } = [];

    public FindingRange? Selected { get; set; }

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (textView.Document is null || Ranges.Count == 0)
            return;

        foreach (var range in Ranges)
        {
            if (!range.IsValid)
                continue;

            var builder = new BackgroundGeometryBuilder { AlignToWholePixels = true, CornerRadius = 3 };
            builder.AddSegment(textView, new TextSegment
            {
                StartOffset = range.Start.Offset,
                EndOffset = range.End.Offset,
            });

            var geometry = builder.CreateGeometry();
            if (geometry is null)
                continue;

            var pen = ReferenceEquals(range, Selected)
                // The category's own colour at full strength, even on a faded finding.
                ? new Pen(CategoryPalette.PenFor(range.Rule, false).Brush, 2)
                : null;
            drawingContext.DrawGeometry(range.Brush, pen, geometry);

            DrawUnderline(textView, drawingContext, range);
        }
    }

    /// <summary>
    /// Strokes the category's underline along the bottom of each rectangle the segment
    /// occupies (SPEC §8.6). Per-rectangle rather than per-geometry so a finding that wraps
    /// across lines is underlined on every line it touches, not only the first.
    /// </summary>
    private static void DrawUnderline(TextView textView, DrawingContext drawingContext, FindingRange range)
    {
        var segment = new TextSegment { StartOffset = range.Start.Offset, EndOffset = range.End.Offset };

        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
        {
            // Half a stroke up, so a thick underline sits on the text rather than under the
            // next line's ascenders.
            var y = Math.Round(rect.Bottom) - (range.Underline.Thickness / 2);
            drawingContext.DrawLine(
                range.Underline,
                new Point(rect.Left, y),
                new Point(rect.Right, y));
        }
    }
}
