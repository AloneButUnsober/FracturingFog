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
- **Added:** 2026-12-19 · **Last touched:** 2026-12-27 · **Session:** generalising the cosmic web to a 2D plane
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
- **After spike #2131 (2026-12-27):** the first doubt is settled: the Green function gives rich caustic networks at k = 0.1 to 3
  ([report](Mandelbrot-Lens-Spike.md)). For a harmonic ψ the critical curves are the same for +k and −k (det = 1 − k²|Φ″|²), only their
  images differ. The shooter comes with #2410; this card is then one more ray map with −k and a time slider.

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
- **Added:** 2026-12-25 · **Last touched:** 2026-12-27 · **Session:** physics + fractals deep research
- **Hook:** split the set into pieces, record how strongly the map stretches each, and find the exponent where the matrix has
  leading eigenvalue 1. That exponent is the dimension. The matching density is an even coating of the limit set.
- **Attaches to:** validation (#2238); supplies the measured dimension spike #2191 needs; Indra's Pearls and Julia.
- **Progress (2026-12-27, spike #2191):** the smallest slice exists as a prototype for reflections in disjoint circles
  (`DimensionOperator` in `Probes/EowBranes.cs`, [report](EOW-Branes-Spike.md) §3): McMullen's 119 table values to 8 digits, 5 ms per arrangement.
  Touching circles (the gasket itself) and Julia sets are still open.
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

### A picture in every bulb (keep the multiplier's angle)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** the cycle multiplier maps each bulb of the Mandelbrot set onto a disc without distortion, so any disc picture fits:
  circle packing, hyperbolic tiling, user image.
- **Attaches to:** interior themes. `MandelbrotCalculator` computes the complex multiplier and stores only its size.
- **Smallest slice:** pass the angle to `MapInterior`, one gasket or {P,Q} tiling theme. Check: lambda = 1 - sqrt(1 - 4c) for period 1
  and 4(c + 1) for period 2.
- **Sources to read first:** Heiland-Allen 2013; Westy31.
- **Prior art:** **known technique**, both sources above. FF would add other guests.
- **Cost guess:** 1 batch · high.
- **Kill criterion:** flicker at bulb edges in zooms that fading by distance cannot hide.

### Orbit reducer (user code with state, step and finish)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** ColorGen reads FF's fixed orbit averages but cannot define one. A small reducer language would open stained glass from the
  whole symbol history, brush strokes steered by the orbit's covariance, signed (Levy) area, self-crossings and more.
- **Attaches to:** ColorGen orbit path (#591, #603, shipped). #2378 needs a weighted orbit sum, the simplest reducer.
- **Smallest slice:** built-in stained-glass theme first (panes = symbol string, lead width from the derivative). Then
  `state / step / finish` on the CPU. Check: re-write stripe average as a reducer and get identical pixels.
- **Sources to read first:** Ultra Fractal formula files (dmj.ucl, jh.ucl).
- **Prior art:** Ultra Fractal has had init / loop / final colouring code for years. Binary decomposition is the last symbol only.
- **Cost guess:** 1 batch for the theme, 4 or more for the language · high, then xhigh.
- **Kill criterion:** skipped iterations in deep zoom never reach user code; drop the language if it only works shallow or needs an
  interpreter in the inner loop.

### Pull-back stage (whole fractals in hyperbolic and wallpaper tiles)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** replace the pixel by a symmetric function of it, then iterate as usual. The modular function j gives a disc full of
  Mandelbrot sets; an elliptic function gives a seamless hexagonal wallpaper.
- **Attaches to:** Domain Warp (`EscapeTimeCalculator`), generalised beyond one displacement.
- **Smallest slice:** one modular and one elliptic map before the Mandelbrot step, shallow zoom. Check: j(2i) = 287496.
- **Sources to read first:** Ye, Zou & Lu 2004; Farris, *Creating Symmetry*.
- **Prior art:** fractal tilings with modular symmetry exist. Whether anyone pulled back an escape-time fractal is not known.
- **Cost guess:** 2 batches · high.
- **Kill criterion:** aliasing at the disc rim that a pixel-footprint fade cannot fix.

### Guest fractal sampler, then two layers and a mask
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** "give me fractal B at this point, for this pixel size". Serves pictures in bulbs, live Mandelbrot traps, a Julia sky behind
  a black hole, seamless image wraps and a Julia set in every circle. A small layer stack is only worth having after it.
- **Attaches to:** new shared interface; `BlackHoleSkies.Sample` is the cheapest first user; `DualOrbitEscapeCalculator.BlendLayers` holds the
  blending code.
- **Smallest slice:** a Julia sky as one more black-hole sky. Check: shadow radius 3 sqrt(3) M; with no mass the plain sky comes back.
- **Sources to read first:** Quilez, procedural orbit traps; W3C *Compositing and Blending Level 1*; Ultra Fractal manual, masks.
- **Prior art:** Mandelbrot-in-Julia traps are Quilez's idea; masks between any two fractals are standard in Ultra Fractal.
- **Cost guess:** 1 batch for the sky, 2 to 3 for the layers · high.
- **Kill criterion:** two layers and a mask give nothing the user prefers to a ColorGen theme on ten regions.

### Buddhabrot of two formulas, coloured by which one made the hit
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** alternate Mandelbrot and Burning Ship steps and keep one histogram per formula, blue and gold.
- **Attaches to:** plan beside #2413 (from spike #2132; also needs richer histograms); after #2376 (Metropolis bias).
- **Smallest slice:** that one fixed pair. Check: with two equal maps the histograms add up to the ordinary Buddhabrot exactly.
- **Sources to read first:** Danca, Romera & Pastor 2009; Danca, Bourke & Romera.
- **Prior art:** alternated Julia sets are published; flames colour by transform. No hybrid Buddhabrot found in one search.
- **Cost guess:** 2 batches · high.
- **Kill criterion:** most of a dozen formula pairs give fog.

### Light and paint: waveplates, thin film, pigment, 16-bit export
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** use the orbit as optics. Each orbit point as a crystal sheet between polarisers gives glowing bands with no bailout; distance
  as film thickness gives real interference colour in 2D and 3D; orbit steps as paint glazes darken instead of going pastel.
- **Attaches to:** `WhiteLight.cs` (spectral core with a BlueAmber mapping); ColorGen; PBR themes. "Oilslick" is a gradient today.
- **Smallest slice:** thin-film and crossed-polars functions in ColorGen (two tables). Then waveplates as their own spike. Checks: zero
  film thickness gives the bare surface; parallel plus crossed light = 1.
- **Sources to read first:** Belcour & Barla 2017; Sørensen 2013; Curtis et al. 1997; Sochorová & Jamriška 2021 (Mixbox: its licence is
  non-commercial, so no code or table from it); PNG third edition.
- **Prior art:** all known in graphics and mineralogy. No fractal use found in three short searches.
- **Cost guess:** 1 batch for the tables, 2 for waveplates, 2 for 16-bit export (the colour buffer is 8-bit) · high.
- **Kill criterion:** waveplates turned hazy above about a dozen sheets; drop them if deep views stay grey. Natural colours swing pink
  against green, so BlueAmber has to be the default.

### Fractal ropes, quasi-spheres, smoke and mountains (3D)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** four strong 3D looks. A Julia set lifted to linked rings in the 3-sphere; 3D limit sets shaped like fractal spheres;
  attractors as lit smoke; the Mandelbrot set as a mountain range carved by rivers.
- **Attaches to:** 3D march (ropes); Kleinian generator, epic #850 (quasi-spheres); `Engine/CosmicWeb/VolumeRaymarch.cs` (smoke);
  `ReliefHeightSource` (mountains).
- **Smallest slice:** the eroded height source, whole sets only. For the rope: one distance estimator, checked against an exact torus.
- **Sources to read first:** Cordonnier et al. 2016; Braun & Willett 2013; Nakamura & Ahara 2018.
- **Prior art:** erosion and quasi-spheres are published; related 4D Julia shaders ship with Fragmentarium. The rope was not found in
  two short searches.
- **Cost guess:** 1 to 2 batches each · high.
- **Kill criterion:** each stands alone; drop any that cannot run at interactive speed on the slower test machine.

### Pictures from algebra (roots, circles, Gaussian periods)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** three new families that look like nothing in FF. Roots of all +1/-1 polynomials drawn by a branching escape-time test, zoomable;
  Schmidt arrangements (stained-glass circles from number fields); Gaussian periods as labelled point plots.
- **Attaches to:** new calculators; Schmidt circles beside Apollonian.
- **Smallest slice:** Schmidt arrangements for two fields. Check: circle counts equal class numbers (66 of 66 in the prototype).
- **Sources to read first:** Stange; Baez; Calegari, Koch & Walker; Duke, Garcia & Lutz; Egan's applet.
- **Prior art:** all three pictures are known; zoomable root explorers exist.
- **Cost guess:** 2 batches each · high.
- **Kill criterion:** random Gaussian-period parameters are mostly dull; without a curated set, drop that part.

### Preset pack for User Equation (no code)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** tetration, Droste-twisted Julia sets, McMullen maps, the Blaschke family, Newton for the Lambert W function, elliptic iteration,
  Collatz and alternated Julia sets can all be typed in today.
- **Attaches to:** User Equation built-in presets.
- **Smallest slice:** six presets with help text. Seven were checked with FF's own parser and interpreter, none in the app; several need
  a large escape radius.
- **Sources to read first:** Leys 2008; de Smit & Lenstra 2003; Devaney 2007; Canela, Fagella & Garijo; Rueckert & Schleicher; Hawkins &
  McClure; Danca et al.
- **Prior art:** every family is published. The Collatz form still has no primary source.
- **Cost guess:** half a batch · medium.
- **Kill criterion:** drop any preset that looks plain with FF's own themes.

### Mutation sheet with a colour-aware filter
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** a contact sheet of children of the current picture (formula, view and theme together), with a shelf that keeps varied results.
  `InterestScorer` sees only the iteration field for escape-time types, so it cannot tell when a theme hides the picture.
- **Attaches to:** Explore / "Surprise me" (#1190, shipped).
- **Smallest slice:** score the coloured probe as well, and reject dead pictures. Then the sheet.
- **Sources to read first:** Sims 1991; Mouret & Clune 2015; McCormack & Cruz Gambardella 2022.
- **Prior art:** old idea (Sims). In the prototype about 46% of random pictures were dead; the filter caught them but could not pick
  winners.
- **Cost guess:** 1 batch for the filter, 2 for the sheet · high.
- **Kill criterion:** a blind A/B by the user shows no gain. Never label a score "beautiful".

### Flash and stripe checker for video (safety)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** FF exports colour cycling, audio-reactive motion and video, and has no photosensitivity check. Measure exported frames and warn.
- **Attaches to:** video export; a gate before any feedback, streaming-palette or beat-driven brightness idea.
- **Smallest slice:** a pass over exported frames that counts flashes and strong stripes, with a plain-language warning. Checks: a
  4-flashes-per-second test clip must fail and a 2-per-second clip must pass.
- **Sources to read first:** WCAG 2.2, success criterion 2.3.1; ITU-R BT.1702-3 (2023).
- **Prior art:** commercial broadcast testers exist. FF's check would be a screening aid and must never be called certification.
- **Cost guess:** 1 to 2 batches · high.
- **Kill criterion:** none for the need; the red-flash test has to be copied from the normative text, not from a summary.

### Art and colour additions to filed issues
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** findings that sharpen filed work or cards. No new issues.
- **Attaches to / smallest slice:**
  - **#2131 and the 2D gradient-map card:** with a Green function as the potential they are the same formula (det J = 1 - D^2 |g''|^2). Build
    once.
  - **#2241 / #2244 (field engine, presets):** feed and kill rates steered by a fractal field give a labyrinth inside a Julia set and spots
    around it.
  - **#2128 / #2129 (random iteration, escape probability):** use random orders of two formulas as an example.
  - **Two Channels themes (#2266, shipped):** lightness from the potential family, hue or texture from the angle family. Iterations x
    distance share 49 of 100 parts of information; iterations x stripe share 7. Offer stripe and escape angle as partners.
- **Sources to read first:** Sims, *Reaction-Diffusion Tutorial*; Radulescu & Pignatelli 2015.
- **Prior art:** steering the rates is Sims's; survival over formula orders is Radulescu & Pignatelli's.
- **Cost guess:** part of each issue's own estimate.
- **Kill criterion:** drop a line if its issue is closed without it.

### Fragmentarium import, second pass (more scripts, colours, graphics card)
- **Added:** 2026-12-26 · **Last touched:** 2026-12-26 · **Session:** after batch 3K, at the user's request
- **Hook:** the first version (#2230, #2231) takes a script's controls, presets, camera, light and distance function, and refuses
  what it cannot express with the line and the reason. Come back to it with real scripts and widen it where the refusals are.
- **Attaches to:** follow-up to #2230 and #2231 (batch 3K). The state language of the *Orbit reducer* card would lift the two
  largest refusals. The graphics card part belongs to the non-escaping estimator (`Docs/Technical/NonEscaping-DE-DevPlan.md`).
- **Smallest slice:** measure before building. Run the importer over a folder of real scripts the user has (kept out of the
  repository) and count the results: translated, approximate, refused, and for which reason. That order decides the rest.
- **Candidates, in no order yet:**
  - **More state per pass:** a second point (dual-number derivatives, the point of the pass before) or a second number, and a step
    that may read the number beside the point. This is what quaternion scripts with a running derivative need.
  - **Two loops one after the other, and shapes without a loop.**
  - **Colours:** what the code writes to `orbitTrap`, with `BaseColor`, `OrbitStrength`, `X`, `Y`, `Z`, `R` and `CycleColors`, as a
    theme and a colour driver. Today these are listed as not imported.
  - **The graphics card:** NonEscaping runs on the CPU only, and every translated script uses it. A kernel for the three texts
    (step, dr body, distance body) would speed up all of them.
  - **Loops left in the middle of a pass:** exact instead of approximate (boxes agree at about 90 % of the test points).
  - **Included files:** read a file the user points at. Today a function from an included file must be copied into the script.
  - **Arrays, `do`, `switch`, `Glow` and the floor.**
  - **FragM's additions** to the format, as far as real scripts use them.
- **Sources to read first:** already credited: [Fragmentarium's script format](../Resources-Bibliography.md#fragmentarium-frag-format)
  (with FragM) and the [GLSL specification](../Resources-Bibliography.md#glsl-spec-4-60). Credit the author of any script whose
  formula ends up in a preset or in a test. Check its licence before anything is bundled.
- **Prior art:** Fragmentarium and FragM run these scripts directly. FF's translation is a convenience, not a new method. Whether
  another program translates such scripts into its own formula language has not been checked.
- **Cost guess:** the count, less than 1 batch · medium. After that 1 batch per candidate · high; more state per pass and the
  graphics card · xhigh.
- **Kill criterion:** most of the real scripts already import, or the refused ones are spread over so many reasons that no single
  candidate helps more than a few.

### User Equation: fill the Roots list from the roots Newton found
- **Added:** 2026-12-26 · **Last touched:** 2026-12-26 · **Session:** after batch 3L (#2284), at the user's request
- **Hook:** change a constant in Newton Φ, clear Roots, and FF finds the new roots from the view, but the list stays empty, so
  the colours can change as you pan. Optionally write the found roots into the Roots field, so they keep their colours and are
  saved with the region.
- **Attaches to:** follow-up to #1989 (Newton Φ and Roots) and #2284 (the status bar's root count and its warning when the list
  belongs to another potential). No open issue covers it.
- **Smallest slice:** a **Use found roots** button beside Roots, enabled when the list is empty and the last frame found some
  (`UserEquationCalculator.LastRealNewtonRoots`). It writes "x, y; x, y; ..." at full precision, in the order found, so the
  picture does not change when it is pressed.
- **Then, optional:** a switch, off by default, that does this by itself after Roots is cleared or Newton Φ is edited. It must
  never overwrite a list the user typed, and it must wait for a finished frame, not a drag preview.
- **To settle:**
  - The search uses 48 x 27 starts over the view, so it misses roots with small basins and depends on the view. Say how many were
    found, and consider a finer search for the button.
  - Order: x then y as today, or matched to the old list so that a root which only moved keeps its colour. That would also let
    an animation of a constant keep steady colours.
  - Batch: the list already travels as `--param UserEquationNewtonRoots=...`; a switch would need the same treatment.
- **Sources to read first:** none for the button. Finding *all* roots reliably (deflation, interval methods) is a studied problem:
  read and credit a source before building that part.
- **Prior art:** not checked.
- **Cost guess:** under one batch for the button and the switch · medium. A more reliable search or matched colours: high.
- **Kill criterion:** none for the button. Drop the switch if it can fill in a list that lacks roots without saying so.

### Julia morph video: a delay at each layer
- **Added:** 2026-12-27 · **Last touched:** 2026-12-27 · **Session:** after batch 3P (#1438), at the user's request
- **Hook:** the Julia morph motion slows down at every saved layer but never stops there, and every layer gets the same treatment.
  Let the user set a delay in seconds for each step of the path, so the video waits on the layers worth looking at.
- **Attaches to:** follow-up to #1438. No open issue covers it.
- **Smallest slice:** a hold time per step (`MorphPathStep`, left out of the file when 0), a seconds box on each line of the Julia
  morph list in Discover, and `MorphFlight` resting there. It is saved with the region, so the Video Zoom form, the slideshow and
  `--video-motion juliamorph` all use it. A path without delays must play exactly as it does today.
- **Then, optional:** one "delay at every layer" value in the Video Zoom and Slideshow forms, with a batch flag, for a path whose
  steps have no delay of their own.
- **To settle:**
  - Does the delay add to the video's length, or come out of it? Adding keeps the zoom speed and gives a true delay in seconds,
    but the forms, slideshow timing and batch frame count must then show and use the longer time. If it comes out of the length,
    delays longer than the video need a rule.
  - The live loop and batch both ease the whole flight (`VideoMotionPlan.SmoothStep`) before asking `MorphFlight` for the view.
    A delay put inside the flight would be stretched near the ends and shortened in the middle, so that easing must change.
  - Which stops can have one: the start view, the last layer and the closing view as well as the layers between?
  - The view stands still during a delay. Reuse the finished frame unless the theme is fading or something is animating, and
    consider letting the picture sharpen (anti-aliasing samples) while it waits.
  - Playing in reverse, layers left out for depth, and importing the path as camera keys should keep each delay with its layer.
  - Editing a saved region's delays: opening it lists the path in Discover, but saving again must update the same region.
- **Sources to read first:** none needed.
- **Prior art:** not checked. A pause at a key point is ordinary in animation tools, so nothing here is new.
- **Cost guess:** under one batch · medium.
- **Kill criterion:** none for the smallest slice. Drop the form-wide value if the per-step delays turn out to be enough.

### Theme gallery: turn off the automatic colour change, and know about deep zoom
- **Added:** 2026-12-29 · **Last touched:** 2026-12-29 · **Session:** smoke test of batch 4U-C, at the user's request
- **Hook:** the Color Theme gallery changes the picture's colours on its own: under the pointer, and with the arrow keys while it is
  pinned. At deep zoom that gets in the way. A checkbox turns it off, so that only a click or `Enter` sets a theme.
- **Why it hurts at deep zoom:** `FractalRenderHost.ApplyColorMap` recolours a Mandelbrot frame from its buffers, which is quick, but
  when the edits stop it starts a full render for the final quality (`ColorSettleTick`). Themes that need orbit or interior data or a
  pass over the whole frame, and most other fractal types, start a full render at once. Going back to the old theme does the same
  again. So each card the pointer rests on can restart a render that takes minutes.
- **Attaches to:** follow-up to #2479 (pinned pickers) and #2058 (the gallery). #2482 (arrow keys) touches the same view. No open issue
  covers it.
- **Smallest slice:** a checkbox in the gallery, "Show colours at once", on at first and remembered. Off: pointer and arrow keys only
  move the highlight. The footer and the hint text say what applies.
- **Then, optional, deep zoom aware:** a third choice, "Auto", that shows at once while it is cheap and waits for a click when the last
  full render of this view took longer than some time. The measured time is a better sign than the zoom depth, since shallow views of
  some types are slow and deep ones can be quick.
- **Then, optional:** while previewing, only recolour from the buffers and leave out the full render until a theme is set. That keeps
  the preview at any depth, for the themes that can do it.
- **To settle:**
  - One switch for the gallery, or also for the pinned Type picker and Quick Switch, which show types and regions at once?
  - What a card shows when its theme cannot be previewed cheaply: nothing, or a mark on the card?
  - Does `Esc` start a full render when only recolouring was done? The finished frame could be kept and put back.
- **Sources to read first:** none needed.
- **Prior art:** not checked. A switch for live preview is ordinary, so nothing here is new.
- **Cost guess:** checkbox alone well under one batch · medium. Auto and recolour-only previews · high (render host).
- **Kill criterion:** none for the checkbox. Drop Auto if recolour-only previews make it unnecessary.

### Landing-point finder: deep basin views that are not stripes
- **Added:** 2026-12-27 · **Last touched:** 2026-12-27 · **Session:** after spike #2133, the user's idea (a root finder for the
  places of interest)
- **Hook:** a deep view into the basins of a flow stays two-dimensional only where the flow stretches equally in two directions. The
  launch itself need not be symmetric: it is enough that it *lands on* a repeating orbit with two equal stretches. That is two
  equations for the two launch axes, so the places are isolated points and Newton's method finds them. It is the Misiurewicz
  finder for differential equations.
- **Tried (2026-12-27, throwaway code):** the tetrahedral potential V = (x² + y² + z²)/2 + xyz at E = 0.9, target: the
  straight orbit along an axis (it stretches 2.70 times per turn in both directions).
  - A coarse search from 14,400 starts found 335 landing points in 3 s (12 threads). Mirror-image launches came out as matching pairs.
  - Six Newton steps took each of the first 12 to about 48 digits, 1.5 s for all.
  - Their two stretches keep a ratio of 0.03 to 0.45 at 1e-30. A random boundary point has less than 1e-16.
  - One picture at 1e-30, launch (−0.63007728…, 0.19747255…): islands, no stripes, very grainy. Not compared with a
    high-precision truth.
- **How:** let U be the two growing directions (left eigenvectors) of the target orbit's one-turn matrix. Ask that U times the state
  at the n-th return is 0. The derivative is the matrix the deep zoom already carries (`DeepReference` in `Probes/OdeDeepZoom.cs`).
  Each solved n gives the start for a later one, and every turn adds digits.
- **Attaches to:** slice 5 of the [#2133 report](ODE-Deep-Zoom-Spike.md) (not filed). Needs slice 2 (Taylor series for system
  texts) before it can ship: Hénon–Heiles (#2408) and every other flow with two degrees of freedom and a conserved energy stretch
  in one direction only, and stay stripes.
- **Smallest slice:** a time-boxed spike on *complex pairs*. In spatial systems the two stretches of a repeating orbit can also be
  equal because they are a complex pair ("complex instability"), with no symmetry needed. Each turn then rotates as well as
  stretches, so the deep view should be a spiral, as at a Misiurewicz point. Not tested. Find one such orbit, land on it, and
  render it at 1e-30 against the quad-double truth.
- **Then:** a first stage that finds the repeating orbits by itself (also Newton); a list ranked by stretch ratio and by the size of
  the clean islands, since the boundary there nearly fills the plane; a "find a deep view" command beside the existing finders, with a
  batch route.
- **Sources to read first:** Heggie 1985 and Ollé, Pacha & Villanueva 2005 (complex instability; both under *Citations awaiting
  verification*). Already credited: [Hénon & Heiles 1964](../Resources-Bibliography.md#henon-heiles-1964), the sources of the
  [#2133 spike](../Resources-Bibliography.md#ode-deep-zoom), Tan Lei 1990 (self-similarity at Misiurewicz points) and Claude
  Heiland-Allen (Newton's method for them).
- **Prior art:** not checked. Newton's method for repeating orbits, and for orbits that run into them, is textbook dynamics. Whether
  anyone has used it to pick deep basin views is open. Do not call it new.
- **Cost guess:** spike 1 batch · xhigh. The finder itself 1 to 2 batches, after slice 2.
- **Kill criterion:** no orbit with a complex pair turns up in a system worth drawing, or the 1e-30 views are too grainy to like at
  normal screen size.

### Point clouds, second part: Gaussian splats and orbit clouds
- **Added:** 2026-12-27 · **Last touched:** 2026-12-27 · **Session:** spike #66
- **Hook:** the surface points of slice 1 can also be written as Gaussian splats, so a fractal opens in splat viewers and on web
  pages without training. And attractors, limit sets and the Cosmic Web, which have no surface, can write their own points.
- **Attaches to:** #2425 (Export point cloud), same writer and dialog. Prototype: `PointCloud.WriteSplats` in `Probes/PointCloud.cs`.
- **Smallest slice:** open one probe file (`--pointcloudprobe picture`) in a real splat viewer. If it shows the right shape and
  colours, add the format to the export dialog and the batch flag.
- **Known so far:** best width 0.6 of the point spacing; 68 bytes a splat; 1 dB better than opaque discs on fractals, 11 dB on a sphere.
  Light is baked in.
- **Sources to read first:** [Kerbl et al. 2023](../Resources-Bibliography.md#kerbl-2023), [Huang et al. 2024](../Resources-Bibliography.md#huang-2dgs-2024).
- **Prior art:** nothing found on writing a distance field straight to splats, in a short search. Do not call it new.
- **Cost guess:** half a batch each · medium.
- **Kill criterion:** common viewers refuse the file, or the shape looks worse there than the plain cloud.

### Toolbar over the picture, with the look of the toolbox
- **Added:** 2026-12-30 · **Last touched:** 2026-12-30 · **Session:** smoke test of #523; the user likes the rounded corners and slight
  opacity of the status pill and the toolbox and wants the toolbar to match
- **Hook:** the toolbar becomes a rounded, slightly see-through bar that floats over the top of the picture, blurred behind like the
  toolbox. The picture gets the height the docked bar takes today. Where the bar must stay docked it has the same corners, border and
  colours, without the see-through.
- **Attaches to:** Phase 4U (epic #2432), batch **4U-G** (polish), as a follow-up of the overlay on the render (#2472, U12) and the
  toolbox (#2480, U15). Foundation F-Q (the render surface in the Avalonia tree). Not in the plan so far.
- **Smallest slice:** the docked bar in the toolbox's look: corners, border, colours, button shapes. It changes no layout and is right
  wherever the bar stays docked. Then the floating bar, as a second slice.
- **To settle:**
  - The floating bar covers the top of the picture: hide it by itself, pin it, or both? Does it hide during a drag or a video?
  - It stays docked where the overlay leaves: with the native window, in the ASCII modes and in Span. Mini and Toy Mode hide it today.
    A change of route must not make it jump (`RenderLayer.IsShown` says which it is).
  - The second row (ASCII controls, Acid Fog auto-VJ): part of the floating bar, or a bar of its own?
  - The render window grows by the height of the bar, so a view shows a little more and a frame costs a little more. Does a saved
    region or an export with the window's shape notice?
  - Clicks and right-drags beside the buttons must reach the picture, as beside the toolbox. The pickers open under the bar's buttons and
    must still find their place.
  - The UI scale (#822), the **…** menu for narrow windows, Mini Mode, Toy Mode and the Toolbar Panel keep working.
- **Speed:** the blur costs frames on a slow card. #2472 measured on a GT 710 at 3440x1288: 31 frames a second in a drag without it, 16
  with it; `auto` gives it up there. The cost goes by the size of the window more than by that of the glass, so a bar beside the toolbox
  should add little, but the bar is always there: a user who shows neither toolbox nor pill pays it for the first time. Measure that case.
- **Sources to read first:** none needed.
- **Prior art:** FF's own `RenderOverlay`, `Glass` (the one look for all of it) and `ToolboxHost`. Floating toolbars are ordinary, so nothing here is new.
- **Cost guess:** the docked look well under one batch · medium. The floating bar about one batch · high (input over the picture, two
  render routes).
- **Kill criterion:** drop the floating bar if it is in the way of the picture in a mock-up, or if drags get slower on the RTX 5080. The
  docked look stands on its own.

### Library: ColorGen themes
- **Added:** 2026-12-30 · **Last touched:** 2026-12-30 · **Session:** smoke test of #523; the user misses the ColorGen themes in the
  Library
- **Hook:** the Library shows every other kind of saved item, but not the ColorGen themes. With them there they get what the rest has:
  pictures, search, favourites, rename, duplicate, delete with Undo, export and import, backup, "Used by".
- **Attaches to:** the Library (#2071) and its asset sources (#2070); the ColorGen Editor (#2498). Fits 4U-G beside U28 (Library list
  mode), as a follow-up.
- **Smallest slice:** an asset source over the saved ColorGen themes (`UserColorGenStore`, `colorgen.json`), a kind of its own in the
  Library, *Apply to view* and *Open in editor*. The source text gives the code card, the theme itself the picture strip
  (`ColorMapStrip`).
- **To settle:**
  - A kind of its own, or among the Colour themes with a mark? Their editor differs, and *Two Tone Moon* is both built in and saved
    (#2501).
  - The app does not load the saved ColorGen themes when it starts, as far as the code shows; `--batch` does (#1684). A theme then only
    has a name to apply after the editor has used it. The Library, scenes, slideshows and the Theme gallery would all gain from loading
    them.
  - A text that no longer parses: show it with its error, do not hide it.
  - Two themes with the same text (*Example Plasma* and *Disco Interference*, #2501): the Library could say so.
- **Sources to read first:** none needed.
- **Prior art:** FF's own asset sources; the one for user systems (#2255) is the nearest model. Nothing here is new.
- **Cost guess:** well under one batch · medium.
- **Kill criterion:** none. Loading at start is dropped if it slows the start by more than a user would notice; then load on demand.

## Promoted

| Card | Promoted on | Issues |
|---|---|---|
| Potts magnet lab (Magnet 1 with physical axes, free energy and quantum time) | 2026-12-25 | Spike #2378 (Phase 4), done 2026-12-28: go ([report](Potts-Magnet-Spike.md)); slices #2453, #2452 |
| Self-similar engraving (line art on the fractal's own grid) | 2026-12-25 | Spike #2381 (Phase 4), done 2026-12-28: go ([report](Engraving-Spike.md)); slice #2456 |
| Branes with tension: from flat mirrors to mirror balls | 2026-12-29 | Spike #2478 (T-FRO), done 2026-12-29: no slice ([report](EOW-Branes-Spike.md), section 8) |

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

### Self-similar engraving (line art on the fractal's own grid)
- **Added:** 2026-12-25 · **Last touched:** 2026-12-25 · **Session:** fractal art and colour deep research
- **Hook:** the escape angle doubles with each step, so field lines at angles k / (N 2^m) are nested in octaves. Pick the octave at
  each pixel and grow new lines from zero width: copperplate line art whose spacing stays even and holds still in a zoom. One dark
  ink, no hue needed. **Recommended next action of the session.**
- **Attaches to:** Field Lines themes (fixed line count today); new `IColorMap`. Themes already receive final z and dz/dc.
- **Smallest slice:** spike: one Mandelbrot theme, field lines plus cross-hatch, spacing and tone as parameters. Check: printed ink
  divided by requested tone = 1 within 3% (prototype 0.97 to 0.99). FF's escape radius of 512 is enough; within about 7 to 15 px of
  the set it needs orbit history, so use solid ink there first.
- **Follow-ups on the same grid:** two-ink halftone separations, guilloche, outer tiles, plotter paths.
- **Sources to read first:** Praun et al. 2001; Ostromoukhov 1999; Thomson, field lines of M.
- **Prior art:** field-line pictures and nested hatching are known. No earlier combination found in a short search; the Ultra
  Fractal formula library still has to be searched by hand.
- **Cost guess:** 1 batch for the spike · high.
- **Kill criterion:** moire at normal screen size, or it is not preferred to the Field Lines themes on ten saved regions. A
  full-screen engraving is made of stripes: see the flash and stripe checker card.

### Branes with tension: from flat mirrors to mirror balls
- **Added:** 2026-12-29 · **Last touched:** 2026-12-29 · **Session:** branes and the Wada mirror balls (after #2191)
- **Promoted:** 2026-12-29 as one spike, #2478, at the end of T-FRO (#850). The user put the four touching holes first. One feature epic (#2432) is active, limit two.
- **Outcome** (2026-12-29, [report](EOW-Branes-Spike.md) section 8): the claim below fails in half. The dimension falls without a jump. The Wada property survives for three separate holes, but four
  touching holes lose it as soon as T > 0. That kind of loss was known ([Lai, de Moura & Grebogi 2000](../Resources-Bibliography.md#lai-de-moura-grebogi-2000); [Fernández, Seoane & Sanjuán 2022](../Resources-Bibliography.md#fernandez-seoane-sanjuan-2022)).
  Predictions 1, 2, 3 and 5 held, 4 only for the dimension. No kink at −0.18: no closed path is cut there.
- **Hook:** a brane without tension is a flat mirror in curved space, a mirror ball a curved mirror in flat space. Tension T bends the brane, and its curvature is T
  itself: T < 0 bulges like a ball, T > 0 hollows. The reflection group explains T = 0 only. So: **how do the dimension of the basin boundary and the
  Wada property change with T?**
- **The claim that can fail:** both survive tension. The dimension changes without a jump and falls as T grows, and every boundary point still touches every opening.
- **Attaches to:** follow-up of spike #2191 ([report](EOW-Branes-Spike.md) sections 5 and 7; "tension" in its list of slices not filed). Measures: F-B
  (`BasinMeasures`, #2285). Would give #2238 a case with an exact answer, and use the cards *Hausdorff dimension from an operator* and *Escape rates and chaotic saddles*.
- **Smallest slice:** a probe, no app change. First four touching holes in space, T ≥ 0 only, since for T < 0 those branes cut each other. Then three equal holes (110° arcs)
  in the slice through their centres, T from the touching value −0.3245 to 0.9. (Order turned round by the user at promotion.) Dimension by two methods: widths of the launch intervals for each
  order of mirrors, and the uncertainty exponent.
- **Known before the start** (worked out by hand, checked on 2026-12-29 with a throwaway script; not predictions):
  - A path between two branes at distance d gains arcosh(cosh d + T sinh d) per bounce. It is 0 at T = −tanh(d / 2), where the branes touch (report, section 5).
    Agrees to six decimals at five tensions.
  - For T > 0 a path that leaves a brane at an angle α to it with sin α < T comes back to the same brane, for ever (20,000 random cases, no exception). No path
    from the middle does this (six tensions, 20,000 paths each).
  - From the middle, all 93 orders of up to five mirrors occur at T = −0.29, −0.2, 0, 0.3, 0.7 and 0.9.
- **Predictions, written before measuring:**
  1. T = 0 gives the operator's 0.7006 for three holes, and 1.3057 for four touching, each within 0.02. This is the control; if it fails, nothing else counts.
  2. Three holes: the dimension falls steadily as T grows, with no jump at T = 0. Reason: the gain per bounce grows with T.
  3. Three holes: all three openings lie next to every boundary point, at every T tested.
  4. Four touching holes: Wada stays for T > 0, and the dimension drops below 1.3057.
  5. Four touching holes never come near the 1.6 of the mirror balls, because the side of T that bulges is closed to them. Tension leads towards the balls only
     for holes that are apart.
- **After reading** (2026-12-29; the predictions above are unchanged):
  - *Equal angles are right.* [Kastikainen & Shashi 2022](../Resources-Bibliography.md#kastikainen-shashi-2022) derive it for a brane of any shape, to leading order for heavy fields. They also show that with
    a single plane brane a path from infinity reflects at most once, at any tension. That fits the second known fact. Paths between several branes they do not treat; two branes are on their list for later.
  - *T < 0 is mostly geometry.* They note that negative tension makes physical sense only for a brane that is held rigid. The side that leads towards the balls is the weaker one as physics.
  - *Three holes, paths are unstable at every T.* The condition of [Gutkin, Smilansky & Gutkin 1999](../Resources-Bibliography.md#gutkin-smilansky-gutkin-1999) asks that a path between two bounces is longer than two
    lengths, one per bounce. Here each is the stretch between the brane and its hemisphere (negative for T < 0, where shallow paths fall under another case with room to spare), so what is left is the part between the hemispheres, at least their distance
    0.6734. This step is ours. Checked on 1.6 million pairs of bounces over eight tensions from −0.31 to 0.9: smallest rest 0.6734, no exception. Their limit for paths that stay at one brane is the known sin α < T.
  - *So "no jump" in prediction 2 is expected for T > −0.18*, by a theorem on such sets ([McCluskey & Manning 1983](../Resources-Bibliography.md#mccluskey-manning-1983), theorem 1). Below −0.1836 the third brane
    starts to shadow straight paths between the other two (formula and random paths agree), orders of mirrors may drop out, and nothing is promised. Look for a kink there, not at T = 0.
  - *Still open:* that the dimension falls (rest of 2), the Wada property (3), and four touching holes (4, 5). The paper is about surfaces and closed tables, and where holes touch the rest shrinks to zero.
    The theorem of 1983 stops there too: it needs a surface with one unstable direction and growth everywhere. Its section on what happens when the growth is zero at one point was withdrawn in the
    errata of 1985. So for four touching holes **a jump at T = 0 is not excluded** (read 2026-12-29).
    **The four touching holes are the part worth the spike.** The kill criterion "the sources already answer it" is not met.
- **Sources still to read:** [Rossetto, de Andrade & Muller 2023](../Resources-Bibliography.md#rossetto-2023) to the end, with the papers that cite it (step 0 of the spike).
- **Prior art:** a short search on 2026-12-29 found nothing on basins, dimension or Wada against tension. Not checked: citing papers, forums. Do not call it new.
- **Does it matter for physics?** Open, and maybe not. The picture lives in hyperbolic space without time. Its lines estimate correlators. There a path
  counts as exp(−mass × length), so lines with many bounces count for little. Not part of the slice; a question for an expert.
- **After a result:** one short question with one picture to the authors of the nearest paper, before any longer text. The user sends it and says that AI tools were used.
- **Cost guess:** spike 1 batch · xhigh (tolerances of a dimension).
- **Kill criterion:** the sources already answer it; or the control fails after one repair; or the two methods differ by more than 0.05. If all five predictions simply
  hold, write half a page in the report and stop: no slice, no new type.
- **Related, not part of it:** the user's photograph of four balls against the ray trace; the ray-path inset for the mirror spheres (#1526).

## Archived

_None._
