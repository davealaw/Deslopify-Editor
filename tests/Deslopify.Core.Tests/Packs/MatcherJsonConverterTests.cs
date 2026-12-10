using System.Text.Json;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.Core.Tests.Packs;

public class MatcherJsonConverterTests
{
    private static Matcher Deserialize(string json) =>
        JsonSerializer.Deserialize<Matcher>(json, RulePackJson.Options)!;

    [Fact]
    public void Regex_matcher_round_trips()
    {
        var original = new RegexMatcher(["\\bfoo\\b", "bar+"], IgnoreCase: false);
        var json = JsonSerializer.Serialize<Matcher>(original, RulePackJson.Options);
        var restored = Assert.IsType<RegexMatcher>(Deserialize(json));
        Assert.Equal(original.Patterns, restored.Patterns);
        Assert.Equal(original.IgnoreCase, restored.IgnoreCase);
    }

    [Fact]
    public void Lexicon_matcher_round_trips()
    {
        var original = new LexiconMatcher(["delve", "tapestry"], Inflections: true);
        var json = JsonSerializer.Serialize<Matcher>(original, RulePackJson.Options);
        var restored = Assert.IsType<LexiconMatcher>(Deserialize(json));
        Assert.Equal(original.Entries, restored.Entries);
        Assert.Equal(original.Inflections, restored.Inflections);
    }

    [Fact]
    public void Structural_matcher_round_trips()
    {
        var original = new StructuralMatcher("rule-of-three", new Dictionary<string, double> { ["windowSentences"] = 8 });
        var json = JsonSerializer.Serialize<Matcher>(original, RulePackJson.Options);
        var restored = Assert.IsType<StructuralMatcher>(Deserialize(json));
        Assert.Equal("rule-of-three", restored.AnalyzerId);
        Assert.Equal(8, restored.Parameters["windowSentences"]);
    }

    [Fact]
    public void IgnoreCase_defaults_to_true()
    {
        var matcher = Assert.IsType<RegexMatcher>(Deserialize("""{"type":"regex","patterns":["x"]}"""));
        Assert.True(matcher.IgnoreCase);
    }

    [Fact]
    public void Structural_parameters_default_to_empty()
    {
        var matcher = Assert.IsType<StructuralMatcher>(
            Deserialize("""{"type":"structural","analyzerId":"rule-of-three"}"""));
        Assert.Empty(matcher.Parameters);
    }

    [Theory]
    [InlineData("""{"patterns":["x"]}""")]
    [InlineData("""{"type":"telepathy"}""")]
    [InlineData("""{"type":"regex","patterns":[]}""")]
    [InlineData("""{"type":"structural"}""")]
    public void Invalid_matchers_throw_JsonException(string json) =>
        Assert.Throws<JsonException>(() => Deserialize(json));

    [Fact]
    public void Rule_with_camelCase_severity_deserializes()
    {
        var json = """
        {
          "id": "test.rule", "name": "Test", "category": "test", "severity": "major",
          "matcher": {"type": "lexicon", "entries": ["delve"]},
          "doc": {"summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": []}
        }
        """;
        var rule = JsonSerializer.Deserialize<Rule>(json, RulePackJson.Options)!;
        Assert.Equal(Severity.Major, rule.Severity);
        Assert.Null(rule.Frequency);
        Assert.Equal(5.0, rule.SaturationDensity);   // schema default
        Assert.Equal("f", rule.Doc.WhenItsFine);
    }

    [Fact]
    public void FrequencyGate_minCount_defaults_to_one()
    {
        var gate = JsonSerializer.Deserialize<FrequencyGate>("""{"per1000Words":1.5}""", RulePackJson.Options)!;
        Assert.Equal(1, gate.MinCount);
        Assert.Equal(1.5, gate.Per1000Words);
    }
}
