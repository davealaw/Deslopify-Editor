namespace Deslopify.Core.Models;

/// <summary>One matched instance of a rule, with absolute character offsets into the analyzed text.</summary>
public sealed record Finding(
    string RuleId,
    int Start,
    int Length,
    string MatchedText,
    string? Note,
    Severity Severity,
    bool Suppressed = false)
{
    /// <summary>
    /// Document-level findings (Start == 0, Length == 0) contribute to the score
    /// but are never rendered as a highlight span.
    /// </summary>
    public bool IsDocumentLevel => Length == 0;
}
