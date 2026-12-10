using Avalonia.Media;
using AvaloniaEdit.Document;

namespace Phase0Spike;

/// <summary>
/// A highlighted span tracked by TextAnchors so it survives edits (exit criterion b).
/// </summary>
public class HighlightRange
{
    public required TextAnchor Start { get; init; }
    public required TextAnchor End { get; init; }
    public required string RuleName { get; init; }
    public required string Explanation { get; init; }
    public required IBrush Brush { get; init; }

    public bool IsValid => !Start.IsDeleted && !End.IsDeleted && End.Offset > Start.Offset;

    public bool Contains(int offset) =>
        IsValid && offset >= Start.Offset && offset <= End.Offset;
}
