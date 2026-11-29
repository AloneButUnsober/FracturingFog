# Workspaces, compact panels and the docked render host

Phase 1 of the Fracturing Fog UI redesign. Boards 10 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2066](https://github.com/AloneButUnsober/FracturingFog/issues/2066) | Compact layouts for tool panels in workspaces (all forms except the Control Center) |
| [#2067](https://github.com/AloneButUnsober/FracturingFog/issues/2067) | Docked render host for editor windows |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- Full-size forms stay the primary design. Every tool form except the Control Center also gets a compact layout that switches automatically by the panel's own width.
- Editors can host the render inside the form (docked) or keep it floating as today.

## Boards

### 10 · Workspace “3D Relief Studio” with compact panels

![10 · Workspace “3D Relief Studio” with compact panels](images/10-Workspace.png)

Source: `source/Workspace.dc.html`

## Avalonia implementation notes (from the canvas)

### Compact panel rules (every form except the Control Center)

- Same view, narrow layout: the form switches by its own width (Avalonia container queries, or a width threshold on the root). Nothing to configure per workspace.
- The section rail becomes one header: ‹ [Section · 5 / 13 ▾] › plus the section's on/off switch, ⌕ search and ⋯ (presets, reset section, reset all).
- Rows are one line: 104 px label · slider · 60 px value box you can type into. Changed values stay highlighted.
- Advanced rows collapse into a “+N advanced” link at the bottom of the section. **Superseded by #2115:** compact panels list every row too; there is no “+N advanced” link.
- No footer: Defaults / Close move into ⋯ and the window's own close button.
- Light direction uses the same small dial everywhere (Lighting & FX, Relief 3D, Theme Editor).
- Workspaces save the panel's section and scroll position, so a recalled workspace opens each panel where you left it.

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
