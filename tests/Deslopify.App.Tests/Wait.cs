using Avalonia.Headless;
using Avalonia.Threading;

namespace Deslopify.App.Tests;

/// <summary>
/// Waits for a condition, and fails if it never arrives.
///
/// Not the same thing as sleeping. A fixed delay passes whenever the machine happens to be
/// fast enough, which is how a real race — preference writes still in flight at shutdown —
/// sat behind four hundred milliseconds of Task.Delay in this suite and looked tested. This
/// waits only as long as it must, and reports a failure rather than a slow pass when the
/// condition never becomes true.
///
/// Prefer awaiting the operation itself where there is a handle for it
/// (<c>MainWindow.FlushPendingWritesAsync</c>). This is for the fire-and-forget paths a key
/// press goes down, where there is nothing to await.
/// </summary>
internal static class Wait
{
    public static void Until(Func<bool> condition, string what, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new Xunit.Sdk.XunitException($"Timed out after {timeoutMs}ms waiting for: {what}");

            // Let the headless dispatcher run the continuations the condition depends on.
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(5);
        }
    }
}
