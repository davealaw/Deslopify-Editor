using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Deslopify.Llm;

public sealed record OpenAiCompatibleOptions
{
    public required string BaseUrl { get; init; }
    public required string Model { get; init; }
    public string? ApiKey { get; init; }
    public string DisplayName { get; init; } = "OpenAI-compatible";
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(180);
    public double Temperature { get; init; } = 0.4;
}

/// <summary>
/// One hand-rolled client for every OpenAI-compatible endpoint (SPEC §9.2): LM Studio,
/// Ollama, OpenRouter, Anthropic's compat endpoint, or any custom URL. No vendor SDK.
/// </summary>
public sealed class OpenAiCompatibleProvider : ILlmProvider, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly OpenAiCompatibleOptions _options;

    public OpenAiCompatibleProvider(OpenAiCompatibleOptions options, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.BaseUrl))
            throw new ArgumentException("A base URL is required.", nameof(options));

        _options = options;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = options.Timeout;

        if (!string.IsNullOrWhiteSpace(options.ApiKey))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
    }

    public string Name => _options.DisplayName;

    public string Model => _options.Model;

    public ProviderLocality Locality => LocalityOf(_options.BaseUrl);

    /// <summary>
    /// LOOPBACK ONLY (SPEC §9.4): 127.0.0.0/8, ::1, and the name "localhost".
    ///
    /// The label this drives says the text "does not leave your machine", and it also decides
    /// whether the whole-chapter send asks for confirmation at all. Both claims are false the
    /// moment the request reaches a network interface, so the test has to be the one that
    /// means "the kernel never puts this on a wire".
    ///
    /// Two host shapes used to qualify and no longer do:
    ///
    /// - <c>*.local</c> is mDNS. It resolves to some machine on the LAN, quite possibly this
    ///   one, but "quite possibly" is not a privacy guarantee: the writer's manuscript crosses
    ///   the network to a box they may not own, over a name anyone on that network can claim.
    /// - <c>0.0.0.0</c> is a wildcard BIND address, not a destination. What connecting to it
    ///   does is platform-dependent, and a privacy claim resting on that is not a claim.
    ///
    /// A LAN endpoint still works exactly as before. It is labelled REMOTE and asks before
    /// sending a chapter, which is the honest description of what it is.
    /// </summary>
    public static ProviderLocality LocalityOf(string baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback
            ? ProviderLocality.Local
            : ProviderLocality.Remote;   // unparseable means assume the worst

    public async Task<ProviderAvailability> ProbeAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(Combine(_options.BaseUrl, "models"), cancellationToken)
                .ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
                return ProviderAvailability.Available($"Reachable at {_options.BaseUrl}.");

            return response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? ProviderAvailability.Unavailable("The endpoint rejected the API key (HTTP "
                    + (int)response.StatusCode + "). Check the key in Settings.")
                : ProviderAvailability.Unavailable(
                    $"The endpoint answered HTTP {(int)response.StatusCode} at {_options.BaseUrl}.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ProviderAvailability.Unavailable(
                $"No response within {_options.Timeout.TotalSeconds:0}s. Is the server running?");
        }
        catch (HttpRequestException ex)
        {
            return ProviderAvailability.Unavailable(
                $"Could not reach {_options.BaseUrl} — {ex.Message}");
        }
    }

    public async Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var completion = await CompleteRawAsync(
            new LlmPrompt(PromptBuilder.SystemPrompt, PromptBuilder.BuildUserMessage(request)),
            cancellationToken).ConfigureAwait(false);

        return LlmResponseParser.Parse(completion.Text, Name, _options.Model);
    }

    public async Task<LlmCompletion> CompleteRawAsync(LlmPrompt prompt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        var payload = new
        {
            model = _options.Model,
            temperature = _options.Temperature,
            messages = new object[]
            {
                new { role = "system", content = prompt.System },
                new { role = "user", content = prompt.User },
            },
        };

        using var content = new StringContent(
            JsonSerializer.Serialize(payload, Json), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsync(Combine(_options.BaseUrl, "chat/completions"), content, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;   // the user cancelled; let it propagate untouched
        }
        catch (OperationCanceledException ex)
        {
            throw new LlmTransportException(
                $"The request timed out after {_options.Timeout.TotalSeconds:0}s. "
                + "Local models can be slow — raise the timeout in Settings, or try a smaller model.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmTransportException($"Could not reach {_options.BaseUrl} — {ex.Message}", ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                throw new LlmTransportException(DescribeFailure(response.StatusCode, body));

            return new LlmCompletion(ExtractMessageContent(body), Name, _options.Model);
        }
    }

    private string DescribeFailure(HttpStatusCode status, string body)
    {
        var detail = Truncate(body, 300);
        return status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                $"The endpoint rejected the API key (HTTP {(int)status}). Check the key in Settings.",
            HttpStatusCode.NotFound =>
                $"No chat endpoint at {_options.BaseUrl}. The base URL usually ends in /v1.",
            HttpStatusCode.TooManyRequests =>
                "Rate limited by the provider (HTTP 429). Wait a moment and try again.",
            _ => $"The endpoint returned HTTP {(int)status}. {detail}".TrimEnd(),
        };
    }

    /// <summary>Digs the assistant text out of an OpenAI-shaped completion envelope.</summary>
    private static string ExtractMessageContent(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("choices", out var choices)
                && choices.ValueKind == JsonValueKind.Array
                && choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("message", out var message)
                    && message.TryGetProperty("content", out var contentElement)
                    && contentElement.ValueKind == JsonValueKind.String)
                {
                    return contentElement.GetString() ?? string.Empty;
                }

                // Some servers answer in the legacy completion shape.
                if (first.TryGetProperty("text", out var textElement)
                    && textElement.ValueKind == JsonValueKind.String)
                {
                    return textElement.GetString() ?? string.Empty;
                }
            }

            if (document.RootElement.TryGetProperty("error", out var error))
                throw new LlmTransportException($"The endpoint reported an error: {Truncate(error.ToString(), 300)}");
        }
        catch (JsonException ex)
        {
            throw new LlmResponseFormatException(
                $"The endpoint's response was not valid JSON: {ex.Message}", body);
        }

        throw new LlmResponseFormatException(
            "The endpoint's response did not contain a completion message.", body);
    }

    private static string Combine(string baseUrl, string path) =>
        $"{baseUrl.TrimEnd('/')}/{path}";

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";

    /// <summary>Disposes our client; an injected handler is left alive for its owner (tests reuse it).</summary>
    public void Dispose() => _http.Dispose();
}
