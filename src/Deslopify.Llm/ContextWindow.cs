using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Llm;

/// <summary>
/// Extracts the text sent with a finding (SPEC §9.3: "containing paragraph ± 1"). This is
/// the ONLY prose that ever leaves the machine, so the window is deliberately bounded.
/// </summary>
public static class ContextWindow
{
    /// <summary>Fallback half-width when a finding sits outside any paragraph.</summary>
    private const int FallbackHalfWidth = 400;

    public static string Extract(string text, Finding finding, int paragraphsEitherSide = 1)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(finding);

        if (text.Length == 0)
            return string.Empty;

        // Document-level findings describe the whole text and have no location to anchor to.
        if (finding.IsDocumentLevel)
            return Clamp(text, 0, Math.Min(text.Length, FallbackHalfWidth * 2));

        var segmented = TextSegmenter.Segment(text);
        var index = IndexOfContainingParagraph(segmented, finding.Start);

        if (index < 0)
        {
            // The offset landed between paragraphs (or segmentation disagrees); fall back to
            // a plain character window so the model still gets usable surroundings.
            var start = Math.Max(0, finding.Start - FallbackHalfWidth);
            var end = Math.Min(text.Length, finding.Start + finding.Length + FallbackHalfWidth);
            return Clamp(text, start, end - start);
        }

        var first = Math.Max(0, index - paragraphsEitherSide);
        var last = Math.Min(segmented.Paragraphs.Count - 1, index + paragraphsEitherSide);

        // Slice across the whole run rather than joining the trimmed paragraph spans, so the
        // blank lines between paragraphs survive and the model sees real structure.
        var from = segmented.Paragraphs[first].Start;
        var to = segmented.Paragraphs[last].End;
        return Clamp(text, from, to - from);
    }

    private static int IndexOfContainingParagraph(SegmentedText segmented, int offset)
    {
        for (var i = 0; i < segmented.Paragraphs.Count; i++)
        {
            var paragraph = segmented.Paragraphs[i];
            // Contains() is half-open; a finding ending exactly at the paragraph end still belongs to it.
            if (offset >= paragraph.Start && offset <= paragraph.End)
                return i;
        }
        return -1;
    }

    private static string Clamp(string text, int start, int length)
    {
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        return text.Substring(start, length);
    }
}
