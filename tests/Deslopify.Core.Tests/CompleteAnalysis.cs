using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Tests;

/// <summary>
/// Runs an analysis that a test is going to ASSERT ON, and refuses to hand back a partial one.
///
/// The regex timeout is wall-clock (<c>RulePackLoader.RegexTimeout</c>), and a timed-out
/// pattern quietly contributes nothing. On a stalled CI runner — the Windows one took 16 s
/// over a single snapshot — that turned into a WRONG ANSWER rather than a failure: SDI 34.68
/// against a snapshot of 39.10, reported as score drift. A test reading findings or a score
/// from a partial analysis is testing the runner's load, not the rules.
///
/// So: retry, because a scheduling stall does not recur; and fail loudly, naming the
/// patterns, if it is still partial — a genuinely catastrophic pattern times out every time
/// and must not be retried into passing. Tests that are ABOUT timeouts (FuzzTests) and the
/// timing test (PerformanceTests) call <see cref="Analyzer.Analyze"/> directly.
/// </summary>
internal static class CompleteAnalysis
{
    public const int Attempts = 3;

    public static AnalysisResult Of(string text, RuleSet rules)
    {
        var result = Analyzer.Analyze(text, rules);
        for (var attempt = 1; attempt < Attempts && !result.IsComplete; attempt++)
            result = Analyzer.Analyze(text, rules);

        Assert.True(result.IsComplete,
            $"Analysis was still partial after {Attempts} attempts, so any assertion on it proves " +
            "nothing. Timed out: " +
            string.Join(", ", result.TimedOutPatterns.Select(t => $"{t.RuleId} `{t.Pattern}`")));
        return result;
    }
}
