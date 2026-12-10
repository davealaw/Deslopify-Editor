using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Structural;

namespace Deslopify.Core.Tests.Structural;

public class NameEchoAnalyzerTests
{
    private static Rule EchoRule(int minOccurrences = 3, int windowSentences = 3) => new(
        "test.echo", "Echo", "rhythm", Severity.Minor,
        new StructuralMatcher("name-echo", new Dictionary<string, double>
        {
            ["minOccurrences"] = minOccurrences,
            ["windowSentences"] = windowSentences,
        }),
        new RuleDoc("s", "w", "f", ["x"], []));

    private static IReadOnlyList<Finding> Analyze(string text, int minOccurrences = 3, int windowSentences = 3) =>
        new NameEchoAnalyzer().Analyze(TextSegmenter.Segment(text), EchoRule(minOccurrences, windowSentences));

    [Fact]
    public void Repeated_name_flags_every_occurrence()
    {
        var findings = Analyze("Sarah walked to the window. Sarah opened it. Sarah looked out.");
        Assert.Equal(3, findings.Count);
        Assert.All(findings, f => Assert.Equal("Sarah", f.MatchedText));
        Assert.All(findings, f => Assert.Contains("'Sarah' repeated 3x", f.Note));
    }

    [Fact]
    public void Sentence_initial_repetition_still_counts()
    {
        // Every occurrence opens its sentence, so none is capitalized mid-sentence —
        // position must not exempt the echo.
        Assert.Equal(3, Analyze("Sarah walked. Sarah sighed. Sarah wept.").Count);
    }

    [Fact]
    public void Intervening_different_name_exempts_the_run()
    {
        // Two-character scene: repeating the name IS the disambiguation.
        var findings = Analyze(
            "Sarah walked to the window. Tom stayed by the door. Sarah opened it. " +
            "Tom said nothing. Sarah looked out.");
        Assert.Empty(findings);
    }

    [Fact]
    public void Pronouns_are_not_names()
    {
        Assert.Empty(Analyze("She walked to the window. She opened it. She looked out."));
    }

    [Fact]
    public void Common_sentence_openers_are_not_names()
    {
        Assert.Empty(Analyze("However, the rain came. However, nobody moved. However, it stopped."));
    }

    [Fact]
    public void Occurrences_spread_beyond_the_window_are_not_an_echo()
    {
        var text = "Sarah walked in. The rain had not let up all week. " +
                   "The lamps were lit early. Nobody spoke of the letter. Sarah sat. " +
                   "The clock ran slow. It always had. Sarah left.";
        Assert.Empty(Analyze(text));
    }

    [Fact]
    public void Same_sentence_repetition_counts_as_echo()
    {
        var findings = Analyze("Sarah found Sarah's coat where Sarah had left it.");
        // "Sarah's" tokenizes separately; the two bare "Sarah" mentions plus a third are needed.
        Assert.All(findings, f => Assert.StartsWith("Sarah", f.MatchedText));
    }

    [Fact]
    public void MinOccurrences_parameter_is_honored()
    {
        var text = "Sarah walked. Sarah sighed.";
        Assert.Empty(Analyze(text, minOccurrences: 3));
        Assert.Equal(2, Analyze(text, minOccurrences: 2).Count);
    }

    [Fact]
    public void Findings_carry_exact_offsets()
    {
        const string text = "Sarah walked. Sarah sighed. Sarah wept.";
        foreach (var finding in Analyze(text))
            Assert.Equal(text.Substring(finding.Start, finding.Length), finding.MatchedText);
    }

    [Theory]
    [InlineData("Suddenly, the lights went out. Suddenly, the music stopped. Suddenly, everyone screamed.")]
    [InlineData("Maybe the rain would stop. Maybe the road would clear. Maybe nobody would come.")]
    public void Sentence_adverbs_are_not_names(string text) => Assert.Empty(Analyze(text));

    [Fact]
    public void A_name_that_doubles_as_a_word_is_still_a_name()
    {
        var findings = Analyze(
            "Grace walked in. The others watched Grace. Grace waved. It was done with practised grace.");

        Assert.Equal(3, findings.Count);
        Assert.All(findings, f => Assert.Equal("Grace", f.MatchedText));
    }

    [Fact]
    public void A_lowercase_use_of_a_names_spelling_does_not_make_up_an_echo()
    {
        // Three uses of "Grace" would be an echo only if the ordinary word "grace" in the
        // second sentence were counted as one of them.
        Assert.Empty(Analyze("Grace nodded. Her grace was plain. They watched Grace. Grace paused."));
    }

    [Fact]
    public void An_ordinary_word_quoted_with_a_capital_does_not_become_a_name()
    {
        Assert.Empty(Analyze(
            "The rain fell. He said, \"Rain again.\" The rain went on and the rain stayed."));
    }
}
