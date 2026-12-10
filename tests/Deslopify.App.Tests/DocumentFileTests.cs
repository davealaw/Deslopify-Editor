using System.Text;
using Deslopify.App.Services;

namespace Deslopify.App.Tests;

public class DocumentFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("deslopify-io").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Path(string name) => System.IO.Path.Combine(_dir, name);

    [Fact]
    public async Task Round_trips_utf8_without_bom()
    {
        var path = Path("plain.txt");
        const string text = "Her heart hammered — and the em dash survived.";
        await DocumentFile.WriteAsync(path, text, DocumentEncoding.Utf8);

        var (read, encoding) = await DocumentFile.ReadAsync(path);
        Assert.Equal(text, read);
        Assert.Equal(DocumentEncoding.Utf8, encoding);
        Assert.False(encoding.HasBom);
        Assert.NotEqual(0xEF, (await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken))[0]);
    }

    [Fact]
    public async Task Detects_and_preserves_a_utf8_bom()
    {
        var path = Path("bom.md");
        const string text = "# Chapter One\n\nShe let out a breath.";
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            TestContext.Current.CancellationToken);

        var (read, encoding) = await DocumentFile.ReadAsync(path);
        Assert.Equal(DocumentEncoding.Utf8Bom, encoding);
        Assert.Equal(text, read);           // BOM is not part of the text
        Assert.DoesNotContain('﻿', read);

        await DocumentFile.WriteAsync(path, read, encoding);
        var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes.Take(3));
    }

    [Fact]
    public async Task Reads_non_ascii_content_intact()
    {
        var path = Path("unicode.txt");
        const string text = "“Smart quotes”, an ellipsis…, and an arrow → all survive.";
        await DocumentFile.WriteAsync(path, text, DocumentEncoding.Utf8);
        var (read, _) = await DocumentFile.ReadAsync(path);
        Assert.Equal(text, read);
    }

    // ---- Encoding preservation (SPEC §10) ----
    //
    // The bug these cover: every non-UTF-8 encoding was decoded correctly on open and then
    // written back as UTF-8. The manuscript's bytes changed without the writer asking, and
    // nothing said so.

    public static TheoryData<string, DocumentEncoding> Encodings => new()
    {
        { "utf16le.txt", DocumentEncoding.Utf16Le },
        { "utf16be.txt", DocumentEncoding.Utf16Be },
        { "utf32le.txt", DocumentEncoding.Utf32Le },
        { "utf32be.txt", DocumentEncoding.Utf32Be },
        { "utf8bom.txt", DocumentEncoding.Utf8Bom },
    };

    [Theory]
    [MemberData(nameof(Encodings))]
    public async Task A_file_is_saved_in_the_encoding_it_arrived_in(string name, DocumentEncoding expected)
    {
        var path = Path(name);
        const string text = "“Chapter One”\n\nShe let out a breath — and the em dash survived.";
        await File.WriteAllTextAsync(path, text, expected.Encoding, TestContext.Current.CancellationToken);

        var (read, detected) = await DocumentFile.ReadAsync(path);
        Assert.Equal(expected, detected);
        Assert.Equal(text, read);
        Assert.DoesNotContain('﻿', read);

        // The round trip a Save performs: same text, same encoding, byte-identical file.
        var before = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        await DocumentFile.WriteAsync(path, read, detected);
        var after = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task Editing_a_utf16_file_does_not_convert_it_to_utf8()
    {
        var path = Path("manuscript.txt");
        await File.WriteAllTextAsync(path, "She waited.", DocumentEncoding.Utf16Le.Encoding,
            TestContext.Current.CancellationToken);

        var (read, encoding) = await DocumentFile.ReadAsync(path);
        await DocumentFile.WriteAsync(path, read + " Then she left.", encoding);

        var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal([0xFF, 0xFE], bytes.Take(2));
        Assert.Equal(DocumentEncoding.Utf16Le, DocumentEncoding.Detect(bytes));
    }

    /// <summary>
    /// The UTF-32 LE mark begins with the whole UTF-16 LE mark, so a detector that tests the
    /// shorter one first claims every UTF-32 LE file and decodes it as gibberish.
    /// </summary>
    [Fact]
    public void Utf32_little_endian_is_not_mistaken_for_utf16()
    {
        Assert.Equal(DocumentEncoding.Utf32Le, DocumentEncoding.Detect([0xFF, 0xFE, 0x00, 0x00, 0x41]));
        Assert.Equal(DocumentEncoding.Utf16Le, DocumentEncoding.Detect([0xFF, 0xFE, 0x41, 0x00]));
    }

    [Fact]
    public void A_file_with_no_mark_is_utf8()
    {
        Assert.Equal(DocumentEncoding.Utf8, DocumentEncoding.Detect("She waited."u8));
        Assert.Equal(DocumentEncoding.Utf8, DocumentEncoding.Detect([]));
    }

    // ---- Bytes that are not what they claim to be ----

    [Fact]
    public async Task A_file_that_is_not_valid_utf8_is_refused_rather_than_damaged()
    {
        var path = Path("cp1252.txt");
        // Windows-1252: curly quotes (0x93, 0x94) and e-acute (0xE9).
        byte[] bytes = [0x93, (byte)'C', (byte)'a', (byte)'f', 0xE9, 0x94];
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<IOException>(() => DocumentFile.ReadAsync(path));

        Assert.Contains("UTF-8", ex.Message, StringComparison.Ordinal);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    // ---- Atomic replacement ----

    /// <summary>
    /// A reader holding the old file still sees the old text, which is only true when the new
    /// text arrives by rename. An in-place write truncates the very file the reader holds.
    ///
    /// macOS and Linux only: Windows refuses to rename over a file another process has open,
    /// even one opened with FileShare.Delete. What Windows does instead is the next test.
    /// </summary>
    [Fact]
    public async Task A_save_replaces_the_file_instead_of_rewriting_it_in_place()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Windows will not rename over an open file; see the Windows test below.");

        var path = Path("chapter.txt");
        await File.WriteAllTextAsync(path, "The old chapter.", TestContext.Current.CancellationToken);

        using var held = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        await DocumentFile.WriteAsync(path, "The new chapter.", DocumentEncoding.Utf8);

        using var reader = new StreamReader(held);
        Assert.Equal("The old chapter.", await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
        Assert.Equal("The new chapter.", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// On Windows, a file another program holds open cannot be replaced. The save must then
    /// FAIL — loudly, so the buffer stays dirty and close still asks — and leave the
    /// manuscript on disk exactly as it was, with no temp file left beside it.
    /// </summary>
    [Fact]
    public async Task On_windows_a_save_over_a_file_held_open_fails_and_leaves_it_whole()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("Windows file-sharing semantics only.");

        var path = Path("chapter.txt");
        await File.WriteAllTextAsync(path, "The old chapter.", TestContext.Current.CancellationToken);

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(
                () => DocumentFile.WriteAsync(path, "The new chapter.", DocumentEncoding.Utf8));
            Assert.True(ex is IOException or UnauthorizedAccessException, $"Unexpected {ex.GetType()}: {ex.Message}");
        }

        Assert.Equal("The old chapter.", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task A_save_that_fails_part_way_leaves_the_old_file_whole()
    {
        var path = Path("chapter.txt");
        await File.WriteAllTextAsync(path, "The old chapter.", TestContext.Current.CancellationToken);
        var strict = new DocumentEncoding("strict", new UTF8Encoding(false, throwOnInvalidBytes: true), false);

        // A lone surrogate cannot be encoded, so the write fails after it has started.
        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => DocumentFile.WriteAsync(path, "new \uD800 text", strict));

        Assert.Equal("The old chapter.", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task A_save_through_a_symlink_keeps_the_link()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Creating a symlink needs elevation here.");

        var target = Path("target.txt");
        var link = Path("link.txt");
        await File.WriteAllTextAsync(target, "old", TestContext.Current.CancellationToken);
        File.CreateSymbolicLink(link, target);

        await DocumentFile.WriteAsync(link, "new", DocumentEncoding.Utf8);

        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.Equal("new", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_save_keeps_the_files_permissions()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Unix file modes only.");
        if (!OperatingSystem.IsWindows())
        {
            var path = Path("private.txt");
            await File.WriteAllTextAsync(path, "old", TestContext.Current.CancellationToken);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            await DocumentFile.WriteAsync(path, "new", DocumentEncoding.Utf8);

            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
    }

    [Fact]
    public async Task A_read_only_file_is_not_replaced()
    {
        var path = Path("locked.txt");
        await File.WriteAllTextAsync(path, "old", TestContext.Current.CancellationToken);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => DocumentFile.WriteAsync(path, "new", DocumentEncoding.Utf8));
            Assert.Equal("old", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }
}
