# Poster, Command panel and Math Plane 2D / 3D

Phase 1 of the Fracturing Fog UI redesign. Boards 29, 30, 31, 32, 33, 34 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2085](https://github.com/AloneButUnsober/FracturingFog/issues/2085) | Poster — merge Poster Print and Poster Preview |
| [#2086](https://github.com/AloneButUnsober/FracturingFog/issues/2086) | Command panel — search, set-only filter, clickable preview, paste-to-parse |
| [#2087](https://github.com/AloneButUnsober/FracturingFog/issues/2087) | Math Plane 2D — Math Studio workspace (ease of use) |
| [#2088](https://github.com/AloneButUnsober/FracturingFog/issues/2088) | Math Plane 3D — transform presets, view cube, My scenes + Script parity |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- Poster Print and Poster Preview (Ctrl+Shift+P) become one form. The real preview render stays manual (by design); only a framing overlay updates live. #529 is folded into #2085.
- Mode labels: Aspect → "Fill (crop)", View → "Show more", Letterbox → "Fit with bars" (enum values unchanged).
- Command panel: search across ~200 catalog flags, Set-only filter, typing a value includes the flag, clickable command tokens, Parse pasted.
- Math Plane: the goal is "as easy to use as possible" — tools on the render, one number box per coordinate, transform presets with one slider, grouped demos, a Start tab.
- Math Plane 3D gets the My scenes and Script features 2D already has.

## Boards

### 29 · Audit — Poster Print, Command, Math Plane 2D / 3D

![29 · Audit — Poster Print, Command, Math Plane 2D / 3D](images/29-LastFormsAudit.png)

Source: `source/LastFormsAudit.dc.html`

### 30 · Poster — Poster Print + Poster Preview merged

![30 · Poster — Poster Print + Poster Preview merged](images/30-PosterPrint.png)

Source: `source/PosterPrint.dc.html`

### 31 · Command — search, set-only filter, clickable command

![31 · Command — search, set-only filter, clickable command](images/31-CommandBuilder.png)

Source: `source/CommandBuilder.dc.html`

### 32 · Math Studio 2D — tools on the render, tabbed panel

![32 · Math Studio 2D — tools on the render, tabbed panel](images/32-MathPlane.png)

Source: `source/MathPlane.dc.html`

### 33 · Math Studio 3D — transform presets, view cube, script

![33 · Math Studio 3D — transform presets, view cube, script](images/33-MathPlane3D.png)

Source: `source/MathPlane3D.dc.html`

### 34 · Math Plane — ease-of-use patterns + compact

![34 · Math Plane — ease-of-use patterns + compact](images/34-MathEasy.png)

Source: `source/MathEasy.dc.html`

## Avalonia implementation notes (from the canvas)

### Avalonia notes — Poster Print & Command

- Merge Poster Print (AvaloniaDialogs.ShowPosterAsync) and Poster Preview (Ctrl+Shift+P, AvaloniaShellBootstrap.ShowPosterPreviewWindow, #511 A / #520) into one PosterView.axaml + VM. Ctrl+Shift+P and the menu both open it; one Save path.
- Keep the preview's rule: the real render runs only on ⟳ Render preview (CreatePosterRequest → PosterRenderer.RenderToPixels, size capped). What updates live is a cheap overlay: paper outline, screen frame and darkened bands, from the PosterAspectMode maths that the Ctrl+Shift+F guide (#511 C) already uses. A "settings changed" chip marks a stale preview.
- Pass the chosen Maintain mode into the preview request (today it isn't passed), so the preview matches the print.
- Labels: Aspect → "Fill (crop)", View → "Show more", Letterbox → "Fit with bars". Enum values stay; only the UI text changes.
- Paper presets are a static list (ISO A-series, US sizes, plus the existing screen Definitions). W/H are NumericUpDown with unit conversion; Portrait/Landscape swaps W and H, so the Portrait checkbox goes.
- Batch parity: if Maintain mode or a named watermark has no flag, add them via BatchFlags → BatchOptions → BatchRenderer → BatchFlagCatalog, or report a DetectGaps gap. "Copy as command" seeds the Command panel.
- Command: an AutoCompleteBox / TextBox filter over BatchFlagCatalog.All (name, aliases, help, choices). "Set only" = Rows.Where(IsSelected). Setting a value sets IsSelected; ⟲ clears it.
- The command preview becomes a SelectableTextBlock with Run/Inline tokens (or AvaloniaEdit read-only) and a hit-test token → row map. "Parse pasted" uses the existing parse round-trip.
- Group nav is a ListBox bound to Groups (IsVisible, Summary). Rows go into one virtualised ItemsRepeater, grouped by headers.
- Docked = three columns; compact (Control Center ≤ 425 px) keeps today's single column but adds search + set-only.

### Avalonia notes — Math Plane 2D / 3D

- A "Math Studio" workspace (WorkspaceLayoutLibrary): docked render + a tabbed panel. The panel keeps its Control Center section form, compact, with a ‹ section › switcher.
- Tabs: Start · Objects · Transform · Explore (2D only: complex map, phase, probe, orbit, cobweb, backdrop) · Display. Scene text goes in ⋯ > Edit scene text.
- On-render tool strip (Select, Pan/Orbit, Point, Vector, …) is an overlay on the render host; a tool replaces the "Edit on the render" checkbox. Esc goes back to Select.
- Objects: ListBox with drag-reorder (replaces Up/Down), eye toggle, colour swatch. Properties use one NumericUpDown per coordinate, generated from the selected kind; they write back into the same scene text the parser reads today.
- Expressions: a TextBox with inline validation from the existing plot-language parser; chips insert at the caret; Examples = the starter expressions each "+ kind" uses today.
- Transform presets build M from one or two sliders (θ, k, s). Editing a cell switches to Custom. 2D adds draggable î / ĵ handles.
- 3D parity: add My scenes (MathPlaneSceneStore-style) and the Script timeline; add a view cube with Front / Side / Top / Iso camera presets via MathPlane3DCamera; move axis-lock from Alt-only to a visible segmented control.
- Fractal objects: the "KEY=VALUE" box becomes the family's param template from the Params redesign (ParamsFormRegistry), still saved as KEY=VALUE.
- Demos: grouped list (topic headers are new metadata on the presets) with the existing DemoIdea text. Opening one pushes the current scene onto undo.
- Scripted editing: a drag at t > 0 adds a step at the playhead (today: canvas editing only at 0 s) — needs MathPlaneScript design.

## As built — Command panel (#2086)

- **Pure pieces in Abstractions/Cli.** `CommandLineSplitter` is the inverse of
  `ShellQuoting` for PowerShell, cmd and bash (round-trip tested with tricky values,
  full exe paths and saved scripts); `BatchProgressLine` reads `ConsoleProgress`'s
  line into fraction, frame n/N and ETA. Quoting sources:
  Docs/Resources-Bibliography.md#shell-quoting.
- **VM** (`CommandBuilderViewModel`): `FlagSearch` (name, aliases, help, choices,
  value hint), `SetOnly` (keeps rows set when the filter went on, so a row never
  vanishes mid-edit), `FlagItems` (group headers + rows, one flat list),
  `CommandTokens` (flag + value per token, shell-quoted; `JumpTo` clears a filter
  hiding the row and raises `JumpRequested`), `Checks` (parser error, unmet needs /
  conflicts / value notes with a fix or Show, placeholder output, quoted --param,
  parked flags), `LoadCommandLine` (selected shell first, then the others; an
  unreadable paste changes nothing), `ModeItems` / `ShellItems` segments, and
  `ReadProgress` for the Run bar. The existing row API (`IsSelected`, `Value`,
  `Status`) is unchanged, so the #994–#999 tests still hold.
- **Fixes** come from the catalog only: a `Requires` target is added with its
  default (a switch as is; no default → added empty and focused), a
  `RequiresChoice` sets its first allowed value, a conflict offers to remove the
  row's own flag.
- **Layout.** One view; from 980 px the code-behind places Groups | Flags | Command
  in three columns sized to the host's viewport, narrower it stacks Header →
  Command → Flags with folding groups. Only the active list gets `ItemsSource`.
  The detached window opens at 1320 × 860; the docked header shows ⧉ Full size.
- **Not done:** saved "Recipes" (board's optional extra) — not built.
- **Batch parity:** no render-side change; the panel writes and reads the same
  arguments as before.

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
