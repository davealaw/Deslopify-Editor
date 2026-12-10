using Deslopify.App.Services;
using Deslopify.Llm;

namespace Deslopify.App.Tests;

/// <summary>
/// Counts every call so tests can prove the app never contacts a provider on its own
/// (SPEC §9.1, §9.4). Also lets tests script results, failures, and hangs.
/// </summary>
internal sealed class FakeLlmProvider : ILlmProvider
{
    private readonly Func<LlmRequest, CancellationToken, Task<LlmResult>> _respond;

    internal FakeLlmProvider(Func<LlmRequest, CancellationToken, Task<LlmResult>>? respond = null) =>
        _respond = respond ?? ((req, _) => Task.FromResult(Success(req)));

    /// <summary>
    /// Counts BOTH shapes of provider call. The privacy tests assert on this one number, so a
    /// feature that reached the model through the raw path must be caught by it too.
    /// </summary>
    internal int CompleteCalls { get; private set; }

    internal int ProbeCalls { get; private set; }

    internal List<LlmRequest> Requests { get; } = [];

    internal List<LlmPrompt> Prompts { get; } = [];

    /// <summary>Scripted answer for the raw path; defaults to an empty discourse report.</summary>
    internal Func<LlmPrompt, CancellationToken, Task<LlmCompletion>> RawResponder { get; set; } =
        (_, _) => Task.FromResult(new LlmCompletion("""{"observations":[]}""", "Fake", "fake-model"));

    public Task<LlmCompletion> CompleteRawAsync(LlmPrompt prompt, CancellationToken cancellationToken)
    {
        CompleteCalls++;
        Prompts.Add(prompt);
        return RawResponder(prompt, cancellationToken);
    }

    internal ProviderAvailability Availability { get; set; } = ProviderAvailability.Available("Fake is ready.");

    public string Name => "Fake";

    public string Model => "fake-model";

    public ProviderLocality Locality { get; init; } = ProviderLocality.Local;

    public Task<ProviderAvailability> ProbeAsync(CancellationToken cancellationToken)
    {
        ProbeCalls++;
        return Task.FromResult(Availability);
    }

    public Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        CompleteCalls++;
        Requests.Add(request);
        return _respond(request, cancellationToken);
    }

    internal static LlmResult Success(LlmRequest request) => new(
        Verdict.Problem,
        "This is the third stock beat in the scene.",
        ["She counted the creaks and reached for the bat.", "Her hand found the bat first."],
        "Fake", "fake-model", "{}");

    /// <summary>An LlmService wired to this provider — no network, no real config needed.</summary>
    internal LlmService AsService() => new(_ => this);
}
