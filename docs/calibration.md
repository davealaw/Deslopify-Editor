# Threshold calibration

**Date:** 2026-07-31 · **Phase 4** · SPEC §4.3, §7, §15
**Raw numbers:** [`calibration-data.json`](calibration-data.json) · **Harness:** [`tools/`](../tools)
**Sources:** [`corpus-sources.md`](corpus-sources.md)

Every density threshold in the catalogue used to be a guess — SPEC §4.3 said so, and the
numbers agreed: of 51 rules, exactly one declared a `saturationDensity`; the other 50
silently inherited a default of `5.0` chosen with no evidence behind it.

This document covers three passes:

- **Pass 1 (§1–§10)** replaced the guesses with measurements against 5.1M words of
  pre-1930 Project Gutenberg fiction and 1.2M words of LLM fiction, and resolved SPEC §15's
  windowed-gating question. 45 of 51 rules changed.
- **Pass 2 (§11–§17)** added a third tier — modern, professionally edited, CC-licensed
  fiction — and re-derived the 18 rules that Pass 1 had to leave *provisional* because a
  Victorian corpus cannot say how often a present-day novelist writes a modern habit.
- **Pass 3 (§18–§23)** added Warbreaker (the corpus's only commercial genre fiction) and
  fixed a double-count bug that had inflated six of the fetched HTML works. 5 rules changed;
  the modern tier is now 988k words across 8 authors.
- **§24** closes the policy question Pass 3 left open: gates stay **pooled**, not
  author-weighted. No thresholds changed.

**Read §18 onward for the current numbers.** Earlier sections are kept because the era
comparison and the Warbreaker attribution only mean anything against them.

| | Before Pass 1 | After Pass 1 | After Pass 2 | After Pass 3 |
|---|---|---|---|---|
| Mean FPR, **modern** human prose | — | 3.78% | 3.22% | **3.20%** |
| Mean FPR, Gutenberg | 6.3% | 2.13% | 2.29% | **1.98%** |
| `gen.em-dash-density` FPR on modern prose | — | 1.1% | 9.6% | **10.9%** |
| `gen.em-dash-density` detection on LLM prose | — | 10.1% | 27.8% | **27.5%** |
| Register split (calibrated / provisional / out-of-register) | — | — | 23/11/17 | **21/13/17** |
| Ordering invariant (llm > hybrid > persuasion > pride) | holds | holds | holds | **holds** |

---

## 1. What was measured, and against what

| Class | Source | Size |
|---|---|---|
| **Human** | Project Gutenberg — 42 works, 28 authors, 1818–1922 | 5,114,575 words → 1,703 chunks |
| **AI** | StoryScope `stories_test`, 5 models (GPT-5.4, Claude Sonnet 4.6, DeepSeek V3.2, Kimi K2.5, Gemini 3 Flash) | 1,248,704 words → 425 chunks |

No prose was generated for either class. The human baseline is public-domain fiction; the
AI class is a published research corpus, sampled 60 prompts × 5 models with a fixed seed so
no single model's habits dominate.

**Austen is excluded from the corpus.** `persuasion-excerpt.txt` and
`public-domain-excerpt.txt` are the fixtures that validate these thresholds; calibrating on
the texts used to prove the thresholds work would be circular. Excluding at author level
keeps them genuinely held out.

**StoryScope's human side was never fetched.** That dataset excludes its human source
stories (Books3 copyright) and publishes only the AI-generated text plus metadata — so the
split used here is the only one on offer, and it is the right one anyway.

### The unit of analysis is a chapter, not a novel

Densities are measured over **3,000-word chunks**, because that is what the app actually
analyzes. Averaging a rule over a whole 120,000-word novel washes out exactly the local
variation a gate reacts to: Dickens' em-dash density over *Bleak House* is a fact about
Dickens, not about the chapter in front of the writer. Whole-work and 2,000-word-window
figures were also computed and live in `calibration-data.json`.

---

## 2. The three groups

Which mechanism applies to a rule is decided by what kind of thing the rule detects. The
group assignment for all 51 rules is in the table in §4.

**Group A — provenance tells and machine defects (5 rules). Never gated.**
`gen.model-disclaimers`, `gen.placeholder-text`, `gen.sycophancy`, `gen.curly-artifacts`,
`gen.inline-header-lists`. One occurrence is conclusive. A corpus of human fiction contains
zero instances of "As an AI language model", so its measured p90 is 0 — and a mechanical
"gate = p90, minCount = 2" would have handed these rules a gate that silently suppresses
the single most damning finding the tool can produce. `ProvenanceRuleGatingTests` now
asserts each of them fires *unsuppressed* on one occurrence in a 10,000-word document.

**Group B — structural analyzers that threshold internally (6 rules). No frequency gate.**
They already threshold on CV, MATTR, or an occurrence count; a density gate on top would be
a second threshold on an already-thresholded signal, double-counted and impossible to
reason about. Their internal parameters were calibrated instead (§5).

> **One deliberate exception.** `gen.rule-of-three` is structural but has **no threshold
> parameter** — it emits one finding per triad, so it counts exactly like a regex rule and
> is treated as Group C. Applying the Group B rule mechanically here would have removed its
> gate and lit up every "A, B, and C" in the language.

**Group C — everything else (40 rules). Gated from the corpus.**

- `gate.per1000Words` = **human chunk p90** (≈10% false-positive budget)
- when p90 = 0 the percentile is degenerate, so the gate falls back to **0.5/1000 with
  minCount 2** — "two occurrences in a chapter trip it, one does not", which is the
  product's philosophy expressed as a number rather than a gate invented from noise
- `saturationDensity` = **AI-corpus p90**, floored at 3× the gate

---

## 3. Four findings worth reading

### 3.1 The em-dash rule was gated below the human median

`gen.em-dash-density` shipped a gate of **3.0/1000**. Measured human fiction sits at a
**median of 6.67** and a p90 of 13.33. The gate was below the median, so the rule fired
unsuppressed on **83% of human fiction chapters** — the single worst false-positive source
in the catalogue, on the rule most associated with the product's premise. Saturation of 5.0
was also below the human median, meaning ordinary human prose scored *fully saturated* on
em-dash density.

Worse for the premise: **the AI corpus uses fewer em-dashes than the human corpus** (median
5.67 vs 6.67). At a 10% false-positive budget this rule catches 6.1% of AI chapters — it
does not discriminate at all against pre-1930 prose.

Gate is now 13/1000, saturation 39. But see §6: this rule is marked **provisional**, and
that reclassification goes against the prior expectation that em-dash density is
register-neutral.

> **Superseded by Pass 2.** Modern fiction puts the p90 at 8.67, not 13.33, and the gate is
> now **8.7**. At 13 the rule fired on just 1.1% of modern chapters — effectively switched
> off for the register the tool serves. See §12.

### 3.2 Provenance rules fired but barely moved the score

Group A rules were correctly ungated, but all five inherited `saturationDensity = 5.0`.
A single "As an AI language model" in a 3,000-word chapter is a density of 0.33, which
normalises to 0.33/5.0 = **0.07** — essentially invisible in the SDI. SPEC §7 says these
rules should "effectively pin the score high, correctly"; they did not.

Saturation for all five is now **0.3**, so the first occurrence saturates. Gating and
saturation are separate mechanisms and both have to be right for a provenance tell to
behave as specified.

### 3.3 Several gates were set so high the rule could never fire

`fic.dialogue-beats-stock` gated at 4.0/1000 with minCount 4; the AI corpus p90 is 1.33 and
the human p99 is 1.33. No document in either corpus could reach it. Same story for
`gen.ai-vocabulary-tier2` (gate 4.0, AI p90 1.02) and `fic.scent-density` (gate 2.0, AI p90
1.00). These rules were shipped, documented, tested for matching — and inert in practice.

Recalibrated, they are among the best discriminators in the catalogue:

| Rule | Human fires | AI fires | Lift |
|---|---|---|---|
| `fic.scent-density` | 0.2% | 24.2% | 105× |
| `fic.fragment-cascade` | 0.8% | 18.8% | 25× |
| `fic.metaphor-stacking` | 0.9% | 7.8% | 9× |
| `gen.negative-parallelism` | 3.4% | 27.5% | 8× |
| `fic.dialogue-beats-stock` | 5.2% | 27.5% | 5× |
| `gen.repeated-opener` | 9.3% | 42.1% | 4.5× |

### 3.4 Two "detection-tool" metrics are inverted on this corpus

Both metrics borrowed from the detection literature (ANTI-SLOP) point the **wrong way**
against pre-1930 fiction:

- **Sentence-length burstiness.** Human CV median **0.620**; AI CV median **0.680**. The
  AI corpus is *more* variable in sentence length than Victorian prose. At every threshold
  tested, `gen.sentence-uniformity` fires on more human chapters than AI ones.
- **Vocabulary diversity (MATTR).** Human median 0.720, AI median 0.730 — again the AI side
  looks "better" on the headline statistic.

MATTR is nonetheless salvageable, because the *low tail* separates even though the median
does not: human p1 = 0.670 against AI p1 = 0.640. The shipped threshold of 0.62 sat below
the human minimum (0.620), so the rule had **never fired on any document in either corpus**.
At 0.68 it becomes a real signal: 3.9% human vs 13.2% AI.

Burstiness has no such rescue and is left at its quietest setting, flagged for modern data.

---

## 4. Every rule: current vs. recommended

⚠ = provisional, see §6. "Fires" = share of 3,000-word chunks where the rule highlights
unsuppressed. Human fire rate is the false-positive rate.

| Rule | Grp | Register | Human p50 / p90 / p99 | AI p90 | Gate before → after | Sat before → after | Human fires before → after | AI fires after |
|---|---|---|---|---|---|---|---|---|
| `gen.curly-artifacts` | A | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | — → — | 5 → 0.3 | 0% → 0% | 0% |
| `gen.inline-header-lists` | A | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | — → — | 5 → 0.3 | 0% → 0% | 1% |
| `gen.model-disclaimers` | A | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | — → — | 5 → 0.3 | 1% → 1% | 0% |
| `gen.placeholder-text` | A | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | — → — | 5 → 0.3 | 0% → 0% | 0% |
| `gen.sycophancy` | A | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | — → — | 5 → 0.3 | 0% → 0% | 0% |
| `fic.echo-name` | B | corpus-calibrated | 0.00 / 1.33 / 3.67 | 1.12 | — → — | 5 → 5 | 30% → 5% | 2% |
| `gen.dead-metaphor` | B | corpus-calibrated | 0.00 / 7.00 / 18.33 | 11.74 | — → — | 5 → 5 | 24% → 5% | 8% |
| `gen.repeated-opener` | B | corpus-calibrated | 0.33 / 1.00 / 2.00 | 3.99 | — → — | 5 → 5 | 67% → 9% | 42% |
| `gen.sentence-uniformity` | B | corpus-calibrated | 0.00 / 0.00 / 0.33 | 0.00 | — → — | 5 → 5 | 7% → 7% | 3% |
| `gen.vocab-diversity` | B | corpus-calibrated | 0.00 / 0.00 / 0.00 | 0.00 | — → — | 5 → 5 | 0% → 4% | 13% |
| `fic.paragraph-punch` ⚠ | B | provisional-modern | 1.67 / 8.00 / 21.67 | 21.53 | — → — | 5 → 5 | 71% → 12% | 40% |
| `gen.antithesis-seesaw` | C | corpus-calibrated | 0.00 / 0.00 / 0.00 | 0.00 | 0.5/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.copulative-avoidance` | C | corpus-calibrated | 0.00 / 0.00 / 0.33 | 0.00 | 1.5/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.countdown` | C | corpus-calibrated | 0.00 / 0.00 / 0.33 | 0.67 | — → 0.5/2 | 5 → 1.5 | 2% → 0% | 12% |
| `gen.false-range` | C | corpus-calibrated | 0.00 / 0.00 / 0.33 | 0.00 | 0.5/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.false-suspense` | C | corpus-calibrated | 0.00 / 0.00 / 0.00 | 0.00 | — → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.filler-phrases` | C | corpus-calibrated | 0.00 / 0.00 / 0.33 | 0.00 | 1/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.hedge-parade` | C | corpus-calibrated | 0.00 / 0.00 / 0.33 | 0.00 | — → 0.5/2 | 5 → 1.5 | 7% → 1% | 0% |
| `gen.magic-adverbs` | C | corpus-calibrated | 0.00 / 0.67 / 1.00 | 0.67 | 3/3 → 0.67/2 | 5 → 2 | 0% → 3% | 5% |
| `gen.negative-parallelism` | C | corpus-calibrated | 0.00 / 0.33 / 0.67 | 1.00 | 1.5/3 → 0.33/2 | 5 → 1 | 0% → 3% | 28% |
| `gen.rhetorical-selfqa` | C | corpus-calibrated | 0.00 / 0.00 / 0.00 | 0.00 | 0.8/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.rule-of-three` | C | corpus-calibrated | 2.67 / 5.00 / 7.33 | 5.66 | 6/3 → 5/4 | 10 → 15 | 4% → 11% | 18% |
| `gen.bold-slop` | C | out-of-register | 0.00 / 0.00 / 0.00 | 1.33 | 2/3 → 0.5/2 | 5 → 1.5 | 0% → 0% | 25% |
| `gen.concept-labels` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | 0.1/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.despite-challenges` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | — → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.editorializing-lexicon` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | 2/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.emoji-decoration` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | 0.5/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.letter-structure` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | — → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.notability-canned` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | — → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.puffery-lexicon` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | 0.8/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.section-summaries` | C | out-of-register | 0.00 / 0.00 / 0.33 | 0.00 | — → 0.5/2 | 5 → 1.5 | 3% → 0% | 0% |
| `gen.superficial-analysis` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | 1/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.teacher-mode` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | 1/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.vague-attribution` | C | out-of-register | 0.00 / 0.00 / 0.00 | 0.00 | — → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `fic.air-thick-with` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.00 | 0.00 | 1/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `fic.body-parts-acting` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.33 | 0.33 | 2/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `fic.breath-cliches` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.00 | 0.00 | 1/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `fic.dialogue-adverbs` ⚠ | C | provisional-modern | 0.00 / 1.00 / 2.33 | 1.00 | 1.5/2 → 1/2 | 5 → 3 | 5% → 13% | 13% |
| `fic.dialogue-beats-stock` ⚠ | C | provisional-modern | 0.00 / 0.67 / 1.33 | 1.33 | 4/4 → 0.67/2 | 5 → 2 | 0% → 5% | 28% |
| `fic.emotion-narration` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.00 | 0.00 | 1.5/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 1% |
| `fic.fragment-cascade` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.33 | 0.73 | 2/2 → 0.5/2 | 5 → 1.5 | 0% → 1% | 19% |
| `fic.knew-with-certainty` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.00 | 0.00 | 0.8/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `fic.lesson-stated` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.00 | 0.00 | 1/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `fic.metaphor-stacking` ⚠ | C | provisional-modern | 0.00 / 0.33 / 0.33 | 0.50 | 1.5/2 → 0.33/2 | 5 → 0.99 | 0% → 1% | 8% |
| `fic.participial-tail` ⚠ | C | provisional-modern | 0.67 / 1.67 / 3.66 | 1.71 | 2/3 → 1.7/2 | 5 → 5.1 | 9% → 9% | 10% |
| `fic.purple-lexicon` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.33 | 0.00 | 1/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 1% |
| `fic.scent-density` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.33 | 1.00 | 2/3 → 0.5/2 | 5 → 1.5 | 0% → 0% | 24% |
| `fic.something-shifted` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.00 | 0.00 | 1/2 → 0.5/2 | 5 → 1.5 | 0% → 0% | 0% |
| `gen.ai-vocabulary-tier1` ⚠ | C | provisional-modern | 0.00 / 0.00 / 0.67 | 0.33 | — → 0.5/2 | 5 → 1.5 | 10% → 1% | 2% |
| `gen.ai-vocabulary-tier2` ⚠ | C | provisional-modern | 0.00 / 0.33 / 1.00 | 1.02 | 4/3 → 0.33/2 | 5 → 1 | 0% → 6% | 22% |
| `gen.em-dash-density` ⚠ | C | provisional-modern | 6.67 / 13.33 / 23.00 | 12.98 | 3/4 → 13/4 | 5 → 39 | 83% → 11% | 10% |

### Rules that got *noisier*, deliberately

Five rules now fire more often on human prose than before: `gen.rule-of-three` (4%→11%),
`fic.dialogue-adverbs` (5%→13%), `gen.ai-vocabulary-tier2` (0%→6%),
`fic.dialogue-beats-stock` (0%→5%), `gen.negative-parallelism` (0%→3%). This is the price
of a uniform 10% false-positive budget replacing gates that happened to be set too high to
fire, and four of the five buy real detection in exchange (28%, 13%, 22%, 28% AI firing).
`gen.rule-of-three` is the exception — 11% human against 18% AI is a lift of only 1.6×, and
it remains a weak discriminator at any threshold.

---

## 5. Structural analyzer parameters

Chosen from parameter sweeps at the same ~10% human budget. Percentages are the share of
chunks where the rule fires.

| Rule | Parameter | Before → after | Human | AI | Lift |
|---|---|---|---|---|---|
| `gen.repeated-opener` | `minRepeats` | 3 → **5** | 64.2% → 8.8% | 96.2% → 43.0% | 1.5× → 4.9× |
| `fic.paragraph-punch` | `maxWords`, `minConsecutive` | 8, 3 → **4, 4** | 71.5% → 10.3% | 94.5% → 41.2% | 1.3× → 4.0× |
| `gen.dead-metaphor` | `minPer1000Words` | 5.0 → **8.0** | 22.8% → 3.7% | 42.5% → 8.3% | 1.9× → 2.2× |
| `fic.echo-name` | `minOccurrences` | 3 → **4** | 32.8% → 6.0% | 24.0% → 1.7% | inverted |
| `gen.vocab-diversity` | `minMattr` | 0.62 → **0.68** | 0% → 2.7% | 0% → 13.5% | inert → 4.9× |
| `gen.sentence-uniformity` | `maxCv` | 0.28 → **0.28** (unchanged) | 4.0% | 2.5% | inverted |

`fic.paragraph-punch` needed both levers moved together: `maxWords=4` alone still fires on
27% of human chapters, and `minConsecutive=6` alone on 21%. Only the combination reaches
10%. Sweeping one parameter at a time would have missed this, so the harness measures the
pair jointly.

**Two analyzers do not discriminate.** `fic.echo-name` and `gen.sentence-uniformity` fire
*more* on human fiction than AI fiction at every setting tested. Their parameters were
changed (or left) purely to stop them nagging — not because they detect anything. They
measure real craft issues; on this corpus they are not AI signals.

---

## 6. What this corpus cannot tell us

Gutenberg is pre-1930. Each rule is tagged with the standing of its measurement:

| Register | Rules | Meaning |
|---|---|---|
| `corpus-calibrated` | 16 | A construction any era's novelist uses. The gate can be trusted. |
| `provisional-modern` ⚠ | 18 | A modern habit. Gutenberg **understates** how often a present-day human writes it, so the gate may sit too low and nag. |
| `out-of-register` | 17 | Targets expository, encyclopedic, or machine output. A fiction corpus of any era says little; the near-zero readings confirm the rules don't misfire on narrative prose. |

**StoryScope does not resolve the provisional group.** It is modern but *AI-authored*: it
shows what LLM density looks like, never what a good modern human novelist's density looks
like. A gate must sit above normal **human** usage, and that number is in neither corpus.

### What I need from you

> **Answered by Pass 2** — a modern tier now exists and 8 of these 18 were promoted. The
> register counts above are Pass 1's; the current split is **23 corpus-calibrated / 11
> provisional / 17 out-of-register** (§14). What is still missing is commercial genre
> fiction — romance, thriller, mystery — which no CC corpus supplies.

Real modern human fiction — your manuscripts or any post-2000 commercial fiction — to
re-derive gates for the remaining provisional rules.

### One reclassification against expectation

`gen.em-dash-density` was expected to be register-neutral. **The data says otherwise**, so
it is tagged provisional:

- Victorian typography is dash-heavy: human median 6.67/1000 vs AI median 5.67/1000.
- At a 10% false-positive budget the rule catches 6.1% of AI chapters — no discrimination.

What is established beyond doubt is that the **old gate of 3.0 was wrong** — it sat below
the human median and fired on 83% of human chapters. What is *not* established is that 13.3
is right, because 13.3 describes 19th-century punctuation convention. Modern commercial
fiction almost certainly uses fewer em-dashes than Dickens, which would put the correct
modern gate somewhere below 13.3. This rule needs modern data more than any other.

### 17 rules remain unvalidated

Seventeen rules fire on **0% of both corpora** — mostly `out-of-register` ones
(`gen.puffery-lexicon`, `gen.teacher-mode`, `gen.emoji-decoration`, …). Their gates are
fallback values, not measurements. Neither corpus contains the phenomenon they detect, so
this pass confirms only that they don't misfire on fiction. Validating them needs a corpus
of AI *non-fiction*, which is out of scope here.

---

## 7. SPEC §15: whole-document vs. windowed gating — **resolved, keep whole-document**

The hypothesis (SPEC §15) was that a globally clean chapter can hide a locally slop-dense
passage, so gates should fire on the densest sliding window rather than the whole document.

**Method.** Two schemes over the same data: whole-document density vs. max density over
2,000-word windows stepped by 500. Negative class 1,021 human 5,000-word documents,
positive class 295 AI stories, lengths matched so windows form symmetrically. Raw firing
rates would be meaningless — max-window density is arithmetically ≥ whole-document density,
so windowing "detects more" of everything, human text included. So the false-positive rate
was pinned at ≤10% on human prose for both schemes, and the schemes compared on **true
positives at that fixed price**.

**Pre-registered bar** (set before looking at the result): windowing wins only if it lifts
aggregate TPR by ≥5 points *and* improves more rules than it degrades.

| | Whole-document | Max-window | Δ |
|---|---|---|---|
| Mean TPR @ FPR ≤ 10% (post-calibration, n=39) | **12.9%** | 10.5% | **−2.4 pts** |
| Mean TPR @ FPR ≤ 10% (pre-calibration, n=38) | **15.1%** | 11.6% | **−3.5 pts** |
| Rules improved / degraded (post) | — | 15 / 12 | — |

Windowing **loses**, and loses under both rule configurations — the conclusion is not an
artifact of the thresholds being calibrated. It failed the bar by a wide margin.

**Why the intuition was backwards.** Max-window gating helps only when the positive class
is bursty and the negative class is not. Here it is the opposite: **AI slop is spread
evenly through a document, while human prose is bursty.** SPEC §15 already noted that
Austen's dashiest 700-word stretches exceed 5/1000 — that observation turns out to be the
argument *against* windowing, not for it. Taking a maximum rewards exactly that human
burstiness, which forces the threshold up to hold the false-positive rate, and uniformly
dense AI documents then fail to clear the higher bar. `gen.repeated-opener` shows it
cleanly: holding the same false-positive rate costs a threshold rise from 0.22 to 1.00 per
1,000 words — 4.6× — and AI true positives fall from **42.0% to 19.0%**.
`gen.negative-parallelism` behaves identically (0.22 → 1.00, TPR 55.9% → 32.2%).

A second effect compounds it: a 2,000-word window can only express densities in multiples
of 0.5/1000, so for the many rules that fire once or twice a chapter, windowing quantizes
away the resolution the whole-document measure retains.

**Decision: whole-document gating stands.** `ApplyFrequencyGate` is unchanged. SPEC §4.3
and §15 record the decision and this evidence.

---

## 8. Effect on the document fixtures

| Fixture | Before | After |
|---|---|---|
| `llm-chapter.txt` | 40.68 | 38.45 |
| `hybrid.txt` | 18.95 | 18.28 |
| `persuasion-excerpt.txt` | 2.43 | **3.04** |
| `public-domain-excerpt.txt` | 0.00 | 0.00 |

The ordering invariant holds. `expected-scores.json` is re-baselined so the ±3 tolerance is
centred on the new values rather than inherited from the old ones.

Verbatim Austen rising slightly (2.43 → 3.04) is the correct direction: several rare-phrase
rules had saturation lowered from 5.0 to 1.5, so the handful of real matches in Austen now
register instead of rounding to nothing. It remains far below the hybrid fixture, and
`Human_excess_fires_findings_but_gates_keep_them_quiet` still passes — em-dashes fire and
stay suppressed under the *new* gate, which is the real proof the calibration worked.

731 tests green, up from 717 (10 new provenance tests, 4 new fixture samples).

---

## 9. Reproducing this

```bash
python3 tools/corpus/fetch_corpus.py --all
dotnet run --project tools/Deslopify.Calibration -c Release
python3 tools/apply_calibration.py
dotnet test
```

The corpus is gitignored; `tools/corpus/gutenberg_manifest.json` and `corpus-lock.json`
(SHA-256 per file) make a run reproducible and tamper-evident —
`fetch_corpus.py --verify` re-checks the cache without refetching.

Running the harness against the calibrated packs recommends **0 changes**, which is the
cheapest available check that the report and the packs still agree.

## 10. What this does not establish

- **Not an AI detector, and these numbers do not make it one.** The best single rule reaches
  42% true positives at a 10% false-positive rate. The SDI measures the Style Quality slice
  of the Shaib et al. taxonomy and nothing else (SPEC §7).
- **Human class is pre-1930 only.** The single largest limitation; see §6.
- **AI class is one dataset, five models, one prompt style.** Story-length fiction written
  to a prompt. It is not evidence about how a writer's own edited-AI drafts behave.
- **Thresholds are per-rule and register-blind.** Genre profiles remain out of scope
  (SPEC §15 resolved item 3).

---
---

# Pass 2 — modern human fiction (2026-07-31)

Pass 1 left 18 rules **provisional**: Project Gutenberg is pre-1930, so it understates how
often a present-day novelist writes a modern habit, and StoryScope cannot substitute
because it is AI-authored — a gate must sit above normal *human* usage.

`gen.em-dash-density` was the sharpest case and the reason for this pass. Pass 1 proved
its old gate of 3.0 was wrong (below the human median, firing on 83% of chapters) but
replaced it with 13.3, the p90 of *Victorian* punctuation. That number turns out to be far
too permissive for modern prose: at gate 13, the rule fired on **1.1%** of modern chapters.
It was, in practice, switched off for the register the tool actually serves.

## 11. The modern corpus

Sources are the vetted list in [`corpus-sources.md`](corpus-sources.md): CC-licensed,
professionally edited, published pre-2022 (so human-authored), with an independent quality
signal. Gutenberg is **retained** as the historical tier, not replaced.

| | Value |
|---|---|
| Works fetched | 17 of 25 listed |
| Words before per-author cap | 2,715,299 |
| **Words after cap** | **779,089** (260 chunks) |
| Authors | 7 |
| Licenses found | CC BY-NC-SA 1.0 / 2.5 / 3.0, CC BY-NC-ND 2.5 / 3.0, CC BY-ND-NC 1.0 |

Every license was **verified at fetch time** and the string actually found was recorded —
not assumed from the source list. That mattered: four Doctorow novels no longer state a
license on their download page at all, and carry it only in the book's own front matter;
two works cite more than one license (Down and Out carries both BY-NC-SA 1.0 and the older
BY-ND-NC 1.0). Nothing was fetched on the strength of a stale note.

### Composition after capping — who actually defines "human" here

No author may exceed 15% of the sub-corpus. The cap is solved to a fixed point (capping the
largest author shrinks the total, which lowers the cap again), and chunks are sampled at
random across **all** of an author's works with a fixed seed — never the first N words and
never whole novels, because Doctorow's YA and his adult SF differ in register.

| Author | Genre | Works | Chunks before → after | Words after | Share |
|---|---|---|---|---|---|
| Cory Doctorow | Contemporary fantasy, SF, YA SF/technothriller | 8 | 321 → 39 | 117,000 | 15.0% |
| Peter Watts | Hard SF | 4 | 322 → 39 | 117,000 | 15.0% |
| Charles Stross | SF | 1 | 100 → 39 | 117,000 | 15.0% |
| Kelly Link | Literary short fiction | 1 | 58 → 39 | 116,872 | 15.0% |
| John Kessel | Literary short fiction | 1 | 41 → 39 | 116,786 | 15.0% |
| Maureen McHugh | Literary short fiction | 1 | 33 → 33 | 98,886 | 12.7% |
| Doctorow & Stross | SF | 1 | 32 → 32 | 95,545 | 12.3% |

With seven contributors a 15% cap is close to the 14.3% equal share, so this is
deliberately near-equal representation. It costs 71% of the fetched words — Doctorow and
Watts each supplied ~960k and keep 117k. Voice diversity is worth more than volume here:
the corpus is skewed by who chose a CC license, which is a fact about licensing, not prose.

**Co-authored work gets its own author key** so it cannot inflate either contributor's
share.

### What is missing, and what that costs

Eight of the 25 listed works could not be fetched in an allowed format. **No substitutions
were made** — swapping in a different Doctorow novel would defeat the purpose of a vetted
list. Full list and URLs in `modern_manifest.json` under `unavailable`; the expensive ones:

- **Warbreaker (Sanderson) — the most costly loss.** The only commercial epic fantasy on
  the list. Its final text (v6.1) is published only as PDF and Mobipocket; the `.docx`
  files on the page are **drafts 1.0–4.2** and the v6.1 zip link is dead. Calibrating
  "professionally edited prose" on a first draft would defeat the corpus, so it was skipped
  rather than approximated.
- **Nevada (Binnie)** — the only contemporary literary first-person voice.
- **The Prize in the Game (Walton)** — the only mythic fantasy.

**PDF was excluded by policy, not by accident.** PDF extraction normalises dashes and
quotes, drops ligatures and soft hyphens, and bleeds running heads into the text — exactly
the artifacts that would corrupt `gen.em-dash-density`, the measurement this pass exists
for. A punctuation threshold derived from extracted PDF measures the extractor.

The resulting corpus is therefore **SF-heavy with a literary short-fiction wing, and
contains no commercial genre fiction at all**. That shapes every conclusion below.

## 12. `gen.em-dash-density` — the rule this pass was for

| | Gutenberg | Modern | Modern, author-weighted |
|---|---|---|---|
| p90 density /1000 words | 13.33 | **8.67** | **5.00** |

Modern novelists use markedly fewer em-dashes than Victorian ones — a **−35% era shift**,
confirming the suspicion Pass 1 recorded but could not test. The gate moves **13 → 8.7**.

The effect on behaviour, per population:

| | Gate 13 (Victorian) | Gate 8.7 (modern) |
|---|---|---|
| Fires on modern human prose | 1.1% | **9.6%** |
| Fires on LLM prose | 10.1% | **27.8%** |
| Fires on Gutenberg prose | 11.3% | 31.9% |

So the rule went from effectively inert on modern prose to correctly calibrated on it, and
its detection of LLM prose nearly tripled. **The cost is Victorian prose: it now fires on
32% of Gutenberg chapters.** That is the right trade for a tool aimed at modern
manuscripts, but it is a real cost and it is why the combined-corpus worst-case number in
the summary table goes up rather than down.

**It stays provisional anyway** — because the author-weighted check disagrees sharply.

## 13. The author-weighted cross-check

Every gate was computed twice: pooled across capped chunks, and with each author's own p90
taken first and then the median across authors, so every author counts once regardless of
volume. Where the two disagree by more than a third, the pooled number is one writer's tic
rather than a population habit.

| Rule | Pooled p90 | Author-weighted p90 | Shift | Outcome |
|---|---|---|---|---|
| `gen.em-dash-density` | 8.67 | 5.00 | −42% | **kept provisional** |
| `gen.magic-adverbs` | 0.67 | 0.33 | −50% | gate unchanged (rests on Gutenberg) |
| `gen.vocab-diversity` | 0.33 | 0.00 | −100% | structural; gate unchanged |
| `gen.bold-slop` | 0.34 | 0.00 | −100% | out-of-register; untouched |

Em-dash density is the important one. A typical modern author in this corpus sits at
**5.0/1000**, but the pooled p90 is 8.67 — one or two heavy dash users pull it up. The gate
of 8.7 is therefore defensible but soft, and the rule keeps its provisional mark until a
broader author pool settles it. This is precisely the failure mode a per-author cap alone
would not have caught: capping equalises *volume*, not *influence on a percentile*.

## 14. Re-tagging: what modern data now supports

**Promoted to `corpus-calibrated` (7):** `gen.ai-vocabulary-tier1`,
`gen.ai-vocabulary-tier2`, `fic.fragment-cascade`, `fic.metaphor-stacking`,
`fic.participial-tail`, `fic.dialogue-adverbs`, `fic.scent-density`.

Final split: **23 corpus-calibrated / 11 provisional / 17 out-of-register.**

Promotion required **all** of: ≥3 distinct authors, ≥300,000 words, the rule actually
**exercised** by the modern corpus (p90 > 0), and no author-sensitivity flag.

> The "exercised" condition was added after the first run promoted `fic.breath-cliches`,
> `fic.something-shifted` and `fic.knew-with-certainty` on the strength of **zero** firing
> chunks out of 260. A corpus that never once exercises a rule has not validated its
> threshold — it is silent about it, which is not the same as supportive. A p90 of 0 means
> the gate came from the rare-rule fallback, not from modern evidence, so there is nothing
> to promote on.

**Still provisional (11)**, with reasons:

| Rule | Why it stays provisional |
|---|---|
| `gen.em-dash-density` | Author-sensitive: pooled 8.67 vs author-weighted 5.00 |
| `fic.body-parts-acting` | **Pinned.** Romance/thriller absent from any CC corpus |
| `fic.emotion-narration` | **Pinned.** Same |
| `fic.dialogue-beats-stock` | **Pinned.** Same — and modern data moved its gate 0.67 → 1.3 |
| `fic.breath-cliches` | Not exercised: 0 of 260 modern chunks |
| `fic.something-shifted` | Not exercised: 0 of 260 |
| `fic.knew-with-certainty` | Not exercised: 0 of 260 |
| `fic.lesson-stated` | Not exercised: 1 of 260 |
| `fic.air-thick-with` | Not exercised: 4 of 260 |
| `fic.purple-lexicon` | Not exercised: 10 of 260, p90 still 0 |
| `fic.paragraph-punch` | Not exercised **after** its parameter change: 20 of 260, p90 0 |

The three **pinned** rules stay provisional however clean the numbers look, per
`corpus-sources.md`: romance and thriller are the densest legitimate users of exactly those
beats, and no CC corpus contains them. `fic.dialogue-beats-stock` shows why this caution is
warranted — modern data says the Victorian gate was **twice too tight** (0.67 → 1.33), and
a romance corpus would very likely loosen it further still.

> **`fic.paragraph-punch` resolved itself.** It met the promotion floor before its
> parameter was re-swept, and I was going to flag it for your review anyway — it is the
> rule most exposed to Warbreaker's absence, since short dramatic paragraph endings are a
> commercial-genre habit and this corpus contains no commercial genre fiction. Raising
> `minConsecutive` to 6 dropped its modern p90 to 0, so the "exercised" test now keeps it
> provisional on its own. The caution and the arithmetic happen to agree.

### Era-sensitivity — which rules depend on *when* the prose was written

12 rules shift more than a third between eras. The largest:

| Rule | Gutenberg → Modern | Shift |
|---|---|---|
| `gen.dead-metaphor` | 0.00 → 9.01 | +100% |
| `fic.paragraph-punch` (structural) | 1.33 → 2.67 firing density | +50% |
| `fic.dialogue-beats-stock` | 0.67 → 1.33 | +50% |
| `gen.em-dash-density` | 13.33 → 8.67 | **−35%** |
| `fic.dialogue-adverbs` | 1.00 → 0.67 | −33% |

Em-dash density is the only major rule where modern prose is **quieter** than Victorian.
Everything else that moved, modern prose does *more* — which is the general lesson: a
Gutenberg-only baseline systematically under-estimates modern human usage, so it makes
gates too tight, not too loose. The one exception is punctuation, where Victorian
typography was simply heavier.

## 15. Structural parameters, re-swept against modern prose

Two exceeded the ~10% false-positive budget once measured on modern rather than Victorian
text:

| Rule | Parameter | Change | Modern FPR | LLM detection |
|---|---|---|---|---|
| `gen.repeated-opener` | `minRepeats` 5 → **6** | modern fired 17.3% at 5 | 17.3% → **4.6%** | 42.1% → 20.0% |
| `fic.paragraph-punch` | `minConsecutive` 4 → **6** | modern fired 29.6% at 4 | 29.6% → **7.7%** | 39.8% → 10.6% |

`fic.paragraph-punch` carries the most interesting era finding in this pass: on Victorian
prose it discriminated **4.0×**, on modern prose only **1.4×** (7.7% human vs 10.6% LLM).
The short-dramatic-paragraph-ending beat has become ordinary modern craft rather than a
tell. It is still worth flagging at density, but it is no longer strong evidence.

**Left unchanged, and why:** `gen.dead-metaphor` (14.2% modern FPR but *inverted* — human
prose fires more than LLM prose at every setting), `gen.sentence-uniformity` (inverted,
5.4% vs 2.5%), `fic.echo-name` (inverted, 9.2% vs 1.7%), `gen.vocab-diversity` (11.2% vs
13.5%, a 1.2× lift on modern prose against 4.9× on Gutenberg). Quieting a rule that
provides no detection value is cosmetic; these four need rework or removal, which is a
product decision beyond a calibration pass.

## 16. The trade, stated plainly

Mean across all 51 rules, at the gates actually shipped:

| Population | Before Pass 2 | After Pass 2 |
|---|---|---|
| **Modern human prose (FPR)** | 3.78% | **3.22%** |
| Gutenberg prose (FPR) | 2.13% | 2.29% |
| Combined human (FPR) | 2.34% | 2.41% |
| **LLM prose (detection)** | 6.58% | 5.78% |
| Rules over 10% FPR on modern prose | 6 | **4** |

The tool got **quieter on the register it targets** and slightly noisier on the historical
one. Mean detection fell 0.8 points, almost entirely because `gen.repeated-opener` and
`fic.paragraph-punch` were buying their detection with a 17–30% false-positive rate on
modern prose — that was not a good trade and undoing it is the point.

`gen.em-dash-density` moved the opposite way and dominates the per-rule story: detection
10.1% → 27.8% while its modern false-positive rate went from 1.1% (inert) to 9.6% (on
budget).

## 17. Full three-way comparison

`E` = era-sensitive · `A` = author-sensitive · FPR columns are **modern** prose.

| Rule | Grp | Register | Gutenberg p90 | Modern p90 | Author-wtd | Combined | Era shift | Gate before → after | FPR modern b→a | AI b→a |
|---|---|---|---|---|---|---|---|---|---|---|
| `gen.curly-artifacts` | A | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | — | 0%→0% | 0%→0% |
| `gen.inline-header-lists` | A | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | — | 0%→0% | 1%→1% |
| `gen.model-disclaimers` | A | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | — | 0%→0% | 0%→0% |
| `gen.placeholder-text` | A | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | — | 0%→0% | 0%→0% |
| `gen.sycophancy` | A | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | — | 0%→0% | 0%→0% |
| `fic.echo-name` | B | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | — | 9%→9% | 2%→2% |
| `gen.dead-metaphor` E | B | corpus-calibrated | 0.00 | 9.01 | 8.33 | 0.00 | +100% | — | 14%→14% | 8%→8% |
| `gen.repeated-opener` | B | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | — | 17%→5% | 42%→20% |
| `gen.sentence-uniformity` | B | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | — | 5%→5% | 3%→3% |
| `gen.vocab-diversity` EA | B | corpus-calibrated | 0.00 | 0.33 | 0.00 | 0.00 | +100% | — | 11%→11% | 13%→13% |
| `fic.paragraph-punch` | B | provisional-modern | 0.00 | 0.00 | 0.00 | 0.00 | +0% | — | 30%→8% | 40%→11% |
| `fic.dialogue-adverbs` E | C | corpus-calibrated | 1.00 | 0.67 | 0.67 | 1.00 | -33% | 1→0.67 | 4%→4% | 13%→17% |
| `fic.fragment-cascade` E | C | corpus-calibrated | 0.00 | 0.33 | 0.33 | 0.00 | +100% | 0.5→0.33 | 5%→5% | 19%→19% |
| `fic.metaphor-stacking` | C | corpus-calibrated | 0.33 | 0.37 | 0.33 | 0.33 | +9% | 0.33→0.37 | 10%→10% | 8%→8% |
| `fic.participial-tail` | C | corpus-calibrated | 1.67 | 1.37 | 1.00 | 1.67 | -18% | 1.7→1.4 | 7%→10% | 10%→15% |
| `fic.scent-density` E | C | corpus-calibrated | 0.00 | 0.33 | 0.33 | 0.00 | +100% | 0.5→0.33 | 2%→2% | 24%→24% |
| `gen.ai-vocabulary-tier1` E | C | corpus-calibrated | 0.00 | 0.33 | 0.33 | 0.33 | +100% | 0.5→0.33 | 4%→4% | 2%→2% |
| `gen.ai-vocabulary-tier2` | C | corpus-calibrated | 0.33 | 0.33 | 0.33 | 0.33 | +0% | 0.33→0.33 | 10%→10% | 22%→22% |
| `gen.antithesis-seesaw` | C | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.copulative-avoidance` | C | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 1%→1% | 0%→0% |
| `gen.countdown` | C | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 12%→12% |
| `gen.false-range` E | C | corpus-calibrated | 0.00 | 0.33 | 0.33 | 0.00 | +100% | 0.5→0.33 | 2%→2% | 0%→0% |
| `gen.false-suspense` | C | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.filler-phrases` | C | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.hedge-parade` | C | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.magic-adverbs` A | C | corpus-calibrated | 0.67 | 0.67 | 0.33 | 0.67 | +0% | 0.67→0.67 | 4%→4% | 5%→5% |
| `gen.negative-parallelism` | C | corpus-calibrated | 0.33 | 0.33 | 0.33 | 0.33 | +0% | 0.33→0.33 | 6%→6% | 28%→28% |
| `gen.rhetorical-selfqa` | C | corpus-calibrated | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.rule-of-three` | C | corpus-calibrated | 5.00 | 5.33 | 5.10 | 5.00 | +6% | 5→5 | 20%→20% | 18%→18% |
| `gen.bold-slop` EA | C | out-of-register | 0.00 | 0.34 | 0.00 | 0.00 | +100% | 0.5→0.5 | 10%→10% | 25%→25% |
| `gen.concept-labels` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.despite-challenges` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.editorializing-lexicon` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.emoji-decoration` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.letter-structure` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.notability-canned` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.puffery-lexicon` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.section-summaries` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.superficial-analysis` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.teacher-mode` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.vague-attribution` | C | out-of-register | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `fic.air-thick-with` | C | provisional-modern | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `fic.body-parts-acting` | C | provisional-modern | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `fic.breath-cliches` | C | provisional-modern | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `fic.dialogue-beats-stock` E | C | provisional-modern | 0.67 | 1.33 | 1.07 | 0.67 | +50% | 0.67→1.3 | 17%→12% | 28%→12% |
| `fic.emotion-narration` | C | provisional-modern | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 1%→1% |
| `fic.knew-with-certainty` | C | provisional-modern | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `fic.lesson-stated` | C | provisional-modern | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `fic.purple-lexicon` | C | provisional-modern | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 1%→1% |
| `fic.something-shifted` | C | provisional-modern | 0.00 | 0.00 | 0.00 | 0.00 | +0% | 0.5→0.5 | 0%→0% | 0%→0% |
| `gen.em-dash-density` EA | C | provisional-modern | 13.33 | 8.67 | 5.00 | 12.67 | -35% | 13→8.7 | 1%→10% | 10%→28% |

---
---

# Pass 3 — Warbreaker, and a double-count bug (2026-07-31)

Two things landed together, and they are reported separately because conflating them would
misattribute both.

## 18. A double-count bug in HTML extraction

`html_to_text` counted every block element, so a `<div>` wrapping `<p>` elements
contributed its children's text twice — once from the div's `text_content()` and once from
each child. **Six of the seventeen fetched works were doubled**: Watts ×4, Stross, and Link.
Doctorow's `.txt` sources and two Small Beer titles use flat markup and were unaffected.

| Work | Committed | Corrected |
|---|---|---|
| watts-blindsight | 214,269 | 107,053 |
| watts-behemoth | 328,554 | 161,745 |
| stross-accelerando | 304,669 | 145,866 |
| link-stranger-things-happen | 174,514 | 87,023 |

It surfaced only because MOBI uses deeply nested markup, where the doubling was blatant
(every punctuation count came out at exactly 2×). My earlier check for duplicated
paragraphs missed it: the aggregate blocks are distinct strings, not repeats.

Per-1000-word densities are largely self-cancelling under uniform duplication, but the
**structural** rules are not — paragraph-punch, repeated-opener and echo-name all saw giant
aggregate paragraphs interleaved with real ones. `fic.paragraph-punch`'s modern p90 rising
from 0 to 2.0 is attributable to this fix, **not** to Warbreaker: it is 2.0 with the draft
and 2.0 without it.

The extractor now takes only leaf blocks. Fixed sources re-extract byte-identically.

## 19. Warbreaker: which source, and what was stripped

**Source used: the `.mobi`.** Both were extracted and compared, and all seven punctuation
counts matched **exactly** — em dash 0/0, en dash 0/0, the four curly quotes
(123, 6524, 6870, 6833), and double hyphen 1609. The conversion was clean, so either would
have served; the `.mobi` was preferred as the original artifact rather than a derivative.
Extraction is stdlib PalmDOC LZ77, so no converter sits between the book and the measurement.

**Provenance: draft 6 of ~8, before copy editing.** The author's own front matter says
"this is still a work in progress"; `metadata.opf` says "Final draft ... before copy editing".
Sanderson released every draft under CC, so no copy-edited CC text exists. Admitted under
the exception recorded in `corpus-sources.md`, tagged `draft`, and **excluded from all
punctuation and typography rules** — a text with zero em dashes and 1,168 double hyphens
measures the author's typing, not published practice.

**Matter stripped — 42,339 words, 17% of the file:**

- Front (1,851 words): introduction, rights/CC licence explanation, dedication, acknowledgements.
- Back (40,488 words): the *Ars Arcanum* appendix (bare terms and numbers), the author's
  revision notes, and **sample chapters of three other novels** — *Elantris*, *Mistborn*, and
  *Alcatraz Versus the Evil Librarians*. Those 40k words would otherwise have been measured
  as this author's craft in this book.

Markers are asserted, so a reissue that renames a heading fails loudly rather than quietly
admitting ads.

**Reproducibility.** Warbreaker is a manual source and cannot be fetched. It lives in its own
`manual` section of the manifest, is never attempted as a download, is checked against the
recorded SHA-256 of the original file before extraction, and is reported on every run as
`MANUALLY SUPPLIED — NOT reproducible by fetch alone`. `fetch_corpus.py --all` still
reproduces every other source; the guarantee is now explicitly partial rather than quietly
untrue.

## 20. Cap arithmetic with an eighth author

| Author | Genre | Works | Chunks before → after | Words after | Share |
|---|---|---|---|---|---|
| Brandon Sanderson | Commercial epic fantasy | 1 | 65 → 49 | 147,000 | 14.9% |
| Peter Watts | Hard SF | 4 | 159 → 49 | 147,000 | 14.9% |
| Cory Doctorow | Contemporary fantasy, SF, YA | 8 | 321 → 49 | 146,243 | 14.8% |
| Charles Stross | SF | 1 | 48 → 48 | 144,000 | 14.6% |
| John Kessel | Literary short fiction | 1 | 41 → 41 | 122,786 | 12.4% |
| Maureen McHugh | Literary short fiction | 1 | 33 → 33 | 98,886 | 10.0% |
| Doctorow & Stross | SF | 1 | 32 → 32 | 95,545 | 9.7% |
| Kelly Link | Literary short fiction | 1 | 29 → 29 | 86,706 | 8.8% |

The sub-corpus **grew** from 779,089 to 988,166 words even though the cap fraction is
unchanged. Two effects: the double-count fix left Watts, Stross and Link with less to trim,
and an eighth author raises the fixed-point total. Only three authors now bind against the
cap instead of five, and the spread is 8.8%–14.9% rather than five authors pinned at exactly
15.0%. 330 modern chunks, of which **281 are punctuation-eligible** (Warbreaker's 49 excluded).

## 21. What Warbreaker actually changed

Isolated properly: both runs below use the corrected extractor, so the only difference is
Warbreaker's presence.

| Rule | Modern p90 without | with | Gate without → with |
|---|---|---|---|
| `fic.participial-tail` | 1.57 | **3.33** | 1.6 → **3.3** |
| `fic.dialogue-beats-stock` | 1.33 | **3.00** | 1.3 → **3.0** |
| `fic.dialogue-adverbs` | 0.33 | 0.67 | 0.33 → 0.67 |
| `gen.em-dash-density` | 8.67 | 9.00 | 8.7 → 9 |
| `gen.false-range` | 0.33 | 0.00 | 0.33 → 0.5 |

The last two did **not** come from Warbreaker's own text — it is excluded from punctuation
rules. They moved because adding an eighth author changed the cap, which redistributed
chunks among the other authors. Worth stating plainly: a manual source perturbs every gate
through the cap, not only the rules it feeds.

### The cost, which is large and needed a decision (taken in §24)

Commercial fantasy uses participial tails and stock dialogue beats far more heavily than SF
or literary short fiction, so calibrating to Warbreaker roughly doubles both gates — and
that nearly disables both rules as detectors:

| Rule | Modern FPR | LLM detection |
|---|---|---|
| `fic.participial-tail` | 10.0% → 10.9% | **14.8% → 1.9%** |
| `fic.dialogue-beats-stock` | 11.5% → 10.3% | **12.2% → 0.7%** |

Both are flagged **author-sensitive** — pooled 3.33 against author-weighted 1.13, and
pooled 3.00 against 1.43 — meaning one author drives each gate. So the current policy
(gate = pooled modern p90) adopts a number the cross-check simultaneously labels untrustworthy.

> **Recommendation, not applied.** For author-sensitive rules, take the gate from the
> **author-weighted** p90 rather than the pooled one. The cross-check exists to detect "this
> is one writer's tic", and the coherent response to detecting that is not to adopt the tic.
> That would put participial-tail near 1.1 and dialogue-beats-stock near 1.4, preserving
> their detection. It is a policy change, so it is reported rather than taken unilaterally.

**Resolved 2026-08-01 — recommendation NOT adopted; the pooled gate stays.** See §24 for
the decision and the evidence behind it, which is thinner than the question deserves.

## 22. Promotion decisions

The rule that Warbreaker may never be the sole basis for a promotion is enforced
symmetrically: a rule is promoted only if it would **also** be promoted from the draft-free
corpus, evaluated with the same floor and the same author-sensitivity check.

- **Blocked as draft-dependent (1):** `fic.dialogue-adverbs` — p90 0.67 with the draft,
  0.33 without, and the promotion flips on that. Kept provisional.
- **Blocked as author-sensitive (4):** `gen.em-dash-density`, `fic.paragraph-punch`,
  `fic.participial-tail`, `fic.dialogue-beats-stock`.
- **`fic.participial-tail` is demoted** from corpus-calibrated back to provisional. Pass 2
  promoted it on a doubled corpus; with the corrected extraction and the author-weighted
  check it no longer qualifies. A demotion is the system working.

Final split: **21 corpus-calibrated / 13 provisional / 17 out-of-register.**

## 23. Net effect

| Population | After Pass 2 | After Pass 3 |
|---|---|---|
| Modern human prose (FPR) | 3.22% | 3.20% |
| Gutenberg prose (FPR) | 2.29% | 1.98% |
| Combined human (FPR) | 2.41% | 2.18% |
| LLM prose (detection) | 5.78% | 5.29% |
| Rules over 10% FPR on modern prose | 4 | 7 |

False-positive rates improved slightly and detection fell — almost entirely from the two
gates Warbreaker raised. The rise in rules over the 10% modern budget is a measurement
artifact of the corrected corpus rather than a behaviour change: several rules sat just
under the line and the recomposed corpus moved them just over it.

Fixtures: 39.10 / 18.40 / 3.08 / 0.00, ordering invariant holds, harness re-run against the
applied packs recommends **0 changes**.

**The corpus now contains commercial genre fiction for the first time** — one book, one
author, one pre-copyedit draft. That is a real gain over none, and it is nowhere near enough
to lift the pinned rules. `fic.body-parts-acting` and `fic.emotion-narration` are still not
exercised by it at all.

---

# §21 resolved — the pooled gate stays (2026-08-01)

## 24. The decision

**Policy unchanged: the gate is the pooled modern p90, including for rules the
author-weighted cross-check flags as author-sensitive.** The §21 recommendation — switch
author-sensitive rules to the author-weighted p90 — is **rejected**. No packs change; no
gate is recomputed; `fic.participial-tail` ships at 3.3 and `fic.dialogue-beats-stock` at
3.0, exactly as after Pass 3.

### The evidence, stated at its real size

Two chapters of human-written fiction by this project's author, held out of the corpus and
used only to adjudicate this policy question. Nothing here was fed back into a threshold.

| Rule | Chapter A | Chapter B | Author-weighted candidate | Shipped pooled gate | In the decisive band? |
|---|---|---|---|---|---|
| `fic.dialogue-beats-stock` | 1.5 | 2.9 | 1.43 | 3.0 | **yes, both** |
| `fic.participial-tail` | 0 | 0 | 1.13 | 3.3 | no — rule never engages |

**`fic.dialogue-beats-stock` — evidence for pooled.** Both chapters land between the two
candidate gates, which is the only region where the policies disagree. The author-weighted
policy would have fired on both; the pooled gate suppressed both. The below-threshold
findings were read individually and judged legitimate craft rather than tics — hiding them
by default is the correct default. That is the one thing this exercise establishes.

**`fic.participial-tail` — no evidence either way.** Density 0 in both chapters. The rule
does not engage this prose at *any* candidate gate, so it cannot discriminate between the
policies. Recorded as **no evidence**, explicitly not as support for the pooled gate. The
§21 concern about this rule (pooled 3.33 against author-weighted 1.13, detection cut to
1.9%) is untouched by anything measured here and remains live.

### What this does not establish

n = 2 chapters, one author, one rule actually in the decisive band. That is a decision made
on the thinnest admissible evidence, and it is recorded that way rather than dressed up.
It says nothing about the pooled policy for `gen.em-dash-density` or `fic.paragraph-punch`,
the other two author-sensitive rules. Both rules in the table stay **provisional** — one
author is not a population, and prose that agrees with a gate does not validate it.

### Watch item

`fic.dialogue-beats-stock` at 2.9 against a 3.0 gate is one beat-heavy chapter away from
firing. If it starts firing on prose the author considers fine, the reading is **the gate is
marginally tight** — not that the rule is working. A first-fire on accepted prose is
evidence to loosen toward the pooled-p90-plus-margin, not a detection success to bank.
