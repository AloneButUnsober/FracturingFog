# Physics in the equation language — Feasibility and Design Plan

Status: **filed** (2026-12-03) as epic **#2159**; §8 maps each slice to its issue. UI design
hand-off: [Design-Prompt.md](../Design/Physics-Lab/Design-Prompt.md).

**Question.** Can FF's equation language (2D and 3D) be extended so users write
physics — the systems FF already renders and those planned in
[Theoretical-Fractal-RnD.md](Theoretical-Fractal-RnD.md) §2.10–§2.11 and §3.7–§3.9 — and
what UI would ad hoc physics rendering need?

**Verdict: feasible.** About half of the foundation already exists. `RealExpression`
(#1994) parses real expressions of named variables with the shared front end, takes
symbolic derivatives and compiles to delegates. Three physics families already run user
formulas through it: User Potential, User Lens and User Hamiltonian. What is missing
is mostly generalisation and plumbing. Four pieces carry the risk:

1. **A general ODE system form.** Today only conservative forms are writable: V(x, y),
   U(x, y, z), or H(q, p). Damping and driving (pendulums #2051) and arbitrary state
   are not.
2. **A GPU route for user formulas.** That needs a `RealExpression` → HLSL emitter and,
   for fp64, software transcendentals. The second is a known blocker already open for
   three built-in families under #2049.
3. **Shared subexpressions in the compiler.** Gradients, Jacobians and Hessians multiply
   the tree, and today every derivative compiles as a separate, unshared tree.
4. **The UI.** One text box per formula today; a usable physics lab needs an editor,
   generated controls, launch and outcome panels, diagnostics and trajectory inspection.

Fluids and other PDEs stay out of scope; see Theoretical-Fractal-RnD §2.12.

---

## 1. What exists

| Piece | What it does | Where |
|---|---|---|
| Shared front end (#1101) | One grammar for the 2D and 3D languages: `let`, statements as shadowing, `if … then … else`, `?:`, member access, did-you-mean errors. Pure, loop-free, always terminates. | `Equations/EquationFrontEnd.cs` |
| 2D language | Complex values; slots `z c n prev iter`; interpreter + CalcGen lowering (SIMD, DD/QD, perturbation). Exact `dz/dc` for holomorphic trees. | `Equations/SandboxExpression.cs`, `CalculatorGen/Language/CalcGenLowering.cs`; spec [Equation-Language.md](Equation-Language.md) |
| 3D (User Bulb) language | Real / vec3 / quat values, `.x .y .z .w`, bulb function table; numerical-DE raymarch. | `Engine/Models/SandboxBulbExpression.cs` |
| **`RealExpression`** | Real, multi-variable. `Derivative(k)` symbolic (chain, product, quotient, pow, piecewise), simplified as built. `Laplacian()`. `Compile()` → `Func<double[], double>` via `System.Linq.Expressions`. `Eval()` for independent checks. Refuses complex-only functions. **No common-subexpression sharing.** | `Equations/RealExpression.cs` |
| User Potential (#1994) | V(x, y) → forces from symbolic −∇V; optional rotating frame; `exit if` in x, y, vx, vy, t. | `Engine/Scattering/UserPotential.cs` |
| User Lens (#1995) | U(x, y, z) for the black-hole shadow trace; ∇U symbolic; Laplacian used to tell the user whether U is a vacuum spacetime. | `Engine/Scattering/UserLens.cs` |
| User Hamiltonian (#1997) | H(q, p) up to 4 degrees of freedom; Hamilton's equations from the symbolic gradient; fixed coordinates, energy solve-for, exit rule. | `Engine/Scattering/UserHamiltonian.cs` |
| ODE core (#1923) | `IScatteringSystem` (Derivative, Classify, MaxStep, Observe); Dormand–Prince 5(4), state dimension ≤ 16. | `Engine/Scattering/ScatteringIntegrator.cs` |
| GPU ODE template (#2049) | A family supplies `FamDeriv`, `FamMaxStep`, `FamInit`, `FamObserve`, `FamClassify` as HLSL, constants via `FP(i)`; FXC (D3D11) and DXC → SPIR-V (Vulkan); resumable for TDR safety. cs_5_0 doubles have no divide / sqrt / pow (refined by Newton); **no double transcendentals.** | `Rendering.D3D/OdeKernelSource.cs` |
| DSL → HLSL precedent | ColorGen emits its palette language to HLSL (float). | `ColorGen/Emitters/ColorGenHlslEmitter.cs` |
| Math Plane 2D / 3D | Statement languages. `trajectory` / `orbit3` / `geodesic` draw one launch of a **fixed** family; 3D `surface explicit / parametric / implicit` from formulas; scripted steps. | `Abstractions/Models/MathPlaneScene.cs`, `MathPlane3DScene.cs`, `MathPlaneTrajectory.cs`, `MathPlaneScript.cs` |
| Batch parity | User sources are `FractalParameters` strings (`UserHamSource`, `UserPotentialSource`, …), so they ride the region snapshot → `--param` and the Command builder with no extra work. | `Engine/Models/FractalRegion.cs` |
| UI | The Physics Basins params form has text boxes per formula (`PhysicsBasinsForm.axaml`), bound in `FractalParamsViewModel`. Separate editor windows exist for ColorGen, colour themes and equation morphs. | `UI.Avalonia/Views/ParamForms/`, `UI.Avalonia/Views/` |

## 2. What current and planned work needs from the language

"Fit" says whether the DSL is the right tool: **good** (the user writes the physics),
**partial** (the user writes a function the engine consumes), **no** (engine work; a
language adds nothing).

| Work | Needs | Fit |
|---|---|---|
| Hénon–Heiles, restricted three-body, Mixmaster, magnetised BH, spinning binaries (shipped) | Already expressible through User Potential / Hamiltonian for the conservative ones. Twins prove the language (golden tests, §7). | good |
| Pendulums #2051 (magnetic pendulum, double pendulum) | **Damping, driving, time-dependent forces, attractor classification** ("which magnet"). | good — needs §3.1 |
| Percolation #2052 | Lattice algorithm. | no |
| Kerr #2050 | Fixed geodesic equations; a user metric is research, not a slice. | no (for now) |
| Spike #2131 Mandelbrot lens | Complex-plane potential; a **user thin lens ψ(x, y)** generalises it: deflection = ∇ψ, magnification from the Hessian. | partial — Hessian (§3.3) |
| Spike #2132 spectral Buddhabrot | A user **phase weight** expression (ω·n default, action sums). **Not needed** (spike, 2026-12-27): ω·n is done by counting n mod p (#2413), and an action sum showed nothing. | partial — 2D language |
| Spike #2133 ODE deep zoom | Offset form f(X + δ) − f(X) without cancellation: an AST transform like the deep-zoom AST plans (#1253). | partial — later R&D |
| A6 #2140 web lensing | Fixed pipeline; a user ψ for test lenses is a bonus. | partial |
| A7 #2141, A10 #2144, A11 #2145 test particles | A **user host potential Φ(x, y, z)**, gradient symbolic (the User Lens pattern). The engine owns particles and rendering. | partial |
| A8 #2142 N-body, A2 #2136 fields | A user **power spectrum P(k)** expression at most. | partial |
| A9 #2143 reionization | A user threshold / efficiency expression at most. | partial |
| A12 #2146 inflation bubbles | Nucleation-rate expression at most. | partial |
| A4 #2138, A5 #2139 procedural galaxies and stars | Profile functions (disc, bulge, IMF) as user expressions. Procedural models, labelled as such. | partial |
| B1 #2149 MEGNO / FLI | **Jacobian of the system** for the variational equations. Symbolic derivatives make it automatic for every user system. | good — §3.3 |
| B2 #2150, B3 #2151 stability maps, rings | User perturbing potentials; same system form. | good |
| B4 #2152 Roche surfaces | Already writable as a Math Plane 3D `surface implicit` of the Roche potential. | good (exists) |
| B5 #2153 barred galaxies | Planned as a user-potential preset; needs a rotating pattern speed (the rotating frame exists in User Potential at unit Ω; generalise). | good |
| B6 #2154 GW chirp | Fixed formulas. | no |
| #2048 follow-ups: Duffing, driven pendulum, standard map, Störmer, double gyre, symplectic integrators | Driven / dissipative ODEs, maps (discrete steps), time-periodic sampling (stroboscopic sections). | good — §3.1, §3.2 |

The pattern: the language should describe **systems and the scalar functions engines
consume**, not engines. Particle engines, FFT fields, lattices and ray tracers stay code.

## 3. Language design

### 3.1 One system form, parsed in two layers

A **system text** is a short list of statements, one per line, in the Math Plane style
(keyword first, errors with line and column). Every right-hand side is a `RealExpression`,
so the syntax, functions, `let` and conditionals are exactly the equation language's.

```text
// Driven, damped pendulum (illustrative syntax, not final)
state theta omega                 // state variables, dimension <= 16
param gamma = 0.1  [0, 1]         // named constant: slider range, animatable
param F     = 1.2  [0, 3]
param w     = 0.67 [0, 3]
let   s = sin(theta)              // shared definition, visible below
theta' = omega
omega' = -gamma*omega - s + F*cos(w*t)
energy = omega^2/2 - cos(theta)   // monitored, not enforced
launch theta omega                // pixel axes: two state variables
exit if abs(theta) > 40*pi        // optional fate rule (as today)
section every 2*pi/w              // optional stroboscopic sampling for driven systems
```

Shorthand forms that generate equations:
- `potential V = …` generates x′ = vx, vx′ = −∂V/∂x, … for the declared positions
  (today's User Potential, now in any dimension and with extra force terms added
  per equation).
- `hamiltonian H = …` generates Hamilton's equations (today's User Hamiltonian).
- `map` instead of `'` declares a **discrete map** (`x -> x + y`, standard map,
  Hénon map): the same launch, fate and indicator machinery with no integrator.

Variables always available: `t` (time), declared state, declared params. A `grad(f, x)`
/ `d(f, x)` builtin is resolved at build time by `RealExpression.Derivative`, so forces
can be written from potentials inline.

### 3.2 Outcomes and classification

Basins need a fate per launch. Three forms, in order of cost:
- `exit if COND` — a true/false rule: the first true rule ends the trace, fate = its
  number (0, 1, … in order). `exit FATE if COND` gives the fate as a formula (rounded
  down; negative or not a number keeps going). *As built in P1 (#2161); the plan first
  reused today's "≥ 0 is a gate" rule, which "Open as user system" now writes as
  `let exitrule = …` + `exit exitrule if exitrule >= 0`.*
- `attractor NAME at X Y … radius R` — settle detection for dissipative systems: a fate
  when the state stays within R of the point for a set time.
- `classify EXPR` — evaluated at the end time: rounds to a basin index; a negative value
  is no fate (for a double-well potential write `x > 0 ? 1 : 0`, not `sign(x)`, whose −1
  would be "no fate").

Colourings take the fate, time to fate, steps, the energy-drift channel, and the §3.3
indicators.

### 3.3 What the system derives for free

Symbolic derivatives make several costly features automatic:
- **Jacobian** J_ij = ∂f_i / ∂y_j → variational equations → **FTLE, fast Lyapunov
  indicator and MEGNO** (Froeschlé, Lega & Gonczi 1997; Cincotta & Simó 2000) for every
  user system. This is B1 #2149's core, so B1 should be built on this form instead of
  per family.
- **Hessian** of a lens potential → convergence, shear and magnification for a user thin
  lens (#2131, A6).
- **Laplacian** → already used for honesty checks (User Lens). Generalises to "is this
  potential harmonic here?" and "is this flow divergence-free?" readouts.
- **Energy drift** → for a declared `energy`, the panel shows the relative drift;
  conservative systems that drift reveal integrator trouble, and the help can say which
  systems are not meant to conserve it.

### 3.4 Compilation

**CPU.**
- *Fused system delegate:* compile all right-hand sides, plus the Jacobian when an
  indicator is on, into one `Expression.Block` that writes a `Span<double>`. Today each
  gradient component is a separate delegate over a `double[]`.
- *Shared subexpressions:* hash-cons `RNode`s while building (structural equality) and
  emit each repeated node once as a block variable. Without it, the Jacobian of a
  10-variable system repeats the same `sin`, `sqrt` and `r^-3` terms many times.
- *Size cap:* reuse CalcGen's idea (`CalcGenLowering.MaxNodes`): refuse with a reason
  past a node budget, instead of compiling something pathological.
- *As built (P0 #2160):* `RealSystemFunction` compiles values (+ optional Jacobian) into one
  `Action<double[], double[]>` — arrays, not `Span<double>`, because
  `System.Linq.Expressions` cannot take byref-like parameters. Structural merging happens
  at compile time (`RCanon`), not in a global intern table. Derivatives and let-inlining
  are memoised by node reference (a let chain that reads each name twice was exponential).
  Budgets: `MaxDistinctNodes = 20000` at compile, `MaxDepth = 1000` at parse (deep trees
  overflowed the stack in the recursive passes). The four existing users (User Potential,
  User Lens, User Hamiltonian, real Newton) now step through fused delegates; outputs are
  bit-identical to the old separate delegates.

**GPU.**
- *Emitter:* a `RealExpression` → HLSL emitter writes `FamDeriv`, `FamClassify` and
  `FamObserve` for the #2049 template, with params as `FP(i)`. ColorGen's HLSL emitter
  is the precedent. Shared subexpressions become HLSL locals.
- *fp32 route:* HLSL intrinsics cover every function. Use it opt-in, judged by the #2049
  pass rule (max(1e-4, 2× CPU floor)).
- *fp64 route:* `+ − × compare` are native; divide and sqrt reuse the template's Newton
  refinement. **Transcendentals (sin, cos, exp, log, pow) need a software double
  library in HLSL.** The same blocker is open for Magnetised BH, Mixmaster and BH ring
  under #2049, so it should be one shared slice. Until then a system that uses a
  transcendental runs fp64 on the CPU, and the UI says why. *As built (P4 #2163):* the
  library is FDLIBM 5.3 ported to HLSL, and user systems run fp64 on the GPU; see §8.12.
- *Vulkan:* the same HLSL via DXC, as the template already does.
- *As built (P3 #2162):* see §8.2. `FamObserve` stays empty (user systems record
  nothing along the way yet); the time-limit `classify` runs on the host from the final
  state.

**Deep zoom.** Offset-form perturbation for flows (#2133) is an AST rewrite
(f(X + δ) − f(X) expanded so the large terms cancel symbolically), the same family of
problem as the deep-zoom AST plans (#1253). Keep it as later R&D; nothing in §3.1
blocks it.

### 3.5 3D

- **3D launch spaces.** A system may map three state variables to a launch volume. The
  fates fill a 3D grid rendered by the Cosmic Web volume raymarcher (#2024), which is
  already a #2048 follow-up ("3D launch-space basins").
- **Trajectories in Math Plane.** `trajectory NAME user "SYSTEM" A B` (2D) and
  `orbit3 NAME user "SYSTEM" A B C` (3D) draw one launch of a user system, reusing the
  #1993 / #1996 path code. "Send this pixel's path" (#2000) works for user systems.
- **Flow fields.** A 2D `flow NAME "SYSTEM"` statement draws streamlines of the vector
  field (the phase-portrait idea of #1553, for real systems).
- **vec3 values.** Later, reuse the bulb builder's value kinds so `r = vec3(x, y, z)`,
  `length(r)`, `dot`, `cross` work in system text. Not needed for the first slices;
  scalar components are enough.
- **The User Bulb language itself does not gain physics.** It describes
  distance-estimated surfaces, a different job. It shares the front end and the
  function table, so functions added for physics (for example `erf`) appear in both
  where they make sense.

### 3.6 Safety, persistence and batch

- **Safety:** the language stays pure, loop-free and terminating, with no BCL exposure.
  Compiled trees are closed expression trees, not user C#, in line with the user-code
  surface reduction plan.
- **Persistence:** one system text in one `FractalParameters` string, plus eight generic
  numeric slots (`UserSysP0` … `UserSysP7`) bound to declared `param`s in order. Those
  slots go in `FractalAnimatableParamsMap`, so params animate and take the audio bus.
- **Batch:** the text and slots ride the region snapshot, so `--param` and the Command
  builder need nothing new beyond a parse round-trip test. A system the GPU cannot run
  renders on the CPU headless as live.
- **Store:** saved systems in a store using `TolerantJsonList` (the #964 lesson), import
  through `ImportedJson` (#1212), listed in the Library section (#2071). Built-in
  examples are read-only.

### 3.7 New family or generalise the old ones?

**Recommendation: a new family, `UserSystemBasins`.** Keep User Potential and User
Hamiltonian working unchanged, and add a "Open as user system" action that converts
their sources to the system form (`potential V = …` / `hamiltonian H = …`). Golden
tests hold the converted forms to the old renders. Retire the old forms only if the
user decides to later. This avoids migrating saved regions now.

## 4. UI for ad hoc physics

A **Physics Lab** made of a params form for `UserSystemBasins` plus an editor window,
following the ColorGen / colour-theme editor pattern.

| Area | Contents |
|---|---|
| **System editor (window)** | One text box for the system; syntax colouring; error spans and did-you-mean in the existing format; validation debounced (1200 ms, as the equation editor); examples dropdown (read-only built-ins: pendulums, Duffing, double gyre, Hénon map, standard map, plus the converted shipped families). |
| **Symbols panel** | Declared state, params, `let`s, the generated equations (expanded view of `potential` / `hamiltonian` shorthand), and the Jacobian on demand, so users can see what FF will integrate. |
| **Params (generated)** | A slider per `param`, using its range; animatable; values in the `UserSysP*` slots. |
| **Launch** | Which state variables map to X / Y (and Z for volumes); values of the rest; optional energy solve-for (today's User Hamiltonian pattern); time span and section period. |
| **Outcomes** | Exit / attractor / classify rules with a colour per fate. Colours follow the colourblind-safe defaults (no red/green pairs; yellow `#FFCC00` for errors). |
| **Colouring** | Fate, time to fate, steps, energy drift, FTLE / FLI / MEGNO. |
| **Integrator** | Tolerance, max step, max time, method (Dormand–Prince now; symplectic later, a #2048 follow-up). |
| **Diagnostics** | Energy-drift readout; steps per launch; the **route badge**: GPU fp32 / GPU fp64 / CPU, with the reason ("CPU: sin in fp64"); a **model badge**: conservative, dissipative or driven, and "physics simulation" vs "illustrative" where a system is procedural. |
| **Inspect** | Click a pixel → its trajectory in Math Plane 2D or 3D (the #2000 send-pixel path), scriptable with Math Plane steps for explainer videos. |
| **Library** | Saved systems listed with the other assets (#2071); import/export through the JSON safeguard. |

**Help:** a language reference page in `Docs/Help/` with tagged samples parsed by a test
(the `DocsEquationSamplesTests` precedent), a page per form section, `Help.Topic` keys on
the new controls, and honesty notes per badge. **Batch:** the Command builder already emits
`--param`; add the parse round-trip test, and a `DetectGaps` entry if any control is
live-only.

## 5. What it does not do

- No PDEs or fluids (Theoretical-Fractal-RnD §2.12). PDEs are revisited as a separate engine with declarative
  field system text in [Dynamical-Systems-Platform-DesignPlan.md](Dynamical-Systems-Platform-DesignPlan.md)
  §4.3 / §6.3 (epic #2233); fluids stay parked.
- No user-written engines: N-body, FFT fields, lattices and ray tracers stay code; the
  language supplies their scalar functions (§2).
- No user metrics for general relativity; Kerr (#2050) is fixed code.
- No loops or mutable state in the language; maps get iteration from the engine.

## 6. Risks

| Risk | Mitigation |
|---|---|
| Derivative blow-up (Jacobian / Hessian of a large system) | Shared subexpressions (§3.4); node budget with a clear refusal. |
| fp64 GPU needs transcendentals | One shared software-double slice with #2049; CPU fallback with a stated reason meanwhile. |
| Chaotic systems make CPU/GPU parity statistical | The #2049 pass rule and probe, not bit equality. |
| Users read illustrative systems as real physics | Model and honesty badges in UI and help. |
| Scope creep toward a general simulation language | §5 boundaries; engines stay code. |
| Two ways to write the same physics during transition | The conversion action and golden tests (§3.7). |

## 7. Verification (independent checks)

- **Golden twins.** Hénon–Heiles and the restricted three-body problem written as system
  text must match the built-in families: same fates on ≥ 99 % of pixels at the same
  tolerance, and the remaining pixels confined to basin boundaries (as the #2049 probe
  measures).
- **Derivative check.** Symbolic Jacobians against central finite differences on random
  states (`Eval()` is already the independent interpreter).
- **Indicator check.** MEGNO tends to its regular-orbit value on a known regular orbit
  and grows linearly on a known chaotic one (Cincotta & Simó 2000).
- **Conservation check.** A conservative system's declared energy drifts by no more
  than the tolerance implies; a damped one's decreases monotonically.
- **GPU parity.** Emitted HLSL against the CPU delegate on random states (pointwise,
  before any integration), then fates under the #2049 pass rule.
- **Round trip.** System text → params → `--param` → system text is exact.

## 8. Proposed slices

Filed under epic #2159; each issue carries a `Recommended effort` line (CLAUDE.md).

| # | Slice | Depends on | Effort |
|---|---|---|---|
| P0 #2160 | `RealExpression`: shared subexpressions, fused system delegate, node budget | — | high |
| P1 #2161 | System text parser (`state`, `param`, `let`, `'` equations, `potential`, `hamiltonian`, `exit if`, `classify`, `launch`) + `UserSystemBasins` family on the CPU + golden twins + batch round trip + minimal params form | P0 | xhigh |
| P2 → #2149 | Jacobian / variational equations + FTLE / FLI / MEGNO colourings for user systems (**fold into B1 #2149**) | P1 | xhigh |
| P3 #2162 | `RealExpression` → HLSL emitter + fp32 GPU route | P1, #2049 template | xhigh |
| P4 #2163 | Software double transcendentals in HLSL (**shared with #2049**: Magnetised BH, Mixmaster, BH ring) + fp64 GPU route | P3 | xhigh |
| P5 #2164 | Physics Lab UI: editor window, symbols panel, generated sliders, launch / outcome / colouring / integrator panels, diagnostics and badges, store + Library | P1 | high |
| P6 #2165 | Dissipative extras: `attractor` settle detection, `section every`, `map` systems | P1 | high |
| P7 #2166 | Math Plane: `trajectory … user`, `orbit3 … user`, `flow`; send-pixel for user systems | P1 | high |
| P8 #2167 | 3D launch volumes through the #2024 raymarcher | P1 | high |
| P9 (in hosts) | Scalar-function hooks for engines: user thin lens ψ (#2410, after spike #2131 / A6), host potential Φ (A7 / A10 / A11), P(k) (A2 / A8) — each lands inside its own slice, not as a separate one | P0 | per host slice |
| P10 #2168 | Help: language reference, tagged-sample test, form pages, `Help.Topic` keys | P1, P5 | medium |
| Later | vec3 values in system text; offset-form AST for deep zoom (#2133); symplectic integrators (#2048 follow-up) | — | — |

### 8.1 P1 as built (#2161)

- **Language** (`Equations/RealSystem.cs`): every §3.1 statement plus `init NAME = EXPR`
  (launch values of the other variables, in order), `init NAME >= 0 where L = R` (a
  bisected solve, as User Hamiltonian's energy solve), `forbid if`, `exit FATE if`,
  `maxstep = EXPR` and `vx' += …` (adds a force to an earlier or generated equation).
  Errors give the system text's own line and column; a `let` used above its line says so.
  `section every` was read with a warning and `attractor` / `map` were errors pointing to
  P6 #2165 (all three now work, §8.3). At most 16 state variables (one less when the equations read `t`, which is
  then carried as a state variable so every Runge–Kutta stage sees its own time); fates
  0–15.
- **Params are variables, not constants**: sliders, animation and audio change them
  without recompiling (the compiled model is cached by text alone). The first eight are
  the slots `UserSysP0..P7`; more keep their declared values, with a warning.
- **Family** `UserSystemBasins` (`Engine/Scattering/UserSystem.cs`,
  `Engine/Calculators/UserSystemCalculator.cs`) on the shared Dormand–Prince core, with
  adaptive AA, low-res preview and a yellow frame for a text that does not parse.
- **Default** is the §3.1 pendulum with γ = 0.5, F = 1.35 and exits at ±20π (FF's picks):
  the illustrative γ = 0.1, F = 1.2 left most launches undecided at the 200-unit time
  limit.
- **Twins** (Hénon–Heiles Section, three-body Fates) agree with the built-in families on
  ≥ 99 % of pixels in the tests, every difference on a basin boundary; a damped pendulum's
  energy, computed by the test from the recorded states, never rises.
- **Batch**: the text, slots and integrator settings are region-snapshot keys, so
  `--param UserSysText=…` round-trips exactly (a text given alone takes its declared
  param values).
- **Minimal form** in the Physics Basins template: text box, one slider per declared
  param, integrator settings, and "Open as user system" on the User Potential / User
  Hamiltonian panels. The full editor is P5 #2164.

The first visible result is P0 + P1 + a minimal form: a user can write the driven
pendulum above and see its basins. P2–P4 make it fast and scientific; P5 makes it
pleasant. P9's hooks are comments on #2131, #2136, #2140, #2141, #2142, #2144 and
#2145; P2's scope note is on #2149 and P4's sharing note on #2049.

### 8.2 P3 as built (#2162)

- **Emitter** (`Equations/RealExpressionHlsl.cs`): writes the canonicalised tree of P0
  (`RCanon`) as HLSL. A node used more than once, or a chain nested deeper than 24, becomes
  a local, so the text grows linearly. The arithmetic follows the *compiled CPU delegate*,
  not textbook maths: `x^n` for a constant integer 1 ≤ |n| ≤ 4 is a product, other powers
  keep `Math.Pow`'s sign rule, `round` rounds halves to even, `mod` is a − b·floor(a/b),
  `clamp` orders its bounds, and `&&` / `||` / `!` / `?:` treat any non-zero value as true.
  HLSL has no float `asinh` / `acosh` / `atanh`; the prelude writes them from the
  logarithmic forms of NIST DLMF §4.37(iv) (bibliography `dlmf-inverse-hyperbolic`), and
  `sinh` / `cosh` / `tanh` from `exp` so FXC and DXC agree. Integer literals below 2^24 are
  written exactly; others go through the template's `RL()`. The node budget is the CPU's
  (20000 distinct nodes): a system the CPU refuses is not emitted either.
- **Template hook** (`Rendering.D3D/OdeKernelSource.cs`): a family that defines
  `FAM_MAXSTEP_T` supplies `FamMaxStepT(y, t)`, because a user `maxstep` rule and the
  time-limit landing read `t`. Families without it are unchanged.
- **Family** (`Engine/Scattering/UserSystemGpu.cs`): `FP(0)` time limit, `FP(1)` step cap,
  `FP(2 + k)` param k, so sliders, animation and audio never rebuild the shader. Exits end
  a trace as fate 2 with the exit's fate as the body; the time limit returns body 16 and
  the host applies `classify` to the final state. Launch inits, the bisected solve, forbid
  rules and the first check stay on the host, as on the CPU. The family key is the SHA-256
  of the HLSL, so each system is its own shader, cached by the backends' blob cache (#456).
  Both backends now cap their in-memory shader / pipeline table at 48 (cleared when full),
  since every edited system text adds one.
- **Route** (`UserSystemCalculator`): opt-in through the new `UserSysGpuPrecision`
  (default Double, which stayed on the CPU until P4 #2163; since then it traces in fp64 on
  the GPU, §8.12). With GPU render on and precision
  Single the frame goes through `OdeGpuFrame` (Auto measurement per system;
  `FF_GPU_USER_SYSTEM`, else `FF_GPU_ODE`). Every refusal has a reason on the status bar
  and batch stderr: precision Double, no GPU backend, a system text error, a system with
  no GPU form, a preview frame, or a shader that did not compile (remembered per system and
  backend, so a bad shader is not recompiled each frame).
- **Pointwise check** (independent of the fates): a probe family evaluates the emitted
  rates, exits and step cap once per state. On 4 096 random states per preset, plus a
  system that uses every function, rates agree with the CPU delegate (inputs rounded to
  float) within 1e-4·max(1, |cpu|), allowing at most 1 state in 1 000 to land across the
  jump of a step function (`round`, a comparison); worst seen 3e-7 to 9e-6 on D3D11, WARP
  and Vulkan, no fate mismatches.
- **fp32 pass rule as implemented.** #2049's max(1e-4, 2× CPU floor), read as: interior
  pixels that differ ≤ max(interior / 10 000, 2 · max(floorTol, floorSelf)).
  floorTol = interior pixels that differ between the CPU at the fp32 kernel's floored
  tolerance (max(tol, 2e-5)) and the CPU at the requested one; floorSelf = the same for a
  1e-12 relative change of the tolerance (the CPU's own sensitivity). `--odegpuprobe
  usersystem` (480 × 300, this machine):

  | Preset | Interior differing (D3D11 hw / WARP / Vulkan) | Allowed | CPU fp64 at the fp32 tolerance → GPU (D3D11) |
  |---|---|---|---|
  | Driven Pendulum | 1 / 1 / 1 | 12 | 6217 ms → 103 ms |
  | Damped Pendulum Wells | 0 / 0 / 0 | 13 | 2884 ms → 60 ms |
  | Henon-Heiles Twin | 4 / 4 / 3 | 6 | 736 ms → 61 ms |
  | Three-Body Twin | 80 / 79 / 70 | 136 (floor 68) | 4491 ms → 267 ms |

  Against the CPU at the *requested* tolerance the GPU is 34–134× faster. The three-body
  twin is the borderline case: at 240 × 160 its floor sample is small (6) and D3D11 misses
  narrowly (13 hw, 14 WARP against 12 allowed; Vulkan 11 passes). 180 × 120, 320 × 200 and
  480 × 300 pass on every backend. The differences are on fate boundaries, where the
  three-body motion is chaotic.
- **Batch**: `UserSysGpuPrecision` is a region-snapshot key (`--param
  UserSysGpuPrecision=Single`); GPU render comes with `--lighting-preset`, as for the other
  ODE families.

### 8.3 P6 as built (#2165)

- **`attractor NAME at X Y ... radius R [for T]`**: one coordinate per state variable (spaces, or
  commas when a coordinate has spaces), each a formula in the params and lets. Exit and attractor
  rules share fate numbers in statement order (exits alone keep P1's numbering). Exits are checked
  first at every step; then the first attractor, in order, whose ball holds the state. The settle
  clock runs between checks and restarts when the state leaves or another ball comes first; no `for`
  (or a value that is not positive) settles on entry. `radius`, `for` are now reserved names.
- **`section every T`**: T is evaluated at the launch (not a positive number: undecided). The step
  cap shortens the step that would pass k·T, so the integrator lands on every section time; attractors
  are then checked only there, which turns a driven system's periodic orbits into settle points of the
  stroboscopic map. Exits still run every step; `classify` still runs at the time limit.
  `UserSystemScene.SectionTrace` returns the samples [t, state…] for tests and the P7 explainers
  (#2166). The P1 warning is gone.
- **Maps** (`x -> EXPR`): all lines update together from the old state; `t` is the iteration number
  and the time limit is the number of iterations (whole iterations). `maxstep` and `section every` are
  errors with a map; a system is either a map or differential equations (mixing is an error that names
  both lines). Same launch, init, forbid, exit, attractor and classify machinery; no integrator.
- **GPU**: maps, attractors and sections were refused by the GPU route with a reason in the status
  bar until #2249 (§8.23).
- **Presets**: Henon Map (Hénon 1976), Duffing Wells (two attractors), Driven Duffing Sections
  (section + four stroboscopic attractor points, computed by FF for δ = 0.15, γ = 0.1, ω = 1).
- **Checks** (`Server.Tests/S2165UserSystemP6Tests.cs`): the Hénon map's escape region equals a plain
  direct-iteration loop off its boundary; the Duffing well basins equal a fixed-step RK4 reference off
  their boundary; section samples sit at k·T by the integrated t and match RK4 states there; each
  driven-Duffing attractor point is a fixed point of an RK4 stroboscopic map and settles after one
  period; settle timing, pass-through, shared numbering and a map's t follow their definitions.

### 8.4 P7 as built (#2166)

- **The system travels in the statement.** `"SYSTEM"` is the whole system text, not a name: there
  is no system store until P5 (#2164), and a self-contained scene keeps `--param MathPlaneScene=...`
  reproducing it. Inside the quotes `\n`, `\\` and `\q` are a line break, a backslash and a quote, so
  the scene stays one line; real line breaks are read too. Shared code:
  `Abstractions/Models/MathPlaneUserSystem.cs`.
- **`trajectory NAME user "SYSTEM" A B [KEY=VALUE ...]`**: A B in the system's launch pair; keys are
  the first 8 params (the slotted ones), `tmax tol maxstep h0 budget` (a map: `tmax` only) and
  `plot=U,V` (state variables or t; default the launch pair). Traced by
  `UserSystemScene.TracePath`, the render's own trace with a recorder of [state..., t], so the path
  ends in the pixel's fate. A map's iterations are drawn as dots.
- **`orbit3 NAME user "SYSTEM" A B`** (Math Plane 3D): the plan's `A B C` became `A B` because a user
  system launches from two coordinates until P8 (#2167) adds launch volumes. Default axes: the launch
  pair, then the next state variable, or t for a two-variable system.
- **`flow NAME "SYSTEM" [PARAM=..] [t=..] [density=N]`**: streamlines of a two-variable ODE in its
  launch plane (`Engine/Scattering/UserSystemFlow.cs`): grid seeds at spacing dsep = short side /
  N, RK4 on the normalised field, a line stops near another one (an occupancy grid; the idea of
  Jobard & Lefer 1997, simplified), on closing a cycle, at a zero of the field or off the view. Arrow
  heads point along the flow.
- **Send (J)** works on User System views: the scene gets the text, every slot and setting, over the
  new `UserSystem` Math Plane backdrop (the family's own basin render, dimmed), in the same camera.
- **Scripts**: `move` and `draw` work on user paths as on the other families (a path drawn outside its
  launch plane cannot be moved); `flow` takes show / hide only. Video export already plays the script.
- **Checks** (`Server.Tests/S2166UserSystemP7Tests.cs`): sent paths end in the GateBuffer fate of
  their pixel (default pendulum, Duffing Wells attractors, the Hénon map, the damped pendulum's
  classify, Driven Duffing sections); streamlines run within 2.6° of a field written out by hand
  (three systems, param and t keys, a swapped launch pair) and cover the view; a map path equals the
  map iterated by hand; an oscillator path equals cos t; scene, `--param` and poster renders agree.

### 8.5 P8 as built (#2167)

- **`launch x y z`** names a third launch variable (`RealSystem.LaunchC`; `init` on it is an
  error, as on the other two). In the 2D User System view the pixel sets the first two and
  `UserSysLaunchC` (Launch tab "Third launch", animatable) sets the third, so the 2D picture is one
  slice of the launch volume.
- **A new type, User System Volume** (`FractalType.UserSystemVolume`), not a mode of User System:
  it follows the other orbit-camera types (camera, input, region recall). It shares the system
  text, slots and integrator settings with User System, so switching type keeps the system. The
  launch box is a centre and a width per launch variable (`UserSysVolumeCenterA/B/C`,
  `UserSysVolumeSpanA/B/C`); `UserSysVolumeGrid` cells per side (16..256), one launch per cell.
- **Cells are pixels.** `Engine/Scattering/UserSystemFateVolume.cs` traces cell (i, j, k) with
  `UserSystemScene.Trace3`, the 2D trace with the third launch value, at the 2D view's own pixel-
  centre arithmetic (`centre + (i + 0.5 - G/2) * width / G`), so a slice equals the 2D render at that
  third value fate for fate (bit-identical launches, checked exactly). Colours come from the 2D
  render's shared `UserSystemCalculator.ColourFn`.
- **Two launch variables stack over the first param**: the plan did not cover this. Without it the
  default system (the pendulum) gives no volume. The up axis sets param slot 0, one scene per slice,
  so a slice is the 2D render at that param value (checked exactly too). Neither a third launch
  variable nor a param: a yellow frame and the reason.
- **Drawing** reuses the Cosmic Web volume raymarch (#2024: camera, slab clip, fixed step,
  emission-absorption, early stop) with three changes for categorical fates: clamped (not periodic)
  sampling, colours premultiplied by coverage, and gradient shading (Levoy 1988) with a light at the
  eye. Show: Boundaries (decided cells with a face neighbour of another fate, the default), Fates,
  OneFate. The grid is cached; orbiting and Show / opacity only re-march.
- **CPU only.** The trace and the raymarch run on the CPU; GPU routes are #2253 (since built, §8.11). The #2048 follow-up
  "3D launch-space basins" is covered here for user systems. A built-in family can be written as
  system text (the User Potential / User Hamiltonian "Open as user system", the P1 twins) to get its
  volume.
- **Math Plane paths** of a three-variable system take the third value as a key named after the
  variable (`delta=0.3`); J writes it, and `orbit3` draws the three launch variables by default. The
  plan's `orbit3 ... A B C` is this key.
- **Checks** (`Server.Tests/S2167UserSystemVolumeTests.cs`): z-slices equal the 2D render exactly
  (three-variable launch and the first-param stacking); the "Duffing over Damping" volume (damping a
  state, exit rules) agrees with the Duffing Wells preset (damping a param, attractor rules) on at
  least 98% of the cells decided in both; the Boundaries / Fates / OneFate cells match their
  definitions recomputed in the test; sent paths end in the pixel fate with the third value carried;
  live, `--param` and poster renders agree.

### 8.6 P5 split, and P5a as built (#2255)

P5 #2164 was split (user's decision, 2026-12-13) into P5a #2255 (store, Library, Save), P5b #2256
(the Physics Lab window), P5c #2257 (shared inspector sections, fate colours) and P5d #2258
(badges and diagnostics). Decided at the split: fate colours live per region as a `--param` key
(`UserSysFateColors`, P5c); the board-43 palette becomes the default fate palette; a system with
more than eight params keeps the extras at their declared values.

- **A system is its text plus its settings.** `Abstractions/Models/UserSystemStore.cs`: name,
  text, group, "illustrative", a note, the type (User System or User System Volume), the view, and
  every `UserSys*` setting of `FractalParameters` by property name (found by reflection, so a later
  setting is saved without changing the store). `usersystems.json`, read with `TolerantJsonList`.
- **The built-in examples are the shipped presets** (`Engine/Scattering/UserSystemExamples.cs`):
  eight User System regions, named and grouped (Pendulums, Oscillators, Maps, Celestial), captured
  from the region so an example opens as its preset. No new system: every example and its credit
  is the preset's. Flows has no example yet (the double gyre is not shipped).
- **Library > Systems** (`AssetKind.UserSystem`): examples read-only in their groups (a new
  optional `AssetDescriptor.Group`), then My systems; Open, Duplicate (an example's copy goes to My
  systems with `CopiedFrom`), Export, Import (bundles read through `ImportedJson`), Delete.
- **The Params form**: a System picker (matches the text to a saved system or an example) and
  Save as, which refuses an example's name and text that does not parse.
- **Checks** (`Server.Tests/S2255UserSystemStoreTests.cs`): every example parses and carries every
  setting of its preset; a saved copy re-read from the file renders the preset's fates pixel for
  pixel; a corrupt neighbour entry is skipped and kept; a damaged UTF-16 file imports through the
  safeguard; the Library lists groups in order with My systems last; the form's picker and Save.

### 8.7 P5b as built (#2256): the Physics Lab window

- **Window** (`UI.Avalonia/Views/PhysicsLabView.cs`, an `IDockedRenderClient` in a
  `DockedRenderFrame`): docked = code | render mirror | Symbols; floating = Snap / Dock strip then
  code | Symbols; compact = Symbols with "✎ Edit…" for the code. Off a User System type it shows the
  board-46 Start view (try an example, write your own from a six-line template, convert the User
  Potential / User Hamiltonian on screen). `WindowRole.PhysicsLab` (39) for workspaces.
- **Editor**: the shared `DslCodeEditor` with a new `DslLanguage.System` / `DslDialect.System`
  (statement keywords, the real functions of `RealExpression`, t / pi / e, the `'` `->` `+=`
  operators); Format is off for it. `PhysicsLabViewModel`: validation 1200 ms after typing, the
  Problems strip (line:column from the parser message, the did-you-mean through
  `EquationErrorSpan`, Apply fix Ctrl+.), Apply (Ctrl+Enter) and Auto-apply. Apply writes
  `UserSysText` and resets the param slots whose name changed (the Params form's rule); a text that
  does not parse is never applied, so the render keeps the last good system behind a yellow banner.
- **Symbols** (`Equations/RealSystemSymbols.cs`): state, params, lets, fates in fate order,
  monitors; "What FF will integrate" prints `Rates` (shorthand and lets already expanded by the
  parser) through `Equations/RealExpressionText.cs`, a name-aware printer with minimal brackets;
  typeset with the shared math renderer when it reads the text, plain text otherwise. The Jacobian
  is `Rates[i].Derivative(j)` (the same rules as `d(f, v)`), up to 16 × 16, zero cells dimmed, plus
  the non-zero list.
- **Entry points**: Params form "✎ Open Physics Lab", Control Center Home "Edit system…", Library
  Systems (main action "Open in Physics Lab"), Quick Switch (a Systems group, `sy:`, and the
  "Physics Lab…" command), the Help page's action. Inspect hand-off: after J sends a User System path,
  Math Studio shows "← Back to Physics Lab"; it or Alt+← (Math Studio or the render) restores the
  system's type and view and opens the Lab.
- **Checks** (`Server.Tests/S2256PhysicsLabTests.cs`): Lab text renders the same pixels as the same
  text through the Command builder and `--param`; a broken text never changes the parameters or
  the render; every Jacobian cell of every example matches a central finite difference; printed
  equations parse back to the same values; Save from the Lab round-trips through the store and the
  Command builder; the grammar, the Start view and the wiring.

### 8.8 P5c as built (#2257): shared inspector sections and fate colours

- **One control, two hosts**: `UI.Avalonia/Views/UserSystemSectionsView.cs` (Params, Launch,
  Outcomes, Colouring, Integrator, each card captioned with its `--param` keys) over
  `FractalParamsViewModel.UserSystemSections.cs`. The User System Params form hosts it in place of
  its old slider list and integrator grid; the Physics Lab's right column gained an Inspector tab
  whose sections come from `ShellViewModel.UserSystemParamsFactory` (the bootstrap builds a params
  VM on the live view, so both hosts write the same `FractalParameters`).
- **Params**: the first eight declared params are slots (`UserSysP0..P7`) with ∿ (Animation Editor)
  and ♪ (the audio binding editor); more than eight freezes the rest at their declared values with
  a yellow note (decision on #2164). **Launch**: axis pickers rewrite the `launch` line (and comment
  out an `init` of a variable that becomes an axis, which the parser rejects); the view range comes
  from `UserSystemCalculator.PlaneAt` on the last frame.
- **Fate colours**: `UserSysFateColors` (comma-separated hex per fate, empty entry = default),
  `UserSysNoFateColor`; default palette `UserSystemFatePalette.Default` = design board 43's seven
  (`Abstractions/Models/UserSystemColours.cs`), no-fate #2A2A2A. A colour theme picked in Colour
  (an `IBilliardColorMap`) still overrides them. Undecided launches moved from the theme's in-set
  colour to the no-fate colour. Shares: the calculator publishes per-fate counts of each finished
  frame (`UserSystemFateShares`, an Abstractions event because the UI does not reference Engine);
  the Outcomes rows sample it at 4 Hz.
- **Colourings** (`UserSysColourBy`): Fate (shaded by `UserSysShadeByTime`), TimeToFate
  ln(1 + t), Steps ln(1 + steps), EnergyDrift: `|E(end) − E(0)| / max(|E(0)|, 1e-12)` from the
  system's `energy` line, mapped as 16 + log10(drift) clamped to [0, 16]; channel values go
  through the theme at `PaletteColour(v · 24 · UserSysChannelScale)`, the black-hole families'
  scale. The drift is measured on both routes (the GPU route re-evaluates the energy on the host
  from the launch state and `Final`). FTLE / FLI / MEGNO were listed disabled until #2149 (§8.24); the
  other colouring ideas are C1-C8 (#2261-#2268).
- **Batch**: all five keys are in the `RegionFractalParams` snapshot of both user-system types, so
  they are `--param` keys, saved with regions and with saved systems (`UserSystemEntry` captures
  every `UserSys*` property); no fidelity gap.
- **Checks** (`Server.Tests/S2257PhysicsLabSectionsTests.cs`): per-pixel fate colours equal the
  typed hex against the gate buffer; the default is board 43; shade by time is the stated
  darkening; min CIE76 ΔE ≥ 25 between the palette's entries (and no-fate) under protan, deutan
  and tritan simulation (Machado et al. 2009, CIELAB recomputed in the test; measured 29.4-32.9);
  energy drift equals the formula evaluated in the test and stays < 1e-5 for the undamped Duffing;
  shares equal a direct count; the command-line round trip keeps every key and the pixels; the
  VM's rows, colour editing, frozen params, launch-axis rewrite and the wiring.

### 8.9 P5d as built (#2258): badges, drift readout, slow-render and node-budget states

- **Where**: `UI.Avalonia/Views/PhysicsBadgeStrip.cs` over `UserSystemBadgesViewModel` (one per shell),
  in the status bar (`StatusBarView.axaml`) and the Physics Lab's header (with the states). Not on the
  render itself: the render surface is a native window that covers Avalonia overlays (MainWindow's own
  note), so `FractalOverlayControl` is not hosted there; the status bar band is the corner that shows.
- **Frame report** (`Abstractions/Models/UserSystemFrameReport.cs`): the calculator keeps per-pixel drift
  and steps buffers and publishes, per frame (and for a cancelled one), the route, median / max relative
  energy drift, mean / max steps, launches at the step cap, cancelled / quick-look flags and the error.
  `UserSystemRenderProgress` (rows done, elapsed, on GPU) feeds the slow-render state;
  `UserSystemQuickLook` is a one-shot request for a frame at a quarter of the size.
- **Route badge**: GPU fp32 / fp64 / CPU from `GpuRoute`; reasons mapped from the calculator's and
  `OdeGpuFrame`'s labels (compute off, no device, parity probe "CPU faster", emitter refusal, fp64
  CPU-only, node budget (new: an over-budget model now reports "node budget" with the breakdown, not
  "system text error"), text error, compile failed, CPU forced, cancelled).
- **Model badge** (`Equations/RealSystemModelClass.cs`): Driven if an equation reads t; else dE/dt
  (energy line) at 64 fixed sample states: 0 → Conservative, ≤ 0 → Dissipative; else the divergence
  (Liouville) or, for maps, |det J|. Constant states (rate 0, e.g. the damping of a launch volume) are
  sampled positive. Provenance "Physics simulation" / "Illustrative" from the example table (#2255).
- **Drift readout**: "not a check" for dissipative and driven models; yellow for a conservative one whose
  median drift is over 1000 × `UserSysTolerance`.
- **Node budget** (`RealSystemBudget`): distinct operations per compiled group (equations, exit rules,
  attractor rules, energy, classify, section every, max step) and per equation; the Lab refuses an
  over-budget text with that breakdown, the renderer's error carries it too.
- **Batch**: read-only readouts; nothing render-affecting was added (Quick look is a live one-shot), so
  no new keys. The route reason already reaches `--batch`'s stderr note.
- **Checks** (`Server.Tests/S2258PhysicsBadgesTests.cs`): the model badge against a hand-classified table
  of the eight built-in examples plus textbook systems (harmonic oscillator, Lorenz, the standard map, a
  saddle, a sign-changing divergence); the drift readout against drift recomputed from traced end states
  with the energy formula written in the test (damped and undamped); step-cap counts; each route reason
  from a setup built to trigger it (fake GPU kernel for device and parity probe); quick look; the Lab's
  over-budget refusal; provenance; wiring.

### 8.10 P10 as built (#2168): help

- **Language reference**: `Docs/Help/reference/system-language.md` (context `physics.language`, F1 in the
  Lab's code box): every statement with a whole-system sample in a ```` ```system ```` block.
  `DocsSystemSamplesTests` parses each block and compiles it through the engine (`UserSystemModel.For`), as
  `DocsEquationSamplesTests` does for equations, and checks that the page's samples use every statement.
  Samples from published models link their bibliography entries; the driven Duffing sample is the preset's
  own text.
- **A page per Inspector section**: `Docs/Help/authoring/physics-lab/{params,launch,outcomes,colouring,
  integrator}.md`, contexts `physics.section.*`, set on each section card (shared by the Lab and the Params
  form). The Lab's other panes (Problems, Inspector, Symbols, badges) open their sections of
  `authoring/physics-lab.md`.
- **Badge honesty notes**: "What the badges do not tell you" on the Lab page (route of the last frame only;
  the model test's sample box and what Driven / Physics simulation do not mean; drift compared end to start
  only).
- **Checks**: `S2168PhysicsHelpTests` resolves every Help.Topic set in C# across `UI.Avalonia` (the #2093
  check reads `.axaml` only), maps each Lab topic to its page and keeps the honesty notes. Ledger: the
  User System row's note records the new reference page (no migrated text changed).

### 8.11 #2253 as built: GPU routes for the User System Volume

- **Trace**: `Engine/Scattering/UserSystemFateVolumeGpu.cs` puts the grid on the 2D User System's GPU
  ODE route (#2162) unchanged: `OdeGpuRoute.Gate`, fp32 only (`OdeGpuFrame.RunSingle`),
  `UserSystemGpu.Job` (its refusals), the remembered compile failures, `FF_GPU_USER_SYSTEM` and Auto's
  measurement. Cells are the frame's pixels: x = i, "row" = (j, k), so Auto's every-8th-row CPU sample
  spans the volume. Each cell's launch is `UserSystemScene.NeedsIntegration(a, b, c)` (an overload with
  the third launch value); the host labels the outcome (`UserSystemGpu.OutcomeOf`), as for a pixel. A
  volume stacked over the first param is one job per slice (each slice's scene has its own param value,
  a family constant); the first slice decides the route and a later slice that falls back is traced on
  the CPU.
- **Live frames**: the volume calculator is an `ILiveFrameCalculator`. A live frame of a Double system
  may trace in fp32 (`UserSystemFateGrid.Approximate`); the grid cache serves such a grid to live frames
  only, so the host's settle frame traces again in double on the CPU. `UserSysGpuPrecision` is in the
  cache key.
- **Raymarch**: `Rendering.D3D/UserSystemVolumeKernelSource.cs`, one HLSL source term for term with
  `UserSystemFateVolume.Pixel` (clamped trilinear in the same order, premultiplied colour, gradient
  shading on the smoothed coverage, the Cosmic Web volume's compositing constants), compiled by FXC
  (`UserSystemVolumeD3D11Kernel`) and DXC (`UserSystemVolumeVulkanKernel`, the file linked into
  Rendering.Vulkan). Bands for TDR safety, as the Cosmic Web volume kernels (#2024), with two changes
  after the GT 710 run showed one band per frame: a band is a run of 64-pixel tiles spread over the whole
  frame (tile t -> t * TileStride mod Tiles, a prime stride), so a band costs the frame's average per pixel
  rather than a run of cheap sky rows; and the next band scales the band that ran, not the nominal size, so
  a short last band does not inflate the next frame's. A simulated 4K frame at GT 710 cost keeps every
  band within 1.5x the 100 ms target, where the row order reaches seconds (S2253 test). #2276 moved the order and
  steering into `Rendering.D3D/VolumeBandOrder.cs` (with the HLSL `BandPixel` both shaders include) and gave the
  Cosmic Web volume kernels the same bands; `--cwvolprobe` now reports the longest pass.
  The field is packed to one uint per cell (0, or 0x01RRGGBB for a drawn cell: coverage and colour are
  exact in float, so the kernel samples the CPU's numbers) plus the smoothed coverage, and cached by
  cells so the kernel keeps its upload. Backends in `Calculators/Gpu/UserSystemVolumeBackends.cs`
  (`FF_GPU_USER_SYSTEM_VOLUME`); unlike the Cosmic Web volume the raymarch is behind the same gate as the
  trace.
- **Route**: one `GpuRoute` for both stages (`UserSystemVolumeCalculator.RouteOf`): a GPU trace leads
  (`[GPU fp32: card]`), a CPU trace under a GPU raymarch is `[GPU raymarch: card]`, else `[CPU: reason]`;
  the detail names both stages and the description line both times.
- **Checks** (`Server.Tests/S2253UserSystemVolumeGpuTests.cs`, Vulkan when present): fp32 trace parity on
  the 2D rule in 3D (3 x 3 x 3 interior cells; at most max(1 in 10,000, twice the CPU floor) interior and 5%
  of boundary cells may differ; the GPU's exit times must differ from the CPU's, so the GPU really traced
  them) for a three-variable launch and for param slices; raymarch parity (at most 0.5% of pixels with a
  channel more than 2 off, depth within two steps) for Boundaries and Fates from three cameras; routing
  with a fake kernel (gate, no backend, fp64, refusal, the fp32 live grid never serving a final frame); the
  shader keeps the CPU constants. `--usvolprobe` covers D3D11 (hardware and WARP) and the cost.

### 8.12 P4 as built (#2163): the software double library and the fp64 GPU route

- **Library** (`Rendering.D3D/SoftDoubleSource.cs`, one HLSL source for FXC / D3D11 and DXC /
  Vulkan): shader model 5.0 has double add, multiply, compare, min / max and bit casts, but no double
  divide, square root, transcendentals or int ↔ double conversions. exp, log, pow, sin, cos, atan and
  atan2 are ports of FDLIBM 5.3 (Sun Microsystems; bibliography `fdlibm`, `THIRD-PARTY-NOTICES.md`):
  same constants (from their hex forms), branches and order of operations, `precise` throughout.
  sin / cos / tan reduce every finite argument as FDLIBM does (e_rem_pio2.c with k_rem_pio2.c's
  multi-word reduction past 2^19·π/2), so large arguments agree with .NET too. FF's own: tan = sin / cos,
  asin / acos through atan2, sqrt (scaled to [1, 4), the template's Newton root refined), floor / ceil /
  trunc by clearing fraction bits, and the divide (a refined reciprocal corrected once with Dekker's
  exact product; the remainder is exact by Sterbenz's lemma). `pow(±1, y)` follows .NET's documented
  `Math.Pow`, not FDLIBM 5.3 (which returns NaN). The changes from FDLIBM are listed in the file header.
- **Bounds** (ulps against .NET `Math`, 20,000 random arguments per function per backend, plus the
  special values crossed for the two-argument functions; `SoftDoubleCheck`, measured 2026-12-15 on the
  RTX 5080's D3D11 and Vulkan devices and on WARP; all special values matched on all three):

  | Function | Stated bound | Worst seen (D3D11 / WARP / Vulkan) | Range sampled |
  |---|---|---|---|
  | sin, cos | 1 | 1 / 1 / 1 | every finite x, up to 2^1023, incl. near multiples of π/2 |
  | tan | 4 | 2 / 2 / 2 | as sin |
  | exp | 1 | 1 / 1 / 1 | [−745, 709.78], incl. |x| < 1e-6 |
  | log | 1 | 1 / 1 / 1 | [2^−1074, 2^1024), incl. subnormals and 1 ± 1e-3 |
  | pow | 1 | 1 / 1 / 1 | x in [2^−30, 2^30], y in [−30, 30]; x < 0 with integer y; y = 0.5; overflow and underflow |
  | atan | 1 | 1 / 1 / 1 | |x| in [2^−40, 2^70] |
  | atan2 | 2 | 1 / 1 / 1 | |y|, |x| in [2^−30, 2^30], all signs |
  | asin, acos | 4 | 2 / 2 / 2 | [−1, 1], incl. 1 − 2^−50 |
  | sqrt | 1 | 1 / 1 / 0 | [2^−1074, 2^1024) |
  | divide | 1 | 0 / 0 / 0 | |a|, |b| in [2^−500, 2^500] |
  | floor, ceil, trunc | 0 | 0 / 0 / 0 | |x| in [2^−5, 2^60] |

  atan2's bound is 2 because e_atan2.c takes atan of the rounded quotient |y / x|, whose half-ulp error
  atan carries on (up to ~0.64 ulp near |y| = |x|). `S2163SoftDoubleTests` (Vulkan) and
  `--odegpuprobe functions` (all three backends) hold the library to these bounds.
- **What the GPU compilers do to doubles**, found on the way:
  - FXC types an unsuffixed hex literal as uint, so FDLIBM's signed word compares (`j >= 0x40900000`
    with `j < 0`) went unsigned: written `(int)0x...`.
  - Neither the compilers nor the NVIDIA Vulkan driver keep ∞, NaN or −0 through arithmetic
    (`huge*huge`, `x - x`), so special results are built from bits (`SD_Signed`, `SD_NAN`), and the
    template's `Finite` now tests the exponent bits. `v - v == 0` let a NaN error estimate pass as an
    accepted step: Mixmaster stages whose scale factor overflowed turned 1,168 of 2,560 long traces to
    NaN, each running on to its step budget (#2279 tracks the same test in the black-hole kernel).
  - In **fp32** the bit test is not enough: the template accepts a step whose stages are NaN, unrolled
    and stage-loop forms alike (a one-variable family whose rate is NaN past y = 1.5, launched at 1 with
    h = 1: fp32 keeps h = 1 and y = NaN, fp64 rejects it and accepts h = 0.2). The likely cause is that
    the compilers treat float arithmetic as producing no NaN and fold the test. This is #2049's code, not
    #2163's; #2280 tracks it. S2163's test holds the fp64 rejection on both forms.
  - FXC inlines every call. At /O1 one call costs about 139 instructions (divide), 65 (sqrt), 254 (log),
    427 (exp), 809 / 841 (sin / cos), 1034 (pow) and 1590 (atan2), so a family that calls them in its
    derivative, written into the unrolled step seven times, compiled for minutes (Magnetised BH 126 s,
    BH ring 444 s; Mixmaster over 8 minutes at /O3 before it was stopped). Three changes brought this
    down: the template's `FAM_STAGE_LOOP` form (the seven stages loop over the Dormand–Prince tableau, so
    FamDeriv, the step cap and err^(−1/5) are each written once), `SD_SinCos` (one reduction for both),
    and Mixmaster's one `exp` site in a loop. After: Magnetised BH 3 s, BH ring 7 s, Mixmaster 7 s (double
    kernels, FXC /O1; float 0–1 s). The stage loop integrates as the unrolled step (S2163 test); families
    without it compile to the kernel they had.
  - FXC hit an internal error on a FamDeriv whose rates are all literal zero (the library check's family):
    it reads a zero rate from a family constant instead.
- **Families** (#2049's three that waited for this):
  - *Magnetised Black Hole* (`Engine/Scattering/MagnetisedBhGpu.cs`): state (ρ, θ, p_ρ, p_θ) plus ℰ and
    ℓ carried as constant components (the error norm is a max over components, so they do not change the
    step control). `MagBhGpuPrecision` (default Double).
  - *Black Hole + Ring* (`Engine/Scattering/BlackHoleRingGpu.cs`), Fates view: the Bach–Weyl ring's
    K and E by the AGM (40 iterations, the C#'s stopping test), λ carried along. Double only, like
    Mixmaster. An fp32 form was built and dropped: within ~0.02 of the ring 1 − m = (d / 2b)² is a few
    float ulps, so the fp32 rates were up to 3× off there or NaN (m rounded to 1). Near the default
    proper-time cap of 5000 each float `t += h` also rounded h by up to 12%. With #2280 (below) the NaN
    steps ran on to the 50M step budget: the 480 × 300 Fates frame took 285 s on D3D11 against 35 s on
    the CPU. The Section view records every crossing on the CPU and says so.
  - *Mixmaster* (`Engine/Scattering/MixmasterGpu.cs`), double only (`OdeJobTemplate.DoubleOnly`: the
    scale factors span the double range, so no fp32 form, and live frames stay fp64). Two template
    options mirror `MixmasterScene.Trace`: `FAM_SEGMENT` (the constraint projection `FamProject` every 32
    accepted steps, with the segment's attempt cap, collapsed-step test and restart step, its counters
    in three channels) and `FAM_FULL_RANGE` (errors divided rather than multiplied by a reciprocal, and
    err^(−1/5) by the library's pow, because the absolute tolerance is 1e-300).
  - The three calculators route through `OdeGpuFrame` (FF_GPU_ODE, Auto measurement, live frames) and
    report the route as the other #2049 families do. The two precision settings are region-snapshot keys
    (`--param MagBhGpuPrecision=Single`), round-tripped through the Command builder (S2163 test).
- **User systems**: with the library the emitter's text compiles in double too (`R_div` and the `R_*`
  functions), so GPU precision Double traces in fp64 on the GPU (2D view and the volume's grid); the
  "fp64 on the CPU" refusal and its badge text are gone. The pointwise check runs in fp64 at 1e-12.
- **Independent checks** (`Server.Tests/S2163SoftDoubleFamiliesTests.cs`, Vulkan):
  - pointwise (`Engine/Calculators/Gpu/OdeFamilyProbe.cs`, any family's HLSL with FamInit replaced):
    at launch and CPU end states, rates, step cap, end test and Mixmaster's projection agree with the
    C# system to 1e-12 of the rate scale (worst seen 9e-15);
  - short traces follow the CPU's. Not bit for bit: one ulp in a stage moves the error estimate and so
    the step size, and where the flow stretches the traces part. Traces the CPU itself moves by more
    than 1e-7 with a one-ulp launch change count as sensitive (at most a third); every other trace must
    take the CPU's steps and end within 1e-4 (worst seen 3.2e-5, Black Hole + Ring near its ring);
  - the #2049 pass rule on Vulkan fp64: 0 interior pixels differ on every preset tried (Magnetised BH
    Kick and Meridional 64 × 40, BH ring Fates 64 × 40, Mixmaster Kasner and Anisotropy 128 × 80);
  - a step with a NaN stage is rejected in fp64, unrolled and stage-loop forms (the test fails with the
    old `v - v == 0`).
- **Probe** (`--odegpuprobe magbh mixmaster bhring` at 480 × 300, 2026-12-15, RTX 5080 for D3D11 and
  Vulkan, WARP on the same machine). Interior pixels whose fate differs from the CPU's in fp64; the CPU
  floor is the CPU against itself at tolerance × (1 + 1e-12); allowed = max(interior / 10,000, 2 × floor):

  | Preset | Interior | CPU floor | D3D11 | WARP | Vulkan | Allowed | D3D11 fp64 vs CPU |
  |---|---|---|---|---|---|---|---|
  | Magnetised BH — Kick Basins | 77,915 | 4 | 3 | 5 | 3 | 8 | 0.9× |
  | Magnetised BH — Kick Close-Up | 98,830 | 0 | 0 | 0 | 0 | 9 | 0.9× |
  | Magnetised BH — Minus Branch | 62,807 | 9 | 16 | 6 | 17 | 18 | 0.9× |
  | Magnetised BH — Strong Field | 80,426 | 1 | 0 | 2 | 0 | 8 | 1.0× |
  | Magnetised BH — Meridional Upward Launch | 82,530 | 0 | 0 | 0 | 0 | 8 | 0.6× |
  | Magnetised BH — Meridional, High Angular Momentum | 101,988 | 0 | 0 | 0 | 0 | 10 | 0.5× |
  | Mixmaster — Kasner Basins | 55,203 | 2 | 1 | 2 | 2 | 5 | 1.0× |
  | Mixmaster — Kasner Close-Up | 46,610 | 8 | 7 | 9 | 6 | 16 | 1.3× |
  | Mixmaster — Late Exit | 26,411 | 4 | 3 | 3 | 5 | 8 | 1.2× |
  | Mixmaster — Anisotropy Plane | 58,426 | 14 | 15 | 11 | 9 | 28 | 1.1× |
  | Black Hole + Ring — Fates | 120,919 | 0 | 0 | 0 | 0 | 12 | 1.1× |

  On this card fp64 runs at about the CPU's 24 threads (0.5–1.4×; Auto keeps whichever measured
  faster). Magnetised BH in fp32 runs 36–151× faster than the CPU on D3D11 hardware and moves 0–54 interior pixels per
  preset (0–0.055%). WARP's fp64 takes 4–8× the CPU's time. The longest hardware pass was 118 ms; WARP's
  reached 1.1 s on the ring, and the probe's 1 s limit applies to hardware backends only.
  `--odegpuprobe usersystem`: the fp64 pointwise check is within 1.8e-15 on all three backends, and fp64
  frames now run on the GPU (D3D11: Driven Pendulum 4.0×, Damped Pendulum Wells 8.3×, Henon-Heiles Twin
  1.7×, Three-Body Twin 0.7× the CPU), within the rule (at most 2 interior pixels against a floor of 2).

### 8.13 C1 as built (#2261): ColorGen outcome inputs

- **Interface** (`Engine/Interefaces/IOutcomeColorMap.cs`): one record per trajectory, `OutcomeSample`
  (fate, fate count, time raw and normalised, steps, classified, final state, monitors, energy drift, and
  the reserved ftle / fli / megno), and `Needs`, the groups a theme reads. Inputs are listed in the ColorGen
  guide §2.3. Interpreter only, like the billiard (#633) and wave (#1593) inputs.
- **One colour pass** (`Engine/Models/OutcomePainter.cs`): the eight ODE families with a gate per pixel hand
  it the sample and it picks the outcome theme, the billiard theme or the built-in palette. The User System
  and Black Hole Shadows calculators call the outcome theme from their own colour functions. The colour pass
  always runs on the CPU, on the traces of either route.
- **Language**: `monitor NAME = EXPR` (at most 8), evaluated once per launch on the final state. Not a
  reserved word. It adds nothing to the trace or to a GPU kernel.
- **Names**: the inputs' names were free before, so a `let` may reuse one and wins from the next line on.
  Saved themes keep parsing and keep their class (no special map unless an input is really read).
- **Limits**: a launch-volume cell keeps only fate, time and classified, so the other inputs read 0 on User
  System Volume. A Black Hole Shadows theme that reads the state renders on the CPU, since the GPU kernel
  does not return it. Only the first eight state variables are exposed (Spinning Binaries has 13).
- **Checks** (`Server.Tests/S2261OutcomeColorGenTests.cs`): a damped pendulum written out in the test and
  handed straight to the integrator gives the same value as every input's pixel; the built-in families
  against their own trace of the pixel's launch; the poster and command-line route equals the live frame;
  the GPU route's sample equals the CPU's. All built-in presets of the categorical types render bit for bit
  as before under four themes (one-off comparison against main, 294 frames).

### 8.14 C2 as built (#2262): shared fate shading, final angle, categorical drives

- **Shared helper** (`OutcomePainter.ShadedFate` / `Channel`): the black-hole "hue = fate, brightness =
  channel" shading (#1924) moved there unchanged and is offered on every physics family with fates.
- **Keys**: `PhysicsColourBy` (Fate, Time, Steps, FinalAngle), `PhysicsShadeFates`, `PhysicsChannelScale`
  (animatable) and `PhysicsAngleState`, written to a region or command only when off their defaults.
  Hénon-Heiles and the user systems keep their own channel settings, gain a *Final angle* entry
  and share `PhysicsShadeFates`; black holes keep `BlackHoleShadeFates`. The user system library saves
  the two keys a system reads.
- **Final angle**: user systems and user Hamiltonians read the picked state variable; the others have one
  angle each (final direction, polar angle, orbital phase, the direction in Mixmaster's anisotropy plane).
  It is drawn on the Phase Wheel (#1591) whatever the theme, since only a palette that closes after one turn
  has no seam, and the scale is rounded so it repeats a whole number of times.
- **Categorical drive**: user systems and user Hamiltonians passed 0 bounces; they now pass bands of
  ln(1 + time), so *Bounce shade* and *Bounce cyclic* have something to show. This changes those two families'
  pictures under such themes; nothing else moved (the 294-frame comparison against main).
- **Volume**: a cell keeps only its fate and time, so Final angle shows the no-fate colour there.
- **Checks** (`Server.Tests/S2262FateShadingTests.cs`): a verbatim copy of the #1924 formula against the
  black-hole pixels, written and passing before the move; every family's Time / Steps / Final angle against
  its own trace; *Bounce cyclic* bands recomputed from `SmoothBuffer`; the key round trips.

### 8.15 C7 as built (#2267): category colours and legend

- **Keys**: `CategoryColors` (the region's own family: roots, gates, holes, exits, fates, openings),
  `CategoryShade` (1 = the family's shading, 0 = flat), `PrimeBandColors` (class A, class B, special) and
  `PeriodColors` (period 1, 2, …). All ride along in a region and on the command line only when set. The
  user systems keep `UserSysFateColors`.
- **One list per family**: the live parameters tag `CategoryColors` with the family it was set for, so
  changing the fractal type never carries root colours to gates. A region needs no tag: its type says it.
- **Precedence**: a category with a colour of its own is drawn with it over a categorical or Newton theme
  too, times the family's shading. Every other category is drawn as before.
- **Default palettes**: families keep their built-in colours (Okabe-Ito, or hues for roots), so no existing
  picture changes; the board-43 palette is one click away (*Shared palette*) and is what the picker offers.
- **Themes with categories** (`ICategoryTheme`: both prime-band themes and Cycle Period) are copied, not
  changed, when a region overrides them (`CategoryThemes.With`), because thumbnails and the live view share
  theme objects. The built-in prime theme's shader is generated from the same colours.
- **Legend** (`CategoryLegend`): counted from the calculator's own fate, basin, escape-count or period
  buffer after the frame, only while a legend is open. Billiard Rays counts rays, since its pixels mix many.
- **Checks** (`Server.Tests/S2267CategoryColoursTests.cs`): every family rendered through the export path
  and compared pixel by pixel with the asked colours, under a palette, a billiard and a Newton theme; the
  legend against a separate count; every key through save, load and `--param`.

### 8.16 #1525 as built: Billiard Rays inputs on the outcome interface

- **One record**: `OutcomeSample.Rays` carries the pixel's aggregates (`rayDensity`, `rayBounces`, `rayPath`,
  `rayEntry`, `rayExit`, `rayGateShare`, `rayCrossings`, `rayCrossValue`, `rayDivergences`,
  `rayDivergeValue`), and the fate is the dominant gate. No new theme class, and themes written for the
  physics types work on the rays too.
- **Cost**: per-pixel sums exist only for the groups the theme reads (`OutcomeInputs.Ray…`). The means use
  the built-in colour sources' own values and weights, so they equal what those modes show.
- **Fading**: a theme that reads the density, the crossings or the divergences paints the pixel itself.
  Any other theme is faded by the density and gets the mode's overlay, like a built-in colour source.
- **Checks** (`Server.Tests/S1525RayColorGenTests.cs`): each input written to the 24 colour bits and compared
  with the built-in mode's own sums; the gate shares against a render with pure red, green and blue gates.

### 8.17 C6 as built (#2266): the two-channel theme kind

- **Kind** `Bivariate` (*Two Channels* in the editor): `DataDrivenBivariate`, with the 2D palettes, ranks and
  frame pass in `Engine/Models/TwoChannelColour.cs`. Dual Orbit's bivariate modes (#1122) call the same code.
- **Channels.** Escape-time: smooth iterations x distance estimate in pixels, or x orbit-trap distance.
  Physics, through the outcome record: fate x time, final angle x time, final angle x energy drift.
- **FTLE x time** came with #2149 (§8.24): the record had no FTLE before it.
- **Equalising** needs every pixel's channels first, so a calculator records them (`TwoChannelFrame`) and paints
  at the end. Such a theme turns off the adaptive AA mask and cluster tiles (`untileable-theme`).
- **Prior art.** Bivariate colour maps are old (Trumbo 1981) and so is histogram equalisation; the palette
  colours are Okabe and Ito's blue and amber, mixed in Ottosson's OkLab. FF adds the wiring.
- **Checks** (`Server.Tests/S2266TwoChannelThemeTests.cs`): Dual Orbit's pixels from its own coordinates; Dual
  Orbit frames hash the same before and after sharing the code; KS < 0.02 on both equalised channels;
  corners at least 25 ΔE76 apart under the three Machado et al. simulations; every physics family against its own
  fate and time buffers; data, editor, `--theme` and cluster round trips.

### 8.18 C8 as built (#2268): point clouds coloured by density

- **Statement**: `cloud NAME "SYSTEM" A B [A2 B2] [KEY=VALUE ...]` in the Math Plane scene text, so `--param
  MathPlaneScene=`, the Command builder, regions, posters and video frames carry it with no new flag.
- **Points**: `Engine/Scattering/UserSystemCloud.cs` runs the User System's own trace per launch. Maps give every
  iteration, equations their `section every` samples (`every=T` is that rule added to the text).
- **Accumulator** (foundation F-H): `Engine/Models/DensityAccumulator.cs`, integer sums, so the result does not
  depend on point order. Log scale shared with the Buddhabrot family; equalising by mid-rank shared with the
  Two Channels themes. The Buddhabrot code had a log scale but no equalisation of its own to reuse. #2239 is
  meant to use the same class.
- **Not done**: density for the `orbit N` statement and the scattering-family trajectories (one launch each), and
  sections through a surface (the system language samples by time only).
- **Checks** (`Server.Tests/S2268DensityCloudTests.cs`): the standard map iterated in the test, hits summing to the
  plotted points; a sea orbit fills over 20 times the pixels of an island ring and never enters the island;
  Duffing sections against a fixed-step RK4; densities recomputed from the hits; export calculator equal to live.

### 8.19 F-B as built (#2285): basin measures for every categorical picture

- **Measures** (`Engine/Models/BasinMeasures.cs`): S_b and S_bb over 5 x 5 boxes (Daza et al. 2016), the
  uncertainty exponent from pixel pairs 1, 2, 4, ... px apart (Grebogi et al. 1983), boundary fraction and the
  existing box-count dimension. The Dual-Orbit ensemble (#1127) now calls the same entropy and fit.
- **Undecided** pixels count as an outcome in S_b and S_bb but not in the ln 2 test: they gather along smooth
  boundaries, where they would act as a third colour.
- **Fields** (`Engine/Models/BasinFieldPass.cs`, `BasinField`, `BasinWindow`): the same measures in a moving
  window, drawn over the finished outcomes by each calculator, so live, poster, video and batch agree. The local
  exponent uses pairs centred on the pixel with a tapered window; a flat one reads a straight boundary near the
  window's edge as fractal.
- **AA and tiles**: a pixel depends on its neighbours, so the AA mask is not exact while a field is on and
  cluster sub-rect tiles are refused.
- **Readout**: `BasinStats.Published`, measured only while a Basin boundaries section is open.
  `--basin-stats PATH` measures a pass of its own at the output size.
- **Checks** (`Server.Tests/S2285BasinMeasuresTests.cs`): a line and a circle (D = 1), the Koch snowflake
  (log 4 / log 3), brute-force recounts, a smooth Newton boundary, Lagrange basins above ln 2, every family's
  field against its own outcome buffer.
- **Limit found**: the two-root potential's home view reads D about 1.2, not 1, because Newton's strips pile up
  beside the boundary at pixel scale. Its boundary at x = 1/sqrt(3) reads 1 when zoomed.

### 8.20 C4 as built (#2264): boundary outline, entropy shade, three-outcome marker

- **Pass**: the same `BasinFieldPass` as #2285, so the same families, recolour path, batch keys and refusals:
  `BasinEdge`, `BasinEdgeWidth`, `BasinShade`, `BasinWada` (window: `BasinWindow`). A `BasinField` replaces the
  outcome colours, so the overlays do not draw under one.
- **Adaptive AA**: `MaskExact` is false while one is on, so every AA sample is a full frame with its own overlay
  and the average is an anti-aliased line. **Solid blocks**: the pass runs after they are filled, on the finished
  outcome buffer; blocks are uniform inside, so they change no boundary.
- **Billiard Rays is left out**: a pixel there is a length-weighted mix of rays with different gates, not one
  outcome.
- **The marker is a hint, not a test**: Wagemakers, Daza & Sanjuan 2020 refine the grid until the count settles;
  this counts once at pixel size.
- **Checks** (`Server.Tests/S2264BasinOverlayTests.cs`): hand-written masks, a brute-force outline, entropy 0 and
  ln 2, every family equal to its plain frame plus one pass (also after histogram equalising), Henon-Heiles marked
  along over 90 % of its boundary and z^2 - 1 nowhere.

### 8.21 #2049 part B as built: solid blocks for every basin family

- **What it is**: `Engine/Calculators/SolidBlockFill.cs`, the 16 × 16 tile form of the Mariani–Silver idea that
  Black Hole Shadows (#1970) and Hénon–Heiles had, shared by the nine basin families through `SolidBlocks` and
  `ISolidBlockSource`. The rings of all tiles are traced, a tile whose ring has one outcome is filled, and the
  rest is traced. Opt-in: `PhysicsSolidBlocks` (Hénon–Heiles keeps `HenonHeilesSolidBlocks`), a region-snapshot
  key, so `--param`, regions, saved user systems and the Command builder carry it.
- **When it runs**: only with one flat colour per outcome (`PhysicsColouringCapabilities.FlatOutcomes`), no Relief
  3D and no theme that colours by more than the outcome. Params says which condition is missing.
- **Two passes, not per tile**: ring pixels, then the pixels of the tiles left over, each in one parallel loop
  over pixels. The first form gave each tile to one thread, so the last expensive tiles ran alone and small
  frames were slower than without the skip; it also traced tile corners twice.
- **On the GPU** the rings are the first batch and the rest the second. Auto compares CPU and GPU on the pixels
  of the first batch.
- **Refusals**: a cluster does not split such a frame (`SubRectRefusal`), and adaptive anti-aliasing samples whole
  frames (`MaskExact` false), each with its own blocks.
- **What it misses**: an island inside a tile that does not touch its ring. `--odegpuprobe solid` fails when a
  pixel that was traced in both CPU frames differs, so a miss is always such an island. On the GPU in fp32 two
  full frames differed by a few boundary pixels (#2350, fixed since: §8.25), so there the probe allows
  max(1 in 10,000, twice what two full frames differ by).
- **Checks** (`Server.Tests/S2049SolidBlocksTests.cs`): presets of all nine families equal their full frame
  pixel for pixel, colours and outcomes, with the one island they show at 128 × 80 (3 pixels of Black Hole + Ring's
  Heavy Ring) stated by number; the GPU route on a stand-in kernel (batches, failure, cancellation, Auto).
- **Measured** (`--odegpuprobe 320 200 solid`, Release, 12-thread dev box, flat colours; time of the full frame
  over time with solid blocks):

  | Family | Presets | CPU speed-up | Filled | Pixels missed (of 64,000) |
  |---|---|---|---|---|
  | Hénon–Heiles | 6 | 1.2–2.2× | 27–55 % | 0 |
  | Three-Body (Fates) | 4 | 1.7–4.1× | 12–46 % | 0 |
  | Spinning Binary (No Spins not run) | 4 | 1.1–4.7× | 1–76 % | Levin Conservative 12 |
  | Magnetised BH | 6 | 1.3–4.5× | 34–56 % | 0 |
  | Mixmaster | 4 | 1.0–1.1× | 6–19 % | Kasner Basins 1 |
  | Black Hole + Ring | 3 | 1.9–3.4× | 32–60 % | Heavy Ring 37, Fates 80 |
  | User Potential | 3 | 2.9–3.7× | 50–57 % | 0 |
  | User Hamiltonian | 3 | 1.3–3.1× | 27–36 % | 0 |
  | User System | 7 | 1.2–3.0× | 21–59 % | 0 |

  Median 1.9×. On the GT 710 in fp32 (`solid gpu single`) the second batch often costs what the first saves:
  Hénon–Heiles 0.4–2.5×, Three-Body 0.8–1.0×, Magnetised BH 1.0–1.1×, User System 1.0–2.2×, Spinning Binary
  0.9–4.2×.

### 8.22 #2348 and #2349: slow-double GPUs, and tiny errors

- **#2049's GT 710 measurement** (240 × 150, 12 CPU threads, before #2348). fp32 is where such a card helps; its
  fp64 runs 20–50× slower than the CPU. No Intel UHD was available.

  | View | CPU | D3D11 fp32 | Vulkan fp32 | D3D11 fp64 |
  |---|---|---|---|---|
  | Magnetised BH — Kick Basins | 794 ms | 459 ms (1.7×) | 501 ms (1.6×) | 28.3 s |
  | Magnetised BH — Strong Field | 999 ms | 664 ms (1.5×) | 756 ms (1.3×) | not run |
  | Magnetised BH — Meridional, High Angular Momentum | 426 ms | 474 ms (0.9×) | 705 ms (0.6×) | not run |
  | Mixmaster — Kasner Basins | 3.0 s | double only | double only | 155 s |
  | Black Hole + Ring — Fates | 11.6 s | double only | double only | 492 s |

  Every finished run met the #2049 pass rule. Black Hole + Ring's longest pass was 2.34 s, past the 1 s limit and
  near the ~2 s at which Windows resets the driver.
- **#2348, pass length**: the pass budget has a floor of 16 attempts, so on that card a pass over a whole chunk
  (up to 2^18 trajectories) could not get short enough. `OdePassBudget.Items` now sizes the chunk too: 2,048
  trajectories for a family it has not measured, then as many as a floor-budget pass can run in the target time
  (at most 16× more per chunk, at least 64). A fast card is back at full chunks within its first four.
  The same view, 96 × 60, then took no pass longer than 152 ms (D3D11) and 276 ms (Vulkan).
- **#2348, Auto**: the first frame timed the whole GPU trace before it timed the CPU. It now builds the shader,
  times the CPU on a sample, and stops the GPU at 1.5× the CPU's estimated time (at least 250 ms). The frame and
  those after it trace on the CPU, and the route says *CPU faster*. A forced GPU, and *fp32 always* for live
  frames, are not limited.
- **#2349**: `PowM02`, err^(−1/5) in fp64, starts from a float. Below ~1e-38 the seed was infinite and the next step
  not a number, so a state that decays to zero stopped at t ≈ 80 instead of its time limit. The error now counts as
  at least 1e-30, which gives the same largest step growth (5×). The black hole kernel had the same line.
- **Checks**: `S2348SlowGpuOdeRouteTests` (a kernel that never finishes; the measured cost replayed through the
  budget), `S2215OdePassBudgetTests`, `S2349OdeTinyErrorTests` (y' = −y to t = 200 against exp).

### 8.23 #2249 as built: maps, attractors and sections on the GPU

- **Template hooks** (`Rendering.D3D/OdeKernelSource.cs`; a family without them compiles to the kernel it had):
  `FAM_CHECK_STATE` (the end test may read and write the channels and the time), `FAM_MAXSTEP_CH` (the step cap
  may read them) and `FAM_MAP` (no integrator: one iteration is one step of the budget, t counts iterations).
- **State per trajectory**: the ball it is in and since when (attractors), and the section period and the next
  section's number, in channels that are saved between passes. The checks run in the CPU's order: exits, then
  attractors in text order (only at sections when there is a period), then the time limit and `classify`.
- **Sections**: the step cap ends each step on k·T, with T read from the launch state, and t snaps to it.
- **fp32**: the section and settle tests allow for float rounding of t (5e-7 relative; 1e-6 + 2.5e-7 t), as the
  CPU's do for double (1e-9; 1e-12).
- Nothing in a system's text is refused for these features now. The *emitter refuses* badge stays for a text the
  emitter cannot write.
- **Checks** (`Server.Tests/S2249UserSystemGpuP6Tests.cs`, Vulkan): emitted rates or next state, exits, step cap,
  ball, settle time and period against the CPU on 2,048 random states of 17 systems, fp32 and fp64 (0 off);
  fate, time, step count and end state launch by launch on the S2165 systems; the three presets under the
  #2049 pass rule (0 interior and 0 edge pixels differ, fp32 and fp64).
- **Measured** (`--odegpuprobe 160 100 usersystem`, GT 710, 12 CPU threads):

  | Preset | CPU | D3D11 fp32 | Vulkan fp32 | D3D11 fp64 | Vulkan fp64 |
  |---|---|---|---|---|---|
  | Henon Map | 43 ms | 2.0× | 3.2× | 3.3× | 2.7× |
  | Duffing Wells | 349 ms | 27× | 20× | 1.1× | 1.2× |
  | Driven Duffing Sections | 499 ms | 4.3× | 23× | 0.2× | 0.3× |

  WARP was measured too. No interior pixel differs on any of the three backends, and at most one edge pixel does
  (fp32). Part of the fp32 lead is its looser tolerance: the CPU at that tolerance takes 37 ms on Duffing Wells
  and 90 ms on Driven Duffing Sections. A frame this short is timed to a few milliseconds only.

### 8.24 P2 / B1 as built (#2149): variational equations and the chaos indicators

- **What.** One tangent vector v per launch, v' = J(y) v for a flow and v → J(y) v for a map, carried beside the orbit
  through the same Runge-Kutta stages. From L(t) = ln(\|v(t)\| / \|v(0)\|): MEGNO (the mean ⟨Y⟩, with Y = 2 (L − mean L)),
  FLI (max L) and FTLE (L / T). `Engine/Scattering/ChaosIndicators.cs`; the header has the formulas and their sources.
- **The orbit does not change.** The tangent takes no part in the error control, so steps, fate and final state are
  the plain trace's bit for bit, on the CPU and in the kernel. v is rescaled to length 1 after every step.
- **Where J comes from.** `RealExpression.Tangent(f, moving)`: the directional derivative as one expression, so shared
  parts are computed once. User systems and Hamiltonians derive it from their text. The built-in families have
  their equations written as `RealExpression` texts (`TangentFields.cs`) that a test holds against the hand-written
  ones, so there is one derivative path. The ring's field needs second derivatives of K, from DLMF 19.4 and 19.5.
- **Values outside the tangent.** A variable the outcome does not depend on through the motion (the carried time, a phase that
  only counts turns) has no tangent of its own. Mixmaster's vector is kept on the tangent of its constraint. The
  energy correction of User Hamiltonian is not part of it.
- **GPU.** Seven of the nine families: User Potential and User Hamiltonian have no GPU kernel and measure on the CPU.
  `FAM_TANGENT` compiles a second kernel per family; kernels without it are unchanged, byte for byte.
- **FXC build time was the hard part.** Mixmaster took 80 s and Spinning Binary more than 190 s at first. What cut it:
  one loop that forms the orbit's and the tangent's stage sums together; one shared reciprocal per denominator
  (`RealExpressionHlsl.Emit(..., reciprocal)`) and one `sincos` per angle; the software reciprocal instead of a
  double division; one call site for the constraint projection; the ring's field evaluated once per rate. Now, on
  D3D11 in fp64: Hénon-Heiles and Three-Body 1 s, Spinning Binary 4 s, Magnetised Black Hole 9 s, Mixmaster 24 s, Black
  Hole and Ring 31 s. Once per machine: the shader blob cache keeps them.
- **Pass rule.** A pixel is off when a value differs by more than 1/255 of its colour scale. fp64: 0 interior pixels off on all
  seven GPU families on both routes; maps are held to twice the CPU's own floor (the launch moved by 1e-12), since a
  chaotic map amplifies the last bit. The fp32 floor is the CPU with its state rounded to single precision after each step.
- **Colours.** `ChaosColours`: a fixed scale each. MEGNO diverges at 2 in Okabe-Ito blue and amber; FLI and FTLE use
  Cividis. With *hue = fate* they set the brightness, dark to bright. ColorGen reads `megno`, `fli`, `ftle`; *Two
  Channels* has `FtleTime`. A view that cannot measure them keeps its fate colours.
- **Not in it.** Black Hole Shadows (its own kernel); the spectrum and the largest growth over all directions
  (#2234, on top of this path); complex maps. For z → f(z) the tangent map is multiplication by f'(z), so the
  map recursion of MEGNO would need only the ln\|f'\| that the distance estimate already sums; an idea, not built.
- **Checks** (`S2149ChaosIndicatorTests`, `S2149ChaosGpuTests`, `S2149ChaosColourTests`): closed forms for a free
  particle and a saddle; tangents against central differences on random states (1e-10); the log growth against two
  real orbits a tiny distance apart; regular orbits towards 2 and chaotic ones on a line of slope λ/2 with λ from the two-orbit
  method; Dual Orbit's own Jacobian (#1128) against the map's; GPU against CPU by the pass rule; every family's
  pixel against its scene's trace with the colour arithmetic written out in the test.

### 8.25 #2350 as built: the pass budget no longer shows

- **Cause, confirmed.** A resumed pass worked the first stage k1 out again from the saved state. On paper it is the last
  stage of the step before (Dormand-Prince reuses it); on a GPU it is compiled in another place, where a*b + c may be
  contracted differently, and came out a last bit off. The step budget follows measured pass times, so two frames
  of one view were interrupted in different places and differed. `--odegpuprobe passes` traces one job with several
  budgets: before the fix, all 640 launches of the Driven Pendulum differed in fp64 on D3D11 at a budget of 7 steps, and
  105 of 544 in fp32 on Three-Body, 7 of them with another fate.
- **Fix.** k1 is saved with the state (with the tangent's k1 beside it), and a stage-loop family saves whether it has one,
  since a Mixmaster segment asks for a new one. Result: 0 launches differ, bit for bit, for all seven ported
  families on D3D11 and Vulkan, in fp32 and fp64 (Mixmaster and Black Hole + Ring have only fp64), plain and with the
  tangent.
- **What holds.** One kernel on one device gives one picture. Two routes, two GPUs or a driver update can still
  differ in a last bit, and a chaotic launch then shows it.
- **Cost.** On a GT 710 at 160 x 100, mean of two runs before and after: Three-Body and Magnetised Black Hole within 1 % in fp64;
  in fp32 Three-Body 55 ms both times and Magnetised Black Hole 249 to 265 ms on D3D11.

### 8.26 #2353 as built: user systems with functions build in seconds

A user system whose rates call sin, exp or another function built its fp64 shader on D3D11 in up to two minutes: the
unrolled step held seven copies of each software double function (§8.12). Such a system now takes the stage
loop in double, as the built-in families with functions do: Driven Pendulum 119 s to 4.6 s, Driven Duffing
Sections 21 s to 4.7 s. Systems of plain arithmetic keep the unrolled step, which runs 10 to 40 % faster in fp64.

### 8.27 O1 as built (#2234): Lyapunov spectrum, launch-plane FTLE, declared invariants

- **Several tangent vectors.** `Engine/Scattering/LyapunovSpectrum.cs` carries k vectors beside the one of #2149, through the
  same Runge-Kutta stages. After every accepted step they are made orthonormal (modified Gram-Schmidt); the logs of the
  lengths, added up and divided by the time, are the exponents (Benettin et al. 1980, as Skokos 2010 restates it).
  k is the number asked for, up to the directions the motion has. The orbit, and the indicators of #2149, stay
  bit for bit what they were.
- **Directions a motion has.** A variable that only counts (the carried time, a frozen parameter) is left out, and Mixmaster's
  vectors stay on the tangent of its constraint. So Spinning Binary has 12, Mixmaster 5, a
  user system one per state variable and every other family 4.
- **FTLE of the launch plane.** The first two vectors start as the derivative of the launch by the picture's two axes
  (central differences of fourth order on `ILaunchMap.Launch`), so an `init` line that depends on the pixel is included.
  The triangular factor of the two is kept with a separate log scale, and its largest singular value gives
  ln(σ)/T (Shadden, Lekien & Marsden 2005; Haller 2015). `Ftle` of #2149 follows one fixed arrow; this is the maximum over all.
- **Invariants.** `invariant NAME = EXPR` (up to 8). Drift = \|I_end - I_0\| over the larger of the two sizes, where a
  size is the sum of the absolute values of the terms the expression adds up. Dividing by \|I_0\| would blow up for a
  quantity that cancels to 0 at the launch. The Lab evaluates dI/dt along the equations at random states and says "kept" or "not
  kept by the equations".
- **Where they show.** Colour by `FtleMax`, `Lyapunov` (with `PhysicsLyapunovIndex`; blue, pale at 0, amber) and, for user
  systems, `InvariantDrift`; ColorGen `ftleMax`, `lyap1`..`lyap8`, `lyapSum`, `invariantDrift`; *Chaos at the view centre* under
  the parameters; the Drift badge; `centreLaunch` in `--basin-stats`. A theme is given only as many exponents as it reads.
- **CPU only.** The kernels carry one vector (§8.24 has what that costs in FXC build time). A frame that needs more
  says "CPU measurement" in the status bar. The 1st exponent is the FTLE of #2149 and still runs on the GPU. Follow-up in
  epic #2233: k vectors in the kernels.
- **Checks** (`S2234LyapunovSpectrumTests`, `S2234ObservablesTests`): the exponents of the Lorenz equations add up to the
  divergence -(σ + 1 + β) (-13.666667) and those of a damped oscillator to its friction; conservative families come out in
  pairs of opposite sign; a regular Hénon-Heiles orbit under 0.0015 and a chaotic one at 0.137; the launch-plane FTLE
  against finite differences of whole trajectories to 7 digits on six families; drift of a rigged system against its closed
  form; every family's pixel against the readout's figure with the colour arithmetic written out in the test.

### 8.28 C3 as built (#2263): Lagrangian descriptors

- **What it measures.** The length of each launch's orbit in phase space within a window (*PhysicsLagrangianWindow*), forward,
  backward or both (Mancho et al. 2013), or the p-norm: the sum over the variables of \|rate\|^p (Lopesino et al. 2017). For a
  map, the same over its jumps, forward only (Lopesino et al. 2015; FF knows no inverse of a map). The definitions, sources
  and the limits of the method are in the header of `Engine/Scattering/LagrangianDescriptor.cs`.
- **It rides on the steps.** The forward sum uses the accepted steps of the fate's own trace and takes no part in the error
  control, so orbit, steps and fate are the plain ones bit for bit. The velocity inside a step comes from the cubic Hermite interpolant:
  three Gauss-Legendre nodes for the arc length, four pieces with the exact integral of \|linear\|^p for the p-norm, whose
  cusps would otherwise show as noise. The issue asked for one pass; the past needs a second trace, of the negated
  equations from the same launch, whose time runs below 0. Attractor, section and classify rules are left out of it.
- **Ends at the exit, not at the step.** The first version added the whole last step. How far a step overshoots an exit
  jumps from pixel to pixel, and in fp32, with its longer steps, 204 of 324 Hénon-Heiles launches were visibly off. The sum now ends where the
  interpolated orbit meets the exit rule (16 bisections): 0 of 324.
- **GPU.** `FAM_DESCRIPTOR` in `OdeKernelSource` (1 arc length, 2 p-norm) for Hénon-Heiles, Three-Body and User System; the
  past is a second job with the direction -1 (`OdeJobTemplate.Past`). One REAL more in the resumable state and in the output, so any
  pass budget gives the same bits. The outcome test and the bisection share one loop, so FXC inlines the family's rules once:
  0.4 to 9.6 s per kernel on D3D11 (GT 710 box), once per system and form. A frame that needs the tangent vector too is traced on the CPU.
- **Families.** The five whose orbits run in plain time and coordinates: Hénon-Heiles, Three-Body, User Potential, User Hamiltonian
  (with its energy correction) and User System. Not the magnetised hole, the ring, the binaries or Mixmaster (`UsesLagrangian`).
- **Where it shows.** Colour by `LagrangianForward`, `LagrangianBackward`, `LagrangianSum`; ColorGen `lagForward`, `lagBackward`,
  `lagSum`. The colour is the active palette at 240 units per unit of ln(1 + M): M often varies by less than a factor of two over
  a bounded region, so the 24 of the time channels left the picture flat. Launches without a fate are coloured too. Presets
  *User System - Duffing Tangle* and *Henon-Heiles - Path Length Section*.
- **Checks** (`S2263LagrangianDescriptorTests`, `S2263LagrangianGpuTests`, `S2263LagrangianColourTests`): closed forms on a circle and
  a linear saddle; the pendulum's ridges on its separatrix, by the energy; forward and backward swap under time reversal, bit for
  bit; the built-in families against their equations typed in as text. `--odegpuprobe lagrangian` on 18 presets, D3D11 and Vulkan, fp32
  and fp64: the median difference from the CPU is about 1e-5 palette units in fp64 and 0.1 or less in fp32, and no preset has more
  launches off than the CPU floor allows.

### 8.29 Status badges and the per-pixel trust flags as built (#2272, foundation F-C)

- **One flag byte per pixel** (`TrustField`, `Engine/Models/TrustField.cs`), filled where the nine trajectory families store a
  launch, so the CPU and GPU routes share it: undecided, and why it stopped early (step budget, collapsed step, not finite). The
  reason comes from what every trace already returns: accepted steps, time and end state. Beside it, a float per pixel with the relative drift
  of a conserved quantity: the energy (Hénon-Heiles, User Potential, User Hamiltonian, User System with an `energy` line), the
  Jacobi constant (Three-Body), H = -1/2 (magnetised hole), the norm of the 4-velocity (hole and ring). Where a quantity adds up
  large terms that cancel, near a horizon or in a deep well, the drift is relative to those terms.
- **No drift for two families.** Mixmaster puts its state back on H = 0 in every segment, so the end value says nothing. The energy
  of the post-Newtonian binaries is conserved only to the order of the expansion, and not at all with radiation reaction.
- **No drift where it is not a check.** A User System whose equations change the energy (friction, a drive) at the params in use
  (`RealSystemModelClass.KeepsEnergy`, #2265) has none in the buffer; its own readout still shows the change.
- **Filled pixels** (solid blocks) take the flags and the drift of their ring. They were not traced, so the drift carries a minus
  sign and the counts leave it out.
- **`FrameTrust`** counts a frame for the badges. Other basin types count their undecided outcomes (`BasinFieldPass.OutcomesOf`),
  escape-time types the pixels at the iteration cap, with the late escapes that say a cap is short (#1426). Counts that stayed on
  the GPU are not fetched for a badge. The median is read off a histogram, good to 1 %.
- **Status texts** come through two interfaces, `IPrecisionLabelSource` (an arithmetic) and `IFrameReadoutSource` (a readout or a
  problem). The host used to pick them from a list of types, which had left out Microlensing, User Potential, User Hamiltonian, Newton,
  the escape-time families, Tear Drop and User Equation: their texts never reached the bar.
- **The bar** (`FrameBadges`, `FrameBadgeStrip`): route, precision, time and size left the text and became badges. A badge with
  nothing to say is absent. In a narrow bar they fold by priority, warnings last (`ToolbarOverflowPanel`, #2056), and the text
  is cut only after that. The choice of badges is saved in `status-badges.json`. Display only: no batch flag.
- **Not covered:** march steps of the 3D raymarchers and samples of the Buddhabrot (neither is counted today).
- **Checks** (`S2272StatusBadgesTests`): the drift of a harmonic oscillator recomputed from its end state, and its growth with
  the tolerance; counts against the outcome, step and iteration buffers in every family; solid blocks against tracing every pixel; every
  calculator with a status text must say which kind it is.

### 8.30 Trust overlay as built (#2265, C5)

- **`TrustMask`** (`Engine/Models/TrustMask.cs`) turns what the calculators keep into one byte of doubts per pixel: undecided,
  stopped early, drift over a limit (`TrustField`, §8.29), at the iteration cap (escape counts), or undecided outcomes of the other
  basin types. A doubt about the whole frame comes beside it: past the centre's detail limit (#1787's estimate), pixels closer
  than two steps of plain double, a quick look, or a live frame in cheaper arithmetic. `TrustLimits` holds the limits, and the status
  badges use the same ones.
- **A display layer, not a render parameter.** Nothing runs while it is off, and it is not in regions or `--param`. The live host
  paints it after the snapshot that Save Image, the ASCII view and exports read (`FractalRenderHost.TrustOverlay.cs`), so a change
  repaints without a new render and no export carries it unless *Also on saved pictures* is on. A window recording counts as an export.
- **Exports and `--batch`**: `PosterRequest.TrustOverlay` paints and `TrustCapture` returns the mask, which follows a turned view and a
  letterbox. The mask is that of the first, unjittered sample. Flags: `--trust-overlay`, `--trust-doubts`, `--trust-drift`,
  `--trust-color`, `--trust-mask` (image mode).
- **Styles**: grey at the pixel's brightness, diagonal lines, or a flat colour (yellow `#FFCC00`). A doubt about the whole frame greys or
  hatches it, since a flat colour would leave no picture.
- **Not drawn** on 3D views, Relief 3D (its pixels are not the calculated ones), stereo pairs and cluster frames; the panel says why.
- **Checks** (`S2265TrustOverlayTests`): a pendulum at tolerances of 1e-3 and 1e-5, marked exactly where v^2/2 - cos x of the end state,
  worked out in the test, is further from the start's than the limit; pictures without marks bit-identical, and with marks identical elsewhere;
  the cap marks against a plain z^2 + c loop.

### 8.31 O2 as built (#2235): fixed-step methods, run report, convergence check

- **`method NAME step EXPR`** in the system text: `verlet` (order 2), `symplectic4` (Suzuki's composition of five Verlet steps,
  order 4) and `midpoint` (implicit, order 2, solved by iteration). `FixedStepIntegrator` runs them behind the same
  `ScatteringIntegrator.Trace` entry, so exits, sections, tangents, Lagrangian descriptors and trust flags work as before. The two
  explicit ones need two halves of the state whose rates read only the other half: a two-colouring of "a' reads b" taken from
  the equations, with a message that names the variable in the way. The step may use the params, is capped by the Integrator's
  Max step, and is fitted to `section every`. `maxstep` is refused, because the bounded energy error rests on equal steps.
- **GPU**: `FAM_FIXED` in the ODE template, a loop of its own, so every other kernel's text is unchanged. The clock is a compensated
  sum (Kahan 1965): 40,000 steps of 0.01 added in fp32 end at 400.079 otherwise, almost eight steps late. With chaos indicators or
  Lagrangian descriptors such a system runs on the CPU. `--odegpuprobe fixed` compares eight systems with the CPU:
  every fate and step count equal in fp32 and fp64 on Direct3D 11 and Vulkan (GT 710) and WARP.
- **Trust limits**: a fixed step has no tolerance to compare a drift with, so its limit is 0.01 (`TrustLimits.FixedStepDrift`, FF's choice).
- **`RunReport`** (`Abstractions/Render`): method, tolerance or step, device, precision, the counts of `FrameTrust`, every drift with
  its limit, and the check. `RunReportBuilder` fills it from the calculator that just drew the frame and writes it as JSON with a
  format name and a version, for O3's run manifest (#2236). Types that integrate trajectories get `NAME.report.json` beside
  a saved picture by default (Save Image, poster, wallpaper, AOV EXR, `--batch` stills); it can be turned off in the panel or
  with `--run-report off`. A file of that name that is not a run report is never replaced. Videos and slideshows write none.
- **`ConvergenceCheck`** compares three outcomes per launch: as drawn; the 5(4) pair in double at a thousandth of the tolerance (no
  looser than 1e-11); and Gragg-Bulirsch-Stoer extrapolation at that tolerance. Both accurate ones agree on another fate:
  the pixel is wrong. They disagree: double precision cannot settle it. Counted apart for pixels next to another outcome.
  The launches are a stratified sample with a fixed seed, about 2,000, or all of them, traced by the families' own calculators through
  their pixel mask. Shares come with Wilson's interval. "Not converged": over 0.2 % (and at least 3) of the launches
  away from a boundary change, or the changed share is over 1 % for certain. Both limits are FF's choice.
- **Two lessons.** Without Gragg's smoothing step the extrapolation never looks at the end of a step, and a Mixmaster orbit went through
  a wall there. With five rows its steps were ten times those of the pair, and since exits are tested once per step it missed
  exits that are only passed through; three rows (order 6) keep the steps alike.
- **Finding.** *Mixmaster - Kasner Basins* at its own tolerance of 1e-9 has 5 % of the 2,040 pixels sampled wrong at 320 by 180, all next to
  another outcome: 3.3 % at 1e-10, 2.9 % at 1e-11, 1.5 % at 1e-12, with 2.5 % that double precision cannot settle.
- **Panel**: *Reliability* under the Params form and in the Physics Lab's Inspector (`ReliabilityViewModel`), fed by `RunDiagnostics`.
  A check stays with the report until the view or a parameter changes. Flags: `--run-report`, `--convergence-check` (image mode).
- **Checks** (`S2235*Tests`): the energy error of a pendulum and a Kepler orbit bounded for the three methods and growing with
  the time for the adaptive pair; Verlet ending closer than an adaptive run of similar cost; orders 2, 4 and 2; an oscillator whose fate has an exact solution, where the check must
  find exactly the wrong pixels; Wilson's interval against its defining equation; every family checked with a sample traced on its own and
  with the picture's outcomes, with equal results.

## 9. Prior art and credit

A language for user-defined ODE systems with derived Jacobians is standard practice in
scientific software, and basin computation for user-supplied systems exists in Basins.jl
(JuliaDynamics; see the bibliography). FF claims nothing new here. Its contribution is
fitting the systems into its existing renderers: launch-space fractals, GPU routes,
Math Plane explainers, batch reproducibility. Sources this plan leans on, all already
in [Resources-Bibliography.md](../Resources-Bibliography.md): Dormand & Prince 1980 and
Hairer, Nørsett & Wanner 1993 (integrator); Cincotta & Simó 2000 and Froeschlé, Lega &
Gonczi 1997 (indicators); the shipped families' own entries for their twins. Any built-in
potential or example added by a slice gets its own entry in that slice.
