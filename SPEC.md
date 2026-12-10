# Deslopify Editor — Specification

**Version:** 0.3 (draft)
**Date:** 2026-07-30
**Status:** For review
**Target stack:** C# / .NET 10, Avalonia 12, AvaloniaEdit

---

## 1. Overview

Deslopify Editor is a cross-platform desktop application that helps writers identify and selectively revise "AI-isms" — stylistic patterns characteristic of LLM-generated prose (rule of three, em-dash overuse, negative parallelisms, stock phrases, etc.) — in any text, whether AI-generated or human-written.

### Guiding philosophy

1. **Flag, don't fix.** The tool highlights patterns and explains them; the writer decides what (if anything) to change. No auto-rewrite of the whole document.
2. **Density is the problem, not presence.** A single em-dash or triad is fine. The tool measures *frequency relative to text length* and surfaces excess, not individual sins.
3. **The writer stays in control.** Every fix is a manual edit by the user, optionally informed by LLM-suggested rewrites for a specific flagged span.
4. **Private by default.** Deterministic analysis runs 100% locally. LLM features are opt-in, on-demand, and support local models.

### Primary use case

Fiction manuscripts, edited chapter-by-chapter (roughly 1,000–15,000 words per document). Pasted-in arbitrary text is equally supported; nothing in the design assumes fiction.

---

## 2. Goals and non-goals

### Goals

- Deterministic, offline detection of AI-writing patterns with exact character offsets and stable, repeatable results.
- Inline highlighting in an editable text surface; highlights survive editing and re-analysis.
- Per-highlight inspection: which rule, why it matched, how to fix it (static docs always; LLM analysis on demand).
- Rule filtering: enable/disable individual rules, categories, or whole rule packs.
- A calibrated "slop density" score with per-rule breakdown (explicitly *not* an AI-detection probability).
- Rule packs as data files — extensible without recompiling. General pack (Wikipedia-derived) + Fiction pack at launch.
- Pluggable LLM providers: any OpenAI-compatible endpoint (Anthropic, OpenRouter, Ollama, LM Studio) plus a Claude Code CLI provider that uses the user's Claude plan.
- Cross-platform: Windows, macOS, Linux from one codebase.

### Non-goals (v1)

- Not an AI detector. No claim of detecting whether text is AI-written; the score estimates *stylistic impression*, nothing more.
- No whole-document AI rewriting or "one-click deslop."
- No grammar/spell checking (writers already have tools for this).
- No cloud sync, accounts, or collaboration.
- No .docx round-trip editing in v1 (plain-text import from .docx is a stretch goal; see §12).

---

## 3. Technology stack

| Concern | Choice | Notes |
|---|---|---|
| Runtime | .NET 10 (LTS) | Self-contained publish per platform |
| UI framework | Avalonia 12.x | Fluent theme; MVVM via CommunityToolkit.Mvvm |
| Editor control | AvaloniaEdit | Decorations via custom `IBackgroundRenderer` / `DocumentColorizingTransformer`; anchors via `TextAnchor` |
| Rules format | JSON (one file per pack) | Validated against a JSON Schema at load |
| Regex | .NET `Regex` (compiled, with match timeout) | Timeout guards against catastrophic backtracking |
| LLM client | Hand-rolled HTTP client against OpenAI `/v1/chat/completions` | Avoids heavy SDK dependencies; ~200 lines |
| Persistence | JSON settings file in per-OS app-data dir | `%APPDATA%`, `~/Library/Application Support`, `~/.config` |
| Testing | xUnit | Rule engine tested against fixture corpus (see §14) |
| Packaging | Velopack (or plain zip/dmg/AppImage initially) | Decide at Phase 4 |

### Solution layout

```
Deslopify.sln
├── src/
│   ├── Deslopify.Core/          # Rule engine, scoring, models. Zero UI deps.
│   ├── Deslopify.Llm/           # Provider abstraction + implementations.
│   ├── Deslopify.App/           # Avalonia UI (thin layer over Core).
│   └── rulepacks/               # general.json, fiction.json (embedded + user-overridable)
└── tests/
    ├── Deslopify.Core.Tests/
    └── fixtures/                # Sample texts with expected findings
```

`Deslopify.Core` and `Deslopify.Llm` have no Avalonia references — independently testable, and the UI layer stays replaceable.

---

## 4. Detection engine (deterministic)

### 4.1 Rule types

Each rule declares one of four matcher types:

1. **`regex`** — one or more .NET regex patterns. Covers most phrase-level tells ("not just X, but Y", "It's important to note", em-dash usage).
2. **`lexicon`** — a word/phrase list with optional inflection matching (e.g., *delve/delves/delving*). Compiled internally to a single alternation regex with word boundaries. Used for vocabulary tells.
3. **`structural`** — built-in named analyzers implemented in C# where regex is insufficient. Each is referenced by ID from a rule definition. Initial set:
   - `rule-of-three`: detects "A, B, and C" triads (noun/adjective/clause lists of exactly three).
   - `sentence-uniformity`: low "burstiness" — coefficient of variation of sentence length below threshold over a sliding window (the same metric detection tools use; see ANTI-SLOP reference).
   - `paragraph-punch`: flags consecutive paragraphs ending in a short (< N words) dramatic sentence. *Fiction-pack only — implement when the Fiction pack is authored (Phase 2), not before.*
   - `name-echo`: repeated proper-noun heuristic, no NLP. Candidate names = capitalized tokens that recur mid-sentence across the document. Flag when the same candidate appears ≥N times within a local window (~2–3 sentences) with no *different* candidate name intervening — no intervening name means pronouns would have been unambiguous, so the repetition is echo, not disambiguation. Multi-character scenes are thereby exempt structurally, not just via `whenItsFine`. *Fiction-pack only, Phase 2.*
   - `repeated-opener`: flags ≥3 nearby sentences/paragraphs opening with the same word/structure (anaphora abuse; also covers transition-word paragraph openers: *However, Furthermore, Additionally…*).
   - `vocab-diversity`: MATTR (moving-average type-token ratio) below threshold — document-level, contributes to the score without producing a highlight span.
   - `dead-metaphor`: a low-frequency content word recurring far above its expected rate across the document (the "walls and doors used 30 times" pattern).
4. **`frequency`** — wraps any of the above but only *reports* findings when density exceeds a threshold (see §4.3). Below threshold, matches are counted for the score but not highlighted.

### 4.2 Pipeline

```
text → sentence/paragraph segmentation → run enabled rules → Finding list → scoring
```

**Finding** (core model):

```csharp
record Finding(
    string RuleId,
    int Start, int Length,          // absolute char offsets
    string MatchedText,
    string? Note,                   // matcher-specific detail (e.g., which lexeme)
    Severity Severity);             // Info | Minor | Major (from rule, may be
                                    // escalated by density)
```

- Analysis is a pure function: `AnalysisResult Analyze(string text, RuleSet enabledRules)`. Same input → same output, always.
- Target performance: full analysis of a 15k-word chapter in < 250 ms on modest hardware. Runs on a background thread; UI is never blocked.
- Re-analysis triggers: explicit **Re-analyze** button, and optional auto mode (debounced ~1.5 s after typing stops). Between analyses, existing highlights track edits via AvaloniaEdit `TextAnchor`s so they move with the text rather than going stale.

### 4.3 Density thresholds

Frequency-type rules define thresholds per 1,000 words, e.g.:

```json
"frequency": { "per1000Words": 1.5, "minCount": 3 }
```

Below threshold: occurrences contribute (reduced weight) to the score but are rendered as subtle "info" underlines or hidden, per user setting. Above: full highlight at the rule's severity. This directly encodes the "excess is the problem" philosophy — em-dashes and triads only light up when they're *everywhere*.

**Gating scope: whole-document, not windowed.** A rule's density is computed over the entire analyzed document, not over the densest sliding window inside it. This was measured, not assumed — see §15 resolved item 5 and `docs/calibration.md` §7.

**Thresholds are calibrated, not guessed** (Phase 4, 2026-07-31). Defaults are derived from three corpora, measured over 3,000-word chunks — the app's actual unit of analysis:

- **Modern human** — 988k words of CC-licensed, pre-2022 fiction (18 works, 8 authors, per-author contribution capped at 15%). **This tier sets the gates**, because it is the register the tool serves. One work (Warbreaker) is a manually supplied pre-copyedit draft, excluded from punctuation rules and never sufficient on its own to promote a rule; `fetch_corpus.py --all` therefore reproduces every source except that one, and says so.
- **Historical human** — 5.1M words of Project Gutenberg fiction (42 works, 28 authors, 1818–1922). Retained for the era comparison: a rule whose density is unchanged between 1880 and 2010 is register-neutral, and one that moves is not.
- **LLM** — 1.2M words of StoryScope fiction across 5 models, which sets saturation.

The policy:

- **Gate** = human-corpus p90, i.e. a ~10% false-positive budget on real human prose. Where a rule is too rare for a percentile to mean anything (p90 = 0), the gate falls back to "two occurrences in a chapter trip it, one does not".
- **Saturation** = AI-corpus p90, floored at 3× the gate.
- **Provenance tells are never gated** and carry a deliberately low saturation (0.3) so a single occurrence pins the rule — a gate derived from corpus p90 would silently suppress the most conclusive finding the tool can make (§7). Enforced by `ProvenanceRuleGatingTests`.
- **Structural analyzers are never gated**; they already threshold internally, and their parameters are calibrated separately. `gen.rule-of-three` is the exception — it is structural but has no internal threshold, so it is gated like a regex rule.

- **Gates are computed twice** — pooled, and author-weighted with each author counted once. Where the two disagree materially the threshold reflects one writer's tic rather than a population habit, and the rule stays provisional. Capping equalises volume, not influence on a percentile.

Thresholds remain data and are user-adjustable per rule. Rules the corpora cannot yet license are marked **provisional** in `docs/calibration.md` — chiefly those describing commercial-genre habits, since romance, thriller and mystery are absent from any Creative Commons corpus.

---

## 5. Rule schema

One JSON file per pack. Schema (abridged):

```json
{
  "packId": "fiction",
  "packName": "Fiction AI-isms",
  "version": "1.0",
  "appliesTo": ["fiction"],
  "rules": [
    {
      "id": "fic.body-parts-acting",
      "name": "Autonomous body parts",
      "category": "narration",
      "severity": "minor",
      "matcher": {
        "type": "regex",
        "patterns": ["\\b(her|his|their|my)\\s+(heart|stomach|breath|hands?|eyes)\\s+(hammered|pounded|clenched|tightened|caught|hitched|widened)\\b"],
        "ignoreCase": true
      },
      "frequency": { "per1000Words": 2.0, "minCount": 2 },
      "doc": {
        "summary": "Body parts acting on their own ('her heart hammered', 'his breath caught').",
        "why": "LLMs lean on a small stock of physiological reaction beats to convey emotion, producing repetitive 'body-part autonomy' across a manuscript.",
        "whenItsFine": "Occasional use is standard craft. It reads as slop only when the same few reactions recur every scene.",
        "fixes": [
          "Replace with a character-specific action or piece of business.",
          "Convey the emotion through dialogue or decision instead of physiology.",
          "Vary the physical beat; avoid the stock heart/breath/stomach trio."
        ],
        "examples": [
          { "before": "Her heart hammered as the door creaked open.",
            "after": "She counted the creaks — three, same as last night — and reached for the bat." }
        ]
      }
    }
  ]
}
```

Notes:

- `doc` powers the right-hand inspector panel with zero LLM involvement.
- `whenItsFine` is mandatory for every rule — it operationalizes the "presence isn't the problem" philosophy and keeps the tool from hectoring.
- Packs load from an embedded resource, overridden by any same-ID file in the user's rules directory, so users can edit/extend rules with a text editor. A future in-app rule editor is a stretch goal.

---

## 6. Rule catalog (initial)

Two packs at launch, seeded from the five sources listed in `reference/README.md`:

- **Wikipedia's *Signs of AI writing*** — General-pack backbone.
- **tropes.fyi** — rhetorical/tonal tropes with concrete example phrasings; strongest source for regex patterns.
- **ANTI-SLOP.md** (NousResearch autonovel) — tiered lexicon (adopted directly, see `gen.ai-vocabulary`), structural patterns, and a summary of what detection tools measure (informs `sentence-uniformity` and `vocab-diversity`).
- **Shaib et al., *Measuring AI "Slop" in Text*** — expert-derived slop taxonomy (Information Utility / Information Quality / Style Quality). Grounds §7's scope caveat and the LLM review dimensions in §9.
- **Russell et al., *StoryScope*** — discourse-level idiosyncrasies of AI *fiction* specifically. Source for §6.3 and empirical support for several fiction rules.

**Scope note:** the essay includes many Wikipedia-specific signs (broken wikitext, non-existent templates/categories, fabricated citations, links-to-searches). These are deliberately excluded — they detect wiki vandalism, not prose style. Only prose-applicable signs are carried into the catalog.

### 6.1 General pack (`general.json`) — categories and representative rules

**Language & word choice**

- `gen.puffery-lexicon` — importance inflation: *stands as, serves as, is a testament to, plays a vital/significant role, underscores its importance, continues to captivate, leaves a lasting impact, watershed moment, deeply rooted, rich tapestry/heritage.*
- `gen.editorializing-lexicon` — *it's important to note, it is worth noting, notably, arguably, in conclusion, overall, ultimately.*
- `gen.ai-vocabulary` — LLM lexemes, tiered per ANTI-SLOP.md (tier drives severity and threshold):
  - *Tier 1 (flag every occurrence, Minor):* delve, utilize, leverage (verb), facilitate, elucidate, embark, endeavor, encompass, multifaceted, tapestry, testament to, paradigm, synergy, holistic, catalyze, juxtapose, realm, landscape (abstract), myriad, plethora.
  - *Tier 2 (flag in clusters — ≥3 per paragraph or density-gated, Info):* robust, comprehensive, seamless, cutting-edge, innovative, streamline, empower, foster, enhance, elevate, optimize, pivotal, intricate, profound, resonate, underscore, harness, navigate (abstract), cultivate, bolster, cornerstone, vibrant, crucial, meticulous, showcase, boasts, enduring, interplay.
  - Lexicon entries carry era metadata per the Wikipedia essay's cohorts (2023/GPT-4, 2024–25/GPT-4o, 2025+/GPT-5; Grok-specific: *causal, empirical, correlate*) — surfaced in the rule doc, not used for matching in v1.
- `gen.filler-phrases` — Tier-3 zero-information connectives: *it's worth noting, it's important to note, importantly, notably, interestingly, let's dive into/explore, in conclusion, to summarize, furthermore, moreover, additionally, in today's fast-paced world, at the end of the day, when it comes to, this begs the question.*
- `gen.magic-adverbs` — significance-inflating adverbs: *quietly, deeply, fundamentally, remarkably, arguably* (density-gated).
- `gen.hedge-parade` — stacked hedges: *may potentially, could possibly, might arguably, it's possible that… in some cases.*
- `gen.concept-labels` — invented compound labels used as established terms: *the X paradox/trap/creep/divide/vacuum/inversion* (≥2 distinct labels in a document).
- `gen.copulative-avoidance` — "is/are" avoidance: *serves as, stands as, functions as, operates as, marks a, represents a, boasts/features/offers a* (for "is/has"); lead-sentence *refers to*.
- `gen.vague-attribution` — *industry reports, observers have noted, some critics argue, experts believe* with no named source.
- `gen.notability-canned` — canned emphasis on notability/attribution/media coverage: *has been covered/featured in, received national media coverage, recognized by* + outlet lists (a newer-model tell).
- `gen.superficial-analysis` — trailing importance claims: *…ensuring X, …highlighting Y, …reflecting Z, …emphasizing W* as participial sentence tails.

**Structure & rhetoric**

- `gen.rule-of-three` (structural) — triad density.
- `gen.negative-parallelism` — the essay's three subtypes: *not just X, but (also) Y*; *not X, but Y*; *X rather than Y* (density-gated — the third form especially is common in human writing).
- `gen.antithesis-seesaw` — chiastic contrast framing: *X isn't just about A — it's about B*; cross-sentence reframe: *The question isn't X. The question is Y.*
- `gen.countdown` — dramatic negation countdown: *Not a bug. Not a feature. A fundamental design flaw.*
- `gen.rhetorical-selfqa` — self-posed question, instant answer: *The result? Devastating. The worst part? Nobody saw it coming.*
- `gen.false-range` — "from X to Y (to Z)" where X and Y aren't on a real scale: *from innovation to cultural transformation.*
- `gen.false-suspense` — manufactured-revelation transitions: *here's the kicker/the thing/where it gets interesting; the truth is simple; the real story is…*
- `gen.teacher-mode` — patronizing pedagogy: *think of it as…, it's like a…, let's break this down/unpack this, imagine a world where…*
- `gen.despite-challenges` — the acknowledge-and-dismiss formula: *Despite these challenges, X continues to thrive.*
- `gen.section-summaries` — paragraphs/sections ending in restatement ("In summary…", "Ultimately, …").
- `gen.sentence-uniformity` (structural) — low sentence-length variance.
- `gen.repeated-opener` (structural).
- `gen.vocab-diversity` (structural) — MATTR below threshold; document-level, contributes to score without a highlight span.
- `gen.dead-metaphor` (structural) — a single metaphor/rare content word beaten to death across the document.

**Punctuation & typography**

- `gen.em-dash-density` — em-dashes per 1,000 words above threshold; also flags the interruptive "—not X, but Y—" pattern, space-surrounded em-dashes ( — ), and the double-hyphen disguise (`--` at em-dash-like density — the tell survives the character substitution).
- `gen.curly-artifacts` — mixed curly/straight quotes, non-breaking spaces, stray Unicode (ellipsis char vs dots, → arrows) suggesting machine provenance.
- `gen.bold-slop` — markdown artifacts in prose: **bold mid-sentence**, stray `#` headings, bullet residue, title-case headings, bold-first bullets (**Label**: text on every list item).
- `gen.inline-header-lists` — "**Label:** text" vertical list constructions (*Key highlights:* followed by bold-label bullets).
- `gen.emoji-decoration` — decorative emoji in running prose or as list bullets.

**Chatbot residue**

- `gen.model-disclaimers` — *as an AI language model, as of my last knowledge update, I cannot directly…, I hope this helps, certainly!, here is a…* (severity: major; near-certain provenance tells).
- `gen.placeholder-text` — phrasal templates and unfilled slots: *[Your Name], [insert…], [City], as of [date].* (severity: major).
- `gen.sycophancy` — glazing residue: *Great question!, That's an excellent point, Absolutely!, You raise an important consideration* (severity: major).
- `gen.letter-structure` — direct-address scaffolding: *Let's explore…, Now that we've covered…, join me as we…*

### 6.2 Fiction pack (`fiction.json`) — categories and representative rules

**Narration & emotion**

- `fic.body-parts-acting` — autonomous body parts (see §5 example). Empirically supported: StoryScope finds AI conveys emotion through physical sensation in 81% of stories vs. 38% for humans.
- `fic.emotion-narration` — stock told-emotion *phrasings*: *she felt a wave/surge/pang/flicker of…; a mixture of X and Y washed over…* Note for the rule doc: StoryScope finds humans plainly name feelings *more* than AI (29% vs. 8%) — the tell is the formulaic wave/surge phrasing, not naming an emotion per se. "Show don't tell" zealotry is itself an AI trait.
- `fic.lesson-stated` — the narrator announcing the theme: *she had learned that…; in that moment, she understood…; it wasn't about X after all — it was about Y.* StoryScope: AI states the lesson 77% vs. 52% for humans.
- `fic.breath-cliches` — *the breath she didn't know she was holding; let out a breath; released a breath.*
- `fic.something-shifted` — vague portent: *something shifted; something in the air changed; a beat passed.*
- `fic.knew-with-certainty` — *she knew, with sudden clarity, that…; in that moment, everything changed.*

**Prose rhythm & style**

- `fic.paragraph-punch` (structural) — every scene beat landing on a dramatic one-liner. *It was going to be a long night.*
- `fic.fragment-cascade` — stacked dramatic fragments: *One word. One chance. Everything.*
- `fic.metaphor-stacking` — ≥2 similes/metaphors within a sentence or adjacent sentences (heuristic: *like/as if* density).
- `fic.participial-tail` — habitual "-ing" trailing clauses: *she said, closing the door, wondering if…*
- `fic.echo-name` (structural: `name-echo`) — character-name repetition where pronouns would serve (§4.1).

**Dialogue**

- `fic.dialogue-adverbs` — said-bookisms + adverb tags above threshold (*she murmured softly*).
- `fic.dialogue-beats-stock` — repeated stock beats: *nodded, smiled, raised an eyebrow, tilted her head, ran a hand through his hair.*

**Description**

- `fic.purple-lexicon` — *orbs (eyes), raven locks, porcelain skin, impossibly + adjective, a symphony of, danced across, ghosted over.*
- `fic.air-thick-with` — *the air was thick with…; silence hung heavy; tension crackled.*
- `fic.scent-density` — smell-imagery overuse: *the scent/smell/aroma of… hung/filled/wafted* (StoryScope: olfactory imagery in 82% of AI stories vs. 57% human; density-gated, since scent detail is good craft in moderation).

Each pack ships with every rule's full `doc` block. Estimated launch size: ~35 rules general, ~22 fiction. The catalog is data, so growth is cheap.

### 6.3 Discourse-level fiction signals (LLM review checklist, not rules)

StoryScope's strongest findings are *narrative-construction* patterns invisible to span-level matching: over-explained themes and moralizing endings; tidy single-track plots (79% of AI stories have no subplots vs. 57% human) with protagonist-driven resolutions; strictly linear chronology (humans use flashbacks/nonlinearity to delay revelations); morally unambiguous protagonists; vague allusions instead of named real-world works/places; no fourth-wall breaks or reader address; dialogue used for philosophical debate.

These become a **chapter-level review checklist** consumed by the LLM batch-review feature (§9.5), not deterministic rules. Stored in the same pack files under a `discourse` section so they remain user-editable data.

---

## 7. Scoring — "Slop Density Index"

**Not an AI detector.** The UI copy must say what it is: an estimate of how strongly the text exhibits patterns that *readers and AI-detection tools associate with* machine writing. Human writing can score high; edited AI text can score low. That is the point of the tool.

### Model

```
raw(rule)   = count(rule) / (words / 1000)                  # density
norm(rule)  = clamp(raw / rule.saturationDensity, 0, 1)     # 0..1 per rule
SDI         = 100 × Σ( norm(rule) × weight(severity) ) / Σ weights   # over enabled rules
```

- `saturationDensity` per rule = the density at which the rule is "maxed out" (defaults shipped, calibratable).
- Severity weights: Info 0.5, Minor 1.0, Major 2.0 (chatbot-residue rules like `gen.model-disclaimers` effectively pin the score high, correctly).
- Displayed as: overall 0–100 gauge + top-5 contributing rules with per-rule density bars ("Em-dashes: 6.2/1000 words — 4× typical"). The breakdown is more useful than the headline number and should be visually primary.
- Score reflects *enabled rules only*; disabling a pack recomputes.

**Grounding and scope caveat.** The lexicon-heavy weighting has precedent — EQ-Bench's composite slop score weights word-frequency signals at 60% and trigram overrepresentation at 15%. But Shaib et al. (*Measuring AI "Slop" in Text*) show that human slop judgments correlate most strongly with **Density, Relevance, and Tone** — dimensions of their taxonomy (Information Utility / Information Quality / Style Quality) that span-level pattern matching cannot capture. The SDI measures the *Style Quality* slice well and the rest not at all; the UI copy should say so, and the LLM chapter review (§9.5) is the designed complement for the unmeasured dimensions.

---

## 8. User interface

### 8.1 Layout

```
┌──────────────────────────────────────────────────────────────┐
│ Toolbar: Open | Save | Re-analyze | Auto ▢ | Pack/Rule filter│
├─────────────────────────────────────┬────────────────────────┤
│                                     │  INSPECTOR (right)     │
│   EDITOR (AvaloniaEdit)             │  ┌──────────────────┐  │
│                                     │  │ Rule · Findings  │  │
│   Editable text with inline         │  │ ── AI ────────── │  │
│   highlights. Click a highlight     │  │ AI: Sentence     │  │
│   → inspector shows that rule.      │  │ AI: Sweep        │  │
│                                     │  │ AI: Chapter      │  │
│                                     │  │ ───────────────  │  │
│                                     │  │ Settings         │  │
│                                     │  └──────────────────┘  │
├─────────────────────────────────────┴────────────────────────┤
│ Status bar: 8,214 words · 31 findings · SDI 42 · [breakdown] │
└──────────────────────────────────────────────────────────────┘
```

Two panels, per prior discussion — a single editable surface with inline decorations replaces the earlier read-only/editable split. The inspector is collapsible; the editor is the star.

### 8.2 Editor behavior

- Highlights: colored underline/background tint per category (severity modulates opacity). Rendered via a custom AvaloniaEdit background renderer over `TextAnchor`-tracked ranges.
- Click (or caret-enter) a highlighted range → inspector's **Rule** tab shows that rule's `doc` (summary, why, when it's fine, fixes, before/after example) plus this instance's matched text.
- Hover tooltip: rule name + one-line summary.
- Next/previous finding navigation (keyboard: F3 / Shift-F3 or similar).
- Highlights persist and track through edits; a "stale analysis" indicator appears once the text has changed materially since last run, prompting (or auto-triggering) re-analysis.
- Dismiss-per-instance: mark a specific finding "intentional" — hides it and excludes it from the score for this document (persisted in a sidecar file, §10).

### 8.3 Inspector tabs

- **Rule** — static documentation for the selected finding (works fully offline).
- **AI Analysis** — on-demand LLM verdict for the selected finding (§9). Shows provider/model used; results are cached per finding until the surrounding text changes.
- **Findings** — sortable list of all findings (by position, rule, severity); click to jump. *Group-by-rule view: **not built** — see §15 "Still open" item 2.*
- **Settings** — rule filtering (checkbox tree: pack → category → rule), LLM provider config, theme (System / Light / Dark, applied without a restart). *Per-rule threshold overrides: **not built** — §15 item 6.*

### 8.5 Local vs. LLM boundary must be legible

The tool works completely offline; the LLM features are optional. A user must never
have to discover which is which by pressing a button and getting an error. Ranked by
what carries the meaning most reliably:

1. **Names.** LLM-backed tabs say so in their label. "Batch" and "Chapter" do not
   announce that they reach the network; "AI Analysis" does. Names survive screen
   readers, menus and documentation — icons and colour do not. In the inspector the AI
   tabs share a visible "AI" row label and read "Sentence", "Sweep" and "Chapter"; each
   tab's accessible name keeps the "AI:" prefix.
2. **Availability.** With no provider configured, LLM tabs are visibly unavailable
   and their empty state points at Settings. This teaches the boundary through use
   rather than through a legend, and removes the dead end every first-run user hits.
3. **Grouping and a glyph**, as reinforcement only.

Colour must never be the sole carrier of any distinction (see §8.6).

### 8.6 First-run, honesty, and accessibility

- **Sample document.** An "Open example" command loads a short bundled document so
  highlights, the inspector and the score are visible within seconds of first launch,
  with no manuscript required. Strangers arriving from a repo README get one chance.
- **The SDI carries its caveat in the UI.** An info affordance beside the score states
  what it measures — the Style Quality slice of the Shaib taxonomy — and explicitly that
  it is not an AI-detection probability (§7). A caveat that lives only in `docs/` is a
  caveat the user never sees.
- **Highlights encode category by more than colour.** Underline style varies alongside
  hue so the distinction survives colour blindness and greyscale.
- **Empty states explain rather than blank.** A clean chapter, an un-run report and an
  unconfigured provider each say what they mean and what to do next.
- **Read-only import warns about dismissal loss.** `.docx` import leaves `FilePath`
  null, so dismissals cannot reach a sidecar (§10). The UI says so while such a
  document is open, rather than silently discarding the user's work on close.

### 8.4 Rule filtering

- Tri-level enablement (pack / category / rule) with instant re-highlight (cheap: filtering findings, not re-running analysis, unless thresholds changed).
- Named filter presets (e.g., "Dialogue pass", "Rhythm pass") — supports the intended workflow of sweeping a chapter one concern at a time.

---

## 9. LLM integration

### 9.1 Role of the LLM

Strictly on-demand, per-finding (or per user-selected span):

1. **Judge**: "Is this instance actually a problem in context, or a false positive?" — with reasoning.
2. **Suggest**: 2–3 rewrites of the flagged sentence in the surrounding voice, presented as options the user can copy or apply (applying = a normal editor edit, undoable).

Optional batch mode (Phase 3): "review all findings of rule X in this chapter" producing a triaged list. Still user-initiated, still no bulk auto-edit.

### 9.5 Chapter-level discourse review (Phase 4)

A separate, user-initiated LLM pass over a whole chapter evaluating what deterministic rules cannot: the §6.3 discourse checklist (theme over-explanation, plot tidiness, chronology, moral ambiguity, allusion specificity, reader address) plus the Shaib-taxonomy dimensions (density, relevance, tone). Output: a structured report card with cited passages — no score contribution, no highlights, purely advisory. This is the feature that most needs a capable model; the UI should recommend a frontier provider for it while allowing any.

### 9.2 Provider abstraction

```csharp
interface ILlmProvider
{
    string Name { get; }
    Task<LlmResult> CompleteAsync(LlmRequest req, CancellationToken ct);
}
```

Implementations:

| Provider | Transport | Notes |
|---|---|---|
| OpenAI-compatible | HTTP `/v1/chat/completions` | One implementation covers Anthropic (compat endpoint), OpenRouter, Ollama (`localhost:11434/v1`), LM Studio (`localhost:1234/v1`), and any custom URL. Config: base URL, API key (optional — local servers need none), model name. |
| Claude Code CLI | Spawn `claude -p <prompt> --output-format json` | Uses the user's Claude Pro/Max plan; no per-token cost. Detects CLI presence/auth at startup; degrades gracefully with guidance if absent. Slower per call; subject to plan limits; treat as best-effort. |

Settings UI presents presets (Anthropic / OpenRouter / Ollama / LM Studio / Claude Code / Custom) that prefill URL and model hints. API keys stored via OS keychain where available (fallback: settings file with a warning).

### 9.3 Prompt design

The app sends: rule `doc` block + matched span + configurable context window (default: containing paragraph ± 1) + genre hint. Response requested as JSON (`verdict`, `reasoning`, `rewrites[]`). This constrained framing is what makes mid-size local models (8–14B) viable; the deterministic engine has already done the finding.

### 9.4 Privacy

- No text leaves the machine except the context window sent for an explicit AI Analysis request, to the endpoint the user configured.
- A visible indicator shows whether the configured provider is local or remote. **LOCAL means loopback and nothing else** — `127.0.0.0/8`, `::1`, `localhost`. The badge's claim is that the text does not leave the machine, and that claim is false the moment the request reaches a network interface, so a `*.local` mDNS name or a LAN address is REMOTE. Locality also decides whether the whole-chapter send (§9.5) asks for confirmation, so a too-generous definition waives the confirmation as well as mislabelling the endpoint.
- **Text is only ever sent for the document that is currently open.** Every provider call carries a token identifying the buffer it was prepared against, and a token issued before the buffer was replaced is refused. Without this, a feature that stashed the document text it was pointed at could transmit a manuscript the writer had since closed — which had happened in three separate features by the time it was fixed centrally.
- Zero telemetry.

---

## 10. Document handling

- **Input**: open `.txt` / `.md`; paste into a new document. Encoding is detected from the byte-order mark (UTF-8 with or without BOM, UTF-16 LE/BE, UTF-32 LE/BE) and UTF-8 assumed when there is none.
- **Output**: save in place, in the same format **and the same encoding it was opened in**. Silently converting a UTF-16 manuscript to UTF-8 changes a file the writer did not ask to have changed, and the tools downstream — a collaborator's editor, a diff, a submission system — are the ones that find out. Markdown is treated as plain text for analysis in v1 (a later pass can skip code fences/front-matter).
- **Unsaved work is guarded.** Closing the window, opening another document, importing a `.docx` and loading the example all replace the buffer, and each asks first when it holds prose that is not on disk, offering Save / Discard / Cancel. A save that fails leaves the buffer alone and says why; the document only becomes a file once the write has succeeded.
- **Stretch (Phase 4)**: `.docx` text extraction for import (read-only — edits save as .txt/.md beside the original) — avoids round-trip fidelity problems while still accepting the format most manuscripts live in.
- **Sidecar**: `<filename>.deslop.json` beside the document stores dismissed findings and per-document rule overrides. App functions fine if it's deleted.

---

## 11. Settings & persistence

Per-OS app-data directory:

- `settings.json` — provider config, enabled rules, filter presets, editor prefs, auto-analyze toggle, legend state, theme, recent files, window layout. Written atomically (temp file then rename) and serialised behind a lock, because saves are triggered by property changes and several are routinely in flight at once. *Per-rule threshold overrides are **not** stored, because they are not implemented — §15 item 6.*
- *`rules/` — user rule packs / overrides: **not built**. See §15 item 8.*
- Recent-files list (ten entries, erasable) and window layout — size, position, maximised state, inspector splitter. A restored position is validated against the screens currently attached before it is used.

---

## 12. Phased roadmap

**Phase 0 — Tech-stack proof of concept.** ✅ *Passed 2026-07-30 (Avalonia 12.1.1 / AvaloniaEdit 12.0.0 / .NET 10).* A throwaway-quality spike proving the riskiest assumptions before real investment. Scope: minimal Avalonia 12 app on .NET 10 with an AvaloniaEdit control that (a) renders colored background/underline decorations over hard-coded ranges, (b) keeps those ranges tracking correctly through edits via `TextAnchor`s, (c) handles click/hover on a decorated range to drive a side panel, and (d) loads/behaves identically on macOS and Windows (Linux if convenient). Exit: all four demonstrated, or a documented decision to change editor component/stack. Nothing else proceeds until this passes.

**Phase 1 — Core engine (no UI).** `Deslopify.Core` + General pack + tests against fixture corpus. Exit: `Analyze()` returns correct findings + SDI for fixtures; 15k words < 250 ms.

**Phase 2 — MVP app.** Avalonia shell, editor with highlights, Rule tab, Findings list, filtering, open/save, scoring in status bar. Author Fiction pack v1 (data + the `paragraph-punch` analyzer) — it's the primary use case and must be in the first usable build. *Fully useful with zero LLM config.* Exit: full chapter pass workflow works end-to-end on a fiction chapter.

**Phase 3 — LLM layer.** Provider abstraction, OpenAI-compatible + Claude Code CLI providers, AI Analysis tab, rewrite suggestions, per-finding caching.

**Phase 4 — Fiction depth & polish.** Fiction pack tuning against real manuscripts, dismiss/sidecar, filter presets, batch review, chapter-level discourse review (§9.5), .docx import, packaging/installers, threshold calibration (Project Gutenberg baseline). *Threshold calibration and the §15 windowed-gating question: done 2026-07-31 — see `docs/calibration.md`.*

Phase 0 ships a go/no-go decision; every phase after ships something usable. The LLM is deliberately late because the deterministic core is the product's spine.

### 12.1 Version, and what 1.0 requires

The version lives in exactly one place — `<Version>` in `Directory.Build.props`. The assembly carries it, the About box reads it back out of the assembly, and `scripts/make-app-bundle.sh` asks MSBuild for it to fill `CFBundleShortVersionString` and `CFBundleVersion`. Nothing else may state a version.

**0.9.0** — the deterministic engine, the app, and the LLM layer are built and calibrated against three corpora (`docs/calibration.md`). The test count lives on the CI badge and nowhere in prose: it was stated in four documents, drifted within a release, and was then quoted back as evidence of coverage it did not have.

It was previously described here as "feature complete against this spec". **That was wrong**, and correcting it matters because it was the whole rationale for the number. Six things this spec named were not built, and a review on 2026-08-07 also found four P1 defects in paths no test exercised, including unsaved prose being discarded without a prompt. "Feature complete" was a claim made by reading the roadmap rather than the product.

Three of the six have since been built — theme selection, recent files, window-layout persistence. **Three remain: per-rule threshold overrides, user rule packs, and the group-by-rule Findings view** (§15 items 6, 8 and 10). The count in this paragraph is maintained by hand and will therefore drift; §15 is the list to trust.

What 0.9.0 honestly is: the core workflow works end to end and has been measured. What it is not is complete against this document, or validated by use.

1.0 is not a date or a feature list. It is the point where these things are true, and each is a claim about use rather than about code:

1. **No rule ships marked provisional.** 13 do today. A provisional threshold means the corpus could not settle it — `fic.body-parts-acting`, `fic.emotion-narration` and `fic.dialogue-beats-stock` are pinned there because romance and thriller are absent from any CC corpus. Promotion needs evidence the corpus cannot supply, so this criterion is really "we found the missing register", not "we re-ran the harness".
2. **§9.5 chapter review is verified in practice, not only plumbing-tested.** Its tests cover prompt assembly, parsing and cancellation; no test asserts an observation is *worth reading*, and none can. Verification means running it on real chapters, on both a local and a frontier model, and judging the output by hand.
3. **Real writers have run it on real manuscripts without the rules nagging them.** The failure this guards against is false-positive fatigue (§14): a tool that flags accepted prose gets its highlights switched off and then gets closed. `fic.dialogue-beats-stock` sitting ~0.1 above known-good prose is the live example — a first fire on prose the author considers fine is evidence the gate is tight, not evidence the rule works.
4. **The spec and the app agree.** Either §15 items 6–10 are built, or this document stops describing them as features. Both are acceptable answers; shipping 1.0 while the spec overstates the product is not, because the spec is what the roadmap and the version number are read against.

---

## 13. Testing strategy

- **Every feature needs at least one lifecycle test and one failure-path test.** Lifecycle: what happens when the document is closed, replaced, or switched underneath the feature. Failure path: what happens when the disk, the network or the provider says no. This rule exists because three separate releases shipped P1 defects with a fully green suite — the suite tested each step on the assumption that the previous one had gone well, and never the transitions or the failures. See CLAUDE.md for the three episodes.
- **Fixture corpus**: paired samples per rule — text that must match, near-misses that must not. Plus whole-document fixtures: a raw LLM-generated chapter (should score high), a published-fiction excerpt in the public domain (should score low), and a hand-degraded hybrid.
- Regex rules get a match-timeout and a fuzz test (random text must never throw or hang).
- Scoring snapshot tests: fixture → expected SDI ± tolerance, so rule additions consciously acknowledge score drift.
- UI smoke tests via Avalonia.Headless for the highlight-click-inspect loop.

---

## 14. Risks & mitigations

| Risk | Mitigation |
|---|---|
| AvaloniaEdit decoration/anchor plumbing is the least-trodden path in the stack | Phase 0 proof of concept (§12) proves it before any other investment |
| Avalonia 12.x is recent; AvaloniaEdit compatibility with it must be confirmed | Verify the AvaloniaEdit release/branch targeting Avalonia 12 during Phase 0; fall back to latest compatible pairing if needed |
| False-positive fatigue turns users off | Density thresholds, `whenItsFine` docs, per-instance dismiss, severity-graded visuals |
| Rule packs go stale as models change | Packs are data; source list re-verified against the Wikipedia essay and community catalogs periodically |
| Claude Code CLI interface changes | Treated as optional provider; feature-detect version at startup |
| Score misread as "AI detector" | Naming (SDI), explicit UI copy, breakdown-first presentation |

## 15. Resolved decisions & open questions

**Resolved (2026-07-30):**

1. Threshold calibration: sample from Project Gutenberg for baseline fiction densities (Phase 4). ✅ *Executed 2026-07-31 — see resolved item 6.*
2. Structural analyzers: fixed C# set + regex/lexicon rules; no scripting DSL unless proven insufficient.
3. Genre profiles: future enhancement, out of scope for v1; per-rule threshold overrides cover the need manually.
4. Tech-stack risk: addressed via Phase 0 proof of concept (§12).

**Resolved (2026-07-31, Phase 4 calibration — full evidence in `docs/calibration.md`):**

5. **Windowed vs. whole-document density gating: whole-document wins. Keep current behavior.** Measured over 1,021 human 5,000-word documents against 295 LLM stories, with the false-positive rate pinned at ≤10% on human prose so the two schemes are comparable (max-window density is arithmetically ≥ whole-document density, so raw firing rates would favour windowing trivially). Max-window gating scored **10.5%** mean true positives against whole-document's **12.9%** — worse by 2.4 points, and worse by 3.5 points when re-run against the pre-calibration rule set, so the result is not an artifact of the thresholds.

   The Phase 1 intuition was backwards. Windowing helps only when the positive class is bursty and the negative class is not; here it is the reverse — **LLM slop is spread evenly through a document, while human prose is bursty.** Austen's dashiest 700-word stretches are the argument *against* windowing: taking a maximum rewards that burstiness, forcing the threshold up to hold the false-positive rate, after which uniformly dense AI documents no longer clear it. `gen.repeated-opener` shows it cleanly — holding the false-positive rate costs a threshold rise of 0.22 → 1.00 per 1,000 words, and AI true positives fall 42.0% → 19.0%. A 2,000-word window also quantizes density into multiples of 0.5/1000, discarding resolution for the many rules that fire once or twice a chapter.

6. **Threshold calibration executed** (closes item 1 above). Baselines derived from Project Gutenberg as planned, with an LLM-fiction corpus added for saturation. 45 of 51 rules changed; mean human false-positive rate fell from 6.3% to 2.1% and worst-case from 83.3% to 12.6%. Re-running the policy against the calibrated packs now recommends zero further changes. Method and per-rule evidence: `docs/calibration.md`.

**Still open:**

1. Multi-chapter/project view (manuscript-wide density trends)? Attractive, deferred past Phase 4.
2. **Group-by-rule Findings view (§8.3) is unbuilt.** The Findings tab is a flat list in document order. §8.3 also asks for a group-by-rule view that "doubles as the density report", and that is still missing: the per-row category swatch added in the §8.6 usability pass makes the flat list legible but is not the same feature — grouping would collapse repeated rules and show per-rule counts in place, which is what makes it readable as a density report. Deferred, not dropped.
3. **Commercial-genre thresholds.** *Largely addressed 2026-07-31 by the modern tier — 5 of the 18 provisional rules were promoted, and `gen.em-dash-density` moved from the Victorian 13.3 to a modern 9.0 (see `docs/calibration.md` §11–§23).* **13 rules remain provisional.** Three are pinned there — `fic.body-parts-acting`, `fic.emotion-narration`, `fic.dialogue-beats-stock` — because romance, thriller and mystery are absent from any Creative Commons corpus and are the densest legitimate users of exactly those beats. Five more are never exercised by the available modern corpus, and four are flagged author-sensitive — their gate rests on one writer. `gen.em-dash-density` stays provisional on author-sensitivity grounds: the pooled modern p90 is 8.67 but the author-weighted figure is 5.00, so the gate rests on one or two heavy dash users. Needs commercial genre fiction, which only the author's own manuscripts or per-user calibration can supply.
4. **Two structural metrics are inverted.** `gen.sentence-uniformity` (burstiness) and `fic.echo-name` fire *more* on human fiction than on LLM fiction at every threshold tested. They measure real craft issues but are not AI signals on this corpus; whether they discriminate against modern human prose is unknown.
5. **17 rules remain unvalidated** — they fire on 0% of both corpora, so their gates are fallback values rather than measurements. Validating the expository/encyclopedic ones needs a corpus of AI *non-fiction*.

**Named in this spec but not implemented** (recorded 2026-08-07, after a review found the
spec describing several features the app does not have — see §12.1 on what that did to the
0.9.0 claim):

6. **Per-rule threshold overrides (§8.3, §11).** Settings offers enablement only. §15 item 3
   above leans on overrides as the manual answer to genre profiles, which means genre
   profiles currently have *no* answer, manual or otherwise — the honest statement is that a
   writer whose genre legitimately exceeds a gate can only switch the rule off. This is the
   most load-bearing of the unbuilt items and the one item 3's reasoning depends on.
7. ~~**Theme selection (§8.3).**~~ **Built 2026-08-07.** System / Light / Dark in Settings,
   persisted, applied live. `CategoryPalette` carries a separate hue table per variant and
   resolves the variant on every call, because the highlight brushes are cached into the
   render layer and would otherwise keep painting light-theme hues on a dark page after a
   switch; the swatch/editor agreement test now runs against both variants.
8. **User rule packs / overrides in a `rules/` directory (§11).** Rules are data and the
   loader takes packs, so this is a small piece of work — but nothing today reads a pack from
   outside the embedded resources, so the claim that a user can add rules without recompiling
   is true of the *architecture* and not of the *product*.
9. ~~**Recent-files list and window-layout persistence (§11).**~~ **Built 2026-08-07.** Ten
   most-recent paths in a toolbar menu, with a **Clear recent files** action — the list is a
   record of what the writer has been working on, and a tool that promises the prose stays on
   the machine should not keep an unerasable index of it. Entries open through the *guarded*
   path, so choosing one asks about unsaved work exactly as the Open button does. Window size,
   position, maximised state and the inspector splitter persist, with the saved position
   validated against the screens currently attached (`WindowPlacement`): restoring it blindly
   is how an undocked laptop opens its window on a monitor that is not there, which from the
   user's side is indistinguishable from the app failing to launch.
10. **Group-by-rule Findings view** — the same item as 2 above, listed there.

   Three remain unbuilt: 6, 8 and 10.

---

## 16. References

Primary sources are listed with links and licences in `reference/README.md`. The documents
themselves are not committed — they belong to their authors, and several licences permit
reading but not redistribution.

- Wikipedia: *Signs of AI writing* — https://en.wikipedia.org/wiki/Wikipedia:Signs_of_AI_writing (CC BY-SA 4.0)
- *AI Writing Tropes to Avoid* — https://tropes.fyi
- NousResearch autonovel anti-slop reference — https://github.com/NousResearch/autonovel/blob/master/ANTI-SLOP.md
- Shaib et al., *Measuring AI "Slop" in Text* — https://arxiv.org/abs/2509.19163
- Russell et al., *StoryScope: Investigating idiosyncrasies in AI fiction* — https://arxiv.org/abs/2604.03136

Secondary (cited by the above; consult during calibration): slop-forensics and antislop-sampler (github.com/sam-paech), EQ-Bench Slop Score (eqbench.com/slop-score.html), Pangram technical report (arxiv.org/abs/2402.14873). Plus AvaloniaEdit rendering/anchor docs — decoration spike prerequisite.
