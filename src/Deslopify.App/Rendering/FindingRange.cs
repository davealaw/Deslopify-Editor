using Avalonia.Media;
using AvaloniaEdit.Document;
using Deslopify.Core.Models;

namespace Deslopify.App.Rendering;

/// <summary>
/// A finding pinned to the document by a TextAnchor pair so it tracks edits between
/// analyses (SPEC §8.2). Proven in the Phase 0 spike.
/// </summary>
public sealed class FindingRange
{
    public required Finding Finding { get; init; }
    public required Rule Rule { get; init; }
    public required TextAnchor Start { get; init; }
    public required TextAnchor End { get; init; }
    public required IBrush Brush { get; init; }

    /// <summary>
    /// The category's underline stroke (SPEC §8.6). Drawn alongside the tint so the category
    /// is legible without colour vision — hue and stroke say the same thing twice.
    /// </summary>
    public required IPen Underline { get; init; }

    /// <summary>False once an edit has deleted the span the finding described.</summary>
    public bool IsValid => !Start.IsDeleted && !End.IsDeleted && End.Offset > Start.Offset;

    public bool Contains(int offset) => IsValid && offset >= Start.Offset && offset <= End.Offset;

    public int Length => IsValid ? End.Offset - Start.Offset : 0;
}
