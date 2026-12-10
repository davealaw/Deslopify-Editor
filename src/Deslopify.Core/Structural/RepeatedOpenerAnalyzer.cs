using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Structural;

/// <summary>
/// Flags anaphora abuse: runs of consecutive sentences opening with the same word, and
/// documents whose paragraphs keep opening with transition words (However, Furthermore…).
/// </summary>
public sealed class RepeatedOpenerAnalyzer : IStructuralAnalyzer
{
    /// <summary>Openers so common in English that repeating them proves nothing.</summary>
    private static readonly HashSet<string> BoringOpeners = new(StringComparer.Ordinal)
    {
        "the", "a", "an",
    };

    private static readonly HashSet<string> TransitionOpeners = new(StringComparer.Ordinal)
    {
        "however", "furthermore", "additionally", "moreover", "consequently", "nevertheless",
    };

    public string Id => StructuralAnalyzers.RepeatedOpener;

    public IReadOnlyList<Finding> Analyze(SegmentedText text, Rule rule)
    {
        var minRepeats = (int)GetParam(rule, "minRepeats", 3);
        var findings = new List<Finding>();
        FindSentenceAnaphora(text, rule, minRepeats, findings);
        FindTransitionParagraphOpeners(text, rule, minRepeats, findings);
        return findings;
    }

    private static void FindSentenceAnaphora(SegmentedText text, Rule rule, int minRepeats, List<Finding> findings)
    {
        var openers = text.Sentences.Select(s => FirstWord(text, s)).ToArray();

        for (var i = 0; i < openers.Length;)
        {
            var word = openers[i];
            var runEnd = i;
            while (runEnd + 1 < openers.Length && openers[runEnd + 1] == word && word.Length > 0)
                runEnd++;

            var runLength = runEnd - i + 1;
            if (runLength >= minRepeats && word.Length > 0 && !BoringOpeners.Contains(word))
            {
                var start = text.Sentences[i].Start;
                var end = text.Sentences[runEnd].End;
                findings.Add(new Finding(
                    rule.Id, start, end - start,
                    text.Text[start..end],
                    Note: $"{runLength} consecutive sentences open with '{word}'",
                    rule.Severity));
            }
            i = runEnd + 1;
        }
    }

    private static void FindTransitionParagraphOpeners(SegmentedText text, Rule rule, int minRepeats, List<Finding> findings)
    {
        var offenders = new List<(TextSpan Span, string Word)>();
        foreach (var paragraph in text.Paragraphs)
        {
            var wordSpan = FirstWordSpan(text, paragraph);
            if (wordSpan is { } span && TransitionOpeners.Contains(text.Slice(span).ToLowerInvariant()))
                offenders.Add((span, text.Slice(span)));
        }

        if (offenders.Count < minRepeats)
            return;

        foreach (var (span, word) in offenders)
        {
            findings.Add(new Finding(
                rule.Id, span.Start, span.Length, word,
                Note: $"{offenders.Count} paragraphs open with a transition word",
                rule.Severity));
        }
    }

    private static string FirstWord(SegmentedText text, TextSpan sentence)
    {
        var span = FirstWordSpan(text, sentence);
        return span is { } s ? text.Slice(s).ToLowerInvariant() : string.Empty;
    }

    private static TextSpan? FirstWordSpan(SegmentedText text, TextSpan within)
    {
        foreach (var word in text.Words)
        {
            if (word.Start >= within.Start && word.End <= within.End)
                return word;
            if (word.Start >= within.End)
                break;
        }
        return null;
    }

    private static double GetParam(Rule rule, string name, double fallback) =>
        rule.Matcher is StructuralMatcher m && m.Parameters.TryGetValue(name, out var value) ? value : fallback;
}
