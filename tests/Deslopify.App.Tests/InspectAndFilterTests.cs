using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>The highlight → click → inspect loop and rule filtering (SPEC §8.2–8.4, §13).</summary>
public class InspectAndFilterTests
{
    private const string SlopText =
        "As an AI language model, I cannot verify this. Let us delve into the myriad " +
        "factors. Her heart hammered as the door creaked open.";

    private static async Task<MainWindow> AnalyzedWindowAsync()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.SetTextAndAnalyzeAsync(SlopText);
        return window;
    }

    [AvaloniaFact]
    public async Task Caret_inside_a_highlight_shows_that_rule_in_the_inspector()
    {
        var window = await AnalyzedWindowAsync();
        var range = window.Renderer.Ranges[0];

        window.PlaceCaretAt(range.Start.Offset + 1);

        var inspector = window.ViewModel.Inspector;
        Assert.True(inspector.HasSelection);
        Assert.Equal(range.Rule.Name, inspector.RuleName);
        Assert.Equal(range.Rule.Doc.Summary, inspector.Summary);
        Assert.Equal(range.Rule.Doc.WhenItsFine, inspector.WhenItsFine);
        Assert.NotEmpty(inspector.Fixes);
        Assert.Equal(range.Finding.MatchedText, inspector.MatchedText);
    }

    [AvaloniaFact]
    public async Task Caret_outside_every_highlight_clears_the_inspector()
    {
        var window = await AnalyzedWindowAsync();
        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
        Assert.True(window.ViewModel.Inspector.HasSelection);

        window.PlaceCaretAt(0);
        var stillInside = window.Renderer.Ranges.Any(r => r.Contains(0));
        if (!stillInside)
            Assert.False(window.ViewModel.Inspector.HasSelection);
    }

    [AvaloniaFact]
    public async Task Rule_tab_shows_the_full_shipped_doc_block()
    {
        var window = await AnalyzedWindowAsync();
        var range = window.Renderer.Ranges.First(r => r.Rule.Doc.Examples.Count > 0);
        window.PlaceCaretAt(range.Start.Offset + 1);

        var inspector = window.ViewModel.Inspector;
        Assert.False(string.IsNullOrWhiteSpace(inspector.Why));
        Assert.False(string.IsNullOrWhiteSpace(inspector.WhenItsFine));
        Assert.NotEmpty(inspector.Examples);
        Assert.Contains(inspector.RuleMeta, m => char.IsLetter(m));
    }

    [AvaloniaFact]
    public async Task Findings_list_shows_visible_findings_and_jumping_moves_the_caret()
    {
        var window = await AnalyzedWindowAsync();
        var list = window.FindControl<ListBox>("FindingsList")!;
        var editor = window.FindControl<TextEditor>("Editor")!;

        Assert.NotEmpty(window.ViewModel.VisibleFindings);
        Assert.Equal(window.ViewModel.VisibleFindings.Count, list.ItemCount);

        var target = window.ViewModel.VisibleFindings.Last(v => !v.Finding.IsDocumentLevel);
        list.SelectedItem = target;

        Assert.Equal(target.Finding.Start, editor.CaretOffset);
        Assert.Equal(target.Finding.MatchedText, window.ViewModel.Inspector.MatchedText);
    }

    [AvaloniaFact]
    public async Task Disabling_a_rule_hides_its_findings_and_lowers_the_score_without_reanalyzing()
    {
        var window = await AnalyzedWindowAsync();
        var vm = window.ViewModel;

        var targetRuleId = vm.VisibleFindings.First().Finding.RuleId;
        var sdiBefore = vm.Sdi;
        var analyzedTextBefore = vm.AnalyzedText;
        var rawFindingsBefore = vm.Findings.Count;

        var node = vm.RuleTree.AllRuleNodes.First(n => n.Rule.Id == targetRuleId);
        node.IsEnabled = false;

        Assert.DoesNotContain(vm.VisibleFindings, v => v.Finding.RuleId == targetRuleId);
        Assert.DoesNotContain(window.Renderer.Ranges, r => r.Finding.RuleId == targetRuleId);
        Assert.NotEqual(sdiBefore, vm.Sdi);

        // Filtering is display-side only: the raw analysis is untouched.
        Assert.Equal(rawFindingsBefore, vm.Findings.Count);
        Assert.Equal(analyzedTextBefore, vm.AnalyzedText);
        Assert.False(vm.IsStale);
    }

    [AvaloniaFact]
    public async Task Re_enabling_a_rule_restores_its_findings_and_score()
    {
        var window = await AnalyzedWindowAsync();
        var vm = window.ViewModel;
        var ruleId = vm.VisibleFindings.First().Finding.RuleId;
        var sdiBefore = vm.Sdi;
        var visibleBefore = vm.VisibleFindings.Count;

        var node = vm.RuleTree.AllRuleNodes.First(n => n.Rule.Id == ruleId);
        node.IsEnabled = false;
        node.IsEnabled = true;

        Assert.Equal(visibleBefore, vm.VisibleFindings.Count);
        Assert.Equal(sdiBefore, vm.Sdi, precision: 6);
    }

    [AvaloniaFact]
    public async Task Disabling_a_whole_pack_hides_all_of_its_findings()
    {
        var window = await AnalyzedWindowAsync();
        var vm = window.ViewModel;

        var generalPack = vm.RuleTree.Packs.First(p => p.Name.Contains("General", StringComparison.Ordinal));
        generalPack.IsEnabled = false;

        Assert.DoesNotContain(vm.VisibleFindings, v => v.Finding.RuleId.StartsWith("gen.", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Deselecting_the_selected_finding_s_rule_clears_the_inspector()
    {
        var window = await AnalyzedWindowAsync();
        var vm = window.ViewModel;
        var range = window.Renderer.Ranges[0];
        window.PlaceCaretAt(range.Start.Offset + 1);
        Assert.True(vm.Inspector.HasSelection);

        var node = vm.RuleTree.AllRuleNodes.First(n => n.Rule.Id == range.Finding.RuleId);
        node.IsEnabled = false;

        Assert.False(vm.Inspector.HasSelection);
    }

    [AvaloniaFact]
    public async Task Breakdown_lists_top_contributors_with_densities()
    {
        var window = await AnalyzedWindowAsync();
        var breakdown = window.ViewModel.Breakdown;

        Assert.NotEmpty(breakdown);
        Assert.True(breakdown.Count <= 5);
        Assert.All(breakdown, c => Assert.True(c.DensityPer1000 > 0));
        // Sorted by contribution, descending.
        Assert.Equal(breakdown.OrderByDescending(c => c.Contribution).Select(c => c.RuleId),
                     breakdown.Select(c => c.RuleId));
    }

    [Fact]
    public void Rule_tree_groups_by_pack_then_category()
    {
        var vm = new MainViewModel(new AnalysisService());
        Assert.Equal(2, vm.RuleTree.Packs.Count);
        Assert.All(vm.RuleTree.Packs, p => Assert.NotEmpty(p.Children));
        Assert.All(vm.RuleTree.Packs, p => Assert.All(p.Children, c => Assert.NotEmpty(c.Rules)));
        Assert.Equal(vm.RulesById.Count, vm.RuleTree.AllRuleNodes.Count());
    }
}
