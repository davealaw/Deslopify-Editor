using Deslopify.App.Services;
using Deslopify.Core.Scoring;

namespace Deslopify.App.Tests;

/// <summary>
/// The first-run sample (SPEC §8.6) is a demo of what the tool claims, so what it
/// demonstrates is asserted rather than assumed. Rules move; a sample that quietly stopped
/// showing suppression, or drifted into lighting up everything, would teach the opposite of
/// the intended lesson without anyone noticing.
/// </summary>
public class ExampleDocumentTests
{
    private static (SlopScore Score, int Words, int Findings, int Suppressed, int Rules, int Categories) Analyze()
    {
        var analysis = new AnalysisService();
        var result = Core.Analysis.Analyzer.Analyze(ExampleDocument.Text, analysis.AllRules);
        var score = SlopScoreCalculator.Compute(result.Findings, analysis.AllRules, result.WordCount);

        var rulesById = analysis.AllRules.Rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var categories = result.Findings
            .Select(f => rulesById[f.RuleId].Category)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        return (score, result.WordCount, result.Findings.Count,
            result.Findings.Count(f => f.Suppressed),
            result.Findings.Select(f => f.RuleId).Distinct(StringComparer.Ordinal).Count(),
            categories);
    }

    [Fact]
    public void It_is_short_enough_to_read_on_screen()
    {
        var (_, words, _, _, _, _) = Analyze();
        Assert.InRange(words, 400, 850);
    }

    [Fact]
    public void It_shows_findings_immediately_across_several_categories()
    {
        var (_, _, findings, _, rules, categories) = Analyze();

        Assert.True(findings >= 15, $"only {findings} findings — nothing to click on open");
        Assert.True(rules >= 10, $"only {rules} distinct rules fired");
        // Enough spread that the category colours, underline styles and filter presets all
        // have something to distinguish.
        Assert.True(categories >= 4, $"only {categories} categories represented");
    }

    /// <summary>
    /// The ceiling, and the constraint that actually governs how the sample READS. A first
    /// version of this file had a floor on finding count and no ceiling of any kind, and
    /// drifted to 22.8% of characters highlighted — a wash, in which nothing is signal and
    /// the lesson a first-time user takes away is "this flags everything", the exact opposite
    /// of what the tool claims.
    ///
    /// Coverage rather than count because count is the wrong unit: `gen.rule-of-three` alone
    /// once contributed 221 highlighted characters from four matches, a quarter of all the
    /// ink on the page, while `gen.ai-vocabulary-tier1` costs six characters for the same
    /// one finding. What makes a page look flagged is area, not tally.
    /// </summary>
    [Fact]
    public void Highlights_read_as_spot_flags_rather_than_a_wash()
    {
        var text = ExampleDocument.Text;
        var analysis = new AnalysisService();
        var result = Core.Analysis.Analyzer.Analyze(text, analysis.AllRules);

        // Union, not sum: overlapping findings ink the same characters once, which is what
        // the reader sees.
        var covered = new bool[text.Length];
        foreach (var finding in result.Findings.Where(f => !f.IsDocumentLevel))
        {
            for (var i = Math.Max(finding.Start, 0); i < Math.Min(finding.Start + finding.Length, text.Length); i++)
                covered[i] = true;
        }

        var percentage = 100.0 * covered.Count(c => c) / text.Length;
        Assert.True(percentage <= 15,
            $"{percentage:0.0}% of characters are highlighted — that reads as a wash, not as flags");

        // A floor too: an example with nothing marked teaches nothing either.
        Assert.True(percentage >= 6, $"only {percentage:0.0}% highlighted — too little to demonstrate");
    }

    /// <summary>
    /// The lesson the sample exists to teach: the tool saw these and chose not to nag. They
    /// appear only when "Show below-threshold findings" is on.
    /// </summary>
    [Fact]
    public void Some_patterns_are_present_but_deliberately_below_their_gates()
    {
        var (_, _, _, suppressed, _, _) = Analyze();
        Assert.True(suppressed >= 2, $"only {suppressed} suppressed findings — density gating is invisible");
    }

    /// <summary>
    /// Provenance tells are never gated (see docs/calibration.md): one occurrence pins them.
    /// The sample carries exactly one so that behaviour is visible too.
    /// </summary>
    [Fact]
    public void An_ungated_provenance_tell_fires_on_its_single_occurrence()
    {
        var analysis = new AnalysisService();
        var result = Core.Analysis.Analyzer.Analyze(ExampleDocument.Text, analysis.AllRules);

        var placeholder = result.Findings.Where(f => f.RuleId == "gen.placeholder-text").ToList();
        Assert.Single(placeholder);
        Assert.False(placeholder[0].Suppressed);
    }

    /// <summary>
    /// A band, not a number: the sample must have real content in the breakdown without
    /// reading as a verdict. Deliberately loose — rule changes move it, and a snapshot here
    /// would fail on every calibration pass for no benefit.
    /// </summary>
    [Fact]
    public void It_scores_in_a_band_that_reads_as_a_reading_not_a_verdict()
    {
        var (score, _, _, _, _, _) = Analyze();
        Assert.InRange(score.Sdi, 15, 55);
        Assert.True(score.Breakdown.Count >= 10);
    }

    [Fact]
    public void It_is_not_a_caricature_that_trips_everything()
    {
        var (_, _, _, _, rules, _) = Analyze();
        var total = new AnalysisService().AllRules.Rules.Count;

        // Prose that hits everything reads as word salad and teaches "this flags everything".
        Assert.True(rules < total / 2, $"{rules} of {total} rules fired — the sample is a caricature");
    }
}
