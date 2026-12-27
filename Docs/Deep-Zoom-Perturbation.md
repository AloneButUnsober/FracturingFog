# Deep-Zoom Perturbation & Navigation — Model, Tools, Findings

Single reference for how deep-zoom Mandelbrot rendering and interactive
navigation work here, why they behave the way they do at extreme depth, and the
headless tools that measure it. **Read this before touching the deep-zoom render
or input path — it exists so the multi-session investigation behind it never has
to be repeated.** Related plan items: SM-2, SM-5..SM-11 in `Open-Work-Plan.md`.
Memory: `project_detail_depth_limit`, `project_viewcamera_input`,
`project_wave214_qdfloor`.

## 1. Coordinate & precision tiers

- View centre is carried at **octuple-double (OD, ~124 digits)** ALWAYS, in
  `FractalViewState` (16 limbs) via `DeepComplex` / `ViewCamera`. Never
  reintroduce a plain-double centre with a promotion threshold — that was the
  historic "anchor drift" bug (frozen ~1e-16 world error blooming ∝ zoom).
  See `project_viewcamera_input`.
- **Every copy of the centre carries all eight limbs per axis** — regions
  (`FractalRegion.CenterX4..7` / `CenterY4..7`, written only when non-zero),
  Back navigation, posters, slideshow / scene / server / cluster requests.
  Until #1320 regions kept only the QD four, so a saved view past ~1e50 came
  back up to a view-width off. Copy through `FractalRegion.Centre` /
  `CopyCentreTo` / `CopyCentreFrom` rather than listing limbs by hand.
  Non-Mandelbrot calculators take the full centre through `IDeepCentre` (#1906): the host's sync,
  the video engine and the poster / batch / cluster / explore-probe path set it with one call.
  Since #1323 the video engine's camera centre (`OdCoord`) carries all eight limbs too, and its lerp hits both ends exactly. Before, each frame wrote four limbs and left the earlier view's OD tail in place. Video zooms clamp to Ultra (5e27), so only the view left after the run showed it.
- Precision types: `DD` (Hi/Lo, ~31 digits), `QD` (X0..X3, ~62), `OD` (X0..X7,
  ~124), all in `Abstractions/Math`. `FromCenterOffset(centre, pixelOffset,
  scale)` builds a pixel's coordinate; **OD's must use the OD+double full-cascade
  add** (`(centre + offHi) + offLo`), not OD+OD — the sloppy OD+OD add loses a
  deep offset past ~1e64 (SM-6).
- **OD + OD is an exact expansion sum since #1319.** It used to be the "sloppy"
  pairwise add, which loses mass under cancellation; the OD reference orbit
  (z² + c, cancelling near a nucleus) drifted ~1e-33 from the true orbit at a
  1e66 minibrot, so long-period views past ~1e60 rendered in the wrong place
  (minibrots lumpy or missing). The `--qdfloorsweep` check behind SM-6 only
  measures whether pixels stay distinct, not whether the orbit is right — a
  deep-precision change needs an orbit-vs-exact check (`S1319OdExactAddTests`
  measures against BigInteger rationals) and a minibrot-vs-main-set render.
- **QD's square and OD · double held their limbs only since #2358.** `QD.Square()` passed two terms of the
  same size to a renormalisation that needs them in order, and was good to three limbs (2^-160, not 2^-211).
  The QD reference orbit (1e25 to 1e50) uses it, so a view there showed a centre slightly off: 2 pixels at
  3e47, ten times more per decade. No route noticed, since they all share the reference; exact iteration of
  sampled pixels did. `OD * double` had the same kind of loss (2^-211 of 2^-420; the orbits only used it for
  ×2, which is exact; `OD / OD` is built on it). `S2358ExtendedArithmeticTests` now holds every operation of
  DD, QD, OD and the GPU's QD against exact arithmetic. With it, a quad-double reference on a small minibrot
  comes back to its nucleus: the p448 view (5.2e33) now stops at its period (448) instead of running to the cap. The square's order of summation is the QD library's
  (`sqr` in `qd_inline.h`; bibliography: Hida, Li and Bailey).
- **The reference orbits are right to far below a pixel, measured in #1271** (`--odorbitprobe`,
  [OD-Orbit-Accuracy.md](Technical/OD-Orbit-Accuracy.md)). The distance from the true orbit is the wrong measure: a chaotic
  orbit leaves the true one after a few hundred steps in any precision, and the picture stays right. All rounding of an orbit
  acts as one shift of the centre, and that shift is what counts. Over 100,000 steps and more it is at most 1.2e-3 pixels
  for DD at 1e25, 1.9e-11 for QD at 1e50, 2.3e-26 for OD at 1e100 (2.3e-16 at 1e110), and 1.3e-16 for BigFloat at any depth.
  Every rounding error is taken exactly, so an error all routes share would show. `S1271ReferenceOrbitAccuracyTests` keeps it so.
- **The four-lane double-double (`DD4`) multiplied in plain double until #2359:** its product's rounding error
  had the wrong sign. Only a generated calculator's direct frame ("DD-HP4", when the engine and the
  perturbation are off or refuse) uses it: at 1e20 none of 176 sampled counts was right, now all are.
- Thresholds (`MandelbrotCalculator`): `QDZoomThreshold=1e25` (QD reference
  orbit), `ODZoomThreshold=1e50` (OD reference orbit). Past 1e100 (the Unbounded
  tier) the reference orbit is built in BigFloat from `ApReferenceZoomLog10 = 110`
  and the pixels run in floatexp from `FloatExpZoomLog10 = 290`: see §10. One scale formula
  everywhere: `scale = 3.5 / (max(pxW, pxH) · zoom)`. Input and render MUST agree
  on it (`ViewCamera.PlaneExtent = 3.5`).

## 2. How a deep frame is rendered (perturbation)

One **reference orbit** is computed at the view centre in QD/OD and stored to 8
limbs per iteration (`_refZr/_refZrLo/..X7`). Each pixel iterates only its
**delta** δ = z − Z (perturbation): `δ_{n+1} = 2·Z_n·δ_n + δ_n² + dc`, where
`dc = pixelOffset·scale`. The full value for the escape test is `z = Z_n + δ_n`.

- **δ stays in double.** δ is a small *deviation*, so double's exponent range
  handles it at any depth; only the reference and centre need many digits.
- **Rebasing (SM-2, `ComputePixelPTRebased`, default on).** When δ grows past the
  full value (`|z| < |δ|`) or the reference is exhausted, restart the reference
  (`Z[0]=0`, `δ := z`, `m := 0`). Keeps the δ-chain glitch-free to arbitrary
  depth without the slow per-pixel QD/OD fallback. The SIMD PT path
  (`ComputeRowPT4/8`) carries the pixels that don't glitch. Glitched lanes go to the
  rebased loop. In the QD range (past ~1e25) the glitch check `z == Z && δ != 0` trips
  within an iteration or two, so past ~1e30 that is **nearly every pixel**, not a few %.
- **Vector rebasing (#1274, `UseSimdRebasing`, default on).** The PT4 / PT8 rows queue
  their glitched pixels and run them through `ComputePixelsPTRebased4` at the row end.
  - It works on two interleaved groups of 4 AVX2 lanes. Each lane has its own reference
    index `m` (gathered loads), its own rebase and escape tests, and is refilled from
    the queue when its pixel finishes.
  - It performs `ComputePixelPTRebased`'s operations in the same order (2·x as x + x,
    the same IEEE result), so every buffer is **byte-identical** to the scalar loop
    (`S1274SimdRebasingTests`).
  - Measured at 3e47, 20 000 iterations, on an i5-13420H: 2.7× per performance core,
    1.1× per efficiency core, ~1.9× per frame on 12 threads (640×480: 600 → 310 ms).
  - The DD-reference variant (SM-11a) stays scalar.
- **SA (series approximation) + BLA** skip early/at-scale iterations. Toggle off
  with `DisableAcceleration` / `DisableSeriesApproximation` for A/B.
- **LA stages (#1623, default from 1e30 since #1629).** At zoom ≥ 1e30 the CPU rows
  are replaced by the period-synchronised LA evaluator (`MandelbrotCalculator.La.cs`,
  Imagina's method): stages of approximation steps that start at the orbit's near-zero
  points, an approximation transform for pixels deep in a minibrot, then FF's rebased
  loop for the tail. `FractalParameters.DeepLa` (Auto / On / Off), `FF_LA=0|1`; the
  precision label gains ` LA`. Measurements and the selection rule:
  `Docs/Technical/Period-Synchronised-LA-DesignPlan.md` §4.5.
- **BLA tolerance (#1346, `FractalParameters.BlaTolerance`, default 1e-6).** A BLA skip
  may drop a δ² term up to ε of the linear term. 1e-6 is a speed setting, not exact.
  - Measured on a period-998 minibrot at 1.6e15, 30 000 iterations: 12.8 % of pixels
    > 2 iterations off a BLA-off render (14 / 120 against direct OD iteration). 1e-10
    gives 2.7 %; 1e-12 sits at the chaotic floor (1 / 120), at ~5× the time.
  - Views ≤ ~6 000 iterations are identical at any ε.
  - Carried by the Mandelbrot region snapshot (batch `--param`); the GPU SA / BLA kernel
    shares the table.
  - In the QD band (1e25–1e50) the rebasing CPU rows cap ε at 1e-10 (#1613), and so
    does the GPU SA / BLA kernel, which rebases too (#1791).
    - **What #1613 costs, and buys (#2014).** rith's 0.7.2 bench found the kit's spiral path at 1e33 slower than in
      0.7.1 (2.1 against 1.5 s on a 5950X). Most of that was JIT warm-up (#2038, rule 6 in §9). The rest is #1613:
      0.7.1 was faster there by getting pixels wrong.
    - Measured on an i5-13420H, 3840×2160, 2,859 iterations, `--batch`, a fresh process per run, median of 3, builds
      taken turn by turn. "Wrong" is the share of 1,500 random pixels whose colour is off exact (big-integer)
      iteration of the pixel:

      | build | default | `DOTNET_TieredPGO=0` | wrong |
      |---|---|---|---|
      | 0.7.1 | 3.20 s | 2.62 s | 4.1 % |
      | just before #1613 | 3.02 s | 2.67 s | 4.1 % |
      | just after #1613 (BLA rows) | 4.47 s | 4.64 s | 0.3 % |
      | with #2028 (LA stages, #1629, #2038) | 3.73 s | 3.95 s | 0.1 % |

    - 0.7.1's picture differs from today's on 4.1 % of the frame. Of 600 such pixels, exact iteration agrees with
      today's on 586 and with 0.7.1's on one.
  - `BlaTable.Lookup` starts at the level the iteration is aligned to (trailing zeros),
    not at the top, with the same answers. Before, a tight ε made BLA slower than BLA off.
- **Periodicity early-out, deep orbit paths (#1368).** The CPU deep orbit path
  (`ComputePixelOrbitPerturbation`) and its GPU twin (`CSPerturbOrbit`) stop a pixel as in
  set when the loop state **(δ, m)** repeats bit for bit.
  - **Why it is exact:** the next step depends on δ, m and the pixel's dc alone (the rebase
    test, Z[m], the δ update), so a repeat means the loop cycles for ever. Every pixel is
    classified exactly as without the check. The orbit accumulators and dz/dc don't steer
    the loop. This is the same standard as #1342's shallow check.
  - **The old check was looser.** Before #1368 the CPU compared z and δ without m. A repeat
    at another reference index only approximates periodicity; z alone had flagged whole
    3e47 frames in set (#607).
  - **It needs the reference index to repeat,** that is, a periodic reference (#1614): the
    loop wraps at the period. The orbit path never set the periodic tolerance, so it always
    built the full orbit and caught 0 of 4096 interior pixels at the period-3 nucleus at
    1e14. It now sets the main path's tolerance.
  - **GPU:** compared once per 32-step block (#1342: a per-step addition costs the GT 710
    15–50 %). `FF_GPU_PERIODICITY` switches it, as for the shallow kernels; `Diagnostic`
    writes smooth = −(the iteration a pixel was caught at). CPU test hooks:
    `MandelbrotCalculator.DeepOrbitPeriodicity` / `…Diagnostic`.
  - **Measured.** Nucleus3 interiors, 64×64 at 1e14 and 48×48 at 1e22: CPU 285 → 1 ms and 186 → 0 ms, every in-set pixel
    caught; GPU catches ~90 % (edge pixels settle slowly). On a real minibrot at 5.2e33
    (p448, 13 440 cap) it caught 3 of 317 in-set pixels: they don't reach an exact float
    cycle within the cap. Exterior cost: none measurable on the CPU, 0–3 % (noise) on the
    GT 710 (`--d3ddeeporbitprobe`).
  - **No false positives:** caught pixels stay bounded for 4× the cap on their exact orbit
    (BigInteger fixed point), in `S1368DeepOrbitPeriodicityTests`.
  - **The main deep path:** #1800, in slices S1–S4 (#1802–#1805), below.
- **Periodicity in the SIMD rows (#1802, `MandelbrotCalculator.DeepPeriodicity`,
  `FF_DEEP_PERIODICITY=0` turns it off).** `ComputeRowPT4` / `ComputeRowPT8` compare a batch's
  state only at the periodic reference's wrap (m := 0), once per period. The state is every
  lane's δ plus the escaped lanes, snapshotted at doubling wrap counts, and a bit-exact repeat
  puts the active lanes in set.
  - **Why only at the wrap:** every cycle passes through it. Brent snapshots at power-of-two
    step counts never line up with, say, a period-3 cycle once m is part of the state.
  - **Exactness:** the step is a function of that state while BLA's lookup limit
    `min(period, m + (maxIter − iter))` is the period, so the check runs only while
    `maxIter − iter ≥ period`. In the last period before the cap, the loop without the
    check takes shorter BLA skips. A lane escaping there from a cycle it kept below the escape
    radius was not seen on any test view: on == off byte for byte, PT4 and PT8, 1e14–4.5e46
    and the whole period-3 minibrot. Mutation testing can't tell the guard from no guard on
    those views; it is kept on that argument.
  - **Measured** at 960×540 (`--deepcostprobe`): nucleus3 1e14 2.4 s → 95 ms, 1e22
    9.6 s → 15 ms, 1e28 26.2 s → 17 ms. Scenes without a periodic reference never run it.
  - **Caught pixels** stay bounded for 4× the cap on their exact orbit, edge pixels included
    (`S1802DeepRowPeriodicityTests`).
- **Periodicity in the rebased loops (#1803, same switch).** `ResumePixelPTRebased` (with
  and without BLA), its DD twin and the 4-lane rebased loop compare the state right after a
  rebase (δ := z, m = 0), snapshotted at doubling rebase counts (per lane in the 4-lane
  loop). A bit-exact repeat means the pixel is in set.
  - **Why at the rebase:** with a periodic reference the wrap (m + 1 ≥ refLen) is a
    rebase, so every cycle passes through one.
  - **BLA guard:** with BLA the skip limit `min(refLen − 1, m + (maxIter − iter))` is fixed
    between two rebases only while `maxIter − iter ≥ refLen`, so the check waits for that.
    This is the same last-period argument as the rows.
  - **Where it fires:** the scalar rows (no AVX2) run every pixel through the resumed loop
    against a periodic reference. A nucleus3 frame there takes 35 → 0 ms, like the vector
    rows. The vector rows' QD-band hand-overs and the 4-lane queue fire too.
  - **The DD twin** (SM-11a, a diagnostic) runs without a periodic reference by design
    (#1614), so it only catches cycles of the |z| < |δ| rebases. It caught none on the test
    frames.
  - **Cost:** none measured on a glitch-heavy 3e47 frame with LA off (511 765 pixels
    through the 4-lane loop: 178–186 ms on or off).
  - **Tests:** `S1803RebasedPeriodicityTests` drive each loop over whole frames
    (`ForceRebasedLoops`, `ForceScalarPtPath`): on == off byte for byte, the interior caught,
    and caught pixels (the whole period-3 minibrot's edge included) bounded on their exact
    orbit.
- **Periodicity in the LA evaluator (#1804, same switch).** The scalar LA rows and LA4
  share the stages (`LaRunStages`) and the AT (`RunLaAt`), so the check lives there.
  - **The stages** restart from a fresh δ with j = 0 at every rebase and at every
    (re)entry at the top: a pixel's start, a climb from the stages or from the tail. A
    bit-exact repeat of (δ, stage) at such a restart puts the pixel in set. Snapshots are
    taken at doubling restart counts, per pixel; LA4 keeps them per column across climbs.
  - **The guard:** the cap test `s.Len > maxIter − n` must not bind across the next cycle,
    so the check needs `maxIter − n ≥ (n − n_snap) + MaxLen`, MaxLen being the table's
    longest step. Near the cap the argument is the rows' (#1802).
  - **The AT's** own iteration z' ← z'² + c' gets Brent's check on z'.
  - **Measured.** Nucleus3 (QD Newton) interiors at 1e30 / 1e40, 64×48, 20 000 cap:
    27 → 1 ms, every pixel caught, scalar and LA4. The p448 interior zoomed ×8 runs the
    AT: 3069 of 3072 pixels caught there. Real minibrot scenes at 960×540 (p448, p953,
    p15248, `FF_LA=1`) are unchanged within noise: their interiors don't reach an exact
    cycle within the cap, or already run the AT quickly.
  - **Tests (LA):** `S1804LaPeriodicityTests`: on == off byte for byte, the interior caught,
    caught pixels bounded on their exact orbit (the whole minibrot's edge included), the
    AT check, and the restart predicate's near-misses.
- **Periodicity in the GPU deep kernels (#1805, `FF_GPU_PERIODICITY`).** `CSPerturb`,
  `CSPerturbSA` (SA + BLA), `CSPerturbFX` (float-exp) and `CSPerturbF32` (scaled fp32; both also with two floats per number, #2030) are
  compiled with the check under `GpuPeriodicity.Mode`. Both backends rebuild their deep
  shaders when the mode changes; `Diagnostic` writes smooth = −(the catch iteration).
  - **The fp64 and scaled-fp32 kernels** compare (δ, m) between 32-step blocks, as #1368's
    orbit kernel does.
    - With BLA, a skip stops at the cap (`iter + l > gMaxIter`), so the SA kernel compares
      only while `gMaxIter − iter ≥ (iter − snapIter) + gRefLen`.
  - **The float-exp kernel** compares the state right after a rebase (δ's mantissa and
    exponent, m = 0), at doubling rebase counts, as the CPU rebased loops do (#1803).
    - On D3D11 the block check had cost it 8–9 % on an exterior frame; the rebase check
      costs nothing there.
    - The scaled-fp32 kernel stays on the block check: compiled with the rebase check, FXC
      changed that variant's float arithmetic and escaping pixels moved.
  - **Measured** on the GT 710 (`--gpudeepperiodprobe`): the period-3 minibrot, 480×320,
    5 000 cap, about 90 000 in-set pixels.

    | kernel | interior speed-up | exterior cost (seahorse 1e5) |
    |---|---|---|
    | fp64 plain | 2.55× | 0.5–2 % |
    | fp64 SA + BLA | 2.5× | −1 to +1 % |
    | float-exp | 3.7× (D3D11), 3.0× (Vulkan) | 0 % (D3D11), **~+10 %** (Vulkan) |
    | scaled fp32 | 2.1–2.4× | 0–5 % |

    - The Vulkan float-exp variant is slower on the exterior with either form of the check,
      so the cost is the compiled variant's own, not the comparison.
    - Off, on and diagnostic are byte-identical on both backends (escaping pixels' smooth
      and final z / dz included).
  - **The LA stage kernels** (#1630, #1664; opt-in `FF_GPU_LA` / `FF_GPU_LA_FX`) have it since #1809, as the CPU
    evaluator (#1804): δ is compared where the stages restart at the top, z' of the AT between blocks of 32 steps.
    - The mode is a kernel parameter there, not a compiled variant. As two variants, the GT 710's D3D11 driver fused
      other multiply-adds of the fp64 kernel in each, and 20 to 76 of 153,600 counts moved.
    - **Measured** (GT 710, 480×320): a view inside the period-3 nucleus at 1e40 5–7 s → under 40 ms; the period-448
      minibrot whole at 4e33 (cap 1 M, 11 % in set, 92–95 % of it caught) 1.03–1.28×; the exterior view at 3e47 no
      difference between off and on. Against a kernel without the code: 3–8 % on D3D11 and 0–4 % on Vulkan (two-float).
  - **Tests:** `S1805GpuDeepPeriodicityTests` (Vulkan, all four kernels and the two-float ones), `S1809GpuLaPeriodicityTests` (the LA kernels).
- **Colours on the GPU (#2028).** A GPU deep frame used to copy 24 bytes a pixel to the host, where a pass over every
  pixel made the smooth count, distance, normals and colour. Where the theme has an HLSL palette, a small compute
  pass (`DeepShadeKernelSource`, entry `CSDeepShade`, both backends) now does it after the last band, and only the
  4-byte colours come back.
  - **The rest follows on demand.** The iterations and the kernel's own final z / dz stay on the GPU (the #1332
    deferral, `GpuDeferredAux`). The first reader (relief, lighting, equalisation, a recolour, an export) gets them,
    with the smooth count, distance and normals filled in by the same host code as before, so those buffers are bit
    for bit what they were. A plain live frame reads none of them.
  - **The frame's statistics** (warp waste for the schedule, in-set and late counts for the iteration rescue) are
    summed in the same pass, as integers. They equal the host's.
  - **Colours** are within 2 per channel of the CPU pass, with at most 0.1 % of the pixels past that
    (`GpuDeepShade.ColourTolerance`, `MaxFarShare`): the two round and evaluate `sin`, `exp` and `log` differently.
  - **Still coloured on the CPU:** gradient, orbit and interior-aware themes (no HLSL); past zoom ~3e32, a theme that reads
    the raw distance, which a float no longer holds; frames of solid-region passes; and `--batch`, which reads
    everything back at once, so its output is unchanged. `FF_GPU_DEEP_SHADE=0` switches the pass off.
  - **Measured** on a GT 710, 4K, c = i at 1e15 (every pixel escapes early), median of 7 (`--deephostprobe 3840 2160`):

    | backend | coloured on the CPU | coloured on the GPU |
    |---|---|---|
    | D3D11 | 683 ms | 589 ms |
    | Vulkan | 650 ms | 631 ms |

    - D3D11: 63 ms are left outside the bands, about 39 of them the colour pass and 13 the copy, both on the GPU.
    - Vulkan gains little on this card because its output buffers are in host memory (#2294), so the pass reads
      them over PCIe.
    - An RTX 5080, same view (median of 5; the bands included):

      | frame | D3D11, CPU → GPU colours | Vulkan, CPU → GPU colours |
      |---|---|---|
      | 1920×1080 | 21.8 → 7.6 ms | 22.7 → 6.5 ms |
      | 3840×2160 | 57.6 → 18.5 ms | 60.1 → 19.1 ms |

      At 4K, 4.4 ms (D3D11) and 5.0 ms (Vulkan) of the total are not the bands' GPU time. The CPU route takes 78 ms.
    - The same card, 1920×1080, the probe's heavier views (`--deephostprobe 1920 1080`, coloured on the GPU; in
      brackets on the CPU):

      | view | D3D11 | Vulkan |
      |---|---|---|
      | InPT 1e15 | 24.7 ms (32.2) | 22.7 ms (29.8) |
      | Deep 1e15 | 255.4 ms (269.1) | 225.2 ms (237.8) |
      | nucleus3 1e28 | 5.8 ms (11.7) | 32.6 ms (38.9) |
      | spiral 1e33 | 128.3 ms (141.4) | 108.2 ms (120.6) |

      InPT took ~221 ms on D3D11 before #2206. The colours differ by at most 2 levels between the two passes.
  - **Tests:** `S2028GpuDeepShadeTests` (Vulkan: themes, every deep kernel, float-exp pixels, lifetime, live host) and
    the check in `--deephostprobe` (both backends).
- **#1275 (cluster-rebase port) closed as superseded.** With BLA off, the default path
  matched "rebase every pixel" to the chaotic floor on every view tried (1e11–4e32,
  periods 61–998), and a per-lane Pauldelbrot soft-glitch test changed nothing. The
  strict absorption check plus rebasing leaves no undetected glitch class; the error
  that remained was BLA's.

## 3. The detail-depth floor (SM-7) — NOT a bug

Perturbation resolves a pixel only while its offset δ (∝ 1/zoom), amplified by
`∏|2·Zₙ|` over the reference orbit, reaches O(1). If the centre's orbit **escapes
at iteration N**, amplification is finite — `Σ log₁₀|2·Zₙ|` (frozen at |Z|>2)
decades — so **zoom beyond ~10^that collapses the whole viewport to one escape
value (flat frame)**. This is a property of the *location*, not precision: to go
deeper, recentre on a point whose orbit stays bounded longer.

- Exposed as `MandelbrotCalculator.MaxUsefulZoomLog10` (+∞ if the orbit stays
  bounded to maxIter), computed free in every reference-orbit build.
- Surfaced in the **perf-HUD render-context block** (`ShowPerfHud`) as
  `max-detail zoom: ~1eNN` plus a yellow warning when the live zoom exceeds it.
  NOT on the status bar (a long wrapping string there bounced the panel — SM-8).
- If the user reports "controls break past 1eNN," FIRST check `zoom` vs
  `maxUseful` in the overlay. `zoom > maxUseful` ⇒ flat dead-zone, expected.

## 4. Navigation (input) is provably exact — do not re-investigate

All 2D pan / zoom / focus / box-zoom goes through `ViewCamera` + `DeepComplex`
(OD centre). `--inputprobe` (headless, to 1e70) and the input-math check in
`--navrepro` show the controller places the new centre to **9.5e-15 px** of the
ideal OD value at 4.65e64 — i.e. machine-exact, path-independent. **The input
layer is not the source of any deep-zoom navigation complaint.** Native input
(`NativeMouseForwarder`) feeds device-px coords AND device-px client dims
(`GetClientSize`), and the render buffer is device-px, so there is no HiDPI
scale mismatch (it cancels).

## 5. The deep-zoom navigation symptom (SM-11) — RESOLVED: render is consistent

**Symptom (user):** past ~1e63–1e64, double-click / outline-zoom "get close but
not exact" and click-drag pan makes the image "jump around" as the mouse moves.

**Conclusion after full measurement: the navigation core is SOUND.** Input is
exact (§4). The render is **reference-consistent** during navigation — it does
NOT meaningfully redraw the same region differently as the centre moves.

**The trail (kept so it is not re-walked):**
- `--navrepro` on the user's working 1.32701e63 vs broken 4.65087e64 coords
  first showed a double-click focus "error" of ~2 px → ~16 px (patch-matched),
  suggesting a zoom-growing reference-dependence.
- **SM-11a (DD reference + DD δ)** implemented (`ComputePixelPTRebasedDD`) and
  forced across ALL pixels (`--navrepro scalar ddref`, `rebasedPx=942079/942080`):
  focus-err stayed **byte-identical 16 px**. Rebasing/SA/BLA on/off: also
  unchanged. So it was never double-rounding precision (matches the old "DD
  byte-identical" result).
- **`--panjitter`** (the artefact-free test — consecutive OFF-centre pan frames,
  fresh reference each frame, compare beyond the pure translation): inter-frame
  Δiter is only **0 / 1 / 3 / 6 per px** at 2 / 8 / 20 / 40 px steps. The render
  is stable frame-to-frame. **SM-11b (reference recycling during the drag)
  changed nothing** (recycle vs fresh identical) — because fresh is already
  consistent.
- Therefore the `--navrepro` 16 px was a **measurement artefact**: frame B is
  centred exactly on the clicked point, making it frame B's *reference* pixel
  (δ=0, escapes at the reference length) vs a perturbed pixel in frame A — the
  neighbourhoods differ for that reason, and patch-match on self-similar deep
  structure locks onto colour noise. It is NOT user-visible positional drift.

**So neither SM-11a nor SM-11b was needed.** What the user perceives as "close
but not exact / jumping" is the residual below, not a navigation fault.

## 6. What actually remains (cosmetic, deep zoom)

- **¼-res progressive drag preview — FIXED (#1272).** Each drag step rendered
  the ¼ / ½ preview centred on the new view, so its coarse grid sampled
  different points every step and thin features flickered. Measured (mean
  per-channel change beyond the pure pan, Seahorse 1e6): full-res frames 0.7,
  view-centred ¼ preview ~29, a ½ floor ~26 (so the ½-floor lever barely helps),
  **world-anchored ¼ preview 0.4**. Fix: `PreviewLattice.Snap` puts the preview
  centre on a lattice of whole preview texels from a fixed world anchor
  (reset on zoom / size change) and `PreviewLattice.Resample` draws it with the
  exact sub-texel offset (~5 ms at 1080p). Plain 2D Mandelbrot previews only.
- **Palette sensitivity / frame-to-frame Δiter.** Part of SM-11's measured
  Δiter (at 4.7e64) was the sloppy OD add (#1319): after that fix full-res frames
  there are identical across a pan. What remains appears close to the
  detail-depth limit (e.g. "Will this work", 3e47: `MaxUsefulZoomLog10` 49.5, full
  frames differ by ~12/255 per channel) — the double-δ floor, not the preview.
- Both are cosmetic. The reference-recycle plumbing (`RecyclePreviewOrbit`,
  default OFF; `MandelbrotCalculator.AllowRecycleThisRender`) is kept but unused —
  `--panjitter` showed it changes neither pixels nor perceptible speed.
- **#1427: the anti-aliasing samples recycle the orbit.** MSAA, the offline TAA and
  the live TAA used to rebuild the reference at every jittered centre: up to 15 + 31
  orbit builds per settled deep view, for the same orbit. `CentreJitter.Calculate`
  now runs each jittered sample with `AllowRecycleThisRender`, so the jitter becomes a
  recycle shift (Δc on every pixel's dc) against the unjittered orbit.
  `FF_AA_REUSE_ORBIT=0` restores the rebuild.
  - The GPU deep route now takes a recycled orbit as well: the shift goes into the pixel offset, off + Δc/scale. Recycled frames were CPU-only before.
  - The reference orbit builds (DD / QD / OD) check the frame's token every 1,024 iterations. They drop the cache key before overwriting the arrays, so a cancelled build is never taken for a cached orbit.
  - `S1427OrbitPileupTests` compares each recycled sample with a fresh orbit at the jittered centre: in / out identical, counts within 0.2 %, on QD and OD views and on the GPU.
- **#1826: one orbit per deep progressive frame.** Each preview sidecar and the main calculator used to build the same orbit, one after another. Now the host hands the last orbit built to the next stage (`ShareReferenceOrbit` / `OfferReferenceOrbit`). The solid-frame rescue does the same: its probe starts from the frame's orbit, and the re-render takes the probe's.
  - **When an orbit is taken.** A calculator takes it only where it would have built that same orbit: the same tier and centre, a cap the orbit covers, and a period still valid at its pixel size. Otherwise it builds its own, as before.
  - **Shared, not copied.** The arrays are shared by reference. Copy-on-write keeps them intact: the next build in either calculator starts on fresh arrays. A hand-out whose source has rebuilt since is refused.
  - **Measured** (GT 710 machine, 640×480, cap 1 M), from Trigger to the final frame: QD 1e30 9.5 s → 5.4 s, OD 1e60 45.6 s → 18.1 s. The first preview is unchanged, since it builds the orbit.
  - **Switch:** `FF_SHARE_ORBIT=0` turns sharing off.
  - **Tests:** `S1826SharedReferenceOrbitTests` compares each adopted orbit limb by limb, and each adopted frame pixel by pixel, with a calculator that built its own.
- **#1828: only the tier's limbs.** The orbit arrays grow as the orbit is built (#1856). The limbs a tier doesn't compute share one array of zeros, so a DD orbit takes 5 arrays and a QD orbit 9, instead of 16. A 1 M-entry QD orbit takes 69 MB instead of 122 MB. OD and AP use all 16.
- **#1425: no blur at deep morph views.** The report was "fuzzy at OD depth (Julia morph / Descend)". `S1425DeepMorphAaTests` checks the Extreme tier's MSAA + TAA at a three-step Julia-morph view (8e70, OD + LA) against the same view rendered at 4× and box-filtered:
  - the AA result is half as far from that truth as one sample;
  - its sharpness (mean neighbour difference) is within 5 % of the truth's;
  - the result is the same with or without the orbit reuse.

  A morph view's exterior counts change faster than a pixel, so a fast-cycling palette averages to a soft haze around the layers. The truth shows the same haze. The other suspect, the status bar reporting a preview stage as done, was #1424.

## 7. Pan pixel reuse (#1330)

A deep CPU frame of the main view at Draft / Standard quality renders on an
**anchored lattice**:
- **The anchor.** The calculator's centre stays at a fixed anchor (the reference
  centre), and the view's position is a whole-pixel offset from it
  (`SubRectOffsetX/Y`, the D-6b sub-rect geometry). A pixel's dc is
  (offset + x − W/2)·scale.
- **The pan.** After a pan, the pixels still on screen have exactly the same dc,
  so `CalculatePanned` shifts the buffers and computes only the exposed rows and
  columns. A panned frame hands out one row per thread work item (#2278): the
  wholly exposed rows sit together, and in the usual blocks of rows they fell to
  one thread, which made a pan only ~3-6x faster than a full frame and slower
  relative to it the more cores the machine had.

The obvious version, "shift the pixels of a normally centred frame", isn't
exact. In centre + (x − W/2)·scale, the centre's rounding differs after a pan,
and that flips chaotic boundary pixels.

**Two details make it byte-exact:**
- **SIMD batches follow the lattice.** The SIMD rows decide per batch of 4 / 8
  pixels: SA takes the minimum skip, BLA the largest |δ|, and a glitch falls the
  whole batch back. With `LatticeAligned`, batches start on lattice multiples of
  the global pixel column. The lanes outside the frame or the computed range are
  computed and discarded, so a pixel's batch is the same at every offset.
- **One BLA table per anchor.** The BLA radius covers offsets up to
  `LatticeMaxOffset` (the frame's larger side), so one anchor keeps one table.

**Host behaviour** (`FractalRenderHost.CalculateMainFrame`):
- It applies the lattice only around the main frame's calculate, then puts the
  view centre back, so status, regions, exports and the preview mirrors see the
  view as before.
- The frame shows the view snapped to the nearest whole pixel (≤ 0.5 px).
- It re-anchors on a zoom or size change, or past `LatticeMaxOffset`.
- It stays off for MSAA / TAA presets (they re-render jittered frames), for orbit,
  interior and post-process colour maps, and when a GPU deep path would run.

**Measured** (DD 1e15, 4096 iterations): a 1080p full frame takes 244 ms; a
4 px pan takes 10.5 ms (23×), and a 16×8 px pan 15 ms (16×).

The gates are `S1330PanReuseTests` (byte-identical to a fresh lattice render in
the DD / QD / OD tiers and on the scalar path) and `S1330PanReuseHostTests`.

If a *positional* error is ever reproduced on a DETAILED frame, re-open with
`--panjitter` (artefact-free) rather than the `--navrepro` focus test, and only
then consider a QD-δ variant.

## 7. Diagnostic tools (headless, in `Program.cs`)

Run `dotnet FracturingFog.dll <flag>`; each writes a `.out` next to the exe.

| Flag | Measures |
|------|----------|
| `--inputprobe` | Controller anchor drift vs OD truth, wheel/click/pan, to 1e70. Expect 0.00 px. |
| `--focusprobe [dim]` | End-to-end double-click focus px error + frame richness + `MaxUsefulZoomLog10` + ref-orbit escape, over a zoom sweep. |
| `--navrepro [file]` | Reproduce a USER view from a coordinate file (`Docs/Nav-Repro-Template.txt`): full-limb `cx/cy`, `zoom`, `dim`, `click`. Reports input-math error, rendered focus-err, SAD(0,0) vs SAD(min), rebased-pixel count, `maxUseful`. Path toggles: `norebase acceloff saoff ddref scalar`. NOTE: its focus-err centres frame B on the clicked point (reference-pixel artefact) — use `--panjitter` for an artefact-free reference-consistency check. |
| `--panjitter [step]` | Artefact-free render-consistency test: simulate a horizontal drag at a deep centre, compare consecutive OFF-centre frames beyond the pure pan (inter-frame Δiter/px), FRESH vs RECYCLE. Low = render is stable during navigation. |
| `--qdfloorsweep` | QD/OD coordinate-separation floor (distinct per-pixel coords vs zoom). Since #1864 in `Probes/QdFloorSweepProbe.cs`, to 1e1000 with the AP and floatexp columns (§10). |
| `--rebaseprobe` | Rebasing vs QD parity + speedup. |
| `--odorbitprobe [part...]` | How far the DD / QD / OD / BigFloat reference orbits shift the picture, in pixels; frames against an exact orbit; whether minibrot frames find their period (#1271, #2422). Prints to the console. |

**To capture a repro from a user:** overlay `px WxH`, menu full-limb CX/CY,
zoom, and roughly where they clicked → `Docs/Nav-Repro-Template.txt` →
`--navrepro`. The overlay's `limbs X:n/8 Y:n/8` shows centre precision at a
glance (a truncation bug would drop `n`).

## 8. Diagnostic toggles on `MandelbrotCalculator` (all default off/safe)

- `AllowPtRebasing` (default **on**) — Zhuoran rebasing; "Bypass Rebasing" UI.
- `UseDdRebaseReference` — DD reference in the rebased loop (SM-11a, tested
  insufficient; kept for the QD follow-up).
- `ForceScalarPtPath` — bypass SIMD so all pixels hit `ComputePixelPTRebased`
  (diagnostic; slow).
- `UseSimdRebasing` (default **on**) — vector rebased loop for glitched lanes (#1274);
  off = the scalar `ComputePixelPTRebased` per pixel (byte-identical, ~1.9× slower deep).
- `DisableAcceleration` / `DisableSeriesApproximation` / `DisableDdBla`.

## 9. Rules of thumb

1. Deep-zoom "controls broken"? Check overlay `zoom` vs `maxUseful` first
   (dead-zone), then run `--navrepro` on the coordinate. Input is exact — look at
   the render, not the input handlers.
2. Never re-add per-tier branches to input handlers or a plain-double centre.
3. New precision tier / zoom backend → extend `DeepComplex` only.
4. Keep `ComputePixelPTRebased`, `ComputePixelPTRebasedDD` and the vector
   `RebaseStep` (#1274) in sync. `S1274SimdRebasingTests` fails on any drift between
   the scalar and vector loops.
5. Don't put long/variable status text on the status bar (panel resize bounce).
6. Don't step a per-pixel loop through `ref` parameters or through locals that are also
   passed by `ref` to a method the JIT may not inline (#2038). Such locals are
   address-exposed: every step loads and stores them in memory. Dynamic PGO can hide this
   by inlining the hot call, but only after its warm-up. A fresh process (batch, bench,
   the first frame) pays the full cost, and fully optimised code without PGO always does.
   0.7.2's LA evaluator did this (`EvaluateLa` → `LaRunStages`): x1.37 slower with
   `DOTNET_TieredPGO=0` on rith's 5950X at 1e33. Copy the state into locals, loop, and
   write it back once (`LaPlainTail`, `LaRunStages`). Check with `--pgodependenceprobe`
   (PGO off / default should stay near x1.0), or with `DOTNET_JitDisasm` on the method.
   Runtime switches: Microsoft, *Compilation config settings*
   (Resources-Bibliography.md `#dotnet-runtime-compilation-config`).

## 8. fp32 GPU deep-zoom kernels (#1331)

`MandelbrotKernelSource.BuildPerturbFloatExp` holds the GPU perturbation loop in
fp32 only, with no double anywhere. It runs on GPUs without fp64 (Intel Xe,
Apple), and on weak-fp64 cards it runs at the fp32 rate. It has two entries:

- **Scaled fp32** (`CSPerturbF32`, pixel scale ≥ 2^-100, zoom ≲ 1e30):
  - δ is held as δ / S and dz/dc as dz/dc · S, plain floats, with S = 2^⌊log2 scale⌋.
  - A step costs what the double kernel's does.
- **Float-exp** (`CSPerturbFX`, deeper): δ and dz/dc are a complex float mantissa
  with one shared int exponent, renormalised every step from the exponent bits
  (no exp2 / ldexp).

In both entries the reference orbit is `float2`.

**Measured on the GT 710** (GPU dispatch, vs the double kernel):

| Path | Speed-up |
|---|---|
| Scaled fp32, Vulkan | 8–8.6× |
| Scaled fp32, D3D11 | up to 6.5× |
| Float-exp, Vulkan | ~3.4× |
| Float-exp, D3D11 | ~2× |

**Accuracy: a 24-bit mantissa.** Most views are exact, but near deep minibrots a
few pixels go wrong:

| View | Pixels that differ from the CPU deep path |
|---|---|
| seahorse 1e14 | 0% |
| Deeper and Deeper 4.5e46 | 0% |
| 3E47 | ~0.1% |
| saprobe 1e15 | ~0.35%, some by tens of iterations |

An exact 600-bit fixed-point orbit sides with the CPU (and the double kernel) on
every one of those pixels.

**#2017: on minibrot and spiral views the error is far larger than that table.**
- **Where it was found:** rith's 0.7.2 bench (RTX 3080, 4K) found fp32 frames bit-identical to the CPU frame on only
  71–87 % of pixels. Bibliography `#rith-ff-071-benchmark`.
- **How it was measured:** `--fp32parityprobe` on the same fractadyne bench-kit scenes (`#fractadyne-bench-kit`), on
  a GT 710 under D3D11. It counts two things against the CPU route: pixels with bit-identical colour, and pixels with
  the same iteration count.

| View | Same colour | Same iteration | Iteration off by > 1 / > 10 | Same in / out |
|---|---|---|---|---|
| Misiurewicz spar, nuclei p145 / p148 (~5e27–2e28) | 99.4–99.5 % | 99.94 % | 0.02 % / 0 % | 100 % |
| minibrot p128 (1.3e13) | 76.5 % | 91.0 % | 5.8 % / 3.2 % | 100 % |
| spiral path 1e13 | 82.7 % | 93.4 % | 4.3 % / 2.6 % | 100 % |
| spiral path 1e33 | 75.2 % | 90.6 % | 6.2 % / 3.7 % | 100 % |
| minibrot p448 (5.2e33) | 70.4 % | 88.5 % | 7.5 % / 4.1 % | 100 % |

- **Measured at 3840×2160 and 960×540.** The rows match within 0.1 %, so the error depends on the view, not the
  resolution. The colour column matches rith's to within 1 %.
- **The double kernel** agrees with the CPU on 99.3–100 % of iterations.
- **The scaled-fp32 and float-exp entries give the same numbers** on every view
  (`MandelbrotGpuKernel.ForceFloatExpEntry`). So the error is the 24-bit mantissa of δ and Z, as above, not one entry
  point.
- **Effect on the image:** no pixel crosses between inside and outside the set. The wrong counts sit in the
  pixel-scale detail near the set, where rith saw no difference to the eye. On high-iteration minibrot and spiral
  views, though, a tenth of the pixels take a different count, some by tens of iterations.
- **The fix** is two floats per number for δ and Z: the `fp32x2` kernels below (#2030).

The error comes from both halves. On the disagreeing pixels:
- a double Z with a float δ is right on only 30 / 80;
- a float Z with a double δ is right on 11 / 80.

### Two floats per number: `fp32x2` (#2030)

`Float2KernelSource.BuildPerturb` holds the same two entries with δ, δc and the reference orbit Z as unevaluated sums
of two floats: about 48 bits of mantissa, still without fp64. The derivative, the escape and rebase tests and the
smooth value stay one float; they read z rounded from its two-float sum.

- **The step** δ' = (2Z + δ)·δ + δc is one dot product of three terms per component, evaluated as in twice the working
  precision: Ogita, Rump and Oishi's Dot2 (bibliography `#ogita-rump-oishi-2005`) on Knuth's two-sum
  (`#knuth-taocp-2`) and Veltkamp's two-product (`#dekker-1971`), with the low words' cross products added to the
  error sum. Operands are split by masking 12 mantissa bits, which can't overflow.
- **It rests on `precise`.** Every operation has to be rounded on its own and in order (`#hlsl-precise`). The check
  `GpuFloat2Check` runs the shipped helpers on the device and holds them against exact arithmetic:
  `--fp32parityprobe arith`. On the GT 710 (D3D11 and Vulkan) and on WARP they are exact; without `precise` three of
  the four fail on all of them.

**Measured** with `--fp32parityprobe 480 270` on the GT 710 under D3D11. *Same iteration* is against the CPU route.
*Exact orbit* takes up to 48 of the pixels where the two differ, iterates them in 400-bit fixed point, and counts how
often the CPU and the GPU route are right.

| View | Route | Same iteration | Exact orbit: CPU / route | Dispatch |
|---|---|---|---|---|
| minibrot p128 (1.3e13) | double, SA + BLA | 97.77 % | 4 / 7 of 48 | 219 ms |
| | double, plain | 93.01 % | 0 / 48 | 435 ms |
| | `fp32` | 90.92 % | 18 / 3 | 45 ms |
| | **`fp32x2`** | 93.01 % | **0 / 48** | 171 ms |
| spiral path 1e13 | double, SA + BLA | 99.98 % | 5 / 0 of 29 | 111 ms |
| | double, plain | 99.88 % | 0 / 46 | 200 ms |
| | `fp32` | 93.31 % | 47 / 0 | 28 ms |
| | **`fp32x2`** | 99.88 % | 0 / 39 | 77 ms |
| saprobe 1e15 | double, SA + BLA | 99.98 % | 31 / 0 of 31 | 43 ms |
| | double, plain | 100 % | – | 116 ms |
| | `fp32` | 99.65 % | 48 / 0 | 24 ms |
| | **`fp32x2`** | 100 % (1 pixel) | 1 / 0 of 1 | 43 ms |
| spiral path 1e33 | double, SA + BLA | 99.82 % | 24 / 1 | 272 ms |
| | double, plain | 99.92 % | 2 / 32 | 577 ms |
| | `fp32` | 90.68 % | 46 / 0 | 164 ms |
| | **`fp32x2`** | 99.92 % | 4 / 27 | 348 ms |
| minibrot p448 (5.2e33) | double, SA + BLA | 99.76 % | 28 / 3 | 399 ms |
| | double, plain | 99.90 % | 4 / 27 | 2,619 ms |
| | `fp32` | 86.86 % | 48 / 0 | 742 ms |
| | **`fp32x2`** | 99.86 % | 18 / 1 | 1,572 ms |

- **Accuracy: the plain double kernel's**, on every view, both entries and both backends. Vulkan gives the same
  percentages.
- **The p128 row is the CPU's error, not the GPU's.** The CPU frame uses BLA at its default tolerance (1e-6), which
  is off on 7 % of that view (#1346: `BlaTolerance` tightens it). The exact orbit sides with `fp32x2` on every pixel
  sampled.
- **Speed:** 1.6–2.7 times the plain double kernel on this card, whose fp64 runs at 1/24 of fp32. Against the double
  kernel with SA + BLA it is ahead or level to 1e15 and behind deeper (1.3–4 times slower), because the fp32 kernels
  have no SA or BLA to skip with. Cards at 1/32 or 1/64 move that line in its favour; the calibration measures it.
- **Cost against one float:** 2–4 times.
- **The LA kernel** of the fp32 route (`FF_GPU_LA_FX=1`) carries two floats in every fp32 mode (#1819): one float
  was wrong on half the pixels of a high-period minibrot, and two cost it 1.1–1.5 times the dispatch
  (`Docs/Technical/Period-Synchronised-LA-DesignPlan.md` §4.8.1).

**Hence the policy** (`MandelbrotCalculator.GpuDeepPrecisionMode`, from
`FF_GPU_PERTURB_PRECISION`; `ResolveDeepPrecision` picks the kernel):

| Mode | Behaviour |
|---|---|
| `auto` (default) | the faster of the double and the two-float kernel where the deep-route calibration measured them (#1665); else double; `fp32x2` on a device without fp64 |
| `fp32x2` | two floats per number, on any device |
| `fp32` | one float per number, on any device: the fastest, with the errors above |
| `double` | never uses fp32 |

One float per number never runs unless it is asked for. Before #2030, `auto` took it on a device without fp64, and the
calibration timed it against the double kernel.

A Vulkan session on a device with no `shaderFloat64` enables GPU deep zoom
in two-float fp32. When an fp32 kernel ran, the status bar reads `[GPU fp32x2: card]` or `[GPU fp32: card]`
(#2196: the tag names the graphics card).

`--batch` takes the same route since #1611 / #1788 (`--gpu-deep`, `FF_GPU_PERTURB_PRECISION`).

## 10. Past 1e100 — arbitrary precision (epic #1428)

*The epic is complete (2026-11-18). The close-out, with what was measured and not shipped and
the open follow-ups, is Technical/Arbitrary-Precision-DeepZoom.md §34.*

Design, slice by slice: `Docs/Technical/Arbitrary-Precision-DeepZoom.md` (C1–C11,
#1830–#1864). The short form:

- **Tier.** `QualityPreset.Unbounded` (#1861) has no zoom limit. Its iteration
  formula is the Extreme tier's formula continued: 2048 + 1024 per decade, capped at
  the 50 M explore ceiling. It has 2×2 AA and 8 TAA samples. Wheel, box and key zoom promote to it past
  1e100, as `--batch` does.
- **Centre.** The OD limbs stay the render contract. A centre with more digits than
  OD holds also carries an `ExactCentre` (a BigFloat pair, #1832). It is stamped with
  the limbs it was split into, so any writer that moves the limbs (a pan, a jitter, an
  old code path) drops it rather than leaving it stale. It is carried by the view
  state, regions (`CenterExactX` / `CenterExactY` / `CenterExactBits`), the CX / CY
  boxes, export requests and `--x` / `--y` (#1833, #1860).
- **Zoom.** Past double's range (~1.8e308) the zoom is carried as log10 with the same
  stamp rule (`FractalViewState.SetZoomLog10`, `ZoomLog`, #1836 / #1838). Regions write
  `ZoomLog10` only there; `--zoom` reads `1e500`.
- **Reference orbit.** Past `ApReferenceZoomLog10 = 110` it is built in BigFloat at the
  exact centre with `BigFloat.PrecisionForZoom` bits (log₂ zoom + 64 guard bits) and
  stored for the pixel loop (#1840). Its arrays grow as it is built and stop at a periodic
  reference's period (#1856); period detection works past 1e154 (#1854).
- **Pixels.** Double perturbation turned out exact to 1e290 (#1842). Past
  `FloatExpZoomLog10 = 290` each pixel's δ runs in floatexp (a double mantissa and a
  64-bit exponent: the Kalles Fraktaler 2+ "floatexp" number type, see the bibliography),
  with floatexp BLA and LA stages (#1845, #1847), the orbit-aware colouring path (#1849)
  and the AA jitter applied by pixel past 1e110 (#1851).
- **Separation floors** (`--qdfloorsweep`, 128 pixels):
  - QD collapses at 1e66.
  - On a sparse centre (4 QD limbs) OD never collapses: its limbs' independent
    exponents hold centre + offset exactly.
  - On a dense centre (340 digits) OD is clean to 1e132 and collapses at 1e134, so the
    BigFloat reference at 1e110 has 22 decades of margin. The OD orbit is right there too:
    2.3e-16 pixels off at 1e110, first wrong pixels at about 1e121 (`--odorbitprobe`, #1271).
  - The past-OD coordinates (exact centre at `PrecisionForZoom` + offset, and the
    floatexp deltas) stay 128 / 128 to 1e1000.
- **End-to-end check against theory** (`S1864DeepMinibrotMaskTests`, #1864).
  - The real-axis antenna minibrots next to c = −2 (periods 125 / 250 / 415, sizes
    ~1e-149 / ~1e-299 / ~1e-498) are found by Newton in BigFloat and sized by the
    atom-domain estimate.
  - Rendered through the atom-size map c = nucleus + Size·c′ with the iteration budget
    × the period, their in-set masks match the main set's at the home framing (IoU 0.94
    at all three depths).
  - With the centre rounded to OD the minibrot leaves the frame (IoU 0.10), so the exact
    centre carries the two views past OD.
- **Visual regression** (#1292) has three cases past 1e100: the Misiurewicz point at
  1e150 (past OD's dense floor) and 1e320 (past double, floatexp pixels), and the
  period-415 antenna minibrot at 1e498.
- **Not yet.** GPU kernels past their own caps (C6), and the explore tools past 1e100
  (C7): minibrot jump, the finders and auto-explore stop at 1e100.
  - *Since then:* the explore tools work past 1e100 (C7a–C7f, #1866–#1878). The opt-in
    float-exp LA GPU kernel runs to 1e290 (C6a, #1880, Arbitrary-Precision-DeepZoom.md
    §28), and past it with a float-exp pixel scale (C6b, #1882, §29). The server engine and
    the cluster's shared orbit work past 1e100 too (C6c, #1884, §30).
