using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Calibration;

/// <summary>
/// Runs the shipped analyzer over a population and collects per-rule densities.
///
/// Raw (pre-gate) counts need no engine change: gating only sets
/// <see cref="Finding.Suppressed"/>, it never drops findings (Analyzer.cs ApplyFrequencyGate),
/// so every match is present in the result regardless of the thresholds currently shipped.
/// That is what makes this harness able to recommend NEW thresholds from the same binary.
/// </summary>
public static class Measurement
{
    /// <summary>
    /// <paramref name="Samples"/> is raw (count, words) per document, kept so any candidate
    /// gate can be scored after the fact without re-analyzing five million words. It is
    /// deliberately not serialized — it is working data, not a result.
    /// </summary>
    public sealed record Pass(
        IReadOnlyDictionary<string, Distribution> ByRule,
        IReadOnlyDictionary<string, double> FireRateAtCurrentGate,
        IReadOnlyDictionary<string, IReadOnlyList<(int Count, int Words)>> Samples,
        int Documents,
        long Words,
        IReadOnlyList<string> TimedOut);

    public static Pass Run(IReadOnlyList<Document> docs, RuleSet rules, IReadOnlyList<Rule> allRules)
    {
        // Counts, not just densities: a gate is (density >= per1000 AND count >= minCount),
        // so reproducing today's firing behaviour needs both. This is what turns the report
        // from "here are some percentiles" into "here is the false-positive rate you ship".
        var counts = allRules.ToDictionary(r => r.Id, _ => new List<(int Count, int Words)>(docs.Count), StringComparer.Ordinal);
        var densities = allRules.ToDictionary(r => r.Id, _ => new List<double>(docs.Count), StringComparer.Ordinal);
        var timedOut = new HashSet<string>(StringComparer.Ordinal);
        long totalWords = 0;

        foreach (var doc in docs)
        {
            var result = Analyzer.Analyze(doc.Text, rules);
            totalWords += result.WordCount;

            foreach (var t in result.TimedOutPatterns)
                timedOut.Add(t.RuleId);

            var byRule = result.Findings
                .GroupBy(f => f.RuleId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

            // Every rule gets a sample for every document, including zero. Recording only
            // the documents where a rule fired would compute percentiles over "documents
            // that already tripped it" and inflate every threshold.
            foreach (var rule in allRules)
            {
                byRule.TryGetValue(rule.Id, out var count);
                densities[rule.Id].Add(Analyzer.DensityPer1000(count, result.WordCount));
                counts[rule.Id].Add((count, result.WordCount));
            }
        }

        return new Pass(
            densities.ToDictionary(kv => kv.Key, kv => Distribution.Of(kv.Value), StringComparer.Ordinal),
            allRules.ToDictionary(r => r.Id, r => FireRate(counts[r.Id], r.Frequency), StringComparer.Ordinal),
            counts.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<(int, int)>)kv.Value,
                StringComparer.Ordinal),
            docs.Count,
            totalWords,
            timedOut.OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// Fraction of documents where a rule would highlight UNSUPPRESSED under a given gate —
    /// i.e. its false-positive rate when the documents are human prose. A null gate means
    /// the rule is ungated, so any match at all shows: that is the honest reading of
    /// "ungated", and it is why ungating a common construction is expensive.
    /// </summary>
    public static double FireRate(IReadOnlyList<(int Count, int Words)> samples, FrequencyGate? gate)
    {
        if (samples.Count == 0)
            return 0;

        var fired = samples.Count(s => gate is null
            ? s.Count > 0
            : s.Count >= gate.MinCount && Analyzer.DensityPer1000(s.Count, s.Words) >= gate.Per1000Words);
        return Math.Round(fired / (double)samples.Count, 4);
    }

    /// <summary>Per-rule density for a single document — the unit the §15 experiment compares.</summary>
    public static Dictionary<string, double> Densities(string text, RuleSet rules)
    {
        var result = Analyzer.Analyze(text, rules);
        return result.Findings
            .GroupBy(f => f.RuleId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => Analyzer.DensityPer1000(g.Count(), result.WordCount),
                StringComparer.Ordinal);
    }
}
