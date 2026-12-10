using System.Text;
using Deslopify.Core.Models;

namespace Deslopify.Llm;

/// <summary>
/// Builds the chapter-level discourse review prompt (SPEC §9.5). Unlike the per-finding
/// prompt this is open-ended judgement over the whole chapter, which is why the UI
/// recommends a capable model — but the framing does the work it can: the checklist items
/// arrive verbatim as questions, and the reply contract has no verdict field to fill in.
///
/// The voice constraints in <see cref="SystemPrompt"/> are the feature, not politeness.
/// The whole application surfaces patterns and leaves judgement to the writer; a report that
/// pronounced on provenance would contradict everything else the tool says. The research
/// behind the checklist reports prevalence differences, not signatures — 77% against 52%
/// means most human-written stories make the same choice — so an observation can only ever
/// mean "you made a common choice", never "a machine wrote this".
/// </summary>
public static class DiscoursePromptBuilder
{
    public const string SystemPrompt = """
        You are a developmental editor reading one chapter of a manuscript for its author.
        You are given a checklist of narrative-construction questions. Answer them about this
        chapter, quoting the passages that prompted each answer.

        How to write your observations:
        - Observe and ask. Never deliver verdicts. Write "this chapter closes by naming its
          theme — was that intended?", not "AI-typical theme statement detected".
        - Never state or imply anything about how the text was produced. No probability, no
          "this reads as AI-generated", no scoring of authorship. The patterns in the
          checklist are common in human writing too — most human-written stories exhibit
          several of them. Noticing one means the author made a common choice, nothing more.
        - Every one of these choices can be the right choice. Where a pattern is present and
          defensible for this chapter, say so.
        - Answer each item in its own terms, keeping the question it asks. Do not convert an
          item into a category, a label, or a pass/fail.
        - Quote from the chapter itself, exactly, so the author can find the passage. Do not
          invent or paraphrase quotations. If an item genuinely has nothing to report, omit it
          rather than padding it.

        Reply with a single JSON object and nothing else:

        {
          "observations": [
            {
              "itemId": "<the id given for the checklist item>",
              "observation": "two to four sentences, specific to this chapter",
              "citations": ["exact quotation from the chapter", "..."]
            }
          ]
        }

        Output raw JSON. No markdown fences, no commentary before or after.
        """;

    /// <summary>
    /// Emits every checklist item verbatim, then the whole chapter. Items are pack data
    /// (SPEC §6.3): nothing here knows any item id, so a ninth item is a JSON edit.
    /// </summary>
    public static string BuildUserMessage(
        IReadOnlyList<DiscourseItem> items, string chapterText, string? genreHint = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(chapterText);
        if (items.Count == 0)
            throw new ArgumentException("The discourse checklist is empty.", nameof(items));

        var builder = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(genreHint))
            builder.Append("Genre: ").AppendLine(genreHint.Trim());

        builder.AppendLine($"Checklist ({items.Count} items). Answer each in its own terms:");
        builder.AppendLine();

        foreach (var item in items)
        {
            builder.AppendLine($"- itemId: {item.Id}");
            builder.AppendLine($"  {item.Name}");
            builder.AppendLine($"  {item.Prompt}");
            builder.AppendLine();
        }

        builder.AppendLine("The complete chapter follows.");
        builder.AppendLine("\"\"\"");
        builder.AppendLine(chapterText);
        builder.AppendLine("\"\"\"");

        return builder.ToString();
    }

    public static LlmPrompt Build(
        IReadOnlyList<DiscourseItem> items, string chapterText, string? genreHint = null) =>
        new(SystemPrompt, BuildUserMessage(items, chapterText, genreHint));
}
