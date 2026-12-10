using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Scoring;

/// <summary>
/// The Slop Density Index (SPEC §7):
///   raw(rule) = count / (words/1000)
///   norm(rule) = clamp(raw / saturationDensity, 0, 1)
///   SDI = 100 × Σ(norm × weight) / Σ weights over ENABLED rules (matched or not).
/// Suppressed (below-gate) findings contribute at half weight; document-level findings
/// are binary signals and count as fully saturated.
/// </summary>
public static class SlopScoreCalculator
{
    public static SlopScore Compute(IReadOnlyList<Finding> findings, RuleSet rules, int wordCount) =>
        Compute(findings, rules.Rules, wordCount);

    /// <summary>
    /// Scoring needs rule metadata, not compiled patterns — this overload lets a caller
    /// rescore a filtered subset (SPEC §8.4 "score reflects enabled rules only") without
    /// paying to recompile every regex.
    /// </summary>
    public static SlopScore Compute(IReadOnlyList<Finding> findings, IReadOnlyList<Rule> enabledRules, int wordCount)
    {
        var byRule = findings
            .GroupBy(f => f.RuleId)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        double weightSum = 0;
        double contributionSum = 0;
        var breakdown = new List<RuleContribution>();

        foreach (var rule in enabledRules)
        {
            var weight = Weight(rule.Severity);
            weightSum += weight;

            if (!byRule.TryGetValue(rule.Id, out var ruleFindings))
                continue;

            var count = ruleFindings.Count;
            var density = Analyzer.DensityPer1000(count, wordCount);
            var norm = ruleFindings.All(f => f.IsDocumentLevel)
                ? 1.0
                : Math.Clamp(density / rule.SaturationDensity, 0, 1);
            var suppressed = ruleFindings.All(f => f.Suppressed);
            var contribution = norm * weight * (suppressed ? 0.5 : 1.0);
            contributionSum += contribution;

            breakdown.Add(new RuleContribution(rule.Id, count, density, norm, weight, contribution, suppressed));
        }

        var sdi = weightSum == 0 ? 0 : 100 * contributionSum / weightSum;
        breakdown.Sort((a, b) => b.Contribution != a.Contribution
            ? b.Contribution.CompareTo(a.Contribution)
            : string.CompareOrdinal(a.RuleId, b.RuleId));

        return new SlopScore(sdi, breakdown);
    }

    public static double Weight(Severity severity) => severity switch
    {
        Severity.Info => 0.5,
        Severity.Minor => 1.0,
        Severity.Major => 2.0,
        _ => 1.0,
    };
}
