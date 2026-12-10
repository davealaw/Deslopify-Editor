# Deslopify Editor

Cross-platform desktop app (C# / .NET 10 / Avalonia 12 / AvaloniaEdit) that highlights
AI-writing patterns ("slop") in prose and lets the writer selectively fix them.

**SPEC.md is the source of truth.** Read it before any implementation work. Key sections:
§4 detection engine, §5 rule schema, §6 rule catalog, §7 scoring, §12 roadmap, §13 testing.

## A NEW TEST MUST BE SEEN TO FAIL

**Revert the fix. Confirm the test fails. Restore it. Confirm it passes.** Every time, for
every new test. Without that you have verified that the code compiles and nothing else.

For a test asserting an invariant rather than fixing a bug, break the invariant deliberately
instead — delete the guard, swap the comparison, return the wrong branch — and confirm the
test notices. If you cannot make it fail, it is not testing what its name says.

This is not a suggestion born of one bad afternoon. **This project has shipped five tests
that passed for reasons unrelated to what they claimed to check:**

1. **The missing `StyleInclude`** (Phase 2). The UI tests were green while `TextEditor` had
   no control template, rendered nothing, and swallowed every keystroke.
2. **The settings round trip** (Phase 3). The view-model tests were green because the bug
   lived in the file → load → view model → file path that none of them drove.
3. **Twelve `Task.Delay(300/400)` sleeps** (session E/F). They made the shutdown race pass by
   waiting long enough for it not to happen. A sleep that makes a race pass is hiding the
   race, not testing it.
4. **`Annotations_round_trip_through_the_sidecar`** (session F). It read the sidecar straight
   after `ToggleKeep` and passed on timing luck. Adding a lock and a rename to the write —
   correct in itself — was enough to expose it.
5. **The first sidecar-snapshot test** (session G). Written for the live-collection bug,
   passed, and *still passed with the fix reverted*: an uncontended `SemaphoreSlim` completes
   synchronously, so the save never yielded and the document switch landed after the
   collections had already been read. It exercised nothing. It had to be rewritten to occupy
   the per-path lock first, at which point it failed correctly.

Note what (3), (4) and (5) have in common: the test involved timing, and timing is where a
test most easily stops testing anything while continuing to look fine. Be most suspicious of
a green test whose subject is concurrency, ordering, or a background write.

**Green is not evidence.** A passing test is evidence only once you have watched it fail.

## THE TESTING LESSON (read before adding a feature)

**Three times now, a fully green suite has shipped P1 bugs.** Not near-misses — defects that
lose the user's work or send their manuscript somewhere they did not ask.

1. **The missing `StyleInclude`** (Phase 2). `TextEditor` had no control template: it rendered
   nothing and swallowed every keystroke. The app was unusable and every test passed.
2. **The settings round trip** (Phase 3). Loading settings triggered a save that captured a
   half-applied state and wrote defaults over the user's provider config on every launch. The
   view-model tests were green because the bug lived in the file → load → view model → file
   path that nothing drove end to end.
3. **Close, switch-document and a failing disk** (Phase 4, review of 2026-08-07). 895 tests
   green. Editing then closing — or opening any other document — discarded unsaved prose
   silently. A save to a disconnected volume threw out of an `async void` handler and ended
   the process. Save As pointed the view model at the new path *before* writing to it. The AI
   Sweep could send the previous document's prose after a file switch.

**The pattern is the same every time: the suite tests each step assuming the previous one
went well.** Analysis after a load, dismissal after an analysis, a rewrite after a verdict.
Nothing exercised a transition between documents, a lifecycle end, or a disk that says no —
so the coverage number measured the happy path and was read as measuring the product.

**Therefore: every new feature needs at least one LIFECYCLE test and one FAILURE-PATH test.**

- *Lifecycle*: the document is closed, replaced, or switched while the feature holds state.
- *Failure path*: the disk, the network or the provider refuses.

Both of them are subject to the rule above: **see them fail before you believe them.** These
two kinds are the likeliest of all to pass for the wrong reason, because both are about
timing and ordering.

`DocumentLifecycleTests` and `StaleDocumentSendTests` are the worked examples. Note what made
them possible: modal confirmations are injectable (`MainWindow.ConfirmUnsavedChanges`,
`ConfirmDiscardDismissals`, `DiscourseReviewViewModel.ConfirmRemoteSend`) because a headless
test cannot press a dialog button, and a path that cannot be tested is a path that ships
broken. **If a new feature puts up a dialog, give it a seam at the same time.**

Corollary, learned the same day: a green run is not evidence of correctness in an area
nothing covers. Before claiming a release is sound, ask which of close / switch / fail the
suite actually drives — not how many tests are green.

## FIX THE SHAPE, NOT THE INSTANCE (second review round, 2026-08-07)

The round of fixes above was reviewed again, and **every miss was the same miss**: the
reported instance had been fixed and the identical shape next door had not.

- `SettingsStore` got serialised, atomic writes. `DismissalStore` — the same trigger, on
  *less* replaceable data, since dismissals are a pass over a chapter and settings are a
  minute of clicking — was left as `File.Create`. It was noticed at the time and deferred.
- `DocumentToken` was introduced precisely so a value read across an await could be checked
  against the document still being open, and then **not applied to the sidecar load twenty
  lines away** in the very same method. The mechanism existed; the neighbouring call site
  did not use it. The same hole was open in `MainViewModel.AnalyzeAsync`, where replacing
  the buffer does not cancel a running analysis.
- `MarkClean` was made careful about a FAILED save and careless about a SLOW one: it cleared
  `IsDirty` unconditionally, so edits made while a save or the opening analysis was in flight
  were declared safe and then discarded on close. One trigger along from the case that had
  just been reasoned about at length in this file.
- The suite wrote the developer's REAL `settings.json` and macOS Keychain entry. A test that
  destroys the data of whoever runs it is worse than the bug it was written to catch.

**So: when a data-safety fix lands, sweep for the same shape before calling it done.** Grep
for the other callers of the thing you fixed, the other writers of the same kind of file, the
other values read across an await. Write down what you find and did not fix, because
"noticed and deferred" is how `DismissalStore` stayed broken through a review that had the
answer in its hands.

Two mechanisms now exist to make this cheaper, and both should be reached for rather than
reinvented:

- `DocumentToken` for anything captured before an await and used after it.
- `MainWindow.Persist` + `FlushPendingWritesAsync` for anything written to disk in the
  background — which is also what closes the shutdown race, since preference writes used to
  be pure fire-and-forget.

### TWO DIFFERENT HAZARDS ACROSS AN AWAIT. Do not reach for the wrong one.

A fourth review round found the token being applied where it could not help, so the
distinction is now written down:

1. **Wrong document.** The buffer was replaced while you were awaiting. `DocumentToken`,
   RE-CHECKED after the await. The answer is to abandon the work.
2. **Right document, changed state.** A MUTABLE object you captured has been mutated since.
   **Snapshot it before the first await. Do not re-check it.** A re-check only tells you the
   value moved; a snapshot means it could not.

`SaveSidecarAsync` was the worked example of (2) and no amount of (1) would have saved it: it
handed the view model's LIVE dismissal and annotation sets to a write that now queues on a
semaphore. Open another document while one is queued, `ResetForNewDocument` empties those
sets, and the queued save writes the previous document's sidecar as "nothing to save" —
which DELETES it. Correct path, correct document, whole dismissal pass gone.

### PREFER SEQUENCING TO RECONCILIATION

The same round found a dismissal made *during* a sidecar load being overwritten by the older
state from the file when the load completed. Same document, so the token was silent and
correct. The fix is NOT a revision counter and a merge rule: the sidecar is now read BEFORE
the analysis, so there are no findings to dismiss until it has been applied and the window
cannot exist. Reach for an ordering that makes a race impossible before reaching for
machinery that resolves one.

### A GUARD THAT CRIES WOLF IS A DISABLED GUARD

Loading reset the baseline to empty, installed the text (marking it dirty), and only marked
it clean after the analysis — so a freshly opened, untouched file said "edited" and raised an
unsaved-work dialog for the length of a slow analysis. That looks cosmetic and is not. This
app refuses a "don't ask again" on remote sends (SPEC §9.5) precisely because a question
asked too often stops being read; a dialog that fires on ordinary opens trains exactly that
habit, against the one dialog standing between a writer and a discarded manuscript. The
baseline is now set at the moment the text is installed (`InstallDocumentText`).

### CATCH BROADLY FOR GENUINELY OPTIONAL WORK

`DismissalStore.LoadDocumentAsync` caught `JsonException or IOException` — thorough-looking,
and missing `UnauthorizedAccessException`, which does not derive from `IOException`. A
sidecar with the wrong permissions threw straight past a handler whose own comment promised
it could not, aborting the open. Where the operation is optional BY DEFINITION, every failure
means the same thing — carry on without it — so there is nothing for a type test to decide,
and each enumerated type is one more chance to omit the next.

**A sleep is not a wait.** The shutdown race sat behind `await Task.Delay(400)` in a dozen
tests and looked covered: the delay passed whenever the machine was fast enough, which it
always was. Those are gone. Await the operation where there is a handle for it, and use
`Wait.Until` — which fails on timeout — where there is not.

## Status

- Phase 0 (tech spike): PASSED 2026-07-30 — Avalonia 12.1.1 + AvaloniaEdit 12.0.0 + .NET 10
  confirmed working (decorations, TextAnchors, click/hover). Spike code in `spikes/phase0/`
  is throwaway — do not migrate or import it.
- Phase 1 (core engine): DONE 2026-07-30 — `src/Deslopify.Core` + General pack (35 rules,
  5 structural analyzers) + SDI scoring. Solution file is `Deslopify.slnx`.
  Per-rule fixtures live in `tests/fixtures/rules/<rule-id>/` — adding a rule requires
  a fixture dir (guard test enforces it) and zero new test code.
- Phase 2 (MVP app + Fiction pack v1): DONE 2026-07-30 — Fiction pack (16 rules,
  + `paragraph-punch` and `name-echo` analyzers, + §6.3 discourse checklist as unbound data)
  and `src/Deslopify.App`. 581 tests green (`dotnet test`); perf gate asserted in Release
  over BOTH packs (51 rules, 15k words: ~45–85 ms against the 250 ms budget).
- Phase 3 (LLM layer): DONE 2026-07-30 — `src/Deslopify.Llm` (provider abstraction,
  OpenAI-compatible + Claude Code CLI providers, tolerant response parser), AI Analysis
  and Batch tabs, provider settings with Keychain key storage. 717 tests green.
  Verified end-to-end against a real local endpoint (Ollama `gemma3:27b`, ~15 s/call).
- Phase 4 (fiction depth & polish): IN PROGRESS.
  - Threshold calibration: DONE 2026-07-31 — `tools/` harness, three corpora (Gutenberg +
    modern CC fiction + StoryScope), `docs/calibration.md`. 731 tests green.
  - Windowed gating (§15): RESOLVED — measured, whole-document wins, behavior unchanged.
  - App polish (session A): DONE 2026-08-01 — filter presets (§8.4), .docx import (§10),
    local macOS .app bundle. 778 tests green.
  - Chapter-level discourse review (§9.5, session B): DONE 2026-08-02 — Chapter tab,
    `DiscourseReviewViewModel`, prompt/parser in `Deslopify.Llm`, sidecar v2. 835 tests green.
    NOT YET verified by hand against a real manuscript on both a local and a frontier model.
  - Pre-release usability pass (§8.5–§8.6, session C): DONE 2026-08-02 — LLM tabs renamed and
    gated on a configured provider, bundled example document, SDI caveat in the UI, .docx
    dismissal-loss warning, underline styles, empty states. 865 tests green.
  - macOS app identity (session D): DONE 2026-08-03 — menu bar name, own app menu with an
    About box, and a single source for the version (`<Version>` in Directory.Build.props,
    now 0.9.0). SPEC §12.1 records what 1.0 requires. 895 tests green.
  - Code-review fixes (session E): DONE 2026-08-07 — dirty-document guard, contained IO
    failures, loopback-only LOCAL, one shared document token for every LLM send, atomic
    settings writes, encoding preservation, ⌘O/⌘S/⌘R. See "Review fixes" below and THE
    TESTING LESSON above.
  - Code-review fixes (session F): DONE 2026-08-07 — test-run isolation from the real
    settings file and keychain, MarkClean vs. concurrent edits, token checks on every
    value captured across an await, tracked writes flushed on close, atomic per-path sidecar
    writes, docs corrected. See "FIX THE SHAPE, NOT THE INSTANCE".
  - Code-review fixes (session G): DONE 2026-08-07 — sidecar lifecycle. Live collections
    snapshotted before the write queues, sidecar loaded before findings become dismissable,
    the saved baseline set when the text is installed, optional reads catching broadly. See
    the four rules under "FIX THE SHAPE, NOT THE INSTANCE".
  - Theme, recent files, window layout (session H): DONE 2026-08-07 — SPEC §15 items 7 and 9
    built and moved out of "named but not implemented"; 6, 8 and 10 remain. See the notes
    below.
  - Visual redesign: DONE 2026-12-09 — theme file, icon rail, top bar, manuscript card and
    chip bar, score card, card-styled inspector, bundled fonts. Behaviour unchanged apart
    from the new "Ask AI" shortcut. See "Visual redesign notes".
  - Release pipeline: DONE 2026-12-10 — `.github/workflows/release.yml` builds Windows x64
    and macOS arm64/x64 zips on a `v*` tag into a DRAFT release. SIGNING DECIDED: no Developer
    ID, no notarization, no Authenticode. The macOS bundle is ad-hoc signed (needed to launch on
    Apple Silicon) and the README documents Open Anyway / SmartScreen. Zip with `ditto`,
    never `zip`; LICENSE/NOTICE go into the bundle BEFORE codesign. The Windows launcher is
    renamed to `Deslopify.exe` after publish (the apphost embeds its DLL name, so this is
    safe; verified with the same rename on macOS). Not yet run on GitHub or on a real
    Windows machine.
  - Still to do: **SPEC §15 items 6, 8 and 10 are the features the spec names
    and the app does not have**: per-rule threshold overrides, user rule packs, and the
    group-by-rule Findings view (the per-row category swatch made the flat list legible but is
    not that feature). §12.1 no longer claims 0.9.0 is feature complete, because it was not.
    Do not restate that list anywhere else — §15 is the one place it is maintained.

## Review fixes (Phase 4, session E — 2026-08-07)

- **DIRTY STATE IS THE BASELINE, NOT A KEYSTROKE COUNT.** `MainViewModel._savedText` holds the
  buffer as it last matched disk and `IsDirty` is a comparison against it, so typing something
  and undoing it comes out clean. `MarkClean(text)` is called after a load and after a
  SUCCESSFUL write, never before one — a failed save that marked the buffer clean would be
  the worst possible bug in this area.
- Four paths replace the buffer (close, open, .docx import, example) and they all go through
  `MainWindow.CanReplaceBufferAsync`. It is ONE method on purpose: the previous release
  guarded losing *dismissals* — carefully, with a banner and a close-time dialog — while the
  *prose* those dismissals were about could be discarded by any of the four without a word.
  The cheap thing was protected and the irreplaceable one was not.
  - The dialog offers Save / Discard / Cancel, not "lose it or don't". Cancel is the default
    and the Escape key. Choosing Save runs the real save path and a FAILED save aborts the
    replacement — otherwise the reassuring button is the one that loses the file.
  - `OpenDocumentAsync` (public) is guarded; `LoadDocumentAsync` (private) is the unguarded
    mechanism. The picker path asks BEFORE showing the file chooser, which is the better
    moment, then goes straight to the mechanism. A future drag-drop or recent-files entry will
    reach for the public method and inherit the guard.
  - `OnWindowClosing` returns immediately when nothing is at risk. Cancelling and re-closing
    unconditionally would re-enter the handler from inside itself.
- **ONE DOCUMENT TOKEN, CHECKED AT THE SEND** (`Services/DocumentSession.cs`). The
  stale-document bug had appeared in three features; each fix was local to its site, so the
  next feature inherited the bug rather than the fix. Now `LlmService`'s send methods take a
  `DocumentToken` as their FIRST parameter and `EnsureCurrent()` throws
  `StaleDocumentException`. That is a parameter rather than an internal lookup deliberately:
  a fourth send path cannot be written without stating which document it believes it is
  sending. `Session.Begin()` also fires `DocumentReplaced`, which is what drives
  `ResetForNewDocument` — findings, dismissals, kept marks, `AnalyzedText` all dropped AT the
  switch, not left for the incoming analysis to overwrite (it may be slow, cancelled, or fail).
  - Editing does NOT change the token. Same document, further along — which is why stale
    analysis stayed a separate concern.
  - `SetOpenFileAfterSave` exists so Save As does NOT begin a new session: it is the same
    document acquiring a home, and beginning one there would throw away the dismissals and the
    chapter report for the very prose just saved.
- **LOCAL MEANS LOOPBACK, FULL STOP.** `*.local` (mDNS) and `0.0.0.0` used to qualify. The
  badge says the text "does not leave your machine" and locality also waives the whole-chapter
  confirmation, so a generous definition mislabels the endpoint AND skips the only question
  the app asks before transmitting a manuscript. A LAN endpoint still works — it is REMOTE and
  it asks, which is the honest description.
- **`async void` was the crash.** Avalonia Click handlers are void, so awaiting inside one
  leaves the task unowned and any exception ends the process — with the unsaved buffer in it.
  Every handler now goes through `MainWindow.Run(action, what)`, which reports to the status
  bar. The startup `window.Opened += async …` in `App.axaml.cs` had a comment claiming a
  failure there "must not stop the app from opening"; it was `async void`, so it did.
- Save As wrote AFTER `SetOpenFile` before. A failed write left the window believing the
  buffer belonged to a file that had never been created, and the next Save wrote silently to
  that unreachable path instead of prompting.
- **Settings writes are atomic and serialised.** Saves fire on property changes, so several
  are routinely in flight (toggling a category writes once per rule); overlapping
  `File.Create` calls truncate the live file and interleave into it. Now: `SemaphoreSlim` plus
  temp-file-then-rename. Errors are no longer swallowed — "losing preferences is a nuisance"
  was true of one preference and false of a settings file that had silently stopped being
  written.
- **Encoding is preserved, not assumed** (`DocumentEncoding`). BOM detection is explicit
  rather than `StreamReader.CurrentEncoding`, because the write side has to name the same
  encoding back and "whatever StreamReader decided" is not a value that can be stored, tested
  or shown. UTF-32 LE is tested BEFORE UTF-16 LE — its mark starts with the UTF-16 LE one.
  The preamble is stripped by length, or the BOM decodes to a U+FEFF sitting at the head of
  the manuscript. A noteworthy encoding is stated in the status line on open.
- ⌘O/⌘S/⌘R were advertised in tooltips for a release and bound to nothing. `ShortcutHint`
  holds the modifier AND the label so the tooltip names the key the window listens for — the
  old copy hard-coded ⌘ on every platform. ⌘O goes through the same guard as the button.

## Review fixes (Phase 4, session F — 2026-08-07, second round)

Read "FIX THE SHAPE, NOT THE INSTANCE" above first; these are its worked examples.

- **THE SUITE MUST NOT TOUCH THE RUNNER'S DATA.** `SettingsStore.DirectoryOverride` (also
  honouring `DESLOPIFY_SETTINGS_DIR`) and `ApiKeyStore.UseKeychainOverride` exist for this,
  and `TestStorageIsolation` sets both from a `[ModuleInitializer]` — before the first test,
  and impossible for a new test class to forget, which a fixture or a base class is not.
  `SettingsIsolationTests` is the enforcement half: it fingerprints the production
  settings.json at start of run and fails if it ever changes.
  - `ProductionDirectory` is separate from `DirectoryPath` so tests asserting the PLATFORM
    convention still have something true to assert. Same for `ApiKeyStore.PlatformIsSecure`
    vs `IsSecure` — otherwise those tests would silently start asserting the override.
  - The keychain is not a directory, so redirecting the settings root does not cover it.
    That is exactly the "shape next door" the first round would have missed.
- **`MarkClean` takes what was WRITTEN and re-derives IsDirty from the CURRENT buffer.**
  Every caller passes a snapshot captured before an await, and the writer types throughout.
  Clearing unconditionally meant a save begun at keystroke 100 declared the buffer clean at
  keystroke 140 — and close then discarded those forty without asking.
- **Every value captured before an await is now re-checked after it.** `LoadDocumentAsync`
  checks its token before `MarkClean`, and again before applying the sidecar (disk IO, during
  which another document can take the buffer — applying it then hides findings in the OTHER
  document and writes them into ITS sidecar). Same in `ImportDocxAsync`, `OpenExampleAsync`,
  `SaveDocumentAsync`, and `MainViewModel.AnalyzeAsync`.
- **Background writes are tracked, not fired and forgotten.** `Persist()` records the task,
  `FlushPendingWritesAsync()` drains it, and closing waits. Changing a provider setting and
  quitting in the same second used to lose the change outright.
- `DismissalStore.SaveAsync` now serialises PER PATH (`ConcurrentDictionary<string,
  SemaphoreSlim>`) and writes temp-then-rename — the settings fix, finally carried next door.
  Per path rather than globally because two documents have no reason to wait for each other.
  The empty-collection delete is INSIDE the lock: outside it, a "nothing to save" call could
  remove a file a concurrent write had just produced.
- Test counts are gone from README, CONTRIBUTING, Directory.Build.props and SPEC. The CI
  badge is the only place that number is ever current. It had been wrong in all four.

## Theme, recent files and window layout (Phase 4, session H — SPEC §15 items 7 and 9)

- **THE PALETTE RESOLVES THE VARIANT ON EVERY CALL.** `CategoryPalette` now holds two hue
  tables and reads `Application.Current.ActualThemeVariant` per call, because a palette
  resolved once at startup survives a theme switch and goes on painting light hues on a dark
  page. The dark table is not the light one reused: at these alphas a mid-tone blue over
  near-black is the background.
- The bit that is easy to omit and hard to spot: **anything that CACHED a brush must be
  rebuilt.** `FindingRange` captures brush and pen when the highlight layer is built, so
  `ApplyTheme` calls `RebuildHighlights()` and invalidates every `CategorySwatch`. Swatches
  are worse than the editor here — a key still showing the old theme's tints beside the new
  theme's highlights actively misidentifies categories.
- Consequence for TESTS: any assertion about colour must NAME its variant
  (`PenFor(rule, suppressed, variant)`). Two legibility tests started failing the moment the
  palette became ambient, because a theme test running in parallel changed the answer between
  two calls in the same assertion. The variant-taking overloads exist for that.
  `The_legend_swatch_uses_the_same_stroke_the_editor_draws` now runs over both variants and
  lives in `ThemeAndRecentFilesTests`.
- **Recent files open through `OpenDocumentAsync`, never `LoadDocumentAsync`.** This is the
  call site the session-E notes predicted: the guarded public method exists so a future
  recent-files entry inherits the unsaved-work dialog. A menu built by XAML binding would
  have made the distinction invisible, which is why the menu is assembled in code
  (`RebuildRecentFilesMenu`) with a hand-written handler.
  - A missing path is checked BEFORE the guard. Asking the writer whether to discard their
    work and then failing to open anything is the worst of both; the entry is dropped and
    named in the status bar instead.
  - "Clear recent files" is not a nicety. The list records manuscript paths — working titles,
    clients, pen names — in plain text, and a tool that promises the prose stays local should
    not keep an unerasable index of it.
- **A restored window position is validated against the screens actually attached**
  (`WindowPlacement`, a pure function over rectangles so the case is testable without a second
  monitor). Undock a laptop and a blindly restored x=2400 opens the window where nobody can
  see it — indistinguishable, from the user's side, from the app failing to launch. The
  threshold is 25% visible, not "fully contained": a window deliberately nudged off an edge is
  something the user did on purpose.
  - Geometry is captured from the RESTORE bounds when maximised, or un-maximising lands on a
    window the size of the display.
  - Layout saves are debounced (a drag raises hundreds of events) and `CaptureLayoutForShutdown`
    runs before the close fast-path check, so a resize followed immediately by quitting becomes
    a tracked write the close waits on. Everything goes through `Persist` — no new
    fire-and-forget path.
- Tests that assert on PERSISTED state must first write a known settings file. Windows that
  never called `LoadSettingsAsync` still SAVE settings, so a round-trip assertion otherwise
  counts whatever the previous test left behind. This surfaced as a Release-only failure.

## macOS identity notes (Phase 4, session D)

- TWO separate things name the app on macOS and they are not the same setting. The menu bar
  title comes from **`Application.Name`** (Avalonia's default is the literal "Avalonia
  Application"), NOT from CFBundleName — the bundle already said `Deslopify` while the menu
  bar still said Avalonia. CFBundleName is what Finder/Dock/notarization read. Both are set,
  and `AppIdentityTests` asserts they agree, because fixing one and not the other looks fixed
  from wherever you happen to be looking.
- CFBundleName stays SHORT (`Deslopify`, ≤15 chars — macOS truncates the app menu title);
  the full `Deslopify Editor` goes in CFBundleDisplayName and in the About box.
- Supplying ANY `NativeMenu` on the Application replaces Avalonia's default app menu, whose
  sole item is "About Avalonia" pointing at Avalonia's own about box. macOS still adds
  Services/Hide/Show All/Quit around ours, verified on the built bundle — so our menu holds
  one item and nothing needs re-implementing. (Quit reads "Quit", not "Quit Deslopify":
  that string is inside Avalonia's native menu code, not ours.)
- `Application.Name` is set in `App.Initialize()` and it takes: Avalonia.Native reads it
  after `Initialize()` runs, at the same point it installs the menu exporter.
- VERSION HAS EXACTLY ONE HOME: `<Version>` in Directory.Build.props. The assembly carries
  it, `AppInfo` reads it back out for the About box, and the bundle script asks MSBuild
  (`dotnet msbuild -getProperty:Version`) for the plist. It previously came from
  `git describe`, and with no tags in the repo that put a *commit hash* through a sed strip:
  the shipped bundle claimed to be version "2". The script now REFUSES to build if the value
  isn't `N[.N[.N]]` rather than falling back to a placeholder that would ship as the version.
- CFBundleVersion == CFBundleShortVersionString on purpose. Only the App Store requires the
  build number to increment, and inventing a second number here would put a version in the
  bundle that nothing in the repo states.
- The commit reaches the About box as build metadata, not as the version: the script passes
  `-p:SourceRevisionId` to publish, .NET appends it to `AssemblyInformationalVersion`, and
  `AppInfo` splits on `+`. A dirty tree says `-dirty`. A `dotnet run` build has no revision
  and shows none rather than guessing.
- NONE OF THIS RENDERS UNDER `dotnet run` — the menu bar belongs to the bundle. Verify by
  rebuilding `dist/Deslopify.app` and launching it. The headless tests can assert the menu
  MODEL (`NativeMenu.GetMenu(Application.Current)`) but never what macOS drew; that was
  checked by hand against the real bundle, including reading the menu back through
  System Events.

## Usability pass notes (Phase 4, session C — SPEC §8.5–§8.6)

- "Provider configured" is a NEW persisted fact (`llmConfigured`), not something derivable:
  the defaults carry a plausible LM Studio URL, so `LlmService.IsConfigured` is true before
  the user has opened Settings once. Set by `LlmSettingsViewModel.Publish()` (already guarded
  against firing during load) and by Test connection. Migration is deliberate and asymmetric:
  NO settings file → false (a genuine first run); file present, key absent → TRUE, because
  removing AI tabs that worked yesterday on the strength of a guess is the worse error.
- SETUP vs TROUBLESHOOTING is the whole gate. Only "no provider chosen" disables anything.
  A provider that is unreachable (Ollama down) or signed out (expired CLI) stays ENABLED so
  the call fails with the message the Phase 3 probe already produces. Collapsing those into
  "disabled" would hide the only diagnosis the app has.
- The AI tabs stay SELECTABLE while unavailable — dimmed label, hollow ◇ glyph, tooltip —
  because a greyed tab you cannot open never says why. Each opens to an empty state that
  names the feature, says it needs a provider, and offers its own Settings button; the
  feature's action button is never overloaded to mean two things. The empty state is the
  best advertisement these features have, so it is written as copy, not as an error.
- The inspector strip is TWO SEMANTIC ROWS, not a wrap: `InspectorTabPanel` (BreakAfter=3)
  puts Rule/Findings/Settings on row one, as equal cells of a segmented control, and the three
  AI tabs on row two as pills, so the break IS the offline/AI boundary. A `WrapPanel` gave two
  rows too, but the break landed wherever the width ran out — it looked like a grouping and
  would have stopped being one on the next rename or splitter drag. The pills wrap within
  their own row, so narrowing spills rather than clips. The inspector defaults to 420.
  - Row two is named by a visible "AI" label (`AiRowLabel`) laid over the space the panel
    reserves for it, NOT painted by the panel: `Panel.Render` is sealed in Avalonia. The pills
    therefore read "Sentence / Sweep / Chapter"; their accessible names keep the "AI:" prefix.
    They dim together because each header binds the same `LlmAvailable`.
  - It is still a `TabControl`, restyled by a template in `MainWindow`'s `Window.Styles`, so
    tab-switching code and tests did not change.
- THE STRIP HAS TWO ORTHOGONAL GROUPINGS, and the layout commits to only one of them.
  By COST: Rule/Findings/Settings work offline, the three AI tabs need a provider — this is
  what the rows encode, because it is what a first-run user needs to know before they press
  anything. By SCOPE: Rule and AI: Sentence act on the SELECTED FINDING, while Findings,
  AI: Sweep and AI: Chapter act on the WHOLE DOCUMENT. The scope grouping is equally real and
  currently invisible; anyone reworking this layout will rediscover it and should know it was
  seen and consciously not encoded, rather than missed.
- The example (`Assets/example-chapter.md`, embedded) is ENGINEERED, and `ExampleDocumentTests`
  asserts what it must demonstrate: ~800 words, ≥15 findings over ≥4 categories, patterns
  present but BELOW gate (the "density not presence" lesson, visible via Show below-threshold),
  exactly one ungated provenance tell firing on a single occurrence, and fewer than half the
  rules firing so it is not a caricature. SDI lands ~30. Never use corpus text here.
- The governing constraint on the example is **percentage of characters highlighted**, not
  finding count: `Highlights_read_as_spot_flags_rather_than_a_wash` caps it at 15% (it sits
  at ~12.7%). A floor with no ceiling let it drift to 22.8% — a wash in which nothing is
  signal, teaching first-time users "this flags everything". Count is the wrong unit because
  SPAN LENGTH is what inks a page: `gen.rule-of-three` once cost 221 highlighted characters
  across four matches (a quarter of all the ink) while `gen.ai-vocabulary-tier1` costs six.
  When retuning, trade long-span rules for short-span ones to hold the SDI — do not just
  delete findings.
- The unsaved-dismissal banner shows for an imported .docx from the moment it opens, but for
  any other pathless buffer (a paste, the sample) only once dismissals EXIST. Warning about
  the loss of nothing on the first thing a new user opens is how banners get ignored.
  There is also a close-time confirmation — the banner covers the twenty minutes of work,
  the dialog covers the second that ends it.
- Category is carried by hue AND underline stroke (`CategoryPalette.PenFor`), never hue
  alone. Dash pattern and thickness vary in pairs, asserted distinct by test, so greyscale
  and colour blindness keep the distinction.
- The legend (`CategorySwatch`, in the rule tree's category nodes and on every Findings row)
  renders through `CategoryPalette.SwatchPenFor`/`SwatchBrushFor`, which delegate to the same
  `PenFor`/`BrushFor` the editor draws with. A test asserts swatch and editor agree on colour,
  thickness and dash pattern: a key that describes something the renderer no longer does is
  worse than no key. Swatches answer at Minor severity so they stand for the category rather
  than for one rule.
- The category chip bar under the manuscript (`LegendStrip`, "the legend") is a CONTROL, not a
  key: it lists only the categories the current document contains, and clicking a chip toggles
  that category through `RuleTree.SetCategoryEnabled` — the same rule enablement the tree and
  the presets write, so a preset applied afterwards is reflected in it and vice versa
  (`CategoryLegendTests`). There is deliberately no second store of "which categories are on".
  - Each entry shows a VISIBLE count and a TOTAL, differentiated only when they differ:
    "Narration 13" while everything is shown, "Narration 0 of 13" once it is not. The visible
    counts SUM to the score card's finding count — asserted by
    `Visible_counts_sum_to_the_status_bar_finding_count` — which is the property that lets a
    reader reconcile the two numbers. Before this they disagreed unexplainably: the finding total
    counted what the filter left, the legend counted everything. The total stays because
    hiding a category must still say what hiding it cost.
  - Document-level findings are excluded from the legend entirely: it is a key to the
    HIGHLIGHT layer, and those score without ever marking the text (§4.1). That exclusion is
    also what makes the sum hold, since the score card counts the same way.
  - A hidden category is drawn as OFF, not dimmer: `CategorySwatch.IsHidden` drops the fill
    and drains the stroke to grey (keeping the dash pattern, so the category stays
    identifiable), and the label is struck through and italic. Opacity alone was tried and
    verified by eye against the real bundle — among seven pastel swatches a faded pastel reads
    as "fewer findings" or a hover state. Categorical signals also survive greyscale.
  - `RuleTree.CategoryState` reads the RULES, not the category checkbox. The checkbox is a
    derived value refreshed on demand, and trusting it made the legend disagree with the tree
    the moment one rule was toggled by hand. `RefreshGroupStates()` now re-derives those
    checkboxes on every filter pass, which also fixes a pre-existing staleness in Settings.
  - Collapsed state persists (`legendCollapsed`), and the chips sit in a `MaxHeight="76"`
    two-row scroller so the bar can never eat the editor's height.
- The Findings list and the highlights are ONE dataset in two views, and selection has always
  run both ways; `FindingsViewHint` is the sentence that says so, because nothing on screen
  did. A selected finding is outlined in its own category colour, 2px, by `FindingRenderer`.
- The score reads "Slop density", not "SDI": the acronym is jargon until the "What is this?"
  popup has defined it, and the score card is where a first-time user meets the number.

## Visual redesign notes (Dec 2026)

Wherever an older note above says "status bar", the bar is gone. The score, word and finding
counts and the not-an-AI-detector caveat are in the SCORE CARD at the top of the inspector.
`StatusText` still exists, and appears as a message line under the window only when it says
something the card does not (`HasStatusNotice`) — a failure, a dropped recent file, the
encoding of a file just opened.

- **Colours, sizes and fonts live in `Themes/DeslopifyTheme.axaml`**, as Light/Dark
  dictionaries read with `DynamicResource`; styles are opt-in by `ds-*` class. No hard-coded
  colours in XAML, and category colours come only from `CategoryPalette`.
- The accent is set through `FluentTheme.Palettes` in `App.axaml`. Overriding
  `SystemAccentColor` in the theme file never reached CheckBox or ToggleSwitch.
- **A control that paints from `CategoryPalette` must be added to `RefreshThemedVisuals`** or
  it keeps the old variant's colours after a theme switch. Today: `CategorySwatch`,
  `CategoryBar` (the stacked bar) and `CategoryWash` (the "This instance" tint).
- **Fonts are bundled** (`Assets/Fonts`, Plus Jakarta Sans and Literata, SIL OFL, credited in
  `NOTICE`). A font that fails to load falls back silently and headless drawing fakes
  typefaces, so `BundledFontTests` reads the shipped files and checks family, weights and
  licence against what the theme names.
- **Headless layout is not real layout.** The headless font is about 1em per character, so
  leave layout assertions room, and judge appearance on the rebuilt bundle in both themes.
- A panel used as a `TabItem` header was not re-arranged when its text changed size (the
  finding count drew with zero width). The Findings header is a bound string for that reason.
- "Ask AI" on the Rule card only selects AI: Sentence. It must never send (SPEC §9.4).

## Chapter review notes (Phase 4, session B — SPEC §9.5)

- The eight §6.3 items are DATA, like rules: `DiscourseItem` + `RulePack.Discourse` +
  `DiscourseChecklist.From(packs)`. A ninth item is a `fiction.json` edit, enforced by
  `A_ninth_item_loads_with_no_code_change`. The schema now REQUIRES id/name/prompt with
  `additionalProperties:false`; packs with no `discourse` section (general.json) are normal
  and yield an empty list, never null.
- This is the ONLY feature that transmits the whole manuscript. The Chapter tab therefore
  publishes what would be sent — live word/character count of the CURRENT buffer, provider,
  model, LOCAL/REMOTE badge — continuously, not on press. Local sends have no confirm on
  purpose (iteration cost with zero privacy gain); REMOTE sends confirm EVERY time, naming
  provider and word count. No "don't ask again": these runs are slow and paid, so nobody
  presses through ten of them, and a remembered answer would only buy click-through
  blindness. A view model with no confirmer REFUSES a remote send rather than sending it
  unconfirmed.
- The report's voice is a constraint, not a preference: observations and questions, never
  verdicts, and NEVER a provenance claim. The research reports prevalence differences, not
  signatures — 77% vs 52% means most human-written stories state the lesson too — so a flag
  means "you made a common choice". Enforced at the prompt
  (`The_system_prompt_forbids_verdicts_and_provenance_claims`) and by the response contract
  having no verdict/score/confidence field. Model output is NOT filtered or rewritten if it
  strays; the UI carries a standing note instead. Rewriting the model's words to look
  compliant would be the worse lie.
- `disc.density-relevance-tone` is the one shipped item phrased as "Rate the chapter on…"
  rather than a question. It is left as it stands — §6.3 data is not rewritten from the app
  side — and the test asserts the union (asks a question OR asks for a passage).
- `ILlmProvider.CompleteRawAsync` is the shared transport; the per-finding path is now one
  caller of it. Prompt and parser differ per feature, timeouts and error mapping do not.
  Chapter reviews floor the timeout at `LlmService.ChapterReviewMinimumTimeout` (15 min),
  which is why the provider's clamp ceiling is 3600s and not the Settings spinner's 600.
- Parser distinction that matters: an explicit `"observations": []` is an ANSWER ("read it,
  nothing to raise"), while elements that parse but yield no text are a FAILURE carrying the
  raw response. Silence about a failure would be indistinguishable from a clean chapter.
  An observation under an unknown item id is SHOWN and labelled, never dropped.
- "Considered — keeping" is the dismissal equivalent. Key is
  `(itemId, fingerprint(first citation))` — the observation's own wording is model-generated
  and differs every run, so it cannot be the identity. Consequence, and it is correct: a
  re-run citing DIFFERENT prose under the same item arrives unmarked, because it is a note
  about prose the writer has not weighed. Stored in the same sidecar as dismissals
  (`version: 2`, `discourseKept`); the two are saved TOGETHER because saving one alone
  deletes the other.
- Pressing Send DROPS the previous report, at the point the send is committed — not at the
  top of `RunAsync`, so a declined remote confirmation (which sends nothing) destroys
  nothing. A report left on screen through a run reads as the answer arriving, and after a
  provider switch it is the OLD model's answer under the new model's progress line.
- FIRST FEATURE IN THE PROJECT WHOSE OUTPUT IS NOT MACHINE-VERIFIABLE. `DiscourseReviewTests`
  covers plumbing only — prompt assembly, parsing, errors, cancellation, staleness,
  annotations, no-implicit-calls. There is deliberately NO test asserting report QUALITY:
  no fixture can say "this observation about theme is correct", and one pretending to would
  test the fixture author's taste while looking like coverage. Quality is checked by running
  it on real chapters and reading the output. Do not "fix" that gap by inventing assertions.

## App polish notes (Phase 4, session A)

- Filter presets: BUILT-INS NAME CATEGORIES, user presets pin rule ids. That asymmetry is
  the whole design — a built-in resolves against the loaded packs so a rule added later
  joins the right pass by itself, while a hand-built pass is a snapshot of intent and must
  not absorb rules the writer never chose. Only user presets go in settings.json; a stored
  preset whose name collides with a built-in is dropped on load rather than shadowing it.
- `AnalysisService.AnalyzeAsync` is `virtual` solely so `FilterPresetTests` can count engine
  runs and prove applying six presets leaves the count at 1. Don't seal it again.
- `.docx` import reads ONLY `word/document.xml` and appends ONLY from `w:t` leaves. Both are
  structural: the first excludes headers/footers/footnotes/endnotes/comments by what we
  open, the second is the `html_to_text` leaf-block discipline by construction. `w:delText`
  and `w:instrText` are never `w:t`, so tracked deletions and field codes drop out for free.
- `mc:AlternateContent` is the double-count bug in a new hat — `mc:Choice` and `mc:Fallback`
  carry the SAME content, so exactly one branch is walked. Fixture `alternate-content` fails
  if that branch is removed.
- Paragraphs join with a BLANK line, never `\n`: `TextSegmenter` defines a paragraph as a
  maximal run of non-blank lines, so a single newline fuses a manuscript into one paragraph
  and silently wrecks `paragraph-punch`, `name-echo` and `repeated-opener`.
- `.docx` import is READ-ONLY by construction: `FilePath` stays null, which is what forces
  Save through the picker. Consequence: dismissals on an imported .docx aren't persisted
  until it's saved as .txt/.md, because the sidecar keys off `FilePath`.
- Docx fixtures are committed XML parts zipped at test time (`DocxFixture`), not binary
  .docx blobs, so what a test asserts is readable next to the markup that produced it.
  Real-Word quirks are NOT covered by them — only by opening an actual manuscript.
- `scripts/make-app-bundle.sh` ad-hoc signs the finished BUNDLE, not just the inner
  binaries; that is what makes it launch on Apple Silicon. Host arch by default, `--rid` for
  anything else. It is a local launcher, not a release pipeline.

## Calibration notes (Phase 4)

- Thresholds are MEASURED, not guessed. Do not hand-edit `frequency` or
  `saturationDensity` in the packs — change the policy in
  `tools/Deslopify.Calibration/Recommend.cs` and re-run, or the packs silently stop
  matching `docs/calibration.md`. `dotnet run --project tools/Deslopify.Calibration -c
  Release` against the calibrated packs must recommend **0 changes**; that is the cheapest
  check that report and packs still agree.
- The corpus is gitignored and re-fetchable (`tools/corpus/fetch_corpus.py --all`,
  ~3 min). `--verify` re-checks SHA-256s against the committed `corpus-lock.json`.
  NEVER commit corpus text, and never generate prose to calibrate against — a threshold
  fitted to synthetic text measures the generator.
- Provenance tells (`gen.model-disclaimers`, `gen.placeholder-text`, `gen.sycophancy`,
  `gen.curly-artifacts`, `gen.inline-header-lists`) must NEVER be gated and carry
  saturation 0.3 so one occurrence pins the rule. Their corpus p90 is 0, so a mechanical
  "gate = p90" would suppress the most conclusive finding the tool makes.
  `ProvenanceRuleGatingTests` enforces both halves.
- Structural analyzers are never frequency-gated — they threshold internally. The one
  exception is `gen.rule-of-three`, which is structural but has no threshold parameter,
  so it is gated like a regex rule.
- THREE corpora, and the two human tiers must stay SEPARATE. Gates come from the MODERN
  tier (the register the tool serves); Gutenberg is kept for the era comparison; StoryScope
  sets saturation. Merging the human tiers would destroy the era signal and re-import
  Victorian punctuation habits into the gates.
- `html_to_text` must take only LEAF blocks. Counting a <div> AND its child <p>s emitted
  every doubled work twice; six fetched sources shipped inflated before this was caught.
- Warbreaker is a MANUAL source (`manual` array in modern_manifest.json): not fetchable, so
  `--all` no longer reproduces the whole corpus and the script says so on every run. It is
  a pre-copyedit draft — barred from punctuation rules, and it may never be the sole basis
  for promoting a rule (enforced by evaluating promotion on the draft-free corpus too).
- Modern-tier fetching has three non-negotiables (`tools/corpus/fetch_corpus.py`):
  licenses are VERIFIED at fetch time and the found string recorded (never trusted from
  `docs/corpus-sources.md`, which can go stale); a work that can't be fetched is reported
  by name, NEVER substituted; and **no PDF** — extraction mangles dashes, quotes, ligatures
  and running heads, so a punctuation threshold from PDF measures the extractor.
- Per-author cap is 15%, solved to a fixed point, sampling chunks at random across all of
  an author's works. Use `AuthorBalance.StableHash`, never `string.GetHashCode()` — .NET
  randomises string hashing per process, which silently resampled the corpus between runs.
- Every gate is also computed AUTHOR-WEIGHTED (each author once). Divergence means the
  number is one writer's tic — `gen.em-dash-density` is pooled 8.67 vs author-weighted
  5.00, which is why it stays provisional despite having modern data.
- A rule is only promoted off provisional if the modern corpus actually EXERCISES it
  (p90 > 0), plus ≥3 authors and ≥300k words. A p90 of 0 means the gate came from the
  rare-rule fallback, so there is nothing to promote on — silence is not support.
- 13 rules remain **provisional**. `fic.body-parts-acting`, `fic.emotion-narration` and
  `fic.dialogue-beats-stock` are PINNED there: romance/thriller are absent from any CC
  corpus and are the densest legitimate users of those beats. Do not promote them on
  corpus evidence alone.
- SETTLED policy (docs/calibration.md §21 → §24, 2026-08-01): the gate is the POOLED modern
  p90 even when the author-weighted check flags the rule as one writer's tic. The
  author-weighted alternative was REJECTED. Evidence is thin and recorded as such: two
  held-out chapters by one author, both landing in the decisive band for
  `fic.dialogue-beats-stock` (1.5 and 2.9, between the 1.43 author-weighted candidate and
  the shipped 3.0 gate) and correctly suppressed there; `fic.participial-tail` scored 0 in
  both, so it is NO evidence, not support. Don't reopen this without more authors.
- WATCH: `fic.dialogue-beats-stock` at a 3.0 gate sits ~0.1 above known-good prose. If it
  fires on prose the author considers fine, that means the gate is marginally TIGHT — do not
  read a first-fire on accepted prose as the rule working.

## LLM notes (Phase 3)

- The Claude CLI reports its own failures in the JSON envelope on stdout AND exits non-zero.
  Read the ENVELOPE FIRST (`FailureMessage`): trusting the exit code produced "exited with 1"
  plus a wall of JSON truncated before `result`, so an expired plan session — the commonest
  failure — was indistinguishable from anything else, in all three CLI-backed features.
- `claude --version` exits 0 with an EXPIRED token, so the probe also makes a one-word real
  call. A "Ready" that isn't ready is worse than a slow Test connection (SPEC §9.2 asks for
  presence *and* auth).
- An app launched from Finder inherits the launcher's PATH, not a login shell's, so a
  `claude` in `~/.local/bin` can be invisible to the bundle while working in a terminal.
  Both the probe and the call say so by name rather than reporting a bare spawn failure.

- EVERY provider call is user-initiated: the Analyze button, the Batch button, and
  Settings' Test connection. Nothing calls on typing, analysis, selection, tab switch,
  or file open — `NoImplicitLlmCallsTests` drives all of those and asserts zero calls.
  Keep it that way; §9.4 is a privacy guarantee, not a preference.
- `LlmResponseParser` is deliberately forgiving of what small local models emit (markdown
  fences, prose around the JSON, trailing commas, array wrappers, verdict spellings).
  Unreadable output raises `LlmResponseFormatException` carrying the raw text — never a
  silent empty result. New failure shapes go in `tests/fixtures/llm/` as data.
- Rewrites replace the whole CONTAINING SENTENCE, not the flagged span: the prompt asks
  for sentence rewrites. The sentence is located through the finding's live `TextAnchor`,
  never `Finding.Start`, which is stale the moment the user types.
- Settings persistence is fragile by construction — property changes trigger saves. Loading
  MUST suppress saves (`MainWindow._suppressSaves`), or a half-applied state gets persisted
  over the user's config. Covered by `SettingsPersistenceTests`, which drive the whole
  file → load → view model → file round trip; view-model-only tests missed this bug.
- Presets supply their model/URL hint ONLY when nothing is remembered for that provider
  (`llmModelByProvider` in settings.json). Switching provider and back must not discard
  the user's model.
- API keys go to the macOS Keychain, never to settings.json (asserted by a test that
  serializes settings and searches for the key). Other platforms fall back to a plaintext
  file and say so in the UI.
- Run only ONE app instance while testing: several instances each write settings.json on
  their own events and will clobber each other.

## App notes (Phase 2)

- `App.axaml` MUST keep the AvaloniaEdit `StyleInclude`. Without it `TextEditor` has no
  control template: it renders nothing and silently swallows every keystroke. Regression
  test: `EditorInputTests.Clicking_the_editor_and_typing_inserts_text`.
- Rule filtering and dismissal are DISPLAY-side. Analysis always runs every loaded rule;
  toggling a rule re-filters findings and rescores via
  `SlopScoreCalculator.Compute(findings, rules, wordCount)` — it never re-runs analysis.
- Dismissal identity is `(ruleId, matchedText, occurrenceIndex)`, never offsets, so it
  survives editing. Sidecar: `<document>.deslop.json` (§10); deleting it loses only dismissals.
- View models hold no Avalonia types; `MainWindow.axaml.cs` is plumbing. Headless UI tests
  use xunit **v3** (Avalonia.Headless.XUnit 12.x requires it) while Core tests use xunit v2.

## Architecture rules (non-negotiable)

- `src/Deslopify.Core` and `src/Deslopify.Llm` must have ZERO Avalonia/UI dependencies.
- Rules are DATA (JSON packs in `src/rulepacks/`), validated against a JSON Schema.
  Adding a rule must never require recompiling. Structural analyzers (C# code) are the
  only exception and are referenced from JSON by ID (SPEC §4.1).
- `Analyze(text, ruleSet)` is a pure function: deterministic, same input → same output.
- Every rule's JSON must include the full `doc` block (summary, why, whenItsFine,
  fixes, examples) — `whenItsFine` is mandatory (SPEC §5).
- All regexes compiled with a match timeout; fuzz test that random input never hangs.

## Source material

`reference/README.md` lists the five primary sources for rule content with links and
licences — they are NOT committed and `reference/*` is gitignored, because several licences
permit reading but not redistribution. Fetch them locally to work on the rule catalogue.
SPEC §6 maps which rules come from which source; `NOTICE` carries the attribution.

## Conventions

- .NET 10, `LangVersion=latest`, nullable enabled, xUnit for tests.
- Performance budget: full analysis of 15k words < 250 ms (SPEC §4.2).
- Commit style: short imperative subject lines.
- Do not touch `spikes/` — historical record.
