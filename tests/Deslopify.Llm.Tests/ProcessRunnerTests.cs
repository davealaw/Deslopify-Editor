namespace Deslopify.Llm.Tests;

/// <summary>The real runner against a real shell: stdin carries a whole manuscript now.</summary>
public class ProcessRunnerTests
{
    [Fact]
    public async Task Text_written_to_stdin_reaches_the_child_intact()
    {
        if (OperatingSystem.IsWindows())
            return;

        const string text = "“Café” — she said…";
        var result = await new ProcessRunner().RunAsync("/bin/cat", [], text, CancellationToken.None);

        Assert.Equal(text, result.StandardOutput);
    }

    [Fact]
    public async Task A_child_that_exits_without_reading_still_reports_its_own_failure()
    {
        if (OperatingSystem.IsWindows())
            return;

        var result = await new ProcessRunner().RunAsync(
            "/bin/sh", ["-c", "echo bad-flag >&2; exit 3"], new string('x', 4_000_000), CancellationToken.None);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("bad-flag", result.StandardError);
    }

    [Fact]
    public async Task Cancelling_while_stdin_is_still_being_written_kills_the_child()
    {
        if (OperatingSystem.IsWindows())
            return;

        var pidFile = Path.GetTempFileName();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            // Never reads stdin, so the pipe fills and the write is what is waiting.
            var run = new ProcessRunner().RunAsync(
                "/bin/sh", ["-c", $"echo $$ > '{pidFile}'; exec sleep 60"],
                new string('x', 4_000_000), cts.Token);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => run.WaitAsync(TimeSpan.FromSeconds(20)));

            var pid = int.Parse(File.ReadAllText(pidFile).Trim());
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (IsAlive(pid) && DateTime.UtcNow < deadline)
                await Task.Delay(50);
            Assert.False(IsAlive(pid));
        }
        finally
        {
            File.Delete(pidFile);
        }
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
