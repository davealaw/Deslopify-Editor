using System.Text.RegularExpressions;
using Deslopify.Core.Models;

namespace Deslopify.Core.Analysis;

/// <summary>
/// Deterministic, culture-invariant segmentation. No NLP dependency; a hardcoded
/// abbreviation list and a handful of rules cover prose well enough for density metrics.
/// Known imperfections are pinned by fixture tests rather than chased.
/// </summary>
public static class TextSegmenter
{
    internal static readonly Regex WordToken = new(
        @"[\p{L}\p{Nd}]+(?:['’-][\p{L}\p{Nd}]+)*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(5));

    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "mr", "mrs", "ms", "dr", "st", "prof", "sr", "jr", "rev", "hon", "capt", "sgt",
        "col", "gen", "lt", "mt", "vs", "etc", "e.g", "i.e", "cf", "approx", "fig", "no", "vol", "ch",
    };

    private const string ClosingMarks = "\"'”’)]»";

    public static SegmentedText Segment(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var words = WordToken.Matches(text)
            .Select(m => new TextSpan(m.Index, m.Length))
            .ToArray();

        var paragraphs = SegmentParagraphs(text);
        var sentences = paragraphs.SelectMany(p => SegmentSentences(text, p)).ToArray();

        return new SegmentedText(text, paragraphs, sentences, words);
    }

    /// <summary>Paragraphs are maximal runs of non-blank lines.</summary>
    private static IReadOnlyList<TextSpan> SegmentParagraphs(string text)
    {
        var paragraphs = new List<TextSpan>();
        var pos = 0;
        int? blockStart = null;

        while (pos <= text.Length)
        {
            var lineEnd = text.IndexOf('\n', pos);
            var isLastLine = lineEnd < 0;
            var contentEnd = isLastLine ? text.Length : lineEnd;
            var isBlank = string.IsNullOrWhiteSpace(text[pos..contentEnd]);

            if (!isBlank && blockStart is null)
                blockStart = pos;

            if (isBlank && blockStart is int start)
            {
                paragraphs.Add(TrimSpan(text, start, pos));
                blockStart = null;
            }

            if (isLastLine)
            {
                if (blockStart is int s)
                    paragraphs.Add(TrimSpan(text, s, text.Length));
                break;
            }
            pos = lineEnd + 1;
        }

        return paragraphs;
    }

    private static IReadOnlyList<TextSpan> SegmentSentences(string text, TextSpan paragraph)
    {
        var sentences = new List<TextSpan>();
        var start = paragraph.Start;
        var i = paragraph.Start;
        var end = paragraph.End;

        while (i < end)
        {
            var c = text[i];
            if (c is not ('.' or '!' or '?' or '…'))
            {
                i++;
                continue;
            }

            // Swallow the whole terminator run ("...", "?!", "!!!").
            var termEnd = i;
            while (termEnd < end && text[termEnd] is '.' or '!' or '?' or '…')
                termEnd++;

            // Swallow closing quotes/brackets after the terminator.
            while (termEnd < end && ClosingMarks.Contains(text[termEnd]))
                termEnd++;

            if (IsSentenceBoundary(text, i, termEnd, end))
            {
                sentences.Add(TrimSpan(text, start, termEnd));
                start = termEnd;
            }
            i = termEnd;
        }

        if (start < end)
        {
            var tail = TrimSpan(text, start, end);
            if (tail.Length > 0)
                sentences.Add(tail);
        }

        return sentences;
    }

    private static bool IsSentenceBoundary(string text, int termStart, int termEnd, int paragraphEnd)
    {
        // End of paragraph always closes the sentence.
        var next = termEnd;
        while (next < paragraphEnd && char.IsWhiteSpace(text[next]))
            next++;
        if (next >= paragraphEnd)
            return true;

        // No whitespace after the terminator run (e.g. "3.14", "e.g.," mid-token): not a boundary.
        if (next == termEnd)
            return false;

        // Dialogue tags and mid-sentence pauses: `"Stop!" she said` — lowercase continuation.
        var opensSentence = char.IsUpper(text[next]) || char.IsDigit(text[next])
            || text[next] is '"' or '“' or '\'' or '‘' or '(' or '«';
        if (!opensSentence)
            return false;

        // Abbreviations and initials only suppress the boundary for a bare period.
        if (text[termStart] == '.' && termEnd == termStart + 1)
        {
            var token = PrecedingToken(text, termStart);
            if (token.Length == 1 && char.IsLetter(token[0]) && char.IsUpper(token[0]))
                return false;   // single initial: "J. K. Rowling"
            if (Abbreviations.Contains(token))
                return false;
        }

        return true;
    }

    /// <summary>The token immediately before <paramref name="index"/>, including internal dots ("e.g").</summary>
    private static string PrecedingToken(string text, int index)
    {
        var start = index;
        while (start > 0 && (char.IsLetter(text[start - 1]) || text[start - 1] == '.'))
            start--;
        return text[start..index].TrimEnd('.');
    }

    private static TextSpan TrimSpan(string text, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(text[start]))
            start++;
        while (end > start && char.IsWhiteSpace(text[end - 1]))
            end--;
        return new TextSpan(start, end - start);
    }
}
