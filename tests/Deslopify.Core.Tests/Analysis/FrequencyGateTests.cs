using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.Core.Tests.Analysis;

public class FrequencyGateTests
{
    private static RuleSet GatedRuleSet(double per1000Words, int minCount) =>
        RuleSet.Create([RulePackLoader.LoadFromJson($$"""
        {
          "packId": "test", "packName": "Test", "version": "1.0",
          "rules": [
            {
              "id": "test.emdash", "name": "Em dash", "category": "punctuation", "severity": "minor",
              "matcher": { "type": "regex", "patterns": ["—"] },
              "frequency": { "per1000Words": {{per1000Words}}, "minCount": {{minCount}} },
              "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] }
            }
          ]
        }
        """)]);

    // 20 words + 1 em dash → 50/1000 words
    private const string SparseText = "one two three four five six seven eight nine ten " +
                                      "eleven twelve thirteen fourteen fifteen sixteen — seventeen eighteen nineteen twenty";

    [Fact]
    public void Below_density_threshold_findings_are_suppressed_not_dropped()
    {
        var result = CompleteAnalysis.Of(SparseText, GatedRuleSet(per1000Words: 100, minCount: 1));
        var finding = Assert.Single(result.Findings);
        Assert.True(finding.Suppressed);
        Assert.Equal(Severity.Minor, finding.Severity);   // severity untouched
    }

    [Fact]
    public void At_or_above_density_threshold_findings_are_not_suppressed()
    {
        var result = CompleteAnalysis.Of(SparseText, GatedRuleSet(per1000Words: 50, minCount: 1));
        Assert.False(Assert.Single(result.Findings).Suppressed);
    }

    [Fact]
    public void Below_minCount_findings_are_suppressed_even_at_high_density()
    {
        // 1 em dash in 3 words = 333/1000 — density passes, count does not.
        var result = CompleteAnalysis.Of("word — word", GatedRuleSet(per1000Words: 1, minCount: 2));
        Assert.True(Assert.Single(result.Findings).Suppressed);
    }

    [Fact]
    public void Ungated_rules_are_never_suppressed()
    {
        var rules = RuleSet.Create([RulePackLoader.LoadFromJson("""
        {
          "packId": "test", "packName": "Test", "version": "1.0",
          "rules": [
            { "id": "test.x", "name": "X", "category": "c", "severity": "major",
              "matcher": { "type": "regex", "patterns": ["—"] },
              "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] } }
          ]
        }
        """)]);
        var result = CompleteAnalysis.Of(SparseText, rules);
        Assert.False(Assert.Single(result.Findings).Suppressed);
    }

    [Fact]
    public void DensityPer1000_is_sane()
    {
        Assert.Equal(50, Analyzer.DensityPer1000(1, 20));
        Assert.Equal(2, Analyzer.DensityPer1000(30, 15000));
    }
}
