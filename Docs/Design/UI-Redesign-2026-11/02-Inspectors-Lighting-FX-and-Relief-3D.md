# Lighting & FX and Relief 3D inspectors

Phase 1 of the Fracturing Fog UI redesign. Boards 5, 6, 7 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2060](https://github.com/AloneButUnsober/FracturingFog/issues/2060) | Lighting & FX as a sectioned inspector |
| [#2061](https://github.com/AloneButUnsober/FracturingFog/issues/2061) | Relief 3D on the shared inspector shell |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- Both dialogs (144 and 72 inputs) move to one inspector shell: a section rail with on/off switches and changed-value dots, and PropertyRow rows (label · slider · typeable number · reset).
- Relief 3D's "Camera & quality" (38 inputs) is split up; toggles that gate other rows actually disable or hide them.
- Per-light cards with a small direction dial replace X/Y/Z number triples.
- A settings search box and Basic / Advanced filtering work through the same row descriptors. **Superseded by #2115:** users found the hidden rows confusing, so FF shows every row and has no Basic / Advanced filter; the row flag is kept as metadata only.

## Boards

### 5 · Relief 3D + Lighting & FX — audit

![5 · Relief 3D + Lighting & FX — audit](images/05-DialogAudit.png)

Source: `source/DialogAudit.dc.html`

### 6 · Lighting & FX — proposed inspector

![6 · Lighting & FX — proposed inspector](images/06-LightingFx.png)

Source: `source/LightingFx.dc.html`

### 7 · Relief 3D — proposed inspector

![7 · Relief 3D — proposed inspector](images/07-Relief3D.png)

Source: `source/Relief3D.dc.html`

## Avalonia implementation notes (from the canvas)

### Avalonia building blocks (inspectors)

- Section rail: TabControl with TabStripPlacement=Left (or a ListBox driving a ContentControl). Each tab header carries a ToggleSwitch (section on/off) and a ‘modified’ dot.
- One PropertyRow control everywhere: label · Slider · NumericUpDown (typeable, wheel + arrow keys, FormatString) · ↺ reset to default. Your LabeledSlider / LabeledNumericField controls are the starting point.
- Grid.IsSharedSizeScope + SharedSizeGroup="Label" so label columns line up across sections; a WrapPanel of 360 px rows gives 2 columns when the window is wide.
- Basic / Advanced: a bool on each row's descriptor, filtered with the same DynamicData pipeline as the pickers; the settings search box uses it too. **Superseded by #2115:** users found the hidden rows confusing, so FF shows every row and has no Basic / Advanced filter; the row flag is kept as metadata only.
- Direction dial: a small custom control (Render override + pointer drag) for azimuth / elevation, bound to the existing θ / φ properties.
- Colours: Avalonia.Controls.ColorPicker (already referenced) in a flyout instead of hex TextBoxes.
- Schema-driven rows (label, range, default, tooltip, section, advanced) make search, reset, modified markers — and a check against the batch LightingFidelity set — come for free.

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
