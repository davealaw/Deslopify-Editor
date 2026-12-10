using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;
using Deslopify.Core.Structural;

namespace Deslopify.Core.Tests.Structural;

/// <summary>
/// Standing project rule: no structural analyzer may exist without a JSON rule binding it.
/// Analyzers are deliberate C# additions, so the set can grow — but dead analyzers, and
/// rules pointing at analyzers nobody implemented, are both build-breaking mistakes.
/// </summary>
public class AnalyzerBindingTests
{
    private static IReadOnlyList<RulePack> ShippedPacks() =>
    [
        RulePackLoader.LoadEmbedded("general"),
        RulePackLoader.LoadEmbedded("fiction"),
    ];

    private static IEnumerable<string> BoundAnalyzerIds() =>
        ShippedPacks()
            .SelectMany(p => p.Rules)
            .Select(r => r.Matcher)
            .OfType<StructuralMatcher>()
            .Select(m => m.AnalyzerId)
            .Distinct();

    [Fact]
    public void Every_known_analyzer_is_bound_to_a_shipped_rule()
    {
        var bound = BoundAnalyzerIds().ToHashSet(StringComparer.Ordinal);
        var orphaned = StructuralAnalyzers.KnownIds.Except(bound).ToList();

        Assert.True(orphaned.Count == 0,
            "Analyzers with no JSON rule binding them: " + string.Join(", ", orphaned) +
            ". Either bind each to a rule in a shipped pack, or remove the analyzer.");
    }

    [Fact]
    public void Every_bound_analyzer_id_is_known()
    {
        // The loader already rejects unknown ids, so reaching this assert means a pack
        // referenced something the registry does not declare.
        Assert.All(BoundAnalyzerIds(), id => Assert.Contains(id, StructuralAnalyzers.KnownIds));
    }

    [Fact]
    public void Every_known_analyzer_is_actually_implemented_and_runs()
    {
        // Drives each analyzer through the real pipeline: an unimplemented id throws from
        // the registry rather than silently producing nothing.
        foreach (var analyzerId in StructuralAnalyzers.KnownIds)
        {
            var pack = RulePackLoader.LoadFromJson($$"""
            {
              "packId": "probe", "packName": "Probe", "version": "1.0",
              "rules": [
                { "id": "probe.rule", "name": "Probe", "category": "c", "severity": "info",
                  "matcher": { "type": "structural", "analyzerId": "{{analyzerId}}" },
                  "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] } }
              ]
            }
            """);

            var result = Analyzer.Analyze(
                "Sarah walked. Sarah sighed. Sarah wept.\n\nShort one. Yes.\n\nA, B, and C.",
                RuleSet.Create([pack]));

            Assert.True(result.IsComplete, $"{analyzerId} timed out on trivial input");
        }
    }
}
