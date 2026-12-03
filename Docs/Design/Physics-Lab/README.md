# Physics Lab — design boards

These boards answer [Design-Prompt.md](Design-Prompt.md). They feed the implementation
slice P5 #2164 of epic #2159. The background is the
[Physics DSL Design Plan](../../Technical/Physics-DSL-DesignPlan.md), §3–§4.

The boards are 39–46 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4, open
it while signed in). They continue the numbering of the
[UI redesign pack](../UI-Redesign-2026-11/README.md) and reuse its
[shared components](../UI-Redesign-2026-11/Shared-Components.md).

| # | Board | Image |
|---|---|---|
| 39 | Where the Physics Lab fits: entry points, hand-offs, layouts | [images/39-PLMap.png](images/39-PLMap.png) |
| 40 | Docked studio: code · render · inspector | [images/40-PLDocked.png](images/40-PLDocked.png) |
| 41 | Floating with the Symbols panel; compact panel | [images/41-PLFloating.png](images/41-PLFloating.png) |
| 42 | Inspector sections: Params · Launch · Outcomes · Colouring · Integrator | [images/42-PLSections.png](images/42-PLSections.png) |
| 43 | Diagnostics: route and model badges, drift, fate palette | [images/43-PLDiagnostics.png](images/43-PLDiagnostics.png) |
| 44 | Inspect a pixel → Math Plane and back | [images/44-PLInspect.png](images/44-PLInspect.png) |
| 45 | Library › Systems, Examples picker, Convert from User Potential / Hamiltonian | [images/45-PLLibrary.png](images/45-PLLibrary.png) |
| 46 | Start, parse error, slow render, node-budget refusal, other edge states | [images/46-PLStates.png](images/46-PLStates.png) |

## Key decisions

- **One window, three layouts.** The window switches layout by its own width, using the
  same breakpoints as `DockedRenderLayout`:
  - **Docked studio** (≥ ~1500 px): code, the render mirror and the inspector side by side.
  - **Floating** (~900–1500 px): code and inspector, with the render in its own window.
  - **Compact** (< ~560 px): one-line header and one-line rows. Code is never shown at this
    width; "✎ Edit…" opens the full Lab.
- **One set of inspector sections, two hosts.** The Lab's inspector and the User System
  Params form show the same sections: Params, Launch, Outcomes, Colouring, Integrator,
  plus Symbols in the Lab. Both use the shared Inspector shell and PropertyRow.
- **Generated params.** Each `param` line becomes a slider row with its declared range,
  ∿ (animate) and ♪ (bind to audio), stored in `UserSysP0…P7`.
  - A system with more than 8 params keeps the extras fixed at their declared values.
    The form says so in a yellow note (open question 2).
- **"What FF will integrate."** A read-only formatted view (new `FormulaView`) shows the
  equations with the `potential` / `hamiltonian` shorthand expanded.
  - The Jacobian is computed on demand, shown as a grid with zero cells dimmed or as a
    sparse list, up to 16 × 16.
- **Honesty, one click away.**
  - Route badge: `GPU fp32` / `GPU fp64` / `CPU`, with the reason.
  - Model badge: conservative / dissipative / driven, plus "Physics simulation" vs
    "Illustrative".
  - Energy-drift readout, read as "not a check" for systems meant to lose energy.
  - All three appear in the Lab header and in the render corner. Each opens a
    plain-language card with a Help link.
- **Inspect → Math Plane.**
  - Pick the pixel with the Inspect tool or J (the existing #2000 key). Hover shows the
    fate; a click pins a card.
  - From the card: "Show path here" (overlay only), "Open path in Math Plane" (adds a
    `trajectory … user` / `orbit3 … user` object, P7 #2166) or "Copy statement".
  - Return with the "← Back to Physics Lab" chip or Alt+←. Math Plane scripts animate the
    path for explainer videos.
- **Library.**
  - Systems is a new Library kind (#2071), with search, filter chips, favourites, recents
    and groups (Pendulums, Oscillators, Flows, Maps, Celestial, My systems).
  - Built-ins are read-only and copy on first edit. Import goes through `ImportedJson`;
    the store is a `TolerantJsonList`.
- **States.**
  - A parse error keeps the last good render on screen with a yellow banner. The
    Problems strip shows line:column, a did-you-mean and Apply fix (Ctrl+.).
  - A slow render streams rows in, with progress, Cancel and a quarter-size quick look.
  - A system over the node budget is refused, with a breakdown of where the nodes go
    (equations, Jacobian, biggest equation) and suggestions.
- **Colour.** Nothing carries meaning by red vs green. Yellow `#FFCC00` is kept for
  warnings, errors and highlights, so the default fate palette leaves it out:
  - The palette is `#4881F2`, `#F28518`, `#8C4D81`, `#E0F285`, `#85F2BB`, `#1313BF`,
    `#818C4D`, plus `#2A2A2A` for "no fate yet".
  - The minimum ΔE76 between any two entries is about 30 under simulated protan, deutan
    and tritan vision (see Sources).
- **Batch parity.** Every control maps to a `--param` key, shown grey on board 42 and
  in the footer. No control on these boards is live-only. Viewing the Jacobian and the
  symbols changes nothing that renders.
- **Help.** A dashed `F1 · key` chip marks where F1 / "Help on …" lands for each section:
  `physlab.params`, `physlab.launch`, `physlab.outcomes`, `physlab.colouring`,
  `physlab.integrator`, `physlab.symbols`, `physlab.route` and `physlab.inspect`. A
  language reference page and one page per section follow (P10 #2168).

## New components (build once)

| Component | What it is |
|---|---|
| `FormulaView` | Renders a `RealExpression` tree as formatted maths; used for equations and Jacobian cells. Try the existing `UI.Avalonia/Latex` control first. |
| `FateLegend` | Swatch · name · rule · share of pixels; the swatch opens the Colour flyout. Also used as the render-corner legend. |
| `RouteBadge` | Pill with the route and a flyout giving the reason. |
| `ModelBadge` | Kind pill plus a "Physics simulation" / "Illustrative" pill, each with a flyout. |
| `DriftReadout` | Median and maximum relative energy drift, steps per launch, and the number of launches that hit the step cap. |

## Avalonia notes by board

- **39–41 (window):**
  - `PhysicsLabView` implements `IDockedRenderClient` inside `DockedRenderFrame`. It
    places `RenderMirrorView` when docked and shows the Dock / Snap strip when floating.
  - The code pane is `DslCodeEditor` + `DslHighlighter`, with a new "system" grammar
    (the keywords of plan §3.1–§3.2) and `DslCompletionUi`. Validation is debounced by
    1200 ms.
  - The inspector is `InspectorView`, with a schema built from the parsed system. The
    same schema backs `ParamsTemplate.UserSystem` in `ParamsForms`.
  - The header uses the Picker flyout for the system and for Examples.
- **42:**
  - PropertyRow rows bound to `UserSysP*` (`FractalAnimatableParamsMap`); ∿ and ♪ open
    the existing Animation and `AudioBindingEditor` flows.
  - Launch axes are ComboBoxes over the state names. Their ranges are two-way with the
    view (pan / zoom).
  - Tolerance uses `SegChoice` plus a typeable value.
  - FTLE / FLI / MEGNO are enabled once P2 #2149 lands.
- **43:**
  - Badge reasons come from the compile result: GPU emitter, parity probe or node budget.
  - The model kind is derived from the AST (explicit `t` → driven; damping terms →
    dissipative). "Illustrative" is metadata on the system.
  - On the floating render window, the corner badges go through the existing CPU overlay
    path (`FractalOverlayControl`). The native surface hides Avalonia overlays; see
    `Docs/Technical/Docked-Render-Host-Spike-2067.md`.
- **44:**
  - Extend the existing J → `SendPathToMathPlane` (#2000) to `UserSystemBasins`.
  - Math Studio gets a Back chip, and Alt+← returns to the Lab.
  - The scene is `--param MathPlaneScene`, so explainer videos render headless.
- **45:**
  - A new `AssetKind` for Systems in the Library browsers (#2071).
  - Thumbnails are small offscreen renders cached by a hash of the system text. Striped
    tiles on the board are placeholders.
- **46:**
  - The last good compiled system is kept while the text has errors.
  - The node-budget breakdown comes from the P0 #2160 budget check.

## Open questions for the developer

1. **Key names.** The plan fixes `UserSysP0…P7`. The other keys shown are proposals:
   system text, axes, fixed values, tolerance, colouring and fate colours
   (`UserSysSource`, `UserSysAxisA` …).
2. **More than 8 params.** Freeze the extras (as drawn), or let the user mark which 8
   animate (`param … animate`)?
3. **Fate colours.** Store them per system (in the text or as metadata), or per region?
4. **Attractor settling (P6).** Take the radius from the text only, or add a Settle time
   control to Outcomes?
5. **"Illustrative".** Set by example authors only, or also a user toggle on their own
   systems?
6. **GPU fp32.** When the parity probe fails, offer "Allow GPU fp32", or never?
7. **Inspect tool.** A mode on the main render toolbar, or only in the Lab's docked view?
8. **Saving from the Params form.** Can the form (no code) also "Save as system", or only
   the Lab?
9. **3D launch volumes (P8).** Add a Z row to this Launch section, or a separate volume
   panel?
10. **Fate palette.** Confirm the proposed palette before it ships as the default.

## Placeholders and the render shown

- `[n]`, `[value]`, `[budget]`, `[time]`, `[date]`, `[system name]` and `[col]` mean
  "real data here".
- The basin image and the trajectory on boards 40–46 were computed for these boards with
  `source/basin_mockup.py`:
  - the magnetic pendulum shown in the editor (k 0.5, c 0.2, h 0.25);
  - semi-implicit Euler, dt 0.015, 3000 steps, 480 × 300 launches;
  - coloured by nearest magnet once settled, shaded by settle time.
- That image is an illustration of the UI, not an FF render or a reference result.

## Files

| Path | What |
|---|---|
| `images/NN-*.png` | Boards 39–46 |
| `source/*.dc.html` | Board sources; re-render with `../UI-Redesign-2026-11/source/render_boards.py` after copying them there |
| `source/pl-fate.jpg`, `source/pl-ttf.jpg` | The two render images the boards show |
| `source/basin_mockup.py` | Script that computed them (numpy + Pillow) |

## Sources

- **Chaos indicators and integrator.** Already credited in
  `Docs/Resources-Bibliography.md`: Cincotta & Simó 2000; Froeschlé, Lega & Gonczi 1997;
  Dormand & Prince 1980. This pack adds no formula of its own.
- **Colour-vision simulation.** The
  fate palette was checked by simulating protan, deutan and tritan vision with the
  severity-1.0 matrices from Machado, Oliveira & Fernandes, "A Physiologically-based
  Model for Simulation of Color Vision Deficiency", IEEE Transactions on Visualization
  and Computer Graphics, 2009.
  - Already in `Docs/Resources-Bibliography.md` (IEEE TVCG 15(6), 2009, used by
    `CvdAnalysis.cs`); that entry now also names this design-time use.
  - The check was a design-time step. FF ships the palette, not the simulator.
- **Example systems.**
  - The magnetic pendulum is a common demonstration system, used here only for the
    mockup. When it ships as a built-in example (#2051), that slice credits it.
  - The Hénon–Heiles Hamiltonian in the Convert example is the shipped family's, already
    credited.
- **Prior art.** Basins.jl is noted in the plan §9. FF claims no new method here.
