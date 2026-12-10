using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;

namespace Deslopify.App.Tests;

/// <summary>
/// Window geometry across a restart (SPEC §11). <see cref="WindowPlacementTests"/> covers the
/// decision itself; this covers the wiring — that the decision is consulted, that the
/// splitter comes back, and that the whole thing reaches disk through the same tracked-write
/// mechanism as every other preference rather than a fire-and-forget of its own.
/// </summary>
[Collection("settings-file")]
public class WindowLayoutTests
{
    private static MainWindow NewWindow()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        return window;
    }

    [Fact]
    public void Layout_round_trips_through_the_settings_file()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService())
        {
            WindowLayout = new WindowLayout
            {
                X = 120, Y = 60, Width = 1400, Height = 900, Maximized = true, InspectorWidth = 512,
            },
        };

        var restored = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        restored.ApplySettings(vm.CaptureSettings());

        Assert.NotNull(restored.WindowLayout);
        Assert.Equal(120, restored.WindowLayout!.X);
        Assert.Equal(1400, restored.WindowLayout.Width);
        Assert.True(restored.WindowLayout.Maximized);
        Assert.Equal(512, restored.WindowLayout.InspectorWidth);
    }

    /// <summary>Never saved is not the same as saved at the origin, and must not be treated as one.</summary>
    [Fact]
    public void A_first_run_has_no_stored_layout()
    {
        var vm = new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService());
        vm.ApplySettings(new AppSettings());
        Assert.Null(vm.WindowLayout);
    }

    [AvaloniaFact]
    public void A_stored_inspector_width_is_restored()
    {
        var window = NewWindow();
        window.ViewModel.WindowLayout = new WindowLayout
        {
            Width = 1200, Height = 800, InspectorWidth = 500,
        };

        window.ApplyWindowLayout();

        var inspectorColumn = window.FindControl<Grid>("EditorGrid")!.ColumnDefinitions[2];
        Assert.Equal(500, inspectorColumn.Width.Value);
    }

    /// <summary>
    /// The disconnected-monitor case, through the real window. A saved position far outside
    /// every attached screen must not be applied — the window would open where nobody can see
    /// it, which is indistinguishable from the app failing to start.
    /// </summary>
    [AvaloniaFact]
    public void A_position_on_a_monitor_that_is_gone_is_not_applied()
    {
        var window = NewWindow();
        window.ViewModel.WindowLayout = new WindowLayout
        {
            X = 40_000, Y = 40_000, Width = 1200, Height = 800,
        };

        window.ApplyWindowLayout();

        // The size is still worth keeping; it is the position that became meaningless.
        Assert.Equal(1200, window.Width);
        Assert.Equal(800, window.Height);
        Assert.True(window.Position.X < 40_000, "the off-screen position was applied verbatim");
        Assert.True(window.Position.Y < 40_000, "the off-screen position was applied verbatim");
    }

    [AvaloniaFact]
    public async Task Closing_writes_the_layout_through_the_tracked_write_mechanism()
    {
        var window = NewWindow();
        await window.LoadSettingsAsync();

        window.ViewModel.WindowLayout = null;
        window.CaptureLayoutForShutdown();
        await window.FlushPendingWritesAsync();

        // Captured, and on disk — not left in a fire-and-forget task the shutdown outruns.
        Assert.NotNull(window.ViewModel.WindowLayout);
        Assert.NotNull((await SettingsStore.LoadAsync()).Window);
    }
}
