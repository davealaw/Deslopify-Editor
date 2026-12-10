using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Structural;

/// <summary>
/// Low "burstiness" detector: flags windows of sentences whose length variation
/// (coefficient of variation, the metric detection tools use per ANTI-SLOP) falls
/// below a threshold. Humans mix short and long sentences; models stay in a band.
/// </summary>
public sealed class SentenceUniformityAnalyzer : IStructuralAnalyzer
{
    public string Id => StructuralAnalyzers.SentenceUniformity;

    public IReadOnlyList<Finding> Analyze(SegmentedText text, Rule rule)
    {
        var windowSize = (int)GetParam(rule, "windowSentences", 12);
        var maxCv = GetParam(rule, "maxCv", 0.28);

        var lengths = SentenceWordCounts(text);
        var findings = new List<Finding>();

        // Non-overlapping windows: one finding per uniform stretch, not per slide position.
        for (var start = 0; start + windowSize <= lengths.Count; start += windowSize)
        {
            var window = lengths.Skip(start).Take(windowSize).Select(l => (double)l.Words).ToArray();
            var mean = window.Average();
            if (mean == 0)
                continue;
            var stdDev = Math.Sqrt(window.Sum(w => (w - mean) * (w - mean)) / window.Length);
            var cv = stdDev / mean;
            if (cv >= maxCv)
                continue;

            var spanStart = text.Sentences[lengths[start].Index].Start;
            var spanEnd = text.Sentences[lengths[start + windowSize - 1].Index].End;
            findings.Add(new Finding(
                rule.Id, spanStart, spanEnd - spanStart,
                text.Text[spanStart..spanEnd],
                Note: $"sentence-length CV {cv:0.00} over {windowSize} sentences (threshold {maxCv:0.00})",
                rule.Severity));
        }

        return findings;
    }

    private static List<(int Index, int Words)> SentenceWordCounts(SegmentedText text)
    {
        var counts = new List<(int, int)>(text.Sentences.Count);
        var wordIndex = 0;
        for (var i = 0; i < text.Sentences.Count; i++)
        {
            var sentence = text.Sentences[i];
            while (wordIndex < text.Words.Count && text.Words[wordIndex].End <= sentence.Start)
                wordIndex++;
            var count = 0;
            while (wordIndex < text.Words.Count && text.Words[wordIndex].End <= sentence.End)
            {
                count++;
                wordIndex++;
            }
            counts.Add((i, count));
        }
        return counts;
    }

    private static double GetParam(Rule rule, string name, double fallback) =>
        rule.Matcher is StructuralMatcher m && m.Parameters.TryGetValue(name, out var value) ? value : fallback;
}
