using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Deslopify.App;
using Xunit;
using Xunit.v3;

[assembly: Deslopify.App.Tests.CloseTestWindows]

namespace Deslopify.App.Tests;

/// <summary>
/// Closes every window a test opened when that test ends, for every test in the assembly.
///
/// The headless session runs all tests on ONE UI thread, interleaving test classes at their
/// awaits, so a window a test never closed lived on into the tests after it. Its debounced
/// layout save then fired whenever it fired — on the Linux runner, after a restart test had
/// cleared the recent-files list, putting chapter.txt back. Tests that write and then read
/// settings.json were exposed to every window any other test had left behind.
///
/// Like <see cref="TestStorageIsolation"/> this is assembly-wide rather than a helper, because
/// a new test that forgets to call a helper is the case it has to cover. Windows are recorded
/// against the test that OPENED them (<see cref="TestContext"/> flows into Show()), so closing
/// one test's windows never touches a test still running in parallel.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class CloseTestWindowsAttribute : BeforeAfterTestAttribute
{
    private static readonly ConcurrentDictionary<string, ConcurrentQueue<MainWindow>> Opened = new();

    /// <summary>How many windows teardown has closed. Lets a test prove the hook ran.</summary>
    internal static int ClosedCount;

    [ModuleInitializer]
    internal static void Register() =>
        Window.WindowOpenedEvent.AddClassHandler<MainWindow>((window, _) =>
        {
            // A window opened outside any test would have nobody to close it: fail loudly.
            var test = TestContext.Current.Test
                ?? throw new InvalidOperationException("A MainWindow was opened outside a test.");
            Opened.GetOrAdd(test.UniqueID, _ => new()).Enqueue(window);
        }, handledEventsToo: true);

    public override void After(MethodInfo methodUnderTest, IXunitTest test)
    {
        if (!Opened.TryRemove(test.UniqueID, out var windows))
            return;

        foreach (var window in windows)
        {
            if (!window.IsVisible)
                continue;
            window.CloseForTestTeardown();
            Interlocked.Increment(ref ClosedCount);
        }
    }
}
