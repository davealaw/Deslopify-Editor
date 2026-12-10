using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using AvaloniaEdit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// SPEC §9.4 is unambiguous: no text leaves the machine except for an explicit AI Analysis
/// request. An editor that quietly phoned an API while the user typed would be a privacy
/// violation, so every ordinary interaction is driven here and the provider must stay at
/// zero calls. If a future change adds an implicit call, this fails.
/// </summary>
public class NoImplicitLlmCallsTests
{
    private const string SlopText =
        "As an AI language model, I cannot verify this. Her heart hammered as the door creaked open. " +
        "Let us delve into the myriad factors.";

    private static MainWindow NewWindow(out FakeLlmProvider provider)
    {
        provider = new FakeLlmProvider();
        var window = new MainWindow(new MainViewModel(new AnalysisService(), provider.AsService()));
        window.Show();
        return window;
    }

    [AvaloniaFact]
    public async Task Opening_analyzing_typing_selecting_and_filtering_never_call_the_provider()
    {
        var window = NewWindow(out var provider);
        var editor = window.FindControl<TextEditor>("Editor")!;

        // 1. Set text and run the deterministic analysis.
        await window.SetTextAndAnalyzeAsync(SlopText);

        // 2. Type into the document.
        editor.TextArea.Focus();
        window.KeyTextInput("More prose here. ");

        // 3. Re-analyze after the edit.
        await window.SetTextAndAnalyzeAsync(editor.Document.Text);

        // 4. Select findings by caret and by list.
        foreach (var range in window.Renderer.Ranges.Take(3))
            window.PlaceCaretAt(range.Start.Offset + 1);

        var list = window.FindControl<ListBox>("FindingsList")!;
        if (window.ViewModel.VisibleFindings.Count > 0)
            list.SelectedItem = window.ViewModel.VisibleFindings[0];

        // 5. Switch inspector tabs, including onto the AI tab if it exists.
        var inspector = window.FindControl<TabControl>("Inspector")!;
        for (var i = 0; i < inspector.ItemCount; i++)
            inspector.SelectedIndex = i;

        // 6. Toggle rule filters.
        var node = window.ViewModel.RuleTree.AllRuleNodes.First();
        node.IsEnabled = false;
        node.IsEnabled = true;

        // 7. Dismiss a finding.
        if (window.Renderer.Ranges.Count > 0)
        {
            window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
            window.ViewModel.DismissSelected();
        }

        // 8. Apply settings, as startup does.
        window.ViewModel.ApplySettings(new AppSettings());

        Assert.Equal(0, provider.CompleteCalls);
        Assert.Equal(0, provider.ProbeCalls);
    }

    /// <summary>
    /// The chapter review (SPEC §9.5) sends the WHOLE document rather than a paragraph
    /// window, so an accidental call here would leak an entire manuscript rather than a
    /// passage. Everything short of pressing the button is driven: opening, analyzing,
    /// selecting the tab, reading what would be sent, typing, re-analyzing, and marking an
    /// observation. The count stays at zero.
    /// </summary>
    [AvaloniaFact]
    public async Task Nothing_about_the_chapter_review_calls_the_provider_until_the_button_is_pressed()
    {
        var dir = Directory.CreateTempSubdirectory("deslopify-discourse-privacy");
        try
        {
            var path = Path.Combine(dir.FullName, "chapter.txt");
            await File.WriteAllTextAsync(path, SlopText, TestContext.Current.CancellationToken);

            var window = NewWindow(out var provider);

            // 1. Open a document and analyze it.
            await window.OpenDocumentAsync(path);

            // 2. Select the Chapter tab.
            var inspector = window.FindControl<TabControl>("Inspector")!;
            inspector.SelectedItem = window.FindControl<TabItem>("AiChapterTab")!;

            var review = window.ViewModel.DiscourseReview;

            // 3. Read everything the tab publishes about what WOULD be sent. None of it may
            //    require contacting anything: the disclosure is computed locally.
            _ = review.SendLabel;
            _ = review.SendDetail;
            _ = review.PendingSummary;
            _ = review.LocalityLabel;
            _ = review.ProviderLabel;
            review.RefreshProvider();
            review.Tick();

            // 4. Type, which recomputes the pending word count on every keystroke.
            var editor = window.FindControl<TextEditor>("Editor")!;
            editor.TextArea.Focus();
            window.KeyTextInput("She crossed the room. ");
            Assert.True(review.PendingWordCount > 0);

            // 5. Re-analyze after the edit.
            await window.SetTextAndAnalyzeAsync(editor.Document.Text);

            // 6. Restore annotations from a sidecar, as opening does.
            review.LoadAnnotations([new DiscourseAnnotationKey("disc.plot-tidiness", "abc123")]);

            Assert.Equal(0, provider.CompleteCalls);
            Assert.Equal(0, provider.ProbeCalls);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// A remote chapter review must not transmit anything until the confirmation is answered,
    /// and a declined one must transmit nothing at all.
    /// </summary>
    [Fact]
    public async Task A_declined_remote_chapter_review_never_reaches_the_provider()
    {
        var provider = new FakeLlmProvider();
        var service = provider.AsService();
        var vm = new MainViewModel(new AnalysisService(), service);

        // After the view model, not before: constructing LlmSettingsViewModel publishes its
        // default preset, which would otherwise put the service back on a local endpoint.
        service.Configure(new LlmConfiguration(
            Llm.ProviderKind.Custom, "https://api.example.com/v1", "big-model", null, 180, "fiction"));
        vm.DiscourseReview.RefreshProvider();
        Assert.False(vm.DiscourseReview.IsLocal);

        vm.NotifyTextChanged(SlopText);
        vm.DiscourseReview.ConfirmRemoteSend = _ => Task.FromResult(false);

        await vm.DiscourseReview.RunAsync();

        Assert.Equal(0, provider.CompleteCalls);
    }

    [AvaloniaFact]
    public async Task Auto_analyze_mode_never_calls_the_provider()
    {
        var window = NewWindow(out var provider);
        window.ViewModel.AutoAnalyze = true;

        var editor = window.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        window.KeyTextInput("Her heart hammered. ");
        await Task.Delay(50, TestContext.Current.CancellationToken);
        await window.SetTextAndAnalyzeAsync(editor.Document.Text);

        Assert.Equal(0, provider.CompleteCalls);
        Assert.Equal(0, provider.ProbeCalls);
    }

    [AvaloniaFact]
    public async Task Opening_a_document_never_calls_the_provider()
    {
        var dir = Directory.CreateTempSubdirectory("deslopify-llm-privacy");
        try
        {
            var path = Path.Combine(dir.FullName, "chapter.txt");
            await File.WriteAllTextAsync(path, SlopText, TestContext.Current.CancellationToken);

            var window = NewWindow(out var provider);
            await window.OpenDocumentAsync(path);

            Assert.Equal(0, provider.CompleteCalls);
            Assert.Equal(0, provider.ProbeCalls);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Constructing_the_view_model_never_calls_the_provider()
    {
        var provider = new FakeLlmProvider();
        _ = new MainViewModel(new AnalysisService(), provider.AsService());

        Assert.Equal(0, provider.CompleteCalls);
        Assert.Equal(0, provider.ProbeCalls);
    }

    [Fact]
    public async Task Test_connection_is_the_only_thing_in_settings_that_reaches_out()
    {
        var provider = new FakeLlmProvider();
        var vm = new LlmSettingsViewModel(provider.AsService());

        // Everything a user can fiddle with, short of pressing the button.
        vm.SelectedPreset = Llm.ProviderPreset.For(Llm.ProviderKind.Ollama);
        vm.BaseUrl = "http://localhost:11434/v1";
        vm.Model = "llama3.1";
        vm.TimeoutSeconds = 30;
        vm.GenreHint = "non-fiction";
        Assert.Equal(0, provider.ProbeCalls);

        await vm.TestConnectionAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, provider.ProbeCalls);
        Assert.Equal(0, provider.CompleteCalls);
    }
}
