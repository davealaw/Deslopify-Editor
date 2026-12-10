using System.Collections.Concurrent;
using Deslopify.App.Services;

namespace Deslopify.App.Tests;

/// <summary>
/// A write started on a UI thread must finish without that thread.
///
/// The test run stalled on this: a settings save began on a test's dispatcher, finished
/// writing, and then asked that dispatcher to close the file. The test was over, nothing ran
/// the continuation, and the write lock was never released.
///
/// Not run alongside anything else: if another save held the lock, this one would queue,
/// resume on the thread pool, and pass whether or not the code was right.
/// </summary>
[CollectionDefinition(nameof(AbandonedContextTests), DisableParallelization = true)]
[Collection(nameof(AbandonedContextTests))]
public class AbandonedContextTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-abandoned").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    /// <summary>A thread that has stopped running its queue.</summary>
    private sealed class Abandoned : SynchronizationContext
    {
        public ConcurrentQueue<(SendOrPostCallback Callback, object? State)> Posted { get; } = new();

        public override void Post(SendOrPostCallback d, object? state) => Posted.Enqueue((d, state));
    }

    private static async Task AssertFinishesWithoutItsContext(Func<Task> write)
    {
        var abandoned = new Abandoned();
        var previous = SynchronizationContext.Current;
        Task task;

        SynchronizationContext.SetSynchronizationContext(abandoned);
        try
        {
            task = write();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!task.IsCompleted && abandoned.Posted.IsEmpty && DateTime.UtcNow < deadline)
            Thread.Sleep(5);

        var asked = !abandoned.Posted.IsEmpty;

        // Let a failing write finish anyway, so it does not take the other tests with it.
        while (!task.IsCompleted && DateTime.UtcNow < deadline.AddSeconds(5))
        {
            while (abandoned.Posted.TryDequeue(out var posted))
                posted.Callback(posted.State);
            Thread.Sleep(5);
        }

        Assert.False(asked, "the write tried to resume on the thread that started it");
        await task;
    }

    [Fact]
    public Task A_settings_save_does_not_need_the_thread_that_started_it() =>
        AssertFinishesWithoutItsContext(() => SettingsStore.SaveAsync(new AppSettings()));

    [Fact]
    public Task A_sidecar_save_does_not_need_the_thread_that_started_it() =>
        AssertFinishesWithoutItsContext(() => DismissalStore.SaveAsync(
            Path.Combine(_dir, "chapter.txt"), [new DismissalKey("rule", "text", 0)], []));
}
