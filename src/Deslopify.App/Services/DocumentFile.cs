using System.Collections.Concurrent;
using System.Text;

namespace Deslopify.App.Services;

/// <summary>
/// How a document was encoded on disk, so it can be written back the same way (SPEC §10).
///
/// Detection used to stop at "was there a UTF-8 BOM?", and everything else — including the
/// UTF-16 that Windows editors and several export paths still produce — was decoded correctly
/// and then silently rewritten as UTF-8. A manuscript that came in as UTF-16LE and left as
/// UTF-8 is a changed file the writer never asked for, and the tools downstream of it (a
/// collaborator's editor, a diff, a submission system) are the ones that find out.
/// </summary>
public sealed record DocumentEncoding(string Name, Encoding Encoding, bool HasBom)
{
    /// <summary>The default for a new buffer and for anything with no byte-order mark.</summary>
    public static readonly DocumentEncoding Utf8 =
        new("UTF-8", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), false);

    public static readonly DocumentEncoding Utf8Bom =
        new("UTF-8 with BOM", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), true);

    public static readonly DocumentEncoding Utf16Le =
        new("UTF-16 LE", new UnicodeEncoding(bigEndian: false, byteOrderMark: true), true);

    public static readonly DocumentEncoding Utf16Be =
        new("UTF-16 BE", new UnicodeEncoding(bigEndian: true, byteOrderMark: true), true);

    public static readonly DocumentEncoding Utf32Le =
        new("UTF-32 LE", new UTF32Encoding(bigEndian: false, byteOrderMark: true), true);

    public static readonly DocumentEncoding Utf32Be =
        new("UTF-32 BE", new UTF32Encoding(bigEndian: true, byteOrderMark: true), true);

    /// <summary>Worth telling the user about; UTF-8 without a BOM is simply the norm.</summary>
    public bool IsNoteworthy => !Equals(Utf8);

    /// <summary>
    /// Reads the byte-order mark, or its absence. Explicit rather than delegating to
    /// <see cref="StreamReader"/>'s detection because the write side has to name the same
    /// encoding back, and "whatever StreamReader.CurrentEncoding happens to be" is not a
    /// value this app can store, test, or show in a status line.
    ///
    /// UTF-32 LE is checked before UTF-16 LE: its mark starts with the UTF-16 LE one, so the
    /// looser test would claim every UTF-32 LE file.
    /// </summary>
    public static DocumentEncoding Detect(ReadOnlySpan<byte> bytes)
    {
        if (StartsWith(bytes, [0xFF, 0xFE, 0x00, 0x00])) return Utf32Le;
        if (StartsWith(bytes, [0x00, 0x00, 0xFE, 0xFF])) return Utf32Be;
        if (StartsWith(bytes, [0xEF, 0xBB, 0xBF])) return Utf8Bom;
        if (StartsWith(bytes, [0xFF, 0xFE])) return Utf16Le;
        if (StartsWith(bytes, [0xFE, 0xFF])) return Utf16Be;

        // No mark. UTF-8 is the overwhelmingly common case and is a superset of ASCII, so it
        // is the right guess; guessing anything else from byte statistics would be a coin toss
        // that silently corrupts the file it gets wrong.
        return Utf8;
    }

    private static bool StartsWith(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> prefix) =>
        bytes.Length >= prefix.Length && bytes[..prefix.Length].SequenceEqual(prefix);
}

/// <summary>Plain-text document IO (SPEC §10): .txt / .md, encoding detected and preserved.</summary>
public static class DocumentFile
{
    public static async Task<(string Text, DocumentEncoding Encoding)> ReadAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        var encoding = DocumentEncoding.Detect(bytes);

        // GetString on the whole array would decode the byte-order mark as U+FEFF and leave it
        // sitting at the head of the manuscript, where it shows up as a stray character in the
        // first finding and in every save thereafter.
        var preamble = encoding.Encoding.GetPreamble().Length;
        var body = bytes.AsSpan(Math.Min(preamble, bytes.Length));

        // Strict on purpose: a replacement character accepted here is written back over the
        // original byte at the next save.
        var strict = (Encoding)encoding.Encoding.Clone();
        strict.DecoderFallback = DecoderFallback.ExceptionFallback;
        try
        {
            return (strict.GetString(body), encoding);
        }
        catch (DecoderFallbackException ex)
        {
            throw new IOException(
                $"it is not valid {encoding.Name} text, so saving it would damage it. "
                + "Save a UTF-8 copy from the program that made it and open that.", ex);
        }
    }

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.Ordinal);

    /// <summary>
    /// Writes beside the document and renames over it, so the file on disk is always either
    /// the old manuscript or the new one and never a part of either.
    /// </summary>
    public static async Task WriteAsync(string path, string text, DocumentEncoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);

        // Encoded before the disk is touched, so a failure here costs nothing.
        byte[] bytes = [.. encoding.Encoding.GetPreamble(), .. encoding.Encoding.GetBytes(text)];

        var gate = Locks.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await ReplaceAsync(path, bytes).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task ReplaceAsync(string path, byte[] bytes)
    {
        // A rename over a symlink would replace the link, so write to what it points at.
        var info = new FileInfo(path);
        var target = info.LinkTarget is null
            ? info.FullName
            : info.ResolveLinkTarget(returnFinalTarget: true)!.FullName;

        // A rename ignores the file's own write protection, which has to be honoured here.
        var existing = new FileInfo(target);
        if (existing.Exists && existing.IsReadOnly)
            throw new UnauthorizedAccessException($"'{target}' is read-only.");

        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".deslopify-{Guid.NewGuid():N}.tmp");
        try
        {
            var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write);
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(bytes).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            if (!OperatingSystem.IsWindows() && File.Exists(target))
            {
                try
                {
                    File.SetUnixFileMode(temporary, File.GetUnixFileMode(target));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Some external volumes have no modes to copy. The save matters more.
                }
            }

            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
