namespace Deslopify.Llm;

/// <summary>
/// The providers offered in Settings (SPEC §9.2). Every HTTP one is served by a single
/// implementation — the differences are configuration, not code.
/// </summary>
public enum ProviderKind
{
    LmStudio,
    Ollama,
    OpenRouter,
    Anthropic,
    Custom,
    ClaudeCli,
}

public sealed record ProviderPreset(
    ProviderKind Kind,
    string DisplayName,
    string BaseUrl,
    string SuggestedModel,
    bool NeedsApiKey,
    string Hint)
{
    public static IReadOnlyList<ProviderPreset> All { get; } =
    [
        new(ProviderKind.LmStudio, "LM Studio (local)", "http://localhost:1234/v1",
            "local-model", false,
            "Start LM Studio's local server. The model name is whatever it has loaded; "
            + "'local-model' works for most builds."),

        new(ProviderKind.Ollama, "Ollama (local)", "http://localhost:11434/v1",
            "llama3.1", false,
            "Run `ollama serve`. Use any model you have pulled, e.g. llama3.1 or qwen2.5."),

        new(ProviderKind.OpenRouter, "OpenRouter", "https://openrouter.ai/api/v1",
            "anthropic/claude-3.5-sonnet", true,
            "Remote. Requires an API key; usage is billed by OpenRouter."),

        new(ProviderKind.Anthropic, "Anthropic", "https://api.anthropic.com/v1",
            "claude-sonnet-4-5", true,
            "Remote. Uses Anthropic's OpenAI-compatible endpoint and requires an API key."),

        new(ProviderKind.Custom, "Custom (OpenAI-compatible)", string.Empty,
            string.Empty, false,
            "Any endpoint exposing /chat/completions. Supply the base URL ending in /v1."),

        new(ProviderKind.ClaudeCli, "Claude Code CLI", string.Empty,
            string.Empty, false,
            "Uses your existing Claude plan through the `claude` command — no API key, "
            + "no per-token cost. Slower per call and subject to plan limits."),
    ];

    public static ProviderPreset For(ProviderKind kind) =>
        All.First(p => p.Kind == kind);
}
