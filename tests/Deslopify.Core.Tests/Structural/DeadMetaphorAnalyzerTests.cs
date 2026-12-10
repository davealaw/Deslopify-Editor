using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Structural;

namespace Deslopify.Core.Tests.Structural;

public class DeadMetaphorAnalyzerTests
{
    private static Rule MetaphorRule(int minOccurrences = 4, double minPer1000 = 5.0) => new(
        "test.dead", "Dead", "rhetoric", Severity.Minor,
        new StructuralMatcher("dead-metaphor", new Dictionary<string, double>
        {
            ["minOccurrences"] = minOccurrences,
            ["minPer1000Words"] = minPer1000,
        }),
        new RuleDoc("s", "w", "f", ["x"], []));

    private static IReadOnlyList<Finding> Analyze(string text, int minOccurrences = 4) =>
        new DeadMetaphorAnalyzer().Analyze(TextSegmenter.Segment(text), MetaphorRule(minOccurrences));

    [Fact]
    public void Overused_word_flags_every_occurrence_with_shared_note()
    {
        var findings = Analyze("The walls rose. New walls followed. More walls came. Only walls remained.");
        Assert.Equal(4, findings.Count);
        Assert.All(findings, f => Assert.Equal("walls", f.MatchedText.ToLowerInvariant()));
        Assert.All(findings, f => Assert.Contains("'walls' appears 4x", f.Note));
        Assert.All(findings, f => Assert.False(f.IsDocumentLevel));
    }

    [Fact]
    public void Proper_nouns_are_not_dead_metaphors()
    {
        Assert.Empty(Analyze("Marta pruned. Marta grafted. Marta waited. Marta won."));
    }

    [Fact]
    public void Common_narrative_words_are_exempt()
    {
        Assert.Empty(Analyze("He said yes. She said no. They said maybe. We said nothing."));
    }

    [Fact]
    public void Below_occurrence_threshold_is_silent()
    {
        Assert.Empty(Analyze("The walls rose. New walls followed. More walls came. Only walls remained.",
            minOccurrences: 5));
    }

    [Fact]
    public void Short_words_are_ignored()
    {
        Assert.Empty(Analyze("The fog hid the fog behind more fog, and fog won."));
    }
}
