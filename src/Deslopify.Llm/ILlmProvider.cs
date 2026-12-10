using Deslopify.Core.Models;

namespace Deslopify.Llm;

/// <summary>
/// A source of on-demand judgements about a single finding (SPEC §9.2). Implementations
/// are only ever invoked by an explicit user action — nothing in this layer schedules work.
/// </summary>
public interface ILlmProvider
{
    string Name { get; }

    /// <summary>The model this provider is configured to call, for display alongside results.</summary>
    string Model { get; }

    /// <summary>Drives the §9.4 privacy indicator: does text leave this machine?</summary>
    ProviderLocality Locality { get; }

    /// <summary>
    /// Feature detection. Reports unavailability with actionable text rather than throwing
    /// at call time (SPEC §9.2: "degrades gracefully with guidance if absent").
    /// </summary>
    Task<ProviderAvailability> ProbeAsync(CancellationToken cancellationToken);

    Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a prompt and hands back whatever the model said, unparsed. The per-finding path
    /// above is one caller of this; the chapter discourse review (§9.5) is another, and it
    /// needs a different prompt and a different response contract. Transport, timeouts and
    /// error mapping stay in one place; only prompt and parsing differ per feature.
    /// </summary>
    Task<LlmCompletion> CompleteRawAsync(LlmPrompt prompt, CancellationToken cancellationToken);
}

/// <summary>A system/user pair. Providers without a system channel concatenate the two.</summary>
public sealed record LlmPrompt(string System, string User);

/// <summary>Raw model output plus the attribution the UI shows alongside a result.</summary>
public sealed record LlmCompletion(string Text, string ProviderName, string Model);

public enum ProviderLocality
{
    /// <summary>Loopback or link-local: text never leaves the machine.</summary>
    Local,

    /// <summary>A remote endpoint: the context window is transmitted off-machine.</summary>
    Remote,
}

public sealed record ProviderAvailability(bool IsAvailable, string Message)
{
    public static ProviderAvailability Available(string message = "Ready.") => new(true, message);

    public static ProviderAvailability Unavailable(string message) => new(false, message);
}

/// <summary>What the app sends for one finding (SPEC §9.3).</summary>
public sealed record LlmRequest(
    Rule Rule,
    Finding Finding,
    string Context,
    string? GenreHint = null,
    int MaxRewrites = 3);

public sealed record LlmResult(
    Verdict Verdict,
    string Reasoning,
    IReadOnlyList<string> Rewrites,
    string ProviderName,
    string Model,
    string RawResponse);

public enum Verdict
{
    /// <summary>The model could not be read as taking a position.</summary>
    Unknown,

    /// <summary>A real problem in this context.</summary>
    Problem,

    /// <summary>Defensible either way.</summary>
    Borderline,

    /// <summary>The rule fired, but the prose is fine here.</summary>
    FalsePositive,
}
