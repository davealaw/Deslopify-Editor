using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Deslopify.Core.Models;

namespace Deslopify.App.ViewModels;

/// <summary>
/// The Rule tab (SPEC §8.3): a rule's shipped documentation plus the specific instance
/// selected in the editor. Works fully offline — no LLM involvement anywhere.
/// </summary>
public sealed partial class InspectorViewModel : ObservableObject
{
    [ObservableProperty]
    private string _ruleName = "No finding selected";

    [ObservableProperty]
    private string _ruleMeta = string.Empty;

    [ObservableProperty]
    private string _ruleId = string.Empty;

    [ObservableProperty]
    private string _category = string.Empty;

    /// <summary>How many shown findings share this rule, as a sentence.</summary>
    [ObservableProperty]
    private string _occurrences = string.Empty;

    [ObservableProperty]
    private string _summary = "Click a highlight in the editor to see why it was flagged.";

    [ObservableProperty]
    private string _why = string.Empty;

    [ObservableProperty]
    private string _whenItsFine = string.Empty;

    [ObservableProperty]
    private string _matchedText = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private bool _isSuppressed;

    public ObservableCollection<string> Fixes { get; } = [];

    public ObservableCollection<RuleExample> Examples { get; } = [];

    public void Show(Finding finding, Rule rule)
    {
        RuleName = rule.Name;
        RuleId = rule.Id;
        Category = rule.Category;
        RuleMeta = $"{CategoryLegendItemViewModel.Display(rule.Category)} · {rule.Severity.ToString().ToLowerInvariant()}";
        Summary = rule.Doc.Summary;
        Why = rule.Doc.Why;
        WhenItsFine = rule.Doc.WhenItsFine;
        MatchedText = finding.MatchedText;
        Note = finding.Note ?? string.Empty;
        IsSuppressed = finding.Suppressed;
        HasSelection = true;

        Fixes.Clear();
        foreach (var fix in rule.Doc.Fixes)
            Fixes.Add(fix);

        Examples.Clear();
        foreach (var example in rule.Doc.Examples)
            Examples.Add(example);
    }

    public void SetOccurrences(int count) => Occurrences = count switch
    {
        <= 0 => string.Empty,
        1 => "The only one from this rule in this document",
        _ => $"One of {count} from this rule in this document",
    };

    public void Clear()
    {
        RuleName = "No finding selected";
        RuleMeta = string.Empty;
        RuleId = string.Empty;
        Category = string.Empty;
        Occurrences = string.Empty;
        Summary = "Click a highlight in the editor to see why it was flagged.";
        Why = string.Empty;
        WhenItsFine = string.Empty;
        MatchedText = string.Empty;
        Note = string.Empty;
        IsSuppressed = false;
        HasSelection = false;
        Fixes.Clear();
        Examples.Clear();
    }
}
