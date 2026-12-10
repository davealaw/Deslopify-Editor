using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>Opening a .docx through the real window wiring (SPEC §10).</summary>
public class DocxImportTests
{
    private static MainWindow NewWindow()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        return window;
    }

    [AvaloniaFact]
    public async Task Opening_a_docx_analyzes_its_text()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(DocxFixture.Build("punctuation"));

        Assert.True(window.ViewModel.WordCount > 0);
        Assert.StartsWith("A—B—C\n\n1943–1945 and 10–20", window.ViewModel.AnalyzedText, StringComparison.Ordinal);
        Assert.False(window.ViewModel.IsStale);
    }

    [AvaloniaFact]
    public async Task The_import_is_reported_with_a_word_count_to_check_against_Word()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(DocxFixture.Build("structure"));

        Assert.StartsWith("Imported ", window.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains($"{window.ViewModel.WordCount:N0} words", window.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("6 paragraphs", window.ViewModel.StatusText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task An_imported_docx_is_never_a_save_target()
    {
        var window = NewWindow();
        var path = DocxFixture.Build("punctuation");
        await window.OpenDocumentAsync(path);

        // FilePath staying null is what forces Save through the picker, so no code path
        // can write a .docx back.
        Assert.Null(window.ViewModel.FilePath);
        Assert.Equal(path, window.ViewModel.ImportedFromPath);
        Assert.EndsWith("(imported)", window.ViewModel.DocumentTitle, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Opening_a_txt_afterwards_clears_the_imported_state()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(DocxFixture.Build("punctuation"));

        var txt = Path.Combine(Path.GetTempPath(), $"deslopify-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(txt, "Her heart hammered as the door creaked open.",
            TestContext.Current.CancellationToken);
        await window.OpenDocumentAsync(txt);

        Assert.Equal(txt, window.ViewModel.FilePath);
        Assert.Null(window.ViewModel.ImportedFromPath);
    }

    [AvaloniaFact]
    public async Task An_unreadable_docx_is_reported_by_name_rather_than_opened_empty()
    {
        // The buffer holds unsaved prose, so opening anything now asks first (SPEC §8.2).
        // Answering "discard" is what puts this test back on the path it means to exercise.
        var window = NewWindow().Discarding();
        await window.SetTextAndAnalyzeAsync("Existing work in the buffer.");

        var broken = Path.Combine(Path.GetTempPath(), $"deslopify-broken-{Guid.NewGuid():N}.docx");
        await File.WriteAllTextAsync(broken, "not a zip", TestContext.Current.CancellationToken);
        await window.OpenDocumentAsync(broken);

        Assert.Contains(Path.GetFileName(broken), window.ViewModel.StatusText, StringComparison.Ordinal);
        // The buffer the writer already had is left alone.
        Assert.Equal("Existing work in the buffer.", window.ViewModel.AnalyzedText);
    }

    [AvaloniaFact]
    public async Task Punctuation_reaches_the_editor_intact()
    {
        // The end-to-end version of the extractor's fidelity check: what the analyzer sees
        // is what was in the .docx, since that is what the density rules count.
        var window = NewWindow();
        await window.OpenDocumentAsync(DocxFixture.Build("punctuation"));

        var text = window.ViewModel.AnalyzedText;
        Assert.Equal(2, text.Count(c => c == '—'));
        Assert.Equal(2, text.Count(c => c == '–'));
        Assert.Equal(3, text.Count(c => c == '’'));
        Assert.Equal(2, text.Count(c => c == '…'));
    }
}
