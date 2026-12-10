using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.App.Services;

/// <summary>
/// Runs the deterministic engine off the UI thread (SPEC §4.2). Analysis always uses every
/// loaded rule; enabling and disabling rules is a display concern handled downstream, so
/// toggling a filter never costs a re-analysis.
/// </summary>
public class AnalysisService
{
    private readonly Lazy<RuleSet> _allRules;

    public AnalysisService()
        : this(() =>
        [
            RulePackLoader.LoadEmbedded("general"),
            RulePackLoader.LoadEmbedded("fiction"),
        ])
    {
    }

    public AnalysisService(Func<IReadOnlyList<RulePack>> packLoader)
    {
        ArgumentNullException.ThrowIfNull(packLoader);
        Packs = new Lazy<IReadOnlyList<RulePack>>(packLoader);
        _allRules = new Lazy<RuleSet>(() => RuleSet.Create(Packs.Value));
    }

    public Lazy<IReadOnlyList<RulePack>> Packs { get; }

    public RuleSet AllRules => _allRules.Value;

    /// <summary>
    /// Analyzes a snapshot of the document on a worker thread. Cancellation is cooperative
    /// at the task boundary — the engine itself is a fast pure function, so a superseded run
    /// is simply discarded by the caller.
    ///
    /// Virtual so tests can count calls: "filtering never re-analyzes" is an invariant worth
    /// asserting rather than trusting.
    /// </summary>
    public virtual Task<AnalysisResult> AnalyzeAsync(string text, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Analyzer.Analyze(text, AllRules);
        }, cancellationToken);
}
