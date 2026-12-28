# User System sections and the numeric-field rule

This area is tracked in [#2270](https://github.com/AloneButUnsober/FracturingFog/issues/2270).
Boards 51–53 are on the design canvas. Back to the [pack README](README.md).

| # | Board | Image |
|---|---|---|
| 51 | Audit: the five stacked cards in both hosts, and narrow numeric fields across the UI | [images/51-P2270Audit.png](images/51-P2270Audit.png) |
| 52 | User System sections: collapsible, summarised, host-aware | [images/52-P2270Sections.png](images/52-P2270Sections.png) |
| 53 | Numeric fields: one app-wide rule (`Num.Kind`) | [images/53-P2270Numeric.png](images/53-P2270Numeric.png) |

## 1. User System sections

`UserSystemSectionsView` stacks five cards: Params, Launch, Outcomes, Colouring,
Integrator. It is hosted in two places: the Params form (System tab) and the Physics Lab
inspector column. In both, Colouring and Integrator start below the first screen.

### Decisions

- **Collapsible cards with a live one-line summary** in the header, set in mono. Examples:
  - `k 0.50 · c 0.20 · h 0.25`
  - `Fate · shade 0.75`
  - `DP5(4) · tol 1e-8 · step ≤ 0.05 · budget 2e5`

  A yellow dot marks a card with a value that differs from the system text's default.
- **Open by default:** Params and Colouring. Launch, Outcomes and Integrator start closed.
  The open / closed state persists per host (workspace state), not per system.
- **Colouring:**
  - A chip row; FTLE / FLI / MEGNO stay dimmed until #2149.
  - One description line for the chosen mode. The other descriptions move to tooltips and
    help.
- **Each host gets its own layout:**
  - Params form (≥ 440 px): stacked cards, plus Expand all / Collapse all.
  - Lab column (< 440 px): a chip rail shows one section at a time, with the others as
    one-line summaries.
  - Compact: the ‹ › section switcher.
- **Placement in the Params form:**
  - The Launch and Integrator cards move to the existing **Launch** tab; P5c hid it for
    User System types, so un-hide it.
  - The System tab keeps Params, Outcomes and Colouring.
  - In the Lab they stay as sections, because the Lab has no Launch tab.
- **`--param` captions** move to each card's footer, shown when the card is open. The
  form footer keeps the full line.
- **Batch parity is unchanged:** same controls, same keys.
- **Help:** `Docs/Help/library/scattering/user-system.md` and
  `Docs/Help/authoring/physics-lab.md` must describe the new layout (help rule).

## 2. Numeric-field rule (app-wide)

### What goes wrong today

- Fluent's `NumericUpDown` puts ▲ and ▼ side by side, about 90 px together. A field
  84 px wide showed only the buttons.
- A survey of the current AXAML found, among others:
  - Color Theme Editor: 9 narrow fields;
  - User Bulb 3D: 7;
  - Animation Editor: 6 of 6;
  - Math Plane 2D: 6;
  - Scene Editor: 5;
  - Raymarch 3D form: 72 px fields with spinners.
- The Params forms have the opposite problem: fields stretch to the whole column.
- Full table on board 51.

### Rules

1. **Spinner or bare.** A field gets a spinner only when it is a Count field standing
   alone. A number beside a slider, picker, dial or compass is bare. This is PR #2269's
   rule, applied app-wide.
2. **Width by class, not by column.**

   | Class | For | Width at 100 % |
   |---|---|---|
   | `num-unit` | 0…1, %, small ratios | 64 px |
   | `num-short` | up to 6 characters (-0.866, 1234.5, 45°) | 84 px |
   | `num-count` | integers ≤ 10 000, with a stacked 18 px spinner | 96 px |
   | `num-big` | counts above 10 000, grouped digits | 120 px |
   | `num-sci` | tiny or huge reals (tolerance, zoom) | 104 px |
   | `num-coord` | high-precision coordinates, mono | stretches; never a spinner |

   Only `num-coord` stretches. Every other field left-aligns after its label.
3. **Display.**
   - |x| < 1e-3 or ≥ 1e6 shows in scientific notation (`1e-8`, `3.2e7`).
   - Integers from 10 000 up to 9 digits show grouped (`200 000`).
   - Focus shows the full stored value; the tooltip always does.
   - Input accepts `1e-8`, `2e5` and `200 000`.
4. **Overflow never hides the value.** A field grows up to 1.5 × its class width, then
   switches to scientific notation.
5. **Every number** steps with the wheel and ↑ / ↓ (Shift ×10, Ctrl ÷10). Dragging the
   label scrubs the value (existing `UnitDragBehavior`). Enter commits; Esc reverts.
6. **One helper.**
   - An attached property `ff:Num.Kind="Unit|Short|Count|Big|Sci|Coord"` plus matching
     `num-*` style classes.
   - A compact `NumericUpDown` ControlTheme with a stacked spinner.
   - `InspectorView` and `UserSystemSectionsView` use `Num.Kind` instead of fixed widths.
   **Built in #2436** (`UI.Avalonia/Controls/Num.cs`, `NumText.cs`, `Themes/NumField.axaml`) and used by `InspectorView` and
   `UserSystemSectionsView`. Where it differs from the text above: `UnitDragBehavior` moves windows with the right button and
   cannot change a value, so labels use `ff:Num.Scrub`. Whole numbers in Count and Big fields stay grouped up to 9 digits;
   the other classes change to scientific notation at a million. The spinner is one of 18 px beside the text box's own frame.
7. **Guard.** A UI test lists every `NumericUpDown` that has no Kind, has a spinner
   narrower than 96 px, or stretches. It warns first and fails once the list is clear.

The forms that break the rule today are listed on board 53, with the class each should
use.

## Suggested issues (each with a Recommended effort line)

1. `Num.Kind` helper, compact spinner theme, format and parse, and the guard test.
   Effort: medium.
2. Apply the numeric rule to the editors: Color Theme, User Bulb, Animation, Scene,
   Math Plane. Effort: medium.
3. Apply it to the Params forms and Control Center sections. Effort: medium.
4. User System sections: collapsible cards, summaries, host-aware layout, Launch /
   Integrator move to the Launch tab, and help updates. Effort: medium.
