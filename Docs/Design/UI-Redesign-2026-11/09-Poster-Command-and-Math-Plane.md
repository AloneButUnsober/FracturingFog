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

## As built — Poster (#2085)

- **Files.**
  - Form: `UI.Avalonia/Views/PosterView.axaml` + `ViewModels/PosterViewModel.cs`. The preview pane and the mode
    thumbnails are one drawn control, `Controls/PosterFramingView.cs`.
  - Host: `AvaloniaShellBootstrap.ShowPosterForm` (modeless, single window; Poster, Ctrl+Shift+P and the menu all
    open it), `RenderPosterPreviewAsync` and `RenderPosterJobAsync`. That is the one Save path, and it keeps the
    old memory pre-flight and the cancel-by-clicking-Poster behaviour.
  - Removed: `AvaloniaDialogs.ShowPosterAsync` and the old preview window. #529 is folded in.
- **One set of maths.**
  - `Abstractions/Imaging/PosterFraming.cs` now holds `ViewZoomFactor` / `LetterboxInner` (#610). PosterRenderer
    forwards to them.
  - It adds `ScreenFrame`: where the on-screen view lands in the output, in output pixels. The overlay draws
    from it, and a test checks it against the complex spans the calculator renders.
  - `PosterRenderer.WithFraming` applies View / Letterbox to a request. `FractalRenderHost.CreatePosterRequest`
    and the batch both call it, so the preview, the poster and `--fit` agree.
  - The board said "the same maths as the Ctrl+Shift+F guide". That guide letterboxes an aspect on the screen;
    the form uses the export's own maths instead, so the frame is exact.
- **The preview carries the framing mode** (item 3). It renders the capped job with the same `PosterAspectMode`,
  turn and frame as the poster.
- **Portrait.** Portrait / Landscape swaps W and H. The old Portrait checkbox also turned the picture (#190), and
  that is kept as a separate **Turn the picture 90°** option (off by default), so a portrait sheet can show either
  a cropped or extended view, or the landscape view on its side.
- **Watermark.** The board's on/off checkbox was not built. The program line is mandatory
  (`WatermarkResolver`), so the row is the choice of top line plus Edit….
- **DPI is real now.**
  - `PosterRequest.Dpi` existed but nothing set it, and the PNG writer ignored it.
  - The form passes its DPI, and `ParallelPngWriter` writes a `pHYs` chunk (PNG 3rd ed. §11.3.4.3; bibliography
    `#png-spec-3`).
  - TIFF saved PNG data (pre-existing); fixed by #2211, which writes real LZW TIFF with the DPI.
- **Batch parity.**
  - New image flags: `--fit crop|more|bars`, `--fit-frame W,H`, `--rotate`, `--dpi N`, `--watermark-name NAME`
    (source: saved watermarks).
  - **Copy as command** = the live seed at the poster size, plus `PosterJob.BatchArgs()` (round-trip tested).
- **Paper sizes** are credited to Wikipedia *Paper size* (`#paper-sizes`). ISO 216, ANSI/ASME Y14.1 and the
  BT.2020 pixel counts are under *Citations awaiting verification*.
- **Not built:** saved print profiles (item 10, optional), and tiled rendering (#191; the memory warning points
  there).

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

## As built — Math Studio 2D (#2087)

- **Pure pieces in Abstractions/Models.** `MathPlaneMapBuilder` builds M from one
  slider (Rotate θ, Scale s, Shear k, Reflect in the line at θ, Projection onto the
  line at θ) and infers the preset back from a matrix (`Infer`, else Custom); the
  forms are the standard ones (bibliography `#wikipedia-transformation-matrix`, with the
  reflection checked directly) and the presentation follows Sanderson's *Essence of
  Linear Algebra* (`#sanderson-linear-transformations`). `MathPlaneStudioEdit` holds the card fields
  (one number per coordinate, a vector tail at 0, 0 drops `from`), Move / Duplicate,
  vertex add / remove, the domain toggle, the kind switch that keeps the text, the
  expression check (the plot-language parser plus `EquationErrorSpan` Did-you-mean)
  and Bounds / Fit. `MathPlanePresets.Topics` + `TopicOf` group the demos (kept
  outside the record, so a saved scene still equals its demo).
- **VM** (`MathPlaneSectionViewModel` partials): `.Tools` (Select, Pan, Point,
  Vector, Segment, Polyline; the drag read-out; Esc), `.Objects` (rows, property
  card updated in place so a focused box keeps its focus, expression drafts that are
  written only when they check out), `.Studio` (Start tab, open / undo stack,
  Transform presets, Save, Fit scene, `StudioRequested`). `CanvasEditing` is kept as
  "tool ≠ Pan" so the old API and tests still hold.
- **Views.** `MathPlanePanel` (header, five tabs or the ‹ section › switcher under
  560 px, scene text under ⋯) is shared by the Control Center section and the new
  `MathStudioView` window (`WindowRole.MathStudio`, saved with workspaces; opened by
  **Open Math Studio**). The studio is an `IDockedRenderClient`: docked, the mirror
  carries the tool strip, the Axes / Grid / Labels / Fit scene pills and the drag
  read-out (`FrameOverlay`), with the hint and `MathPlaneScriptStrip` under it.
  The c picker is the shared `ComplexPlanePicker` ("Pick on Mandelbrot…").
- **Deviations.**
  - The tool strip is not drawn on the main render window (its surface is a native
    child window that cannot carry Avalonia overlays, see #2067); outside the docked
    studio the tools sit above the panel's tabs. *Closed by #2472 (2026-12-29): since
    #2439 Avalonia draws the render, and the tools lie on it while the studio is open.
    Above the tabs only with the native window or no room.*
  - There is no built-in "Math Studio" workspace preset (the library holds user
    layouts only); the studio window is workspace-aware instead.
  - Scripted editing at the playhead (a drag at t > 0 adds a step) is not built:
    editing stays at 0 s, and the strip and tool hint say so.
- **Batch parity:** no new rendered state; card, tool and expression edits write the
  same `MathPlaneScene` text (`--param MathPlaneScene`, round-trip tested), and the
  Transform presets write `MathPlaneM11..M22`.

## As built — Math Studio 3D (#2088)

- **Pure pieces in Abstractions/Models.** `MathPlane3DMapBuilder` builds the 3×3 M
  from one slider: Rotate about x / y / z by θ (Wikipedia's basic 3D rotations,
  bibliography `#wikipedia-rotation-matrix`; θ = 90° gives the demos' quarter turns),
  Scale s, Shear k (FF's own 3D extension of the 2D shear), Reflect in the mirror
  with normal (sin θ, 0, cos θ) via I − 2NNᵀ (`#wikipedia-transformation-matrix`,
  Examples in 3 dimensions), and KIFS fold (s times the Sierpinski fold matrix), with
  the formula shown under the slider and `Infer` reading a matrix back (else Custom).
  `MathPlane3DCamera.PresetAngles` gives the view cube's Front / Back / Side / −x /
  Top / −z / Iso orbit angles; `MathPlane3DFrame` boxes objects after the map and
  fits the box in the 45° view (F). `MathPlane3DPresets.Topics` + `TopicOf` group the
  13 demos (Rotations, Folds and scales, Surfaces, Fractal steps), kept outside the
  record as in 2D. `MathPlane3DPreset` gained the camera target (default 0, so the
  demos and their `--param` lists are unchanged) and `Capture`; `MathPlane3DSceneStore`
  is the 3D My scenes store (`mathplane3dscenes.json`, tolerant load, ImportedJson
  safeguard, clash-renaming import), the twin of `MathPlaneSceneStore`.
- **VM** (`MathPlane3DSectionViewModel`, now partial): `.Studio` (grouped demo list,
  open / undo stack, header Save with " (mine)", My scenes, Transform chips and slider,
  view cube, Frame), `.Tools` (Select, Orbit, Point, Vector, Segment, Polyline, Curve,
  Surface ▸ / Implicit, Fractal; Move in View plane / x / y / z; Esc), `.FractalForm`
  (the fractal object's #2072 Params form). `CanvasEditing` and the Orbit tool are one
  switch, so the old checkbox and tests still hold.
- **Fractal objects** use the family's Params form (`ParamsFormRegistry.TemplateFor`,
  the Raymarch 3D form for the meshable types) on a scratch `FractalParameters`
  loaded from the object's tokens; each change (debounced) writes back the family's
  `--param` pairs that differ from the type's defaults, a sub-type by name. The scene
  text keeps `KEY=VALUE`, so `--param MathPlane3DScene` is unchanged; the text box is
  still there under "Settings as text".
- **Views.** `MathPlane3DPanel` (header, the four tabs or the ‹ section › switcher,
  scene text under ⋯) is shared by the Control Center section and the new
  `MathStudio3DView` window (`WindowRole.MathStudio3D` = 37, saved with workspaces;
  opened by **Open Math Studio 3D**). Docked, the mirror carries the tool strip,
  the **Move in** bar and the **view cube** (`MathPlane3DStudioVisuals.cs`), with the
  hint and pointer read-out under it. The Start tab's preview is a wire drawing
  (axes, points, vectors, segments, polylines, orbit starts; surfaces and fractals
  are named).
- **Deviations.**
  - Script parity (3D scripted scenes, the 2D script strip) was split out to #2217
    and is built there: `MathPlane3DScript` (the 2D layout / overlap / ease rules
    with 3D actions), `MathPlane3DScriptTime`, the calculator, `--video-motion
    script`, Scene Editor shots, and the shared `MathPlaneScriptStrip` (bound
    through `IMathPlaneScriptStrip`), under the render when docked.
  - As in 2D, the tools are not drawn on the main render window (#2067); outside the
    docked studio they sit above the panel's tabs. *Closed by #2472, as in 2D.*
  - Curve and Surface ▸ centre their starting object on the click (the formula is
    shifted); a fractal mesh always sits at the origin, so Fractal ignores where you
    click.
- **Batch parity:** no new rendered state. Tools, presets, the view cube and Frame
  write the existing Math Plane 3D params; a saved 3D scene is those params plus a
  zoom (`ParamArgs`, round-trip tested through `BatchOptions`).

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
