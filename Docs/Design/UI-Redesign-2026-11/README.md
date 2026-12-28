# Fracturing Fog — UI redesign design pack

Hand-off pack for coding the UI redesign worked out on the design canvas (open it at
claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4 while signed in). The canvas has 88 boards (39–46 are the Physics Lab, in `../Physics-Lab/`)
and 19 implementation notes; this folder carries all of them into the repo.

**How to use it**

1. The **GitHub issues are the canonical task list** (CLAUDE.md, *Dev tracking*). Each area
   file below lists its issues; the issue body is the detailed spec. Snapshot the bodies
   into `issues/` before starting so the pack and the issues travel together:
   `pwsh Docs/Design/UI-Redesign-2026-11/export-issues.ps1` (uses your `gh` login).
2. Read the area file for the slice you are on: key decisions, every board as a PNG,
   and the Avalonia implementation notes from the canvas.
3. Before writing code, add the new project rule in
   [Project-Rules-Update.md](Project-Rules-Update.md) to `CLAUDE.md` and `CONTRIBUTING.md`.
4. Follow the existing FF rules on every slice (summarised at the end of each area file).

## Phases and areas

| Phase | Area | Issues |
|---|---|---|
| 1 | [Toolbar and long-list pickers](01-Toolbar-and-Pickers.md) | #2056–#2059 |
| 1 | [Lighting & FX and Relief 3D inspectors](02-Inspectors-Lighting-FX-and-Relief-3D.md) | #2060, #2061 |
| 1 | [Control Center](03-Control-Center.md) | #2062–#2065 |
| 1 | [Workspaces, compact panels, docked render](04-Workspaces-and-Compact-Panels.md) | #2066, #2067 |
| 1 | [Color Theme Editor and User Bulb 3D](05-Editors-Color-Theme-and-User-Bulb.md) | #2068, #2069 |
| 1 | [Library and fractal Params](06-Library-and-Params.md) | #2070–#2076 |
| 1 | [Scene Editor, camera paths, Animation Editor](07-Scenes-Camera-and-Animation.md) | #2077–#2080 |
| 1 | [Slideshow, Video Zoom, Fractured Waves](08-Slideshow-Video-and-Audio.md) | #2081–#2084 |
| 1 | [Poster, Command panel, Math Plane 2D / 3D](09-Poster-Command-and-Math-Plane.md) | #2085–#2088 |
| 2 | [Help uplift](10-Help-Phase-2.md) | #2089 (epic), #2090–#2095 |
| 3 | [Advanced, Environment, Remote rendering (Client, Server, Cluster)](11-Phase-3.md) | #2096 |
| — | [User System sections and the numeric-field rule](12-UserSystem-Sections-and-Numeric-Fields.md) | #2270 |
| — | [Movable pickers (Region / Type picker, Theme gallery)](13-Movable-Pickers.md) | (issue to file) |
| — | [Floating toolbox over the main render](14-Floating-Toolbox.md) | (issue to file) |
| — | [Character UI: ff admin (#72), batch progress and builder, ASCII mode HUD](15-Character-UI.md) | #72 (+ issues to file) |
| — | [Group 1 editors: Equation Studio, Examples + Morph, Region, Watermark, ColorGen, ASCII FX](16-Group1-Editors.md) | (issues to file) |
| — | [Avalonia 12.2 re-analysis: features, design-vs-code gaps, reconsidered layouts](17-Avalonia-12.2-Reanalysis.md) | epic #2432, #2433–#2436 |
| T-PAL | [Palette Builder redesign (Phase 5 track)](18-Palette-Builder.md) | (issues filed when the track comes up) |
| — | [Layouts compared with other apps: workspaces for enthusiasts, researchers, artists](19-Layouts-Compared.md) | (proposal; no issues yet) |

Cross-cutting pieces used by several areas are collected in
[Shared-Components.md](Shared-Components.md).

## Suggested order

1. **Shared building blocks first** (Shared-Components): picker flyout, PropertyRow,
   inspector shell, compact header, complex-c picker. Most areas depend on them.
2. **Help H1** (#2090) can go any time — it only fixes the existing viewer.
3. Toolbar + pickers (#2056–#2059), then the inspectors (#2060, #2061) and the
   Control Center (#2062–#2065).
4. Workspaces / compact / docked render (#2066, #2067), then the editors, Library
   and Params, Scenes, Media, Poster / Command / Math Plane in any order.
5. Help H2–H6 after the forms they describe settle; the help rule below keeps help
   current in the meantime.

## Design principles carried through every board

- **Full-size forms are the primary design**; every tool form except the Control Center
  also gets a compact layout for workspaces that switches by the panel's own width.
- Breaking big forms into separate panels / forms is welcome.
- **No Beginner / Power mode**; Advanced and Environment are always shown.
- Long lists get search, grouping, favourites and recents instead of single-entry combos.
- Numbers are typeable everywhere (no too-short fields); sliders where a range exists.
- Grouped lists, not cards, where the user asked (Discover, Math Plane demos).
- Colour: yellow for warnings / highlights, never red (red/green colour-blind user).
- Placeholders such as `[n]`, `[region name]` or `[value]` in the mockups mean "real data
  here"; they are not proposed text.

## Folder contents

| Path | What |
|---|---|
| `NN-*.md` | One spec per area (decisions, boards, Avalonia notes, rules) |
| `Shared-Components.md` | Reusable controls and patterns |
| `Project-Rules-Update.md` | Rule text to add to CLAUDE.md / CONTRIBUTING.md |
| `images/NN-Board.png` | Boards 1–38 and 47–88, numbered as on the canvas |
| `source/*.dc.html`, `source/canvas.json` | Board sources and canvas layout (with the 19 notes) |
| `source/render_boards.py` | Re-renders boards to PNG without the canvas |
| `export-issues.ps1` | Snapshots issue bodies #2056–#2096 into `issues/` (local only; git-ignored) |

## Sources

No outside formula, algorithm or reference is introduced by this pack. Libraries and
techniques it mentions are existing FF dependencies or features already credited in
`Docs/Resources-Bibliography.md` (e.g. Markdig and KaTeX for the doc site; Wegert's phase
portraits in Math Plane). Anything new that a slice brings in is credited in that slice's
change, per the citation contract.

Exception: spec 19 (layouts compared with other apps) draws layout ideas from the public
documentation of other applications; they are credited as `ui-reference-apps` in the bibliography.
