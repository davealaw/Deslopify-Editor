# Calibration corpus

Two classes of real prose, used to replace the guessed density thresholds in
`src/rulepacks/` with measured ones (SPEC §4.3, §15). **No prose is ever generated for
this corpus** — a threshold calibrated against synthetic text would only measure the
generator.

| Class | Source | Size | Role |
|---|---|---|---|
| Human, historical | Project Gutenberg, 42 works, 28 authors, 1818–1922 | 5.1M words | Register-neutral baseline; the era comparison |
| Human, modern | CC-licensed, professionally edited, pre-2022 (17 works, 7 authors) | 779k words after capping | Where gates must stay quiet |
| AI | StoryScope `stories_test`, 5 models | 1.25M words, 295 stories | Where saturation should max out |

The two human tiers are kept **separate, not merged**. The era split is itself a finding: a
rule whose density is the same in 1880 and 2010 is register-neutral, one that moves is not,
and only the modern tier can set a gate for the second kind.

## Running

```bash
python3 tools/corpus/fetch_corpus.py --all
```

Idempotent — cached files are never refetched. Then:

```bash
dotnet run --project tools/Deslopify.Calibration -c Release
```

To confirm a cached corpus still matches what the committed report was computed from:

```bash
python3 tools/corpus/fetch_corpus.py --verify
```

## What is and isn't committed

Committed: `gutenberg_manifest.json` (the work list) and `corpus-lock.json` (word counts
and SHA-256 per file). Together they make a run reproducible and tamper-evident.

Not committed: `tools/corpus-cache/` — gitignored. ~5M words of book text and a 111 MB
parquet do not belong in the repo.

## Two deliberate choices

**Austen is excluded.** `tests/fixtures/documents/persuasion-excerpt.txt` and
`public-domain-excerpt.txt` are the fixtures that validate these thresholds. Calibrating
on the texts used to prove the thresholds work would be circular, so Austen is excluded at
author level and stays genuinely held out.

**Only StoryScope's AI columns are read.** That dataset excludes its human source stories
(Books3 copyright) and publishes the AI-generated text plus metadata. The human baseline
therefore comes from Gutenberg, which is public domain. The script touches `story_*`
columns and nothing else.

## Modern tier: three rules it enforces

1. **Licenses are verified at fetch time**, from the source page and then the work's own
   front matter, and the string actually found is recorded in `corpus-lock.json`. A work
   with no CC license is skipped and reported — never fetched on the strength of a note in
   `docs/corpus-sources.md`, which was compiled on 2026-07-31 and can go stale.
2. **No substitution.** A work that cannot be fetched is reported by name for manual
   download. Quietly swapping in a different Doctorow novel would defeat a vetted list.
3. **No PDF.** PDF extraction normalises dashes and quotes, drops ligatures and soft
   hyphens, and bleeds running heads into the prose — exactly the artifacts that would
   corrupt `gen.em-dash-density`. A punctuation threshold derived from extracted PDF
   measures the extractor. Allowed: `.txt`, `.html`, `.docx`, `.epub`, `.rtf`.

Per-author contribution is capped at 15% of the sub-corpus, solved to a fixed point, with
chunks sampled at random across all of an author's works using a fixed seed. Every gate is
additionally computed author-weighted (each author counted once) as a cross-check.

## The limitation the corpus still cannot fix

**Romance, thriller and mystery are absent, and no CC corpus will supply them.** CC adoption
in fiction came from tech-literate SF/fantasy authors, so the modern tier is SF-heavy with a
literary short-fiction wing and no commercial genre fiction at all. Those genres are the
densest legitimate users of `fic.body-parts-acting`, `fic.emotion-narration` and
`fic.dialogue-beats-stock`, which is why those three stay provisional regardless of how
clean their numbers look.

StoryScope cannot stand in: it is modern but *AI-authored*, and a gate has to sit above
normal **human** usage.
