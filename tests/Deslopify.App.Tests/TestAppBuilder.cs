using Avalonia;
using Avalonia.Headless;
using Deslopify.App;

[assembly: AvaloniaTestApplication(typeof(Deslopify.App.Tests.TestAppBuilder))]

namespace Deslopify.App.Tests;

/// <summary>Boots the real Application in a headless session so UI smoke tests can run in CI.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<global::Deslopify.App.App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
