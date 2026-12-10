using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Deslopify.Core.Analysis;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.Calibration;

/// <summary>
/// Threshold calibration harness (SPEC §12 Phase 4, §15). Not part of the shipped app.
///
///   python3 tools/corpus/fetch_corpus.py --all      # once
///   dotnet run --project tools/Deslopify.Calibration -c Release
///
/// Writes docs/calibration-data.json. The prose report (docs/calibration.md) is written
/// from those numbers, so the report can never drift from the measurements.
/// </summary>
public static class Program
{
    private const int ChunkWords = 3000;      // the app's unit of analysis: a chapter
    private const int DocWords = 5000;        // §15 comparison unit, matched to AI story length
    private const int WindowWords = 2000;     // §15 candidate window (SPEC §15: "≥ ~2k words")
    private const int WindowStep = 500;
    private const int SweepSample = 400;      // structural sweeps re-segment per config; subsample
    private const int SweepSeed = 20260731;

    /// <summary>
    /// No author may exceed this share of the modern sub-corpus. With ~7 authors an equal
    /// split would be 14.3%, so this is deliberately close to equal representation: voice
    /// diversity matters more here than volume, and the corpus is skewed by who happened to
    /// choose a CC license rather than by anything about prose.
    /// </summary>
    private const double AuthorCapFraction = 0.15;
    private const int AuthorCapSeed = 20260731;

    public static int Main()
    {
        var stopwatch = Stopwatch.StartNew();
        var repoRoot = FindRepoRoot();

        var packs = new[]
        {
            RulePackLoader.LoadFromFile(Path.Combine(repoRoot, "src", "rulepacks", "general.json")),
            RulePackLoader.LoadFromFile(Path.Combine(repoRoot, "src", "rulepacks", "fiction.json")),
        };
        var rules = RuleSet.Create(packs);
        var allRules = rules.Rules;
        Registers.AssertComplete(allRules.Select(r => r.Id));
        Console.WriteLine($"Rules: {allRules.Count} across {packs.Length} packs");

        var humanWorks = Corpus.LoadHuman();
        var modernWorks = Corpus.LoadModern();
        var aiStories = Corpus.LoadAi();
        Console.WriteLine($"Gutenberg: {humanWorks.Count} works, {humanWorks.Sum(d => (long)d.Words):N0} words");
        Console.WriteLine($"Modern:    {modernWorks.Count} works, {modernWorks.Sum(d => (long)d.Words):N0} words, "
                          + $"{modernWorks.Select(w => w.AuthorKey).Distinct().Count()} authors");
        Console.WriteLine($"AI:        {aiStories.Count} stories, {aiStories.Sum(d => (long)d.Words):N0} words");

        var humanChunks = humanWorks.SelectMany(w => Corpus.Chunk(w, ChunkWords)).ToArray();
        var aiChunks = aiStories.SelectMany(w => Corpus.Chunk(w, ChunkWords)).ToArray();
        var humanDocs = humanWorks.SelectMany(w => Corpus.Chunk(w, DocWords)).ToArray();

        var uncappedModern = modernWorks.SelectMany(w => Corpus.Chunk(w, ChunkWords)).ToArray();
        var cap = AuthorBalance.Cap(uncappedModern, AuthorCapFraction, AuthorCapSeed);
        var modernChunks = cap.Chunks;
        // Punctuation and typography rules see neither translations (translator house
        // style) nor pre-copyedit drafts (copy editing is the pass that normalises dashes
        // and quotes). Both would measure something other than published English practice.
        var modernNoTranslation = modernChunks.Where(c => !c.Translated && !c.Draft).ToArray();
        var modernNoDrafts = modernChunks.Where(c => !c.Draft).ToArray();
        var combinedChunks = humanChunks.Concat(modernChunks).ToArray();

        Console.WriteLine($"\nModern composition (per-author cap {AuthorCapFraction:P0}, "
                          + $"{cap.WordsBefore:N0} → {cap.WordsAfter:N0} words):");
        Console.WriteLine($"  {"author",-18}{"genre",-26}{"works",6}{"chunks before",15}{"after",8}{"words after",14}{"share",8}");
        foreach (var c in cap.Composition)
            Console.WriteLine($"  {c.AuthorKey,-18}{Trim(c.Genre, 25),-26}{c.WorksBefore,6}{c.ChunksBefore,15}"
                              + $"{c.ChunksAfter,8}{c.WordsAfter,14:N0}{c.ShareAfter,8:P1}");
        Console.WriteLine($"Units: {humanChunks.Length} Gutenberg / {modernChunks.Count} modern "
                          + $"({modernNoTranslation.Length} non-translated) / {aiChunks.Length} AI chunks of ~{ChunkWords}w");

        Console.WriteLine("\n[1/5] density distributions");
        var humanChunkPass = Time("      Gutenberg chunks", () => Measurement.Run(humanChunks, rules, allRules));
        var modernPass = Time("      modern chunks", () => Measurement.Run(modernChunks, rules, allRules));
        var modernNoTransPass = Time("      modern (punctuation-eligible)", () => Measurement.Run(modernNoTranslation, rules, allRules));
        var modernNoDraftPass = Time("      modern (no drafts)", () => Measurement.Run(modernNoDrafts, rules, allRules));
        var combinedPass = Time("      combined human", () => Measurement.Run(combinedChunks, rules, allRules));
        var aiChunkPass = Time("      AI chunks", () => Measurement.Run(aiChunks, rules, allRules));
        var humanWorkPass = Time("      Gutenberg whole works", () => Measurement.Run(humanWorks, rules, allRules));
        var aiStoryPass = Time("      AI whole stories", () => Measurement.Run(aiStories, rules, allRules));

        Console.WriteLine("\n[2/5] author-weighted cross-check (each author counts once)");
        var authorWeighted = Time("      per-author p90", () => allRules.ToDictionary(
            r => r.Id,
            r => AuthorBalance.AuthorWeightedP90(
                Recommend.PunctuationRules.Contains(r.Id) ? modernNoTranslation : modernChunks,
                RuleSet.Create(packs, x => x.Id == r.Id),
                r.Id),
            StringComparer.Ordinal));
        var authorWeightedNoDraft = Time("      per-author p90 (no drafts)", () => allRules.ToDictionary(
            r => r.Id,
            r => AuthorBalance.AuthorWeightedP90(
                modernNoDrafts, RuleSet.Create(packs, x => x.Id == r.Id), r.Id),
            StringComparer.Ordinal));

        Console.WriteLine("\n[3/5] structural metric probes");
        var uniformity = allRules.Single(r => r.Id == "gen.sentence-uniformity");
        var diversity = allRules.Single(r => r.Id == "gen.vocab-diversity");
        var cvProbe = Time("      sentence CV", () => Probes.SentenceCv(uniformity, humanChunks, aiChunks));
        var mattrProbe = Time("      MATTR", () => Probes.Mattr(diversity, humanChunks, aiChunks));

        Console.WriteLine("\n[4/5] structural parameter sweeps (modern human vs AI)");
        // Swept against MODERN human prose: a structural parameter that keeps Victorian
        // fiction quiet is not the question any more. fic.paragraph-punch in particular is
        // a modern commercial habit and Gutenberg was always the wrong yardstick for it.
        var humanSample = Sample(modernChunks, SweepSample);
        var aiSample = Sample(aiChunks, SweepSample);
        var sweeps = new List<Probes.Sweep>();
        foreach (var (ruleId, parameter, candidates) in new (string, string, double[])[]
                 {
                     ("gen.repeated-opener", "minRepeats", [3, 4, 5, 6]),
                     ("gen.dead-metaphor", "minOccurrences", [10, 15, 20]),
                     ("gen.dead-metaphor", "minPer1000Words", [5, 8, 12]),
                     ("fic.paragraph-punch", "minConsecutive", [3, 4, 5, 6]),
                     ("fic.paragraph-punch", "maxWords", [4, 6, 8]),
                     ("fic.echo-name", "minOccurrences", [3, 4, 5]),
                     // Both of these fire BELOW their threshold, so the sweep runs downward
                     // from the shipped value to find where human prose stops tripping it.
                     ("gen.sentence-uniformity", "maxCv", [0.28, 0.40, 0.50]),
                     ("gen.vocab-diversity", "minMattr", [0.62, 0.68, 0.70, 0.72]),
                 })
        {
            var rule = allRules.Single(r => r.Id == ruleId);
            sweeps.Add(Time($"      {ruleId} ({parameter})",
                () => Probes.Parameter(rule, parameter, candidates, humanSample, aiSample)));
        }

        // paragraph-punch stays noisy at every single-lever setting (maxWords=4 alone still
        // fires on 27% of human chapters), so the two levers are measured together.
        var punch = allRules.Single(r => r.Id == "fic.paragraph-punch");
        sweeps.Add(Time("      fic.paragraph-punch (combined)", () => Probes.Combination(
            punch,
            [
                Combo(("maxWords", 4), ("minConsecutive", 4)),
                Combo(("maxWords", 4), ("minConsecutive", 5)),
                Combo(("maxWords", 5), ("minConsecutive", 5)),
                Combo(("maxWords", 4), ("minConsecutive", 6)),
                Combo(("maxWords", 3), ("minConsecutive", 4)),
            ],
            humanSample, aiSample)));

        Console.WriteLine("\n[5/5] §15 windowed-gating experiment");
        var window = Time("      whole-doc vs max-window", () => WindowExperiment.Run(
            humanDocs, aiStories, rules, allRules, WindowWords, WindowStep, Console.WriteLine));
        Console.WriteLine($"      mean TPR@FPR≤10%: whole {window.MeanWholeTpr:P1} / window {window.MeanWindowTpr:P1}");
        Console.WriteLine($"      rules improved {window.RulesImproved}, degraded {window.RulesDegraded}");

        // The four whole-document fixtures carry the ordering invariant the whole catalogue
        // is judged by (SPEC §13). Reporting them alongside the corpus numbers means a
        // recalibration and its effect on the snapshots are visible in one artifact.
        var generalOnly = RuleSet.Create([packs[0]]);
        var fixtureScores = new[] { "llm-chapter.txt", "hybrid.txt", "persuasion-excerpt.txt", "public-domain-excerpt.txt" }
            .ToDictionary(
                name => name,
                name => Math.Round(Analyzer.Analyze(
                    File.ReadAllText(Path.Combine(repoRoot, "tests", "fixtures", "documents", name)),
                    generalOnly).Score.Sdi, 2));
        Console.WriteLine("\nDocument fixtures (General pack, as DocumentSnapshotTests scores them):");
        foreach (var (name, sdi) in fixtureScores)
            Console.WriteLine($"      {name,-28} SDI {sdi,6:0.00}");
        var ordered = fixtureScores["llm-chapter.txt"] > fixtureScores["hybrid.txt"]
            && fixtureScores["hybrid.txt"] > fixtureScores["persuasion-excerpt.txt"]
            && fixtureScores["persuasion-excerpt.txt"] > fixtureScores["public-domain-excerpt.txt"];
        Console.WriteLine($"      ordering invariant (llm > hybrid > persuasion > pride): {(ordered ? "HOLDS" : "**VIOLATED**")}");

        var populations = new Recommend.Populations(
            humanChunkPass, modernPass, modernNoTransPass, combinedPass, aiChunkPass,
            authorWeighted,
            authorWeightedNoDraft,
            modernChunks.Select(c => c.AuthorKey).Distinct(StringComparer.Ordinal).Count(),
            modernChunks.Sum(c => (long)c.Words),
            modernNoTranslation.Select(c => c.AuthorKey).Distinct(StringComparer.Ordinal).Count(),
            modernNoTranslation.Sum(c => (long)c.Words),
            modernNoDraftPass,
            modernNoDrafts.Select(c => c.AuthorKey).Distinct(StringComparer.Ordinal).Count(),
            modernNoDrafts.Sum(c => (long)c.Words));

        var recommendations = Recommend.All(allRules, populations, Registers.ByRule);
        var changed = recommendations.Count(r => r.Changed);
        var worstCurrent = recommendations
            .OrderByDescending(r => r.CurrentHumanFireRate)
            .Take(5)
            .Select(r => $"{r.RuleId} {r.CurrentHumanFireRate:P0}");
        Console.WriteLine($"\nRecommendations: {changed}/{recommendations.Count} rules change");
        Console.WriteLine($"  noisiest today (human chunks firing): {string.Join(", ", worstCurrent)}");

        var timedOut = humanChunkPass.TimedOut.Concat(aiChunkPass.TimedOut).Distinct().ToArray();
        if (timedOut.Length > 0)
            Console.WriteLine($"\nWARNING: regex timeouts (results partial) in: {string.Join(", ", timedOut)}");

        var output = new
        {
            generated = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            corpora = new
            {
                human = new
                {
                    source = "Project Gutenberg",
                    works = humanWorks.Count,
                    words = humanWorks.Sum(d => (long)d.Words),
                    chunks = humanChunks.Length,
                    note = "pre-1930 fiction; Austen excluded (held out as validation fixtures)",
                },
                modern = new
                {
                    source = "CC-licensed, professionally edited, pre-2022 (docs/corpus-sources.md)",
                    works = modernWorks.Count,
                    wordsBeforeCap = cap.WordsBefore,
                    wordsAfterCap = cap.WordsAfter,
                    chunks = modernChunks.Count,
                    chunksNoTranslations = modernNoTranslation.Length,
                    authors = modernChunks.Select(c => c.AuthorKey).Distinct(StringComparer.Ordinal).Count(),
                    authorCapFraction = AuthorCapFraction,
                    composition = cap.Composition,
                    note = "per-author cap solved to a fixed point; chunks sampled at random "
                           + "across each author's works with a fixed seed",
                },
                ai = new
                {
                    source = "StoryScope stories_test (5 models)",
                    stories = aiStories.Count,
                    words = aiStories.Sum(d => (long)d.Words),
                    chunks = aiChunks.Length,
                },
            },
            promotionFloor = new
            {
                minAuthors = Recommend.PromotionMinAuthors,
                minWords = Recommend.PromotionMinWords,
                note = "a rule may only be re-tagged corpus-calibrated on this much modern "
                       + "evidence, and only if it is not author-sensitive",
            },
            units = new { chunkWords = ChunkWords, docWords = DocWords, windowWords = WindowWords, windowStep = WindowStep },
            rules = allRules.Select(r => new
            {
                id = r.Id,
                severity = r.Severity.ToString(),
                matcher = r.Matcher.GetType().Name.Replace("Matcher", string.Empty),
                current = new
                {
                    gatePer1000 = r.Frequency?.Per1000Words,
                    gateMinCount = r.Frequency?.MinCount,
                    saturationDensity = r.SaturationDensity,
                    parameters = (r.Matcher as StructuralMatcher)?.Parameters,
                },
                register = Registers.For(r.Id),
                humanChunk = humanChunkPass.ByRule[r.Id],
                modernChunk = modernPass.ByRule[r.Id],
                modernChunkPunctuationEligible = modernNoTransPass.ByRule[r.Id],
                modernChunkNoDrafts = modernNoDraftPass.ByRule[r.Id],
                combinedChunk = combinedPass.ByRule[r.Id],
                aiChunk = aiChunkPass.ByRule[r.Id],
                humanWork = humanWorkPass.ByRule[r.Id],
                aiStory = aiStoryPass.ByRule[r.Id],
                modernAuthorWeightedP90 = authorWeighted[r.Id],
                // Fire rate = the rule's false-positive rate on that human population at the
                // gate currently shipped. Reported per population because a modern-derived
                // gate can be quiet on modern prose and loud on Victorian prose, and a single
                // pooled number would hide exactly that trade.
                fireRateAtCurrentGate = new
                {
                    gutenberg = humanChunkPass.FireRateAtCurrentGate[r.Id],
                    modern = modernPass.FireRateAtCurrentGate[r.Id],
                    combined = combinedPass.FireRateAtCurrentGate[r.Id],
                    ai = aiChunkPass.FireRateAtCurrentGate[r.Id],
                },
            }).ToArray(),
            recommendations,
            fixtureScores,
            orderingInvariantHolds = ordered,
            structuralProbes = new[] { cvProbe, mattrProbe },
            structuralSweeps = sweeps,
            windowExperiment = window,
            timedOut,
        };

        var docs = Path.Combine(repoRoot, "docs");
        Directory.CreateDirectory(docs);
        var path = Path.Combine(docs, "calibration-data.json");
        File.WriteAllText(path, JsonSerializer.Serialize(output, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        }) + "\n");

        Console.WriteLine($"\nWrote docs/calibration-data.json in {stopwatch.Elapsed.TotalSeconds:0}s");
        return 0;
    }

    private static string Trim(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "…";

    private static Dictionary<string, double> Combo(params (string Key, double Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    private static T Time<T>(string label, Func<T> work)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = work();
        Console.WriteLine($"{label}: {stopwatch.Elapsed.TotalSeconds:0.0}s");
        return result;
    }

    /// <summary>Deterministic subsample — resampling must not silently move the numbers.</summary>
    private static IReadOnlyList<Document> Sample(IReadOnlyList<Document> docs, int count)
    {
        if (docs.Count <= count)
            return docs;
        var random = new Random(SweepSeed);
        return docs.OrderBy(_ => random.Next()).Take(count).ToArray();
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Deslopify.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Could not locate repo root.");
    }
}
