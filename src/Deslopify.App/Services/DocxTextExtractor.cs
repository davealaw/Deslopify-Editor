using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Deslopify.App.Services;

/// <summary>Raised when a file is not a readable .docx. Carries the path for the UI to report.</summary>
public sealed class DocxFormatException(string message, Exception? inner = null)
    : Exception(message, inner);

/// <summary>What extraction produced: the manuscript text, and how many paragraphs it came from.</summary>
public sealed record DocxDocument(string Text, int ParagraphCount);

/// <summary>
/// Read-only .docx text extraction (SPEC §10). A .docx is a zip of XML parts, so this reads
/// the one part that holds the manuscript with <see cref="ZipArchive"/> and
/// <see cref="XDocument"/> — no package dependency, in keeping with the rest of the project.
///
/// Fidelity here is a correctness requirement, not a nicety: this tool measures punctuation
/// density (<c>gen.em-dash-density</c>, <c>gen.curly-artifacts</c>), so an importer that
/// quietly rewrites a dash or drops a curly quote corrupts the analysis rather than merely
/// degrading it. Characters are taken verbatim from the XML text nodes; nothing is
/// normalised, substituted or re-encoded on the way through.
///
/// Two structural decisions do most of the work:
///
/// 1. Only <c>word/document.xml</c> is read. Headers, footers, footnotes, endnotes and
///    comments live in their own parts, so excluding them is a property of what we open
///    rather than a filter that can rot as the format grows.
/// 2. Only <c>w:t</c> LEAF nodes contribute text — never an ancestor container. This is the
///    same discipline the HTML corpus extractor had to learn the hard way: counting a
///    container as well as its children emits every word twice.
/// </summary>
public static class DocxTextExtractor
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace Xml = XNamespace.Xml;

    private const string DocumentPart = "word/document.xml";

    public static async Task<DocxDocument> ExtractAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer).ConfigureAwait(false);
        buffer.Position = 0;
        return Extract(buffer);
    }

    public static DocxDocument Extract(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(stream, ZipArchiveMode.Read);
        }
        catch (InvalidDataException ex)
        {
            throw new DocxFormatException("This file is not a .docx (it is not a zip archive).", ex);
        }

        using (archive)
        {
            var entry = archive.GetEntry(DocumentPart)
                ?? archive.Entries.FirstOrDefault(e =>
                    string.Equals(e.FullName, DocumentPart, StringComparison.OrdinalIgnoreCase))
                ?? throw new DocxFormatException($"This .docx has no {DocumentPart} part.");

            XDocument document;
            try
            {
                using var part = entry.Open();
                // PreserveWhitespace matters: a w:t holding nothing but a space is a
                // whitespace-only text node, and the default load would discard it —
                // silently welding two words together.
                document = XDocument.Load(part, LoadOptions.PreserveWhitespace);
            }
            catch (System.Xml.XmlException ex)
            {
                throw new DocxFormatException($"The {DocumentPart} part is not well-formed XML.", ex);
            }

            var body = document.Root?.Element(W + "body")
                ?? throw new DocxFormatException($"The {DocumentPart} part has no w:body.");

            var sink = new ParagraphSink();
            Walk(body, sink);
            var paragraphs = sink.Finish();

            // Paragraphs are joined by a BLANK line, not a single newline. TextSegmenter
            // defines a paragraph as a maximal run of non-blank lines, so joining with "\n"
            // would fuse an entire manuscript into one paragraph and quietly wreck every
            // paragraph-scoped analyzer (paragraph-punch, name-echo, repeated-opener).
            return new DocxDocument(string.Join("\n\n", paragraphs), paragraphs.Count);
        }
    }

    /// <summary>
    /// Walks the body in document order, appending only from leaves. Anything not named
    /// here is descended into, so unknown wrappers (future or exotic) neither contribute
    /// text of their own nor hide the runs inside them.
    /// </summary>
    private static void Walk(XElement element, ParagraphSink sink)
    {
        foreach (var child in element.Elements())
        {
            var name = child.Name;

            if (name == W + "p")
            {
                // Paragraphs do not nest in OOXML, so cell paragraphs and body paragraphs
                // are both leaves of this walk and cannot double-count. A w:p reached
                // through a text box is the exception, and splitting there is harmless.
                Walk(child, sink);
                sink.EndParagraph();
            }
            else if (name == W + "t")
            {
                sink.Append(TextOf(child));
            }
            else if (name == W + "br")
            {
                // A line break inside a paragraph — deliberately a single newline, so it
                // does not read as a paragraph boundary to the segmenter.
                sink.Append("\n");
            }
            else if (name == W + "tab")
            {
                sink.Append("\t");
            }
            else if (name == W + "noBreakHyphen")
            {
                sink.Append("-");
            }
            else if (name == W + "softHyphen")
            {
                // A hyphenation hint, not a character in the prose.
            }
            else if (name == W + "del")
            {
                // Tracked deletion: excluded. Its text sits in w:delText rather than w:t so
                // it would be skipped anyway; skipping the subtree makes the intent explicit.
            }
            else if (name == W + "instrText" || name == W + "delText")
            {
                // Field instruction code (PAGE \* MERGEFORMAT) and deleted text. Neither is
                // prose; extracting either injects junk into the density counts.
            }
            else if (name == Mc + "AlternateContent")
            {
                WalkAlternateContent(child, sink);
            }
            else
            {
                // Includes w:ins (tracked insertions are accepted), w:hyperlink, w:sdt,
                // w:tbl and w:r — all containers whose runs we want.
                Walk(child, sink);
            }
        }
    }

    /// <summary>
    /// mc:AlternateContent holds the SAME content twice — once per mc:Choice branch and
    /// again in mc:Fallback — so a naive descendant sweep emits it double. Exactly one
    /// branch is taken: the first Choice, or the Fallback if there is no Choice.
    /// </summary>
    private static void WalkAlternateContent(XElement alternate, ParagraphSink sink)
    {
        var branch = alternate.Element(Mc + "Choice") ?? alternate.Element(Mc + "Fallback");
        if (branch is not null)
            Walk(branch, sink);
    }

    /// <summary>
    /// Text of a w:t, verbatim when the element asks for it. Without xml:space="preserve"
    /// leading and trailing whitespace is insignificant per the OOXML spec, and trimming it
    /// is what keeps indented (pretty-printed) XML from injecting newlines into the prose.
    /// Word writes the attribute whenever the space actually matters.
    /// </summary>
    private static string TextOf(XElement text) =>
        (string?)text.Attribute(Xml + "space") == "preserve"
            ? text.Value
            : text.Value.Trim();

    /// <summary>Accumulates runs into paragraphs, dropping the blank ones.</summary>
    private sealed class ParagraphSink
    {
        private readonly List<string> _paragraphs = [];
        private readonly StringBuilder _current = new();

        internal void Append(string text) => _current.Append(text);

        internal void EndParagraph()
        {
            var text = _current.ToString();
            _current.Clear();

            // An empty w:p is a blank line, and the blank-line join already supplies the
            // separation — keeping them would only pile up consecutive blank lines.
            if (!string.IsNullOrWhiteSpace(text))
                _paragraphs.Add(text);
        }

        /// <summary>Flushes anything left outside a w:p (malformed, but never dropped).</summary>
        internal IReadOnlyList<string> Finish()
        {
            EndParagraph();
            return _paragraphs;
        }
    }
}
