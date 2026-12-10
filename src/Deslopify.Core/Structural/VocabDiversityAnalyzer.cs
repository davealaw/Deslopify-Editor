using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Structural;

/// <summary>
/// MATTR (moving-average type-token ratio) below threshold — the vocabulary-diversity
/// signal detection tools use (ANTI-SLOP). Produces a single document-level finding
/// (Start = 0, Length = 0): it contributes to the score but never highlights a span.
/// </summary>
public sealed class VocabDiversityAnalyzer : IStructuralAnalyzer
{
    public string Id => StructuralAnalyzers.VocabDiversity;

    public IReadOnlyList<Finding> Analyze(SegmentedText text, Rule rule)
    {
        var windowTokens = (int)GetParam(rule, "windowTokens", 100);
        var minMattr = GetParam(rule, "minMattr", 0.62);

        // Short texts are unreliable to classify (ANTI-SLOP limitations); stay silent.
        if (text.Words.Count < windowTokens)
            return [];

        var tokens = text.Words.Select(w => text.Slice(w).ToLowerInvariant()).ToArray();
        var mattr = ComputeMattr(tokens, windowTokens);
        if (mattr >= minMattr)
            return [];

        return
        [
            new Finding(
                rule.Id, 0, 0, string.Empty,
                Note: $"MATTR {mattr:0.00} over {windowTokens}-token windows (threshold {minMattr:0.00})",
                rule.Severity),
        ];
    }

    private static double ComputeMattr(string[] tokens, int window)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var distinct = 0;
        double ttrSum = 0;
        var windows = 0;

        for (var i = 0; i < tokens.Length; i++)
        {
            if (counts.TryGetValue(tokens[i], out var c))
                counts[tokens[i]] = c + 1;
            else
            {
                counts[tokens[i]] = 1;
                distinct++;
            }

            if (i >= window)
            {
                var leaving = tokens[i - window];
                if (--counts[leaving] == 0)
                {
                    counts.Remove(leaving);
                    distinct--;
                }
            }

            if (i >= window - 1)
            {
                ttrSum += (double)distinct / window;
                windows++;
            }
        }

        return ttrSum / windows;
    }

    private static double GetParam(Rule rule, string name, double fallback) =>
        rule.Matcher is StructuralMatcher m && m.Parameters.TryGetValue(name, out var value) ? value : fallback;
}
