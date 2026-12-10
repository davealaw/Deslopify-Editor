using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.Core.Tests.Analysis;

public class AnalyzerTests
{
    private static RuleSet SingleRuleSet(string matcherJson, string severity = "minor", string? frequencyJson = null)
    {
        var json = $$"""
        {
          "packId": "test", "packName": "Test", "version": "1.0",
          "rules": [
            {
              "id": "test.rule", "name": "Test rule", "category": "test", "severity": "{{severity}}",
              "matcher": {{matcherJson}},
              {{(frequencyJson is null ? "" : $"\"frequency\": {frequencyJson},")}}
              "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] }
            }
          ]
        }
        """;
        return RuleSet.Create([RulePackLoader.LoadFromJson(json)]);
    }

    [Fact]
    public void Regex_rule_reports_exact_offsets()
    {
        var rules = SingleRuleSet("""{ "type": "regex", "patterns": ["\\bnot just\\b"] }""");
        var text = "This is not just a tool. It is not just a paradigm.";
        var result = CompleteAnalysis.Of(text, rules);

        Assert.Equal(2, result.Findings.Count);
        var first = result.Findings[0];
        Assert.Equal(text.IndexOf("not just", StringComparison.Ordinal), first.Start);
        Assert.Equal("not just".Length, first.Length);
        Assert.Equal("not just", first.MatchedText);
        Assert.Equal(Severity.Minor, first.Severity);
        Assert.Equal("test.rule", first.RuleId);
        Assert.Equal(text.Substring(first.Start, first.Length), first.MatchedText);
    }

    [Fact]
    public void Lexicon_rule_matches_words_and_phrases_case_insensitively()
    {
        var rules = SingleRuleSet("""{ "type": "lexicon", "entries": ["delve", "testament to"] }""");
        var result = CompleteAnalysis.Of("A Testament To greatness. We delve deep. Delderfield is fine.", rules);

        Assert.Equal(2, result.Findings.Count);
        Assert.Equal("Testament To", result.Findings[0].MatchedText);
        Assert.Equal("delve", result.Findings[1].MatchedText);
    }

    [Fact]
    public void Lexicon_inflections_match_suffixed_forms_only_when_enabled()
    {
        var text = "Delving into delves, she delved. Delverton stayed put.";

        var plain = CompleteAnalysis.Of(text,
            SingleRuleSet("""{ "type": "lexicon", "entries": ["delve"] }"""));
        Assert.Empty(plain.Findings);   // no exact "delve" in the text

        var inflected = CompleteAnalysis.Of(text,
            SingleRuleSet("""{ "type": "lexicon", "entries": ["delve"], "inflections": true }"""));
        Assert.Equal(["Delving", "delves", "delved"], inflected.Findings.Select(f => f.MatchedText));
    }

    [Fact]
    public void Word_count_ignores_punctuation()
    {
        Assert.Equal(7, Analyzer.CountWords("It's a test — seven words, isn't it?"));
    }

    [Fact]
    public void Findings_are_sorted_by_position()
    {
        var rules = SingleRuleSet("""{ "type": "regex", "patterns": ["beta", "alpha"] }""");
        var result = CompleteAnalysis.Of("alpha then beta", rules);
        Assert.Equal(["alpha", "beta"], result.Findings.Select(f => f.MatchedText));
    }

    [Fact]
    public void Identical_spans_from_multiple_patterns_are_reported_once()
    {
        var rules = SingleRuleSet("""{ "type": "regex", "patterns": ["\\bdelve\\b", "delve"] }""");
        var result = CompleteAnalysis.Of("We delve in.", rules);
        Assert.Single(result.Findings);
    }

    [Fact]
    public void Analysis_is_deterministic()
    {
        var rules = SingleRuleSet("""{ "type": "lexicon", "entries": ["delve", "tapestry"] }""");
        var text = "A tapestry of delves. We delve into the rich tapestry again and again.";
        var first = CompleteAnalysis.Of(text, rules);
        var second = CompleteAnalysis.Of(text, rules);
        Assert.Equal(first.Findings, second.Findings);
        Assert.Equal(first.WordCount, second.WordCount);
    }

    [Fact]
    public void Disabled_rules_are_excluded_by_filter()
    {
        var json = """
        {
          "packId": "test", "packName": "Test", "version": "1.0",
          "rules": [
            { "id": "test.a", "name": "A", "category": "c", "severity": "info",
              "matcher": { "type": "lexicon", "entries": ["alpha"] },
              "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] } },
            { "id": "test.b", "name": "B", "category": "c", "severity": "info",
              "matcher": { "type": "lexicon", "entries": ["beta"] },
              "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] } }
          ]
        }
        """;
        var pack = RulePackLoader.LoadFromJson(json);
        var rules = RuleSet.Create([pack], r => r.Id == "test.a");
        var result = CompleteAnalysis.Of("alpha beta", rules);
        Assert.Single(result.Findings);
        Assert.Equal("test.a", result.Findings[0].RuleId);
    }
}
