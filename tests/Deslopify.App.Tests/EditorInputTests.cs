using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using AvaloniaEdit;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// The editor must actually accept typing. Regression guard: omitting AvaloniaEdit's theme
/// from App.axaml leaves the TextEditor untemplated, so it renders nothing and silently
/// swallows every keystroke — the app looks fine and is completely unusable.
/// </summary>
public class EditorInputTests
{
    [AvaloniaFact]
    public void Clicking_the_editor_and_typing_inserts_text()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        var editor = window.FindControl<TextEditor>("Editor")!;

        var point = editor.Bounds.Center;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.KeyTextInput("Hello");

        Assert.Equal("Hello", editor.Document.Text);
    }

    [AvaloniaFact]
    public void Editor_is_templated_editable_and_focusable()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        var editor = window.FindControl<TextEditor>("Editor")!;

        Assert.False(editor.IsReadOnly);
        // The TextArea inside the template is the focus target, not the TextEditor itself.
        Assert.True(editor.TextArea.Focusable);
        Assert.True(editor.TextArea.Focus());
        // A laid-out TextArea proves the control template was applied.
        Assert.True(editor.TextArea.Bounds.Width > 0);
    }

    [AvaloniaFact]
    public async Task Typing_after_an_analysis_marks_it_stale()
    {
        var window = new MainWindow(new MainViewModel());
        window.Show();
        await window.SetTextAndAnalyzeAsync("The harbor was quiet that morning.");
        Assert.False(window.ViewModel.IsStale);

        var editor = window.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        window.KeyTextInput("X");

        Assert.Contains("X", editor.Document.Text);
        Assert.True(window.ViewModel.IsStale);
    }
}
