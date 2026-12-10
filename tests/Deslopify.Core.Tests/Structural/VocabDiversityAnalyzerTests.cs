using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Structural;

namespace Deslopify.Core.Tests.Structural;

public class VocabDiversityAnalyzerTests
{
    private static Rule DiversityRule(int windowTokens = 20, double minMattr = 0.6) => new(
        "test.mattr", "MATTR", "rhetoric", Severity.Info,
        new StructuralMatcher("vocab-diversity", new Dictionary<string, double>
        {
            ["windowTokens"] = windowTokens,
            ["minMattr"] = minMattr,
        }),
        new RuleDoc("s", "w", "f", ["x"], []));

    private static IReadOnlyList<Finding> Analyze(string text, int window = 20, double minMattr = 0.6) =>
        new VocabDiversityAnalyzer().Analyze(TextSegmenter.Segment(text), DiversityRule(window, minMattr));

    [Fact]
    public void Repetitive_text_yields_one_document_level_finding()
    {
        var text = string.Join(" ", Enumerable.Repeat("the cat sat on the mat", 10)) + ".";
        var finding = Assert.Single(Analyze(text));
        Assert.True(finding.IsDocumentLevel);
        Assert.Equal(0, finding.Start);
        Assert.Equal(0, finding.Length);
        Assert.Contains("MATTR", finding.Note);
    }

    [Fact]
    public void Varied_text_is_not_flagged()
    {
        const string text = "Marta inherited the orchard when her uncle vanished, leaving violet ink, " +
            "gnarled survivors, library books, nine-fingered neighbors, patient bees, June blossoms, " +
            "highway tourists, August wasps, small gambles, distant markets, October light, and amber windfalls.";
        Assert.Empty(Analyze(text));
    }

    [Fact]
    public void Texts_shorter_than_the_window_are_never_judged()
    {
        Assert.Empty(Analyze("the the the the the.", window: 100));
    }

    [Fact]
    public void Mattr_is_case_insensitive_over_tokens()
    {
        var text = string.Join(" ", Enumerable.Repeat("The THE the tHe", 10)) + ".";
        var finding = Assert.Single(Analyze(text, window: 10));
        Assert.Contains("MATTR 0.10", finding.Note);
    }
}
