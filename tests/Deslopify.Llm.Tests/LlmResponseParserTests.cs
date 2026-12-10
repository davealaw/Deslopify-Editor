namespace Deslopify.Llm.Tests;

/// <summary>
/// Parser tolerance against what small local models actually emit. Fixtures live in
/// tests/fixtures/llm/ so new failure shapes can be added without touching code.
/// </summary>
public class LlmResponseParserTests
{
    private static LlmResult Parse(string fixture) =>
        LlmResponseParser.Parse(TestData.ReadFixture(fixture), "test-provider", "test-model");

    [Fact]
    public void Clean_json_parses()
    {
        var result = Parse("clean.txt");
        Assert.Equal(Verdict.Problem, result.Verdict);
        Assert.Contains("stock physiological", result.Reasoning);
        Assert.Equal(2, result.Rewrites.Count);
        Assert.Equal("test-provider", result.ProviderName);
        Assert.Equal("test-model", result.Model);
    }

    [Fact]
    public void Markdown_fences_are_stripped()
    {
        var result = Parse("fenced.txt");
        Assert.Equal(Verdict.Borderline, result.Verdict);
        Assert.Single(result.Rewrites);
    }

    [Fact]
    public void Prose_before_and_after_the_json_is_skipped()
    {
        var result = Parse("prose-preamble.txt");
        Assert.Equal(Verdict.FalsePositive, result.Verdict);
        Assert.Empty(result.Rewrites);
        Assert.Contains("Austen", result.Reasoning);
    }

    [Fact]
    public void Trailing_commas_are_tolerated()
    {
        var result = Parse("trailing-comma.txt");
        Assert.Equal(Verdict.Problem, result.Verdict);
        Assert.Single(result.Rewrites);
    }

    [Fact]
    public void A_single_element_array_wrapper_is_unwrapped()
    {
        var result = Parse("array-wrapper.txt");
        Assert.Equal(Verdict.Problem, result.Verdict);
        Assert.Single(result.Rewrites);
    }

    [Fact]
    public void Rewrites_given_as_objects_are_read()
    {
        var result = Parse("rewrites-as-objects.txt");
        Assert.Equal(Verdict.Problem, result.Verdict);   // "PROBLEM" — casing tolerated
        Assert.Equal(["Relief, then.", "She let herself believe it."], result.Rewrites);
    }

    [Fact]
    public void Verdict_alone_is_enough()
    {
        var result = Parse("verdict-only.txt");
        Assert.Equal(Verdict.FalsePositive, result.Verdict);   // "false positive" with a space
        Assert.Empty(result.Rewrites);
        Assert.Equal(string.Empty, result.Reasoning);
    }

    [Fact]
    public void Braces_inside_strings_do_not_truncate_the_scan()
    {
        var result = Parse("braces-in-strings.txt");
        Assert.Contains("{like this}", result.Reasoning);
        Assert.Single(result.Rewrites);
    }

    [Theory]
    [InlineData("truncated.txt")]
    [InlineData("single-quoted.txt")]
    [InlineData("no-json.txt")]
    public void Unreadable_responses_raise_a_format_error_carrying_the_raw_text(string fixture)
    {
        var raw = TestData.ReadFixture(fixture);
        var ex = Assert.Throws<LlmResponseFormatException>(
            () => LlmResponseParser.Parse(raw, "p", "m"));

        Assert.Equal(raw, ex.RawResponse);
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void Empty_responses_raise_a_format_error(string raw) =>
        Assert.Throws<LlmResponseFormatException>(() => LlmResponseParser.Parse(raw, "p", "m"));

    [Fact]
    public void An_object_with_none_of_the_expected_fields_is_an_error()
    {
        // Silently returning an empty result would look like a confident "nothing to say".
        Assert.Throws<LlmResponseFormatException>(
            () => LlmResponseParser.Parse("""{"unrelated": 1}""", "p", "m"));
    }

    [Fact]
    public void Unrecognized_verdict_wording_is_Unknown_not_an_error()
    {
        var result = LlmResponseParser.Parse(
            """{"verdict":"somewhat sloppy","reasoning":"hedged"}""", "p", "m");
        Assert.Equal(Verdict.Unknown, result.Verdict);
        Assert.Equal("hedged", result.Reasoning);
    }

    [Fact]
    public void Raw_response_is_always_preserved_for_display()
    {
        var raw = TestData.ReadFixture("fenced.txt");
        var result = LlmResponseParser.Parse(raw, "p", "m");
        Assert.Equal(raw, result.RawResponse);
    }
}
