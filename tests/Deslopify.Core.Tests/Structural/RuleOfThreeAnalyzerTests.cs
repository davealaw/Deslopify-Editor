using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Structural;

namespace Deslopify.Core.Tests.Structural;

public class RuleOfThreeAnalyzerTests
{
    private static readonly Rule TriadRule = new(
        "test.triad", "Triad", "rhetoric", Severity.Minor,
        new StructuralMatcher("rule-of-three", new Dictionary<string, double>()),
        new RuleDoc("s", "w", "f", ["x"], []));

    private static IReadOnlyList<Finding> Analyze(string text) =>
        new RuleOfThreeAnalyzer().Analyze(TextSegmenter.Segment(text), TriadRule);

    [Fact]
    public void Triad_span_covers_the_whole_list()
    {
        const string text = "It was bold, simple, and doomed from the start.";
        var finding = Assert.Single(Analyze(text));
        Assert.Equal(text.IndexOf("It was bold", StringComparison.Ordinal), finding.Start);
        Assert.Contains("bold, simple, and doomed", finding.MatchedText);
        Assert.Equal(text.Substring(finding.Start, finding.Length), finding.MatchedText);
    }

    [Fact]
    public void Four_item_lists_are_not_triads()
    {
        Assert.Empty(Analyze("We packed tents, ropes, lamps, and maps."));
    }

    [Fact]
    public void Oxford_comma_is_optional()
    {
        Assert.Single(Analyze("She was tired, hungry and done."));
    }

    [Fact]
    public void Multiple_triads_produce_multiple_findings()
    {
        var findings = Analyze("Fast, cheap, and good. Pick two, pray once, and wait forever.");
        Assert.Equal(2, findings.Count);
    }

    [Theory]
    [InlineData("Then, John, Mary, and Sue left for the coast.")]
    [InlineData("However, the sky, the sea, and the sand were grey.")]
    [InlineData("First, bold, simple, and doomed.")]
    [InlineData("After the storm, the roof, the fence, and the shed were gone.")]
    [InlineData("It rained. When it stopped, John, Mary, and Sue left.")]
    public void A_lead_in_comma_does_not_hide_a_triad(string text) => Assert.Single(Analyze(text));

    [Theory]
    [InlineData("Then we packed tents, ropes, lamps, and maps.")]
    [InlineData("However, tents, ropes, lamps, and maps were missing.")]
    [InlineData("They visited Italy, France, Spain, and Greece.")]
    public void A_longer_list_is_still_not_a_triad(string text) => Assert.Empty(Analyze(text));
}
