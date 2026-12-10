using System.Text.Json;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;
using Deslopify.Core.Tests.Fixtures;

namespace Deslopify.Core.Tests.Packs;

/// <summary>
/// The §6.3 checklist is pack data, exactly like rules: adding a ninth item must be a JSON
/// edit and nothing else. These tests hold that line and the "packs without the section are
/// normal" case — general.json has none, and never will.
/// </summary>
public class DiscourseChecklistTests
{
    [Fact]
    public void Fiction_ships_the_eight_items_and_general_ships_none()
    {
        var fiction = RulePackLoader.LoadEmbedded("fiction");
        var general = RulePackLoader.LoadEmbedded("general");

        Assert.Equal(8, fiction.Discourse.Count);
        Assert.Empty(general.Discourse);   // empty, not null: absence is a valid pack shape
    }

    [Fact]
    public void Every_item_carries_an_id_a_name_and_a_prompt()
    {
        var items = DiscourseChecklist.From([RulePackLoader.LoadEmbedded("fiction")]);

        Assert.All(items, item =>
        {
            Assert.StartsWith("disc.", item.Id, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(item.Name));
            Assert.False(string.IsNullOrWhiteSpace(item.Prompt));
        });
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// The items are asked of the model verbatim, so the phrasing IS the feature: each asks
    /// something or asks for a passage, rather than naming a category to detect. An edit that
    /// turned an item into a classification would change what the report is, so it is
    /// asserted against the shipped data rather than left to review.
    ///
    /// Seven items ask a question; `disc.density-relevance-tone` instead says "Rate the
    /// chapter on… cite the weakest passage for each", so the assertion is the union. That
    /// item is the one piece of shipped phrasing that leans toward a verdict, and it is left
    /// as it stands — SPEC §6.3 data is not rewritten from here.
    /// </summary>
    [Fact]
    public void Items_ask_something_and_ask_for_passages()
    {
        var items = DiscourseChecklist.From([RulePackLoader.LoadEmbedded("fiction")]);

        Assert.All(items, item => Assert.True(
            item.Prompt.Contains('?')
            || item.Prompt.Contains("cite", StringComparison.OrdinalIgnoreCase)
            || item.Prompt.Contains("note", StringComparison.OrdinalIgnoreCase),
            $"{item.Id} neither asks a question nor asks for a passage: {item.Prompt}"));

        Assert.Equal(7, items.Count(i => i.Prompt.Contains('?')));
    }

    [Fact]
    public void The_shaib_dimensions_are_covered()
    {
        var items = DiscourseChecklist.From([RulePackLoader.LoadEmbedded("fiction")]);
        var prompts = string.Join(' ', items.Select(i => i.Prompt)).ToLowerInvariant();

        // SPEC §9.5: the checklist plus density, relevance and tone — the dimensions span
        // matching cannot reach, and the reason this feature exists alongside the SDI.
        Assert.Contains("density", prompts);
        Assert.Contains("relevance", prompts);
        Assert.Contains("tonal", prompts);
    }

    [Fact]
    public void Packs_without_a_discourse_section_contribute_nothing()
    {
        var packs = new[]
        {
            RulePackLoader.LoadEmbedded("general"),
            RulePackLoader.LoadEmbedded("fiction"),
        };

        var items = DiscourseChecklist.From(packs);

        Assert.Equal(8, items.Count);
        Assert.Empty(DiscourseChecklist.From([RulePackLoader.LoadEmbedded("general")]));
    }

    /// <summary>
    /// The point of the whole design: a ninth item ships by editing a pack. If this ever
    /// needs a code change to pass, the feature has stopped being data-driven.
    /// </summary>
    [Fact]
    public void A_ninth_item_loads_with_no_code_change()
    {
        var json = File.ReadAllText(RepoPaths.FictionPackPath);
        using var document = JsonDocument.Parse(json);

        var root = document.RootElement.Clone();
        var edited = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(root)!;
        var items = JsonSerializer.Deserialize<List<DiscourseItem>>(
            edited["discourse"], RulePackJson.Options)!;

        items.Add(new DiscourseItem(
            "disc.invented-item",
            "An item added after the code was written",
            "Does anything in this chapter answer a question nobody has asked yet?",
            "Test."));

        edited["discourse"] = JsonSerializer.SerializeToElement(items, RulePackJson.Options);
        var pack = RulePackLoader.LoadFromJson(
            JsonSerializer.Serialize(edited, RulePackJson.Options), "<ninth-item>");

        Assert.Equal(9, pack.Discourse.Count);
        Assert.Contains(pack.Discourse, i => i.Id == "disc.invented-item");
    }

    [Theory]
    // id / name / prompt are all required; the schema is what enforces it, not C#.
    [InlineData("""{"name":"No id","prompt":"Is this rejected?"}""")]
    [InlineData("""{"id":"disc.no-prompt","name":"No prompt"}""")]
    [InlineData("""{"id":"disc.no-name","prompt":"Is this rejected?"}""")]
    [InlineData("""{"id":"notdisc.wrong-prefix","name":"Wrong","prompt":"Is this rejected?"}""")]
    [InlineData("""{"id":"disc.extra","name":"Extra","prompt":"Is this?","weight":3}""")]
    public void Malformed_items_are_rejected_by_the_schema(string itemJson)
    {
        var pack = $$"""
            {
              "packId": "test", "packName": "Test", "version": "1.0",
              "discourse": [ {{itemJson}} ],
              "rules": [ {{MinimalRuleJson}} ]
            }
            """;

        Assert.Throws<PackValidationException>(() => RulePackLoader.LoadFromJson(pack, "<malformed>"));
    }

    private const string MinimalRuleJson = """
        {
          "id": "test.rule", "name": "A rule", "category": "Test", "severity": "minor",
          "matcher": { "type": "regex", "patterns": ["\\bslop\\b"] },
          "doc": {
            "summary": "s", "why": "w", "whenItsFine": "f",
            "fixes": ["fix"], "examples": [{ "before": "b", "after": "a" }]
          }
        }
        """;
}
