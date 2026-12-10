# Deslopify Editor

A desktop editor that highlights the patterns readers associate with AI writing — and
leaves every decision to you.

Point it at a chapter. It underlines the em-dash pileups, the stock body-part beats, the
"not just X, but Y" reframes, the three-item lists that arrive in threes forever. Click a
highlight and it tells you what the pattern is, why it reads as machine writing, **and when
it's perfectly fine**. Then you fix it, dismiss it, or ignore it. The tool never edits your
prose on its own.

![The Deslopify Editor main window: a chapter with coloured highlights and a category chip bar beneath it, the slop-density score card, and the Rule tab explaining the selected finding, "her chest tightened"](docs/images/screenshot-main.png)

---

## Three things to know before you start

**1. This is not an AI detector, and it cannot be used as one.**
The Slop Density Index (SDI) it shows you is an estimate of how strongly a text exhibits
*stylistic* patterns associated with machine writing. Human writing can score high. Edited
AI writing can score low. Both of those are normal and neither is a bug. The research this
is built on ([Shaib et al., 2025](https://arxiv.org/abs/2509.19163)) finds that human
judgements of "slop" track **density, relevance and tone** most strongly — and span-level
pattern matching, which is what this engine does, cannot see any of those. The SDI measures
one slice, the style slice, and is silent about the rest. Never use it to accuse anyone of
anything.

**2. Thirteen of the 51 rules carry provisional thresholds that will move.**
A rule only fires when a pattern is *dense*, not when it is merely present, and those
density gates are measured against real prose rather than guessed. For 13 rules the corpus
could not settle the number — mostly because romance, thriller and mystery are absent from
every Creative Commons corpus, and those genres are the heaviest legitimate users of
exactly the beats in question. Those rules may nag. [The full list and the reasoning is
below.](#the-13-provisional-rules)

**3. The downloads are unsigned, so the first launch shows a scary warning.**
It says macOS "could not verify" the app is "free of malware". That is what macOS says
about every app whose developer has not paid Apple $99/year, and this project has not.
[The exact click path to get past it is here](#macos--first-launch-read-this-first) — it is
four steps and you only do it once. Control-clicking the app **no longer works** on macOS
Sequoia and later; you have to go through System Settings. Windows shows a milder
SmartScreen prompt; [that one is two clicks](#windows--first-launch).

---

## Who this is for

Novelists, short-story writers and anyone editing long-form prose — including prose they
wrote entirely themselves. You do not need to be a programmer to use it: download it for
Windows or macOS from the [Releases page](../../releases) (see
[Install and run](#install-and-run)).

It is built for the pass where you already have a draft and you are hunting for the tics:
the ones you know you have, and the ones a language model left behind if you used one. It
works offline, on your machine, with no account and no network connection. The optional AI
features are strictly opt-in and clearly marked.

**It is not** a grammar checker, a style guide, a rewriting service, or a scoring system to
optimise against. If you write to minimise the number it shows you, you will write worse
prose, and the tool will have failed.

---

## What it actually does

- **51 rules across two packs.** A General pack (35 rules — AI vocabulary, negative
  parallelism, puffery, chatbot residue, typography tells) and a Fiction pack (16 rules —
  autonomous body parts, stock dialogue beats, participial tails, scent and breath
  clichés). Rules are grouped into eight categories, each with its own colour *and* its own
  underline stroke, so the distinction survives greyscale and colour blindness.
- **Density gating, not presence detection.** Nearly every rule has a threshold in
  occurrences per 1,000 words. One em-dash is punctuation; nine per thousand words is a
  tell. You can switch on "show below-threshold findings" to see what was suppressed and
  why.
- **A reason for every flag.** Each rule ships a mandatory `whenItsFine` note alongside the
  explanation and the suggested fixes. A rule that cannot say when it should be ignored
  does not ship.
- **Per-instance dismissal that survives editing.** Mark a finding intentional and it stays
  marked, identified by its text rather than its position in the file. Dismissals are saved
  next to your document in a `<document>.deslop.json` sidecar; deleting that file loses only
  the dismissals.
- **Filter presets.** Sweep a chapter one concern at a time — dialogue only, then rhythm
  only — rather than facing every category at once.
- **Open `.txt`, `.md`, and import `.docx`.** The `.docx` import is read-only by design; it
  reads the document body only, skipping headers, footers, footnotes, comments and tracked
  deletions.

### The optional AI layer

Three features can call a language model, and they are separated from everything else in
the interface because they have a different cost: a per-sentence rewrite suggestion, a
whole-document sweep, and a chapter-level discourse review that looks at the things the
regex engine structurally cannot see (theme, pacing, whether the chapter states its own
lesson).

**Every model call is something you pressed a button to start.** Nothing calls out on
typing, on analysis, on opening a file, on switching tabs, or on selecting a finding — this
is enforced by a test suite that drives all of those actions and asserts zero calls.

Until you configure a provider the three AI tabs are marked unavailable — but they still
open, and each explains what its feature does and what it needs, because a tab you cannot
open never says why. The app is fully useful without ever configuring one.
Providers include any OpenAI-compatible endpoint (Ollama, LM Studio, llama.cpp)
and the Claude Code CLI. Local providers are badged **LOCAL**; sending a whole manuscript to
a remote provider asks you to confirm, by name and word count, every single time.

API keys go to the macOS Keychain, never to the settings file. On other platforms they fall
back to a plaintext file and the interface says so.

---

## Install and run

### Download

Every release on the [Releases page](../../releases) has three zips. None of them needs .NET
installed; the runtime is inside.

| Download | For |
|---|---|
| `Deslopify-<version>-windows-x64.zip` | Windows 10 and 11 on a typical (Intel or AMD) PC |
| `Deslopify-<version>-macos-apple-silicon.zip` | Macs with an M-series chip |
| `Deslopify-<version>-macos-intel.zip` | Older Intel Macs |

There is no installer. On **Windows**, unzip the folder anywhere and run `Deslopify.exe`
from inside it. Keep the folder together, because the exe needs the files beside it. On
**macOS**, unzip and drag `Deslopify.app` to Applications. Both platforms then show a
warning on first launch, covered below.

`SHA256SUMS.txt` in the same release lets you check a download is intact.

There is no Linux download yet. Linux users build from source (below), which works.

### Windows — first launch

The app is not signed with a code-signing certificate, so Windows SmartScreen may stop it
the first time with **"Windows protected your PC"**. Click **More info**, then **Run
anyway**. Windows remembers the choice for that copy.

API keys for remote AI providers are stored in a plain file in your user profile on
Windows (the macOS build uses the Keychain). The Settings tab says so. If that matters to
you, use a local provider or the Claude Code CLI, neither of which needs a key.

### Build from source

Every platform builds from source, which needs the
[.NET 10 SDK](https://dotnet.microsoft.com/download) and nothing else.

```bash
git clone https://github.com/davealaw/deslopify-editor.git
```

```bash
cd deslopify-editor && dotnet run --project src/Deslopify.App
```

That works identically on macOS, Windows and Linux.

### macOS: a double-clickable app from source

To stop starting it from a terminal, build the bundle:

```bash
./scripts/make-app-bundle.sh
```

This produces `dist/Deslopify.app`. **An app you build yourself is never quarantined**, so
it launches on a double-click with no warning at all — building from source is the way to
skip the whole Gatekeeper problem below, not just an alternative to it.

The script ad-hoc signs the finished bundle, which is what lets it launch on Apple Silicon.
It defaults to your machine's architecture; pass `--rid osx-x64` or `--rid osx-arm64` to
override.

### macOS — first launch, read this first

**This applies to an app you downloaded, not one you built yourself.**

The app is not signed with an Apple Developer ID and is not notarized, because that
requires a paid Apple Developer membership this project does not have. macOS therefore
treats it the way it treats any unidentified download, and the wording is alarming:

> **"Deslopify" Not Opened**
> Apple could not verify "Deslopify" is free of malware that may harm your Mac or
> compromise your privacy.

Nothing is wrong. Apple has not inspected the app, and that message is what "has not been
inspected" looks like. Here is the whole path:

1. **Double-click the app.** You get the warning above. Click **Done** — *not* "Move to
   Trash".
2. Open **System Settings → Privacy & Security**.
3. **Scroll down to the Security section.** You will see a line saying *"Deslopify" was
   blocked to protect your Mac*, with an **Open Anyway** button next to it. Click it.
   (This button only appears for about an hour after the blocked launch attempt. If it is
   not there, double-click the app again and come straight back.)
4. Authenticate with Touch ID or your password. A final dialog asks if you are sure —
   click **Open Anyway**.

The app opens, and macOS remembers the decision. You never do this again.

> **Control-clicking the app and choosing "Open" does not work.** That was the old bypass
> and Apple removed it in macOS 15 (Sequoia). Guides that tell you to right-click → Open
> are out of date. System Settings is the only path.

If instead of the warning above you get **"Deslopify.app is damaged and can't be opened"**,
the signature was broken in transit (some unzip tools do this; Finder's own unzip, by
double-clicking the zip, does not). Either build from source, or
strip the quarantine flag and try again:

```bash
xattr -dr com.apple.quarantine /Applications/Deslopify.app
```

<!--
  Screenshots for this section would help more than anywhere else in the README — this is
  the single most likely place a first-time user gives up. Two to capture, on a Mac that has
  actually downloaded a release build:
    docs/images/gatekeeper-1-blocked.png  — the "could not verify" dialog from step 1
    docs/images/gatekeeper-2-open-anyway.png — Privacy & Security showing the Open Anyway button
  They cannot be faked from a locally built app, which is never quarantined.
-->

---

## Using it

1. **Open a document**, paste one in, or press **Open example** to see a chapter that has
   been engineered to demonstrate the tool honestly — patterns present, most of them
   *below* threshold, so you can see what "density, not presence" means.
2. **Read the highlights.** Colour is the category; the underline stroke says the same
   thing again for anyone who cannot rely on colour. The chip bar under the manuscript lists
   only the categories your document actually contains, and clicking a chip switches that
   category off.
3. **Click one.** The Rule tab explains the pattern, why it reads as machine writing, when
   it is fine, and how to fix it, with a before/after example.
4. **Decide.** Edit it, or press **Mark this instance intentional** and it stops asking.
5. **Watch the breakdown, not the number.** The per-rule density breakdown ("em-dashes:
   6.2 per 1,000 words") tells you something actionable. The headline SDI does not.

---

## Limitations

**The SDI measures one slice of one thing.** See [item 1 above](#three-things-to-know-before-you-start).
It is a style-quality estimate, not a verdict, and not evidence.

**Two structural metrics are inverted.** `gen.sentence-uniformity` (sentence-length
burstiness) and `fic.echo-name` fire *more* on human fiction than on AI fiction at every
threshold tested. They measure real craft issues, so they ship, but they are not AI signals
on the corpus available. Treat them as prompts, not findings.

**Seventeen rules are unvalidated.** They fire on 0% of both the human and the AI corpus, so
their thresholds are fallback values rather than measurements. Most are the
expository/encyclopedic ones, and validating them needs a corpus of AI *non-fiction* that
does not exist yet.

**The chapter review has never been checked against a quality bar.** Its tests cover prompt
assembly, parsing, timeouts and cancellation — the plumbing. No test asserts that an
observation is *worth reading*, because no fixture can. Judge its output yourself.

**The rule packs will go stale.** They are pattern catalogues for a moving target; models
change and the tells change with them. Packs are data (JSON) precisely so they can be
updated without touching code.

**`.docx` import is read-only.** You can read a Word file but not save back to it, and
because dismissals key off the file path, dismissals on an imported `.docx` are not
persisted until you save the document as `.txt` or `.md`. The app warns you about this.

**No manuscript-wide view.** One document at a time. Density trends across a whole novel
are not built.

### The 13 provisional rules

These carry thresholds the corpus could not settle. They ship because a rule that sometimes
nags is more useful than a rule that does not exist, but expect them to move.

| Rule | Why it is provisional |
|---|---|
| `fic.body-parts-acting` | **Pinned.** Romance and thriller are absent from every CC corpus and are the densest legitimate users of these beats |
| `fic.emotion-narration` | **Pinned.** Same reason |
| `fic.dialogue-beats-stock` | **Pinned.** Same reason — and its gate sits ~0.1 above known-good human prose, so a first fire on prose you consider fine means the gate is *tight*, not that the rule is working |
| `gen.em-dash-density` | Author-sensitive: pooled corpus p90 is 8.67, but weighting each author equally gives 5.00. The gate rests on one or two heavy dash users |
| `fic.paragraph-punch` | Author-sensitive, and not exercised by the modern corpus after its parameters were re-swept |
| `fic.participial-tail` | Author-sensitive. Demoted from calibrated back to provisional when a corpus extraction bug was fixed |
| `fic.dialogue-adverbs` | Its promotion flips on the presence of a single pre-copyedit draft in the corpus |
| `fic.breath-cliches` | Never exercised: 0 of 260 modern corpus chunks |
| `fic.something-shifted` | Never exercised: 0 of 260 |
| `fic.knew-with-certainty` | Never exercised: 0 of 260 |
| `fic.lesson-stated` | Barely exercised: 1 of 260 |
| `fic.air-thick-with` | Barely exercised: 4 of 260 |
| `fic.purple-lexicon` | 10 of 260, p90 still 0 |

"Never exercised" means the corpus is *silent* about the rule, not that it supports it — a
threshold nothing tested is a guess wearing a measurement's clothes.

If one of these fires on prose you are happy with, that is a genuinely useful bug report.
[Open an issue](../../issues/new?template=rule-suggestion.md) with the passage.

---

## How the thresholds were measured

Every density gate is measured, not chosen. The harness in `tools/` runs the rule packs
over three corpora — Project Gutenberg (the era baseline), modern Creative Commons fiction
(the register the tool actually serves, and the source of the gates), and the StoryScope
AI-narrative dataset (the positive class, which sets saturation) — and recommends a gate
per rule. Calibration dropped the mean false-positive rate on human prose from 6.3% to
2.1%, and the worst case from 83% to 13%.

The full method, the per-rule evidence, the decisions that went the other way, and the
mistakes found along the way are in [`docs/calibration.md`](docs/calibration.md). No corpus
text is committed; it is re-fetchable and checksum-locked.

---

## Documentation

| File | What is in it |
|---|---|
| [`SPEC.md`](SPEC.md) | The source of truth. Detection engine, rule schema, scoring model, UI, LLM integration, roadmap |
| [`docs/calibration.md`](docs/calibration.md) | How every threshold was measured, and what the measurements do not establish |
| [`docs/corpus-sources.md`](docs/corpus-sources.md) | What is in the calibration corpus and under what licence |
| [`CONTRIBUTING.md`](CONTRIBUTING.md) | How to add a rule, build, and run the tests |
| [`reference/README.md`](reference/README.md) | The five primary sources the rule catalogue derives from |

---

## Status

[![CI](https://github.com/davealaw/deslopify-editor/actions/workflows/ci.yml/badge.svg)](https://github.com/davealaw/deslopify-editor/actions/workflows/ci.yml)

**0.9.0** — the engine, the app and the LLM layer are built, and every threshold is
measured against three corpora.

It is **not** feature complete: three things SPEC names are not implemented — per-rule
threshold overrides, user rule packs, and the group-by-rule Findings view. They are listed
as SPEC §15 items 6, 8 and 10, which doubles as the backlog.

Nor is it validated in practice. 1.0 requires four things, three of them claims about use
rather than about code: no rule shipping as provisional, the chapter review verified by
hand on real manuscripts against both a local and a frontier model, real writers running it
on real work without the rules nagging them, and the spec no longer describing features the
app does not have. See SPEC §12.1.

## Contributing

Rules are data. Adding one is a JSON edit and two fixture files — no C# and no new test
code. See [CONTRIBUTING.md](CONTRIBUTING.md).

## Licence

[MIT](LICENSE). The rule packs' patterns and word lists derive from several third-party
sources, none of which are redistributed here; see [`NOTICE`](NOTICE) and
[`reference/README.md`](reference/README.md) for attribution.
