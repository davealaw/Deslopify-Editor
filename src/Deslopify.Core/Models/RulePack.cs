namespace Deslopify.Core.Models;

public sealed record RulePack(
    string PackId,
    string PackName,
    string Version,
    IReadOnlyList<string> AppliesTo,
    IReadOnlyList<Rule> Rules)
{
    /// <summary>
    /// The §6.3 discourse checklist, if this pack ships one. An init property rather than a
    /// positional parameter so packs without the section (general.json) deserialize to an
    /// empty list instead of null, and so no existing construction site has to change.
    /// </summary>
    public IReadOnlyList<DiscourseItem> Discourse { get; init; } = [];
}
