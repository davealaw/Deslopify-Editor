namespace Deslopify.Llm;

/// <summary>Base for every failure this layer surfaces to the user. Never leaks API keys.</summary>
public abstract class LlmException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The endpoint could not be reached, refused the request, or timed out.</summary>
public sealed class LlmTransportException(string message, Exception? inner = null)
    : LlmException(message, inner);

/// <summary>
/// The endpoint answered, but the body could not be read as the requested JSON contract.
/// Carries the raw text so the UI can show what actually came back.
/// </summary>
public sealed class LlmResponseFormatException(string message, string rawResponse)
    : LlmException(message)
{
    public string RawResponse { get; } = rawResponse;
}
