using Deslopify.Core.Models;

namespace Deslopify.Core.Analysis;

/// <summary>
/// Per-token occurrence statistics over a segmented document: where each word appears and
/// how its capitalization behaves. Shared by the analyzers that need to tell proper nouns
/// from ordinary words without any NLP or external data.
/// </summary>
internal sealed class TokenIndex
{
    private TokenIndex(IReadOnlyDictionary<string, TokenStats> byToken) => ByToken = byToken;

    internal IReadOnlyDictionary<string, TokenStats> ByToken { get; }

    /// <summary>
    /// Words whose recurrence is ordinary English rather than a stylistic tell. Function
    /// words, pronouns, and narrative workhorses — analyzers that hunt repetition all
    /// need to ignore these.
    /// </summary>
    internal static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        // function words
        "that", "this", "with", "from", "have", "been", "were", "they", "them", "their",
        "there", "which", "would", "could", "should", "about", "into", "over", "after",
        "before", "because", "while", "where", "when", "what", "then", "than", "some",
        "more", "most", "only", "also", "very", "just", "like", "will", "might", "must",
        "being", "other", "another", "each", "every", "such", "through", "between",
        "against", "under", "again", "once", "here", "both", "many", "much", "same",
        "these", "those", "your", "yours", "ours", "theirs", "itself", "himself",
        "herself", "themselves", "anything", "everything", "nothing", "something",
        "anyone", "everyone", "someone", "nobody", "however", "though", "although",
        "without", "within", "upon", "among", "during", "until", "since", "still",
        "even", "never", "always", "often", "down", "back", "away", "around",
        // pronouns and determiners that open sentences (so are capitalized) constantly
        "she", "her", "hers", "his", "him", "its", "you", "our", "who", "whom", "whose",
        "and", "but", "for", "nor", "yet", "the", "one", "two", "all", "any", "not",
        // narrative workhorses whose recurrence is normal
        "said", "says", "went", "came", "made", "took", "gave", "looked", "turned",
        "seemed", "felt", "knew", "thought", "told", "asked", "time", "little",
        "good", "well", "first", "last", "long", "right", "know", "want", "wanted",
    };

    /// <summary>
    /// Words that open sentences often enough to pass for a name when they are never seen
    /// capitalized anywhere else.
    /// </summary>
    internal static readonly HashSet<string> SentenceOpeners = new(StringComparer.Ordinal)
    {
        "abruptly", "accordingly", "actually", "again", "almost", "already", "apparently", "are",
        "afterward", "afterwards", "besides", "can", "carefully", "certainly", "clearly",
        "consequently", "did", "does", "earlier", "enough", "eventually", "evidently", "exactly",
        "finally", "fortunately", "furthermore", "gently", "gradually", "had", "hence", "honestly",
        "how", "immediately", "indeed", "inside", "instead", "later", "likewise", "luckily",
        "maybe", "meanwhile", "merely", "moreover", "naturally", "nearly", "nevertheless",
        "nonetheless", "now", "obviously", "okay", "otherwise", "outside", "perhaps", "presently",
        "quickly", "quietly", "really", "similarly", "simply", "slowly", "softly", "somehow",
        "sometimes", "somewhere", "soon", "suddenly", "surely", "therefore", "thus", "today",
        "tomorrow", "tonight", "unfortunately", "was", "why", "yes", "yesterday",
    };

    internal static TokenIndex Build(SegmentedText text)
    {
        var sentenceOf = MapWordsToSentences(text);
        var accumulators = new Dictionary<string, Accumulator>(StringComparer.Ordinal);

        for (var i = 0; i < text.Words.Count; i++)
        {
            var span = text.Words[i];
            var raw = text.Slice(span);
            var token = raw.ToLowerInvariant();

            if (!accumulators.TryGetValue(token, out var acc))
                accumulators[token] = acc = new Accumulator();

            acc.Spans.Add(span);
            acc.SentenceIndexes.Add(sentenceOf[i]);
            if (char.IsUpper(raw[0]))
            {
                acc.Capitalized++;
                if (!IsSentenceInitial(text, span, sentenceOf[i]))
                    acc.MidSentenceCapitalized++;
            }
        }

        var byToken = accumulators.ToDictionary(
            kv => kv.Key,
            kv => new TokenStats(kv.Key, kv.Value.Spans, kv.Value.SentenceIndexes,
                                 kv.Value.Capitalized, kv.Value.MidSentenceCapitalized),
            StringComparer.Ordinal);

        return new TokenIndex(byToken);
    }

    /// <summary>Sentence index per word, or -1 for words outside any sentence.</summary>
    private static int[] MapWordsToSentences(SegmentedText text)
    {
        var result = new int[text.Words.Count];
        var sentence = 0;
        for (var i = 0; i < text.Words.Count; i++)
        {
            while (sentence < text.Sentences.Count && text.Sentences[sentence].End <= text.Words[i].Start)
                sentence++;
            result[i] = sentence < text.Sentences.Count && text.Words[i].Start >= text.Sentences[sentence].Start
                ? sentence
                : -1;
        }
        return result;
    }

    private static bool IsSentenceInitial(SegmentedText text, TextSpan word, int sentenceIndex)
    {
        if (sentenceIndex < 0)
            return false;
        var sentence = text.Sentences[sentenceIndex];
        // Leading quotes/brackets still count as sentence-initial position for the first word.
        for (var i = sentence.Start; i < word.Start; i++)
        {
            if (char.IsLetterOrDigit(text.Text[i]))
                return false;
        }
        return true;
    }

    private sealed class Accumulator
    {
        internal List<TextSpan> Spans { get; } = [];
        internal List<int> SentenceIndexes { get; } = [];
        internal int Capitalized { get; set; }
        internal int MidSentenceCapitalized { get; set; }
    }
}

internal sealed record TokenStats(
    string Token,
    IReadOnlyList<TextSpan> Spans,
    IReadOnlyList<int> SentenceIndexes,
    int CapitalizedCount,
    int MidSentenceCapitalizedCount)
{
    internal int Count => Spans.Count;

    internal double CapitalizedFraction => (double)CapitalizedCount / Count;

    /// <summary>
    /// A name-shaped token: mostly capitalized and not ordinary English. Sentence-initial
    /// capitalization still counts — a name can legitimately open every sentence it appears in
    /// ("Sarah walked. Sarah slept."), which is exactly the echo worth flagging. Words that
    /// merely start sentences are filtered by <see cref="TokenIndex.CommonWords"/> and, when
    /// never capitalized anywhere else, by <see cref="TokenIndex.SentenceOpeners"/>.
    ///
    /// A capital in mid-sentence is evidence of a name, so such a token is allowed more
    /// lowercase uses of the same word ("Grace" the person, "with practised grace").
    /// </summary>
    internal bool LooksLikeProperNoun()
    {
        if (Token.Length < 3 || TokenIndex.CommonWords.Contains(Token))
            return false;

        return MidSentenceCapitalizedCount > 0
            ? CapitalizedFraction >= 0.5
            : CapitalizedFraction >= 0.8 && !TokenIndex.SentenceOpeners.Contains(Token);
    }
}
