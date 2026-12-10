using System.IO.Compression;

namespace Deslopify.App.Tests;

/// <summary>
/// Builds a real .docx from the XML parts committed under <c>tests/fixtures/docx/</c>.
///
/// The fixtures are stored as loose XML rather than binary .docx files so they are
/// reviewable in a diff — what a test asserts about extraction should be readable next to
/// the markup that produced it. Zipping them here still yields a structurally genuine
/// package, and a standard [Content_Types].xml is supplied so each fixture only has to
/// contain the parts it is actually about.
/// </summary>
internal static class DocxFixture
{
    private const string ContentTypes =
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="xml" ContentType="application/xml"/>
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Override PartName="/word/document.xml"
                    ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
        </Types>
        """;

    internal static string FixtureRoot { get; } = Path.Combine(RepoRoot(), "tests", "fixtures", "docx");

    /// <summary>Zips a fixture directory into a .docx in a temp folder and returns its path.</summary>
    internal static string Build(string caseName)
    {
        var source = Path.Combine(FixtureRoot, caseName);
        if (!Directory.Exists(source))
            throw new DirectoryNotFoundException($"No .docx fixture named '{caseName}' in {FixtureRoot}.");

        var path = Path.Combine(Path.GetTempPath(), $"deslopify-{caseName}-{Guid.NewGuid():N}.docx");
        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Order())
        {
            var relative = Path.GetRelativePath(source, file).Replace(Path.DirectorySeparatorChar, '/');
            archive.CreateEntryFromFile(file, relative);
        }

        if (!File.Exists(Path.Combine(source, "[Content_Types].xml")))
        {
            var entry = archive.CreateEntry("[Content_Types].xml");
            using var writer = new StreamWriter(entry.Open());
            writer.Write(ContentTypes);
        }

        return path;
    }

    /// <summary>Writes arbitrary parts to a .docx — for malformed cases with no fixture on disk.</summary>
    internal static string BuildFrom(params (string Name, string Content)[] parts)
    {
        var path = Path.Combine(Path.GetTempPath(), $"deslopify-adhoc-{Guid.NewGuid():N}.docx");
        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);

        foreach (var (name, content) in parts)
        {
            var entry = archive.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        return path;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Deslopify.slnx")))
            dir = dir.Parent;
        return dir?.FullName
            ?? throw new InvalidOperationException("Could not locate repo root (Deslopify.slnx) above the test bin dir.");
    }
}
