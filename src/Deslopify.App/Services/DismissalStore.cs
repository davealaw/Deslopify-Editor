using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Deslopify.Core.Models;

namespace Deslopify.App.Services;

/// <summary>
/// Identifies a dismissed finding across sessions without relying on character offsets,
/// which drift as soon as the document is edited: the rule, the exact matched text, and
/// which occurrence of that pair it is in document order.
/// </summary>
public sealed record DismissalKey(string RuleId, string MatchedText, int OccurrenceIndex);

/// <summary>
/// A discourse observation the writer has considered and decided to keep (SPEC §9.5). The
/// dismissal equivalent for the chapter review: without it, every re-run would re-raise a
/// choice the writer already weighed, which is exactly the nagging the rest of the app
/// avoids.
///
/// Identity is the checklist item plus a fingerprint of the passage the observation cited,
/// because the observation's own wording is model-generated and differs between runs. A
/// re-run that cites the SAME passage under the same item stays marked; one that cites a
/// different passage surfaces as new, which is correct — it is a note about other prose.
/// </summary>
public sealed record DiscourseAnnotationKey(string ItemId, string CitationFingerprint)
{
    /// <summary>
    /// Keys an observation by its item and its first citation. An observation with no
    /// citation keys on the item alone (empty fingerprint), which reads as "I have considered
    /// this item" — the best available identity when there is no passage to point at.
    /// </summary>
    public static DiscourseAnnotationKey For(string itemId, IEnumerable<string> citations)
    {
        var first = citations?.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
        return new DiscourseAnnotationKey(itemId, first is null ? string.Empty : Fingerprint(first));
    }

    /// <summary>
    /// Survives the re-quoting a second run does: case, whitespace and punctuation are
    /// normalized away before hashing, so smart quotes or a trimmed ellipsis don't produce a
    /// different key for the same passage.
    /// </summary>
    internal static string Fingerprint(string citation)
    {
        var normalized = new StringBuilder();
        var lastWasSpace = true;

        foreach (var c in citation)
        {
            if (char.IsLetterOrDigit(c))
            {
                normalized.Append(char.ToLowerInvariant(c));
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                normalized.Append(' ');
                lastWasSpace = true;
            }
        }

        var text = normalized.ToString().Trim();
        if (text.Length > 200)
            text = text[..200];

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 8);
    }
}

public sealed class DismissalDocument
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 2;

    [JsonPropertyName("dismissed")]
    public List<DismissalKey> Dismissed { get; set; } = [];

    /// <summary>Absent in v1 sidecars, which deserialize to an empty list.</summary>
    [JsonPropertyName("discourseKept")]
    public List<DiscourseAnnotationKey> DiscourseKept { get; set; } = [];

    /// <summary>There is a sidecar and it could not be read, so this emptiness means nothing.</summary>
    [JsonIgnore]
    public bool Unreadable { get; init; }
}

/// <summary>
/// The per-document sidecar (SPEC §10): "&lt;filename&gt;.deslop.json" beside the document.
/// Everything here is optional — deleting the sidecar loses dismissals and nothing else.
/// </summary>
public static class DismissalStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public static string SidecarPathFor(string documentPath) => documentPath + ".deslop.json";

    /// <summary>Everything the sidecar holds. Missing, corrupt or v1 files load as defaults.</summary>
    public static async Task<DismissalDocument> LoadDocumentAsync(string documentPath)
    {
        var path = SidecarPathFor(documentPath);
        Unread.TryRemove(Path.GetFullPath(path), out _);
        if (!File.Exists(path))
            return new DismissalDocument();

        try
        {
            var stream = File.OpenRead(path);
            await using var closing = stream.ConfigureAwait(false);
            return await JsonSerializer.DeserializeAsync<DismissalDocument>(stream, Options)
                .ConfigureAwait(false) ?? new DismissalDocument();
        }
        catch (Exception)
        {
            // A corrupt or unreadable sidecar must never block opening the document, and the
            // catch is broad because that promise is unconditional. Enumerating types was the
            // bug: the list read as thorough while omitting UnauthorizedAccessException, which
            // does not derive from IOException — so a sidecar with the wrong permissions threw
            // straight past a handler whose own comment said it could not. Any failure to read
            // an OPTIONAL file means the same thing, which is "carry on without it", so there
            // is nothing for a type test to decide here.
            Unread[Path.GetFullPath(path)] = true;
            return new DismissalDocument { Unreadable = true };
        }
    }

    /// <summary>Sidecars that exist and could not be read, which a save must not destroy.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Unread =
        new(StringComparer.Ordinal);

    public static async Task<HashSet<DismissalKey>> LoadAsync(string documentPath) =>
        (await LoadDocumentAsync(documentPath).ConfigureAwait(false)).Dismissed.ToHashSet();

    /// <summary>
    /// One lock per sidecar path. PER PATH rather than one global lock because sidecars belong
    /// to documents: two windows on two manuscripts have no reason to wait for each other, and
    /// the contention that matters is always within a single file.
    ///
    /// This is the concurrency fix that landed for <see cref="SettingsStore"/> and was not
    /// carried next door, although the trigger is the same and the data is less replaceable —
    /// dismissals and kept marks are the writer's own judgements, and settings are not.
    /// Dismissing a finding and marking an observation both write here, and both are ordinary
    /// things to do in quick succession.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Locks =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Writes both halves of the sidecar. They are saved together on purpose: each is
    /// optional, but a save that knew about only one would delete the other.
    ///
    /// Serialised per path and written temp-then-rename, so overlapping saves cannot truncate
    /// and interleave into the live file, and an interrupted write cannot leave a valid path
    /// pointing at unparseable JSON — which reads as "no dismissals" on the next open.
    /// </summary>
    public static async Task SaveAsync(
        string documentPath,
        IReadOnlyCollection<DismissalKey> dismissed,
        IReadOnlyCollection<DiscourseAnnotationKey> discourseKept)
    {
        var path = SidecarPathFor(documentPath);
        var gate = Locks.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Unread.ContainsKey(Path.GetFullPath(path)))
            {
                // Nothing to add is no reason to remove what was never seen.
                if (dismissed.Count == 0 && discourseKept.Count == 0)
                    return;

                UnreadableFile.SetAside(path);
                Unread.TryRemove(Path.GetFullPath(path), out _);
            }

            // The delete is inside the lock too: outside it, a "nothing to save" call could
            // remove the file a concurrent write had just finished producing.
            if (dismissed.Count == 0 && discourseKept.Count == 0)
            {
                if (File.Exists(path))
                    File.Delete(path);   // don't litter sidecars that say nothing
                return;
            }

            var document = new DismissalDocument
            {
                Dismissed = dismissed
                    .OrderBy(d => d.RuleId, StringComparer.Ordinal)
                    .ThenBy(d => d.MatchedText, StringComparer.Ordinal)
                    .ThenBy(d => d.OccurrenceIndex)
                    .ToList(),
                DiscourseKept = discourseKept
                    .OrderBy(a => a.ItemId, StringComparer.Ordinal)
                    .ThenBy(a => a.CitationFingerprint, StringComparer.Ordinal)
                    .ToList(),
            };

            var temporary = path + ".tmp";
            // As in SettingsStore: the close must not need the caller's thread.
            var stream = File.Create(temporary);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, document, Options).ConfigureAwait(false);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Assigns each finding its stable identity. Findings must arrive in document order so
    /// the occurrence counter is reproducible across runs.
    /// </summary>
    public static Dictionary<Finding, DismissalKey> BuildKeys(IEnumerable<Finding> findingsInDocumentOrder)
    {
        var counters = new Dictionary<(string, string), int>();
        var keys = new Dictionary<Finding, DismissalKey>();

        foreach (var finding in findingsInDocumentOrder)
        {
            var pair = (finding.RuleId, finding.MatchedText);
            counters.TryGetValue(pair, out var seen);
            counters[pair] = seen + 1;
            keys[finding] = new DismissalKey(finding.RuleId, finding.MatchedText, seen);
        }

        return keys;
    }
}
