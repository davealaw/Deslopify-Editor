using Deslopify.App;

namespace Deslopify.App.Tests;

internal static class WindowLifetime
{
    /// <summary>
    /// Ends a session the way quitting does, for tests that model a RESTART.
    ///
    /// Flushing alone is not quitting. A window left open keeps its debounced layout save
    /// armed, and on the Linux CI runner that save fired AFTER the next "session" had cleared
    /// the recent-files list — writing the first window's list, chapter.txt and all, back over
    /// the cleared file. A real restart has no such survivor, so neither may the test.
    /// </summary>
    public static async Task QuitAsync(this MainWindow window)
    {
        window.CaptureLayoutForShutdown(); // stops the debounce timer, queues what it held
        await window.FlushPendingWritesAsync();
        window.Discarding().Close();
        await window.FlushPendingWritesAsync();

        if (window.IsVisible)
            throw new InvalidOperationException("The window did not close; the restart is not real.");
    }
}
