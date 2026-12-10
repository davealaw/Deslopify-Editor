using Deslopify.Core.Models;

namespace Deslopify.Core.Packs;

/// <summary>
/// Gathers the §6.3 checklist across the loaded packs. Packs that ship no discourse section
/// simply contribute nothing — the checklist is optional pack data, not a required section
/// (general.json has none), so an empty result is a normal state and never an error.
/// </summary>
public static class DiscourseChecklist
{
    /// <summary>
    /// Items in pack order, first definition of an id winning. Adding an item is a pack edit:
    /// nothing here knows any item id.
    /// </summary>
    public static IReadOnlyList<DiscourseItem> From(IEnumerable<RulePack> packs)
    {
        ArgumentNullException.ThrowIfNull(packs);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<DiscourseItem>();

        foreach (var item in packs.SelectMany(p => p.Discourse))
        {
            if (seen.Add(item.Id))
                items.Add(item);
        }

        return items;
    }
}
