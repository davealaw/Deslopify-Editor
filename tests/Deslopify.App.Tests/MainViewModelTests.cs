using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>View-model behavior, exercised with no UI at all.</summary>
public class MainViewModelTests
{
    private const string SlopText =
        "As an AI language model, I cannot verify this. Let us delve into the myriad " +
        "factors that facilitate a holistic understanding of the evolving landscape.";

    private static MainViewModel NewViewModel() => new(new AnalysisService());

    [Fact]
    public async Task Analysis_populates_findings_score_and_status()
    {
        var vm = NewViewModel();
        await vm.AnalyzeAsync(SlopText);

        Assert.NotEmpty(vm.Findings);
        Assert.NotNull(vm.Score);
        Assert.True(vm.Sdi > 0);
        Assert.True(vm.WordCount > 0);
        Assert.Contains("words", vm.StatusText);
        Assert.Contains("slop density", vm.StatusText);
        Assert.False(vm.IsAnalyzing);
    }

    [Fact]
    public async Task Clean_text_produces_no_findings()
    {
        var vm = NewViewModel();
        await vm.AnalyzeAsync("The ferry ran late on Tuesdays, which suited her fine.");
        Assert.Empty(vm.Findings);
        Assert.Equal(0, vm.Sdi);
    }

    [Fact]
    public async Task Editing_after_analysis_marks_the_document_stale()
    {
        var vm = NewViewModel();
        await vm.AnalyzeAsync(SlopText);
        Assert.False(vm.IsStale);

        vm.NotifyTextChanged(SlopText + " One more sentence.");
        Assert.True(vm.IsStale);

        vm.NotifyTextChanged(SlopText);
        Assert.False(vm.IsStale);
    }

    [Fact]
    public async Task Reanalysis_replaces_previous_findings()
    {
        var vm = NewViewModel();
        await vm.AnalyzeAsync(SlopText);
        var before = vm.Findings.Count;
        Assert.True(before > 0);

        await vm.AnalyzeAsync("Nothing objectionable here at all.");
        Assert.Empty(vm.Findings);
        Assert.NotEqual(before, vm.Findings.Count);
    }

    [Fact]
    public async Task Analyzed_text_tracks_the_snapshot_the_offsets_belong_to()
    {
        var vm = NewViewModel();
        await vm.AnalyzeAsync(SlopText);
        Assert.Equal(SlopText, vm.AnalyzedText);

        foreach (var finding in vm.Findings.Where(f => !f.IsDocumentLevel))
        {
            Assert.Equal(
                vm.AnalyzedText.Substring(finding.Start, finding.Length),
                finding.MatchedText);
        }
    }

    [Fact]
    public async Task Both_packs_are_loaded_so_fiction_rules_are_available()
    {
        var vm = NewViewModel();
        await vm.AnalyzeAsync("Her heart hammered. His breath caught. Her stomach clenched.");

        Assert.Contains(vm.Findings, f => f.RuleId == "fic.body-parts-acting");
        Assert.Contains(vm.RulesById.Keys, id => id.StartsWith("gen.", StringComparison.Ordinal));
        Assert.Contains(vm.RulesById.Keys, id => id.StartsWith("fic.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Concurrent_analyses_leave_the_latest_result_in_place()
    {
        var vm = NewViewModel();
        var first = vm.AnalyzeAsync(SlopText);
        var second = vm.AnalyzeAsync("Perfectly ordinary prose about a harbor.");
        await Task.WhenAll(first, second);

        Assert.Equal("Perfectly ordinary prose about a harbor.", vm.AnalyzedText);
        Assert.False(vm.IsAnalyzing);
    }
}
