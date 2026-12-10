using System.Diagnostics;
using System.Text;
using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;
using Deslopify.Core.Tests.Fixtures;

namespace Deslopify.Core.Tests.Analysis;

/// <summary>
/// Timing tests run in their own collection with parallelization off, so they run alone after
/// everything else. Run alongside other tests, a timing test measures its neighbours — and its
/// busy loop starves them, which once tripped an unrelated regex timeout on a 2-vCPU runner.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingCollection
{
    public const string Name = "Timing";
}

[Collection(TimingCollection.Name)]
public class PerformanceTests
{
    /// <summary>SPEC §4.2 budget, asserted in Release; Debug gets a smoke threshold so local runs never flake.</summary>
#if DEBUG
    private const long BudgetMs = 1_000;
#else
    private const long BudgetMs = 250;
#endif

    [Fact]
    [Trait("Category", "Performance")]
    public void Every_shipped_pack_analyzes_15k_words_within_budget()
    {
        // Measure what actually ships: the app loads General + Fiction together.
        var rules = RuleSet.Create([
            RulePackLoader.LoadFromFile(RepoPaths.GeneralPackPath),
            RulePackLoader.LoadFromFile(RepoPaths.FictionPackPath),
        ]);
        var text = Generate15kWordChapter();
        var wordCount = Analyzer.CountWords(text);
        Assert.InRange(wordCount, 14_000, 17_000);

        _ = Analyzer.Analyze(text, rules);   // warm-up: JIT + lazy regex compilation

        var best = long.MaxValue;
        for (var run = 0; run < 3; run++)
        {
            var stopwatch = Stopwatch.StartNew();
            var result = Analyzer.Analyze(text, rules);
            stopwatch.Stop();
            best = Math.Min(best, stopwatch.ElapsedMilliseconds);
            Assert.NotEmpty(result.Findings);   // the fixture is deliberately sloppy
            Assert.True(result.IsComplete, "A pattern timed out — the measurement is not comparable.");
        }

        Assert.True(best <= BudgetMs,
            $"Best of 3 runs took {best} ms for {wordCount} words across {rules.Rules.Count} rules; " +
            $"budget is {BudgetMs} ms.");
    }

    private static string Generate15kWordChapter()
    {
        // Deterministic pseudo-chapter mixing clean prose with slop so most rules do real work.
        string[] sentences =
        [
            "The harbor woke before the town did, and the gulls took attendance over the seawall.",
            "It's worth noting that the ferry played a vital role in the region's rich maritime heritage.",
            "She counted crates, mended ladders, and argued with wasps until the light failed her.",
            "The initiative wasn't just ambitious — it was a testament to their comprehensive, robust planning.",
            "Rain came sideways off the water and the stove smoked like it held a grudge.",
            "Despite these challenges, the cooperative continued to thrive, underscoring its enduring legacy.",
            "He said less than the weather did, which that winter was saying quite a lot.",
            "Let's delve into the myriad factors that facilitate a holistic understanding of the landscape.",
            "The result? Devastating. The worst part? Nobody saw it coming at all.",
            "However, observers have noted that experts believe the paradigm will seamlessly shift again.",
        ];
        var builder = new StringBuilder(120_000);
        var random = new Random(2026);
        var words = 0;
        while (words < 15_000)
        {
            var sentence = sentences[random.Next(sentences.Length)];
            builder.Append(sentence).Append(' ');
            words += sentence.Count(c => c == ' ') + 1;
            if (random.Next(6) == 0)
                builder.Append("\n\n");
        }
        return builder.ToString();
    }
}
