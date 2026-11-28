# Control Center

Phase 1 of the Fracturing Fog UI redesign. Boards 8, 9 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2062](https://github.com/AloneButUnsober/FracturingFog/issues/2062) | Control Center shell — task-based sections, card grid, no Beginner/Power mode |
| [#2063](https://github.com/AloneButUnsober/FracturingFog/issues/2063) | Home and Navigate sections |
| [#2064](https://github.com/AloneButUnsober/FracturingFog/issues/2064) | Discover as a grouped tool list (Find + Auto-explore) |
| [#2065](https://github.com/AloneButUnsober/FracturingFog/issues/2065) | This fractal, Look, Windows, Capture / Make / Library sections |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- The rail is grouped by task (Start, Explore, Make it look, Output, Organise, System). Sections become card grids instead of one 425 px column.
- Beginner / Power mode is removed. Advanced and Environment are always listed.
- Discover is a grouped list, not cards (the user did not like the card style there).
- The Control Center stays the main menu. FloatingMenuView is deprecated and must not be edited (CLAUDE.md). FloatingMenuViewModel is fine to touch.
- The Control Center has no compact variant; every other tool form does (see 04).

## Boards

### 8 · Control Center — today vs proposed

![8 · Control Center — today vs proposed](images/08-CCMap.png)

Source: `source/CCMap.dc.html`

### 9 · Control Center — proposed (click the sections)

![9 · Control Center — proposed (click the sections)](images/09-ControlCenter.png)

Source: `source/ControlCenter.dc.html`

## Avalonia implementation notes (from the canvas)

### Avalonia building blocks (Control Center)

- Keep the SplitView, but use DisplayMode=CompactInline (CompactPaneLength≈52) so the rail collapses to icons on narrow windows; group headers come from a Group field on ControlCenterNavItem.
- Sections become a grid of cards: ItemsControl + a WrapPanel (or ItemsRepeater with UniformGridLayout) instead of one StackPanel capped at MaxWidth 425.
- TransitioningContentControl (CrossFade / PageSlide) for section changes; bind it to SelectedSection instead of 10 IsVisible panels, so sections are created on demand instead of all 10 being built up front.
- ‘This fractal’ = a DataTemplate selected by the current FractalType (MathPlane → MathPlaneSectionView, MathPlane3D → MathPlane3DSectionView, else a Params summary).
- Window launchers become ToggleButtons bound to each tool window's open state (add an IsOpen property where a window doesn't expose one yet), so you can see what's open.
- Per-card Detach: reuse the PanelHostWindow path, keyed by card id rather than by section.
- Beginner / Power mode goes away: drop IsAdvanced filtering from Nav so Advanced and Environment are always listed.
- Search box = the Quick Switch (#2059) index scoped to Control Center cards and settings.

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
