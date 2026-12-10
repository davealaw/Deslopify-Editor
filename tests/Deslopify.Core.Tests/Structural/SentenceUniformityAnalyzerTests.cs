using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Structural;

namespace Deslopify.Core.Tests.Structural;

public class SentenceUniformityAnalyzerTests
{
    private static Rule UniformityRule(int windowSentences = 4, double maxCv = 0.28) => new(
        "test.uniform", "Uniform", "rhetoric", Severity.Info,
        new StructuralMatcher("sentence-uniformity", new Dictionary<string, double>
        {
            ["windowSentences"] = windowSentences,
            ["maxCv"] = maxCv,
        }),
        new RuleDoc("s", "w", "f", ["x"], []));

    private static IReadOnlyList<Finding> Analyze(string text, int window = 4, double maxCv = 0.28) =>
        new SentenceUniformityAnalyzer().Analyze(TextSegmenter.Segment(text), UniformityRule(window, maxCv));

    private const string Uniform =
        "The cat sat on the mat today. The dog lay by the door again. " +
        "The bird flew to the sill once. The mouse hid in the wall well.";

    private const string Bursty =
        "It rained. The gutters, cleared by no one since the autumn everyone still argued about, surrendered at midnight. " +
        "She lit the stove. Nothing in that whole sodden, creaking, stubborn old house dried before morning came round.";

    [Fact]
    public void Uniform_window_is_flagged_with_cv_note()
    {
        var finding = Assert.Single(Analyze(Uniform));
        Assert.Contains("sentence-length CV", finding.Note);
        Assert.False(finding.IsDocumentLevel);   // spans the window, not the document
        Assert.StartsWith("The cat sat", finding.MatchedText);
        Assert.EndsWith("well.", finding.MatchedText);
    }

    [Fact]
    public void Bursty_window_is_not_flagged()
    {
        Assert.Empty(Analyze(Bursty));
    }

    [Fact]
    public void Documents_shorter_than_the_window_are_never_flagged()
    {
        Assert.Empty(Analyze(Uniform, window: 12));
    }

    [Fact]
    public void Threshold_parameter_is_honored()
    {
        Assert.Empty(Analyze(Uniform, maxCv: 0.0));
    }
}
