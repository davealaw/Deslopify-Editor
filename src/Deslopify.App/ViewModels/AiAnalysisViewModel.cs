using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Deslopify.App.Services;
using Deslopify.Core.Models;
using Deslopify.Llm;

namespace Deslopify.App.ViewModels;

/// <summary>
/// The AI Analysis tab (SPEC §8.3, §9.1). Selecting a finding only loads what is already
/// cached — the model is contacted exclusively by <see cref="AnalyzeAsync"/>, which exists
/// to serve the Analyze button. Nothing here runs on a timer or on a property change.
/// </summary>
public sealed partial class AiAnalysisViewModel : ObservableObject
{
    private readonly LlmService _llm;
    private readonly Dictionary<AnalysisCacheKey, LlmResult> _cache = [];
    private CancellationTokenSource? _pending;

    private Finding? _finding;
    private Rule? _rule;
    private string _documentText = string.Empty;
    private DismissalKey? _identity;

    /// <summary>
    /// The document the held finding and text belong to, captured when the tab was pointed at
    /// them. If the buffer has been replaced since, this no longer matches and the send is
    /// refused rather than describing prose the user has closed (see <see cref="DocumentSession"/>).
    /// </summary>
    private DocumentToken _token;

    public AiAnalysisViewModel(LlmService llm) => _llm = llm;

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasResult;

    [ObservableProperty]
    private string _error = string.Empty;

    [ObservableProperty]
    private string _rawResponse = string.Empty;

    [ObservableProperty]
    private string _verdictLabel = string.Empty;

    [ObservableProperty]
    private string _verdictDetail = string.Empty;

    [ObservableProperty]
    private string _reasoning = string.Empty;

    [ObservableProperty]
    private string _providerLabel = string.Empty;

    [ObservableProperty]
    private bool _isFromCache;

    [ObservableProperty]
    private string _targetDescription = "Select a finding in the editor, then run AI analysis on it.";

    /// <summary>
    /// True when the document has been edited since the analysis that produced this finding.
    /// The context sent would be the text as it was analyzed, not what is on screen — so the
    /// UI says so rather than quietly sending something the user cannot see.
    /// </summary>
    [ObservableProperty]
    private bool _documentIsStale;

    public ObservableCollection<string> Rewrites { get; } = [];

    public bool HasError => Error.Length > 0;

    /// <summary>Raised when the user asks to apply a rewrite; the view performs the edit.</summary>
    public event EventHandler<string>? RewriteRequested;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    /// <summary>
    /// Points the tab at a finding. Deliberately does NOT contact the provider: it clears
    /// the previous result and restores a cached one if the same finding in the same
    /// surrounding text has already been analyzed.
    /// </summary>
    public void ShowFinding(
        DocumentToken token, Finding? finding, Rule? rule, string documentText, DismissalKey? identity)
    {
        CancelPending();

        _token = token;
        _finding = finding;
        _rule = rule;
        _documentText = documentText;
        _identity = identity;

        Error = string.Empty;
        HasSelection = finding is not null && rule is not null;

        if (!HasSelection)
        {
            Reset("Select a finding in the editor, then run AI analysis on it.");
            return;
        }

        TargetDescription = $"{rule!.Name} — “{Shorten(finding!.MatchedText)}”";

        if (TryGetCached(out var cached))
        {
            Populate(cached, fromCache: true);
            return;
        }

        ClearResult();
    }

    public void Clear() => ShowFinding(default, null, null, string.Empty, null);

    /// <summary>
    /// The single path that contacts a provider, invoked only by the Analyze button.
    /// </summary>
    public async Task AnalyzeAsync()
    {
        if (_finding is null || _rule is null || IsBusy)
            return;

        CancelPending();
        var cts = new CancellationTokenSource();
        _pending = cts;

        IsBusy = true;
        Error = string.Empty;
        ClearResult();

        try
        {
            var result = await _llm
                .AnalyzeFindingAsync(_token, _rule, _finding, _documentText, cts.Token)
                .ConfigureAwait(true);

            if (cts.IsCancellationRequested)
                return;

            if (CacheKey() is { } key)
                _cache[key] = result;

            Populate(result, fromCache: false);
        }
        catch (OperationCanceledException)
        {
            Error = "Cancelled.";
        }
        catch (LlmResponseFormatException ex)
        {
            Error = ex.Message;
            RawResponse = ex.RawResponse;
        }
        catch (LlmException ex)
        {
            Error = ex.Message;
        }
        catch (Exception ex)
        {
            // A provider bug must not take the window down.
            Error = $"Unexpected error: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_pending, cts))
            {
                IsBusy = false;
                _pending = null;
            }
            cts.Dispose();
        }
    }

    public void Cancel() => CancelPending();

    public void RequestRewrite(string rewrite) => RewriteRequested?.Invoke(this, rewrite);

    private void CancelPending()
    {
        if (_pending is null)
            return;
        _pending.Cancel();
        _pending = null;
        IsBusy = false;
    }

    private bool TryGetCached(out LlmResult result)
    {
        result = default!;
        return CacheKey() is { } key && _cache.TryGetValue(key, out result!);
    }

    /// <summary>
    /// Identity plus a hash of the surrounding text: editing the passage invalidates the
    /// cached verdict, because it was a judgement about text that no longer exists (§8.3).
    /// </summary>
    private AnalysisCacheKey? CacheKey()
    {
        if (_finding is null || _identity is null)
            return null;

        var context = ContextWindow.Extract(_documentText, _finding);
        return new AnalysisCacheKey(
            _identity.RuleId, _identity.MatchedText, _identity.OccurrenceIndex, Hash(context));
    }

    private static string Hash(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes, 0, 8);
    }

    private void Populate(LlmResult result, bool fromCache)
    {
        VerdictLabel = result.Verdict switch
        {
            Verdict.Problem => "Problem here",
            Verdict.Borderline => "Borderline",
            Verdict.FalsePositive => "Fine as written",
            _ => "No clear verdict",
        };
        VerdictDetail = result.Verdict switch
        {
            Verdict.Problem => "The model considers this a genuine issue in context.",
            Verdict.Borderline => "Defensible either way — your call.",
            Verdict.FalsePositive => "The rule fired, but the model reads this as fine.",
            _ => "The model did not commit to a verdict.",
        };

        Reasoning = result.Reasoning;
        ProviderLabel = $"{result.ProviderName} · {result.Model}" + (fromCache ? " · cached" : string.Empty);
        RawResponse = result.RawResponse;
        IsFromCache = fromCache;

        Rewrites.Clear();
        foreach (var rewrite in result.Rewrites)
            Rewrites.Add(rewrite);

        HasResult = true;
    }

    private void ClearResult()
    {
        HasResult = false;
        VerdictLabel = string.Empty;
        VerdictDetail = string.Empty;
        Reasoning = string.Empty;
        ProviderLabel = string.Empty;
        RawResponse = string.Empty;
        IsFromCache = false;
        Rewrites.Clear();
    }

    private void Reset(string description)
    {
        TargetDescription = description;
        ClearResult();
    }

    private static string Shorten(string text)
    {
        var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= 48 ? flat : flat[..45] + "…";
    }
}

internal sealed record AnalysisCacheKey(
    string RuleId, string MatchedText, int OccurrenceIndex, string ContextHash);
