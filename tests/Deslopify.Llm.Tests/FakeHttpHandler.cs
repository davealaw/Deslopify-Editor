using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace Deslopify.Llm.Tests;

/// <summary>
/// Stands in for the network. Every provider test goes through this — nothing in this
/// suite ever opens a socket.
/// </summary>
internal sealed class FakeHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    : HttpMessageHandler
{
    internal List<HttpRequestMessage> Requests { get; } = [];

    internal List<string> Bodies { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies.Add(request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));

        return await respond(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns a chat-completion envelope wrapping <paramref name="assistantText"/>.</summary>
    internal static FakeHttpHandler RespondingWith(string assistantText, HttpStatusCode status = HttpStatusCode.OK)
    {
        var envelope = $$"""
            {"id":"x","object":"chat.completion","choices":[
              {"index":0,"message":{"role":"assistant","content":{{System.Text.Json.JsonSerializer.Serialize(assistantText)}}},
               "finish_reason":"stop"}]}
            """;
        return new FakeHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(envelope, System.Text.Encoding.UTF8, "application/json"),
        }));
    }

    internal static FakeHttpHandler Failing(HttpStatusCode status, string body = "{}") =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        }));

    internal static FakeHttpHandler Throwing(Exception exception) =>
        new((_, _) => Task.FromException<HttpResponseMessage>(exception));

    /// <summary>Blocks until cancelled, so tests can exercise timeout and cancellation paths.</summary>
    internal static FakeHttpHandler Hanging() =>
        new(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            throw new UnreachableException();
        });
}
