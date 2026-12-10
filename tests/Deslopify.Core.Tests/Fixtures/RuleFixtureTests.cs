using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.Core.Tests.Fixtures;

/// <summary>
/// Auto-discovering per-rule fixture harness (SPEC §13). Each rule in the General pack has
/// tests/fixtures/rules/&lt;rule-id&gt;/must-match.txt and must-not-match.txt, with samples
/// separated by lines containing only "---". Adding a rule requires zero new test code.
/// </summary>
public class RuleFixtureTests
{
    private static readonly Lazy<IReadOnlyList<RulePack>> Packs = new(() =>
    [
        RulePackLoader.LoadFromFile(RepoPaths.GeneralPackPath),
        RulePackLoader.LoadFromFile(RepoPaths.FictionPackPath),
    ]);

    public static TheoryData<string, string> MustMatchSamples() => LoadSamples("must-match.txt");

    public static TheoryData<string, string> MustNotMatchSamples() => LoadSamples("must-not-match.txt");

    [Theory]
    [MemberData(nameof(MustMatchSamples))]
    public void Sample_matches_its_rule(string ruleId, string sample)
    {
        var findings = AnalyzeWithSingleRule(ruleId, sample);
        Assert.True(findings.Count > 0,
            $"Expected at least one {ruleId} finding (suppressed counts) in:\n{sample}");
    }

    [Theory]
    [MemberData(nameof(MustNotMatchSamples))]
    public void Near_miss_does_not_match_its_rule(string ruleId, string sample)
    {
        var findings = AnalyzeWithSingleRule(ruleId, sample);
        Assert.True(findings.Count == 0,
            $"Expected no {ruleId} findings in:\n{sample}\nGot: " +
            string.Join(", ", findings.Select(f => $"\"{f.MatchedText}\"")));
    }

    [Fact]
    public void Every_rule_has_fixtures_and_every_fixture_has_a_rule()
    {
        var ruleIds = Packs.Value.SelectMany(p => p.Rules).Select(r => r.Id).ToHashSet();
        var fixtureDirs = Directory.Exists(RepoPaths.RuleFixtures)
            ? Directory.GetDirectories(RepoPaths.RuleFixtures).Select(Path.GetFileName).Cast<string>().ToHashSet()
            : [];

        Assert.True(ruleIds.SetEquals(fixtureDirs),
            "Rules without fixtures: " + string.Join(", ", ruleIds.Except(fixtureDirs).DefaultIfEmpty("(none)")) +
            " | Fixture dirs without rules: " + string.Join(", ", fixtureDirs.Except(ruleIds).DefaultIfEmpty("(none)")));

        foreach (var ruleId in ruleIds)
        {
            Assert.True(ReadSamples(ruleId, "must-match.txt").Count > 0, $"{ruleId}: must-match.txt is missing or empty");
            Assert.True(ReadSamples(ruleId, "must-not-match.txt").Count > 0, $"{ruleId}: must-not-match.txt is missing or empty");
        }
    }

    private static IReadOnlyList<Finding> AnalyzeWithSingleRule(string ruleId, string sample)
    {
        var rules = RuleSet.Create(Packs.Value, r => r.Id == ruleId);
        Assert.Single(rules.Rules);
        var result = Analyzer.Analyze(sample, rules);

        // The regex timeout is wall-clock. On a loaded machine a thread can sit unscheduled long
        // enough to hit it while matching one short sentence. That kind of stall does not recur, so
        // one retry absorbs it; a genuinely pathological pattern times out again and fails below.
        if (!result.IsComplete)
            result = Analyzer.Analyze(sample, rules);

        Assert.True(result.IsComplete,
            $"Regex timeout during {ruleId} fixture run — the analysis was partial, so this " +
            "test proves nothing. Timed out: " +
            string.Join(", ", result.TimedOutPatterns.Select(t => $"{t.RuleId} `{t.Pattern}`")));
        return result.Findings;
    }

    private static TheoryData<string, string> LoadSamples(string fileName)
    {
        var data = new TheoryData<string, string>();
        foreach (var dir in Directory.GetDirectories(RepoPaths.RuleFixtures).OrderBy(d => d, StringComparer.Ordinal))
        {
            var ruleId = Path.GetFileName(dir);
            foreach (var sample in ReadSamples(ruleId, fileName))
                data.Add(ruleId, sample);
        }
        return data;
    }

    private static IReadOnlyList<string> ReadSamples(string ruleId, string fileName)
    {
        var path = Path.Combine(RepoPaths.RuleFixtures, ruleId, fileName);
        if (!File.Exists(path))
            return [];
        return File.ReadAllText(path)
            .Split(["\r\n---\r\n", "\n---\n"], StringSplitOptions.None)
            .Select(s => s.Trim('\r', '\n'))
            .Where(s => s.Length > 0)
            .ToArray();
    }
}
