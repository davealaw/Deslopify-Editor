using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;
using Deslopify.Core.Scoring;

namespace Deslopify.Core.Tests.Scoring;

public class SlopScoreCalculatorTests
{
    private static RuleSet TwoRuleSet() => RuleSet.Create([RulePackLoader.LoadFromJson("""
    {
      "packId": "test", "packName": "T", "version": "1.0",
      "rules": [
        { "id": "test.major", "name": "A", "category": "c", "severity": "major",
          "saturationDensity": 10.0,
          "matcher": { "type": "lexicon", "entries": ["alpha"] },
          "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] } },
        { "id": "test.info", "name": "B", "category": "c", "severity": "info",
          "saturationDensity": 10.0,
          "matcher": { "type": "lexicon", "entries": ["beta"] },
          "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] } }
      ]
    }
    """)]);

    [Fact]
    public void Sdi_follows_the_spec_formula()
    {
        // 100 words, one "alpha" → density 10/1000 → norm 1.0 at saturation 10.
        var filler = string.Join(" ", Enumerable.Repeat("word", 99));
        var result = CompleteAnalysis.Of("alpha " + filler, TwoRuleSet());

        // Σweights = 2.0 (major) + 0.5 (info); contribution = 1.0 × 2.0.
        Assert.Equal(100 * 2.0 / 2.5, result.Score.Sdi, precision: 5);
        var contribution = Assert.Single(result.Score.Breakdown);
        Assert.Equal("test.major", contribution.RuleId);
        Assert.Equal(10.0, contribution.DensityPer1000, precision: 5);
        Assert.Equal(1.0, contribution.Normalized);
    }

    [Fact]
    public void Norm_is_clamped_at_one()
    {
        var result = CompleteAnalysis.Of("alpha alpha alpha alpha alpha", TwoRuleSet());
        Assert.Equal(1.0, result.Score.Breakdown.Single().Normalized);
        Assert.True(result.Score.Sdi <= 100);
    }

    [Fact]
    public void Empty_text_scores_zero()
    {
        var result = CompleteAnalysis.Of("nothing to see here", TwoRuleSet());
        Assert.Equal(0, result.Score.Sdi);
        Assert.Empty(result.Score.Breakdown);
    }

    [Fact]
    public void Suppressed_findings_contribute_at_half_weight()
    {
        var gated = RuleSet.Create([RulePackLoader.LoadFromJson("""
        {
          "packId": "test", "packName": "T", "version": "1.0",
          "rules": [
            { "id": "test.gated", "name": "A", "category": "c", "severity": "minor",
              "saturationDensity": 1000.0,
              "matcher": { "type": "lexicon", "entries": ["alpha"] },
              "frequency": { "per1000Words": 900, "minCount": 5 },
              "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] } }
          ]
        }
        """)]);
        var result = CompleteAnalysis.Of("alpha beta gamma delta", gated);

        var contribution = result.Score.Breakdown.Single();
        Assert.True(contribution.Suppressed);
        // density 250, norm 0.25, weight 1.0, halved → 0.125; one rule → SDI 12.5
        Assert.Equal(12.5, result.Score.Sdi, precision: 5);
    }

    [Fact]
    public void Document_level_findings_count_as_saturated()
    {
        var pack = RulePackLoader.LoadFromJson("""
        {
          "packId": "test", "packName": "T", "version": "1.0",
          "rules": [
            { "id": "test.mattr", "name": "M", "category": "c", "severity": "info",
              "matcher": { "type": "structural", "analyzerId": "vocab-diversity",
                           "parameters": { "windowTokens": 10, "minMattr": 0.6 } },
              "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] } }
          ]
        }
        """);
        var text = string.Join(" ", Enumerable.Repeat("the the the the", 10));
        var result = CompleteAnalysis.Of(text, RuleSet.Create([pack]));

        var contribution = result.Score.Breakdown.Single();
        Assert.Equal(1.0, contribution.Normalized);
        Assert.Equal(100.0, result.Score.Sdi, precision: 5);   // sole enabled rule, saturated
    }
}
