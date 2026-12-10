using System.Text.Json;
using Deslopify.Core.Analysis;

namespace Deslopify.Calibration;

/// <summary>
/// One unit of analysis: a whole work, a chapter-sized chunk, or a window.
///
/// The provenance fields exist because two corpus policies depend on them:
/// <see cref="AuthorKey"/> drives the per-author cap and the author-weighted cross-check,
/// and <see cref="Translated"/> excludes the translated works from punctuation and
/// typography rules, where dash frequency reflects the translator rather than the novelist.
/// </summary>
public sealed record Document(
    string Id,
    string Source,
    string Text,
    int Words,
    string AuthorKey = "",
    string Author = "",
    string Genre = "",
    bool Translated = false,
    bool Draft = false);

/// <summary>
/// Reads the gitignored corpus cache produced by tools/corpus/fetch_corpus.py and cuts it
/// into units of analysis.
///
/// Chunking is by WORD COUNT, not by character count or chapter heading: densities are
/// per-1000-words, so equal-word units keep every sample equally weighted. Chapter
/// detection would be a heuristic per publisher and would bias the sample by work.
/// </summary>
public static class Corpus
{
    public static string CacheRoot { get; } =
        Path.Combine(RepoRoot(), "tools", "corpus-cache");

    public static IReadOnlyList<Document> LoadHuman() => Load("human", "gutenberg");

    public static IReadOnlyList<Document> LoadAi() => Load("ai", "storyscope");

    /// <summary>
    /// Modern CC-licensed fiction. Metadata comes from corpus-lock.json rather than the
    /// filenames: author, genre and translation status are calibration policy inputs, so
    /// they have to travel with the text rather than be re-guessed from a path.
    /// </summary>
    public static IReadOnlyList<Document> LoadModern()
    {
        var lockPath = Path.Combine(RepoRoot(), "tools", "corpus", "corpus-lock.json");
        if (!File.Exists(lockPath))
            throw new FileNotFoundException(
                $"{lockPath} missing.\nRun: python3 tools/corpus/fetch_corpus.py --modern");

        using var document = JsonDocument.Parse(File.ReadAllText(lockPath));
        if (!document.RootElement.TryGetProperty("modern", out var entries))
            throw new InvalidOperationException(
                "corpus-lock.json has no 'modern' tier.\nRun: python3 tools/corpus/fetch_corpus.py --modern");

        var dir = Path.Combine(CacheRoot, "modern");
        var documents = new List<Document>();

        foreach (var entry in entries.EnumerateArray())
        {
            var id = entry.GetProperty("id").GetString()!;
            var path = Path.Combine(dir, id + ".txt");
            if (!File.Exists(path))
                throw new FileNotFoundException($"Cached text missing for '{id}': {path}");

            var text = File.ReadAllText(path);
            documents.Add(new Document(
                id, "modern", text, Analyzer.CountWords(text),
                AuthorKey: entry.GetProperty("author_key").GetString()!,
                Author: entry.GetProperty("author").GetString()!,
                Genre: entry.GetProperty("genre").GetString()!,
                Translated: entry.GetProperty("translated").GetBoolean(),
                // Pre-copyedit text. Admitted for craft rules, barred from punctuation
                // ones, and never sufficient on its own to promote a rule.
                Draft: entry.TryGetProperty("draft", out var d) && d.GetBoolean()));
        }

        return documents.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
    }

    private static IReadOnlyList<Document> Load(string folder, string source)
    {
        var dir = Path.Combine(CacheRoot, folder);
        if (!Directory.Exists(dir))
            throw new DirectoryNotFoundException(
                $"Corpus cache missing: {dir}\nRun: python3 tools/corpus/fetch_corpus.py --all");

        return Directory.EnumerateFiles(dir, "*.txt")
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(path =>
            {
                var text = File.ReadAllText(path);
                return new Document(
                    Path.GetFileNameWithoutExtension(path), source, text, Analyzer.CountWords(text));
            })
            .Where(d => d.Words > 0)
            .ToArray();
    }

    /// <summary>
    /// Cuts a document into consecutive <paramref name="targetWords"/>-word units.
    /// A trailing remainder shorter than half the target is dropped rather than kept: a
    /// 300-word tail yields wild densities (one match = 3.3/1000) that would fatten the
    /// upper percentiles with an artifact of chunking rather than a fact about prose.
    /// </summary>
    public static IEnumerable<Document> Chunk(Document doc, int targetWords)
    {
        var words = TextSegmenter.Segment(doc.Text).Words;
        for (var i = 0; i < words.Count; i += targetWords)
        {
            var take = Math.Min(targetWords, words.Count - i);
            if (take < targetWords / 2)
                yield break;

            var start = words[i].Start;
            var end = words[i + take - 1].End;
            // `with` rather than a fresh Document: every chunk must keep its author and
            // translation status, which the cap and the punctuation exclusion depend on.
            yield return doc with
            {
                Id = $"{doc.Id}#{i / targetWords}",
                Text = doc.Text[start..end],
                Words = take,
            };
        }
    }

    /// <summary>Overlapping windows for the SPEC §15 experiment (max-window gating).</summary>
    public static IEnumerable<Document> Windows(Document doc, int windowWords, int stepWords)
    {
        var words = TextSegmenter.Segment(doc.Text).Words;
        if (words.Count <= windowWords)
        {
            yield return doc;
            yield break;
        }

        for (var i = 0; i + windowWords <= words.Count; i += stepWords)
        {
            var start = words[i].Start;
            var end = words[i + windowWords - 1].End;
            yield return doc with
            {
                Id = $"{doc.Id}@{i}",
                Text = doc.Text[start..end],
                Words = windowWords,
            };
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Deslopify.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Could not locate repo root.");
    }
}
