using System.Net;
using System.Net.Http;

namespace Deslopify.Llm.Tests;

public class OpenAiCompatibleProviderTests
{
    private static OpenAiCompatibleOptions Options(string? key = null, string baseUrl = "http://localhost:1234/v1") =>
        new() { BaseUrl = baseUrl, Model = "local-model", ApiKey = key, DisplayName = "LM Studio (local)" };

    private static LlmRequest Request() =>
        new(TestData.SampleRule, TestData.SampleFinding, "Her heart hammered as the door creaked open.", "fiction");

    [Fact]
    public async Task Happy_path_returns_a_parsed_verdict()
    {
        var handler = FakeHttpHandler.RespondingWith(TestData.ReadFixture("clean.txt"));
        using var provider = new OpenAiCompatibleProvider(Options(), handler);

        var result = await provider.CompleteAsync(Request(), CancellationToken.None);

        Assert.Equal(Verdict.Problem, result.Verdict);
        Assert.Equal(2, result.Rewrites.Count);
        Assert.Equal("local-model", result.Model);
        Assert.Equal("LM Studio (local)", result.ProviderName);
    }

    [Fact]
    public async Task Request_posts_to_chat_completions_with_both_messages()
    {
        var handler = FakeHttpHandler.RespondingWith(TestData.ReadFixture("clean.txt"));
        using var provider = new OpenAiCompatibleProvider(Options(), handler);
        await provider.CompleteAsync(Request(), CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://localhost:1234/v1/chat/completions", request.RequestUri!.ToString());

        var body = handler.Bodies[0];
        Assert.Contains("\"model\":\"local-model\"", body);
        Assert.Contains("\"role\":\"system\"", body);
        Assert.Contains("\"role\":\"user\"", body);
        Assert.Contains("Her heart hammered", body);
    }

    [Fact]
    public async Task No_api_key_means_no_authorization_header()
    {
        var handler = FakeHttpHandler.RespondingWith(TestData.ReadFixture("clean.txt"));
        using var provider = new OpenAiCompatibleProvider(Options(key: null), handler);
        await provider.CompleteAsync(Request(), CancellationToken.None);

        Assert.Null(handler.Requests[0].Headers.Authorization);
    }

    [Fact]
    public async Task An_api_key_is_sent_as_a_bearer_token()
    {
        var handler = FakeHttpHandler.RespondingWith(TestData.ReadFixture("clean.txt"));
        using var provider = new OpenAiCompatibleProvider(Options(key: "sk-secret"), handler);
        await provider.CompleteAsync(Request(), CancellationToken.None);

        var auth = handler.Requests[0].Headers.Authorization;
        Assert.Equal("Bearer", auth!.Scheme);
        Assert.Equal("sk-secret", auth.Parameter);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "API key")]
    [InlineData(HttpStatusCode.Forbidden, "API key")]
    [InlineData(HttpStatusCode.NotFound, "/v1")]
    [InlineData(HttpStatusCode.TooManyRequests, "Rate limited")]
    [InlineData(HttpStatusCode.InternalServerError, "HTTP 500")]
    public async Task Http_failures_become_actionable_transport_errors(HttpStatusCode status, string expected)
    {
        var handler = FakeHttpHandler.Failing(status);
        using var provider = new OpenAiCompatibleProvider(Options(), handler);

        var ex = await Assert.ThrowsAsync<LlmTransportException>(
            () => provider.CompleteAsync(Request(), CancellationToken.None));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public async Task An_unreachable_endpoint_becomes_a_transport_error()
    {
        var handler = FakeHttpHandler.Throwing(new HttpRequestException("Connection refused"));
        using var provider = new OpenAiCompatibleProvider(Options(), handler);

        var ex = await Assert.ThrowsAsync<LlmTransportException>(
            () => provider.CompleteAsync(Request(), CancellationToken.None));
        Assert.Contains("Connection refused", ex.Message);
        Assert.Contains("localhost:1234", ex.Message);
    }

    [Fact]
    public async Task Malformed_model_output_becomes_a_format_error_with_the_raw_text()
    {
        var raw = TestData.ReadFixture("no-json.txt");
        var handler = FakeHttpHandler.RespondingWith(raw);
        using var provider = new OpenAiCompatibleProvider(Options(), handler);

        var ex = await Assert.ThrowsAsync<LlmResponseFormatException>(
            () => provider.CompleteAsync(Request(), CancellationToken.None));
        Assert.Contains("leave it alone", ex.RawResponse);
    }

    [Fact]
    public async Task A_response_without_a_completion_message_is_a_format_error()
    {
        var handler = new FakeHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[]}""", System.Text.Encoding.UTF8, "application/json"),
        }));
        using var provider = new OpenAiCompatibleProvider(Options(), handler);

        await Assert.ThrowsAsync<LlmResponseFormatException>(
            () => provider.CompleteAsync(Request(), CancellationToken.None));
    }

    [Fact]
    public async Task Cancellation_propagates_rather_than_being_wrapped()
    {
        var handler = FakeHttpHandler.Hanging();
        using var provider = new OpenAiCompatibleProvider(Options(), handler);
        using var cts = new CancellationTokenSource();

        var call = provider.CompleteAsync(Request(), cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    [Fact]
    public async Task A_timeout_is_reported_as_an_actionable_transport_error()
    {
        var handler = FakeHttpHandler.Hanging();
        var options = Options() with { Timeout = TimeSpan.FromMilliseconds(120) };
        using var provider = new OpenAiCompatibleProvider(options, handler);

        var ex = await Assert.ThrowsAsync<LlmTransportException>(
            () => provider.CompleteAsync(Request(), CancellationToken.None));
        Assert.Contains("timed out", ex.Message);
        Assert.Contains("Settings", ex.Message);
    }

    [Fact]
    public async Task Probe_reports_reachability()
    {
        var ok = new FakeHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[]}"""),
        }));
        using var reachable = new OpenAiCompatibleProvider(Options(), ok);
        Assert.True((await reachable.ProbeAsync(CancellationToken.None)).IsAvailable);

        using var refused = new OpenAiCompatibleProvider(
            Options(), FakeHttpHandler.Throwing(new HttpRequestException("Connection refused")));
        var availability = await refused.ProbeAsync(CancellationToken.None);
        Assert.False(availability.IsAvailable);
        Assert.Contains("Could not reach", availability.Message);
    }

    [Fact]
    public async Task Probe_hits_the_models_endpoint()
    {
        var handler = new FakeHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}"),
        }));
        using var provider = new OpenAiCompatibleProvider(Options(), handler);
        await provider.ProbeAsync(CancellationToken.None);

        Assert.Equal("http://localhost:1234/v1/models", handler.Requests[0].RequestUri!.ToString());
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
    }

    /// <summary>
    /// LOCAL drives a label reading "the text does not leave your machine", and it waives the
    /// confirmation on the one action that transmits a whole manuscript. Only loopback can
    /// support either claim, so only loopback answers Local — every host below that reaches a
    /// network interface is Remote, however near it happens to be.
    /// </summary>
    [Theory]
    [InlineData("http://localhost:1234/v1", ProviderLocality.Local)]
    [InlineData("http://LocalHost:1234/v1", ProviderLocality.Local)]
    [InlineData("http://127.0.0.1:11434/v1", ProviderLocality.Local)]
    [InlineData("http://127.0.0.53:1234/v1", ProviderLocality.Local)]
    [InlineData("http://[::1]:1234/v1", ProviderLocality.Local)]
    // mDNS. Resolves to a machine on the LAN — possibly this one, possibly a colleague's,
    // possibly whoever claimed the name first. "Possibly" is not a privacy guarantee.
    [InlineData("http://studio.local:1234/v1", ProviderLocality.Remote)]
    // A LAN box. Real traffic on a real wire, and the writer is entitled to be asked.
    [InlineData("http://192.168.1.40:1234/v1", ProviderLocality.Remote)]
    [InlineData("http://10.0.0.7:11434/v1", ProviderLocality.Remote)]
    // A wildcard BIND address, not a destination: what connecting to it does is the platform's
    // business, and a privacy claim resting on that is not a claim.
    [InlineData("http://0.0.0.0:1234/v1", ProviderLocality.Remote)]
    [InlineData("https://openrouter.ai/api/v1", ProviderLocality.Remote)]
    [InlineData("https://api.anthropic.com/v1", ProviderLocality.Remote)]
    [InlineData("not a url", ProviderLocality.Remote)]
    public void Locality_is_derived_from_the_host(string baseUrl, ProviderLocality expected) =>
        Assert.Equal(expected, OpenAiCompatibleProvider.LocalityOf(baseUrl));

    [Fact]
    public void A_blank_base_url_is_rejected_at_construction() =>
        Assert.Throws<ArgumentException>(() =>
            new OpenAiCompatibleProvider(new OpenAiCompatibleOptions { BaseUrl = "  ", Model = "m" }));

    [Fact]
    public async Task Base_urls_with_a_trailing_slash_do_not_double_up()
    {
        var handler = FakeHttpHandler.RespondingWith(TestData.ReadFixture("clean.txt"));
        using var provider = new OpenAiCompatibleProvider(
            Options(baseUrl: "http://localhost:1234/v1/"), handler);
        await provider.CompleteAsync(Request(), CancellationToken.None);

        Assert.Equal("http://localhost:1234/v1/chat/completions", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public void Every_preset_is_self_consistent()
    {
        foreach (var preset in ProviderPreset.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(preset.Hint));
            if (preset.Kind is ProviderKind.Custom or ProviderKind.ClaudeCli)
                continue;

            Assert.False(string.IsNullOrWhiteSpace(preset.BaseUrl));
            Assert.False(string.IsNullOrWhiteSpace(preset.SuggestedModel));
            // Remote presets must require a key; local ones must not.
            var expectsKey = OpenAiCompatibleProvider.LocalityOf(preset.BaseUrl) == ProviderLocality.Remote;
            Assert.Equal(expectsKey, preset.NeedsApiKey);
        }
    }
}
