# Contributing to Deslopify Editor

**[`SPEC.md`](SPEC.md) is the source of truth.** Read the relevant section before
implementation work: §4 detection engine, §5 rule schema, §6 rule catalogue, §7 scoring,
§13 testing.

The most useful contribution to this project is a **rule** — a pattern you keep finding in
AI-assisted prose that the packs do not catch yet, or a correction to one that fires on
writing that is perfectly fine. Rules are data, so that contribution needs no C# at all.
It leads this document for that reason.

---

## Adding a rule

A rule is a JSON object in [`src/rulepacks/general.json`](src/rulepacks/general.json) (for
prose in general) or [`src/rulepacks/fiction.json`](src/rulepacks/fiction.json) (for
patterns specific to narrative), plus a fixture directory. **No C# changes and no new test
code.** The engine never learns your rule's name — there is no registry to update and no
switch statement to extend.

> One caveat on "no recompiling": the shipped packs are compiled in as embedded resources,
> so you rebuild to *see* your rule in the running app. What the architecture rule
> guarantees is that no **code** changes — that is what keeps the catalogue maintainable by
> people who do not write C#.

### 1. Write the rule

```jsonc
{
  "id": "gen.negative-parallelism",       // ^[a-z][a-z0-9]*\.[a-z0-9][a-z0-9-]*$ — pack prefix, then a slug
  "name": "Negative parallelism",
  "category": "rhetoric",
  "severity": "minor",                    // info | minor | major  (score weights 0.5 / 1.0 / 2.0)

  "matcher": {
    "type": "regex",                      // regex | lexicon | structural
    "patterns": [
      "\\bnot (?:just|only|merely|simply) [^.!?\\n]{1,60}?[,;—]\\s*but(?: also)?\\b"
    ]
  },

  "frequency": {                          // the density gate — see "Thresholds" below
    "per1000Words": 0.33,
    "minCount": 2
  },
  "saturationDensity": 1,                 // density at which this rule's score contribution maxes out

  "doc": {                                // every field here is mandatory
    "summary": "The 'not X, but Y' family: 'It's not bold. It's backwards.'",
    "why": "The single most commonly identified AI tell. Framing every point as a surprising reframe manufactures profundity.",
    "whenItsFine": "One negative parallelism in a piece can be genuinely effective, and 'rather than' is ordinary English — only density trips this rule.",
    "fixes": [
      "State the positive claim directly and cut the negated strawman.",
      "Keep the single best contrast in the piece and rewrite the rest."
    ],
    "examples": [
      { "before": "It's not a tool — it's a paradigm shift.", "after": "It cuts the review loop from days to minutes." }
    ]
  }
}
```

Categories in use — reuse one rather than inventing another unless the pattern genuinely
does not fit:

| Pack | Categories |
|---|---|
| `general` | `chatbot-residue`, `language`, `rhetoric`, `typography` |
| `fiction` | `narration`, `rhythm`, `dialogue`, `description` |

Three matcher types:

- **`regex`** — `patterns` (array, at least one), `ignoreCase` (default `true`). Every
  pattern is compiled with a 1-second match timeout and must compile at load time, so a
  catastrophically backtracking pattern degrades into a reported timeout rather than a hang.
- **`lexicon`** — `entries` (array of words or phrases), `inflections` (default `false`).
- **`structural`** — `analyzerId` plus numeric `parameters`. This is the one case that needs
  C#: analyzers are a fixed set referenced from JSON by id (`paragraph-punch`, `name-echo`,
  `rule-of-three`, `repeated-opener`, `sentence-uniformity`, `vocab-diversity`,
  `dead-metaphor`). Deliberately not a scripting DSL — see SPEC §15 resolved item 2. Adding
  one is a real change; open an issue first.

### 2. `whenItsFine` is not optional and not a formality

The schema requires it and the loader rejects a blank one, but the reason matters more than
the enforcement. This tool's entire philosophy is **presence is not the problem, density
is** — and the failure it is built to avoid is a writer switching the highlights off
because it nagged them about prose they were right about (SPEC §14).

So write the honest case. If you cannot think of a situation where a competent writer
would do this on purpose, that is strong evidence the rule is too broad, or that it belongs
to a genre convention you are about to flag as a defect. "Never fine" is not an acceptable
answer.

The rest of the `doc` block is what the writer reads in the Rule tab when they click a
highlight. `why` should say what makes the pattern read as machine writing — cite the
evidence if you have it. `fixes` are concrete rewrites, not "consider varying your
phrasing".

### 3. Add the fixture directory — this is required

```
tests/fixtures/rules/<rule-id>/
  must-match.txt        text that MUST produce a finding
  must-not-match.txt    near-misses that MUST NOT
```

Samples inside each file are separated by a line containing only `---`. Both files must be
non-empty.

```
The initiative wasn't just ambitious — it was a testament to their planning.
---
It's not a tool. It's a paradigm shift.
```

`RuleFixtureTests` discovers these directories automatically. Adding a rule requires **zero
new test code**, and a guard test —
`Every_rule_has_fixtures_and_every_fixture_has_a_rule` — fails the build if a rule has no
fixture directory or a fixture directory has no rule. The set must match exactly in both
directions.

Make `must-not-match.txt` do real work. The near-misses are what stop a rule from becoming
a false-positive generator: the phrasings that look like the pattern and are not, the
legitimate uses named in your own `whenItsFine`.

> Fixture samples are checked against the rule **ungated** — a `must-match` sample proves
> the matcher fires, not that it clears the density threshold.

### 4. Thresholds are measured, never hand-written

**Do not hand-edit `frequency` or `saturationDensity` to make a rule behave.** Those numbers
come out of the calibration harness, and a hand-edit silently breaks the agreement between
the packs and [`docs/calibration.md`](docs/calibration.md) — the report would then describe
thresholds the app does not use.

Put a plausible starting value in your rule, then measure it:

```bash
python3 tools/corpus/fetch_corpus.py --all
```

```bash
dotnet run --project tools/Deslopify.Calibration -c Release
```

The harness runs the packs over three corpora and writes `docs/calibration-data.json`,
recommending a gate per rule. Apply its recommendation. If you disagree with the
recommendation, **change the policy** in
[`tools/Deslopify.Calibration/Recommend.cs`](tools/Deslopify.Calibration/Recommend.cs) and
re-run — do not edit the output.

The cheapest check that everything still agrees: running the harness against the calibrated
packs must recommend **0 changes**.

Rules to know before you touch a threshold:

- **Provenance tells are never gated.** `gen.model-disclaimers`, `gen.placeholder-text`,
  `gen.sycophancy`, `gen.curly-artifacts` and `gen.inline-header-lists` carry no `frequency`
  block and a saturation of 0.3, so a single occurrence pins the rule. Their corpus p90 is
  0, so a mechanical "gate = p90" would suppress the most conclusive finding the tool can
  make. `ProvenanceRuleGatingTests` enforces both halves.
- **Structural analyzers are not frequency-gated** — they threshold internally. The single
  exception is `gen.rule-of-three`, which is structural but has no internal threshold
  parameter.
- **The corpus is never committed.** It is gitignored, re-fetchable, and checksum-locked in
  `tools/corpus/corpus-lock.json` (`--verify` re-checks it). And never calibrate against
  generated prose: a threshold fitted to synthetic text measures the generator, not writing.
- Gates come from the **modern** corpus tier. Gutenberg is kept only for the era
  comparison, and merging the two human tiers would re-import Victorian punctuation habits
  into the gates.

If the corpus cannot settle your rule's threshold, that is a normal outcome — say so in the
PR and it ships marked **provisional**, like [13 rules already
do](README.md#the-13-provisional-rules). A provisional rule is honest; a rule with a made-up
number that looks measured is not.

### 5. Check your rule did not wreck the score

`dotnet test` includes scoring snapshot tests over whole-document fixtures. Adding a rule
moves the SDI, and those tests exist so the drift is acknowledged rather than discovered
later. Update the expected values in the same commit and say what moved and why.

---

## Building and testing

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download). The solution file is
`Deslopify.slnx`.

```bash
dotnet build
```

```bash
dotnet test
```

The suite runs in about thirty seconds. The current count and status are on the
[CI badge](https://github.com/davealaw/deslopify-editor/actions/workflows/ci.yml) — this
file deliberately does not state a number, because a number in prose goes stale on the next
commit and then quietly misinforms every reader until somebody notices.

| Project | Covers |
|---|---|
| `Deslopify.Core.Tests` | Engine, packs, rule fixtures, scoring, performance |
| `Deslopify.App.Tests` | View models and headless UI |
| `Deslopify.Llm.Tests` | Providers, prompts, response parsing |

The suite writes nothing outside its own temp directories: `TestStorageIsolation` redirects
the settings directory and forces the plaintext key fallback before the first test runs, and
`SettingsIsolationTests` fails if that is ever bypassed. Running the tests will not touch
your own configuration or your keychain.

Run the app:

```bash
dotnet run --project src/Deslopify.App
```

Build the macOS bundle:

```bash
./scripts/make-app-bundle.sh
```

### Making a release

1. Set `<Version>` in `Directory.Build.props`. It is the only place the version lives.
2. Run the performance check in Release (below), which CI does not.
3. Commit, then tag and push the tag, e.g. `git tag v0.9.0 && git push origin v0.9.0`.

`.github/workflows/release.yml` refuses a tag that does not match `<Version>`. It runs the
tests on all three platforms, builds the Windows zip and the two macOS bundles (using
`make-app-bundle.sh --rid`), and leaves a **draft** release with the zips and
`SHA256SUMS.txt`. Read the draft, download one build per platform and launch it, then
publish. Anything below 1.0 is marked pre-release automatically.

The macOS builds are ad-hoc signed and not notarized, and the Windows build is unsigned.
That is deliberate. The README's first-launch sections are how users get past it, so keep
them accurate.

### Performance

Full analysis of 15,000 words across both packs must stay under **250 ms** (SPEC §4.2). The
budget is asserted in Release by `PerformanceTests`; Debug runs get a looser smoke threshold
so local runs never flake. Current headroom is large (~45–85 ms), which is not a reason to
spend it.

```bash
dotnet test -c Release --filter Category=Performance
```

### A note on xunit versions

Core and Llm tests use **xunit v2**; App tests use **xunit v3**, because
`Avalonia.Headless.XUnit` 12.x requires it. This is not an accident and not a migration in
progress.

---

## Architecture rules

These are non-negotiable, and most have a test enforcing them.

1. **`Deslopify.Core` and `Deslopify.Llm` have zero Avalonia/UI dependencies.** View models
   hold no Avalonia types; `MainWindow.axaml.cs` is plumbing.
2. **Rules are data.** JSON packs validated against
   [`src/rulepacks/rulepack.schema.json`](src/rulepacks/rulepack.schema.json). Adding a rule
   must never require a code change. Structural analyzers are the only exception and are
   referenced from JSON by id.
3. **`Analyze(text, ruleSet)` is a pure function** — deterministic, same input, same output.
4. **Every rule's JSON carries the full `doc` block**, `whenItsFine` included.
5. **All regexes compile with a match timeout**, and a fuzz test asserts random input never
   hangs or throws.
6. **Filtering and dismissal are display-side.** Analysis always runs every loaded rule;
   toggling a rule re-filters and rescores, and never re-runs analysis.
7. **Dismissal identity is `(ruleId, matchedText, occurrenceIndex)`** — never offsets, so it
   survives editing.
8. **No implicit LLM calls, ever.** Every provider call is user-initiated: a button press.
   Nothing calls on typing, analysis, selection, tab switch or file open.
   `NoImplicitLlmCallsTests` drives all of those and asserts zero calls. SPEC §9.4 is a
   privacy guarantee, not a preference — treat a change here as a breaking change.
9. **API keys go to the macOS Keychain**, never to `settings.json`. A test serializes the
   settings and searches for the key.
10. **Do not touch `spikes/`.** It is a frozen historical record of the Phase 0 tech spike —
    throwaway code, kept for the decision trail, never imported.

---

## Pull requests

- Short imperative subject lines (`Add rule for stock dialogue beats`).
- One concern per PR. A rule addition and an engine change are two PRs.
- `dotnet test` green before you open it. CI runs the same thing.
- If you changed a threshold, say what the harness recommended and whether you took it.
- If you changed the SDI of a fixture, say by how much and why that is correct.

### Reporting a rule that fires wrongly

This is a first-class bug, not a nitpick — a tool that flags good prose gets its highlights
switched off and then gets closed. Use the **rule suggestion** issue template and include
the passage verbatim, the rule id, and roughly how long the document was. Density matters,
so the surrounding word count is part of the report.

Prose you are happy with, flagged by [one of the 13 provisional
rules](README.md#the-13-provisional-rules), is the single most valuable evidence this
project can receive right now. Those thresholds are waiting on exactly that.

## Licence

By contributing you agree your contributions are licensed under the [MIT
Licence](LICENSE). If you derive patterns or word lists from an outside source, say which
in the PR so it can be credited in [`NOTICE`](NOTICE) — see
[`reference/README.md`](reference/README.md) for how existing sources are handled. Do not
commit third-party documents or corpus text.
