using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;
using Deslopify.Core.Tests.Fixtures;

namespace Deslopify.Core.Tests.Analysis;

/// <summary>
/// Group A of the calibration policy (docs/calibration.md): provenance tells and machine
/// defects must fire on occurrence ONE, at full severity, forever.
///
/// This exists because threshold calibration is a mechanical process and this is the one
/// place where applying it mechanically would be a disaster. A corpus of human fiction
/// contains zero instances of "As an AI language model", so its measured p90 is 0 — and a
/// naive "gate = p90, minCount = 2" rule would hand these rules a gate that silently
/// suppresses the single most conclusive finding the tool can produce. A stray chatbot
/// disclaimer in a manuscript is not a style preference to be graded by density; it is
/// proof of provenance, and SPEC §7 requires it to pin the score.
///
/// The samples come from each rule's own must-match.txt, so this test cannot drift away
/// from what the rules actually match.
/// </summary>
public class ProvenanceRuleGatingTests
{
    /// <summary>
    /// Major-severity rules are provenance tells by definition; the two Info rules are
    /// machine artifacts (arrows, non-breaking spaces, markdown bold-headers) that a prose
    /// author does not type by accident.
    /// </summary>
    public static readonly string[] NeverGated =
    [
        "gen.model-disclaimers",
        "gen.placeholder-text",
        "gen.sycophancy",
        "gen.curly-artifacts",
        "gen.inline-header-lists",
    ];

    private static readonly Lazy<IReadOnlyList<RulePack>> Packs = new(() =>
    [
        RulePackLoader.LoadFromFile(RepoPaths.GeneralPackPath),
        RulePackLoader.LoadFromFile(RepoPaths.FictionPackPath),
    ]);

    /// <summary>
    /// ~10,000 words of real public-domain prose, so a single planted occurrence sits at
    /// ~0.1/1000 words — below any gate anyone would plausibly ship.
    /// </summary>
    private static readonly Lazy<string> Filler = new(() =>
    {
        var excerpt = File.ReadAllText(
            Path.Combine(RepoPaths.DocumentFixtures, "public-domain-excerpt.txt"));
        return string.Concat(Enumerable.Repeat(excerpt + "\n\n", 30));
    });

    public static TheoryData<string> Rules()
    {
        var data = new TheoryData<string>();
        foreach (var id in NeverGated)
            data.Add(id);
        return data;
    }

    [Theory]
    [MemberData(nameof(Rules))]
    public void Provenance_rule_declares_no_frequency_gate(string ruleId)
    {
        var rule = Packs.Value.SelectMany(p => p.Rules).Single(r => r.Id == ruleId);
        Assert.True(rule.Frequency is null,
            $"{ruleId} must never carry a frequency gate: one occurrence is conclusive. " +
            $"Found gate {rule.Frequency?.Per1000Words}/1000 minCount {rule.Frequency?.MinCount}. " +
            "See docs/calibration.md, Group A.");
    }

    [Theory]
    [MemberData(nameof(Rules))]
    public void Single_occurrence_in_a_long_document_fires_unsuppressed(string ruleId)
    {
        var sample = FirstMustMatchSample(ruleId);
        var rules = RuleSet.Create(Packs.Value, r => r.Id == ruleId);

        // Guard the experiment: the filler must be silent for this rule, or "it fired"
        // would prove nothing about the planted occurrence.
        var control = CompleteAnalysis.Of(Filler.Value, rules);
        Assert.True(control.IsComplete);
        Assert.Empty(control.Findings);

        var result = CompleteAnalysis.Of(Filler.Value + sample + "\n", rules);
        Assert.True(result.IsComplete);

        Assert.NotEmpty(result.Findings);
        Assert.All(result.Findings, f => Assert.False(f.Suppressed,
            $"{ruleId} was SUPPRESSED at {Analyzer.DensityPer1000(result.Findings.Count, result.WordCount):0.00}/1000 " +
            $"words ({result.WordCount:N0} words). A provenance tell must fire on occurrence one — " +
            "a gate derived from corpus p90 has been applied to a rule that must never have one."));
    }

    private static string FirstMustMatchSample(string ruleId)
    {
        var path = Path.Combine(RepoPaths.RuleFixtures, ruleId, "must-match.txt");
        return File.ReadAllText(path)
            .Split(["\r\n---\r\n", "\n---\n"], StringSplitOptions.None)
            .Select(s => s.Trim('\r', '\n'))
            .First(s => s.Length > 0);
    }
}
