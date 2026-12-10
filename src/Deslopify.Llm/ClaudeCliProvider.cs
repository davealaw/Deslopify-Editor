using System.Text.Json;

namespace Deslopify.Llm;

/// <summary>
/// Uses the user's existing Claude plan through the `claude` CLI (SPEC §9.2) — no API key
/// and no per-token cost. Presence and auth are feature-detected via ProbeAsync so an
/// absent CLI reports actionable guidance instead of failing at call time.
/// </summary>
public sealed class ClaudeCliProvider(
    IProcessRunner? runner = null,
    string executable = "claude",
    TimeSpan? probeTimeout = null,
    TimeSpan? authProbeTimeout = null) : ILlmProvider
{
    private readonly IProcessRunner _runner = runner ?? new ProcessRunner();
    private readonly TimeSpan _probeTimeout = probeTimeout ?? TimeSpan.FromSeconds(10);

    /// <summary>Longer than the version check: this one waits on a real (tiny) round trip.</summary>
    private readonly TimeSpan _authProbeTimeout = authProbeTimeout ?? TimeSpan.FromSeconds(90);

    /// <summary>
    /// The text under review is not trusted and the job is only to write a reply: no tools, no
    /// MCP servers, and none of the user's hooks, plugins or instruction files. The prompt is
    /// not here — it goes in on stdin, off the command line.
    /// </summary>
    private static readonly string[] CallArguments =
        ["-p", "--output-format", "json", "--safe-mode", "--strict-mcp-config", "--tools", ""];

    public string Name => "Claude Code CLI";

    public string Model => "claude (plan default)";

    /// <summary>The CLI reaches Anthropic, so text does leave the machine (SPEC §9.4).</summary>
    public ProviderLocality Locality => ProviderLocality.Remote;

    /// <summary>
    /// Presence AND auth (SPEC §9.2). `--version` alone is not enough: it exits 0 with an
    /// expired token, so a probe that stopped there would report "Ready" while every real
    /// call failed. The second step is a one-word completion, which is the only way to learn
    /// whether the plan session is still signed in.
    /// </summary>
    public async Task<ProviderAvailability> ProbeAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_probeTimeout);

        string version;
        try
        {
            var result = await _runner.RunAsync(executable, ["--version"], null, timeout.Token)
                .ConfigureAwait(false);

            if (result.ExitCode != 0)
            {
                return ProviderAvailability.Unavailable(
                    $"`{executable} --version` exited with {result.ExitCode}. "
                    + Describe(result) + " Run `claude` once in a terminal to sign in.");
            }

            version = result.StandardOutput.Trim();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ProviderAvailability.Unavailable(
                $"`{executable} --version` did not answer within {_probeTimeout.TotalSeconds:0}s.");
        }
        catch (LlmTransportException)
        {
            // Worth spelling out: launched from Finder, this app's PATH is the launcher's,
            // not a login shell's, so a working terminal install can still be unreachable.
            return ProviderAvailability.Unavailable(
                "Claude Code CLI not found on PATH. Note that an app launched from Finder does not "
                + "inherit your terminal's PATH, so a `claude` under ~/.local/bin can be invisible "
                + "here. Install it, or choose an OpenAI-compatible provider such as LM Studio.");
        }

        var found = string.IsNullOrEmpty(version) ? "Claude Code CLI found." : $"Claude Code CLI {version}";

        using var authTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        authTimeout.CancelAfter(_authProbeTimeout);

        try
        {
            var result = await _runner
                .RunAsync(executable, CallArguments, "Reply with the single word OK.", authTimeout.Token)
                .ConfigureAwait(false);

            // Same reading order as a real call: the envelope's own message, not the exit code.
            if (FailureMessage(result) is { } failure)
                return ProviderAvailability.Unavailable($"{found}, but the test call failed: {failure}");

            return ProviderAvailability.Available($"{found} — signed in and answering.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ProviderAvailability.Unavailable(
                $"{found}, but a one-word test call did not answer within "
                + $"{_authProbeTimeout.TotalSeconds:0}s. The CLI is slow per call; it may still work.");
        }
        catch (LlmException ex)
        {
            return ProviderAvailability.Unavailable($"{found}, but the test call failed: {ex.Message}");
        }
    }

    public async Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var completion = await CompleteRawAsync(
            new LlmPrompt(PromptBuilder.SystemPrompt, PromptBuilder.BuildUserMessage(request)),
            cancellationToken).ConfigureAwait(false);

        return LlmResponseParser.Parse(completion.Text, Name, Model);
    }

    public async Task<LlmCompletion> CompleteRawAsync(LlmPrompt prompt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        // One self-contained prompt: the CLI has no separate system-message channel here.
        var text = prompt.System + "\n\n---\n\n" + prompt.User;

        ProcessResult result;
        try
        {
            result = await _runner
                .RunAsync(executable, CallArguments, text, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (LlmTransportException ex) when (ex.Message.StartsWith("Could not start", StringComparison.Ordinal))
        {
            // A GUI app inherits the launcher's PATH, not a login shell's, so a `claude`
            // installed under ~/.local/bin can be invisible here while working in a terminal.
            throw new LlmTransportException(
                $"Could not run `{executable}`. It is not on this app's PATH — which is not the same "
                + "as your terminal's when the app is launched from Finder. Check `which claude` in a "
                + "terminal, or choose an OpenAI-compatible provider in Settings.", ex);
        }

        // Read the ENVELOPE before the exit code. The CLI reports its own failures as
        // {"is_error":true,"result":"…"} on stdout AND exits non-zero, so trusting the exit
        // code first threw away the one sentence that says what went wrong — the user got
        // "exited with 1" followed by a truncated wall of JSON that did not even reach the
        // message. Auth expiry, the most common failure, looked exactly like everything else.
        if (FailureMessage(result) is { } failure)
            throw new LlmTransportException(failure);

        return new LlmCompletion(ExtractResultText(result.StandardOutput), Name, Model);
    }

    /// <summary>
    /// The reason this invocation failed, or null when it succeeded. Prefers the CLI's own
    /// explanation; falls back to the exit code only when there is nothing better to say.
    /// </summary>
    private string? FailureMessage(ProcessResult result)
    {
        if (TryReadEnvelopeError(result.StandardOutput) is { } reported)
            return WithGuidance($"The Claude CLI reported an error: {Truncate(reported, 300)}");

        if (result.ExitCode != 0)
        {
            var detail = Describe(result);
            return WithGuidance($"`{executable} -p` exited with {result.ExitCode}. "
                                + (detail.Length == 0 ? "It gave no explanation." : detail));
        }

        return null;
    }

    /// <summary>Reads {"is_error":true,"result":"…"} out of the envelope, if that is what it is.</summary>
    internal static string? TryReadEnvelopeError(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            return null;

        try
        {
            using var document = JsonDocument.Parse(stdout);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                root = root[root.GetArrayLength() - 1];

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("is_error", out var isError)
                || isError.ValueKind != JsonValueKind.True)
                return null;

            return root.TryGetProperty("result", out var message) && message.ValueKind == JsonValueKind.String
                ? message.GetString()
                : "the CLI reported a failure without saying what it was.";
        }
        catch (JsonException)
        {
            return null;   // not the envelope; the caller falls back to the exit code
        }
    }

    /// <summary>
    /// Turns the CLI's most common failure into an instruction. An expired plan session is
    /// fixed in a terminal, not in this app, and saying so beats repeating the API's wording.
    /// </summary>
    private static string WithGuidance(string message)
    {
        string[] authTells =
            ["authenticate", "401", "oauth", "/login", "invalid api key", "expired", "log in", "sign in"];

        // An older CLI rejects the isolation flags. That is the right outcome: say how to fix it.
        if (message.Contains("unknown option", StringComparison.OrdinalIgnoreCase))
            return message + " Update Claude Code (`claude update`), then retry.";

        return authTells.Any(tell => message.Contains(tell, StringComparison.OrdinalIgnoreCase))
            ? message + " Run `claude` in a terminal and sign in again, then retry."
            : message;
    }

    /// <summary>
    /// Unwraps the CLI's JSON envelope to reach the assistant text. Defensive about the
    /// exact shape: takes `result` when present, otherwise falls back to the raw stdout so
    /// a CLI format change degrades to "let the tolerant parser try" rather than breaking.
    /// </summary>
    internal static string ExtractResultText(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
            throw new LlmResponseFormatException("The Claude CLI produced no output.", stdout ?? string.Empty);

        try
        {
            using var document = JsonDocument.Parse(stdout);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                root = root[root.GetArrayLength() - 1];   // stream-json: the last message carries the result

            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("is_error", out var isError)
                    && isError.ValueKind == JsonValueKind.True)
                {
                    var detail = root.TryGetProperty("result", out var errorText)
                        ? errorText.ToString()
                        : stdout;
                    throw new LlmTransportException(
                        WithGuidance($"The Claude CLI reported an error: {Truncate(detail, 300)}"));
                }

                foreach (var name in (string[])["result", "text", "content", "completion"])
                {
                    if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                        return value.GetString() ?? string.Empty;
                }
            }
        }
        catch (JsonException)
        {
            // Not the envelope we expected — hand the raw text to the tolerant parser.
        }

        return stdout;
    }

    private static string Describe(ProcessResult result)
    {
        var detail = string.IsNullOrWhiteSpace(result.StandardError)
            ? result.StandardOutput
            : result.StandardError;
        return string.IsNullOrWhiteSpace(detail) ? string.Empty : Truncate(detail.Trim(), 300);
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";
}
