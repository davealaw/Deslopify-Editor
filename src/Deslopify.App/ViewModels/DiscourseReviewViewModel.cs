using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using Deslopify.App.Services;
using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Llm;

namespace Deslopify.App.ViewModels;

/// <summary>What the user is told they are about to send, before anything is sent (§9.5).</summary>
public sealed record DiscourseSendSummary(
    string ProviderName, string Model, bool IsLocal, int WordCount, int CharacterCount);

/// <summary>
/// The chapter-level discourse review (SPEC §9.5): one user-initiated pass over the WHOLE
/// chapter against the §6.3 checklist, returning observations with cited passages. It
/// contributes nothing to the SDI, highlights nothing, and decides nothing — it is advisory.
///
/// Three things here are load-bearing rather than incidental:
///
/// 1. Nothing contacts a provider except <see cref="RunAsync"/>, which exists to serve the
///    Review button. Pointing the tab at a document, editing, and annotating are all silent.
/// 2. This sends the entire manuscript in the buffer, not a paragraph window. The size and
///    destination of that are published continuously (<see cref="PendingSummary"/>), and for
///    a REMOTE provider the send additionally requires an explicit confirmation every time —
///    see <see cref="ConfirmRemoteSend"/>.
/// 3. A report describes the prose it was run against. Once the text changes it is marked
///    stale and stays visible as history; it is never presented as current.
/// </summary>
public sealed partial class DiscourseReviewViewModel : ObservableObject
{
    private readonly LlmService _llm;
    private readonly Stopwatch _elapsed = new();
    private CancellationTokenSource? _pending;

    private string _currentText = string.Empty;
    private string _reviewedText = string.Empty;
    private HashSet<DiscourseAnnotationKey> _kept = [];

    /// <summary>
    /// Which document the buffer figures describe. Captured afresh on each run rather than
    /// held, because this tab always sends the CURRENT buffer — the token's job here is to
    /// catch a switch that lands between the confirmation and the send.
    /// </summary>
    private readonly DocumentSession _session;

    public DiscourseReviewViewModel(
        LlmService llm, IReadOnlyList<DiscourseItem> checklist, DocumentSession session)
    {
        _llm = llm;
        Checklist = checklist;
        _session = session;
    }

    /// <summary>The §6.3 items, straight from the packs. Empty is a valid state, not an error.</summary>
    public IReadOnlyList<DiscourseItem> Checklist { get; }

    public bool HasChecklist => Checklist.Count > 0;

    public ObservableCollection<DiscourseObservationViewModel> Observations { get; } = [];

    /// <summary>
    /// Asked before every REMOTE send, and never for a local one. Returning false means the
    /// user declined and nothing is transmitted. Deliberately has no default: a view model
    /// with no confirmer refuses to send remotely rather than sending unconfirmed.
    /// </summary>
    public Func<DiscourseSendSummary, Task<bool>>? ConfirmRemoteSend { get; set; }

    /// <summary>Raised when an observation is marked or unmarked, so the host can persist it.</summary>
    public event EventHandler? AnnotationsChanged;

    // ---- What is about to be sent (non-negotiable #2) ----

    [ObservableProperty]
    private int _pendingWordCount;

    [ObservableProperty]
    private int _pendingCharacterCount;

    public bool IsLocal => _llm.Locality == ProviderLocality.Local;

    public string LocalityLabel => IsLocal ? "LOCAL" : "REMOTE";

    public string ProviderLabel => $"{_llm.ProviderDisplayName} · {_llm.ModelDisplayName}";

    public string SendLabel => PendingWordCount == 0
        ? "Review this chapter"
        : $"Send {PendingWordCount:N0} words for review";

    public string SendDetail => IsLocal
        ? $"The whole chapter — {PendingWordCount:N0} words, {PendingCharacterCount:N0} characters — "
          + $"goes to {ProviderLabel}. That endpoint is on this machine, so the text does not leave it."
        : $"The whole chapter — {PendingWordCount:N0} words, {PendingCharacterCount:N0} characters — "
          + $"would be transmitted to {ProviderLabel}, a remote service. Not a paragraph: the entire "
          + "document in the editor. You will be asked to confirm before it is sent.";

    public DiscourseSendSummary PendingSummary => new(
        _llm.ProviderDisplayName, _llm.ModelDisplayName, IsLocal, PendingWordCount, PendingCharacterCount);

    partial void OnPendingWordCountChanged(int value)
    {
        OnPropertyChanged(nameof(SendLabel));
        OnPropertyChanged(nameof(SendDetail));
        OnPropertyChanged(nameof(PendingSummary));
        OnPropertyChanged(nameof(CanRun));
    }

    partial void OnPendingCharacterCountChanged(int value)
    {
        OnPropertyChanged(nameof(SendDetail));
        OnPropertyChanged(nameof(PendingSummary));
    }

    /// <summary>Re-reads the provider labels after a settings change. Never calls out.</summary>
    public void RefreshProvider()
    {
        OnPropertyChanged(nameof(IsLocal));
        OnPropertyChanged(nameof(LocalityLabel));
        OnPropertyChanged(nameof(ProviderLabel));
        OnPropertyChanged(nameof(SendDetail));
        OnPropertyChanged(nameof(PendingSummary));
    }

    /// <summary>
    /// Called on every edit. Keeps the "what will be sent" figures honest against the current
    /// buffer — not against the last analysis, which may be thousands of words out of date —
    /// and stales an existing report the moment its subject changes.
    /// </summary>
    public void NotifyTextChanged(string text)
    {
        _currentText = text ?? string.Empty;
        PendingWordCount = Analyzer.CountWords(_currentText);
        PendingCharacterCount = _currentText.Length;

        if (HasReport)
            IsStale = !string.Equals(_currentText, _reviewedText, StringComparison.Ordinal);
    }

    // ---- Run state ----

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string _progressLabel = string.Empty;

    [ObservableProperty]
    private string _error = string.Empty;

    [ObservableProperty]
    private string _rawResponse = string.Empty;

    [ObservableProperty]
    private bool _hasReport;

    [ObservableProperty]
    private bool _isStale;

    [ObservableProperty]
    private string _reportHeader = string.Empty;

    /// <summary>Set when the model read the chapter and raised nothing — an answer, not a failure.</summary>
    [ObservableProperty]
    private bool _reportIsEmpty;

    public bool HasError => Error.Length > 0;

    public bool CanRun => !IsRunning && HasChecklist && PendingWordCount > 0;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(CanRun));

    /// <summary>Drives the elapsed readout from the view's timer, so this stays UI-free.</summary>
    public void Tick()
    {
        if (IsRunning)
            ProgressLabel = $"Reading the chapter — {_elapsed.Elapsed.TotalSeconds:0}s elapsed. Cancel any time.";
    }

    /// <summary>
    /// The one path that contacts a provider. Invoked by the Review button and nothing else.
    /// </summary>
    public async Task RunAsync()
    {
        if (IsRunning || !HasChecklist)
            return;

        var text = _currentText;
        if (string.IsNullOrWhiteSpace(text))
        {
            Error = "There is nothing in the editor to review.";
            return;
        }

        // Captured with the text, not before it. The remote confirmation below is a dialog the
        // user can sit on for as long as they like, and opening another file in that time must
        // not hand this manuscript to the provider under the new document's word count.
        var token = _session.Capture();

        Error = string.Empty;
        RawResponse = string.Empty;

        // Remote is the only action in the app that transmits a whole unpublished manuscript
        // to a third party, and it cannot be taken back. Confirm every time: these runs are
        // slow and paid, so nobody presses through ten in a row, and a remembered "don't ask
        // again" would buy nothing but click-through blindness.
        if (!IsLocal)
        {
            if (ConfirmRemoteSend is null)
            {
                Error = "A remote provider needs confirmation before the chapter is sent, and this "
                        + "window cannot ask. Switch to a local provider, or report this as a bug.";
                return;
            }

            if (!await ConfirmRemoteSend(PendingSummary).ConfigureAwait(true))
            {
                ProgressLabel = "Not sent.";
                return;
            }

            // The user answered about a document that is no longer open. Their "yes" was about
            // that chapter's word count and that chapter's contents; it does not carry over.
            if (!token.IsCurrent)
            {
                Error = "The document changed while the confirmation was open, so nothing was sent.";
                return;
            }
        }

        CancelPending();
        var cts = new CancellationTokenSource();
        _pending = cts;

        // Drop the previous report the moment this one is committed. A report that stayed on
        // screen through a run would be read as the answer coming back — and after a provider
        // switch it would be the OLD model's answer sitting under the new model's progress
        // line. Cleared here rather than at the top of the method so a declined remote
        // confirmation, which sends nothing, leaves the existing report alone.
        ClearReport();

        IsRunning = true;
        _elapsed.Restart();
        ProgressLabel = "Reading the chapter…";

        try
        {
            var report = await _llm.ReviewChapterAsync(token, Checklist, text, cts.Token)
                .ConfigureAwait(true);
            if (cts.IsCancellationRequested)
                return;

            Populate(report, text);
        }
        catch (OperationCanceledException)
        {
            ProgressLabel = "Cancelled — nothing was written to the report.";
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
            _elapsed.Stop();
            if (ReferenceEquals(_pending, cts))
            {
                IsRunning = false;
                _pending = null;
            }
            if (!cts.IsCancellationRequested && Error.Length == 0 && HasReport)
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
        _elapsed.Stop();
        ProgressLabel = "Cancelled — nothing was written to the report.";
    }

    private void Populate(DiscourseReport report, string reviewedText)
    {
        Observations.Clear();
        foreach (var observation in report.Observations)
        {
            var row = new DiscourseObservationViewModel(observation);
            row.SetKept(_kept.Contains(row.Key));
            Observations.Add(row);
        }

        _reviewedText = reviewedText;
        RawResponse = report.RawResponse;
        ReportIsEmpty = report.Observations.Count == 0;
        ReportHeader = $"{report.ProviderName} · {report.Model} · {Analyzer.CountWords(reviewedText):N0} words reviewed";
        HasReport = true;
        IsStale = false;
    }

    // ---- "Considered — keeping" (the dismissal equivalent, SPEC §9.5) ----

    public IReadOnlyCollection<DiscourseAnnotationKey> Annotations => _kept;

    /// <summary>
    /// Marks or unmarks an observation. Marked rows stay visible but settle down, and the
    /// mark is keyed so that the same note about the same passage arrives already marked on
    /// the next run — the point of it is not to re-litigate a decision the writer has made.
    /// </summary>
    public void ToggleKeep(DiscourseObservationViewModel observation)
    {
        ArgumentNullException.ThrowIfNull(observation);

        if (!_kept.Add(observation.Key))
            _kept.Remove(observation.Key);

        observation.SetKept(_kept.Contains(observation.Key));
        AnnotationsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Restores marks from the sidecar; re-applies them to anything already shown.</summary>
    public void LoadAnnotations(IEnumerable<DiscourseAnnotationKey> annotations)
    {
        _kept = annotations.ToHashSet();
        foreach (var observation in Observations)
            observation.SetKept(_kept.Contains(observation.Key));
    }

    /// <summary>
    /// Clears the report when the document changes underneath it (open, import, example).
    ///
    /// The kept marks go too. They are per-document — keyed on a passage in THIS chapter and
    /// stored in THIS document's sidecar — so carrying them into the next file would silently
    /// pre-mark observations about prose the writer has never seen, and the first save would
    /// then write another document's decisions into this one's sidecar.
    /// </summary>
    public void Clear()
    {
        CancelPending();
        ClearReport();
        _kept.Clear();
        Error = string.Empty;
        RawResponse = string.Empty;
        ProgressLabel = string.Empty;
    }

    private void ClearReport()
    {
        Observations.Clear();
        HasReport = false;
        ReportIsEmpty = false;
        IsStale = false;
        ReportHeader = string.Empty;
        _reviewedText = string.Empty;
    }

    private void CancelPending()
    {
        if (_pending is null)
            return;
        _pending.Cancel();
        _pending = null;
        IsRunning = false;
        _elapsed.Stop();
    }
}

/// <summary>
/// One row of the report. Carries no verdict, severity or score — there is nothing to rank
/// here, only something to read.
/// </summary>
public sealed partial class DiscourseObservationViewModel : ObservableObject
{
    public DiscourseObservationViewModel(DiscourseObservation observation)
    {
        Observation = observation;
        Key = DiscourseAnnotationKey.For(observation.ItemId, observation.Citations);
        Citations = [..observation.Citations];
    }

    public DiscourseObservation Observation { get; }

    public DiscourseAnnotationKey Key { get; }

    public string ItemName => Observation.ItemName;

    public string Text => Observation.Text;

    public ObservableCollection<string> Citations { get; }

    /// <summary>
    /// True when the model answered under an id no loaded pack defines. Such an answer is
    /// still shown — labelled, not discarded — because it is content the writer asked for.
    /// </summary>
    public bool IsUnknownItem => !Observation.IsKnownItem;

    public string UnknownItemNote => $"The model answered under “{Observation.ItemId}”, "
                                     + "which is not one of the checklist items.";

    [ObservableProperty]
    private bool _isKept;

    public string KeepLabel => IsKept ? "Considered — keeping" : "Mark considered — keeping";

    partial void OnIsKeptChanged(bool value) => OnPropertyChanged(nameof(KeepLabel));

    internal void SetKept(bool kept) => IsKept = kept;
}
