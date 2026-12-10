using System.Text.RegularExpressions;
using Deslopify.Core.Models;
using Deslopify.Core.Scoring;
using Deslopify.Core.Structural;

namespace Deslopify.Core.Analysis;

/// <summary>
/// The analysis pipeline (SPEC §4.2). Pure function of its inputs, with one caveat: a
/// regex match timeout (a wall-clock event) degrades that pattern to "no findings". Such
/// degradation is always recorded in <see cref="AnalysisResult.TimedOutPatterns"/> so a
/// partial result is never mistaken for a clean one.
/// </summary>
public static class Analyzer
{
    public static AnalysisResult Analyze(string text, RuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(rules);

        // Segmentation is computed once and shared by all structural analyzers.
        var segmented = rules.Compiled.Any(c => c.Rule.Matcher is StructuralMatcher)
            ? TextSegmenter.Segment(text)
            : null;
        var wordCount = segmented?.WordCount ?? CountWords(text);
        var findings = new List<Finding>();
        var timedOut = new List<TimedOutPattern>();

        foreach (var compiled in rules.Compiled)
        {
            List<Finding> ruleFindings = compiled.Rule.Matcher switch
            {
                RegexMatcher or LexiconMatcher => MatchPatterns(text, compiled, timedOut),
                StructuralMatcher m => RunStructural(segmented!, compiled.Rule, m, timedOut),
                _ => [],
            };
            findings.AddRange(ApplyFrequencyGate(compiled.Rule, ruleFindings, wordCount));
        }

        findings.Sort(CompareFindings);

        var score = SlopScoreCalculator.Compute(findings, rules, wordCount);
        return new AnalysisResult(findings, score, wordCount, timedOut);
    }

    public static int CountWords(string text) => TextSegmenter.WordToken.Matches(text).Count;

    public static double DensityPer1000(int count, int wordCount) =>
        count / (Math.Max(wordCount, 1) / 1000.0);

    /// <summary>
    /// SPEC §4.3: below a rule's density threshold its findings still count toward the score
    /// (at reduced weight) but are marked suppressed so the UI can subdue or hide them.
    /// The rule's declared severity is never mutated.
    /// </summary>
    private static List<Finding> ApplyFrequencyGate(Rule rule, List<Finding> findings, int wordCount)
    {
        if (rule.Frequency is not { } gate || findings.Count == 0)
            return findings;

        var density = DensityPer1000(findings.Count, wordCount);
        var aboveThreshold = findings.Count >= gate.MinCount && density >= gate.Per1000Words;
        return aboveThreshold
            ? findings
            : findings.Select(f => f with { Suppressed = true }).ToList();
    }

    /// <summary>Structural analyzers use regexes too; a timeout inside one degrades the same, visible way.</summary>
    private static List<Finding> RunStructural(
        SegmentedText segmented, Rule rule, StructuralMatcher matcher, List<TimedOutPattern> timedOut)
    {
        try
        {
            return [.. StructuralAnalyzerRegistry.Get(matcher.AnalyzerId).Analyze(segmented, rule)];
        }
        catch (RegexMatchTimeoutException)
        {
            timedOut.Add(new TimedOutPattern(rule.Id, $"<structural:{matcher.AnalyzerId}>"));
            return [];
        }
    }

    private static List<Finding> MatchPatterns(string text, CompiledRule compiled, List<TimedOutPattern> timedOut)
    {
        var rule = compiled.Rule;
        var seen = new HashSet<(int Start, int Length)>();
        var findings = new List<Finding>();

        foreach (var regex in compiled.Regexes)
        {
            MatchCollection matches;
            try
            {
                matches = regex.Matches(text);
                // Force enumeration inside the try: MatchCollection is lazy.
                _ = matches.Count;
            }
            catch (RegexMatchTimeoutException)
            {
                // A pathological pattern/input pairing must degrade to "no findings for this
                // pattern", never hang or crash the analysis (SPEC §13) — but the degradation
                // is recorded so callers know this run was partial.
                timedOut.Add(new TimedOutPattern(rule.Id, regex.ToString()));
                continue;
            }

            foreach (Match match in matches)
            {
                if (match.Length == 0)
                    continue;   // zero-length spans are reserved for document-level findings
                if (!seen.Add((match.Index, match.Length)))
                    continue;   // identical span already reported by an earlier pattern

                findings.Add(new Finding(
                    rule.Id,
                    match.Index,
                    match.Length,
                    match.Value,
                    Note: null,
                    rule.Severity));
            }
        }

        return findings;
    }

    private static int CompareFindings(Finding a, Finding b)
    {
        var byStart = a.Start.CompareTo(b.Start);
        if (byStart != 0) return byStart;
        var byLength = a.Length.CompareTo(b.Length);
        if (byLength != 0) return byLength;
        return string.CompareOrdinal(a.RuleId, b.RuleId);
    }
}
