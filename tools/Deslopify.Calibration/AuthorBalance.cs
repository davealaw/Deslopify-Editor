using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Calibration;

/// <summary>
/// Keeps one writer's voice from becoming the definition of "human".
///
/// The modern corpus is heavily skewed by availability rather than by anything meaningful:
/// Doctorow and Watts each contribute ~35% of it simply because they put the most work
/// under a CC license. Left alone, a gate derived from it would encode their habits.
///
/// Two independent defences:
///   CAP — no author may exceed a fixed share of the sub-corpus.
///   CROSS-CHECK — every gate is computed a second time with each author weighted equally,
///   so a threshold that only survives because one prolific author dominates is visible
///   rather than silently shipped.
/// </summary>
public static class AuthorBalance
{
    /// <summary>Per-author totals, before and after capping.</summary>
    public sealed record Composition(
        string AuthorKey,
        string Author,
        string Genre,
        int WorksBefore,
        int ChunksBefore,
        int WordsBefore,
        int ChunksAfter,
        int WordsAfter,
        double ShareAfter);

    public sealed record CapResult(
        IReadOnlyList<Document> Chunks,
        IReadOnlyList<Composition> Composition,
        double CapFraction,
        int CapWords,
        int WordsBefore,
        int WordsAfter);

    /// <summary>
    /// Caps each author to <paramref name="fraction"/> of the corpus, solved to a fixed
    /// point so the guarantee is literally true: capping the biggest author shrinks the
    /// total, which lowers the cap, which may bring the next author over it. One pass would
    /// leave the capped authors above the stated share of the *resulting* corpus.
    ///
    /// Chunks are sampled at RANDOM across all of an author's works with a fixed seed —
    /// never the first N words and never whole novels. Doctorow's YA and his adult SF
    /// differ in register, so taking his first two books would just trade one bias for
    /// another.
    /// </summary>
    public static CapResult Cap(IReadOnlyList<Document> chunks, double fraction, int seed)
    {
        var byAuthor = chunks
            .GroupBy(c => c.AuthorKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var wordsBefore = chunks.Sum(c => c.Words);
        var keep = byAuthor.ToDictionary(kv => kv.Key, kv => kv.Value.Count, StringComparer.Ordinal);

        // Chunks are near-uniform in length, so capping by chunk count caps words too.
        for (var iteration = 0; iteration < 100; iteration++)
        {
            var total = keep.Sum(kv => kv.Value);
            var capChunks = Math.Max(1, (int)Math.Floor(fraction * total));
            var changed = false;

            foreach (var author in keep.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
            {
                if (keep[author] > capChunks)
                {
                    keep[author] = capChunks;
                    changed = true;
                }
            }

            if (!changed)
                break;
        }

        var kept = new List<Document>();
        foreach (var (author, all) in byAuthor.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            // Seeded so the corpus is reproducible; ordered by Id first so the shuffle does
            // not depend on the order the filesystem happened to hand back.
            //
            // StableHash, NOT string.GetHashCode(): .NET randomises string hashing per
            // process, so GetHashCode would reseed every run and quietly resample the
            // corpus — the percentiles moved between two identical runs before this was
            // fixed. A calibration corpus that changes when you look at it twice is not a
            // calibration corpus.
            var random = new Random(seed + StableHash(author));
            kept.AddRange(all
                .OrderBy(c => c.Id, StringComparer.Ordinal)
                .OrderBy(_ => random.Next())
                .Take(keep[author]));
        }

        var wordsAfter = kept.Sum(c => c.Words);
        var composition = byAuthor
            .Select(kv =>
            {
                var after = kept.Where(c => c.AuthorKey == kv.Key).ToList();
                return new Composition(
                    kv.Key,
                    kv.Value[0].Author,
                    string.Join(", ", kv.Value.Select(c => c.Genre).Distinct().OrderBy(g => g, StringComparer.Ordinal)),
                    kv.Value.Select(c => c.Id.Split('#')[0]).Distinct(StringComparer.Ordinal).Count(),
                    kv.Value.Count,
                    kv.Value.Sum(c => c.Words),
                    after.Count,
                    after.Sum(c => c.Words),
                    wordsAfter == 0 ? 0 : Math.Round(after.Sum(c => c.Words) / (double)wordsAfter, 4));
            })
            .OrderByDescending(c => c.WordsAfter)
            .ToArray();

        var finalCap = (int)Math.Floor(fraction * wordsAfter);
        return new CapResult(kept, composition, fraction, finalCap, wordsBefore, wordsAfter);
    }

    /// <summary>
    /// The gate statistic computed with every author counting once: each author's own p90,
    /// then the median across authors.
    ///
    /// Deliberately p90-per-author rather than median-per-author. The gate IS a p90;
    /// comparing a median-derived number against a p90-derived one would mix "this rule is
    /// author-sensitive" with "these are two different statistics" and make the flag
    /// meaningless.
    /// </summary>
    public static double AuthorWeightedP90(
        IReadOnlyList<Document> chunks, RuleSet singleRule, string ruleId)
    {
        var perAuthor = new List<double>();

        foreach (var group in chunks.GroupBy(c => c.AuthorKey, StringComparer.Ordinal))
        {
            var densities = group.Select(doc =>
            {
                var result = Analyzer.Analyze(doc.Text, singleRule);
                var count = result.Findings.Count(f => f.RuleId == ruleId);
                return Analyzer.DensityPer1000(count, result.WordCount);
            }).OrderBy(d => d).ToArray();

            if (densities.Length > 0)
                perAuthor.Add(Distribution.Percentile(densities, 0.90));
        }

        if (perAuthor.Count == 0)
            return 0;
        var sorted = perAuthor.OrderBy(v => v).ToArray();
        return Math.Round(Distribution.Percentile(sorted, 0.50), 4);
    }

    /// <summary>FNV-1a: stable across processes and runtimes, unlike string.GetHashCode().</summary>
    private static int StableHash(string value)
    {
        unchecked
        {
            var hash = 2166136261;
            foreach (var c in value)
                hash = (hash ^ c) * 16777619;
            return (int)(hash & 0x7FFFFFFF);
        }
    }

    /// <summary>
    /// Whether pooled and author-weighted gates disagree enough that the pooled number is
    /// really one writer's tic. The absolute floor stops trivially small densities (0.05 vs
    /// 0.10) from being flagged purely on ratio.
    /// </summary>
    public static bool IsAuthorSensitive(double pooled, double authorWeighted)
    {
        var gap = Math.Abs(pooled - authorWeighted);
        if (gap < 0.2)
            return false;
        var baseline = Math.Max(Math.Max(pooled, authorWeighted), 0.0001);
        return gap / baseline > 0.33;
    }
}
