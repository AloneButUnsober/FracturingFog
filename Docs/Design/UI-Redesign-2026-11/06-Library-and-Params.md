# Library (Asset Manager) and fractal Params

Phase 1 of the Fracturing Fog UI redesign. Boards 16, 17, 18, 19, 20 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2070](https://github.com/AloneButUnsober/FracturingFog/issues/2070) | Assets: IAssetSource — rename, duplicate, timestamps, used-by and region thumbnails |
| [#2071](https://github.com/AloneButUnsober/FracturingFog/issues/2071) | Library — replace the Asset Manager with per-kind browsers |
| [#2072](https://github.com/AloneButUnsober/FracturingFog/issues/2072) | Params — one form per fractal type (host, registry, shared frame) |
| [#2073](https://github.com/AloneButUnsober/FracturingFog/issues/2073) | Params templates — Escape-time 2D and Chaos maps, with a complex-c picker |
| [#2074](https://github.com/AloneButUnsober/FracturingFog/issues/2074) | Params templates — physics forms |
| [#2075](https://github.com/AloneButUnsober/FracturingFog/issues/2075) | Params templates — 3D raymarched, Orbit density, Generative, Billiards |
| [#2076](https://github.com/AloneButUnsober/FracturingFog/issues/2076) | Params — Julibrot Pair form with a field gallery |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- The Asset Manager becomes a Library: a kind list, a browser per kind and a detail pane. Each browser can also open alone as a panel.
- Params break out into one form per fractal type, built from 10 family templates and chosen by a ParamsFormRegistry.
- A shared complex-c picker (Mandelbrot thumbnail with a draggable marker) is reused by Params, Animation Editor and Math Plane.
- Each Params form footer shows the matching `--param Key=Value` line from RegionFractalParams.
- #1276 duplicates #2072 (a comment asks to close it).

## Boards

### 16 · Asset Manager + Params — audit

![16 · Asset Manager + Params — audit](images/16-AssetsParamsAudit.png)

Source: `source/AssetsParamsAudit.dc.html`

### 17 · Library (replaces Asset Manager) — click the kinds

![17 · Library (replaces Asset Manager) — click the kinds](images/17-Library.png)

Source: `source/Library.dc.html`

### 18 · Params — one form per family, 10 templates

![18 · Params — one form per family, 10 templates](images/18-ParamsMap.png)

Source: `source/ParamsMap.dc.html`

### 19 · Params — example forms (Julia, Three-Body, Black Hole Shadows)

![19 · Params — example forms (Julia, Three-Body, Black Hole Shadows)](images/19-ParamsForms.png)

Source: `source/ParamsForms.dc.html`

### 20 · Params — Julibrot Pair field gallery

![20 · Params — Julibrot Pair field gallery](images/20-JulibrotPair.png)

Source: `source/JulibrotPair.dc.html`

## Avalonia implementation notes (from the canvas)

### Avalonia building blocks (Library + Params)

- Library: one shell (kind list · browser · detail), and each kind's browser is its own UserControl that can also open alone as a panel (⧉) through PanelHostWindow, so workspaces can dock e.g. the Regions browser.
- Browsers: ItemsRepeater with UniformGridLayout (grid) or StackLayout (list), virtualised; thumbnails from AssetDescriptor.ThumbnailBytes / ThumbnailFactory, decoded lazily as today. Regions need a thumbnail source added.
- IAssetSource grows Rename / Duplicate and an UpdatedAt timestamp; multi-select uses ListBox SelectionMode=Multiple.
- Drag-and-drop import: DragDrop.AllowDrop + DragDrop.Drop on the window.
- Params: a ParamsFormRegistry maps FractalType → form UserControl (built from one of 10 templates); FractalParamsView becomes a host that swaps forms and sizes the window to the form. The three giant section views split into per-family files (ProceduralParamsView is 2,189 lines today).
- Complex-c picker: a small control drawing a cached Mandelbrot thumbnail with a draggable marker, two-way bound to the existing Re/Im properties.
- Footer --param line: built from RegionFractalParams for the changed keys (the batch CLI already accepts these).

## As built — Library (#2070, #2071)

- Back end (#2070): `IAssetSource.Rename` / `Duplicate` (defaults over export / import JSON), `AssetStamps` sidecar for Created / Updated (stamped by every store's Save; older assets show none until saved again), `AssetLibraryOps.UsedBy` / `Rename` (references in scenes, slideshows, workspaces are updated; batch scripts are not), `RegionThumbnails` (cached per region content, rendered by the host with one fixed theme).
- `LibraryView` / `LibraryViewModel` replace the Asset Manager window; the export / import / bundle-drop paths of `AssetManagerViewModel` are reused.
- The grid is a virtualised list of card rows (no ItemsRepeater package is referenced), so only visible cards load pictures.
- List layout since #2513: `ctl:ListTable`, with the order kept by the view model (`SortKey`, one for the box, the titles and the other layouts) and the selection by the items (`ISelectRow`). The bars of the browser wrap in a narrow window; before, the sort box and the layout buttons were cut off below about 1,050 px.
- Differences from board 17: themes are shown one card per theme, not folded into palette families; primary actions for presets, watermarks, animations, slideshows and code open the item in its editor or settings rather than applying / playing directly; drop accepts `.zip` bundles (not single `.json` files); *Back up library* writes the all-assets bundle rather than a `UserDataBackup` file snapshot.

## As built — Params host (#2072)

- `ParamsFormRegistry` maps every `FractalType` to one of the ten `ParamsTemplate`s (label, colour, width); `ParamsForms.Create` builds the form. The three section views (`Views/ParamSections/*`) were split mechanically into `Views/ParamForms/<Template>Form.axaml`; rows stay IsVisible-gated per type inside a template. Rows several templates share (adaptive AA, interior alpha, march relaxation, mesh export) moved to `CommonParamsPanel`, shown as a **Rendering** tab.
- `FractalParamsView` is the shared frame: header (type, family colour, Preset ▾ for types with named presets, two-click ↺ reset, ⋯ copy / paste settings / open as panel), tabs (Settings · Rendering · Audio), footer (changed count, `--param` line from `RegionFractalParams` keys that differ from a default `FractalParameters`, Copy, Relief 3D / Lighting & FX links).
- A toolbar type change gives the open window the new type's view model (`SwapParamsForm`) instead of closing and reopening it; *Open as panel* opens a pinned window that keeps its type.
- Not yet per board 19: the per-template tab sets (Shape / Interior & domain / …), PropertyRow rows and the special controls; those are #2073–#2076. A guard test checks that every row a type shows lives in that type's template form.

## As built — Escape-time 2D and Chaos maps templates (#2073)

- `ParamsFormRegistry.TabsOf(template)` returns the tab specs (title, page name, view-model flag) for a tabbed template; null keeps the single Settings page. Escape-time 2D: Shape · Interior & domain · Speed & accuracy; Chaos maps: Map · Sequence · Speed. The frame builds a tab button per spec, bound to its flag (`EscShapeTab`, `ChaosSequenceTab`, …) so a tab with no rows for the type is hidden, and shows the named page (`ShapePage`, …) of the form.
- The adaptive-AA and interior-alpha blocks of `CommonParamsPanel` became `AdaptiveAa2DPanel` and `InteriorAlphaPanel`. Tabbed templates place them on their own pages (`FormPlacesSharedRows`); the Rendering tab then shows only the rows left (`ShowRenderingTab`), so it is hidden for both new templates.
- `Controls/ComplexPlanePicker`: a cached 256 px Mandelbrot map (−2.25 … 0.75, −1.5 … 1.5, plain escape-time iteration of z² + c), a yellow marker two-way bound to Re / Im, click / drag picking rounded to four decimals, arrow-key nudge 0.01 (Shift 0.001), optional 96 px Julia preview on hover. Map and preview use FF's 2D orientation (+Im down the screen, as `KfrLocation` documents), not the maths Im-up one, so the preview matches the render (smoke test: an Im-up preview came out mirrored); Up therefore lowers Im. Used for Julia c, Glynn c and Phoenix p; the Julibrot c-seeds come with the Special template (#2076).
- Lyapunov A/B chips: `LyapunovChips` is rebuilt from `LyapunovSequence`, so the chips and the text box edit the same string; letters other than A read as B, as in the calculator.
- The adaptive-AA distance box (NumericUpDown, decimal) wrote 0.707106781186548 back over the 1/√2 default on load, so the footer showed a change nobody made; the setter now ignores differences below 1e-12.
- Batch parity: no new parameters — the pages rearrange existing rows, whose keys were already in `RegionFractalParams` / `--param`.
- Guard tests (`ParamsTemplates2073Tests`): every page has a spec and vice versa, every row a type shows sits on a tab shown for that type, no shown tab is empty, shared rows are off the Rendering tab, picker mapping / nudge / escape counts, the picker bindings, and the chips.

## As built — physics templates (#2074)

- Tabs (`ParamsFormRegistry.TabsOf`): Physics · Basins **System · Launch · View · Integration**; Gravity optics **Scene · Camera · Sky / render · Integration · Colour**; Waves **Source · View · Detections**. The forms were split mechanically by an explicit row → page map per type (every row placed, binding set unchanged); each type has one IsVisible-gated Grid per page. Tab flags (`BasSystemTab`, `GoCameraTab`, …) are re-raised from `Fire()`, so a view switch can show or hide a tab (Three-Body's Launch rows are Fates-only; Hénon–Heiles' are Plane-only; the Waves Detections tab shows only with the Detections view). "Integration collapsed by default" is met by Integration being its own tab.
- `ThreeBodyDiagram`: primaries at (−μ, 0) / (1 − μ, 0) sized by ∛mass, L1–L5, the forbidden region 2Ω < C (Fates view) and a Jacobi bar with marks at C(Li) = 2Ω(Li). Geometry comes from the engine (`ThreeBodySystem.LagrangePoints` / `Omega`) via static providers set in `AvaloniaShellBootstrap`. Test invariant: C(L4) = 3 − μ(1 − μ) analytically (FF's Ω has no added constant).
- Black Hole Shadows: layout `ListBox` of `BlackHoleLayoutGlyph` pictures (schematic); inclination / azimuth on the shared `DirectionDial` (new `CentreIsMinimum`, so centre = inclination 0).
- `FormulaEditor` wraps `DslCodeEditor` for V(x, y), H(q, p) and U(x, y, z): commits on focus loss or Ctrl+Enter (as the TextBoxes did, so no re-render per keystroke) and underlines the token at the error's "line L, col C" when the error carries the box's prefix (V: / H: / U:).
- Talbot: `ProfilePlot` of |ψ(ξ, 0)| over two periods from `TalbotCarpetCalculator.ProfileSamples` (the truncated Fourier sum the carpet uses, ≤ 1024 modes).
- Cosmic Web rows are grouped under Generator · Box (Scene), Render · Volume (Sky / render) and Classification weights (Colour).
- Batch parity: no new parameters; the pages rearrange existing rows.
- Not checked in the running app by Claude (screen capture unavailable during the slice); the user smoke-tests.

## As built — 3D raymarched, Orbit density, Generative and Billiards (#2075)

- Tabs (`ParamsFormRegistry.TabsOf`): 3D raymarched **Shape · 4D slice · Quality · Mesh export**; Orbit density **Sampling · Channels · Colour**; Generative **Preset · Shape · Growth / seed**; Billiards **Table · Launch / sweep · Colour** (board 18). Split by the #2074 method (explicit row → page map, every row placed, binding multiset checked); camera rows are a *Camera* group on Shape. Only Special (#2076) is still a single Settings page.
- Shared rows: march relaxation, 3D adaptive AA and mesh export became `MarchRelaxationPanel`, `Raymarch3DAaPanel`, `MeshExportPanel`, placed on Quality / Mesh export; the Rendering tab includes them only for untabbed templates (`RenderingMarchRelaxation`, …), so 3D types no longer show it.
- `SliceDial`: 270° knob over [−2, 2] (0 at the top), for the w slice of Quaternion Julia / Mandelbrot, Coquaternion and Bicomplex. Kleinian Custom spheres: the existing table (#876) gained column heads.
- `IterationBands`: the Nebulabrot bands (R: n < Iter low, G: n < Iter mid, B: up to Iter high, as `BuddhaFamilyCalculator` bins them) on a log bar over the three decades below Iter high, with draggable Low / Mid dividers and a letter on each band. `BuddhaUsesBands` hides Iter low / mid for the plain Buddhabrot types, which sum the bands. Dual Buddhabrot: bar in its channel colours when Outcome Nebulabrot is on; channel colours via `ColorPicker` + `HexColorConverter`.
- Generative preset gallery: `PresetTiles` / `SelectedPresetTile` replace the five preset combos; thumbnails (96 × 72) are rendered off-screen by `HostColorThemeService.RenderParamsThumbnail` (poster / batch calculator factory, live view and colour map, reduced iteration budgets) via `FractalParamsViewModel.PresetThumbnailProvider`, cached per session. Indra's Pearls presets were refactored to `WriteIndrasPreset(name, FractalParameters)` so thumbnails and the live form apply the same values. Indra's family is a `SegChoice`.
- Billiards Table diagram: `BilliardRayInsetControl` gained a bindable `Inset`; the form binds a second `BilliardRayInsetViewModel` (`FractalParamsViewModel.BilliardTable`) whose scene comes from `BilliardRayInspector.Scene` via `BilliardSceneProvider` and whose edits write the Custom layout (same rules as the #1504 inset editor).
- Batch parity: no new parameters; preset choices and the Custom layout are existing region keys.
- Not checked in the running app by Claude (the session was locked during the slice); the user smoke-tests.

## As built — Julibrot Pair field gallery (#2076)

- Special is tabbed: Julibrot Pair **Field · Seeds & map · Overlays · Quality**; the other Special types (Math Plane, Precision Field, Math Plane 3D) keep one **Settings** tab (`OtherPage`, `SpSettingsTab`), which says so when a type has no rows. Every template now has tabs. The 66-row grid was split by the #2073 method (explicit row → page map, every row placed or listed as replaced, binding multiset checked: only the Field combo went).
- Board 20 is two columns (gallery left, tabs right); the form keeps the shared frame's single column, so the gallery, colour mode and field settings stack on the Field tab. Since #2513 they are two columns from 890 px on (container query).
- Field groups (`FractalParamsViewModel.DualOrbitFieldGroups`, a guard test checks every `DualOrbitField` is in exactly one): the board's first pass, reviewed against the field definitions in `Enums.cs`. GreenRatio and MidpointResidual moved to *Escape & timing* (they read escape potentials / escape points); ItineraryAgreement and BinaryXor moved to *Angles & winding* (they read which side of the real axis each orbit is on). Counts 9 · 9 · 6 · 8 · 5 · 4.
- Tiles (`FieldTiles`, 120 × 80) are rendered by the #2075 provider (`PresetThumbnailProvider` → `HostColorThemeService.RenderParamsThumbnail`) with `FieldThumbnailParameters`: Field mode, LIC and split height off, ensemble seeds ≤ 16, uncertainty levels ≤ 3, paths ≤ 4, detections ≤ 4000. One render at a time on a background thread, only for the group on screen; kept per form, keyed by the seeds / map / slice / bailout, and re-queued 1.5 s after those stop changing.
- Group chips and colour modes are wrap-panel lists, not `SegChoice`: at 600 px both would fall back to a combo.
- Settings for the chosen field: the existing per-field flags; Ratio span is now gated to GreenRatio (`IsDualOrbitGreenRatioField`, the only field `DualOrbitEscapeCalculator` passes it to). Outline, interference contours, LIC and detections are on Overlays (board scope); a note on the Field tab points there, or says the field has no settings, or that the colour mode does not read the field.
- Seeds & map: Map is a `SegChoice`; the c-seed is on the #2073 `ComplexPlanePicker` (no Julia preview: the c-seed is not a Julia parameter), off while c.x / c.y is an image axis or c = s; k and s_z use the #2075 `SliceDial`.
- Quality: bailout, the Relief height field and the shared `InteriorAlphaPanel`, so Julibrot Pair no longer shows a Rendering tab.
- Batch parity: no new parameters; the field, colour mode and seeds are existing region keys.
- Not checked in the running app by Claude; the user smoke-tests.

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
