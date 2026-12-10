using System.Diagnostics;
using System.Text;

namespace Deslopify.Llm;

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>Spawning a child process, behind an interface so tests never launch a real one.</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(
        string fileName, IReadOnlyList<string> arguments, string? stdin, CancellationToken cancellationToken);
}

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(
        string fileName, IReadOnlyList<string> arguments, string? stdin, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin is not null,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        // Prose is not ASCII, and the console's own code page is not something to rely on.
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        startInfo.StandardOutputEncoding = utf8;
        startInfo.StandardErrorEncoding = utf8;
        if (stdin is not null)
            startInfo.StandardInputEncoding = utf8;

        using var process = new Process { StartInfo = startInfo };

        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            throw new LlmTransportException($"Could not start '{fileName}': {ex.Message}", ex);
        }

        // Registered before anything is awaited, so cancelling stops the child whichever step is
        // waiting — including a write to a child that is not reading.
        using var kill = cancellationToken.Register(() => TryKill(process));

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var readOut = ReadAllAsync(process.StandardOutput, stdout, cancellationToken);
        var readErr = ReadAllAsync(process.StandardError, stderr, cancellationToken);

        try
        {
            if (stdin is not null)
                await WriteInputAsync(process, stdin, cancellationToken).ConfigureAwait(false);

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await Task.WhenAll(readOut, readErr).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancellation must actually stop the work, not just stop waiting for it.
            TryKill(process);
            throw;
        }

        // A child killed by the registration above can look as though it simply finished.
        cancellationToken.ThrowIfCancellationRequested();

        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private static async Task WriteInputAsync(Process process, string stdin, CancellationToken ct)
    {
        try
        {
            await process.StandardInput.WriteAsync(stdin.AsMemory(), ct).ConfigureAwait(false);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The child stopped reading. Its exit code and stderr say why better than a pipe error.
        }
    }

    private static async Task ReadAllAsync(StreamReader reader, StringBuilder into, CancellationToken ct)
    {
        try
        {
            into.Append(await reader.ReadToEndAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // The caller is already handling cancellation; a partial read is fine.
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException
                                      or System.ComponentModel.Win32Exception)
        {
            // Already gone, or the OS refused; nothing useful left to do.
        }
    }
}
