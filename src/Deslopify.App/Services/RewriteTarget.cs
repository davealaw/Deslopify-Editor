using Deslopify.Core.Analysis;

namespace Deslopify.App.Services;

/// <summary>The stretch of text that a suggested rewrite stands in for.</summary>
internal static class RewriteTarget
{
    /// <summary>A line this short that runs on into a capital reads as a title, not wrapped prose.</summary>
    private const int LongestPlainHeading = 40;

    /// <summary>Every sentence the span from <paramref name="findingStart"/> to <paramref name="findingEnd"/> touches.</summary>
    public static (int Start, int Length) Locate(string text, int findingStart, int findingEnd)
    {
        var start = findingStart;
        var end = findingEnd;
        foreach (var sentence in TextSegmenter.Segment(text).Sentences)
        {
            if (sentence.End <= findingStart || sentence.Start >= findingEnd)
                continue;
            start = Math.Min(start, sentence.Start);
            end = Math.Max(end, sentence.End);
        }

        // The segmenter breaks only on punctuation and blank lines, so a heading directly above
        // a sentence is part of it. It is not part of the rewrite.
        for (var newline = text.IndexOf('\n', start);
             newline >= 0 && newline < findingStart && IsHeading(text, start, newline);
             newline = text.IndexOf('\n', start))
        {
            start = newline + 1;
        }

        var below = text.IndexOf("\n#", findingEnd, StringComparison.Ordinal);
        if (below >= 0 && below < end)
            end = below;
        while (end > findingEnd && char.IsWhiteSpace(text[end - 1]))
            end--;

        return (start, end - start);
    }

    private static bool IsHeading(string text, int lineStart, int newline)
    {
        var line = text[lineStart..newline].Trim();
        if (line.StartsWith('#'))
            return true;

        var next = newline + 1;
        return line.Length is > 0 and <= LongestPlainHeading
               && line[^1] is not (',' or ';' or '-' or '—')
               && next < text.Length
               && (char.IsUpper(text[next]) || text[next] is '"' or '“');
    }
}
