# Physics Lab — Design hand-off prompt

A self-contained brief for the design canvas. Paste everything under **Prompt** into the
design session. Delivered boards come back into this folder (`images/`, `source/`) the
same way as the [UI redesign pack](../UI-Redesign-2026-11/README.md), and feed the
implementation slice P5 #2164 of epic #2159.

Background for the team (not needed by the designer):
[Physics DSL Design Plan](../../Technical/Physics-DSL-DesignPlan.md) §3–§4.

---

## Prompt

You are designing the **Physics Lab** for Fracturing Fog (FF), a Windows desktop fractal
explorer built with Avalonia 12. Please produce boards on the design canvas, in the same
visual language as the November 2026 UI redesign pack (boards 01–38). Pay closest
attention to the Color Theme Editor and User Bulb 3D boards (11–15), the per-type Params
forms (18–19), Library (17) and Math Plane (32–34).

### What the Physics Lab is

FF already renders physics as fractals. Each pixel is a starting state of a dynamical
system (a pendulum, a star near two black holes, a particle in a potential). FF
integrates the system forward, and the pixel is coloured by its **fate**: which exit it
leaves by, which attractor it settles on, how long that takes, or how chaotic the path
is. The resulting images are **basins of attraction**, and they are usually fractal.

Today, users can type a formula only in three fixed forms: a potential V(x, y), a lens
potential or a Hamiltonian H(q, p). Each form is one text box. The Physics Lab lets users
write a **whole system** in a small text language and then explore it. Example:

```text
// Driven, damped pendulum
state theta omega
param gamma = 0.1  [0, 1]
param F     = 1.2  [0, 3]
param w     = 0.67 [0, 3]
let   s = sin(theta)
theta' = omega
omega' = -gamma*omega - s + F*cos(w*t)
energy = omega^2/2 - cos(theta)
launch theta omega
exit if abs(theta) > 40*pi
section every 2*pi/w
```

Shorthand also exists: `potential V = …` and `hamiltonian H = …` generate the equations,
`map` declares a discrete map (no time integration), `attractor NAME at X Y radius R` and
`classify EXPR` define fates. The language is pure (no loops, no files). FF works out the
derivatives itself, so it can show the user the expanded equations and the Jacobian.

The audience ranges from curious users who load an example and drag sliders, to
physicists who write their own system and want diagnostics they can trust.

### Surfaces to design

1. **System editor (its own window, dockable).** Follow the User Bulb 3D editor
   pattern. The code editor fills its pane and has syntax colouring. Errors go to a
   **Problems strip** with line:column, an underline in the text and a did-you-mean
   suggestion. Validation runs as you type (debounced) and **Apply (Ctrl+Enter)** is
   used when auto-apply is off. Add an **Examples** picker: read-only built-ins grouped
   by kind (pendulums, oscillators, flows, maps, celestial, converted shipped families),
   with search; a built-in opens as a copy when edited. Include Save / Save as / Revert,
   plus a "Convert from User Potential / User Hamiltonian" entry.
2. **Symbols panel** (beside or under the editor). List the declared state variables,
   params and lets. Show **"What FF will integrate"**, the generated equations with
   `potential` / `hamiltonian` shorthand expanded (read-only, formatted maths), and the
   Jacobian on demand (a matrix that may be large: up to 16×16).
3. **Params form for the User System type.** Use the existing per-type Params host: the
   shared frame, PropertyRow sliders, and a footer showing the `--param Key=Value` line.
   Group the sections in an inspector rail:
   - **Params** — one generated slider per declared `param`, using its range. Values are
     animatable and can be bound to audio. Eight slots at most; show what happens when a
     system declares more.
   - **Launch** — which state variables map to the X and Y axes (and Z for 3D volumes),
     fixed values for the others, an optional "solve for energy E" mode, time span,
     section period.
   - **Outcomes** — the list of fates (exit rules, attractors, classify) with a colour
     swatch each, editable via the shared Colour flyout, and a "no fate yet" colour.
   - **Colouring** — fate, time to fate, steps, energy drift, and chaos indicators (FTLE,
     fast Lyapunov indicator, MEGNO), with a short one-line explanation of each.
   - **Integrator** — tolerance, max step, max time, method (one method today; leave
     room for more).
4. **Diagnostics strip / badges** (visible on the form and in the render frame's corner).
   - **Route badge:** `GPU fp32`, `GPU fp64` or `CPU`, with the reason on hover or click
     (for example "CPU: sin needs fp64 software maths", "CPU: system too large").
   - **Model badge:** conservative / dissipative / driven, and **"physics simulation"
     vs "illustrative"**, so nobody mistakes a toy for a real model.
   - Live **energy-drift** readout (when `energy` is declared) and steps per launch.
   - All of these need an honest, plain-language explanation one click away.
5. **Inspect a pixel.** Clicking a pixel sends its path to **Math Plane** (2D or 3D) as
   an overlay trajectory. Design the hand-off moment: what the user clicks, what opens,
   and how they get back. Math Plane scripts can then animate it for explainer videos.
6. **Library.** Saved systems appear as their own kind in the existing Library (kind
   list → browser → detail pane), with import/export, favourites and recents, and a
   preview thumbnail.
7. **Empty and first-run states.** A Start view that offers "Try an example", "Write
   your own" and "Convert a formula you already have", plus a 3-line language cheat
   sheet linking to help.
8. **Error and long-running states.** Show a parse error that leaves the last good
   render on screen, a system that compiles but runs slowly (progress and cancel), and
   a node-budget refusal ("this system is too large to compile", with the reason).

### Layouts

Every surface gets three layouts that switch by the panel's own width, as in the pack:
- **docked studio** ≥ ~1500 px, with the render inside the editor (DockedRenderFrame);
- **floating** ~900–1500 px;
- **compact** < ~560 px, using the one-line compact header and one-line rows.

### Constraints (please follow exactly)

- **Colour-blind user (red/green).** Never use red vs green to carry meaning. Use
  yellow `#FFCC00` for warnings and errors and for highlights. The default fate palette
  must stay distinguishable without red/green; show it.
- **No Beginner / Power mode.** Everything is always shown; use sections and search
  rather than hiding.
- **Numbers are typeable everywhere**, with no too-short fields, and sliders where a
  range exists.
- **Long lists** (examples, saved systems) get search, grouping, favourites and recents.
- Reuse the pack's **shared components** rather than inventing new ones: Picker flyout,
  PropertyRow, Inspector shell, Compact header, Colour flyout, Docked render host,
  AudioBindingEditor, and the `Help.Topic` key on every control. New components are fine
  where needed (for example a formatted-equation view and a fate legend), but please
  name them so they can be built once.
- **Batch parity.** Every setting a user changes must map to a `--param` or flag; the
  Params footer shows it. If a control cannot, mark it on the board.
- **Help.** Mark where F1 / "Help on …" lands for each section. A language reference
  page and a page per section will be written.
- Placeholders like `[n]`, `[system name]`, `[value]` mean "real data here".

### Deliverables

- Boards: audit/map of how the Physics Lab fits FF (where it opens from: Type picker,
  Control Center, Library, Math Plane); editor docked; editor floating + compact; Params
  form sections; diagnostics and badges close-up; inspect → Math Plane hand-off; Library
  kind; Start / empty / error states.
- Avalonia implementation notes per board (as in the pack), naming the existing
  controls to start from.
- A short list of open questions for the developer, where the design needs a decision
  the brief does not settle.

### Out of scope

Fluids and other PDE simulation; user-written N-body or field engines; changes to the
retired FloatingMenu window (the Control Center is the main menu).

---

## Notes for whoever runs the hand-off

- Attach board PNGs 11–15, 17–19 and 32–34 (Math Plane) from
  `Docs/Design/UI-Redesign-2026-11/images/`, plus `Shared-Components.md`, so the designer
  sees the visual language.
- When boards come back, add them here as a mini pack (README with key decisions,
  `images/`, Avalonia notes) and link them from #2164.
- No outside formula or source is introduced by this brief. The chaos indicators it
  names are already credited in `Docs/Resources-Bibliography.md` (Cincotta & Simó 2000;
  Froeschlé, Lega & Gonczi 1997), and the integrator is too (Dormand & Prince 1980).
