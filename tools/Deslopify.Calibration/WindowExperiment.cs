using Deslopify.Core.Models;

namespace Deslopify.Calibration;

/// <summary>
/// SPEC §15 open question 2: should a frequency gate compare the WHOLE document's density
/// against the threshold, or the densest sliding window inside it?
///
/// The argument for windowing is that a globally clean chapter can hide a locally
/// slop-dense passage. The argument against is that a legitimately dash-heavy 700 words of
/// Austen would trip a gate the whole chapter clears. Both are real; only measurement
/// settles which costs more.
///
/// Method: hold the FALSE-POSITIVE RATE fixed on human prose (≤10%), then ask which scheme
/// catches more AI prose at that price. Comparing raw firing rates would be meaningless —
/// max-window density is arithmetically ≥ whole-document density, so windowing "detects
/// more" of everything, human text included. Matching FPR first is what makes the two
/// schemes comparable at all.
/// </summary>
public static class WindowExperiment
{
    public sealed record RuleResult(
        string RuleId,
        double WholeThreshold, double WholeFpr, double WholeTpr,
        double WindowThreshold, double WindowFpr, double WindowTpr)
    {
        public double TprDelta => WindowTpr - WholeTpr;
    }

    public sealed record Result(
        int WindowWords,
        int StepWords,
        int HumanDocuments,
        int AiDocuments,
        double TargetFpr,
        IReadOnlyList<RuleResult> Rules,
        double MeanWholeTpr,
        double MeanWindowTpr,
        int RulesImproved,
        int RulesDegraded);

    private const double TargetFpr = 0.10;

    public static Result Run(
        IReadOnlyList<Document> humanDocs,
        IReadOnlyList<Document> aiDocs,
        RuleSet rules,
        IReadOnlyList<Rule> allRules,
        int windowWords,
        int stepWords,
        Action<string>? log = null)
    {
        log?.Invoke($"  scoring {humanDocs.Count} human + {aiDocs.Count} AI documents");
        var human = Score(humanDocs, rules, allRules, windowWords, stepWords);
        var ai = Score(aiDocs, rules, allRules, windowWords, stepWords);

        var results = new List<RuleResult>();

        foreach (var rule in allRules)
        {
            var humanWhole = human.Whole[rule.Id];
            var humanMax = human.MaxWindow[rule.Id];
            var aiWhole = ai.Whole[rule.Id];
            var aiMax = ai.MaxWindow[rule.Id];

            // A rule absent from human prose has no non-degenerate threshold to place: any
            // cut at or below zero fires on every document. Such rules are excluded from
            // the comparison rather than allowed to inflate both schemes equally.
            if (humanWhole.Max <= 0 || humanMax.Max <= 0)
                continue;

            var (wholeT, wholeFpr) = ThresholdAtFpr(humanWhole.Values, TargetFpr);
            var (windowT, windowFpr) = ThresholdAtFpr(humanMax.Values, TargetFpr);

            results.Add(new RuleResult(
                rule.Id,
                wholeT, wholeFpr, Rate(aiWhole.Values, wholeT),
                windowT, windowFpr, Rate(aiMax.Values, windowT)));
        }

        return new Result(
            windowWords, stepWords, humanDocs.Count, aiDocs.Count, TargetFpr,
            results.OrderByDescending(r => r.TprDelta).ToArray(),
            results.Count == 0 ? 0 : Math.Round(results.Average(r => r.WholeTpr), 4),
            results.Count == 0 ? 0 : Math.Round(results.Average(r => r.WindowTpr), 4),
            results.Count(r => r.TprDelta > 0.01),
            results.Count(r => r.TprDelta < -0.01));
    }

    private sealed record Series(double[] Values, double Max);

    private sealed record Scored(
        Dictionary<string, Series> Whole,
        Dictionary<string, Series> MaxWindow);

    private static Scored Score(
        IReadOnlyList<Document> docs, RuleSet rules, IReadOnlyList<Rule> allRules,
        int windowWords, int stepWords)
    {
        var whole = allRules.ToDictionary(r => r.Id, _ => new List<double>(docs.Count), StringComparer.Ordinal);
        var maxWindow = allRules.ToDictionary(r => r.Id, _ => new List<double>(docs.Count), StringComparer.Ordinal);

        foreach (var doc in docs)
        {
            var wholeDensities = Measurement.Densities(doc.Text, rules);

            var perWindow = Corpus.Windows(doc, windowWords, stepWords)
                .Select(w => Measurement.Densities(w.Text, rules))
                .ToArray();

            foreach (var rule in allRules)
            {
                wholeDensities.TryGetValue(rule.Id, out var w);
                whole[rule.Id].Add(w);

                var peak = 0.0;
                foreach (var window in perWindow)
                    if (window.TryGetValue(rule.Id, out var d) && d > peak)
                        peak = d;
                maxWindow[rule.Id].Add(peak);
            }
        }

        return new Scored(ToSeries(whole), ToSeries(maxWindow));
    }

    private static Dictionary<string, Series> ToSeries(Dictionary<string, List<double>> source) =>
        source.ToDictionary(
            kv => kv.Key,
            kv => new Series(kv.Value.ToArray(), kv.Value.Count == 0 ? 0 : kv.Value.Max()),
            StringComparer.Ordinal);

    /// <summary>
    /// Lowest threshold whose false-positive rate stays within budget. Scanning actual
    /// observed values (rather than taking a percentile) keeps this correct when the
    /// distribution is mostly ties at zero, which is the common case here.
    /// </summary>
    private static (double Threshold, double Fpr) ThresholdAtFpr(double[] humanValues, double budget)
    {
        var candidates = humanValues.Where(v => v > 0).Distinct().OrderBy(v => v).ToArray();
        foreach (var candidate in candidates)
        {
            var fpr = Rate(humanValues, candidate);
            if (fpr <= budget)
                return (Math.Round(candidate, 4), Math.Round(fpr, 4));
        }

        var top = candidates.Length == 0 ? 0 : candidates[^1];
        return (Math.Round(top, 4), Math.Round(Rate(humanValues, top), 4));
    }

    private static double Rate(double[] values, double threshold) =>
        values.Length == 0 ? 0 : Math.Round(values.Count(v => v >= threshold) / (double)values.Length, 4);
}
