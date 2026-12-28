# 19 · Layouts compared with other apps — workspaces for enthusiasts, researchers and artists

Boards 81–88 (`images/81-CmpApps.png` … `images/88-WsFeatures.png`).

Question (user, 2026-12-26): given FF's modular floating layout, how do comparable apps arrange
their windows, and what window and dialog layouts should FF use for its features and workflows?
FF serves three audiences: fractal enthusiasts, fractal and physics researchers, and artists.
Each layout notes what changes once Phase 4U (Avalonia 12.2) is done.

Status: design proposal. No issues filed; file only when the user says "File issues".

Updated 2026-12-27, after spike U-S1 (#2433) was decided as a **go**: Avalonia can draw the render itself, by uploading each
finished frame, not through a shared texture ([Render-Surface-Spike.md](../../Technical/Render-Surface-Spike.md)). The text below
says so; the boards were drawn before it and still name U-S1 and composition GPU interop.

## Reference apps (board 81)

The boards show schematics, redrawn from each project's public documentation and screenshots
(read 2026-12-26). They are not copies of the apps' artwork. Sources are in
`Docs/Resources-Bibliography.md` → *Platform documentation used in design plans* → `ui-reference-apps`.

| App | Layout model | What FF takes | What FF avoids |
|---|---|---|---|
| Ultra Fractal 6 | Each fractal window floats on its own. Tool windows dock into a dock bar on that window, or float. The gradient editor floats over the render | Docking tool windows to the render window; collapse to title bar; per-window tool set | — (closest to FF today) |
| Mandelbulber v2 | Qt docks: example strip on top, tabbed docks left, navigation right, queue and statistics tabs at the bottom; dock layouts can be stored and restored | Named dock layouts; render queue; example browser; randomiser | Very long tab pages |
| Chaotica 2 | The main window is the progressive render; separate World editor (affine view, node tree, node editor) and random-world browser windows | Variation browser; shortcuts that work in every window | Widgets you must right-click to restore |
| Fragmentarium | Tabbed GLSL editor beside the render; sliders generated from uniforms, grouped by `#group`; presets | Parameter UI generated from the formula (FF already does this in Equation Studio) | — |
| Kalles Fraktaler 2+ | One render window; everything else is a modal dialog | The render owns the screen | Modal dialogs hiding what they change |
| ParaView | Pipeline browser + Properties/Information on the left; layout tabs on the right, each split into views; camera links; search and advanced toggle; saved window arrangement | Linked split views; search + advanced toggle | — |
| Blender | Workspace tabs swap whole arrangements of editors; areas split and change type | Workspace tabs as presets | One fixed frame (FF stays floating) |
| DaVinci Resolve | Pages along the bottom follow the job (Media → … → Deliver); pages share one timeline | A Deliver page that gathers every export; stage-named workspaces; one shared document | — |

## Pattern matrix (board 82)

The board rates 13 window and workflow patterns as **Yes / Part / —** for each app, for FF today
and for FF after 4U. Words carry the meaning, not colours. "—" means the pattern was not seen in
public documentation; it is not proof that the feature is absent.

Findings:

- FF already floats more than the others and is closest to Ultra Fractal 6. The gap is
  **managing** many windows, not adding more.
- Docking to the render window (UF6) and overlays need Avalonia to draw the render itself. Spike U-S1 showed that it
  can; the work is U4 (#2439), then U6 (docked views) and U12 (overlays).
- Workspace switching (Blender, Resolve) can build on `WorkspaceService`. It already captures the
  render window, open windows, monitor and UI scale.
- Linked split views and property search (ParaView) are what the research audience expects.

## Audiences and workspaces (board 83)

One fractal document. A **workspace bar** (toolbar right side, and Control Center › Windows) swaps
the window arrangement, never the data.

| Workspace | Audience | Main windows | Modelled on |
|---|---|---|---|
| Explore | enthusiasts | render (large), toolbox, Navigate / Finder / History, mini-map, variation grid, pickers | Kalles Fraktaler, Chaotica browser |
| Research | researchers | render + linked views, Math Plane 2D / 3D, Physics Lab, measures, Params inspector, command strip | ParaView |
| Studio | artists | framed render, recipe stack, Look inspector, Colour Theme Editor / Palette Builder, timeline | Ultra Fractal, Mandelbulber |
| Deliver | everyone | output presets, one queue (local + cluster), preview, Command builder, fidelity banner | Resolve Deliver, Mandelbulber queue |

Rules:

- A workspace is a saved arrangement of windows: open, docked or floating, size, monitor, UI scale.
- Switching never closes work. Editors with unsaved changes stay open.
- Users can reset the four built-in workspaces and add their own (*My layouts*).
- Shortcuts: Ctrl+1…4 switch workspaces; Ctrl+K Quick Switch finds a window by name.
- **Batch parity:** a workspace changes windows only, never what is rendered, so it needs no `--batch` flag.

## Workspace layouts (boards 84–87)

Each board shows the layout, the FF windows it uses, and a *Today vs after Phase 4U* panel.

| Board | Workspace | Layout | Today (Avalonia 12.0.5) | After Phase 4U (12.2) |
|---|---|---|---|---|
| 84 | Explore | Render fills the window. Panels dock to its right edge and fold to their titles; toolbox on the left (board 14). A 3 × 3 variation grid opens on demand. The mini-map floats | Panels sit **beside** the render: `GpuSurfaceControl` is a native child window, so nothing Avalonia draws can sit over it (airspace). The variation grid and minis must be top-level windows | Avalonia draws the render itself (U4, #2439), so panels, the variation grid and HUDs can lie over it (U12). Container queries reflow the docks |
| 85 | Research | Layout tabs of 2–4 linked views: render, Math Plane 2D, Math Plane 3D / Physics Lab, plot. Params inspector (filter, advanced), measures tables, command strip with *Copy as --batch*, Sources panel | Linked views are separate windows; the render reaches other windows only as a CPU mirror (`RenderMirrorView`); read-outs are ad hoc grids | The render as a split-view cell, each view with its own copy of the frame (F-Q: U4, U6); F-U TableView for measures with CSV export; FlexPanel tiling |
| 86 | Studio | Render framed to the output aspect with safe areas; recipe / layer stack; one Look inspector (Theme, Lighting & FX, Relief 3D, post-FX); Colour Theme Editor floats over the render; timeline dock for animation, camera / zoom paths and audio; A \| B compare | Editors can float over the render as their own windows but can't dock inside it; looks are spread across dialogs; timeline lanes live in separate editors | Editors can dock inside the render window as translucent overlays (U4, U12); DrawerPage for long sections; composition brushes for gradients |
| 87 | Deliver | Presets left, preview centre, settings right, fidelity-gap banner, one queue (local + cluster), Command builder | Poster, Video zoom, Slideshow and Scene video are separate windows with their own Render buttons; jobs and cluster windows are separate | TableView queue; render surface preview; container queries fold settings under the preview |

## Feature by feature (board 88)

Board 88 lists 21 FF features. For each it gives the suggested window treatment, its workspace, and
how it works today and after 4U.

Window behaviour rules:

1. **Modeless by default.** A dialog is modal only when it must return a value (file pickers,
   *Use palette*).
2. **Three window kinds:**
   - the render window;
   - tool windows, which dock to the render window or float;
   - editors, which are large and may host a render mirror.
3. **Minimise:** minis hide with main (`MiniWindowTether`). Editors that host the render stay up (U4, U6).
4. **Multi-monitor:** workspaces store the monitor. Research and Deliver default to two monitors when present.
5. **Compact versions:** every tool window has a compact width (container queries after 4U).
6. **Colour:** states use words and shapes; yellow `#FFCC00` only for warnings; never red vs green.

## Where this differs after the recent design work and 4U

- Boards 9–10 (Control Center, workspaces) proposed workspaces as named presets. This spec names
  four built-ins and adds the workspace bar.
- Boards 70–74 and the Phase 4U plan supply the platform pieces. U4 does not need Avalonia 12.2, so
  it can come before the rest of 4U.
- The native window stays as a second way (planned switch `FF_RENDER_SURFACE`), and `auto` goes back to it for large views on
  old cards (the GT 710 above about 2.8 million pixels). There, everything marked *dock inside the
  render window* or *overlay* falls back to docking beside the render or to separate top-level windows,
  so each layout must work both ways.
- The Deliver workspace changes no render logic. It regroups existing tools (#64 Command builder,
  poster, video, slideshow, cluster) around one queue.

## Sources

The reference-app descriptions come from the projects' public documentation and screenshots,
credited as `ui-reference-apps` in `Docs/Resources-Bibliography.md`. FF takes layout ideas from
them, not code, artwork or assets, so `THIRD-PARTY-NOTICES.md` is unchanged. No formula or
algorithm is introduced.
