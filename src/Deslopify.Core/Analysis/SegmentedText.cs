using Deslopify.Core.Models;

namespace Deslopify.Core.Analysis;

/// <summary>
/// Sentence/paragraph/word segmentation of a document, computed once per analysis and
/// shared by all structural analyzers (SPEC §4.2 pipeline).
/// </summary>
public sealed class SegmentedText
{
    internal SegmentedText(
        string text,
        IReadOnlyList<TextSpan> paragraphs,
        IReadOnlyList<TextSpan> sentences,
        IReadOnlyList<TextSpan> words)
    {
        Text = text;
        Paragraphs = paragraphs;
        Sentences = sentences;
        Words = words;
    }

    public string Text { get; }

    public IReadOnlyList<TextSpan> Paragraphs { get; }

    public IReadOnlyList<TextSpan> Sentences { get; }

    public IReadOnlyList<TextSpan> Words { get; }

    public int WordCount => Words.Count;

    public string Slice(TextSpan span) => Text.Substring(span.Start, span.Length);

    public IEnumerable<TextSpan> SentencesIn(TextSpan paragraph) =>
        Sentences.Where(s => s.Start >= paragraph.Start && s.End <= paragraph.End);
}
