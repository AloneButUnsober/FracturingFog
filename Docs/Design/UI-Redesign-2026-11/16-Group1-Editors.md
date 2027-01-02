# 16 · Group 1 editors

Boards 62–69 (`images/62-G1Audit.png` … `images/69-G1AsciiFx.png`). These are the eight
editors that had no board after the first redesign passes. Placeholders (`[n]`,
`[value]`, `[group]`) stand for real data. `g1-frac.jpg` is an illustrative z³ + c render
made for the mockups.

| Board | Form today | Proposal |
|---|---|---|
| 62 | — | Audit of all eight |
| 63 | `UserEquationView` | **Equation Studio** docked: code · render · inspector |
| 64 | `UserEquationView`, `SandboxView` | Compact layout, floating render, Sandbox language tab, ⋯ menu |
| 65 | `CookbookView`, `EquationMorphView` | **Examples picker** (movable, grouped, thumbnail) + **Morph** panel |
| 66 | `RegionEditorView` | Thumbnail, stored vs current, theme list with chips, one Lighting choice |
| 67 | `WatermarkEditorView` | Library list · image preview · inspector, swatch flyouts, placement diagram |
| 68 | `ColorGenEditorView` | Same code shell, DslCodeEditor, gradient strip + render |
| 69 | `AsciiFxPanelWindow` | Grouped list, typeable values, on-counts, Only on, shared presets |

## Shared decisions

- **One code-editor shell** for User Equation, Sandbox and ColorGen. It is the shell
  already designed for the Physics Lab (boards 40–41):
  - header: name ▾ · Save · Save as · Revert · ⋯ · ▶ Apply (Ctrl+Enter);
  - DslCodeEditor with a problems bar (Apply fix Ctrl+.);
  - render docked or floating;
  - inspector with a rail.
- **The Library is the home for saved items.**
  - The "Saved:" / "Load:" combos become the header's name ▾: recents first, then
    Open from Library….
  - Import / Export / Delete move to ⋯ and the Library.
- App-wide rules:
  - Num.Kind widths (board 53), and every slider has a typeable value.
  - Yellow `#FFCC00` for warnings, never red vs green.
  - Movable, resizable panels (board 54) with a compact layout chosen by panel width.
  - F1 opens the matching help page, and help is updated in the same change.

## Equation Studio (63–64)

How today's controls map to the new layout:

| Today | New |
|---|---|
| Saved ▾ · Save… · Import… · Delete | name ▾ · Save · ⋯ |
| Compile & Load | ▶ Apply |
| Compile + Save | Save (Ctrl+S) |
| Generate via CalcGen, CalcGen, Tidy brackets, Paste LaTeX / MathML | ⋯ menu |
| Cookbook… | Examples ▾ |
| Morph… | Morph… |
| Promote to fractal list | In fractal list |
| Equation Guide / CalcGen Help | F1, ⋯ |
| Rotation, Escape r, Bail if, z₀ seed, Skip Jacobian, Colour interior | Inspector: Iteration · View · Rendering |
| Newton Φ, Roots, basin measures | Inspector: Newton (only for real-Newton equations) |
| Live preview expander (AST … Flags) | Inspector: Derived maths (live, selectable, copy) |

- The outer ScrollViewer goes, so the editor keeps its height. The fixed 700 px text
  boxes become star columns.
- Below about 640 px, the inspector folds into Settings and Derived tabs and the render
  floats.
- Sandbox becomes a second language tab in the same shell. This is an open question:
  if the two compilers must stay in separate windows, keep the shell and drop the tab.
- Batch: `--equation` and `--equation-source` exist (#1249). Check that escape r, seed,
  bail-if and rotation reach `--batch`. Any that don't must be reported as a fidelity
  gap and given an issue.

## Examples picker and Morph (65)

- **Examples picker:**
  - Runs in the movable picker host, with search and groups. Groups are used only if the
    cookbook entries carry categories (to check).
  - Shows a cached small render of the selected entry, plus its source, centre and
    description.
  - Buttons: Use, Open as Morph A, Open as Morph B. Keys: ↑↓, Enter, Esc.
- **Morph:**
  - A defaults to the current equation; B comes from Examples or saved equations.
  - A six-frame preview strip, with a typeable t and a slider (also shown on the render).
  - Frames are typeable. Output goes through the shared Output profile line, plus a folder.
  - There is no morph batch flag today. **Copy as command** must report a DetectGaps gap,
    and a follow-up issue adds the flags.

## Region Editor (66)

- A thumbnail of the stored view, with a stored-vs-current grid (type, centre, zoom,
  rotation; ● marks a difference).
  - Geometry stays read-only. Capture current view replaces it, and Revert undoes that.
- Identity: name and description.
- Look:
  - Animation ▾.
  - Themes: Any / Only chosen.
  - Cycle (palette rotation). Since #2514 the colour strips of the themes move while it is on.
  - Lighting as one 3-way choice: Ignore / Keep override / Authoritative. Confirm this
    matches today's two checkboxes before replacing them.
  - Keep embedded watermark, with Edit….
- Chosen themes: a grouped list with gradient strips and removable chips. The compact
  layout shows chips plus "+ Add…", which opens the movable picker.
- Batch: `--region "name"`.

## Watermark Editor (67)

- Library list (search, + New, Import, ⋯) · preview · inspector.
- The preview draws the watermark on the current render, a sample, or a poster-size frame.
  "Also show on the live render" replaces the old checkbox.
- The three inline ColorPickers become swatches that open a picker flyout, each with a
  typeable hex value. Highlight and Background keep their on/off boxes.
- Placement uses a small edge diagram (Top / Bottom / L / R), plus Justify Left / Center /
  Right.
- The program line stays mandatory (WatermarkResolver), and the editor says so.
- Batch: `--watermark-name` (#2085).

## ColorGen Editor (68)

- Same shell as Equation Studio, with Auto-apply.
- The source box becomes a DslCodeEditor, with a problems bar.
- A gradient strip sampled from the compiled theme, above the render preview.
- Theme section: name, Category (editable list of existing categories) and description.
- Inputs section: Trap shape, with the CPU-only note shown beside it (today it is only a
  tooltip), and Out-of-bounds colour (swatch + hex).
- Compact layout: Source and Theme tabs, the gradient strip, and a floating render.

## ASCII FX panel (69)

- Uses the same view model (AsciiFxPanelViewModel).
- Becomes a resizable panel: 360 px narrow, 760 px wide.
- Find effect; Preset ▾ / Save preset…; Only on (n); All off.
- Groups show "n on · total" even when collapsed.
- Each effect row has a toggle and a label. Where the effect has a value, the row also
  has a slider, a typeable value field and the range (the range only in the wide layout).
- Since #2514 a small preview with the effects, while the picture is not shown as ASCII (*Preview* turns it off).
- "→ snap ANSI-16" is indented under Quantize and disabled while Quantize is off.
- Presets are shared with the terminal FX panel (board 61). This needs a new preset store.

## Suggested issues (file on request)

1. Code-editor shell control: header, problems bar, docked / floating render, inspector
   rail. Shared with Physics Lab #2164.
2. Equation Studio: rebuild `UserEquationView` on the shell, add the Derived maths section,
   and show Newton only when it applies.
3. Sandbox: decide one window or two, then put it on the shell.
4. Examples picker (was Cookbook) and Equation Morph panel, with Output profile; morph
   batch fidelity gap.
5. Region Editor redesign.
6. Watermark Editor redesign.
7. ColorGen Editor on the shell (DslCodeEditor, gradient strip).
8. ASCII FX panel: typeable values, on-counts, Only on, presets shared with the terminal.

## Open questions

- Sandbox inside Equation Studio, or a separate window?
- Do cookbook entries carry categories for grouping?
- Lighting: does "Keep lighting override" + "Lighting is authoritative" map cleanly to a
  3-way choice?
- ASCII FX presets: new store, or extend an existing ASCII settings file?

## Sources

No outside formula, algorithm or reference is introduced. The z³ + c image is an
illustration only.
