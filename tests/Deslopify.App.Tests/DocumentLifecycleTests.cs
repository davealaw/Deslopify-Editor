using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// The document's LIFECYCLE — opening over existing work, switching files, closing, and
/// saving when the disk says no.
///
/// This file exists because the suite had 895 passing tests and no coverage of any of it.
/// Everything was tested on the assumption that the previous step had gone well: analysis
/// after a load, dismissal after an analysis, a rewrite after a verdict. Nothing exercised
/// the transitions between documents or a write that fails, and that is exactly where the
/// P1 bugs were — a manuscript discarded without a word, a Save that recorded success before
/// the bytes reached the disk.
/// </summary>
public class DocumentLifecycleTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-lifecycle").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private const string Prose =
        "The room was quiet before it happened.\n\n" +
        "Her heart hammered as the door creaked open. She waited.\n\n" +
        "Outside, the rain kept on as it had all week.";

    private static MainWindow NewWindow()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        return window;
    }

    private string WriteFile(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    // ---- Dirty state ----

    [AvaloniaFact]
    public async Task A_fresh_window_is_not_dirty()
    {
        var window = NewWindow();
        Assert.False(window.ViewModel.IsDirty);
        await Task.CompletedTask;
    }

    [AvaloniaFact]
    public async Task Typing_into_an_empty_buffer_makes_it_dirty()
    {
        var window = NewWindow();
        var editor = window.FindControl<TextEditor>("Editor")!;

        editor.Document.Text = "A first line of a chapter nobody has saved yet.";

        Assert.True(window.ViewModel.IsDirty);
        await Task.CompletedTask;
    }

    [AvaloniaFact]
    public async Task A_freshly_opened_file_is_clean()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));

        Assert.False(window.ViewModel.IsDirty);
    }

    [AvaloniaFact]
    public async Task Editing_an_opened_file_makes_it_dirty_and_saving_makes_it_clean_again()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));
        var editor = window.FindControl<TextEditor>("Editor")!;

        editor.Document.Insert(0, "A new opening line.\n\n");
        Assert.True(window.ViewModel.IsDirty);

        Assert.True(await window.SaveDocumentAsync());
        Assert.False(window.ViewModel.IsDirty);
    }

    /// <summary>
    /// Typing something and undoing it leaves the buffer matching disk. Comparing against the
    /// saved text rather than counting keystrokes is what makes that come out right.
    /// </summary>
    [AvaloniaFact]
    public async Task Typing_and_then_restoring_the_original_text_is_clean_again()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));
        var editor = window.FindControl<TextEditor>("Editor")!;

        editor.Document.Insert(0, "Temporary.");
        Assert.True(window.ViewModel.IsDirty);

        editor.Document.Remove(0, "Temporary.".Length);
        Assert.False(window.ViewModel.IsDirty);
    }

    [AvaloniaFact]
    public async Task The_window_title_says_when_there_is_unsaved_work()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));
        Assert.DoesNotContain("edited", window.ViewModel.WindowTitle, StringComparison.Ordinal);

        window.FindControl<TextEditor>("Editor")!.Document.Insert(0, "More.");

        // The dot alone would be a 4px signal; the word is the one that survives a glance.
        Assert.Contains("edited", window.ViewModel.WindowTitle, StringComparison.Ordinal);
        Assert.Contains("chapter.txt", window.ViewModel.WindowTitle, StringComparison.Ordinal);
    }

    // ---- The guard on every buffer-replacing path ----

    [AvaloniaFact]
    public async Task Opening_another_document_over_unsaved_work_asks_first()
    {
        var asked = new Counter();
        var window = NewWindow().Cancelling(asked);
        await window.SetTextAndAnalyzeAsync(Prose);

        await window.OpenDocumentAsync(WriteFile("other.txt", "Something else entirely."));

        Assert.Equal(1, asked.Count);
        // Cancelled, so the writer's prose is untouched.
        Assert.Equal(Prose, window.FindControl<TextEditor>("Editor")!.Document.Text);
        Assert.Null(window.ViewModel.FilePath);
    }

    [AvaloniaFact]
    public async Task Opening_the_example_over_unsaved_work_asks_first()
    {
        var asked = new Counter();
        var window = NewWindow().Cancelling(asked);
        await window.SetTextAndAnalyzeAsync(Prose);

        await window.OpenExampleAsync();

        Assert.Equal(1, asked.Count);
        Assert.False(window.ViewModel.IsExample);
        Assert.Equal(Prose, window.FindControl<TextEditor>("Editor")!.Document.Text);
    }

    [AvaloniaFact]
    public async Task Importing_a_docx_over_unsaved_work_asks_first()
    {
        var asked = new Counter();
        var window = NewWindow().Cancelling(asked);
        await window.SetTextAndAnalyzeAsync(Prose);

        await window.OpenDocumentAsync(DocxFixture.Build("structure"));

        Assert.Equal(1, asked.Count);
        Assert.Null(window.ViewModel.ImportedFromPath);
        Assert.Equal(Prose, window.FindControl<TextEditor>("Editor")!.Document.Text);
    }

    [AvaloniaFact]
    public async Task Closing_with_unsaved_work_asks_first()
    {
        var asked = new Counter();
        var window = NewWindow().Cancelling(asked);
        await window.SetTextAndAnalyzeAsync(Prose);

        Assert.False(await window.CanReplaceBufferAsync("Closing the window"));
        Assert.Equal(1, asked.Count);
    }

    [AvaloniaFact]
    public async Task Discarding_lets_the_replacement_go_ahead()
    {
        var window = NewWindow().Discarding();
        await window.SetTextAndAnalyzeAsync(Prose);

        var path = WriteFile("other.txt", "Something else entirely.");
        await window.OpenDocumentAsync(path);

        Assert.Equal(path, window.ViewModel.FilePath);
        Assert.Equal("Something else entirely.", window.FindControl<TextEditor>("Editor")!.Document.Text);
    }

    /// <summary>
    /// A guard that fires when nothing is at stake teaches the writer to dismiss it, and then
    /// it is not a guard. Nothing may be asked when the buffer matches disk.
    /// </summary>
    [AvaloniaFact]
    public async Task A_saved_document_is_replaced_without_a_question()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));

        window.NeverAsked();
        await window.OpenDocumentAsync(WriteFile("other.txt", "Something else entirely."));

        Assert.Equal("Something else entirely.", window.FindControl<TextEditor>("Editor")!.Document.Text);
    }

    [AvaloniaFact]
    public async Task An_untouched_example_is_replaced_without_a_question()
    {
        var window = NewWindow();
        await window.OpenExampleAsync();

        window.NeverAsked();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));

        Assert.False(window.ViewModel.IsExample);
    }

    /// <summary>
    /// The offer to save has to actually save. If it silently did nothing the dialog would be
    /// a worse trap than no dialog: the writer chose the option that keeps their work.
    /// </summary>
    [AvaloniaFact]
    public async Task Choosing_save_writes_the_file_before_the_buffer_is_replaced()
    {
        var window = NewWindow().Saving();
        var path = WriteFile("chapter.txt", Prose);
        await window.OpenDocumentAsync(path);
        window.FindControl<TextEditor>("Editor")!.Document.Insert(0, "A new opening line.\n\n");

        await window.OpenDocumentAsync(WriteFile("other.txt", "Something else entirely."));

        Assert.StartsWith("A new opening line.", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
        Assert.Equal("Something else entirely.", window.FindControl<TextEditor>("Editor")!.Document.Text);
    }

    // ---- Failure paths ----

    /// <summary>
    /// The reported scenario: the manuscript lives on an external volume and the volume goes
    /// away mid-session. Before this, the write threw out of an `async void` handler and ended
    /// the process, taking the unsaved buffer with it.
    /// </summary>
    [AvaloniaFact]
    public async Task A_save_to_a_vanished_location_reports_and_keeps_the_work()
    {
        var window = NewWindow();
        var path = WriteFile("chapter.txt", Prose);
        await window.OpenDocumentAsync(path);
        window.FindControl<TextEditor>("Editor")!.Document.Insert(0, "A new opening line.\n\n");

        // The volume is unmounted: the directory the file lived in is simply not there.
        Directory.Delete(_dir, recursive: true);

        Assert.False(await window.SaveDocumentAsync());
        Assert.Contains("Could not save", window.ViewModel.StatusText, StringComparison.Ordinal);
        // Still in the editor, and still known to be unsaved.
        Assert.True(window.ViewModel.IsDirty);
        Assert.StartsWith("A new opening line.", window.FindControl<TextEditor>("Editor")!.Document.Text,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A failed save must not be able to convince the guard that the work is safe. Getting
    /// this wrong turns the dialog's most reassuring option into the one that loses the file.
    /// </summary>
    [AvaloniaFact]
    public async Task A_failed_save_stops_the_buffer_from_being_replaced()
    {
        var window = NewWindow().Saving();
        var path = WriteFile("chapter.txt", Prose);
        await window.OpenDocumentAsync(path);
        window.FindControl<TextEditor>("Editor")!.Document.Insert(0, "A new opening line.\n\n");

        var other = WriteFile("other.txt", "Something else entirely.");
        Directory.Delete(_dir, recursive: true);

        await window.OpenDocumentAsync(other);

        Assert.StartsWith("A new opening line.", window.FindControl<TextEditor>("Editor")!.Document.Text,
            StringComparison.Ordinal);
        Assert.True(window.ViewModel.IsDirty);
    }

    [AvaloniaFact]
    public async Task Opening_a_file_that_cannot_be_read_leaves_the_current_document_alone()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));

        await window.OpenDocumentAsync(Path.Combine(_dir, "no-such-file.txt"));

        Assert.Contains("Could not open", window.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Equal(Prose, window.FindControl<TextEditor>("Editor")!.Document.Text);
        Assert.EndsWith("chapter.txt", window.ViewModel.FilePath);
    }

    /// <summary>
    /// Save As used to point the view model at the chosen path BEFORE writing to it, so a
    /// failed write left the window believing the buffer belonged to a file that had never
    /// been created — and the next Save wrote there silently instead of prompting.
    /// </summary>
    [AvaloniaFact]
    public async Task A_document_only_becomes_a_file_once_the_write_succeeds()
    {
        var window = NewWindow();
        await window.SetTextAndAnalyzeAsync(Prose);

        Assert.Null(window.ViewModel.FilePath);
        Assert.True(window.ViewModel.IsDirty);

        // With no path and no picker in a headless run, the save cannot complete — and the
        // document must not have acquired a home on the strength of the attempt.
        await window.SaveDocumentAsync();
        Assert.Null(window.ViewModel.FilePath);
        Assert.True(window.ViewModel.IsDirty);
    }

    // ---- Per-document state does not survive the switch ----

    [AvaloniaFact]
    public async Task Dismissals_do_not_follow_the_writer_into_the_next_document()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("first.txt", Prose));

        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
        await window.DismissSelectedAsync();
        Assert.Equal(1, window.ViewModel.DismissedCount);

        await window.OpenDocumentAsync(WriteFile("second.txt", Prose));

        Assert.Equal(0, window.ViewModel.DismissedCount);
    }

    [AvaloniaFact]
    public async Task An_imported_docx_starts_with_no_dismissals_from_the_previous_document()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("first.txt", Prose));
        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
        await window.DismissSelectedAsync();
        Assert.Equal(1, window.ViewModel.DismissedCount);

        await window.OpenDocumentAsync(DocxFixture.Build("structure"));

        Assert.Equal(0, window.ViewModel.DismissedCount);
    }

    [AvaloniaFact]
    public async Task The_example_starts_with_no_dismissals_from_the_previous_document()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("first.txt", Prose));
        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
        await window.DismissSelectedAsync();
        Assert.Equal(1, window.ViewModel.DismissedCount);

        await window.OpenExampleAsync();

        Assert.Equal(0, window.ViewModel.DismissedCount);
    }

    /// <summary>
    /// Save As gives the SAME document a home. It must not behave like opening a new one, or
    /// the act of keeping your work would throw away the dismissals you made on it.
    /// </summary>
    [AvaloniaFact]
    public async Task Saving_under_a_new_name_keeps_the_dismissals_made_on_that_prose()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("first.txt", Prose));
        window.PlaceCaretAt(window.Renderer.Ranges[0].Start.Offset + 1);
        await window.DismissSelectedAsync();

        var moved = Path.Combine(_dir, "renamed.txt");
        window.ViewModel.SetOpenFileAfterSave(moved);

        Assert.Equal(1, window.ViewModel.DismissedCount);
        Assert.Equal(moved, window.ViewModel.FilePath);
    }

    [AvaloniaFact]
    public async Task A_file_that_is_not_utf8_leaves_the_current_document_alone()
    {
        var window = NewWindow();
        await window.OpenDocumentAsync(WriteFile("chapter.txt", Prose));
        var other = Path.Combine(_dir, "cp1252.txt");
        await File.WriteAllBytesAsync(other, [(byte)'C', (byte)'a', (byte)'f', 0xE9]);

        await window.OpenDocumentAsync(other);

        Assert.Contains("Could not open", window.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Equal(Prose, window.FindControl<TextEditor>("Editor")!.Document.Text);
    }
}
