using System.Reflection;
using Avalonia.Headless.XUnit;
using Deslopify.App.Services;
using Deslopify.App.ViewModels;
using Xunit.v3;

namespace Deslopify.App.Tests;

/// <summary>
/// Proves <see cref="CloseTestWindowsAttribute"/> does what the rest of the suite now relies
/// on: it finds the windows THIS test opened, and a window it has torn down writes nothing.
/// </summary>
[Collection("settings-file")]
public class TestWindowCleanupTests
{
    private static MainWindow NewWindow()
    {
        var window = new MainWindow(new MainViewModel(new AnalysisService(), new FakeLlmProvider().AsService()));
        window.Show();
        return window;
    }

    [AvaloniaFact]
    public void Teardown_closes_every_window_the_test_opened()
    {
        var first = NewWindow();
        var second = NewWindow();

        new CloseTestWindowsAttribute().After(
            MethodBase.GetCurrentMethod() as MethodInfo ?? throw new InvalidOperationException(),
            (IXunitTest)TestContext.Current.Test!);

        Assert.False(first.IsVisible);
        Assert.False(second.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_torn_down_window_never_writes_settings_again()
    {
        await SettingsStore.SaveAsync(new AppSettings());
        var before = await File.ReadAllTextAsync(SettingsStore.FilePath);

        var window = NewWindow();
        window.CloseForTestTeardown();

        // A preference change would normally queue a save at once.
        window.ViewModel.Theme = AppTheme.Dark;
        await window.FlushPendingWritesAsync();

        Assert.Equal(before, await File.ReadAllTextAsync(SettingsStore.FilePath));
    }
}
