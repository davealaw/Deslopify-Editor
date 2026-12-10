# Phase 0 Spike — Tech-Stack Proof of Concept

Throwaway-quality code. Proves the four exit criteria from SPEC.md §12 before any
real investment. Nothing here migrates to `src/` later.

## Run it

```
cd spikes/phase0/Phase0Spike
dotnet run
```

Requires the .NET 10 SDK. First run downloads Avalonia 12.1.1 + AvaloniaEdit 12.0.0
from NuGet. If restore fails on the Avalonia/AvaloniaEdit pairing, try dropping
`Avalonia` packages to `12.0.2` in `Phase0Spike.csproj` and report back.

## Exit criteria checklist

Work through these in the running app:

**(a) Decorations render**
- [ ] Colored highlights appear over slop patterns in the sample text (red = Tier-1
  vocabulary, orange = negative parallelism, blue = em-dashes, purple = body-part
  autonomy)
- [ ] Highlights wrap correctly across line breaks (resize the window to force rewrap)
- [ ] Scrolling doesn't smear or misplace highlights

**(b) Anchors survive edits**
- [ ] Type text *before* a highlight → highlight shifts right, still covering the same words
- [ ] Type *inside* a highlight → highlight grows to include typed text
- [ ] Delete text spanning a highlight → highlight dies gracefully (status bar shows
  "deleted-by-edit" count going up, no crash)
- [ ] Status bar offsets update live as you type

**(c) Click/hover drives the panel**
- [ ] Hovering a highlight shows its rule in the right panel with "(hover)"
- [ ] Clicking inside a highlight (caret placement) shows "(caret)"
- [ ] Clicking outside any highlight shows "No rule here"

**(d) Cross-platform**
- [ ] All of the above on macOS
- [ ] All of the above on Windows (when convenient — same repo, same command)

**Bonus:** press **Re-analyze** after heavy editing — highlights rebuild from the
current text (fresh regex pass + fresh anchors).

## What this proves for the real app

- `IBackgroundRenderer` + `BackgroundGeometryBuilder` = the highlight layer
- `TextAnchor` pairs = edit-stable findings between analysis runs
- `TextView.GetPosition` + caret events = the inspect interaction
- Avalonia 12 + AvaloniaEdit 12 + .NET 10 = viable pairing on target OSes

## Known spike shortcuts (fine here, not fine later)

- Rules are hard-coded regexes in `MainWindow.axaml.cs`, not JSON packs
- Analysis runs on the UI thread synchronously
- No severity styling, no dismissal, no filtering, no tooltips
