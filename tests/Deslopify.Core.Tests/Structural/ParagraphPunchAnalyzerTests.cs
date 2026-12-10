using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Structural;

namespace Deslopify.Core.Tests.Structural;

public class ParagraphPunchAnalyzerTests
{
    private static Rule PunchRule(int maxWords = 6, int minConsecutive = 3) => new(
        "test.punch", "Punch", "rhythm", Severity.Minor,
        new StructuralMatcher("paragraph-punch", new Dictionary<string, double>
        {
            ["maxWords"] = maxWords,
            ["minConsecutive"] = minConsecutive,
        }),
        new RuleDoc("s", "w", "f", ["x"], []));

    private static IReadOnlyList<Finding> Analyze(string text, int maxWords = 6, int minConsecutive = 3) =>
        new ParagraphPunchAnalyzer().Analyze(TextSegmenter.Segment(text), PunchRule(maxWords, minConsecutive));

    private const string ThreePunches =
        "He locked the door and checked the street. It was a long night.\n\n" +
        "She counted the money in the dark. It wasn't enough.\n\n" +
        "The engine caught on the third try. Finally.";

    [Fact]
    public void Run_of_short_closers_flags_each_closing_sentence()
    {
        var findings = Analyze(ThreePunches);
        Assert.Equal(3, findings.Count);
        Assert.Equal(["It was a long night.", "It wasn't enough.", "Finally."],
            findings.Select(f => f.MatchedText));
        Assert.All(findings, f => Assert.Contains("3 consecutive paragraphs", f.Note));
    }

    [Fact]
    public void Two_consecutive_punches_are_not_a_pattern()
    {
        var text = "He locked the door and checked the street twice. It was a long night.\n\n" +
                   "She counted the money in the dark. It wasn't enough.\n\n" +
                   "The engine caught on the third try, which was one more than she had expected it to need.";
        Assert.Empty(Analyze(text));
    }

    [Fact]
    public void Long_closers_break_the_run()
    {
        var text = "First paragraph runs on. Short one.\n\n" +
                   "Second paragraph ends with a closing sentence long enough to break any run of punches.\n\n" +
                   "Third ends short. Yes.";
        Assert.Empty(Analyze(text));
    }

    [Fact]
    public void Single_sentence_paragraphs_count_as_their_own_closer()
    {
        var text = "It was a long night.\n\nIt wasn't enough.\n\nFinally.";
        Assert.Equal(3, Analyze(text).Count);
    }

    [Fact]
    public void Parameters_are_honored()
    {
        Assert.Empty(Analyze(ThreePunches, maxWords: 1));
        Assert.Empty(Analyze(ThreePunches, minConsecutive: 4));
    }

    [Fact]
    public void Findings_carry_exact_offsets()
    {
        foreach (var finding in Analyze(ThreePunches))
            Assert.Equal(ThreePunches.Substring(finding.Start, finding.Length), finding.MatchedText);
    }
}
