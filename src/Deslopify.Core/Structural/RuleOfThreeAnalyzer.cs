using System.Text.RegularExpressions;
using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Structural;

/// <summary>
/// Detects "A, B, and C" triads — lists of exactly three short items. Longer enumerations
/// are deliberately not flagged: the tricolon is the tell, not lists in general.
/// </summary>
public sealed class RuleOfThreeAnalyzer : IStructuralAnalyzer
{
    private const string Chunk = @"[\w'’-]+(?: [\w'’-]+){0,3}";

    private static readonly Regex Triad = new(
        $@"\b({Chunk}), ({Chunk}),? (?:and|or) ({Chunk})\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromMilliseconds(500));

    /// <summary>Single words that introduce a sentence and so are not a list's first item.</summary>
    private static readonly HashSet<string> LeadInWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "afterward", "afterwards", "again", "also", "besides", "certainly", "consequently",
        "eventually", "finally", "first", "furthermore", "honestly", "however", "indeed", "inside",
        "instead", "later", "maybe", "meanwhile", "moreover", "naturally", "nevertheless", "no",
        "now", "oh", "once", "otherwise", "outside", "overall", "perhaps", "second", "so", "soon",
        "still", "suddenly", "then", "therefore", "third", "thus", "today", "tomorrow", "tonight",
        "ultimately", "well", "yes", "yesterday",
    };

    /// <summary>Words that open an introductory clause or phrase ("After the storm,").</summary>
    private static readonly HashSet<string> ClauseOpeners = new(StringComparer.OrdinalIgnoreCase)
    {
        "after", "although", "as", "at", "because", "before", "by", "despite", "during", "for",
        "from", "if", "in", "on", "once", "over", "since", "though", "under", "unless", "until",
        "when", "whenever", "whereas", "while", "with", "without",
    };

    public string Id => StructuralAnalyzers.RuleOfThree;

    public IReadOnlyList<Finding> Analyze(SegmentedText text, Rule rule)
    {
        var findings = new List<Finding>();
        foreach (Match match in Triad.Matches(text.Text))
        {
            // ", A, B, and C" is the tail of a 4+ item list, which is exactly three no longer —
            // unless what stands before the comma only introduces the sentence.
            if (match.Index >= 2 && text.Text[match.Index - 1] == ' ' && text.Text[match.Index - 2] == ','
                && !IsLeadIn(text.Text, match.Index - 2))
                continue;

            findings.Add(new Finding(
                rule.Id,
                match.Index,
                match.Length,
                match.Value,
                Note: "triad",
                rule.Severity));
        }
        return findings;
    }

    private static bool IsLeadIn(string text, int comma)
    {
        var start = comma;
        while (start > 0 && !".!?;:\n\"“”(—".Contains(text[start - 1]))
            start--;

        var clause = text[start..comma].Trim();
        if (clause.Contains(','))
            return false;

        var words = clause.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length switch
        {
            0 => false,
            1 => LeadInWords.Contains(words[0]),
            _ => ClauseOpeners.Contains(words[0]),
        };
    }
}
