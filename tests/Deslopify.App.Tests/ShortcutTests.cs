using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using AvaloniaEdit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// The toolbar advertised ⌘O, ⌘S and ⌘R for a whole release and none of them were bound.
/// An advertised shortcut that does nothing is worse than no shortcut: a writer who presses
/// ⌘S and sees nothing happen believes their work is saved.
/// </summary>
public class ShortcutTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-keys").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Prose =
        "The room was quiet before it happened.\n\n" +
        "Her heart hammered as the door creaked open. She waited.";

    private static MainWindow NewWindow()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        return window;
    }

    private static RawInputModifiers CommandModifier =>
        OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static void Press(MainWindow window, Key key) =>
        window.KeyPressQwerty(PhysicalKeyFor(key), CommandModifier);

    private static PhysicalKey PhysicalKeyFor(Key key) => key switch
    {
        Key.O => PhysicalKey.O,
        Key.S => PhysicalKey.S,
        Key.R => PhysicalKey.R,
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    [AvaloniaFact]
    public async Task The_save_shortcut_writes_the_file()
    {
        var window = NewWindow();
        var path = Path.Combine(_dir, "chapter.txt");
        await File.WriteAllTextAsync(path, Prose, TestContext.Current.CancellationToken);
        await window.OpenDocumentAsync(path);

        window.FindControl<TextEditor>("Editor")!.Document.Insert(0, "A new opening line.\n\n");
        Assert.True(window.ViewModel.IsDirty);

        Press(window, Key.S);
        await window.FlushPendingWritesAsync();

        Assert.False(window.ViewModel.IsDirty);
        Assert.StartsWith("A new opening line.",
            await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_reanalyze_shortcut_runs_the_analysis()
    {
        var window = NewWindow();
        await window.SetTextAndAnalyzeAsync(Prose);

        window.FindControl<TextEditor>("Editor")!.Document.Insert(0, "A new opening line.\n\n");
        Assert.True(window.ViewModel.IsStale);

        Press(window, Key.R);
        Wait.Until(() => !window.ViewModel.IsStale, "the analysis to finish");

        Assert.False(window.ViewModel.IsStale);
        await Task.CompletedTask;
    }

    /// <summary>
    /// ⌘O over unsaved work has to reach the same gate the toolbar button does — the guard is
    /// worth nothing if one of the two ways to open a document walks around it.
    /// </summary>
    [AvaloniaFact]
    public async Task The_open_shortcut_goes_through_the_unsaved_work_guard()
    {
        var asked = new Counter();
        var window = NewWindow().Cancelling(asked);
        await window.SetTextAndAnalyzeAsync(Prose);

        Press(window, Key.O);
        Wait.Until(() => asked.Count > 0, "the unsaved-work guard to be consulted");

        Assert.Equal(1, asked.Count);
        await Task.CompletedTask;
        Assert.Equal(Prose, window.FindControl<TextEditor>("Editor")!.Document.Text);
    }

    /// <summary>The tooltip must name the key this platform actually listens for.</summary>
    [Fact]
    public void The_tooltips_name_the_platforms_own_modifier()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());

        Assert.Contains(ShortcutHint.Save, vm.SaveHint, StringComparison.Ordinal);
        Assert.Contains(ShortcutHint.Open, vm.OpenHint, StringComparison.Ordinal);
        Assert.Contains(ShortcutHint.Reanalyze, vm.ReanalyzeHint, StringComparison.Ordinal);

        var expected = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        Assert.StartsWith(expected, ShortcutHint.Save, StringComparison.Ordinal);
    }
}
