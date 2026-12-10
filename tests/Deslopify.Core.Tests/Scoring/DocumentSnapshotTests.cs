using System.Text.Json;
using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;
using Deslopify.Core.Tests.Fixtures;

namespace Deslopify.Core.Tests.Scoring;

/// <summary>
/// SDI snapshots for whole-document fixtures (SPEC §13). Expected values live in
/// expected-scores.json with ±3 tolerance, so rule additions consciously acknowledge drift.
/// </summary>
public class DocumentSnapshotTests
{
    private const double Tolerance = 3.0;

    private static readonly Lazy<RuleSet> GeneralRules = new(() =>
        RuleSet.Create([RulePackLoader.LoadFromFile(RepoPaths.GeneralPackPath)]));

    private static double AnalyzeSdi(string fixture)
    {
        var text = File.ReadAllText(Path.Combine(RepoPaths.DocumentFixtures, fixture));
        return CompleteAnalysis.Of(text, GeneralRules.Value).Score.Sdi;
    }

    private static Dictionary<string, double> Expected() =>
        JsonSerializer.Deserialize<Dictionary<string, double>>(
            File.ReadAllText(Path.Combine(RepoPaths.DocumentFixtures, "expected-scores.json")))!;

    [Theory]
    [InlineData("llm-chapter.txt")]
    [InlineData("public-domain-excerpt.txt")]
    [InlineData("hybrid.txt")]
    [InlineData("persuasion-excerpt.txt")]
    public void Sdi_matches_snapshot(string fixture)
    {
        var actual = AnalyzeSdi(fixture);
        var expected = Expected()[fixture];
        Assert.True(Math.Abs(actual - expected) <= Tolerance,
            $"{fixture}: SDI {actual:0.00} differs from snapshot {expected:0.00} by more than ±{Tolerance}. " +
            "If the drift is intentional (rule changes), update expected-scores.json.");
    }

    [Fact]
    public void Slop_ordering_invariant_holds()
    {
        var llm = AnalyzeSdi("llm-chapter.txt");
        var hybrid = AnalyzeSdi("hybrid.txt");
        var persuasion = AnalyzeSdi("persuasion-excerpt.txt");
        var excerpt = AnalyzeSdi("public-domain-excerpt.txt");

        Assert.True(llm > hybrid, $"Expected SDI(llm {llm:0.0}) > SDI(hybrid {hybrid:0.0})");
        Assert.True(hybrid > persuasion, $"Expected SDI(hybrid {hybrid:0.0}) > SDI(persuasion {persuasion:0.0})");
        Assert.True(persuasion > excerpt, $"Expected SDI(persuasion {persuasion:0.0}) > SDI(excerpt {excerpt:0.0})");
    }

    /// <summary>
    /// The product's core claim is "excess is the problem, not presence" (SPEC §1, §4.3).
    /// The Persuasion excerpt (Austen, ch. XVII — verbatim from Project Gutenberg #105) uses
    /// em-dashes, triads, and 'rather than' heavily but legitimately: findings must FIRE,
    /// the gates must keep them quiet, and the SDI must land low but nonzero.
    /// </summary>
    [Fact]
    public void Human_excess_fires_findings_but_gates_keep_them_quiet()
    {
        var text = File.ReadAllText(Path.Combine(RepoPaths.DocumentFixtures, "persuasion-excerpt.txt"));
        var result = CompleteAnalysis.Of(text, GeneralRules.Value);
        Assert.True(result.IsComplete);

        var gatedRuleIds = GeneralRules.Value.Rules
            .Where(r => r.Frequency is not null)
            .Select(r => r.Id)
            .ToHashSet();

        // 1. Findings DID fire: em-dashes plus at least one other gated rule.
        var emDash = result.Findings.Where(f => f.RuleId == "gen.em-dash-density").ToList();
        Assert.NotEmpty(emDash);
        var otherGatedFired = result.Findings
            .Where(f => gatedRuleIds.Contains(f.RuleId) && f.RuleId != "gen.em-dash-density")
            .Select(f => f.RuleId)
            .Distinct()
            .ToList();
        Assert.NotEmpty(otherGatedFired);

        // 2. Human density stays under the gates (suppressed) or at least under saturation.
        Assert.All(emDash, f => Assert.True(f.Suppressed, "Austen's em-dash density tripped the gate"));
        foreach (var ruleId in otherGatedFired)
        {
            var findings = result.Findings.Where(f => f.RuleId == ruleId).ToList();
            var contribution = result.Score.Breakdown.Single(c => c.RuleId == ruleId);
            Assert.True(findings.All(f => f.Suppressed) || contribution.Normalized < 1.0,
                $"{ruleId}: fired unsuppressed AND saturated on verbatim Austen — gate or saturation " +
                $"needs recalibration (density {contribution.DensityPer1000:0.00}/1000).");
        }

        // 3. Low but nonzero: presence registers, excess does not.
        Assert.InRange(result.Score.Sdi, 0.01, 10.0);
    }
}
