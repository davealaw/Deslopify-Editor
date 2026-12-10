using Deslopify.Core.Models;

namespace Deslopify.App.ViewModels;

/// <summary>
/// A named set of enabled rules (SPEC §8.4) — the "sweep a chapter one concern at a time"
/// workflow. Applying one is a display-side operation: it re-filters the findings already
/// in hand and rescores, and never re-runs analysis.
///
/// Built-ins and user presets resolve differently on purpose. A built-in names CATEGORIES
/// and resolves them against the loaded packs every time, so a rule added to a pack later
/// joins the right pass by itself — rules are data, and a preset that enumerated ids would
/// silently omit every rule added after it was written. A user preset is a snapshot of a
/// filter state the writer built by hand, so it stores exactly the ids they had enabled;
/// a narrow pass must not quietly absorb rules they never chose.
/// </summary>
public sealed class FilterPreset
{
    private readonly IReadOnlyList<string>? _categories;
    private readonly IReadOnlyList<string>? _ruleIds;

    private FilterPreset(string name, IReadOnlyList<string>? categories, IReadOnlyList<string>? ruleIds)
    {
        Name = name;
        _categories = categories;
        _ruleIds = ruleIds;
    }

    public string Name { get; }

    public bool IsBuiltIn => _categories is not null;

    /// <summary>Categories a built-in covers; empty for "Everything" and for user presets.</summary>
    public IReadOnlyList<string> Categories => _categories ?? [];

    /// <summary>The ids a user preset pins; empty for built-ins, which resolve by category.</summary>
    public IReadOnlyList<string> RuleIds => _ruleIds ?? [];

    /// <summary>A built-in covering every category — the reset.</summary>
    public static FilterPreset Everything { get; } = new("Everything", [], null);

    /// <summary>Named by category, resolved against the packs at apply time.</summary>
    public static FilterPreset BuiltIn(string name, params string[] categories) =>
        new(name, categories, null);

    /// <summary>Named by rule id — a snapshot of what the user had switched on.</summary>
    public static FilterPreset User(string name, IEnumerable<string> ruleIds) =>
        new(name, null, ruleIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());

    /// <summary>
    /// The five shipped passes. "Everything" is the reset; the rest group categories into
    /// editing passes rather than one preset per category, because the categories are very
    /// unbalanced (rhetoric has 14 rules, dialogue has 2) and a 2-rule pass looks broken.
    /// Dialogue therefore lives inside Craft pass rather than standing alone.
    /// </summary>
    public static IReadOnlyList<FilterPreset> BuiltIns { get; } =
    [
        Everything,
        BuiltIn("Provenance tells", "chatbot-residue", "typography"),
        BuiltIn("Line edit", "language", "rhetoric"),
        BuiltIn("Craft pass", "narration", "description", "dialogue", "rhythm"),
        BuiltIn("Rhythm pass", "rhythm"),
    ];

    /// <summary>
    /// The rules this preset turns on, against the rules actually loaded. "Everything" and
    /// built-ins answer from the live catalogue; a user preset answers from its stored ids,
    /// intersected with what exists so a deleted rule cannot resurrect a stale id.
    /// </summary>
    public HashSet<string> Resolve(IEnumerable<Rule> allRules)
    {
        var rules = allRules as IReadOnlyCollection<Rule> ?? allRules.ToArray();

        if (_categories is { } categories)
        {
            if (categories.Count == 0)
                return rules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

            var wanted = categories.ToHashSet(StringComparer.Ordinal);
            return rules.Where(r => wanted.Contains(r.Category))
                        .Select(r => r.Id)
                        .ToHashSet(StringComparer.Ordinal);
        }

        var known = rules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        return RuleIds.Where(known.Contains).ToHashSet(StringComparer.Ordinal);
    }

    public override string ToString() => Name;
}
