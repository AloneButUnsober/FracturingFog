# Idea Parking Lot

Feature ideas from brainstorms and design sessions, written down **without** committing to
build them. An idea here is not an issue and is not on the work order. The rules are in
CLAUDE.md → *Brainstorm and design sessions*. The work order is
[Open-Issue Development Sequence](Open-Issue-Development-Sequence.md).

- **Capture:** one card per idea, using the template below. No `gh issue create` until the
  user says "promote".
- **Promote:** only when a WIP slot is open (sequence doc §9.4), the overlap check is done,
  the sources are read and prior art is checked, and the cost is estimated. A frontier idea
  is promoted as one time-boxed spike first. On go, file only the next one or two slices.
  Then move the card to *Promoted* with its issue numbers.
- **Prune:** review when an epic closes, or monthly. Promote at most one card per review.
  Cards untouched for 60 days move to *Archived*. Cards are never deleted, and any
  bibliography credit a card added stays (source citation contract).
- **Bugs are not ideas.** File bugs as issues straight away.

## Card template

```markdown
### <Short name>
- **Added:** YYYY-MM-DD · **Last touched:** YYYY-MM-DD · **Session:** <brainstorm topic>
- **Hook:** one line on what it is and why it is interesting.
- **Attaches to:** existing issue / epic (as a follow-up) / foundation F-x (sequence doc §4) / new.
- **Smallest slice:** the least work that would show the idea working.
- **Sources to read first:** author, title, year, URL (credited in
  `Docs/Resources-Bibliography.md`; unread ones under *Citations awaiting verification*).
- **Prior art:** checked or not yet; what FF would build on.
- **Cost guess:** number of batches · recommended effort.
- **Kill criterion:** what result or finding would drop it.
```

## Parked

### 2D gradient-map web (Zel'dovich / adhesion collapse of any 2D fractal potential)
- **Added:** 2026-12-19 · **Last touched:** 2026-12-19 · **Session:** generalising the cosmic web to a 2D plane
- **Hook:** the 2D Zel'dovich map x = q + D·∇ψ(q) is a gradient map. Its density,
  ρ(x) = Σ over preimages 1 / |det(I + D·Hess ψ)|, is the same formula as lensing magnification, so a
  2D cosmic web and a thin gravitational lens are one object. Taking ψ from any 2D fractal (Green
  function, distance estimate, potential, multi-octave noise) gives a "gravitational collapse" stage
  over the whole 2D library: sharp caustic networks that fold and multiply as D grows (animation,
  audio). New colouring channels: stream count (an odd integer, like an iteration count), sign of
  det J (folded or not), eigenvalue class (void / wall / filament, the 2D form of the Doroshkevich
  sign test in #2022), time to first stream crossing. The 2D adhesion model reduces to a weighted
  (power) Voronoi diagram of ψ, which gives cheap crisp cell walls.
- **Physics value (honest):** a true 2D universe is a testbed only (2D gravity has a log potential and a
  1/r force, so its numbers do not transfer to our universe). Useful there: a cheap 4096² particle-mesh
  prototype ahead of #2142 A8, exact checks (1D Zel'dovich is exact until shell crossing; the 2D caustic
  classes are known), and topology / percolation readouts (Minkowski functionals, genus, Betti numbers,
  2D percolation threshold). A **slice or projection of the 3D web** is real data: what surveys see,
  and the projected density is the lensing convergence κ that #2140 A6 needs.
- **Attaches to:** foundation **F-F** (thin-lens ψ → inverse ray shooting, sequence doc §4). The F-F
  shooter splats the lens map β = θ − ∇ψ from a ψ grid; the Zel'dovich map is the same splat with scale
  −D, so this is a third ψ source and a time parameter for one shooter, next to #2131 (ψ = Green
  function of M) and #2140 A6 (ψ from κ). Also: #2131 could be broadened to "gradient maps of a fractal
  potential: lensing and Zel'dovich collapse"; **F-E** #2156 A0 already scopes the 2D FFT (for ψ from a
  density field); percolation via **F-I** #2052 P4; D(r) via `Engine/CosmicWeb/FractalDimension.cs` in
  2D; adhesion is already a parked #2048 follow-up and gets simpler in 2D. Genuinely new: the
  triangle-sheet density splat and the stream-count channel.
- **Smallest slice:** a 2D Zel'dovich post-stage on the F-F shooter: ψ = the current 2D fractal's
  Green function (or a seeded power-law field), forward splat of x = q + D·∇ψ at sub-pixel sampling,
  colour by density and stream count, D as an animatable parameter, `--param` exposed. Independent
  check: total mass is kept exactly, stream counts are odd everywhere, and a 1D-symmetric ψ matches the
  exact 1D solution up to shell crossing.
- **Sources to read first** (all under *Citations awaiting verification* in
  `Docs/Resources-Bibliography.md` until read):
  Arnold, Shandarin & Zel'dovich 1982 (caustics of the Zel'dovich map);
  Hidding, Shandarin & van de Weygaert 2014 (Zel'dovich caustic classification);
  Abel, Hahn & Kaehler 2012 (dark-matter phase-space sheet, exact density by tessellation);
  Gurbatov & Saichev and co-authors (adhesion model / Burgers equation);
  Mecke, Buchert & Wagner 1994 (Minkowski functionals).
  Already credited: [Zel'dovich 1970](../Resources-Bibliography.md#zeldovich-1970),
  [van de Weygaert 2007](../Resources-Bibliography.md#van-de-weygaert-2007).
- **Prior art:** not yet checked. Caustics of the Zel'dovich map and 2D adhesion simulations are
  established cosmology (the sources above); phase-space sheet rendering exists in research codes.
  FF would build on its own Cosmic Web family (#2020), the microlensing shooter (#1948) and the splat
  infrastructure (Billiards, Buddhabrot, Cosmic Web). Check whether any fractal renderer already
  applies a Zel'dovich / adhesion map to an escape-time potential before calling it new.
- **Cost guess:** 1 batch for the smallest slice once F-F exists (2 if it has to build F-F) · high
  (xhigh for the triangle-sheet splat: exact area weighting and caustic singularities).
- **Kill criterion:** drop it if the Green-function ψ gives only smooth rings with no visible caustic
  network at usable D (the escape-time potential may be too smooth outside the set), or if the result
  cannot be told apart from #2131's lens images.

### Overlapping shallow bands (band tails on fast GPUs)
- **Added:** 2026-12-20 · **Last touched:** 2026-12-20 · **Session:** #2302 band-tail spike (no-go on the RTX 5080)
- **Hook:** a shallow TDR band waits for its slowest pixel, so a big high-cap frame on a fast GPU pays one
  pixel's whole run per band: on the RTX 5080 the cap-100k whole set at 3072x2304 runs 39.0 / 44.5 ms
  (D3D11 / Vulkan) in 6 bands against 11.9 / 12.7 ms in one. If a band's tail could run alongside the next
  band's work, each dispatch would stay short for the watchdog (the 5080 preempts compute at dispatch
  boundaries) without paying the tails. Odd finding behind it: the Vulkan band loop already puts no barrier
  between bands (one submission each, #1334), and the Vulkan specification gives submission order no
  execution dependency, yet the 5080 ran the bands one after another. Why is not known.
- **Attaches to:** #2302 (closed spike) as a follow-up; files `Rendering.Vulkan/VulkanComputeKernel.cs`
  (band loop, per-band timestamps) and `Rendering.D3D/MandelbrotGpuKernel.cs`; the 1Cb shared files in the
  sequence doc. D3D11 has no known way to overlap dispatches that write one UAV; Direct3D 12 lets an app skip
  the UAV barrier when the writes may run in any order (the bands write disjoint rows), but FF has no D3D12
  compute path.
- **Smallest slice:** Vulkan only. Find why the bands serialise on the 5080: try without the per-band
  timestamp queries, and all bands in one command buffer with no barrier between them; compare
  `--gpuperiodicityprobe speed` default against `FF_SHALLOW_BANDROWS=4096`. Check the desktop stays
  responsive (`--gpubandprobe shallow` worst case) while bands overlap.
- **Sources to read first:** Vulkan specification, "Synchronization and Cache Control"
  (`Docs/Resources-Bibliography.md#vulkan-spec-synchronization`, read 2026-12-20, parts only); Microsoft
  Learn, *Using Resource Barriers to Synchronize Resource States in Direct3D 12* and the DXGI compute
  preemption granularity page (both under `#windows-tdr`, read 2026-12-20). Still to find: whether
  dispatch-boundary preemption still applies while dispatches overlap.
- **Prior art:** not yet checked (how other GPU renderers split long frames under the TDR watchdog).
- **Cost guess:** 1 batch (spike) · xhigh (GPU timing, TDR safety).
- **Kill criterion:** drop it if the 5080 still runs the bands one after another with no timestamps and one
  command buffer, or if overlapping bands stall the desktop longer than one 100 ms band.

### Resumable shallow bands (iteration budget per pass)
- **Added:** 2026-12-20 · **Last touched:** 2026-12-20 · **Session:** #2302 band-tail spike (no-go on the RTX 5080)
- **Hook:** instead of bands of rows that each run their pixels to the cap, every pass runs each unfinished
  pixel for at most K iterations, saves its state (z, iteration count, periodicity and colour state) and
  the next pass resumes it. Each dispatch then has a bounded time whatever the cap, and a pass's tail is at
  most K iterations, not one pixel's whole run. The cost is the state traffic and the passes over pixels
  that are already done (a wavefront schedule could compact them away).
- **Attaches to:** #2302 (closed spike) as a follow-up; FF's own prior art is the resumable ODE kernel
  (#2049 part 2, `Rendering.D3D/OdeKernelSource.cs`: each dispatch integrates an item for at most a step
  budget, bit-identical when resumed) and the persistent-thread wavefront schedule (`GpuWavefront`, #1340 / #1386).
- **Smallest slice:** the base shallow kernel on D3D11, one state buffer and a per-pass iteration budget;
  bytes must equal the one-band frame, then time the 5080's three cap-100k rows against one band.
- **Sources to read first:** Aila & Laine 2009, persistent threads (`Docs/Resources-Bibliography.md`, entry
  "Persistent threads"; which work it was introduced in is still under *Citations awaiting verification*).
- **Prior art:** not yet checked outside FF.
- **Cost guess:** 2 batches · xhigh (kernel state, bit-identical output across variants).
- **Kill criterion:** drop it if the cap-100k rows on the 5080 do not come within ~10 % of one band, or if
  the periodicity, colour and orbit-trap variants cannot keep identical bytes when resumed.

### Image grade on the remaining render paths (scene video, server, escape-angle compare)
- **Added:** 2026-12-20 · **Last touched:** 2026-12-20 · **Session:** batch 1D (#2290 export grade parity)
- **Hook:** #2290 made posters, wallpapers and batch images take the live grade (Brightness, Contrast,
  Gamma, Adaptive). Three other paths build a `PosterRequest` with none of those fields, so their output
  never carries a grade: `Engine/Export/SceneVideoRenderer.cs` (scene shots), `ServerHost/HostFractalRenderEngine.cs`
  (the headless server's renders; its request has no grade fields either) and
  `Engine/Imaging/EscapeAngleComparePoster.cs` (the compare panels). Whether each should carry one is open:
  scene shots and server requests have no grade field today, so this is a feature per path, not a dropped value.
- **Attaches to:** #2290 (closed with batch 1D) as a follow-up; foundation: the shared grade in
  `PosterRenderer` (`GammaLut`, the Adaptive path through `ISupportsHistogramEq`) and `BatchRenderer.ApplyBrightnessContrast`.
- **Smallest slice:** the escape-angle compare poster takes the live view's grade the way
  `FractalRenderHost.CreatePosterRequest` does, with an S2290-style test (live frame vs panel, tolerance 2 levels).
- **Sources to read first:** none (FF-internal plumbing).
- **Prior art:** FF's own #2290 (`CreatePosterRequest`, `--gamma`); nothing outside FF to check.
- **Cost guess:** 1 batch · high (three paths; scene and server need a grade field, batch flags and Command builder parity).
- **Kill criterion:** drop a path if no user workflow expects its output to match the live grade (e.g. the
  server's clients grade on their side).

## Promoted

| Card | Promoted on | Issues |
|---|---|---|
| - | - | - |

## Archived

_None._
