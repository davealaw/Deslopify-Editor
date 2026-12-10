using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Structural;

namespace Deslopify.Core.Tests.Structural;

public class RepeatedOpenerAnalyzerTests
{
    private static Rule OpenerRule(int minRepeats = 3) => new(
        "test.opener", "Opener", "rhetoric", Severity.Minor,
        new StructuralMatcher("repeated-opener", new Dictionary<string, double> { ["minRepeats"] = minRepeats }),
        new RuleDoc("s", "w", "f", ["x"], []));

    private static IReadOnlyList<Finding> Analyze(string text, int minRepeats = 3) =>
        new RepeatedOpenerAnalyzer().Analyze(TextSegmenter.Segment(text), OpenerRule(minRepeats));

    [Fact]
    public void Anaphora_finding_spans_the_whole_run()
    {
        const string text = "They built engines. They built power. They built walls. The rest is history.";
        var finding = Assert.Single(Analyze(text));
        Assert.StartsWith("They built engines.", finding.MatchedText);
        Assert.EndsWith("They built walls.", finding.MatchedText);
        Assert.Contains("'they'", finding.Note);
    }

    [Fact]
    public void Two_repeats_are_not_flagged()
    {
        Assert.Empty(Analyze("They came at dawn. They left at dusk. Nobody minded."));
    }

    [Fact]
    public void The_is_too_common_to_flag()
    {
        Assert.Empty(Analyze("The river rose. The bridge held. The town slept."));
    }

    [Fact]
    public void Transition_paragraph_openers_flag_each_occurrence()
    {
        const string text = "However, the budget fell.\n\nFurthermore, the vendor left.\n\nAdditionally, permits lapsed.";
        var findings = Analyze(text);
        Assert.Equal(3, findings.Count);
        Assert.All(findings, f => Assert.Contains("transition word", f.Note));
        Assert.Equal(["However", "Furthermore", "Additionally"], findings.Select(f => f.MatchedText));
    }

    [Fact]
    public void MinRepeats_parameter_is_honored()
    {
        var text = "Everything burned. Everything froze.";
        Assert.Empty(Analyze(text, minRepeats: 3));
        Assert.Single(Analyze(text, minRepeats: 2));
    }
}
