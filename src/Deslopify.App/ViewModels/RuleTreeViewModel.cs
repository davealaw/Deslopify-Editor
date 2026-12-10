using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Deslopify.Core.Models;

namespace Deslopify.App.ViewModels;

/// <summary>
/// Tri-level rule enablement: pack → category → rule (SPEC §8.4). Filtering is a display
/// concern — toggling never re-runs analysis, it only changes which findings are shown and
/// which rules the score counts.
/// </summary>
public sealed class RuleTreeViewModel
{
    public RuleTreeViewModel(IEnumerable<RulePack> packs)
    {
        foreach (var pack in packs)
        {
            var packNode = new RuleGroupViewModel(pack.PackName, this);
            foreach (var categoryGroup in pack.Rules.GroupBy(r => r.Category).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var categoryNode = new RuleGroupViewModel(categoryGroup.Key, this);
                foreach (var rule in categoryGroup.OrderBy(r => r.Name, StringComparer.Ordinal))
                    categoryNode.Rules.Add(new RuleNodeViewModel(rule, this));
                packNode.Children.Add(categoryNode);
            }
            Packs.Add(packNode);
        }
    }

    public ObservableCollection<RuleGroupViewModel> Packs { get; } = [];

    /// <summary>Raised whenever enablement changes so the view can re-filter and rescore.</summary>
    public event EventHandler? SelectionChanged;

    public IEnumerable<RuleNodeViewModel> AllRuleNodes =>
        Packs.SelectMany(p => p.Children).SelectMany(c => c.Rules);

    public IReadOnlyList<Rule> EnabledRules =>
        AllRuleNodes.Where(n => n.IsEnabled).Select(n => n.Rule).ToArray();

    public bool IsEnabled(string ruleId) =>
        AllRuleNodes.FirstOrDefault(n => n.Rule.Id == ruleId)?.IsEnabled ?? false;

    /// <summary>
    /// Every category node of that name, across packs. A category is not unique to one pack —
    /// nothing stops a future fiction rule sharing a category with a general one — so the
    /// legend has to move all of them or it would half-toggle a category.
    /// </summary>
    public IEnumerable<RuleGroupViewModel> CategoryNodes(string category) =>
        Packs.SelectMany(p => p.Children)
             .Where(c => string.Equals(c.Name, category, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True/false when the whole category is on/off, null when it is part-way — the same
    /// tri-state the tree's own checkbox shows, because it is read from those checkboxes.
    /// </summary>
    public bool? CategoryState(string category)
    {
        // Read from the RULES, not from the category checkbox. The checkbox is a derived
        // display value that only refreshes when something asks it to, so trusting it made
        // the legend disagree with the tree the moment a single rule was toggled by hand.
        var states = CategoryNodes(category).SelectMany(c => c.Rules).Select(r => r.IsEnabled).ToList();
        if (states.Count == 0)
            return null;
        return states.All(s => s) ? true : states.All(s => !s) ? false : null;
    }

    /// <summary>
    /// Re-derives every group checkbox from its rules. Called before the legend is rebuilt so
    /// the tri-states the user sees in Settings and the ones the legend reports come from the
    /// same pass — toggling one rule used to leave its category checkbox reading "all on".
    /// </summary>
    public void RefreshGroupStates()
    {
        foreach (var pack in Packs)
            pack.RefreshFromDescendants();
    }

    /// <summary>
    /// The legend's write path (SPEC §8.6). It drives the SAME node state the tree and the
    /// presets drive — there is deliberately no second enablement store to fall out of sync
    /// with — and fires the tree once for the whole category.
    /// </summary>
    public void SetCategoryEnabled(string category, bool enabled)
    {
        var nodes = CategoryNodes(category).ToList();
        if (nodes.Count == 0)
            return;

        foreach (var rule in nodes.SelectMany(n => n.Rules))
            rule.SetEnabled(enabled, notify: false);
        foreach (var pack in Packs)
            pack.RefreshFromDescendants();

        NotifyChanged();
    }

    internal void NotifyChanged() => SelectionChanged?.Invoke(this, EventArgs.Empty);
}

public sealed partial class RuleGroupViewModel(string name, RuleTreeViewModel tree) : ObservableObject
{
    private bool _updatingFromChildren;

    public string Name { get; } = name;

    public ObservableCollection<RuleGroupViewModel> Children { get; } = [];

    public ObservableCollection<RuleNodeViewModel> Rules { get; } = [];

    /// <summary>Null when this group is partially enabled — the checkbox shows indeterminate.</summary>
    [ObservableProperty]
    private bool? _isEnabled = true;

    partial void OnIsEnabledChanged(bool? value)
    {
        if (_updatingFromChildren || value is not { } enabled)
            return;

        foreach (var child in Children)
            child.IsEnabled = enabled;
        foreach (var rule in Rules)
            rule.SetEnabled(enabled, notify: false);

        tree.NotifyChanged();
    }

    internal void RefreshFromDescendants()
    {
        foreach (var child in Children)
            child.RefreshFromDescendants();

        var states = Children.Select(c => c.IsEnabled)
            .Concat(Rules.Select(r => (bool?)r.IsEnabled))
            .ToList();

        _updatingFromChildren = true;
        IsEnabled = states.Count == 0 || states.All(s => s == true) ? true
            : states.All(s => s == false) ? false
            : null;
        _updatingFromChildren = false;
    }
}

public sealed class RuleNodeViewModel(Rule rule, RuleTreeViewModel tree) : ObservableObject
{
    private bool _isEnabled = true;
    private bool _suppressTreeNotification;

    public Rule Rule { get; } = rule;

    public string Name => Rule.Name;

    public string Summary => Rule.Doc.Summary;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value) && !_suppressTreeNotification)
                tree.NotifyChanged();
        }
    }

    /// <summary>
    /// Used when a parent group toggles its children: the checkbox still updates, but the
    /// tree fires one re-filter for the whole group rather than one per rule.
    /// </summary>
    internal void SetEnabled(bool value, bool notify)
    {
        _suppressTreeNotification = !notify;
        IsEnabled = value;
        _suppressTreeNotification = false;
    }
}
