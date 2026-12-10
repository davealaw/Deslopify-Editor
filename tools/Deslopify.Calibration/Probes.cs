using System.Globalization;
using System.Text.RegularExpressions;
using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Calibration;

/// <summary>
/// Structural analyzers (SPEC §4.1) threshold internally — on CV, MATTR, or an occurrence
/// count — so a density percentile says nothing useful about where those thresholds belong.
/// They need their own treatment, and they get two techniques here.
///
/// PROBE: the shipped analyzers only emit a finding when the metric is already past the
/// threshold, so reading normal output gives a censored sample — you see the CVs below
/// 0.28 and never learn the shape of the rest. Re-running with a deliberately permissive
/// threshold makes every window report, and the metric value is recoverable from the
/// finding's Note. That yields the FULL distribution, which is what a threshold should be
/// chosen from. No engine change is needed because rules are data.
///
/// SWEEP: for count-based analyzers there is no continuous metric to recover, so instead
/// the parameter is varied directly and the resulting finding density measured on both
/// corpora. The right value is the one that stays quiet on human prose.
/// </summary>
public static class Probes
{
    private static readonly Regex CvValue = new(@"CV\s+(\d+[.,]\d+)", RegexOptions.Compiled);
    private static readonly Regex MattrValue = new(@"MATTR\s+(\d+[.,]\d+)", RegexOptions.Compiled);

    public sealed record MetricProbe(string RuleId, string Metric, Distribution Human, Distribution Ai);

    public sealed record SweepPoint(string Parameter, double Value, Distribution Human, Distribution Ai);

    public sealed record Sweep(string RuleId, IReadOnlyList<SweepPoint> Points);

    /// <summary>Full CV distribution: one sample per 12-sentence window.</summary>
    public static MetricProbe SentenceCv(
        Rule rule, IReadOnlyList<Document> human, IReadOnlyList<Document> ai) =>
        new("gen.sentence-uniformity", "sentence-length CV",
            MetricDistribution(rule, "maxCv", 99, CvValue, human),
            MetricDistribution(rule, "maxCv", 99, CvValue, ai));

    /// <summary>Full MATTR distribution: one sample per document.</summary>
    public static MetricProbe Mattr(
        Rule rule, IReadOnlyList<Document> human, IReadOnlyList<Document> ai) =>
        new("gen.vocab-diversity", "MATTR",
            MetricDistribution(rule, "minMattr", 1.01, MattrValue, human),
            MetricDistribution(rule, "minMattr", 1.01, MattrValue, ai));

    private static Distribution MetricDistribution(
        Rule rule, string parameter, double permissive, Regex extract, IReadOnlyList<Document> docs)
    {
        var probeSet = SetParameter(rule, parameter, permissive);
        var values = new List<double>();

        foreach (var doc in docs)
        {
            foreach (var finding in Analyzer.Analyze(doc.Text, probeSet).Findings)
            {
                var match = extract.Match(finding.Note ?? string.Empty);
                if (match.Success && TryParse(match.Groups[1].Value, out var value))
                    values.Add(value);
            }
        }

        return Distribution.Of(values);
    }

    /// <summary>Finding density at each candidate value of a count-based parameter.</summary>
    public static Sweep Parameter(
        Rule rule, string parameter, IReadOnlyList<double> candidates,
        IReadOnlyList<Document> human, IReadOnlyList<Document> ai)
    {
        var points = candidates
            .Select(value => new SweepPoint(
                parameter, value,
                DensityAt(rule, parameter, value, human),
                DensityAt(rule, parameter, value, ai)))
            .ToArray();
        return new Sweep(rule.Id, points);
    }

    /// <summary>
    /// Sweeps two parameters together. Necessary when a rule's levers interact: measuring
    /// each alone can leave every single-lever setting too noisy while a combination lands
    /// exactly where it should, and recommending an unmeasured combination would be a guess
    /// dressed as a measurement.
    /// </summary>
    public static Sweep Combination(
        Rule rule, IReadOnlyList<IReadOnlyDictionary<string, double>> combos,
        IReadOnlyList<Document> human, IReadOnlyList<Document> ai)
    {
        var points = combos
            .Select(combo => new SweepPoint(
                string.Join(" & ", combo.Select(kv => $"{kv.Key}={kv.Value:0.##}")),
                combo.Values.First(),
                DensityAtAll(rule, combo, human),
                DensityAtAll(rule, combo, ai)))
            .ToArray();
        return new Sweep(rule.Id, points);
    }

    private static Distribution DensityAtAll(
        Rule rule, IReadOnlyDictionary<string, double> overrides, IReadOnlyList<Document> docs)
    {
        var probeSet = SetParameters(rule, overrides);
        var densities = docs.Select(doc =>
        {
            var result = Analyzer.Analyze(doc.Text, probeSet);
            return Analyzer.DensityPer1000(result.Findings.Count, result.WordCount);
        }).ToArray();
        return Distribution.Of(densities);
    }

    private static Distribution DensityAt(
        Rule rule, string parameter, double value, IReadOnlyList<Document> docs)
    {
        var probeSet = SetParameter(rule, parameter, value);
        var densities = docs.Select(doc =>
        {
            var result = Analyzer.Analyze(doc.Text, probeSet);
            return Analyzer.DensityPer1000(result.Findings.Count, result.WordCount);
        }).ToArray();
        return Distribution.Of(densities);
    }

    /// <summary>A single-rule RuleSet with one structural parameter overridden.</summary>
    private static RuleSet SetParameter(Rule rule, string parameter, double value) =>
        SetParameters(rule, new Dictionary<string, double>(StringComparer.Ordinal) { [parameter] = value });

    private static RuleSet SetParameters(Rule rule, IReadOnlyDictionary<string, double> overrides)
    {
        if (rule.Matcher is not StructuralMatcher matcher)
            throw new ArgumentException($"{rule.Id} is not a structural rule", nameof(rule));

        var parameters = new Dictionary<string, double>(matcher.Parameters, StringComparer.Ordinal);
        foreach (var (key, value) in overrides)
            parameters[key] = value;
        // Gating is irrelevant to a probe — Suppressed findings are still returned — but it
        // is cleared anyway so the probe measures the analyzer and nothing else.
        var probe = rule with { Matcher = matcher with { Parameters = parameters }, Frequency = null };
        return RuleSet.Create([new RulePack("probe", "Probe", "1.0", [], [probe])]);
    }

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
        || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
