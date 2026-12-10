using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Structural;

/// <summary>
/// Character-name repetition where a pronoun would have served (SPEC §4.1). No NLP:
/// candidate names are capitalized, non-common tokens, and a run only counts when no
/// DIFFERENT candidate name intervenes — an intervening name means the repetition is
/// disambiguation, so multi-character scenes are exempt structurally, not by convention.
/// </summary>
public sealed class NameEchoAnalyzer : IStructuralAnalyzer
{
    public string Id => StructuralAnalyzers.NameEcho;

    public IReadOnlyList<Finding> Analyze(SegmentedText text, Rule rule)
    {
        var minOccurrences = (int)GetParam(rule, "minOccurrences", 3);
        var windowSentences = (int)GetParam(rule, "windowSentences", 3);

        var index = TokenIndex.Build(text);
        var names = index.ByToken.Values.Where(t => t.LooksLikeProperNoun()).ToList();
        if (names.Count == 0)
            return [];

        // Every candidate-name occurrence in document order: a different name appearing
        // between two occurrences is what breaks a run.
        var occurrences = names
            .SelectMany(stats => stats.Spans.Select((span, i) =>
                (Token: stats.Token, Span: span, Sentence: stats.SentenceIndexes[i])))
            // A lowercase use of a name's spelling is the ordinary word, not the name.
            .Where(o => char.IsUpper(text.Text[o.Span.Start]))
            .OrderBy(o => o.Span.Start)
            .ToList();

        var findings = new List<Finding>();
        var runStart = 0;
        while (runStart < occurrences.Count)
        {
            // Maximal run of the same name with nothing else between.
            var runEnd = runStart;
            while (runEnd + 1 < occurrences.Count && occurrences[runEnd + 1].Token == occurrences[runStart].Token)
                runEnd++;

            EmitEchoes(occurrences, runStart, runEnd, minOccurrences, windowSentences, text, rule, findings);
            runStart = runEnd + 1;
        }

        return findings;
    }

    /// <summary>Within one uninterrupted run, flag sub-runs dense enough to sit inside the sentence window.</summary>
    private static void EmitEchoes(
        List<(string Token, TextSpan Span, int Sentence)> occurrences,
        int runStart,
        int runEnd,
        int minOccurrences,
        int windowSentences,
        SegmentedText text,
        Rule rule,
        List<Finding> findings)
    {
        var i = runStart;
        while (i <= runEnd)
        {
            var j = i;
            while (j + 1 <= runEnd && occurrences[j + 1].Sentence - occurrences[i].Sentence < windowSentences)
                j++;

            var count = j - i + 1;
            if (count >= minOccurrences)
            {
                var name = text.Slice(occurrences[i].Span);
                var note = $"'{name}' repeated {count}x within {windowSentences} sentences " +
                           "with no other name between — a pronoun would be unambiguous";
                for (var k = i; k <= j; k++)
                {
                    findings.Add(new Finding(
                        rule.Id, occurrences[k].Span.Start, occurrences[k].Span.Length,
                        text.Slice(occurrences[k].Span), note, rule.Severity));
                }
                i = j + 1;
            }
            else
            {
                i++;
            }
        }
    }

    private static double GetParam(Rule rule, string name, double fallback) =>
        rule.Matcher is StructuralMatcher m && m.Parameters.TryGetValue(name, out var value) ? value : fallback;
}
