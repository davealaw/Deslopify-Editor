namespace Deslopify.Llm.Tests;

/// <summary>
/// The CLI provider, driven through a fake process runner — these tests never spawn the
/// real `claude` binary and never make a network call.
/// </summary>
public class ClaudeCliProviderTests
{
    private sealed class FakeRunner(Func<IReadOnlyList<string>, ProcessResult> respond) : IProcessRunner
    {
        internal List<IReadOnlyList<string>> Invocations { get; } = [];
        internal List<string?> Inputs { get; } = [];
        internal int CancelledCount { get; private set; }

        public Task<ProcessResult> RunAsync(
            string fileName, IReadOnlyList<string> arguments, string? stdin, CancellationToken cancellationToken)
        {
            Invocations.Add(arguments);
            Inputs.Add(stdin);
            if (cancellationToken.IsCancellationRequested)
            {
                CancelledCount++;
                return Task.FromCanceled<ProcessResult>(cancellationToken);
            }
            return Task.FromResult(respond(arguments));
        }
    }

    private static ProcessResult Ok(string stdout) => new(0, stdout, string.Empty);

    private static string Envelope(string assistantText) =>
        $$"""{"type":"result","subtype":"success","is_error":false,"result":{{System.Text.Json.JsonSerializer.Serialize(assistantText)}}}""";

    private static LlmRequest Request() =>
        new(TestData.SampleRule, TestData.SampleFinding, "Her heart hammered as the door creaked open.", "fiction");

    [Fact]
    public async Task Completion_unwraps_the_cli_envelope_and_parses()
    {
        var runner = new FakeRunner(_ => Ok(Envelope(TestData.ReadFixture("clean.txt"))));
        var provider = new ClaudeCliProvider(runner);

        var result = await provider.CompleteAsync(Request(), CancellationToken.None);

        Assert.Equal(Verdict.Problem, result.Verdict);
        Assert.Equal(2, result.Rewrites.Count);
        Assert.Equal("Claude Code CLI", result.ProviderName);
    }

    [Fact]
    public async Task Completion_uses_the_documented_flags()
    {
        var runner = new FakeRunner(_ => Ok(Envelope(TestData.ReadFixture("clean.txt"))));
        await new ClaudeCliProvider(runner).CompleteAsync(Request(), CancellationToken.None);

        var args = Assert.Single(runner.Invocations);
        Assert.Equal("-p", args[0]);
        Assert.Contains("--output-format", args);
        Assert.Equal("json", args[args.ToList().IndexOf("--output-format") + 1]);
        // The prompt goes in on stdin, carries both halves, and never appears on the command
        // line: Windows caps that at 32k characters and every platform lists it to other users.
        var input = Assert.Single(runner.Inputs)!;
        Assert.Contains("verdict", input);
        Assert.Contains("Her heart hammered", input);
        Assert.DoesNotContain(args, a => a.Contains("Her heart hammered", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Probe_reports_the_version_when_the_cli_is_present()
    {
        var runner = new FakeRunner(_ => Ok("2.1.220 (Claude Code)"));
        var availability = await new ClaudeCliProvider(runner).ProbeAsync(CancellationToken.None);

        Assert.True(availability.IsAvailable);
        Assert.Contains("2.1.220", availability.Message);
        Assert.Equal(["--version"], runner.Invocations[0]);
    }

    [Fact]
    public async Task A_missing_cli_reports_unavailable_with_actionable_text()
    {
        var runner = new FakeRunner(_ => throw new LlmTransportException("Could not start 'claude'"));
        var availability = await new ClaudeCliProvider(runner).ProbeAsync(CancellationToken.None);

        Assert.False(availability.IsAvailable);
        Assert.Contains("not found on PATH", availability.Message);
        Assert.Contains("LM Studio", availability.Message);   // points at a working alternative
        // The likeliest cause when the same command works in a terminal.
        Assert.Contains("Finder", availability.Message);
    }

    [Fact]
    public async Task A_cli_that_cannot_be_started_explains_the_path_difference()
    {
        var runner = new FakeRunner(_ => throw new LlmTransportException("Could not start 'claude': no such file"));

        var ex = await Assert.ThrowsAsync<LlmTransportException>(
            () => new ClaudeCliProvider(runner).CompleteAsync(Request(), CancellationToken.None));

        Assert.Contains("not on this app's PATH", ex.Message);
        Assert.Contains("which claude", ex.Message);
    }

    [Fact]
    public async Task An_unauthenticated_cli_reports_unavailable_with_sign_in_guidance()
    {
        var runner = new FakeRunner(_ => new ProcessResult(1, string.Empty, "Invalid API key · Please run /login"));
        var availability = await new ClaudeCliProvider(runner).ProbeAsync(CancellationToken.None);

        Assert.False(availability.IsAvailable);
        Assert.Contains("sign in", availability.Message);
        Assert.Contains("Invalid API key", availability.Message);
    }

    [Fact]
    public async Task Probing_never_throws_so_startup_cannot_fail()
    {
        var runner = new FakeRunner(_ => throw new LlmTransportException("boom"));
        var availability = await new ClaudeCliProvider(runner).ProbeAsync(CancellationToken.None);
        Assert.False(availability.IsAvailable);
    }

    [Fact]
    public async Task A_nonzero_exit_during_completion_becomes_a_transport_error()
    {
        var runner = new FakeRunner(_ => new ProcessResult(2, string.Empty, "usage limit reached"));
        var ex = await Assert.ThrowsAsync<LlmTransportException>(
            () => new ClaudeCliProvider(runner).CompleteAsync(Request(), CancellationToken.None));

        Assert.Contains("exited with 2", ex.Message);
        Assert.Contains("usage limit", ex.Message);
    }

    [Fact]
    public async Task An_error_envelope_becomes_a_transport_error()
    {
        var runner = new FakeRunner(_ => Ok("""{"type":"result","is_error":true,"result":"Credit balance too low"}"""));
        var ex = await Assert.ThrowsAsync<LlmTransportException>(
            () => new ClaudeCliProvider(runner).CompleteAsync(Request(), CancellationToken.None));

        Assert.Contains("Credit balance too low", ex.Message);
    }

    /// <summary>
    /// The real failure shape, and the one that made every CLI feature report the same
    /// useless error: the CLI exits NON-ZERO *and* explains itself in the JSON envelope on
    /// stdout. Reading the exit code first produced "exited with 1" plus a wall of JSON
    /// truncated before the sentence that mattered.
    /// </summary>
    [Fact]
    public async Task A_failure_reported_in_the_envelope_beats_the_exit_code()
    {
        const string envelope = """
            {"is_error":true,"duration_api_ms":0,"num_turns":1,"stop_reason":"stop_sequence",
             "session_id":"39f30ec2","total_cost_usd":0,"usage":{"input_tokens":0},
             "subtype":"success","api_error_status":401,
             "result":"Failed to authenticate. API Error: 401 OAuth access token has expired. Re-authenticate to continue.",
             "type":"result"}
            """;
        var runner = new FakeRunner(_ => new ProcessResult(1, envelope, string.Empty));

        var ex = await Assert.ThrowsAsync<LlmTransportException>(
            () => new ClaudeCliProvider(runner).CompleteAsync(Request(), CancellationToken.None));

        Assert.Contains("OAuth access token has expired", ex.Message);
        Assert.DoesNotContain("exited with 1", ex.Message);
        // Auth expiry is fixed in a terminal, so the message says so.
        Assert.Contains("sign in again", ex.Message);
    }

    [Fact]
    public async Task A_nonzero_exit_with_no_explanation_still_says_something_useful()
    {
        var runner = new FakeRunner(_ => new ProcessResult(3, string.Empty, string.Empty));

        var ex = await Assert.ThrowsAsync<LlmTransportException>(
            () => new ClaudeCliProvider(runner).CompleteAsync(Request(), CancellationToken.None));

        Assert.Contains("exited with 3", ex.Message);
        Assert.Contains("no explanation", ex.Message);
    }

    /// <summary>
    /// `--version` exits 0 with an expired token, so a probe that stopped there reported
    /// "Ready" while every real call failed. Test connection has to make one real call.
    /// </summary>
    [Fact]
    public async Task Probe_catches_an_expired_session_that_the_version_check_cannot_see()
    {
        var runner = new FakeRunner(args => args[0] == "--version"
            ? Ok("2.1.220 (Claude Code)")
            : new ProcessResult(1,
                """{"is_error":true,"result":"Failed to authenticate. API Error: 401 OAuth access token has expired."}""",
                string.Empty));

        var availability = await new ClaudeCliProvider(runner).ProbeAsync(CancellationToken.None);

        Assert.False(availability.IsAvailable);
        Assert.Contains("2.1.220", availability.Message);        // the CLI is there
        Assert.Contains("expired", availability.Message);        // but it cannot answer
        Assert.Contains("sign in again", availability.Message);
        Assert.Equal(["--version"], runner.Invocations[0]);
        Assert.Equal("-p", runner.Invocations[1][0]);
    }

    [Fact]
    public async Task Probe_reports_signed_in_when_the_test_call_answers()
    {
        var runner = new FakeRunner(args => args[0] == "--version"
            ? Ok("2.1.220 (Claude Code)")
            : Ok(Envelope("OK")));

        var availability = await new ClaudeCliProvider(runner).ProbeAsync(CancellationToken.None);

        Assert.True(availability.IsAvailable);
        Assert.Contains("signed in", availability.Message);
        Assert.Equal(2, runner.Invocations.Count);
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        var runner = new FakeRunner(_ => Ok(Envelope("{}")));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new ClaudeCliProvider(runner).CompleteAsync(Request(), cts.Token));
        Assert.Equal(1, runner.CancelledCount);
    }

    [Fact]
    public void The_cli_is_remote_because_it_reaches_anthropic() =>
        Assert.Equal(ProviderLocality.Remote, new ClaudeCliProvider(new FakeRunner(_ => Ok(""))).Locality);

    [Theory]
    [InlineData("""{"result":"{\"verdict\":\"problem\"}"}""", "verdict")]
    [InlineData("""[{"type":"x"},{"result":"{\"verdict\":\"problem\"}"}]""", "verdict")]
    [InlineData("""{"verdict":"problem"}""", "verdict")]
    public void Envelope_extraction_tolerates_shape_variation(string stdout, string expectedSubstring) =>
        Assert.Contains(expectedSubstring, ClaudeCliProvider.ExtractResultText(stdout));

    [Fact]
    public void Empty_cli_output_is_a_format_error() =>
        Assert.Throws<LlmResponseFormatException>(() => ClaudeCliProvider.ExtractResultText("   "));

    [Fact]
    public void Non_json_stdout_falls_through_to_the_tolerant_parser()
    {
        // A CLI format change should degrade, not break.
        const string stdout = """Here you go: {"verdict":"borderline","reasoning":"hmm"}""";
        Assert.Equal(stdout, ClaudeCliProvider.ExtractResultText(stdout));
        Assert.Equal(Verdict.Borderline, LlmResponseParser.Parse(stdout, "p", "m").Verdict);
    }

    /// <summary>
    /// The text under review is not trusted and the job is text generation, so neither a real
    /// call nor the probe may run with tools, MCP servers, hooks or project instructions.
    /// </summary>
    [Fact]
    public async Task Every_model_call_runs_without_tools_or_customizations()
    {
        var runner = new FakeRunner(args => args[0] == "--version"
            ? Ok("2.1.220 (Claude Code)")
            : Ok(Envelope(TestData.ReadFixture("clean.txt"))));
        var provider = new ClaudeCliProvider(runner);

        await provider.ProbeAsync(CancellationToken.None);
        await provider.CompleteAsync(Request(), CancellationToken.None);

        var calls = runner.Invocations.Where(a => a[0] == "-p").ToList();
        Assert.Equal(2, calls.Count);
        Assert.All(calls, args =>
        {
            var tools = args.ToList().IndexOf("--tools");
            Assert.True(tools >= 0);
            Assert.Equal(string.Empty, args[tools + 1]);
            Assert.Contains("--strict-mcp-config", args);
            Assert.Contains("--safe-mode", args);
        });
    }
}
