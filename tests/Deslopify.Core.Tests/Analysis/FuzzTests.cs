using System.Diagnostics;
using System.Text;
using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;
using Deslopify.Core.Tests.Fixtures;

namespace Deslopify.Core.Tests.Analysis;

/// <summary>
/// SPEC §13: random/adversarial input must never throw or hang the engine.
/// Fixed seeds keep the corpus reproducible.
/// </summary>
public class FuzzTests
{
    /// <summary>Both shipped packs — adversarial input must survive everything the app runs.</summary>
    private static readonly Lazy<RuleSet> GeneralRules = new(() => RuleSet.Create([
        RulePackLoader.LoadFromFile(RepoPaths.GeneralPackPath),
        RulePackLoader.LoadFromFile(RepoPaths.FictionPackPath),
    ]));

    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    [InlineData(1337)]
    public void Random_text_never_throws(int seed)
    {
        var text = GenerateAdversarialText(new Random(seed), targetLength: 100_000);
        var result = Analyzer.Analyze(text, GeneralRules.Value);
        Assert.NotNull(result);
        Assert.True(result.Score.Sdi is >= 0 and <= 100);
    }

    [Fact]
    public void Adversarial_edge_strings_never_throw()
    {
        string[] nasty =
        [
            "",
            " ",
            "\n\n\n\n",
            new string('—', 10_000),
            new string('-', 10_000),
            string.Concat(Enumerable.Repeat("not just X, but ", 5_000)),
            string.Concat(Enumerable.Repeat("\"'“”‘’", 5_000)),
            new string('[', 20_000),
            "🚀" + new string('a', 50_000) + "🚀",
            string.Concat(Enumerable.Repeat("The x? A y. ", 8_000)),
        ];
        foreach (var text in nasty)
            _ = Analyzer.Analyze(text, GeneralRules.Value);
    }

    [Fact]
    public void Catastrophic_pattern_times_out_cleanly_instead_of_hanging()
    {
        var evil = RuleSet.Create([RulePackLoader.LoadFromJson("""
        {
          "packId": "evil", "packName": "Evil", "version": "1.0",
          "rules": [
            { "id": "evil.backtrack", "name": "Backtracker", "category": "c", "severity": "info",
              "matcher": { "type": "regex", "patterns": ["(a+)+$"] },
              "doc": { "summary": "s", "why": "w", "whenItsFine": "f", "fixes": ["x"], "examples": [] } }
          ]
        }
        """)]);
        var text = new string('a', 5_000) + "b";

        var stopwatch = Stopwatch.StartNew();
        var result = Analyzer.Analyze(text, evil);
        stopwatch.Stop();

        Assert.Empty(result.Findings);   // pattern timed out; findings degrade to none
        Assert.True(stopwatch.ElapsedMilliseconds < 5_000,
            $"Catastrophic pattern took {stopwatch.ElapsedMilliseconds} ms; the match timeout is not working.");

        // The degradation must be visible: partial analysis is never silent.
        Assert.False(result.IsComplete);
        var timedOut = Assert.Single(result.TimedOutPatterns);
        Assert.Equal("evil.backtrack", timedOut.RuleId);
        Assert.Equal("(a+)+$", timedOut.Pattern);
    }

    private static string GenerateAdversarialText(Random random, int targetLength)
    {
        string[] fragments =
        [
            "delve ", "— ", "-- ", "not just ", "but also ", "\n\n", "\"Stop!\" ", "e.g. ",
            "Dr. ", "3.14 ", "[insert ", "]] ", "The result? ", "Absolutely! ", "… ",
            "robust ", "the “quoted” ", "🚀 ", "**bold** ", "# ", "a, b, and c ",
            "It's ", "\t", "然而 ", "Ω≈ç√ ", "However, ",
        ];
        var builder = new StringBuilder(targetLength + 64);
        while (builder.Length < targetLength)
        {
            builder.Append(fragments[random.Next(fragments.Length)]);
            if (random.Next(20) == 0)
                builder.Append((char)random.Next(0x20, 0x2FFF));
        }
        return builder.ToString();
    }
}
