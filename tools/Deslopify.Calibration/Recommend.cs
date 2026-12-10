using Deslopify.Core.Models;

namespace Deslopify.Calibration;

/// <summary>
/// Turns measured distributions into recommended thresholds. The policy lives here, in
/// code, so docs/calibration.md is a rendering of the numbers rather than a parallel
/// document that can quietly disagree with them.
///
/// Rules fall into three groups, and the group decides which mechanism applies:
///
///   A — provenance tells and machine defects. NEVER gated, whatever the corpus says. One
///       occurrence is conclusive. They also need a LOW saturation, or the score barely
///       moves for the most damning finding the tool can make (SPEC §7).
///   B — structural analyzers that already threshold internally (on CV, MATTR, or an
///       occurrence count). No frequency gate: stacking one on an already-thresholded
///       signal double-counts and is impossible to reason about. Their internal parameters
///       are calibrated from the sweeps instead.
///   C — everything else: real English constructions that appear in good prose, gated from
///       the corpus so ordinary writing stays quiet.
/// </summary>
public static class Recommend
{
    public static readonly string[] GroupA =
    [
        "gen.model-disclaimers", "gen.placeholder-text", "gen.sycophancy",
        "gen.curly-artifacts", "gen.inline-header-lists",
    ];

    /// <summary>
    /// Structural analyzers with a real internal threshold. gen.rule-of-three is
    /// deliberately absent: it is structural, but it has NO threshold parameter and emits
    /// one finding per triad, so it counts exactly like a regex rule and needs a gate like
    /// one. Treating it as Group B would make every "A, B, and C" in the language light up.
    /// </summary>
    public static readonly string[] GroupB =
    [
        "gen.repeated-opener", "gen.sentence-uniformity", "gen.vocab-diversity",
        "gen.dead-metaphor", "fic.paragraph-punch", "fic.echo-name",
    ];

    /// <summary>
    /// A single occurrence in a 3,000-word chapter is 0.33/1000, so any saturation at or
    /// below this pins the rule's contribution at maximum on the first hit.
    /// </summary>
    private const double ProvenanceSaturation = 0.3;

    /// <summary>
    /// Fallback gate for rules too rare for a percentile to mean anything (human p90 = 0).
    /// Chosen so two occurrences in a 3,000-word chapter (0.67/1000) trip it and one
    /// (0.33/1000) does not — "used once, fine; used repeatedly, flagged", which is the
    /// product's whole philosophy expressed as a number.
    /// </summary>
    private const double RareRuleGate = 0.5;

    public enum Group { A, B, C }

    /// <summary>
    /// Punctuation and typography rules read the translation-excluded population. Dash
    /// frequency in a translation reflects the translator's house style and the source
    /// language's typographic convention, not an English novelist's habits
    /// (docs/corpus-sources.md).
    /// </summary>
    public static readonly string[] PunctuationRules =
    [
        "gen.em-dash-density", "gen.curly-artifacts", "gen.bold-slop",
        "gen.inline-header-lists", "gen.emoji-decoration",
    ];

    /// <summary>
    /// These stay provisional however clean the numbers look. Romance and thriller are
    /// absent from any CC corpus and are the densest legitimate users of exactly these
    /// beats, so a corpus of SF and literary short fiction cannot license them
    /// (docs/corpus-sources.md, "What this still does not cover").
    /// </summary>
    public static readonly string[] PinnedProvisional =
    [
        "fic.body-parts-acting", "fic.emotion-narration", "fic.dialogue-beats-stock",
    ];

    /// <summary>Evidence a rule needs before it may be promoted off "provisional".</summary>
    public const int PromotionMinAuthors = 3;
    public const int PromotionMinWords = 300_000;

    /// <summary>Everything the modern tier adds, kept beside the historical numbers.</summary>
    public sealed record EraEvidence(
        double GutenbergP90,
        double ModernP90,
        double ModernAuthorWeightedP90,
        double CombinedP90,
        double EraShift,
        double AuthorShift,
        bool EraSensitive,
        bool AuthorSensitive,
        bool TranslationExcluded,
        int Authors,
        long Words,
        bool ExercisedByModernCorpus,
        double ModernNoDraftP90,
        bool ExercisedWithoutDraft,
        bool PromotionWouldDependOnDraft,
        bool MeetsPromotionFloor);

    public sealed record Recommendation(
        string RuleId,
        string Group,
        string Register,
        double? CurrentGate,
        int? CurrentMinCount,
        double CurrentSaturation,
        double? RecommendedGate,
        int? RecommendedMinCount,
        double RecommendedSaturation,
        double CurrentHumanFireRate,
        double RecommendedHumanFireRate,
        double RecommendedAiFireRate,
        string Basis,
        bool Provisional,
        bool Changed,
        EraEvidence? Era,
        string? RegisterWas);

    /// <summary>
    /// Everything the caller measured. Bundled because the policy needs five populations
    /// and threading them individually made the call site unreadable.
    /// </summary>
    public sealed record Populations(
        Measurement.Pass Gutenberg,
        Measurement.Pass Modern,
        Measurement.Pass ModernNoTranslations,
        Measurement.Pass Combined,
        Measurement.Pass Ai,
        IReadOnlyDictionary<string, double> ModernAuthorWeightedP90,
        IReadOnlyDictionary<string, double> ModernNoDraftAuthorWeightedP90,
        int ModernAuthors,
        long ModernWords,
        int ModernAuthorsNoTranslations,
        long ModernWordsNoTranslations,
        // Modern minus pre-copyedit drafts. A rule that only becomes measurable because of
        // one unedited draft by one author has not been validated by the corpus.
        Measurement.Pass ModernNoDrafts,
        int ModernAuthorsNoDrafts,
        long ModernWordsNoDrafts);

    public static IReadOnlyList<Recommendation> All(
        IReadOnlyList<Rule> rules,
        Populations pops,
        IReadOnlyDictionary<string, string> registers) =>
        rules.Select(r => For(r, pops, registers)).ToArray();

    private static Recommendation For(
        Rule rule,
        Populations pops,
        IReadOnlyDictionary<string, string> registers)
    {
        var registerWas = registers.GetValueOrDefault(rule.Id, Registers.CorpusCalibrated);
        var group = GroupA.Contains(rule.Id) ? Group.A : GroupB.Contains(rule.Id) ? Group.B : Group.C;

        var punctuation = PunctuationRules.Contains(rule.Id);
        var modernPass = punctuation ? pops.ModernNoTranslations : pops.Modern;
        var modernAuthors = punctuation ? pops.ModernAuthorsNoTranslations : pops.ModernAuthors;
        var modernWords = punctuation ? pops.ModernWordsNoTranslations : pops.ModernWords;

        var gutenberg = pops.Gutenberg.ByRule[rule.Id];
        var modern = modernPass.ByRule[rule.Id];
        var combined = pops.Combined.ByRule[rule.Id];
        var ai = pops.Ai.ByRule[rule.Id];
        var authorWeighted = pops.ModernAuthorWeightedP90.GetValueOrDefault(rule.Id, modern.P90);

        var authorSensitive = AuthorBalance.IsAuthorSensitive(modern.P90, authorWeighted);
        var eraSensitive = IsEraSensitive(gutenberg.P90, modern.P90);
        // A p90 of 0 means fewer than a tenth of modern chunks contain the pattern at all,
        // so the gate came from the rare-rule fallback rather than from modern evidence.
        // Promoting on that would claim the corpus validated a number it never supplied —
        // the corpus is SILENT about the rule, which is not the same as supportive.
        var exercised = modern.P90 > 0;

        // The draft may inform a gate, but it may never be the reason a rule is trusted.
        // If the corpus only exercises a rule once one pre-copyedit draft by one author is
        // included, that is not validation — it is a sample of one manuscript.
        var noDraft = pops.ModernNoDrafts.ByRule[rule.Id];
        var exercisedWithoutDraft = noDraft.P90 > 0;

        // The test is not merely "is it exercised without the draft" but "would it be
        // PROMOTED without the draft". A rule that only clears the bar once one
        // pre-copyedit manuscript joins the corpus has been promoted by that manuscript,
        // whether the deciding factor was the p90 or the author-weighted check.
        var noDraftAuthorWeighted = pops.ModernNoDraftAuthorWeightedP90.GetValueOrDefault(rule.Id, noDraft.P90);
        var promotableWithoutDraft =
            exercisedWithoutDraft
            && pops.ModernAuthorsNoDrafts >= PromotionMinAuthors
            && pops.ModernWordsNoDrafts >= PromotionMinWords
            && !AuthorBalance.IsAuthorSensitive(noDraft.P90, noDraftAuthorWeighted);

        // Both sides evaluated symmetrically, so the two reasons a rule can fail stay
        // distinguishable: "the draft is carrying it" is a different finding from "one
        // author is carrying it", and conflating them would mislabel every
        // author-sensitive rule as draft-dependent.
        var promotableWithDraft = exercised
                                  && modernAuthors >= PromotionMinAuthors
                                  && modernWords >= PromotionMinWords
                                  && !authorSensitive;
        var dependsOnDraft = promotableWithDraft && !promotableWithoutDraft;
        var meetsFloor = promotableWithDraft && promotableWithoutDraft;

        var era = new EraEvidence(
            gutenberg.P90, modern.P90, authorWeighted, combined.P90,
            RelativeShift(gutenberg.P90, modern.P90),
            RelativeShift(modern.P90, authorWeighted),
            eraSensitive, authorSensitive, punctuation,
            modernAuthors, modernWords, exercised,
            noDraft.P90, exercisedWithoutDraft, dependsOnDraft, meetsFloor);

        double? gate;
        int? minCount;
        double saturation;
        string basis;

        switch (group)
        {
            case Group.A:
                gate = null;
                minCount = null;
                saturation = ProvenanceSaturation;
                basis = "provenance tell: never gated; saturation lowered so one occurrence pins the rule";
                break;

            case Group.B:
                gate = null;
                minCount = null;
                saturation = rule.SaturationDensity;
                basis = "structural: thresholds internally; calibrated via parameter sweep, not a gate";
                break;

            default:
                (gate, basis) = GateFor(rule, registerWas, gutenberg, modern, era);
                minCount = MinCountFor(gate!.Value);
                saturation = Math.Max(RoundGate(ai.P90), RoundGate(gate.Value * 3));
                break;
        }

        var recommendedGate = gate is null ? null : new FrequencyGate(gate.Value, minCount ?? 2);
        var register = ReTag(rule.Id, registerWas, era);

        return new Recommendation(
            rule.Id,
            group.ToString(),
            register,
            rule.Frequency?.Per1000Words,
            rule.Frequency?.MinCount,
            rule.SaturationDensity,
            gate,
            minCount,
            saturation,
            pops.Combined.FireRateAtCurrentGate[rule.Id],
            Measurement.FireRate(pops.Combined.Samples[rule.Id], recommendedGate),
            Measurement.FireRate(pops.Ai.Samples[rule.Id], recommendedGate),
            basis,
            register == Registers.Provisional,
            Changed(rule, gate, minCount, saturation),
            era,
            registerWas == register ? null : registerWas);
    }

    /// <summary>
    /// Which era's number sets the gate.
    ///
    /// Provisional rules exist precisely because Gutenberg is the wrong baseline for them,
    /// so modern wins outright. Corpus-calibrated rules already have a defensible number
    /// and are only disturbed when modern data says something materially different —
    /// churning every gate for a rounding difference would invalidate the whole shipped
    /// baseline for nothing. Out-of-register rules are left alone: modern fiction is as
    /// silent about chatbot residue as Victorian fiction was.
    /// </summary>
    private static (double? Gate, string Basis) GateFor(
        Rule rule, string register, Distribution gutenberg, Distribution modern, EraEvidence era)
    {
        if (register == Registers.OutOfRegister)
            return (rule.Frequency?.Per1000Words ?? RareRuleGate,
                "out-of-register: neither corpus exercises this rule; gate unchanged");

        if (register == Registers.Provisional)
            return (FromDistribution(modern),
                $"MODERN p90 = {modern.P90:0.00}/1000" +
                (era.TranslationExcluded ? " (translations excluded)" : "") +
                $" · Gutenberg said {gutenberg.P90:0.00}");

        // corpus-calibrated: only move on a material difference.
        var current = rule.Frequency?.Per1000Words;
        var candidate = FromDistribution(modern);
        if (current is null)
            return (candidate, $"modern p90 = {modern.P90:0.00}/1000 (was ungated)");

        var relative = Math.Abs(candidate - current.Value) / Math.Max(current.Value, 0.0001);
        return relative > 0.25
            ? (candidate, $"modern p90 = {modern.P90:0.00} shifts the gate {relative:P0} vs " +
                          $"{current:0.00} — material, adopted")
            : (current.Value, $"modern p90 = {modern.P90:0.00} vs Gutenberg {gutenberg.P90:0.00} — " +
                              $"shift under 25%, gate left at {current:0.00}");
    }

    private static double FromDistribution(Distribution d) =>
        d.P90 > 0 ? RoundGate(d.P90) : RareRuleGate;

    /// <summary>
    /// A rule is era-sensitive when the two eras disagree by more than a third. This is the
    /// finding the split exists to produce: it says whether "normal human usage" is a
    /// stable fact about English or a fact about when the prose was written.
    /// </summary>
    private static bool IsEraSensitive(double gutenberg, double modern) =>
        Math.Abs(gutenberg - modern) >= 0.2 && Math.Abs(RelativeShift(gutenberg, modern)) > 0.33;

    /// <summary>
    /// Signed relative change, reported alongside every boolean flag. A 33% cut-off is a
    /// convention, not a fact, and gen.em-dash-density lands at 33% almost exactly — so the
    /// magnitude is published and the reader can judge the borderline cases rather than
    /// trusting which side of an arbitrary line they fell.
    /// </summary>
    private static double RelativeShift(double from, double to) =>
        Math.Round((to - from) / Math.Max(Math.Max(Math.Abs(from), Math.Abs(to)), 0.0001), 4);

    /// <summary>
    /// Promotion off "provisional" requires real evidence, not merely a number that exists.
    /// A gate computed from two authors and 80k words is not more trustworthy than the
    /// Victorian one it replaced — it is differently untrustworthy. Nor does a corpus that
    /// never once exercises a rule get to vouch for its threshold.
    /// </summary>
    private static string ReTag(string ruleId, string register, EraEvidence era)
    {
        if (register != Registers.Provisional)
            return register;
        if (PinnedProvisional.Contains(ruleId))
            return Registers.Provisional;
        // MeetsPromotionFloor already folds in the author-sensitivity check on both the
        // full and the draft-free population.
        return era.MeetsPromotionFloor ? Registers.CorpusCalibrated : Registers.Provisional;
    }

    /// <summary>
    /// A floor against short-document noise, not the main gate: in a 300-word excerpt a
    /// single em dash is already 3.3/1000. It scales with the gate because a rule that
    /// tolerates high density should also expect a higher raw count before it speaks.
    /// </summary>
    private static int MinCountFor(double gate) => gate switch
    {
        < 2.0 => 2,
        < 5.0 => 3,
        _ => 4,
    };

    private static double RoundGate(double value) =>
        value >= 10 ? Math.Round(value, 0)
        : value >= 1 ? Math.Round(value, 1)
        : Math.Round(value, 2);

    private static bool Changed(Rule rule, double? gate, int? minCount, double saturation)
    {
        var gateChanged = (rule.Frequency?.Per1000Words, rule.Frequency?.MinCount) != (gate, minCount);
        return gateChanged || Math.Abs(rule.SaturationDensity - saturation) > 0.001;
    }
}
