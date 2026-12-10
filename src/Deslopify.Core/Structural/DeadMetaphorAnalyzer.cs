using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Structural;

/// <summary>
/// The "walls and doors used 30 times" pattern: a content word recurring far above any
/// plausible rate. Flags every occurrence of the offending word. Proper nouns (names)
/// and common function/narrative words are excluded — recurrence is their job.
/// </summary>
public sealed class DeadMetaphorAnalyzer : IStructuralAnalyzer
{
    private const int MinTokenLength = 4;
    private const double MaxCapitalizedFraction = 0.7;

    public string Id => StructuralAnalyzers.DeadMetaphor;

    public IReadOnlyList<Finding> Analyze(SegmentedText text, Rule rule)
    {
        var minOccurrences = (int)GetParam(rule, "minOccurrences", 10);
        var minPer1000 = GetParam(rule, "minPer1000Words", 5.0);
        var wordCount = Math.Max(text.WordCount, 1);

        var findings = new List<Finding>();
        foreach (var stats in TokenIndex.Build(text).ByToken.Values)
        {
            if (stats.Token.Length < MinTokenLength || TokenIndex.CommonWords.Contains(stats.Token))
                continue;
            if (stats.Count < minOccurrences)
                continue;

            var density = stats.Count / (wordCount / 1000.0);
            if (density < minPer1000)
                continue;

            // Mostly-capitalized tokens are almost certainly names; recurrence is their job.
            if (stats.CapitalizedFraction > MaxCapitalizedFraction)
                continue;

            var note = $"'{stats.Token}' appears {stats.Count}x ({density:0.0}/1000 words)";
            findings.AddRange(stats.Spans.Select(s =>
                new Finding(rule.Id, s.Start, s.Length, text.Slice(s), note, rule.Severity)));
        }

        return findings;
    }

    private static double GetParam(Rule rule, string name, double fallback) =>
        rule.Matcher is StructuralMatcher m && m.Parameters.TryGetValue(name, out var value) ? value : fallback;
}
