<!--
  SEED ISSUE — paste the body below into a new GitHub issue.
  Title:  Per-user calibration: measure thresholds against the writer's own manuscripts
  Labels: enhancement, calibration, privacy
-->

Thresholds are currently measured against a shared corpus and shipped as one number per
rule for everybody. That is the right default and it cannot be the whole answer, because
the gate that suppresses a tic in one writer's prose nags in another's.

The evidence for that is already in hand. `gen.em-dash-density` has a pooled modern p90 of
**8.67** and an author-weighted figure of **5.00** — a 42% gap that exists purely because one
or two writers in the corpus use a lot of dashes. Whichever number ships is wrong for
somebody. Twelve other rules are provisional for related reasons (see
[README](../../README.md#the-13-provisional-rules)).

A writer's own body of work is the only corpus that resolves this for them.

## The idea

Point the app at a folder of the writer's finished, edited, published-or-good-enough prose.
Measure their personal density for each rule. Offer per-rule gates derived from it, held
separately from the shipped ones.

The harness that does this already exists —
[`tools/Deslopify.Calibration`](../../tools/Deslopify.Calibration) — and the per-rule
override mechanism is already the answer SPEC §15 resolved item 3 gives for genre profiles.
This is mostly wiring plus a great deal of care about how it is presented.

## The trap, stated first

**Calibrating on your own prose teaches the tool to stop flagging your existing habits.**
That is the entire feature and it is also the entire risk. A writer whose current draft
leans on stock beats, calibrated against that draft, gets a tool that agrees with them about
everything.

Design constraints that follow:

- **Calibrate on finished, edited work, not on the draft being edited.** The corpus must be
  prose the writer already stands behind. The UI has to make this distinction impossible to
  miss, because the convenient thing to point at is the current project folder.
- **Never move a gate on one manuscript.** The corpus policy already requires ≥3 authors and
  ≥300k words before promoting a rule; a personal corpus of one author needs its own floor
  (a word count, probably several works) below which the app measures but declines to
  recommend.
- **Personal gates are an overlay, never a replacement.** Keep the shipped value visible and
  make reverting one rule, or all of them, a single action. A writer must always be able to
  ask "what would the default say about this?"
- **Show the delta, not just the new number.** "Your em-dash density is 5.6 per 1,000 words;
  the shipped gate is 9.0" is useful even if the writer changes nothing — arguably it is the
  most useful output of the whole feature, and it does not require adopting anything.
- **Provenance tells are never personalised.** `gen.model-disclaimers`,
  `gen.placeholder-text`, `gen.sycophancy`, `gen.curly-artifacts` and
  `gen.inline-header-lists` are ungated by design and must stay that way —
  `ProvenanceRuleGatingTests` enforces it. No personal corpus can make "As an AI language
  model" acceptable.
- **Inverted metrics stay excluded.** `gen.sentence-uniformity` and `fic.echo-name` fire
  *more* on human fiction than AI fiction; personalising them measures nothing useful.

## Privacy

The whole calibration runs locally — it is the deterministic engine over local files, no
model and no network. That should be stated in the UI as plainly as the LOCAL badge is on
the AI provider, because "point this at your entire body of work" is a request that will
make people hesitate, and here the reassuring answer happens to be true.

Where the resulting numbers live needs a decision: `settings.json` alongside
`disabledRuleIds` is the obvious home, but personal thresholds are arguably closer to a
document sidecar in kind. They should also never be included in an exported filter preset,
which is a shareable object.

## Sketch of the work

1. A corpus source that reads a folder of `.txt`/`.md`/`.docx` instead of the fetch scripts,
   reusing `Corpus.Chunk` and the existing measurement code.
2. Run `Recommend.cs`'s policy over it, with a personal-corpus floor and the exclusions above.
3. A review screen: per rule, shipped gate vs your density vs proposed gate, adopt
   individually or in bulk, revert always available.
4. Per-rule overrides applied at `RuleSet` construction, kept out of the packs entirely —
   the packs must keep matching `docs/calibration.md` (see CONTRIBUTING, "Thresholds are
   measured, never hand-written").

## Related

- The three **pinned** rules — `fic.body-parts-acting`, `fic.emotion-narration`,
  `fic.dialogue-beats-stock` — are pinned because romance and thriller are absent from every
  CC corpus. A romance novelist's own shelf is precisely the missing evidence, which makes
  this feature and [the commercial-genre issue](04-provisional-rules-need-genre-fiction.md)
  two routes to the same place.
- SPEC §15 resolved item 3 (genre profiles deferred; per-rule overrides cover the need
  manually) and still-open item 3 (commercial-genre thresholds).
- `docs/calibration.md` §13, §21, §24 — the author-weighting question and why the pooled gate
  won.
