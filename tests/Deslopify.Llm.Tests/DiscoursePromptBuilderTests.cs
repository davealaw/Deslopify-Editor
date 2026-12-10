using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.Llm.Tests;

/// <summary>
/// What actually goes to the model for a chapter review (SPEC §9.5). Two things are checked
/// hardest: that every checklist item survives into the prompt verbatim — a silently dropped
/// item would produce a report that looks complete and is not — and that the framing forbids
/// verdicts and provenance claims, which is the report's whole stance.
/// </summary>
public class DiscoursePromptBuilderTests
{
    private static IReadOnlyList<DiscourseItem> ShippedChecklist() =>
        DiscourseChecklist.From([RulePackLoader.LoadEmbedded("fiction")]);

    private const string Chapter = """
        Marta counted the coats by the door and found one too many.

        "You kept it," her brother said.

        She had. She had kept all of them, and the keeping was the only argument she had left.
        """;

    [Fact]
    public void Every_checklist_item_reaches_the_prompt_verbatim()
    {
        var items = ShippedChecklist();
        var message = DiscoursePromptBuilder.BuildUserMessage(items, Chapter);

        Assert.All(items, item =>
        {
            Assert.Contains(item.Id, message, StringComparison.Ordinal);
            Assert.Contains(item.Name, message, StringComparison.Ordinal);
            // Verbatim: the prompt must not paraphrase a question into a category.
            Assert.Contains(item.Prompt, message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_whole_chapter_is_sent_not_a_window()
    {
        var message = DiscoursePromptBuilder.BuildUserMessage(ShippedChecklist(), Chapter);

        Assert.Contains(Chapter, message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ninth_item_added_to_the_pack_reaches_the_prompt()
    {
        var items = ShippedChecklist().Append(
            new DiscourseItem("disc.ninth", "A ninth item", "Does anything here answer this?")).ToList();

        var message = DiscoursePromptBuilder.BuildUserMessage(items, Chapter);

        Assert.Contains("disc.ninth", message, StringComparison.Ordinal);
        Assert.Contains("Does anything here answer this?", message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_genre_hint_is_included_when_set_and_omitted_when_not()
    {
        Assert.Contains("Genre: fiction",
            DiscoursePromptBuilder.BuildUserMessage(ShippedChecklist(), Chapter, "fiction"));
        Assert.DoesNotContain("Genre:",
            DiscoursePromptBuilder.BuildUserMessage(ShippedChecklist(), Chapter, "   "));
    }

    [Fact]
    public void An_empty_checklist_is_refused_rather_than_sent()
    {
        Assert.Throws<ArgumentException>(() => DiscoursePromptBuilder.BuildUserMessage([], Chapter));
    }

    /// <summary>
    /// The voice constraints are the design (SPEC §9.5). The underlying research reports
    /// prevalence differences, not signatures — 77% of AI stories state the lesson against
    /// 52% of human ones, so most human-written stories do it too. A report that pronounced
    /// on provenance would be claiming something the evidence cannot support, in an app whose
    /// every rule ships a "when it's fine".
    /// </summary>
    [Fact]
    public void The_system_prompt_forbids_verdicts_and_provenance_claims()
    {
        var system = DiscoursePromptBuilder.SystemPrompt.ToLowerInvariant();

        Assert.Contains("never deliver verdicts", system);
        Assert.Contains("never state or imply anything about how the text was produced", system);
        Assert.Contains("no probability", system);
        Assert.Contains("common in human writing", system);
        Assert.Contains("can be the right choice", system);
        Assert.Contains("keeping the question it asks", system);
    }

    [Fact]
    public void The_reply_contract_has_no_verdict_or_score_field()
    {
        var system = DiscoursePromptBuilder.SystemPrompt.ToLowerInvariant();

        Assert.DoesNotContain("\"verdict\"", system);
        Assert.DoesNotContain("\"score\"", system);
        Assert.DoesNotContain("\"rating\"", system);
        Assert.DoesNotContain("\"confidence\"", system);
    }

    [Fact]
    public void Build_pairs_the_system_prompt_with_the_user_message()
    {
        var prompt = DiscoursePromptBuilder.Build(ShippedChecklist(), Chapter, "fiction");

        Assert.Equal(DiscoursePromptBuilder.SystemPrompt, prompt.System);
        Assert.Contains(Chapter, prompt.User, StringComparison.Ordinal);
    }
}
