# Primary sources

The rule packs in `src/rulepacks/` derive their patterns and documentation from the five
sources below. The documents themselves are **not committed** — they belong to their
authors, and several carry licences that permit reading but not redistribution. Fetch them
yourself if you want to work on the rule catalogue.

`docs/corpus-sources.md` covers a separate matter: the *calibration corpus* used to measure
thresholds. That corpus is also uncommitted, and is re-fetchable via
`tools/corpus/fetch_corpus.py`.

## The five sources

| Source | What it contributes | Licence |
|---|---|---|
| **Wikipedia: Signs of AI writing**<br>https://en.wikipedia.org/wiki/Wikipedia:Signs_of_AI_writing | Backbone of the General pack — puffery, superficial analysis, negative parallelism, copulative avoidance, chatbot residue, typography tells | CC BY-SA 4.0 |
| **AI Writing Tropes to Avoid**<br>https://tropes.fyi | Rhetorical and tonal tropes with concrete example phrasings; the strongest source for regex patterns (magic adverbs, false suspense, rhetorical self-Q&A, invented concept labels) | See site |
| **ANTI-SLOP.md** (NousResearch/autonovel)<br>https://github.com/NousResearch/autonovel/blob/master/ANTI-SLOP.md | The tiered slop lexicon adopted directly as `gen.ai-vocabulary-tier1`/`tier2`, plus the detection-signal summary behind `sentence-uniformity` and `vocab-diversity` | See repository |
| **Measuring AI "Slop" in Text** — Shaib, Chakrabarty, Garcia-Olano, Wallace (2025)<br>https://arxiv.org/abs/2509.19163 | Expert-derived slop taxonomy (Information Utility / Information Quality / Style Quality). Grounds the SDI's scope caveat in SPEC §7 and the review dimensions in §9.5 | See arXiv listing |
| **StoryScope: Investigating idiosyncrasies in AI fiction** — Russell, Rajendhran, Pham, Iyyer, Wieting (2026)<br>https://arxiv.org/abs/2604.03136 | Discourse-level idiosyncrasies of AI *fiction*. Source for the §6.3 checklist and empirical support for several fiction rules. Its released AI-narrative dataset is also the calibration corpus's positive class | See arXiv listing |

SPEC §6 maps which rules came from which source.

## Attribution

The Wikipedia essay is CC BY-SA 4.0. Rule documentation in the packs is original prose
written from these sources rather than copied text, but several word and phrase lists are
derived closely enough that attribution is owed and given: see `NOTICE`.

## A note on why nothing is committed here

An earlier revision of this repository kept PDFs of all five sources in this directory.
That is convenient and it is also redistribution, which not every licence here permits.
Links and a note cost nothing and stay honest.
