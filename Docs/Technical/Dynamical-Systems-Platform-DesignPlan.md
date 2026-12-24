# FF as a Dynamical Systems Instrument — Design Plan

**Tracking epic:** [#2233](https://github.com/AloneButUnsober/FracturingFog/issues/2233).
**Status:** design doc. Tiers 2 and 3 (§5, §6) are filed as slice issues (§10); tier 4 (§7)
is recorded here and not filed.

**Related docs:**
[Physics-DSL-DesignPlan.md](Physics-DSL-DesignPlan.md) (epic #2159: user ODE systems, the
Physics Lab; its §5 boundaries are revisited in §4.3 below);
[Theoretical-Fractal-RnD.md](Theoretical-Fractal-RnD.md) §2.10–§2.12 (Cosmic Web II, orbital
chaos, the parked fluid note);
[Resources-Bibliography.md](../Resources-Bibliography.md#dynamical-systems-platform) (every
source this plan names).

---

## 1. Question and verdict

As FF grows into physics simulation, can it be treated as a general dynamical systems
generator and simulator, so that a researcher could build a simulation of a theoretical
concept in it? Would solving PDEs and other non-ordinary equations help?

**Verdict: yes, with a deliberate position.** FF already *is* a dynamical systems explorer:
almost every family follows one loop (§2). What it lacks for research use is not more
solvers but **trust and data out**: measurements beyond colour, convergence diagnostics,
raw exports, scripting and a validation suite (tier 2, §5). New *kinds* of system follow
(tier 3, §6): parameter-space views, stochastic systems, and 2D field systems (PDEs).

FF should be **the instrument for exploring, measuring and exporting dynamical systems
reproducibly, with every source credited**, and should interoperate with mature solver
suites rather than compete with them (§3).

## 2. What FF already is

Nearly every family runs the same loop:

```
pixel ──launch map──▶ initial state or parameter
      ──evolve──────▶ map iterate / ODE trace / ray / lattice update
      ──observe─────▶ fate, time, accumulators (trap, winding, closest approach, …)
      ──render──────▶ colour, height, volume, video frame
```

| Evolution kind | Shipped in FF (examples) |
|---|---|
| Discrete maps | Escape-time 2D families, Julia/Mandelbrot pairs, Lyapunov (#851), Kleinian groups, User Equation, User Bulb |
| ODEs (adaptive Dormand–Prince core, #1923) | Black-hole shadows (#1922), Hénon–Heiles, three-body, spinning binaries, Mixmaster, user potentials / Hamiltonians / systems (#1994, #1997, #2161) |
| Hybrid (flow + events) | Billiard rays (#1505), Wada mirror spheres (#1439) |
| Waves / fields (closed form) | Double-slit fractals (#1565, #1605) |
| Lattice / stochastic | Percolation and Ising clusters (#2052) |
| Particle / grid | Cosmic Web (#2020); particle-mesh N-body planned (#2142) |

Supporting machinery already shared: the GPU ODE route and pass budget (#2049, #2215),
basin entropy and uncertainty exponent (#1127), chaos indicators planned for ODE families
(#2149), float AOV export to EXR (`--aov-exr`), headless `--batch` with the Command builder
(#64), the JSON-RPC render server (`Server/`), and the citation contract.

## 3. Position: instrument, not solver suite

| Tool (prior art) | Strength | FF's relation |
|---|---|---|
| DifferentialEquations.jl (Rackauckas & Nie) | Breadth and rigour of ODE/SDE/DDE solvers | Interoperate: export systems and data; do not chase its solver catalogue |
| Dedalus (Burns et al.) | Spectral PDE framework for research | FF's field systems (§6.3) are exploratory and visual, not a replacement |
| MatCont (Dhooge, Govaerts & Kuznetsov), AUTO | Numerical continuation and bifurcation analysis | Tier 4 (§7.1); interoperate first |
| Basins.jl (JuliaDynamics) | Basin analysis of user systems | Already credited; FF renders the same ideas at image scale |
| Ready (GollyGang) | Interactive reaction–diffusion and cellular-automata explorer | Prior art for §6.3 presets |
| Visions of Chaos (Softology) | Broad visual simulation collection | Prior art for breadth; FF's difference is measurement, export and reproducibility |

FF claims nothing new in any solver. Its contribution is the combination: deep-precision and
GPU rendering, launch-space and parameter-space imaging, video, batch reproducibility, raw
data out, and a citation trail a researcher can put in a paper.

## 4. One system model

### 4.1 Shape

A *system* is: state (variables, or fields for §6.3), parameters, an evolution rule of some
**kind**, a launch map (pixel → initial state, or pixel → parameters), observables, and
fates. The Physics DSL system text (#2161) already has all of these for ODEs. This plan adds
an `evolution` kind to it rather than a second language:

| Kind | Rule | Engine |
|---|---|---|
| `map` | `x(n+1) = F(x(n))` | Discrete maps (#2165 plans the user form) |
| `ode` | `x' = F(x, t)` | Shared Dormand–Prince core (shipped) |
| `sde` | `dx = F dt + G dW` | §6.2 |
| `field` | `u_t = F(u, ∇u, ∇²u, …)` on a grid | §6.3 |
| `dde`, `hybrid` | delays; flow with impact events | §7 (not filed) |

### 4.2 Built-ins as system text

Where practical, built-in families should also be expressible as system text (User
Potential and User Hamiltonian already convert, #2161 golden tests). This gives every
family the same observables, diagnostics and exports for free, and makes the built-ins the
validation suite's first fixtures (§5.5).

### 4.3 Revisiting the Physics DSL boundaries

The Physics DSL plan (§5 there) rules out PDEs, user-written engines and loops in the
language, and lists "scope creep toward a general simulation language" as a risk. This plan
keeps the spirit of those rules:

- **Still no loops or mutable state in the language.** A field system is declarative
  (operators, boundary conditions, initial fields); the engine owns time stepping, exactly
  as the ODE engine does.
- **Engines stay code.** §6.3 adds one new engine (a 2D grid stepper), written and tested
  in FF like the ODE core. Users choose its method; they do not write one.
- **Fluids stay parked.** Compressible Euler (Theoretical-Fractal-RnD §2.12) needs its own
  design doc. §6.3 covers smooth reaction–diffusion-type and dispersive PDEs only.

## 5. Tier 2 — research trust (filed)

### 5.1 O1: Observables library

Measurements computed per pixel or per trajectory, usable as colour drivers, AOV channels
(§5.3) and batch outputs:

- **Lyapunov spectrum** for ODE and map systems by the variational equations with periodic
  re-orthonormalisation (Benettin, Galgani, Giorgilli & Strelcyn); the largest exponent and
  the full spectrum up to the state dimension. Builds on the variational equations of #2149
  (MEGNO / FLI).
- **Finite-time Lyapunov exponent (FTLE) fields** over the launch plane (Shadden, Lekien &
  Marsden; Haller, already credited).
- **Basin entropy and boundary basin entropy** (Daza et al., shipped in #1127) generalised
  from built-in families to every system with fates; **basin boundary dimension** from the
  uncertainty exponent (#1127).
- **Conserved-quantity drift**: the user declares invariants (energy, angular momentum);
  FF reports their drift per trajectory.

**As built (#2234).** Details: [Physics-DSL-DesignPlan.md §8.27](Physics-DSL-DesignPlan.md).

- The spectrum and the launch-plane FTLE for all nine ODE basin families, flows and maps, as colourings, ColorGen
  inputs, a readout for the launch at the view centre, and in `--basin-stats`. On the CPU only.
- Basin entropy, boundary basin entropy and the uncertainty exponent came with #2285 (batch 3A) for every type with
  fates, user systems included; nothing was left to add here.
- `invariant NAME = EXPR` in the system text: drift per launch as a colouring and a ColorGen input, per frame on the
  Drift badge.
- Not in it: AOV channels (O3 #2235), and a GPU route for the extra directions (follow-up in epic #2233).

### 5.2 O2: Diagnostics and convergence report

A researcher must be able to ask "is this picture real?":

- **Convergence check:** re-render a sample of pixels (or the whole frame in batch) at a
  tighter tolerance and with a second method; report the fraction of fates that changed and
  where (usually basin boundaries, as the #2049 probe measures).
- **Run report** saved beside every render: undecided pixels, step-cap hits, collapsed
  step sizes, non-finite states, max invariant drift, GPU/CPU route and precision.
- **Symplectic integrators** for long conservative runs (Hairer, Lubich & Wanner, *Geometric
  Numerical Integration*), selectable for Hamiltonian systems so that drift is bounded rather
  than secular. Listed as a #2048 follow-up; this slice files it.

**As built (#2235).** Details: [Physics-DSL-DesignPlan.md §8.31](Physics-DSL-DesignPlan.md).

- `--convergence-check N|full` and *Check convergence* in the Reliability panel, for all ten types that trace one orbit per pixel.
- `NAME.report.json` beside saved pictures of those types (`--run-report on|off|PATH`), with a format name and a version for O3.
- `method verlet|symplectic4|midpoint step EXPR` in the system text, on the CPU and the GPU.
- Not in it: reports for video and slideshow frames; a fixed-step method for the built-in families, which keep the adaptive pair.

### 5.3 O3: Raw data export and run manifest

- **Physics AOVs:** fate, time travelled, step count and every §5.1 observable as float
  channels through the existing EXR AOV path (`--aov-exr`), plus a plain CSV/JSON sidecar for
  scalar summaries. Format choice beyond EXR is this slice's decision; any new format gets its
  bibliography entry then.
- **Trajectory export:** a picked pixel's (or a seeded set's) state history as CSV.
- **Run manifest** (JSON) written with every export: system text, parameters, launch map,
  solver and tolerances, seeds, FF version and commit, route (CPU/GPU, precision), and the
  O2 run report. `--batch` can re-run a manifest exactly.

### 5.4 O4: Scripting client

A small Python client for the existing JSON-RPC render server (`Server/Wire`,
`Server/Protocol`): open a system, set parameters, render, fetch AOV arrays and the manifest.
It lets a researcher sweep parameters from a notebook and keep FF in an existing workflow.
The client is a separate, documented package with its own tests; the server's protocol gains
the calls it needs, versioned.

### 5.5 O5: Validation suite

Golden tests that reproduce *published* results rather than FF's own earlier output: e.g. a
published Lyapunov exponent of a standard system, a known basin entropy, a known Ising
critical value (#2052). Each case cites its source in the bibliography in the same PR and
states its tolerance and why. Runs in CI on the CPU route; GPU cases follow the #2049 pass
rule.

## 6. Tier 3 — new kinds (filed)

### 6.1 P1: Parameter-space slicing and bifurcation views

- Map **any two quantities** (state or parameter) to the image axes; the rest fixed. This
  generalises the Mandelbrot/Julia pairing to every system: launch-plane images (basins)
  and parameter-plane images (stability/fate maps) from the same system text.
- **1D sweeps → bifurcation diagrams**: sweep one parameter across x, plot the attractor's
  sampled states (or section crossings, #2165) on y, with density colouring.
- Works with the Command builder and batch (`--param` axes).

### 6.2 S1: Stochastic systems (`sde`)

- Euler–Maruyama and Milstein schemes (Higham's introduction as the reference) with
  per-pixel seeded noise so renders are reproducible and batch-identical.
- Observables become statistics over an ensemble per pixel (escape probability, mean exit
  time) with the ensemble size reported in the manifest.
- Stochastic basins and noise-induced escape (e.g. noise added to the shipped Hénon–Heiles
  or pendulum systems) as presets.

### 6.3 F1–F4: Field systems (2D PDEs)

The render model changes: the state is the whole grid evolving in time, not independent
per-pixel trajectories. That needs state carried between frames, a simulation clock
separate from the frame clock, boundary conditions, stability limits and checkpoints. It is
closer to Cosmic Web's grid work (#2142) than to the basin families.

- **F1 — field engine:** 2D grids on the GPU (CPU reference), explicit Runge–Kutta in time,
  finite-difference operators, periodic / Neumann / Dirichlet boundaries, a CFL-style step
  limit (Courant, Friedrichs & Lewy) with a clear refusal when violated, checkpoint/resume,
  sim-time ↔ frame-time mapping for video and batch.
- **F2 — field system text:** `fields`, `params`, operators `lap`, `grad`, `div`, boundary
  and initial-field declarations, `method`. Declarative only (§4.3). Initial fields may come
  from any FF image or fractal (fate map, escape count), which is the bridge between FF's
  fractals and its PDEs.
- **F3 — spectral methods:** FFT-based operators on periodic grids; ETDRK4 for stiff
  problems (Cox & Matthews; Kassam & Trefethen's stable evaluation); split-step Fourier for
  the time-dependent Schrödinger equation (Feit, Fleck & Steiger).
- **F4 — presets and gallery:** Gray–Scott reaction–diffusion (Pearson) and Turing patterns
  (Turing); complex Ginzburg–Landau (Aranson & Kramer); Kuramoto–Sivashinsky (as in Kassam &
  Trefethen); a Schrödinger packet through a fractal or double-slit potential, tying into
  #1565. Each preset credits its source in its PR.

Field observables reuse §5.1/§5.3 where they apply (energy, norm conservation for
Schrödinger, pattern wavelength) and export as AOV channels per frame.

## 7. Tier 4 — frontier (recorded, not filed)

### 7.1 Continuation
Track equilibria, periodic orbits and their bifurcations as a parameter varies (MatCont,
AUTO prior art). Large; interoperate via the §5.3 export first.

### 7.2 PDEs on fractal domains
Diffusion and waves on fractal domains and fractal drums ("can one hear the shape of a
drum?", Kac; the fractal-drum results of Lapidus). Distinctive to FF because the domain can be
any FF fractal mask. Needs F1 with masked (non-rectangular) boundaries.

### 7.3 Other kinds
- **DDEs** (delay equations; e.g. Mackey & Glass).
- **Hybrid / event systems** in system text, generalising billiards.
- **Coupled oscillator networks** (Kuramoto model; Strogatz's review).
- **Fluids** (Theoretical-Fractal-RnD §2.12, its own design doc).
- **Fractional-order equations** (niche; no sources chosen, so none cited).

## 8. Obligations on every slice

Per `CLAUDE.md`:

- **Citations:** each slice credits every method, constant, preset and validation value it
  adds, in `Docs/Resources-Bibliography.md`, in the same PR, and names it at the point of use.
- **Batch parity:** every render-affecting option is expressible headless (`--param` via the
  region snapshot, or a `BatchFlagCatalog` flag) and emitted by the Command builder with a
  round-trip test; gaps go to `BatchCommandBuilder.DetectGaps` and get an issue.
- **Help:** user guide / help pages / `Help.Topic` keys updated in the same PR.
- **Bounded runs:** probes and long tests carry timeouts.

## 9. Risks

| Risk | Mitigation |
|---|---|
| Scope creep into a general simulation suite | §3 position; §4.3 boundaries; tier 4 unfiled |
| Pictures read as results without accuracy | O2 run report and convergence check on every render; honesty badges (Physics DSL §6) |
| Chaotic systems make CPU/GPU parity statistical | The #2049 pass rule, not bit equality |
| Field engine changes the render model (stateful frames) | F1 owns state, clock and checkpoints in one place; live view and batch share it |
| Stochastic renders not reproducible | Seeded per-pixel noise; seeds in the manifest |
| Scripting client becomes an attack surface | Same server auth and TLS as today; client only calls the versioned protocol |
| Validation values mis-cited | Each O5 case checked against its primary source; unconfirmed values wait under *Citations awaiting verification* and are not used as gates |

## 10. Slices

| Slice | Issue | Recommended effort | Needs |
|---|---|---|---|
| O1 Observables library | #2234 | xhigh | #2149 |
| O2 Diagnostics, convergence, symplectic | #2235 | xhigh | #2161 |
| O3 Raw data export + run manifest | #2236 | high | — |
| O4 Python scripting client | #2237 | high | O3 |
| O5 Validation suite | #2238 | high | O1, O2 |
| P1 Parameter-space slicing + bifurcation views | #2239 | high | #2161, #2165 |
| S1 Stochastic systems | #2240 | xhigh | #2161 |
| F1 Field engine | #2241 | xhigh | — |
| F2 Field system text | #2242 | high | F1 |
| F3 Spectral methods | #2243 | xhigh | F1 |
| F4 Field presets + gallery | #2244 | medium | F2, F3 |

## 11. Prior art and credit

All in [Resources-Bibliography.md](../Resources-Bibliography.md#dynamical-systems-platform),
checked 2026-12-13: Rackauckas & Nie (DifferentialEquations.jl); Burns, Vasil, Oishi,
Lecoanet & Brown (Dedalus); Dhooge, Govaerts & Kuznetsov (MatCont); Ready (GollyGang);
Visions of Chaos (Softology); Benettin, Galgani, Giorgilli & Strelcyn (Lyapunov spectrum);
Shadden, Lekien & Marsden (FTLE); Hairer, Lubich & Wanner (geometric integration); Higham
(SDE numerics); Courant, Friedrichs & Lewy (step limit); Cox & Matthews and Kassam & Trefethen
(ETDRK4); Feit, Fleck & Steiger (split-step); Pearson (Gray–Scott); Turing (morphogenesis);
Aranson & Kramer (CGLE); Kac and Lapidus (drums); Mackey & Glass (DDE); Strogatz (Kuramoto).
Already credited and reused: Dormand & Prince, Hairer, Nørsett & Wanner, Daza et al., Haller,
Basins.jl, Cincotta & Simó. AUTO is named as prior art only; its entry is under *Citations
awaiting verification* until its reference is traced. The papers' texts have not been read
yet; each slice reads its sources before implementing, and the uses above are planned uses.
