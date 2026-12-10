using Deslopify.App.Services;
using Deslopify.Core.Analysis;

namespace Deslopify.App.Tests;

/// <summary>
/// .docx import (SPEC §10). Extraction fidelity is a correctness requirement rather than a
/// nicety: the tool measures punctuation density, so an importer that rewrites a dash or
/// drops a curly quote corrupts the analysis instead of merely degrading it.
/// </summary>
public class DocxTextExtractorTests
{
    private static async Task<DocxDocument> ExtractAsync(string caseName) =>
        await DocxTextExtractor.ExtractAsync(DocxFixture.Build(caseName));

    // ---- Punctuation: the check that validated the Warbreaker conversion ----

    [Theory]
    [InlineData('—', 2)]   // em dash
    [InlineData('–', 2)]   // en dash
    [InlineData('“', 2)]   // left double quotation mark
    [InlineData('”', 2)]   // right double quotation mark
    [InlineData('’', 3)]   // right single quotation mark (apostrophe)
    [InlineData('…', 2)]   // horizontal ellipsis
    public async Task Punctuation_survives_extraction_with_exact_counts(char character, int expected)
    {
        var extracted = await ExtractAsync("punctuation");
        Assert.Equal(expected, extracted.Text.Count(c => c == character));
    }

    [Fact]
    public async Task Punctuation_characters_are_not_substituted_by_ascii_equivalents()
    {
        var extracted = await ExtractAsync("punctuation");

        // The failure mode that matters is silent transliteration: an em dash arriving as
        // "--", a curly quote as '"'. Neither ASCII form is in the fixture at all.
        Assert.DoesNotContain("--", extracted.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"", extracted.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("...", extracted.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("'", extracted.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_punctuation_fixture_extracts_byte_for_byte()
    {
        var extracted = await ExtractAsync("punctuation");

        Assert.Equal(
            "A—B—C\n\n"
            + "1943–1945 and 10–20\n\n"
            + "“Hello,” she said. “Go.”\n\n"
            + "It’s Tom’s dog’s bone.\n\n"
            + "Wait… really…\n\n"
            + "Hello world\n\n"
            + "trimmed",
            extracted.Text);
    }

    [Fact]
    public async Task Runs_split_mid_word_rejoin_without_losing_the_space_between_them()
    {
        // xml:space="preserve" on a w:t holding a trailing space. Ignoring the attribute —
        // or letting the XML loader discard a whitespace-only node — welds words together.
        var extracted = await ExtractAsync("punctuation");
        Assert.Contains("Hello world", extracted.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_w_t_without_xml_space_is_not_padded_by_the_xml_indentation()
    {
        var extracted = await ExtractAsync("punctuation");
        Assert.EndsWith("\n\ntrimmed", extracted.Text, StringComparison.Ordinal);
    }

    // ---- What is not the manuscript ----

    [Fact]
    public async Task Headers_footers_footnotes_endnotes_and_comments_contribute_nothing()
    {
        var extracted = await ExtractAsync("excluded-parts");

        Assert.DoesNotContain("NOTMANUSCRIPT", extracted.Text, StringComparison.Ordinal);
        Assert.Equal("The manuscript itself.\n\nA second paragraph of prose.", extracted.Text);
    }

    [Fact]
    public async Task Tracked_deletions_are_dropped_and_insertions_are_accepted()
    {
        var extracted = await ExtractAsync("tracked-changes");

        Assert.DoesNotContain("DELETEDWORD", extracted.Text, StringComparison.Ordinal);
        Assert.Contains("She walked into the kept room.", extracted.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Field_instruction_code_is_not_extracted_as_prose()
    {
        var extracted = await ExtractAsync("tracked-changes");

        Assert.DoesNotContain("MERGEFORMAT", extracted.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("PAGE", extracted.Text, StringComparison.Ordinal);
        Assert.Contains("Page follows.", extracted.Text, StringComparison.Ordinal);
    }

    // ---- The double-count hazard ----

    [Fact]
    public async Task Alternate_content_contributes_its_text_exactly_once()
    {
        var extracted = await ExtractAsync("alternate-content");

        // mc:Choice and mc:Fallback carry the same content; taking both emits it twice.
        var occurrences = extracted.Text.Split("DOUBLED").Length - 1;
        Assert.Equal(1, occurrences);
    }

    [Fact]
    public async Task Table_cell_paragraphs_appear_once_each()
    {
        var extracted = await ExtractAsync("structure");

        Assert.Equal(1, extracted.Text.Split("Cell one").Length - 1);
        Assert.Equal(1, extracted.Text.Split("Cell two").Length - 1);
    }

    // ---- Paragraph boundaries the segmenter understands ----

    [Fact]
    public async Task Paragraphs_are_separated_by_a_blank_line_and_breaks_are_not()
    {
        var extracted = await ExtractAsync("structure");

        Assert.Equal(
            "First paragraph.\n\n"
            + "Second paragraph,\nsame paragraph after a line break.\n\n"
            + "Cell one\n\n"
            + "Cell two\n\n"
            + "Linked text and content-control text.\n\n"
            + "Tabbed\tafter a tab.",
            extracted.Text);
    }

    [Fact]
    public async Task The_segmenter_sees_the_same_paragraph_count_the_extractor_reports()
    {
        var extracted = await ExtractAsync("structure");
        var segmented = TextSegmenter.Segment(extracted.Text);

        // The joint assertion: too few means paragraphs were fused by a single newline,
        // too many means something was emitted twice.
        Assert.Equal(6, extracted.ParagraphCount);
        Assert.Equal(extracted.ParagraphCount, segmented.Paragraphs.Count);
    }

    [Fact]
    public async Task Runs_inside_hyperlinks_and_content_controls_are_not_lost()
    {
        var extracted = await ExtractAsync("structure");
        Assert.Contains("Linked text and content-control text.", extracted.Text, StringComparison.Ordinal);
    }

    // ---- Failure is loud ----

    [Fact]
    public async Task A_file_that_is_not_a_zip_is_rejected_with_a_clear_message()
    {
        var path = Path.Combine(Path.GetTempPath(), $"deslopify-{Guid.NewGuid():N}.docx");
        await File.WriteAllTextAsync(path, "This is a plain text file pretending to be a .docx.",
            TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<DocxFormatException>(() => DocxTextExtractor.ExtractAsync(path));
        Assert.Contains("not a .docx", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_zip_without_a_document_part_is_rejected()
    {
        var path = DocxFixture.BuildFrom(("word/styles.xml", "<styles/>"));
        await Assert.ThrowsAsync<DocxFormatException>(() => DocxTextExtractor.ExtractAsync(path));
    }

    [Fact]
    public async Task Malformed_document_xml_is_rejected_rather_than_silently_empty()
    {
        var path = DocxFixture.BuildFrom(("word/document.xml", "<w:document><w:body><w:p>"));
        await Assert.ThrowsAsync<DocxFormatException>(() => DocxTextExtractor.ExtractAsync(path));
    }
}
