namespace Deslopify.Calibration;

/// <summary>
/// What the human corpus is ENTITLED to say about each rule.
///
/// Project Gutenberg is pre-1930 fiction. That makes it a fair baseline for some rules and
/// no baseline at all for others, and conflating the two would produce numbers that look
/// equally authoritative while meaning completely different things. Every rule is therefore
/// tagged with the standing of its measurement:
///
///   corpus-calibrated — a construction any era's novelist uses. The measured percentile is
///                       a real answer and the recommended gate can be trusted.
///   provisional-modern — a modern commercial-fiction habit. Gutenberg UNDERSTATES how often
///                       a present-day human writes it, so a gate derived from it would sit
///                       too low and nag. Needs modern manuscript data before it is trusted.
///   out-of-register   — the rule targets expository, encyclopedic, or machine output, so
///                       fiction of ANY era says little. A near-zero reading confirms the
///                       rule does not misfire on narrative prose; it does not locate a gate.
///
/// StoryScope cannot resolve the provisional group. It is modern but AI-authored: it shows
/// what LLM density looks like, never what a good modern human novelist's density looks
/// like — and a gate has to sit above normal HUMAN usage.
/// </summary>
public static class Registers
{
    public const string CorpusCalibrated = "corpus-calibrated";
    public const string Provisional = "provisional-modern";
    public const string OutOfRegister = "out-of-register";

    public static readonly IReadOnlyDictionary<string, string> ByRule = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // ---- Machine artifacts and expository/encyclopedic register -------------------
        // These describe non-fiction or chatbot output. Fiction is the wrong corpus for
        // them by construction, which is exactly why their zeros are reassuring.
        ["gen.model-disclaimers"] = OutOfRegister,
        ["gen.placeholder-text"] = OutOfRegister,
        ["gen.sycophancy"] = OutOfRegister,
        ["gen.curly-artifacts"] = OutOfRegister,
        ["gen.inline-header-lists"] = OutOfRegister,
        ["gen.bold-slop"] = OutOfRegister,
        ["gen.emoji-decoration"] = OutOfRegister,
        ["gen.letter-structure"] = OutOfRegister,
        ["gen.section-summaries"] = OutOfRegister,
        ["gen.notability-canned"] = OutOfRegister,
        ["gen.vague-attribution"] = OutOfRegister,
        ["gen.puffery-lexicon"] = OutOfRegister,
        ["gen.editorializing-lexicon"] = OutOfRegister,
        ["gen.concept-labels"] = OutOfRegister,
        ["gen.superficial-analysis"] = OutOfRegister,
        ["gen.teacher-mode"] = OutOfRegister,
        ["gen.despite-challenges"] = OutOfRegister,

        // ---- Modern habits: Gutenberg understates human usage -------------------------
        // The AI-vocabulary tiers are a present-day word list; a Victorian novelist had no
        // opportunity to overuse "delve" in the sense the rule means.
        ["gen.ai-vocabulary-tier1"] = Provisional,
        ["gen.ai-vocabulary-tier2"] = Provisional,

        // Em-dash density is tagged provisional on the EVIDENCE, against the prior
        // expectation that it is register-neutral. Victorian typography is dash-heavy:
        // human median 6.67/1000 exceeds the AI median of 5.67/1000, so this corpus cannot
        // separate the classes at all, and a gate drawn from its p90 would describe
        // 19th-century punctuation convention rather than modern excess. See
        // docs/calibration.md for the full argument.
        ["gen.em-dash-density"] = Provisional,

        // Modern commercial-fiction craft habits (the four named in the Phase 4 brief plus
        // the rest of the fiction pack, which describes the same register).
        ["fic.body-parts-acting"] = Provisional,
        ["fic.emotion-narration"] = Provisional,
        ["fic.participial-tail"] = Provisional,
        ["fic.dialogue-beats-stock"] = Provisional,
        ["fic.breath-cliches"] = Provisional,
        ["fic.purple-lexicon"] = Provisional,
        ["fic.scent-density"] = Provisional,
        ["fic.metaphor-stacking"] = Provisional,
        ["fic.fragment-cascade"] = Provisional,
        ["fic.dialogue-adverbs"] = Provisional,
        ["fic.something-shifted"] = Provisional,
        ["fic.knew-with-certainty"] = Provisional,
        ["fic.air-thick-with"] = Provisional,
        ["fic.lesson-stated"] = Provisional,
        ["fic.paragraph-punch"] = Provisional,

        // ---- Register-neutral: any era's prose, so the corpus is a real baseline -------
        ["gen.rule-of-three"] = CorpusCalibrated,
        ["gen.negative-parallelism"] = CorpusCalibrated,
        ["gen.antithesis-seesaw"] = CorpusCalibrated,
        ["gen.sentence-uniformity"] = CorpusCalibrated,
        ["gen.vocab-diversity"] = CorpusCalibrated,
        ["gen.dead-metaphor"] = CorpusCalibrated,
        ["gen.repeated-opener"] = CorpusCalibrated,
        ["gen.magic-adverbs"] = CorpusCalibrated,
        ["gen.filler-phrases"] = CorpusCalibrated,
        ["gen.hedge-parade"] = CorpusCalibrated,
        ["gen.copulative-avoidance"] = CorpusCalibrated,
        ["gen.countdown"] = CorpusCalibrated,
        ["gen.false-suspense"] = CorpusCalibrated,
        ["gen.false-range"] = CorpusCalibrated,
        ["gen.rhetorical-selfqa"] = CorpusCalibrated,
        ["fic.echo-name"] = CorpusCalibrated,
    };

    public static string For(string ruleId) => ByRule.GetValueOrDefault(ruleId, CorpusCalibrated);

    /// <summary>
    /// Every rule must be classified deliberately. Silently defaulting a new rule to
    /// "corpus-calibrated" would let it inherit a trustworthy-looking gate from a corpus
    /// that has no standing to set it.
    /// </summary>
    public static void AssertComplete(IEnumerable<string> ruleIds)
    {
        var missing = ruleIds.Where(id => !ByRule.ContainsKey(id)).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException(
                "Unclassified rules in Registers.ByRule: " + string.Join(", ", missing));
    }
}
