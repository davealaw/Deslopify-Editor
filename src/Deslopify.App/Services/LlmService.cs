using Deslopify.Core.Models;
using Deslopify.Llm;

namespace Deslopify.App.Services;

public sealed record LlmConfiguration(
    ProviderKind Kind,
    string BaseUrl,
    string Model,
    string? ApiKey,
    int TimeoutSeconds,
    string? GenreHint);

/// <summary>
/// Builds a provider from the current configuration and runs single-finding requests.
/// Nothing here is ever called on a timer, on typing, or on selection — every entry point
/// exists to serve an explicit user action (SPEC §9.1, §9.4).
///
/// Every method that transmits document text takes a <see cref="DocumentToken"/> first and
/// checks it before building the request. That is deliberately a parameter rather than an
/// internal lookup: a future send path cannot be written without stating which document it
/// believes it is sending, which is what stops the stale-document bug appearing a fourth
/// time (see <see cref="DocumentSession"/>).
/// </summary>
public sealed class LlmService
{
    private readonly Func<LlmConfiguration, ILlmProvider> _factory;

    public LlmService() : this(CreateProvider)
    {
    }

    /// <summary>Test seam: lets a fake provider stand in without touching the network.</summary>
    public LlmService(Func<LlmConfiguration, ILlmProvider> factory) => _factory = factory;

    public LlmConfiguration Configuration { get; private set; } = new(
        ProviderKind.LmStudio, "http://localhost:1234/v1", "local-model", null, 180, "fiction");

    public void Configure(LlmConfiguration configuration) => Configuration = configuration;

    public bool IsConfigured =>
        Configuration.Kind == ProviderKind.ClaudeCli
        || (!string.IsNullOrWhiteSpace(Configuration.BaseUrl) && !string.IsNullOrWhiteSpace(Configuration.Model));

    public ProviderLocality Locality => Configuration.Kind == ProviderKind.ClaudeCli
        ? ProviderLocality.Remote
        : OpenAiCompatibleProvider.LocalityOf(Configuration.BaseUrl);

    public string ProviderDisplayName => ProviderPreset.For(Configuration.Kind).DisplayName;

    /// <summary>
    /// The model as the user should see it named. The CLI takes no model setting, so the
    /// configured value is meaningless there and saying so beats showing a stale default.
    /// </summary>
    public string ModelDisplayName => Configuration.Kind == ProviderKind.ClaudeCli
        ? "plan default"
        : Configuration.Model;

    /// <summary>User-initiated: the Settings "Test connection" button.</summary>
    public async Task<ProviderAvailability> ProbeAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            return ProviderAvailability.Unavailable("Set a base URL and model in Settings first.");

        var provider = _factory(Configuration);
        try
        {
            return await provider.ProbeAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            (provider as IDisposable)?.Dispose();
        }
    }

    /// <summary>User-initiated: the AI Analysis tab's Analyze button.</summary>
    public async Task<LlmResult> AnalyzeFindingAsync(
        DocumentToken token,
        Rule rule,
        Finding finding,
        string documentText,
        CancellationToken cancellationToken)
    {
        // Before the configuration check, not after: a send prepared against a document the
        // user has since closed must fail the same way whether or not a provider is set up.
        token.EnsureCurrent();

        if (!IsConfigured)
            throw new LlmTransportException("No LLM provider is configured. Open Settings to choose one.");

        var context = ContextWindow.Extract(documentText, finding);
        var request = new LlmRequest(rule, finding, context, Configuration.GenreHint);

        var provider = _factory(Configuration);
        try
        {
            return await provider.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            (provider as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// A whole chapter against a local model is minutes of work, well past the per-finding
    /// timeout, so the review floors the configured value rather than inheriting a limit
    /// tuned for a single-paragraph question.
    /// </summary>
    public static readonly TimeSpan ChapterReviewMinimumTimeout = TimeSpan.FromMinutes(15);

    /// <summary>
    /// User-initiated: the Chapter review tab's Review button (SPEC §9.5). Sends the WHOLE
    /// chapter — the caller is responsible for having shown the user what that means first.
    /// </summary>
    public async Task<DiscourseReport> ReviewChapterAsync(
        DocumentToken token,
        IReadOnlyList<DiscourseItem> items,
        string chapterText,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);

        // This transmits an entire manuscript, so the document identity is checked before
        // anything else is even looked at.
        token.EnsureCurrent();

        if (!IsConfigured)
            throw new LlmTransportException("No LLM provider is configured. Open Settings to choose one.");
        if (items.Count == 0)
            throw new LlmTransportException("No discourse checklist is loaded, so there is nothing to review.");
        if (string.IsNullOrWhiteSpace(chapterText))
            throw new LlmTransportException("The document is empty.");

        var prompt = DiscoursePromptBuilder.Build(items, chapterText, Configuration.GenreHint);

        var provider = _factory(Configuration with
        {
            TimeoutSeconds = Math.Max(Configuration.TimeoutSeconds, (int)ChapterReviewMinimumTimeout.TotalSeconds),
        });
        try
        {
            var completion = await provider.CompleteRawAsync(prompt, cancellationToken).ConfigureAwait(false);
            return DiscourseResponseParser.Parse(
                completion.Text, items, completion.ProviderName, completion.Model);
        }
        finally
        {
            (provider as IDisposable)?.Dispose();
        }
    }

    private static ILlmProvider CreateProvider(LlmConfiguration configuration) =>
        configuration.Kind == ProviderKind.ClaudeCli
            ? new ClaudeCliProvider()
            : new OpenAiCompatibleProvider(new OpenAiCompatibleOptions
            {
                BaseUrl = configuration.BaseUrl,
                Model = configuration.Model,
                ApiKey = configuration.ApiKey,
                DisplayName = ProviderPreset.For(configuration.Kind).DisplayName,
                // Upper bound is generous rather than tight: the Settings spinner caps user
                // input at 600s, but the chapter review deliberately raises its own floor
                // above that (see ChapterReviewMinimumTimeout) and must not be clamped back.
                Timeout = TimeSpan.FromSeconds(Math.Clamp(configuration.TimeoutSeconds, 5, 3600)),
            });
}
