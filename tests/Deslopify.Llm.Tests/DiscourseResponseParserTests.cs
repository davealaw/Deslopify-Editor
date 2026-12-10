using Deslopify.Core.Models;

namespace Deslopify.Llm.Tests;

/// <summary>
/// Parser tolerance for the chapter review, on the same terms as
/// <see cref="LlmResponseParserTests"/>: fixtures in tests/fixtures/llm/ so a new failure
/// shape is data, not code. What is NOT tested here — deliberately — is whether any of these
/// reports is any good; see DiscourseReviewTests for why that gap is left open rather than
/// papered over.
/// </summary>
public class DiscourseResponseParserTests
{
    private static readonly IReadOnlyList<DiscourseItem> Checklist =
    [
        new("disc.theme-overexplained", "Over-explained themes", "Does the chapter state its own meaning?"),
        new("disc.plot-tidiness", "Single-track plot", "Are there subplots?"),
        new("disc.linear-chronology", "Strictly linear chronology", "Any flashback?"),
        new("disc.moral-clarity", "Morally unambiguous protagonist", "Is the protagonist ever wrong?"),
        new("disc.vague-allusion", "Vague allusions", "Does the chapter name real works?"),
        new("disc.reader-address", "No reader address", "Does the narration acknowledge itself?"),
        new("disc.dialogue-as-debate", "Dialogue as debate", "Do characters want something?"),
    ];

    private static DiscourseReport Parse(string fixture) =>
        DiscourseResponseParser.Parse(
            TestData.ReadFixture(fixture), Checklist, "test-provider", "test-model");

    [Fact]
    public void Clean_json_parses_with_citations_and_resolved_names()
    {
        var report = Parse("discourse-clean.txt");

        Assert.Equal(2, report.Observations.Count);
        Assert.Equal("test-provider", report.ProviderName);
        Assert.Equal("test-model", report.Model);

        var theme = report.Observations[0];
        Assert.Equal("disc.theme-overexplained", theme.ItemId);
        Assert.Equal("Over-explained themes", theme.ItemName);   // resolved from the pack
        Assert.True(theme.IsKnownItem);
        Assert.Equal(2, theme.Citations.Count);
        Assert.Contains("only love with nowhere to go", theme.Citations[0]);
    }

    [Fact]
    public void Markdown_fences_and_surrounding_chat_are_stripped()
    {
        var report = Parse("discourse-fenced.txt");

        Assert.Single(report.Observations);
        Assert.Equal("disc.linear-chronology", report.Observations[0].ItemId);
        Assert.Equal(2, report.Observations[0].Citations.Count);
    }

    /// <summary>Small models often answer with one property per checklist item.</summary>
    [Fact]
    public void An_object_keyed_by_item_id_is_read()
    {
        var report = Parse("discourse-keyed-by-item.txt");

        Assert.Equal(2, report.Observations.Count);
        Assert.Equal("disc.moral-clarity", report.Observations[0].ItemId);
        Assert.Contains("never wrong", report.Observations[0].Text);
        Assert.Empty(report.Observations[0].Citations);

        Assert.Equal("disc.vague-allusion", report.Observations[1].ItemId);
        Assert.Equal(2, report.Observations[1].Citations.Count);
    }

    [Fact]
    public void Aliased_container_id_text_and_citation_keys_are_accepted()
    {
        var report = Parse("discourse-aliased-keys.txt");

        Assert.Equal(2, report.Observations.Count);
        Assert.Equal("disc.dialogue-as-debate", report.Observations[0].ItemId);
        Assert.Single(report.Observations[0].Citations);
        Assert.Equal("disc.reader-address", report.Observations[1].ItemId);
        Assert.Empty(report.Observations[1].Citations);
    }

    /// <summary>
    /// An explicit empty list is an answer — "I read it and have nothing to raise" — and is
    /// not the silent-empty-result failure mode. The distinction matters: silence about a
    /// failure would be indistinguishable from a clean chapter.
    /// </summary>
    [Fact]
    public void An_explicitly_empty_observation_list_is_a_valid_report()
    {
        var report = Parse("discourse-empty.txt");

        Assert.Empty(report.Observations);
        Assert.Contains("observations", report.RawResponse, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_item_id_is_shown_rather_than_dropped()
    {
        var report = Parse("discourse-unknown-item.txt");

        var observation = Assert.Single(report.Observations);
        Assert.Equal("disc.pacing", observation.ItemId);
        Assert.False(observation.IsKnownItem);
        Assert.Equal("disc.pacing", observation.ItemName);   // falls back to the raw id
        Assert.Contains("middle third", observation.Text);
    }

    [Fact]
    public void Elements_that_yield_no_text_are_a_failure_not_a_silence()
    {
        var ex = Assert.Throws<LlmResponseFormatException>(() => Parse("discourse-unreadable-elements.txt"));

        Assert.Contains("could not be read", ex.Message);
        Assert.Contains("note_to_self", ex.RawResponse);
    }

    [Fact]
    public void Prose_with_no_json_raises_and_carries_the_raw_text()
    {
        var ex = Assert.Throws<LlmResponseFormatException>(() => Parse("discourse-no-json.txt"));

        Assert.Contains("No JSON object", ex.Message);
        Assert.Contains("read the chapter carefully", ex.RawResponse);
    }

    [Fact]
    public void Truncated_output_raises_and_carries_the_raw_text()
    {
        var ex = Assert.Throws<LlmResponseFormatException>(() => Parse("discourse-truncated.txt"));

        Assert.Contains("disc.theme-overexplained", ex.RawResponse);
    }

    [Fact]
    public void An_empty_response_raises()
    {
        var ex = Assert.Throws<LlmResponseFormatException>(() =>
            DiscourseResponseParser.Parse("   ", Checklist, "p", "m"));

        Assert.Contains("empty response", ex.Message);
    }
}
