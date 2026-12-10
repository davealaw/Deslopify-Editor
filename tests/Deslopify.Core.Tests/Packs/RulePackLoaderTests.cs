using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.Core.Tests.Packs;

public class RulePackLoaderTests
{
    private const string ValidPack = """
    {
      "packId": "test",
      "packName": "Test Pack",
      "version": "1.0",
      "appliesTo": ["general"],
      "rules": [
        {
          "id": "test.delve",
          "name": "Delve",
          "category": "vocabulary",
          "severity": "minor",
          "matcher": { "type": "lexicon", "entries": ["delve"] },
          "frequency": { "per1000Words": 1.5, "minCount": 3 },
          "doc": {
            "summary": "s", "why": "w", "whenItsFine": "f",
            "fixes": ["dig into"],
            "examples": [{ "before": "We delve into it.", "after": "We dig into it." }]
          }
        }
      ]
    }
    """;

    [Fact]
    public void Valid_pack_loads()
    {
        var pack = RulePackLoader.LoadFromJson(ValidPack);
        Assert.Equal("test", pack.PackId);
        var rule = Assert.Single(pack.Rules);
        Assert.Equal(Severity.Minor, rule.Severity);
        Assert.Equal(3, rule.Frequency!.MinCount);
        Assert.Equal(5.0, rule.SaturationDensity);
    }

    [Fact]
    public void Malformed_json_reports_parse_error()
    {
        var ex = Assert.Throws<PackValidationException>(() => RulePackLoader.LoadFromJson("{ not json"));
        Assert.Contains("Not valid JSON", ex.Errors.Single());
    }

    [Theory]
    [InlineData("\"packId\": \"test\"", "\"packId\": \"Test Pack!\"")]                    // bad packId pattern
    [InlineData("\"severity\": \"minor\"", "\"severity\": \"catastrophic\"")]             // bad severity
    [InlineData("\"whenItsFine\": \"f\",", "")]                                           // missing whenItsFine
    [InlineData("\"fixes\": [\"dig into\"],", "\"fixes\": [],")]                          // empty fixes
    [InlineData("\"id\": \"test.delve\"", "\"id\": \"NotKebab\"")]                        // bad rule id
    [InlineData("\"matcher\": { \"type\": \"lexicon\", \"entries\": [\"delve\"] }",
                "\"matcher\": { \"type\": \"lexicon\" }")]                                // matcher missing entries
    public void Schema_violations_are_rejected(string find, string replace)
    {
        var json = ValidPack.Replace(find, replace);
        Assert.NotEqual(ValidPack, json);   // guard: the mutation must have applied
        Assert.Throws<PackValidationException>(() => RulePackLoader.LoadFromJson(json));
    }

    [Fact]
    public void Uncompilable_regex_is_rejected_with_rule_id()
    {
        var json = ValidPack.Replace(
            "{ \"type\": \"lexicon\", \"entries\": [\"delve\"] }",
            "{ \"type\": \"regex\", \"patterns\": [\"(unclosed\"] }");
        var ex = Assert.Throws<PackValidationException>(() => RulePackLoader.LoadFromJson(json));
        Assert.Contains(ex.Errors, e => e.StartsWith("test.delve:") && e.Contains("does not compile"));
    }

    [Fact]
    public void Unknown_structural_analyzer_is_rejected()
    {
        var json = ValidPack.Replace(
            "{ \"type\": \"lexicon\", \"entries\": [\"delve\"] }",
            "{ \"type\": \"structural\", \"analyzerId\": \"vibe-check\" }");
        var ex = Assert.Throws<PackValidationException>(() => RulePackLoader.LoadFromJson(json));
        Assert.Contains(ex.Errors, e => e.Contains("unknown structural analyzer 'vibe-check'"));
    }

    [Fact]
    public void Known_structural_analyzer_is_accepted()
    {
        var json = ValidPack.Replace(
            "{ \"type\": \"lexicon\", \"entries\": [\"delve\"] }",
            "{ \"type\": \"structural\", \"analyzerId\": \"rule-of-three\", \"parameters\": { \"maxPer1000Words\": 4 } }");
        var pack = RulePackLoader.LoadFromJson(json);
        var matcher = Assert.IsType<StructuralMatcher>(pack.Rules[0].Matcher);
        Assert.Equal(4, matcher.Parameters["maxPer1000Words"]);
    }

    [Fact]
    public void Duplicate_rule_ids_are_rejected()
    {
        const string rule = """
        {
          "id": "test.dup", "name": "Dup", "category": "c", "severity": "info",
          "matcher": { "type": "lexicon", "entries": ["x"] },
          "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] }
        }
        """;
        var json = $$"""
        { "packId": "test", "packName": "T", "version": "1.0", "rules": [{{rule}}, {{rule}}] }
        """;
        var ex = Assert.Throws<PackValidationException>(() => RulePackLoader.LoadFromJson(json));
        Assert.Contains(ex.Errors, e => e.Contains("Duplicate rule id 'test.dup'"));
    }

    [Fact]
    public void Unknown_top_level_property_is_rejected()
    {
        var json = ValidPack.Replace("\"packId\": \"test\",", "\"packId\": \"test\", \"vibes\": true,");
        Assert.Throws<PackValidationException>(() => RulePackLoader.LoadFromJson(json));
    }

    [Fact]
    public void General_pack_loads_from_embedded_resource()
    {
        var pack = RulePackLoader.LoadEmbedded("general");
        Assert.Equal("general", pack.PackId);
        Assert.NotEmpty(pack.Rules);
    }

    [Fact]
    public void LoadFromFile_works()
    {
        var path = Path.Combine(Path.GetTempPath(), $"deslopify-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, ValidPack);
            Assert.Equal("test", RulePackLoader.LoadFromFile(path).PackId);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
