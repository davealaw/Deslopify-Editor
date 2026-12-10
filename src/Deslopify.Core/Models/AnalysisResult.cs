using Deslopify.Core.Scoring;

namespace Deslopify.Core.Models;

public sealed record AnalysisResult(
    IReadOnlyList<Finding> Findings,
    SlopScore Score,
    int WordCount,
    IReadOnlyList<TimedOutPattern> TimedOutPatterns)
{
    /// <summary>True when every enabled rule ran to completion; false means partial results.</summary>
    public bool IsComplete => TimedOutPatterns.Count == 0;
}

/// <summary>
/// A pattern (or structural analyzer) that hit the regex match timeout during analysis.
/// Its findings degraded to none for this run — the degradation is deliberate, but it must
/// be visible: a timeout means the analysis was partial, not that the text was clean.
/// </summary>
public sealed record TimedOutPattern(string RuleId, string Pattern);
