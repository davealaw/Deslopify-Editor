namespace Deslopify.Llm.Tests;

public class PromptBuilderTests
{
    private static LlmRequest Request(string? genre = "fiction") => new(
        TestData.SampleRule, TestData.SampleFinding,
        "Her heart hammered as the door creaked open.", genre);

    [Fact]
    public void System_prompt_pins_the_json_contract()
    {
        Assert.Contains("\"verdict\"", PromptBuilder.SystemPrompt);
        Assert.Contains("\"reasoning\"", PromptBuilder.SystemPrompt);
        Assert.Contains("\"rewrites\"", PromptBuilder.SystemPrompt);
        Assert.Contains("false_positive", PromptBuilder.SystemPrompt);
    }

    [Fact]
    public void System_prompt_states_that_presence_is_not_the_fault()
    {
        // The whole philosophy of the tool (SPEC §1) has to reach the model, or it will
        // rubber-stamp every match as a problem.
        Assert.Contains("density and context", PromptBuilder.SystemPrompt);
    }

    [Fact]
    public void User_message_carries_the_full_doc_block()
    {
        var message = PromptBuilder.BuildUserMessage(Request());
        var doc = TestData.SampleRule.Doc;

        Assert.Contains(doc.Summary, message);
        Assert.Contains(doc.Why, message);
        Assert.Contains(doc.WhenItsFine, message);
        Assert.All(doc.Fixes, fix => Assert.Contains(fix, message));
    }

    [Fact]
    public void User_message_carries_the_span_context_and_genre()
    {
        var message = PromptBuilder.BuildUserMessage(Request());
        Assert.Contains("Her heart hammered", message);
        Assert.Contains("the door creaked open", message);
        Assert.Contains("Genre: fiction", message);
        Assert.Contains(TestData.SampleRule.Id, message);
    }

    [Fact]
    public void Genre_is_omitted_when_unspecified()
    {
        var message = PromptBuilder.BuildUserMessage(Request(genre: null));
        Assert.DoesNotContain("Genre:", message);
    }

    [Fact]
    public void Rewrite_budget_is_stated()
    {
        var request = Request() with { MaxRewrites = 2 };
        Assert.Contains("at most 2 rewrites", PromptBuilder.BuildUserMessage(request));
    }

    [Fact]
    public void Detector_note_is_included_when_present()
    {
        Assert.Contains("Detector note: note", PromptBuilder.BuildUserMessage(Request()));
    }
}
