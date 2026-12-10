using System.Collections.Generic;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace Phase0Spike;

/// <summary>
/// Draws colored backgrounds behind anchor-tracked ranges (exit criterion a).
/// </summary>
public class HighlightRenderer : IBackgroundRenderer
{
    public List<HighlightRange> Ranges { get; } = new();

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (textView.Document is null || Ranges.Count == 0)
            return;

        foreach (var range in Ranges)
        {
            if (!range.IsValid)
                continue;

            var builder = new BackgroundGeometryBuilder
            {
                AlignToWholePixels = true,
                CornerRadius = 3
            };
            builder.AddSegment(textView, new TextSegment
            {
                StartOffset = range.Start.Offset,
                EndOffset = range.End.Offset
            });

            var geometry = builder.CreateGeometry();
            if (geometry is not null)
                drawingContext.DrawGeometry(range.Brush, null, geometry);
        }
    }
}
