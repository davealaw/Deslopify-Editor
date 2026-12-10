using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Structural;

/// <summary>
/// Consecutive paragraphs each landing on a short dramatic sentence — "It was going to be
/// a long night." over and over. One finding per offending closing sentence.
/// </summary>
public sealed class ParagraphPunchAnalyzer : IStructuralAnalyzer
{
    public string Id => StructuralAnalyzers.ParagraphPunch;

    public IReadOnlyList<Finding> Analyze(SegmentedText text, Rule rule)
    {
        var maxWords = (int)GetParam(rule, "maxWords", 6);
        var minConsecutive = (int)GetParam(rule, "minConsecutive", 3);

        var closers = text.Paragraphs
            .Select(p => LastSentenceOf(text, p))
            .ToList();

        var findings = new List<Finding>();
        var i = 0;
        while (i < closers.Count)
        {
            if (closers[i] is not { } first || WordCount(text, first) > maxWords)
            {
                i++;
                continue;
            }

            var runEnd = i;
            while (runEnd + 1 < closers.Count
                   && closers[runEnd + 1] is { } next
                   && WordCount(text, next) <= maxWords)
                runEnd++;

            var runLength = runEnd - i + 1;
            if (runLength >= minConsecutive)
            {
                var note = $"{runLength} consecutive paragraphs end on a sentence of {maxWords} words or fewer";
                for (var k = i; k <= runEnd; k++)
                {
                    var span = closers[k]!.Value;
                    findings.Add(new Finding(
                        rule.Id, span.Start, span.Length, text.Slice(span), note, rule.Severity));
                }
            }
            i = runEnd + 1;
        }

        return findings;
    }

    private static TextSpan? LastSentenceOf(SegmentedText text, TextSpan paragraph)
    {
        TextSpan? last = null;
        foreach (var sentence in text.Sentences)
        {
            if (sentence.Start >= paragraph.Start && sentence.End <= paragraph.End)
                last = sentence;
            else if (sentence.Start >= paragraph.End)
                break;
        }
        return last;
    }

    private static int WordCount(SegmentedText text, TextSpan span) =>
        text.Words.Count(w => w.Start >= span.Start && w.End <= span.End);

    private static double GetParam(Rule rule, string name, double fallback) =>
        rule.Matcher is StructuralMatcher m && m.Parameters.TryGetValue(name, out var value) ? value : fallback;
}
