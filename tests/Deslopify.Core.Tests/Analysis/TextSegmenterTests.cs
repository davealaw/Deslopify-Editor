using Deslopify.Core.Analysis;

namespace Deslopify.Core.Tests.Analysis;

public class TextSegmenterTests
{
    private static string[] Sentences(string text)
    {
        var segmented = TextSegmenter.Segment(text);
        return segmented.Sentences.Select(segmented.Slice).ToArray();
    }

    private static string[] Paragraphs(string text)
    {
        var segmented = TextSegmenter.Segment(text);
        return segmented.Paragraphs.Select(segmented.Slice).ToArray();
    }

    [Fact]
    public void Splits_simple_sentences()
    {
        Assert.Equal(
            ["First sentence.", "Second one!", "A third?"],
            Sentences("First sentence. Second one! A third?"));
    }

    [Fact]
    public void Abbreviations_do_not_split()
    {
        Assert.Equal(
            ["Dr. Smith met Mrs. Jones at 3 p.m. sharp.", "They spoke."],
            Sentences("Dr. Smith met Mrs. Jones at 3 p.m. sharp. They spoke."));
    }

    [Fact]
    public void Latin_abbreviations_do_not_split()
    {
        var sentences = Sentences("Use plain words, e.g. dig into, i.e. simpler ones. Then stop.");
        Assert.Equal(2, sentences.Length);
    }

    [Fact]
    public void Single_initials_do_not_split()
    {
        Assert.Single(Sentences("J. K. Rowling wrote it."));
    }

    [Fact]
    public void Dialogue_tag_after_closing_quote_does_not_split()
    {
        Assert.Equal(
            ["“Stop!” she said.", "“Go home.”"],
            Sentences("“Stop!” she said. “Go home.”"));
    }

    [Fact]
    public void Decimal_numbers_do_not_split()
    {
        Assert.Single(Sentences("Pi is roughly 3.14 in most cases."));
    }

    [Fact]
    public void Ellipsis_splits_only_before_a_new_sentence()
    {
        Assert.Equal(
            ["She waited…", "Nothing came."],
            Sentences("She waited… Nothing came."));
        Assert.Single(Sentences("She waited… and waited."));
    }

    [Fact]
    public void Terminator_runs_stay_with_their_sentence()
    {
        Assert.Equal(
            ["What?!", "No way..."],
            Sentences("What?! No way..."));
    }

    [Fact]
    public void Paragraphs_split_on_blank_lines()
    {
        Assert.Equal(
            ["Para one, line one.\nStill para one.", "Para two."],
            Paragraphs("Para one, line one.\nStill para one.\n\nPara two.\n"));
    }

    [Fact]
    public void Multiple_blank_lines_and_whitespace_lines_are_one_break()
    {
        Assert.Equal(["A.", "B."], Paragraphs("A.\n\n   \n\t\n\nB."));
    }

    [Fact]
    public void Spans_are_exact_offsets_into_original_text()
    {
        const string text = "  Leading space. Second sentence here.  ";
        var segmented = TextSegmenter.Segment(text);
        foreach (var span in segmented.Sentences)
        {
            Assert.False(char.IsWhiteSpace(text[span.Start]));
            Assert.False(char.IsWhiteSpace(text[span.End - 1]));
        }
        Assert.Equal("Leading space.", segmented.Slice(segmented.Sentences[0]));
    }

    [Fact]
    public void Words_are_tokenized_with_apostrophes_and_hyphens()
    {
        var segmented = TextSegmenter.Segment("It's a well-known fact.");
        Assert.Equal(4, segmented.WordCount);
    }

    [Fact]
    public void Empty_and_whitespace_texts_segment_to_nothing()
    {
        Assert.Empty(TextSegmenter.Segment("").Sentences);
        Assert.Empty(TextSegmenter.Segment("   \n\n  ").Paragraphs);
    }

    [Fact]
    public void Sentence_without_trailing_terminator_is_kept()
    {
        Assert.Equal(["Complete.", "And a fragment"], Sentences("Complete. And a fragment"));
    }

    [Fact]
    public void SentencesIn_maps_sentences_to_their_paragraph()
    {
        var segmented = TextSegmenter.Segment("One. Two.\n\nThree.");
        var first = segmented.Paragraphs[0];
        Assert.Equal(2, segmented.SentencesIn(first).Count());
    }
}
