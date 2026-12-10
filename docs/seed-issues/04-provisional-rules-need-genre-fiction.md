<!--
  SEED ISSUE — paste the body below into a new GitHub issue.
  Title:  13 rules ship with provisional thresholds — commercial genre fiction is the missing evidence
  Labels: calibration, help wanted, 1.0-blocker
-->

Thirteen of the 51 rules carry thresholds the calibration corpus could not settle. **No rule
shipping as provisional is the first of the three conditions for 1.0** (SPEC §12.1), and it
is the one that cannot be closed by writing code — it needs evidence that does not currently
exist in any corpus available.

## The 13

| Rule | Why it is provisional |
|---|---|
| `fic.body-parts-acting` | **Pinned** — romance/thriller absent from every CC corpus |
| `fic.emotion-narration` | **Pinned** — same |
| `fic.dialogue-beats-stock` | **Pinned** — same. Modern data already showed the Victorian gate was twice too tight (0.67 → 1.33) |
| `gen.em-dash-density` | Author-sensitive: pooled p90 8.67 vs author-weighted 5.00 |
| `fic.paragraph-punch` | Author-sensitive; not exercised after its parameters were re-swept |
| `fic.participial-tail` | Author-sensitive; demoted from calibrated when a corpus extraction bug was fixed |
| `fic.dialogue-adverbs` | Promotion flips on the presence of one pre-copyedit draft |
| `fic.breath-cliches` | Not exercised: 0 of 260 modern chunks |
| `fic.something-shifted` | Not exercised: 0 of 260 |
| `fic.knew-with-certainty` | Not exercised: 0 of 260 |
| `fic.lesson-stated` | Barely exercised: 1 of 260 |
| `fic.air-thick-with` | Barely exercised: 4 of 260 |
| `fic.purple-lexicon` | 10 of 260, p90 still 0 |

## The problem in one sentence

Creative Commons fiction is overwhelmingly literary, speculative and translated. **Romance,
thriller and mystery are absent** — and those genres are the densest *legitimate* users of
exactly the beats these rules detect. A gate measured without them is measured against
writers who were never going to trip it.

The three pinned rules stay pinned however clean the numbers look. That is a deliberate
refusal to promote on evidence that does not cover the population the rule affects, and it
should not be relaxed because a re-run happens to produce a tidy result.

## What "not exercised" means, since it is easy to misread

A rule that fires on **0 of 260** modern corpus chunks has not been validated by that
corpus — it has been ignored by it. Its gate came from the rare-rule fallback, not from a
measurement. Silence is not support.

This distinction was learned the hard way: an earlier pass promoted `fic.breath-cliches`,
`fic.something-shifted` and `fic.knew-with-certainty` on the strength of zero firing chunks,
and the "exercised" condition (p90 > 0) was added to the promotion policy afterwards.
See `docs/calibration.md` §14.

## What would actually close this

Any of these, roughly in order of how much they would help:

1. **A licensable corpus of commercial genre fiction** — romance, thriller, mystery, at
   minimum 3 authors and 300k words per genre to clear the existing promotion floor. This is
   a rights problem, not a technical one. Leads welcome.
2. **Writers running the tool on their own genre manuscripts and reporting what fires.**
   This does not need a corpus, a licence or a lawyer, and it is the route that is open
   today. See below.
3. **[Per-user calibration](03-per-user-calibration.md)** — let each writer's own finished
   work set their gates. Solves the problem for the individual without ever resolving the
   shipped default, so it complements this rather than replacing it.

## How to help right now — no code needed

**If a rule above fires on prose you are happy with, that is the evidence this needs.**
Open a [rule suggestion](../../.github/ISSUE_TEMPLATE/rule-suggestion.md) with:

- the passage, verbatim
- the rule id
- the document's word count (density is per 1,000 words; the same passage in a 500-word
  scene and a 5,000-word chapter are different reports)
- the genre

Romance, thriller and mystery reports carry the most weight, because they are the exact gap.

**One caution when reading the reports.** `fic.dialogue-beats-stock` currently sits about 0.1
above known-good human prose. A first fire on prose the author considers fine means the gate
is marginally **tight** — it is not evidence that the rule is working. Two held-out chapters
already landed at 1.5 and 2.9 against a shipped gate of 3.0, which is close.

## Related

- SPEC §12.1 (1.0 criteria), §15 still-open item 3
- `docs/calibration.md` §11–§14 (the modern tier), §19–§22 (Warbreaker, and the rule that one
  pre-copyedit draft may never be the sole basis for a promotion), §24 (why the pooled gate
  stayed)
- `docs/corpus-sources.md` — what is in the corpus and under what licence
