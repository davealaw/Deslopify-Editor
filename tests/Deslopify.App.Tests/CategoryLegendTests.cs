using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Deslopify.App.Rendering;
using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// The legend strip (SPEC §8.6). It is a control rather than a key, so the thing worth
/// asserting is that it drives the SAME enablement the rule tree and the presets drive.
/// A legend with its own copy of "which categories are on" would look right and be wrong the
/// first time a preset was applied.
/// </summary>
public class CategoryLegendTests
{
    private static MainViewModel NewViewModel() =>
        new(new AnalysisService(), new FakeLlmProvider().AsService());

    private static async Task<MainViewModel> WithExampleAsync()
    {
        var vm = NewViewModel();
        await vm.AnalyzeAsync(ExampleDocument.Text);
        return vm;
    }

    [Fact]
    public async Task It_lists_only_the_categories_this_document_contains()
    {
        var vm = await WithExampleAsync();

        Assert.NotEmpty(vm.Legend);
        Assert.True(vm.HasLegend);

        var present = vm.Findings
            .Select(f => vm.RulesById[f.RuleId].Category)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.All(vm.Legend, item => Assert.Contains(item.Category, present));
        Assert.Equal(present.Count, vm.Legend.Count);
    }

    /// <summary>
    /// The point of the "only what is here" rule: a document with two categories in it gets
    /// two entries, not a key to all eight. (The bundled example happens to contain all
    /// eight, which is why it cannot make this case.)
    /// </summary>
    [Fact]
    public async Task A_narrow_document_gets_a_narrow_legend()
    {
        var vm = NewViewModel();
        await vm.AnalyzeAsync(
            "Her heart hammered. Her chest tightened. Her stomach twisted. " +
            "She nodded. He shrugged. Ilse smiled.");

        var allCategories = vm.RulesById.Values.Select(r => r.Category)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();

        Assert.True(vm.Legend.Count < allCategories,
            $"the legend lists {vm.Legend.Count} of {allCategories} categories — it is a key, not a control");
        Assert.Contains(vm.Legend, i => i.Category.Equals("narration", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(vm.Legend, i => i.Category.Equals("typography", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_clean_document_has_no_legend_at_all()
    {
        var vm = NewViewModel();
        await vm.AnalyzeAsync("The gate stood open. She walked through it and did not look back.");

        Assert.Empty(vm.Legend);
        Assert.False(vm.HasLegend);
    }

    [Fact]
    public async Task Entries_are_alphabetical_and_carry_their_counts()
    {
        var vm = await WithExampleAsync();

        Assert.Equal(
            vm.Legend.Select(i => i.Category).OrderBy(c => c, StringComparer.OrdinalIgnoreCase),
            vm.Legend.Select(i => i.Category));

        foreach (var item in vm.Legend)
        {
            var expected = vm.Findings.Count(f =>
                string.Equals(vm.RulesById[f.RuleId].Category, item.Category, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(expected, item.Total);
            Assert.Contains(item.Total.ToString(), item.Label);
        }
    }

    // ---- One enablement state, three doors ----

    [Fact]
    public async Task Clicking_an_entry_hides_that_category_everywhere()
    {
        var vm = await WithExampleAsync();
        var target = vm.Legend.First(i => i.Total > 1);
        var before = vm.VisibleFindings.Count;

        vm.ToggleCategory(target);

        Assert.False(target.IsEnabled);
        Assert.Equal(before - target.Total, vm.VisibleFindings.Count);
        Assert.DoesNotContain(vm.VisibleFindings,
            f => string.Equals(f.Rule.Category, target.Category, StringComparison.OrdinalIgnoreCase));

        // The tree agrees, because the tree is what was written to.
        Assert.False(vm.RuleTree.CategoryState(target.Category));
        Assert.DoesNotContain(vm.RuleTree.EnabledRules,
            r => string.Equals(r.Category, target.Category, StringComparison.OrdinalIgnoreCase));

        vm.ToggleCategory(target);
        Assert.True(target.IsEnabled);
        Assert.Equal(before, vm.VisibleFindings.Count);
    }

    [Fact]
    public async Task Turning_a_category_off_leaves_its_total_visible()
    {
        var vm = await WithExampleAsync();
        var target = vm.Legend.First(i => i.Total > 1);
        var total = target.Total;

        vm.ToggleCategory(target);

        // Dropping the total the moment you hide the category would remove the number
        // precisely when it is needed: it is what says what hiding it cost.
        var after = vm.Legend.Single(i => i.Category == target.Category);
        Assert.Equal(total, after.Total);
        Assert.Equal(0, after.VisibleCount);
        Assert.Equal($"{target.Category} 0 of {total}", after.Label);
    }

    /// <summary>
    /// The property that lets a reader reconcile the legend with the status bar. Both numbers
    /// were individually defensible and mutually unexplainable: the status bar counted what
    /// the filter left, the legend counted everything. Now the visible counts ADD UP to the
    /// status bar's figure, in every filter state.
    /// </summary>
    [Theory]
    [InlineData(0)]   // everything shown
    [InlineData(1)]   // one category hidden
    [InlineData(3)]   // most of them hidden
    public async Task Visible_counts_sum_to_the_status_bar_finding_count(int categoriesToHide)
    {
        var vm = await WithExampleAsync();

        foreach (var item in vm.Legend.Take(categoriesToHide).ToList())
            vm.ToggleCategory(item);

        var expected = vm.VisibleFindings.Count(f => !f.Finding.IsDocumentLevel);
        Assert.Equal(expected, vm.Legend.Sum(i => i.VisibleCount));

        // And the status bar really is showing that number, not merely computing it.
        Assert.Contains($"{expected} finding", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_sums_correctly_with_below_threshold_findings_hidden_too()
    {
        var vm = await WithExampleAsync();
        vm.ShowSuppressed = false;

        var expected = vm.VisibleFindings.Count(f => !f.Finding.IsDocumentLevel);
        Assert.Equal(expected, vm.Legend.Sum(i => i.VisibleCount));
        Assert.Contains($"{expected} finding", vm.StatusText, StringComparison.Ordinal);

        // Totals follow the same filter, so entries still read "n" rather than "n of m".
        Assert.All(vm.Legend, i => Assert.Equal(i.Total, i.VisibleCount));
    }

    [Fact]
    public async Task An_untouched_document_shows_bare_counts_with_no_of_clause()
    {
        var vm = await WithExampleAsync();

        Assert.All(vm.Legend, item =>
        {
            Assert.Equal(item.Total, item.VisibleCount);
            Assert.Equal($"{item.Category} {item.Total}", item.Label);
            Assert.DoesNotContain(" of ", item.Label, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// A category can be partly shown without being switched off at all — one of its rules
    /// disabled in the tree. That is the case "n of m" exists for.
    /// </summary>
    [Fact]
    public async Task A_partly_filtered_category_reads_as_n_of_m()
    {
        var vm = await WithExampleAsync();
        var target = vm.Legend.First(i => i.Total > 2);

        var node = vm.RuleTree.AllRuleNodes.First(n =>
            string.Equals(n.Rule.Category, target.Category, StringComparison.OrdinalIgnoreCase)
            && vm.Findings.Any(f => f.RuleId == n.Rule.Id && !f.IsDocumentLevel));
        var lost = vm.Findings.Count(f => f.RuleId == node.Rule.Id && !f.IsDocumentLevel);
        node.IsEnabled = false;

        var after = vm.Legend.Single(i => i.Category == target.Category);
        Assert.Equal(target.Total - lost, after.VisibleCount);
        Assert.Contains(" of ", after.Label, StringComparison.Ordinal);
        Assert.Null(after.IsEnabled);

        // Still reconciles.
        Assert.Equal(vm.VisibleFindings.Count(f => !f.Finding.IsDocumentLevel),
            vm.Legend.Sum(i => i.VisibleCount));
    }

    [Fact]
    public async Task Hiding_a_category_from_the_legend_changes_the_score()
    {
        var vm = await WithExampleAsync();
        var before = vm.Sdi;

        vm.ToggleCategory(vm.Legend.First(i => i.Total > 1));

        Assert.True(vm.Sdi < before, $"score {vm.Sdi} was not below {before}");
    }

    [Fact]
    public async Task Switching_a_rule_off_in_the_tree_shows_up_in_the_legend()
    {
        var vm = await WithExampleAsync();
        var target = vm.Legend.First(i => i.Total > 1);

        foreach (var node in vm.RuleTree.AllRuleNodes
                     .Where(n => string.Equals(n.Rule.Category, target.Category, StringComparison.OrdinalIgnoreCase)))
        {
            node.IsEnabled = false;
        }

        Assert.False(vm.Legend.Single(i => i.Category == target.Category).IsEnabled);
    }

    /// <summary>
    /// The case a parallel state would fail: a preset rewrites enablement wholesale, and the
    /// legend has to be describing the result rather than its own memory of it.
    /// </summary>
    [Fact]
    public async Task Applying_a_preset_is_reflected_in_the_legend()
    {
        var vm = await WithExampleAsync();

        var provenance = FilterPreset.BuiltIns.First(p => p.Name == "Provenance tells");
        vm.ApplyPreset(provenance);

        foreach (var item in vm.Legend)
        {
            var expected = vm.RuleTree.CategoryState(item.Category);
            Assert.Equal(expected, item.IsEnabled);
        }

        // That preset keeps chatbot-residue and typography and drops the fiction categories.
        var narration = vm.Legend.FirstOrDefault(i => i.Category.Equals("narration", StringComparison.OrdinalIgnoreCase));
        if (narration is not null)
            Assert.False(narration.IsEnabled);
    }

    [Fact]
    public async Task A_partly_disabled_category_reads_as_neither_on_nor_off()
    {
        var vm = await WithExampleAsync();
        var target = vm.Legend.First(i => i.Total > 1);

        var nodes = vm.RuleTree.AllRuleNodes
            .Where(n => string.Equals(n.Rule.Category, target.Category, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.True(nodes.Count > 1);
        nodes[0].IsEnabled = false;

        var item = vm.Legend.Single(i => i.Category == target.Category);
        Assert.Null(item.IsEnabled);

        // Clicking a part-way category turns the whole thing on — the useful half of a toggle.
        vm.ToggleCategory(item);
        Assert.True(vm.Legend.Single(i => i.Category == target.Category).IsEnabled);
    }

    // ---- Collapsed state ----

    [Fact]
    public void The_collapsed_state_round_trips_through_settings()
    {
        var vm = NewViewModel();
        Assert.False(vm.LegendCollapsed);

        vm.LegendCollapsed = true;
        var captured = vm.CaptureSettings();
        Assert.True(captured.LegendCollapsed);

        var reloaded = NewViewModel();
        reloaded.ApplySettings(captured);
        Assert.True(reloaded.LegendCollapsed);
        Assert.Contains("▸", reloaded.LegendChevron);
    }

    /// <summary>
    /// A hidden category has to be unmistakably off, not a shade fainter. Opacity alone
    /// failed that: among seven pastel swatches, a faded pastel reads as "fewer findings" or
    /// a hover state. The signals asserted here are categorical — the swatch loses its fill
    /// and its hue, and the label is struck through — so they survive greyscale too.
    /// </summary>
    [AvaloniaFact]
    public async Task A_hidden_category_is_drawn_as_off_not_merely_dimmer()
    {
        var window = new MainWindow(NewViewModel());
        window.Show();
        await window.OpenExampleAsync();

        var target = window.ViewModel.Legend.First(i => i.Total > 1);
        window.ViewModel.ToggleCategory(target);
        window.UpdateLayout();

        var entries = window.GetVisualDescendants().OfType<ItemsControl>()
            .First(c => c.Name == "LegendEntries");
        entries.UpdateLayout();

        var swatch = entries.GetVisualDescendants().OfType<CategorySwatch>()
            .First(sw => string.Equals(sw.Category, target.Category, StringComparison.OrdinalIgnoreCase));
        Assert.True(swatch.IsHidden);

        var label = entries.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Text is { } text && text.StartsWith(target.Category, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("hidden-category", label.Classes);
        Assert.Equal(TextDecorationCollection.Parse("Strikethrough")[0].Location,
            label.TextDecorations![0].Location);

        // The enabled entries carry neither treatment.
        var shown = window.ViewModel.Legend.First(i => i.IsEnabled == true);
        var shownSwatch = entries.GetVisualDescendants().OfType<CategorySwatch>()
            .First(sw => string.Equals(sw.Category, shown.Category, StringComparison.OrdinalIgnoreCase));
        Assert.False(shownSwatch.IsHidden);
    }

    [Fact]
    public async Task Only_a_fully_hidden_category_gets_the_off_treatment()
    {
        var vm = await WithExampleAsync();
        var target = vm.Legend.First(i => i.Total > 2);

        // Part-way is not off: it still has findings on screen.
        var node = vm.RuleTree.AllRuleNodes.First(n =>
            string.Equals(n.Rule.Category, target.Category, StringComparison.OrdinalIgnoreCase)
            && vm.Findings.Any(f => f.RuleId == n.Rule.Id && !f.IsDocumentLevel));
        node.IsEnabled = false;

        var partial = vm.Legend.Single(i => i.Category == target.Category);
        Assert.Null(partial.IsEnabled);
        Assert.False(partial.IsHidden);

        vm.ToggleCategory(partial);      // all on
        vm.ToggleCategory(partial);      // all off
        Assert.True(vm.Legend.Single(i => i.Category == target.Category).IsHidden);
    }

    [AvaloniaFact]
    public async Task The_strip_appears_below_the_editor_and_folds_away()
    {
        var window = new MainWindow(NewViewModel());
        window.Show();
        await window.OpenExampleAsync();

        var strip = window.FindControl<Border>("LegendStrip")!;
        var entries = window.FindControl<ScrollViewer>("LegendEntriesScroller")!;
        Assert.True(strip.IsVisible);
        Assert.True(entries.IsVisible);
        Assert.NotEmpty(window.FindControl<ItemsControl>("LegendEntries")!.ItemsSource!.Cast<object>());

        window.ViewModel.LegendCollapsed = true;
        Assert.False(entries.IsVisible);
        Assert.True(strip.IsVisible);   // the fold control itself stays reachable
    }
}
