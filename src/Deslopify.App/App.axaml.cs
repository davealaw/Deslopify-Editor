using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Deslopify.App;

public partial class App : Application
{
    public override void Initialize()
    {
        // Two separate things name the app on macOS and both defaulted to Avalonia's.
        // This one is the menu-bar title, which comes from Application.Name and NOT from
        // the bundle's CFBundleName — a correctly named bundle still said "Avalonia
        // Application" until this was set.
        Name = AppInfo.MenuBarName;

        AvaloniaXamlLoader.Load(this);

        // The other one: without a menu of our own, Avalonia installs a default app menu
        // whose sole item is "About Avalonia", pointing at Avalonia's own about box.
        // macOS adds Services/Hide/Quit around whatever we put here.
        NativeMenu.SetMenu(this, BuildAppMenu());
    }

    /// <summary>
    /// The macOS application menu — the bold one under the Apple menu. Built in code so its
    /// text comes from <see cref="AppInfo"/> rather than being spelled out a second time,
    /// and so a test can read it back.
    /// </summary>
    internal NativeMenu BuildAppMenu()
    {
        var about = new NativeMenuItem($"About {AppInfo.DisplayName}");
        about.Click += (_, _) => ShowAbout();

        return new NativeMenu { Items = { about } };
    }

    private void ShowAbout()
    {
        var about = new AboutWindow();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
            about.ShowDialog(owner);
        else
            about.Show();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;

            // Restore saved preferences once the window is up. The comment used to say a
            // failure here "must not stop the app from opening" — but the handler is
            // `async void`, so anything thrown out of it was an unhandled exception on the
            // thread pool and did exactly that. The catch is what makes the claim true.
            window.Opened += async (_, _) =>
            {
                try
                {
                    await window.LoadSettingsAsync();
                }
                catch (Exception ex)
                {
                    window.ViewModel.StatusText =
                        $"⚠ Saved preferences could not be loaded — {ex.Message}. Defaults are in use.";
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
