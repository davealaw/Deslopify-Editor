using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Deslopify.Llm;

namespace Deslopify.App.Tests;

/// <summary>
/// Regressions from checkpoint-2 testing: the AI tab must never hold a finding, or the text
/// behind it, from a superseded analysis — analyzing then would send prose the user has
/// already deleted, and would say nothing about what is on screen.
/// </summary>
public class AiStalenessTests
{
    private const string WithSlop =
        "The room was quiet before it happened.\n\n" +
        "Her heart hammered as the door creaked open. She waited.\n\n" +
        "Outside, the rain kept on as it had all week.";

    private const string Cleaned =
        "The room was quiet before it happened.\n\n" +
        "She counted the creaks and reached for the bat. She waited.\n\n" +
        "Outside, the rain kept on as it had all week.";

    private static async Task<(MainWindow Window, FakeLlmProvider Provider)> AnalyzedAsync()
    {
        var provider = new FakeLlmProvider();
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        await window.SetTextAndAnalyzeAsync(WithSlop);
        return (window, provider);
    }

    private static void SelectBodyPartFinding(MainWindow window)
    {
        var range = window.Renderer.Ranges.First(r => r.Finding.RuleId == "fic.body-parts-acting");
        window.PlaceCaretAt(range.Start.Offset + 1);
    }

    [AvaloniaFact]
    public async Task Re_analysis_that_removes_the_finding_clears_the_ai_tab()
    {
        var (window, _) = await AnalyzedAsync();
        SelectBodyPartFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();
        Assert.True(window.ViewModel.AiAnalysis.HasResult);

        // Fix the prose and re-analyze: the finding no longer exists.
        await window.SetTextAndAnalyzeAsync(Cleaned);

        Assert.DoesNotContain(window.ViewModel.Findings, f => f.RuleId == "fic.body-parts-acting");
        Assert.False(window.ViewModel.AiAnalysis.HasSelection);
        Assert.False(window.ViewModel.AiAnalysis.HasResult);
        Assert.Null(window.ViewModel.SelectedFinding);
    }

    [AvaloniaFact]
    public async Task After_re_analysis_the_ai_tab_never_holds_deleted_text()
    {
        var (window, provider) = await AnalyzedAsync();
        SelectBodyPartFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();
        var callsBefore = provider.CompleteCalls;

        await window.SetTextAndAnalyzeAsync(Cleaned);

        // Pressing Analyze now must not send the removed sentence anywhere.
        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        Assert.Equal(callsBefore, provider.CompleteCalls);   // nothing selected, so no call
        var afterEdit = provider.Requests.Skip(callsBefore);
        Assert.DoesNotContain(afterEdit, r => r.Context.Contains("Her heart hammered"));
    }

    /// <summary>
    /// The real flow the user described: edit in place, then press Re-analyze. The document
    /// is not replaced, so the caret and selection survive — and the AI tab must notice that
    /// the text behind its cached verdict has changed.
    /// </summary>
    [AvaloniaFact]
    public async Task Editing_in_place_then_re_analyzing_invalidates_the_cached_verdict()
    {
        var (window, provider) = await AnalyzedAsync();
        var editor = window.FindControl<TextEditor>("Editor")!;
        SelectBodyPartFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();
        Assert.Equal(1, provider.CompleteCalls);
        Assert.True(window.ViewModel.AiAnalysis.HasResult);

        // Rewrite a neighbouring paragraph in place; the finding itself survives.
        var start = editor.Document.Text.IndexOf("Outside, the rain kept on as it had all week.",
            StringComparison.Ordinal);
        editor.Document.Replace(start, "Outside, the rain kept on as it had all week.".Length,
            "Outside, the rain had stopped and the gutters ticked.");

        await window.ReanalyzeAsync();

        Assert.Contains(window.ViewModel.Findings, f => f.RuleId == "fic.body-parts-acting");
        Assert.True(window.ViewModel.AiAnalysis.HasSelection);
        // The cached verdict described surroundings that no longer exist.
        Assert.False(window.ViewModel.AiAnalysis.HasResult);

        await window.ViewModel.AiAnalysis.AnalyzeAsync();
        Assert.Equal(2, provider.CompleteCalls);
        Assert.Contains("gutters ticked", provider.Requests[^1].Context);
        Assert.DoesNotContain("rain kept on", provider.Requests[^1].Context);
    }

    [AvaloniaFact]
    public async Task Editing_without_re_analyzing_warns_instead_of_silently_sending_old_text()
    {
        var (window, _) = await AnalyzedAsync();
        SelectBodyPartFinding(window);
        Assert.False(window.ViewModel.AiAnalysis.DocumentIsStale);

        var editor = window.FindControl<TextEditor>("Editor")!;
        editor.Document.Insert(0, "A new opening line.\n\n");

        Assert.True(window.ViewModel.IsStale);
        Assert.True(window.ViewModel.AiAnalysis.DocumentIsStale);
    }

    [AvaloniaFact]
    public async Task Dismissing_the_selected_finding_clears_the_ai_tab()
    {
        var (window, _) = await AnalyzedAsync();
        SelectBodyPartFinding(window);
        await window.ViewModel.AiAnalysis.AnalyzeAsync();

        window.ViewModel.DismissSelected();

        Assert.False(window.ViewModel.AiAnalysis.HasSelection);
        Assert.False(window.ViewModel.AiAnalysis.HasResult);
    }

    [Fact]
    public void Saved_provider_settings_survive_being_loaded()
    {
        // The reported bug: loading settings let the preset's suggested model overwrite
        // the stored one, so the first Analyze used a model the user had never chosen.
        var provider = new FakeLlmProvider();
        var service = provider.AsService();
        var vm = new LlmSettingsViewModel(service);

        vm.Apply(new AppSettings
        {
            LlmProvider = nameof(ProviderKind.Ollama),
            LlmBaseUrl = "http://localhost:11434/v1",
            LlmModel = "gemma3:27b",
            LlmTimeoutSeconds = 240,
        });

        Assert.Equal("gemma3:27b", vm.Model);              // not the preset's "llama3.1"
        Assert.Equal("gemma3:27b", service.Configuration.Model);
        Assert.Equal("http://localhost:11434/v1", service.Configuration.BaseUrl);
        Assert.Equal(240, service.Configuration.TimeoutSeconds);
    }

    [Fact]
    public void Loading_settings_does_not_trigger_a_save()
    {
        // Saving while loading raced concurrent writes; a half-applied state could win.
        var vm = new LlmSettingsViewModel(new FakeLlmProvider().AsService());
        var saves = 0;
        vm.ConfigurationChanged += (_, _) => saves++;

        vm.Apply(new AppSettings
        {
            LlmProvider = nameof(ProviderKind.Ollama),
            LlmModel = "gemma3:27b",
            LlmBaseUrl = "http://localhost:11434/v1",
        });

        Assert.Equal(0, saves);
    }

    [Fact]
    public void A_user_edit_still_triggers_a_save()
    {
        var vm = new LlmSettingsViewModel(new FakeLlmProvider().AsService());
        var saves = 0;
        vm.ConfigurationChanged += (_, _) => saves++;

        vm.Model = "qwen2.5";

        Assert.True(saves > 0);
    }

    [Fact]
    public void Default_timeout_allows_for_slow_local_models()
    {
        // 90s was not enough for a 27B model on consumer hardware.
        Assert.True(new AppSettings().LlmTimeoutSeconds >= 180);
    }
}
