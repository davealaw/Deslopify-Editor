namespace Deslopify.Core.Models;

/// <summary>
/// One entry of the chapter-level review checklist (SPEC §6.3), consumed by the LLM
/// discourse review (§9.5) and by nothing else — the deterministic engine never sees these.
///
/// <see cref="Prompt"/> is the item as the writer will effectively be asked it: already
/// phrased as a question with a request for citations. Nothing downstream may paraphrase it
/// into a classification; that phrasing is the feature's stance, not decoration.
/// </summary>
public sealed record DiscourseItem(
    string Id,
    string Name,
    string Prompt,
    string? Source = null);
