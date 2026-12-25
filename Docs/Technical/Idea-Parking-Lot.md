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

### Core entropy, then slow mating of Julia sets
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** physics + fractals deep research
- **Hook:** core entropy says how chaotic a quadratic polynomial is on its Hubbard tree, by exact arithmetic on the
  external angle. Slow mating glues two Julia sets into the Julia set of one rational map, as a movie. New
  channels: the outside of the Mandelbrot set coloured by entropy per external angle; a mating coloured by parent.
- **Attaches to:** external angles, kneading sequences and internal addresses (`ExternalAngle.cs`, `AddressAngles.cs`).
- **Smallest slice:** an entropy readout beside the external angle, plus the graph over all angles. Checks (reproduced
  outside FF): growth rate 1.39533699 at angle 1/5 and 1.69562077 at 1/4. Mating second: rabbit with
  basilica must give a = (3 +/- i sqrt 3)/2.
- **Sources to read first:** Lindsey, Tiozzo & Wu (Thurston's algorithm); Jung 2017 (slow mating).
- **Prior art:** Jung's Mandel ships matings and the paper has a console program; Buff and Cheritat's mating movies are the
  reference (credited in Jung's paper).
- **Cost guess:** 1 batch for entropy, 2-3 for matings · high, xhigh for the pullback.
- **Kill criterion:** matrices grow with the square of the period; cap the period if sparse iteration is not enough.
  Refuse obstructed matings.

### Escape rates and chaotic saddles for open systems
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** physics + fractals deep research
- **Hook:** the number of orbits still inside an open system falls as exp(-kappa n). FF already computes exit times, so a
  fitted rate with its window and residuals is one step away. The same launches draw the hidden saddle and its stable and
  unstable sets (blue, amber, white).
- **Attaches to:** follow-up to the observables library (#2234) and validation (#2238) under #2233; billiards,
  Henon-Heiles, black holes.
- **Smallest slice:** survival curve, kappa and fit window in the run report, for the three-disk billiard. Checks: leaky baker
  map ln(3/2); three unit disks spaced 6 apart, 0.41033840776934 (1 %, large sample).
- **Sources to read first:** Altmann, Portela & Tel 2013; ChaosBook table 23.2; Baroni et al. 2023 (sprinkler method).
- **Prior art:** textbook methods, implemented in many research codes.
- **Cost guess:** 1-2 batches · high.
- **Kill criterion:** sample size and fit window dominate the answer. Mixed systems with sticky islands have no single
  rate: show the curve and refuse the number.

### Wind and vortices around Julia sets (exact ideal flow)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** physics + fractals deep research
- **Hook:** for a connected Julia set or the Mandelbrot set, the stream function of ideal flow is 2 sinh(G) sin(theta - alpha)
  from the potential G and the external angle theta. A lone vortex follows level sets of 2 sinh(G)/|G'|, which is FF's
  distance bound. New channels: streamlines as contours, pressure, surface charge.
- **Attaches to:** field lines, distance estimate, external rays; near spike #2131 (same potential). Needs a
  continuous external angle.
- **Smallest slice:** stream-function contours with a wind-angle control on connected quadratic Julia sets. Checks: c = -2 edge-on
  gives perfectly uniform flow; c = 0 gives top speed 2.
- **Sources to read first:** Mohammad & Trounev 2025 (viscous flow around these sets, the nearest prior art).
- **Prior art:** conformal-map flow is textbook. A short search found no version built from exact external angles. Describe it as
  an application.
- **Cost guess:** 1-2 batches · high.
- **Kill criterion:** noisy external angles near the set. Disconnected Julia sets have no single map: refuse them.

### Hausdorff dimension from an operator, not box counting
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** physics + fractals deep research
- **Hook:** split the set into pieces, record how strongly the map stretches each, and find the exponent where the matrix has
  leading eigenvalue 1. That exponent is the dimension. The matching density is an even coating of the limit set.
- **Attaches to:** validation (#2238); supplies the measured dimension spike #2191 needs; Indra's Pearls and Julia.
- **Smallest slice:** Schottky groups with disjoint circles. Checks: Apollonian gasket 1.30568672804987; basilica 1.26835;
  rabbit 1.3934.
- **Sources to read first:** McMullen 1998; Vytnova & Wormell (gasket digits).
- **Prior art:** McMullen's own programs and later rigorous computations.
- **Cost guess:** 2 batches · xhigh.
- **Kill criterion:** slow convergence near parabolic points, or partitions too awkward for general Julia sets.

### Hofstadter butterfly with whole-number gap labels
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** physics + fractals deep research
- **Hook:** the energies of electrons on a lattice in a magnetic field form a fractal, and each gap carries a Chern number. New
  channel: a signed integer per gap, blue to amber with printed labels.
- **Attaches to:** new type (own spectrum calculator).
- **Smallest slice:** square lattice, one fraction p/q per pixel column, band-or-gap test and label. Checks: q bands per
  column; labels satisfy r = sigma p + s q.
- **Sources to read first:** Hofstadter 1976; Agazzi, Eckmann & Graf 2014; Thouless 1983 (bandwidth).
- **Prior art:** HofstadterTools (Andrews 2024) draws labelled butterflies; the spectrum was measured directly in 2025
  (Nuckolls et al.).
- **Cost guess:** 2 batches · high.
- **Kill criterion:** cost grows with q, so it stays a shallow-zoom type; drop it if that is too shallow to be worth a type.

### Proven pixels (outside / inside / undecided)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** physics + fractals deep research
- **Hook:** interval arithmetic follows a whole pixel instead of one point, so a pixel is proved outside, proved inside, or
  honestly undecided. Colours: blue, amber, hatched grey.
- **Attaches to:** trust overlay (#2265, shipped); validation (#2238).
- **Smallest slice:** one filled Julia set on a quadtree, CPU, shallow zoom. Check: no proved pixel contradicts a run ten times
  deeper.
- **Sources to read first:** de Figueiredo, Nehab, Stolfi & de Oliveira 2016; Heiland-Allen, *Trustworthy Mandelbrot*.
- **Prior art:** both of the above, and Irving's formally verified Lean renders. FF would not be first.
- **Cost guess:** 2 batches · xhigh.
- **Kill criterion:** a large undecided share at 1080p; then keep it as a test tool. Deep zoom is out of scope.

### Additions to write into issues that are already filed
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** physics + fractals deep research
- **Hook:** findings that sharpen filed work, kept here until each issue starts. No new issues.
- **Attaches to / smallest slice:**
  - **#2236 (export, manifest):** "re-run exactly" cannot hold across systems. State a level instead (bitwise on a strict CPU path;
    bitwise on one machine and build; statistical; descriptive). Store the full centre: the run report keeps plain doubles.
    Embed the manifest in the EXR; add `.npy`.
  - **#2238 (validation):** no workflow runs the numeric tests today, so it needs one. No printed value was found for "a known
    basin entropy"; use solvable cases and code comparison. Add a must-fail case (fp32 Bernoulli map).
  - **#2239 (parameter planes):** rotation number by weighted Birkhoff average (refuse fp32), Arnold tongues, and automatic attractor
    finding that writes the attractor list. Check: the golden circle breaks between k = 0.9706 and 0.9731.
  - **#2264 follow-up:** the merging test for Wada boundaries, as image processing on a fate picture.
  - **#2050 (Kerr):** fit the photon-ring exponent (pi without spin). The shipped single extremal hole should give pi/sqrt 2, so it
    can be tried first. Kerr rings are self-similar, not chaotic.
  - **#2135 (cosmic web):** D2(r) of a real DESI sample. FF's D(r) assumes a periodic box and is a different quantity.
- **Sources to read first:** Sander & Meiss 2020; Datseris & Wagemakers 2022; Wagemakers, Daza & Sanjuan 2020; Johnson et al. 2020;
  Kostaros, Papadopoulos & Pappas 2024; Howlett et al. 2026; Suryadevara, Casiulis & Martiniani (basins that were solver
  artefacts).
- **Prior art:** Attractors.jl already finds attractors automatically.
- **Cost guess:** part of each issue's own estimate.
- **Kill criterion:** drop a line if its issue is closed without it.

## Promoted

| Card | Promoted on | Issues |
|---|---|---|
| Potts magnet lab (Magnet 1 with physical axes, free energy and quantum time) | 2026-12-25 | Spike #2378 (Phase 4) |

### Potts magnet lab (Magnet 1 with physical axes, free energy and quantum time)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** physics + fractals deep research
- **Hook:** Magnet 1 is exactly the renormalisation map of the q-state Potts magnet on the diamond hierarchical
  lattice (c = q, z = the temperature variable; checked by direct spin sums). A temperature plane at fixed q, a
  free-energy channel (a weighted sum along the orbit) and the unit-circle path of a quantum quench give a shipped
  fractal a physical reading. New channels: phase of matter as hue (blue / amber / grey), free energy as lightness,
  a rate curve under a time slider.
- **Attaches to:** Magnet 1 / 2 and their convergence colouring (#852, closed). New primitive: sum of a^j g(z_j) along the
  orbit, which later colour work can reuse. First question: do the existing orbit feeders already allow it?
- **Smallest slice:** a time-boxed spike: temperature plane at q = 3, free-energy channel, quench overlay.
  Checks: basin changes on the real q axis at 0, 32/27, 1.6388969 and 3, with infinitely many more falling to 32/27
  (reproduced outside FF); at q = 3 the critical point is x = 4 with slope 16/9 (reproduced outside FF).
- **Sources to read first:** Derrida, De Seze & Itzykson 1983; Peitgen & Richter 1985; Chang, Roeder & Shrock 2020;
  Bhattacharjee 2024; Kaur & Bhattacharjee 2026.
- **Prior art:** the map, its zeros and the quench picture are published. A short web search found no interactive version
  with temperature, q and free-energy axes; forums were not searched. Do not call it new.
- **Cost guess:** spike 1 batch · high.
- **Kill criterion:** the free-energy image cannot be told from smooth colouring, or the quench transitions are too
  small to see (then keep the plane and drop the curve).

## Archived

_None._
