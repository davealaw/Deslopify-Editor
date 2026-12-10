<!--
  SEED ISSUE — paste the body below into a new GitHub issue.
  Title:  Structural analyzers scan the whole document per paragraph — analysis is quadratic in length
  Labels: performance, core
-->

Several paragraph- and sentence-scoped lookups in `Deslopify.Core` find their members by
scanning the document's entire span list from index 0 every time. That makes analysis
**O(n²) in document length**. It is comfortably inside the performance budget for a chapter,
and it is what stops the engine being pointed at a whole manuscript.

## Measured

Best of 3 runs, Release, both packs, on an Apple Silicon laptop:

| Words | All 51 rules | `fic.paragraph-punch` alone | `gen.repeated-opener` alone |
|---:|---:|---:|---:|
| 15,000 | 71 ms | 8 ms | 10 ms |
| 30,000 | 77 ms | 5 ms | 33 ms |
| 60,000 | 204 ms | 20 ms | 126 ms |
| 120,000 | 667 ms | 81 ms | 477 ms |
| 240,000 | 2,390 ms | 304 ms | 2,082 ms |

Every doubling of length roughly **quadruples** the time for those two rules, which is the
signature. Past 30k words they dominate the entire 51-rule run: at 240k words they are 2.4
of the 2.4 seconds.

SPEC §4.2's budget is 15,000 words in under 250 ms and that holds with room to spare. The
budget is **broken at around 70,000 words** — an ordinary novel — and a 120k-word manuscript
takes two thirds of a second per pass.

## Where it is

| Location | What it does |
|---|---|
| [`SegmentedText.SentencesIn`](../../src/Deslopify.Core/Analysis/SegmentedText.cs) | `Sentences.Where(s => s.Start >= paragraph.Start && s.End <= paragraph.End)` — a full scan of every sentence per paragraph, with no early exit |
| `ParagraphPunchAnalyzer.WordCount` | `text.Words.Count(w => …)` — a full scan of **every word in the document**, once per sentence, no early exit. The worst constant of the group |
| `ParagraphPunchAnalyzer.LastSentenceOf` | Restarts at sentence 0 for each paragraph; breaks once past the paragraph end, so it is O(P×S) rather than O(P×S) with a bad constant, but still quadratic |
| `RepeatedOpenerAnalyzer.FirstWordSpan` | Restarts at word 0 for each sentence *and* each paragraph, breaking at the span end. This is the dominant cost in the table above |

Note that `SentencesIn` — the public API — currently has no production caller; both
analyzers grew private copies of the same scan. So the fix has two halves: the helpers that
cost time today, and the public method that will reintroduce the problem the moment a new
analyzer uses the obvious API.

## The fix already exists in the codebase

[`SentenceUniformityAnalyzer`](../../src/Deslopify.Core/Structural/SentenceUniformityAnalyzer.cs)
walks sentences and words together with a single advancing `wordIndex` cursor, never
restarting. All the spans are already sorted and non-overlapping, so a merge walk is
correct and linear. Two options, and the second is probably better:

1. **Merge-walk each call site.** Smallest diff, but it leaves the trap in place — the next
   analyzer written will reach for `SentencesIn` and reintroduce this.
2. **Give `SegmentedText` the index.** Precompute, once per analysis, `SentenceRangeOf(paragraph)`
   and `WordRangeOf(span)` as `(startIndex, count)` pairs via one linear pass, then have
   `SentencesIn`, `WordsIn` and `WordCountIn` be O(1) lookups plus O(k) iteration. Every
   analyzer gets it for free, and the pure-function contract (architecture rule 3) is
   untouched because this is all derived data computed inside `Analyze`. A binary search
   over the sorted span lists is a smaller alternative that gets most of the win.

## Why this matters beyond the number

SPEC §15 "Still open" item 1 is a multi-chapter/project view — manuscript-wide density
trends. That feature is a repeated whole-manuscript analysis, which is exactly the workload
this makes expensive. Fixing this is a precondition for it being pleasant rather than a
progress bar.

It also affects auto re-analyze on a long document today: at 120k words, a pass per keystroke
pause is two thirds of a second of work.

## Suggested acceptance

- `SentencesIn` and any new `WordsIn`/`WordCountIn` are O(k) in the members returned, not
  O(n) in the document.
- Both analyzers produce **byte-identical findings** before and after — this is a pure
  refactor, and the existing fixtures should prove it without modification.
- A scaling test asserting that time grows roughly linearly: e.g. 120k words within some
  multiple of 4× the 30k-word time, generously bounded so it does not flake on CI. The
  existing 15k/250 ms gate cannot catch this class of regression at all.
- Consider raising the documented budget to cover a novel-length document, since that is
  the case the fix unlocks.

## Reproducing

The measurement above came from a throwaway console project referencing `Deslopify.Core`
that analyzes generated chapters at 15k → 240k words, using the same generator as
`PerformanceTests.Generate15kWordChapter`. It is worth rebuilding as a proper benchmark
alongside the fix rather than as a one-off.
