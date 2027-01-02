# Color Theme Editor and User Bulb 3D

Phase 1 of the Fracturing Fog UI redesign. Boards 11, 12, 13, 14, 15 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2068](https://github.com/AloneButUnsober/FracturingFog/issues/2068) | Color Theme Editor — gradient bar, kind-driven inspector, docked / floating / compact |
| [#2069](https://github.com/AloneButUnsober/FracturingFog/issues/2069) | User Bulb 3D — full-height code editor, param sliders, viewport controls |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- Theme Editor: a real gradient bar with draggable stops, settings driven by the theme kind, A | B compare, and preview thumbnails.
- User Bulb 3D: the code editor fills its pane (today MinHeight 110 in a 620 px column); params get sliders; camera and light are dragged in the view; errors go to a Problems strip.
- Each editor has three layouts: docked studio, floating (as today) and compact.

## Boards

### 11 · Color Theme Editor + User Bulb — audit

![11 · Color Theme Editor + User Bulb — audit](images/11-EditorsAudit.png)

Source: `source/EditorsAudit.dc.html`

### 12 · Color Theme Editor — render docked

![12 · Color Theme Editor — render docked](images/12-ThemeDocked.png)

Source: `source/ThemeDocked.dc.html`

### 13 · Color Theme Editor — render floating + compact

![13 · Color Theme Editor — render floating + compact](images/13-ThemeFloating.png)

Source: `source/ThemeFloating.dc.html`

### 14 · User Bulb 3D — render docked

![14 · User Bulb 3D — render docked](images/14-BulbDocked.png)

Source: `source/BulbDocked.dc.html`

### 15 · User Bulb 3D — render floating + compact

![15 · User Bulb 3D — render floating + compact](images/15-BulbFloating.png)

Source: `source/BulbFloating.dc.html`

## Avalonia implementation notes (from the canvas)

### Avalonia building blocks (editors)

- Docked render: host the existing IGpuSurface render control inside the editor (a second view of the same scene), or re-parent the render window's content into a ContentControl slot while the editor is open. Floating keeps today's separate window.
- Gradient bar: a custom control (Render override draws the LinearGradientBrush and the stop handles; pointer events drag, add on double-click, Delete removes). The histogram is a 64–256 bin count of where the current frame's pixels land on the gradient (from the smooth colour index), drawn behind the bar.
- A | B compare: two images in one Panel with a draggable clip (Clip = RectangleGeometry bound to the splitter X).
- Preview thumbnails: low-res offscreen renders of 3 regions with the edited theme, throttled like Live preview.
- Colours: Avalonia.Controls.ColorPicker in a flyout everywhere; keep the desktop eyedropper.
- Light compass: reuse LightCompassControl for Theme lights, Relief light and Lighting & FX lights.
- User Bulb editor: DslCodeEditor fills its pane; errors go to a Problems strip and TextMarker underlines; Ctrl+Enter applies.
- Param sliders: generated from the Params rows (Min/Max become slider ends).
- Layout by width: ≥1500 docked studio, 900–1500 floating layout, <560 compact panel.

## As built — Color Theme Editor (#2068)

- Layouts: docked studio / floating / compact as boards 12–13, driven by `DockedRenderFrame` (#2067); the editor implements `IDockedRenderClient` and places the render in its centre column itself.
- Gradient bar: `GradientBar` draws the strip the host samples from the real colour map (`IColorThemeService.SampleThemeStrip`, as a Gradient-kind copy so it reads 0 → 1 for every kind). The histogram (`GradientHistogram`) matches each displayed pixel to the nearest strip colour, because the UI has the frame, not the smooth colour index; exact for the 2D gradient kinds, an estimate for shaded 3D kinds and with Post-FX.
- A | B compare: A is the last frame shown while the theme was still as loaded / saved (it follows pans and zooms until the first edit), not a second render with the saved theme.
- Floating previews (#2515): the live mirror and three saved regions rendered offscreen with the edited theme (`ThemePreviews`, `IColorThemeService.RenderThemePreview`); *Other regions* takes the next three.
- ★ favourites and **Delete from library…** came with #2515. Favourites are those of the toolbar's theme gallery (`PickerStateStore`, per palette family).
- Not built: **Fit** in the render bar. Since #2467 the docked render is calculated at the docked view's own size, so it always fits.
- Columns have splitters, and under 900 px the previews go under the settings (#2515, #525).
- Light compass handles are draggable (`CompassMath.Aim`: keeps the light's length and up / down side).

## As built — User Bulb 3D (#2069)

- Layouts as boards 14–15 through `DockedRenderFrame` (`IDockedRenderClient`); the render's overlay slots carry the gestures hint, the light compass (`AngleCompass`, θ / φ) and the t timeline.
- Params: `UserBulbParamRow` wraps each stored `UserBulbParam` with change notification, so a slider scrub re-renders without a recompile (renames recompile). Min / Max moved into a per-row ⋯ flyout.
- Auto-apply off holds the debounced compile (`HasPendingApply`) until **Apply (Ctrl+Enter)** or Auto-apply is turned back on.
- **Julia c** / **Light** / **Stats** on the viewport came with #2515 (`UserBulbView.PictureTools`, `PointPad`, `MarchStats`).
- Not built: Shape / Quality / Colour as collapsible sections under Params (they are tabs).

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
