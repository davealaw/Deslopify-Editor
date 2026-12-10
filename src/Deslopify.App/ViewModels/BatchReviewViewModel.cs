using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Deslopify.App.Services;
using Deslopify.Core.Models;
using Deslopify.Llm;

namespace Deslopify.App.ViewModels;

/// <summary>
/// Batch review (SPEC §9.1): judge every finding of one rule in the current chapter and
/// produce a triaged list. Still user-initiated, still one call at a time, and emphatically
/// no bulk auto-edit — the output is a reading list, not a set of applied changes.
/// </summary>
public sealed partial class BatchReviewViewModel : ObservableObject
{
    private readonly LlmService _llm;
    private CancellationTokenSource? _pending;

    public BatchReviewViewModel(LlmService llm) => _llm = llm;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string _progressLabel = string.Empty;

    [ObservableProperty]
    private string _error = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private bool _hasRun;

    [ObservableProperty]
    private string _ruleName = string.Empty;

    public ObservableCollection<BatchReviewItem> Items { get; } = [];

    public bool HasError => Error.Length > 0;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    /// <summary>Raised when the user picks a row, so the editor can jump to that finding.</summary>
    public event EventHandler<Finding>? FindingChosen;

    public void Choose(Finding finding) => FindingChosen?.Invoke(this, finding);

    /// <summary>
    /// Runs one request per finding, sequentially. Sequential is deliberate: local servers
    /// generally serve one request at a time, and a burst would simply queue anyway.
    ///
    /// The sweep is the longest-running send in the app, which is exactly why it is the one
    /// that shipped the stale-document bug: a writer can open a different file half way
    /// through it. <paramref name="token"/> is re-checked before every single request, so a
    /// switch stops the sweep at the next finding rather than transmitting the rest of a
    /// manuscript the user has closed.
    /// </summary>
    public async Task RunAsync(
        DocumentToken token, Rule rule, IReadOnlyList<Finding> findings, string documentText)
    {
        if (IsRunning || findings.Count == 0)
            return;

        // Nothing is shown, and nothing is sent, if the caller is already behind.
        if (!token.IsCurrent)
            return;

        Cancel();
        var cts = new CancellationTokenSource();
        _pending = cts;

        IsRunning = true;
        HasRun = true;
        Error = string.Empty;
        Summary = string.Empty;
        RuleName = rule.Name;

        Items.Clear();
        foreach (var finding in findings)
            Items.Add(new BatchReviewItem(finding));

        var completed = 0;
        try
        {
            foreach (var item in Items)
            {
                cts.Token.ThrowIfCancellationRequested();

                // The document was replaced mid-sweep. Stop here: the remaining findings
                // describe prose that is no longer open, and sending it would be a privacy
                // failure rather than merely a stale answer.
                if (!token.IsCurrent)
                {
                    Error = $"Stopped after {completed} of {findings.Count} — a different document "
                            + "was opened, and the rest of this one was not sent.";
                    return;
                }

                ProgressLabel = $"Reviewing {completed + 1} of {findings.Count}…";

                try
                {
                    var result = await _llm
                        .AnalyzeFindingAsync(token, rule, item.Finding, documentText, cts.Token)
                        .ConfigureAwait(true);
                    item.Apply(result);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (StaleDocumentException)
                {
                    // The switch landed inside the await. Not a bad answer — a different
                    // document — so the sweep ends rather than logging a per-finding failure.
                    Error = $"Stopped after {completed} of {findings.Count} — a different document "
                            + "was opened, and the rest of this one was not sent.";
                    return;
                }
                catch (LlmException ex)
                {
                    // One bad answer must not abandon the rest of the sweep.
                    item.Fail(ex.Message);
                }

                completed++;
            }

            Summary = Describe(Items);
        }
        catch (OperationCanceledException)
        {
            ProgressLabel = $"Cancelled after {completed} of {findings.Count}.";
            Summary = completed > 0 ? Describe(Items.Take(completed)) : string.Empty;
            return;
        }
        catch (Exception ex)
        {
            Error = $"Batch review stopped: {ex.Message}";
            return;
        }
        finally
        {
            if (ReferenceEquals(_pending, cts))
            {
                IsRunning = false;
                _pending = null;
            }
            if (!cts.IsCancellationRequested)
                ProgressLabel = string.Empty;
            cts.Dispose();
        }
    }

    public void Cancel()
    {
        if (_pending is null)
            return;
        _pending.Cancel();
        _pending = null;
        IsRunning = false;
    }

    public void Clear()
    {
        Cancel();
        Items.Clear();
        HasRun = false;
        Summary = string.Empty;
        ProgressLabel = string.Empty;
        Error = string.Empty;
        RuleName = string.Empty;
    }

    private static string Describe(IEnumerable<BatchReviewItem> items)
    {
        var reviewed = items.Where(i => i.IsReviewed).ToList();
        if (reviewed.Count == 0)
            return string.Empty;

        var problems = reviewed.Count(i => i.Verdict == Verdict.Problem);
        var borderline = reviewed.Count(i => i.Verdict == Verdict.Borderline);
        var fine = reviewed.Count(i => i.Verdict == Verdict.FalsePositive);
        return $"{problems} worth changing · {borderline} borderline · {fine} fine as written";
    }
}

/// <summary>One row of the triaged list.</summary>
public sealed partial class BatchReviewItem(Finding finding) : ObservableObject
{
    public Finding Finding { get; } = finding;

    public string Excerpt { get; } = Shorten(finding.MatchedText);

    [ObservableProperty]
    private string _verdictLabel = "…";

    [ObservableProperty]
    private string _reasoning = string.Empty;

    [ObservableProperty]
    private bool _isReviewed;

    [ObservableProperty]
    private bool _hasError;

    public Verdict Verdict { get; private set; } = Verdict.Unknown;

    public void Apply(LlmResult result)
    {
        Verdict = result.Verdict;
        VerdictLabel = result.Verdict switch
        {
            Verdict.Problem => "worth changing",
            Verdict.Borderline => "borderline",
            Verdict.FalsePositive => "fine as written",
            _ => "no verdict",
        };
        Reasoning = result.Reasoning;
        IsReviewed = true;
        HasError = false;
    }

    public void Fail(string message)
    {
        VerdictLabel = "failed";
        Reasoning = message;
        HasError = true;
        IsReviewed = false;
    }

    private static string Shorten(string text)
    {
        var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= 52 ? flat : flat[..49] + "…";
    }
}
