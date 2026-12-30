# Performance Roadmap

Companion to `Lighting-FX-Roadmap.md` and `Fractal-Expansion-Roadmap.md`.
Tracks interactive-render performance work after the second deferred-wave
landed (GPU tonemap+bloom+edge, HDR DoF in 7 calculators).

## Status (2026-06-16)

P0–P6 + P7 infrastructure + P7a + P7b + P7c.1 + P7c.2 + P7c.3 + P7c.4 shipped
— every 3D raymarcher (Mandelbulb, Mandelbox, QJulia, QMandel, Bicomplex,
Kleinian) and both KIFS folds (Menger + Sierpinski) now have an opt-in ILGPU
GPU path with real 3-light Lambert + per-light soft shadow + DE-cone AO +
ambient + sky-tint fog AND single-scattering volumetric in-scatter
(Beer–Lambert with per-step shadow toward Light1, FBM cloud-density
modulation, cloud self-shadow, height falloff, adaptive step-count LOD) AND
one-bounce Fresnel-weighted reflection probe AND full PBR/SSS/Triplanar/
Caustics/IBL (Cook-Torrance GGX D·G·F per-light spec with per-channel F0
ramped by Metallic, Burley back-light SSS lobe per-light, procedural
triplanar texture modulating albedo pre-lighting, sky-gradient at the surface
normal blended into ambient via IblStrength, procedural caustics on
upward-facing surfaces with height falloff and Light1 shadow gating). Albedo
still rides the cheap step-hash palette (color-map GPU port remains a
separate future phase). The full P7 lift is complete — all P7c sub-phases
shipped.

| Phase | Status | Notes |
|-------|--------|-------|
| #2278 — Deep pan reuse spread over every core | ✅ shipped; signed off 2026-12-20 (GT 710 pass 16.4x; RTX 5080 inconclusive, too fast for the 60 ms floor) | A #1330 pan computes only the exposed strips, but its wholly exposed rows (a 6x4 px pan: 4 rows) fell into one block of rows (Height / (4 × cores)), so one thread computed them end to end: full / pan ≈ Height / (rows × cores), 5.8x on the 12-thread GT 710 box and 2.8x on the ~20-thread RTX 5080 box, worse with more cores. A panned frame now schedules one row per work item. GT 710 box, 480x270: pan 17-18.6 → 7.3 ms (13.4x the full frame); output byte-identical. `S1330PanReuseTests` prints the stage split |
| #2298 — CPU shallow SIMD periodicity catches every period | ✅ shipped | The shallow double-precision SIMD rows compared z with the periodicity snapshot only at the end of each doubling window (16 ... 1024 iterations), so only cycles whose period divides a power of two were caught: period-3+ interiors ran to the cap. They now compare on every iteration (Brent, as the scalar rows do); the escape and snapshot tests share one mask and branch, and the lane counter is an integer subtract, so exterior frames keep their time. i5-13420H, 960x540 (`--simdperiodicityprobe`, main → branch): period-3 bulb at cap 100k 9,878 → 3 ms, period-3 minibrot 514 → 95 ms, whole set (cap 10k) 32 → 19 ms; Spiral 1e10 117-124 → 117-122 ms, Seahorse 37-38 ms both; every output hash unchanged. `S2298SimdPeriodicityTests` |
| #2294 — Vulkan frame outputs placed per device | ✅ shipped; signed off 2026-12-20 (RTX 5080 Auto = VRAM, 0.10-0.16x host; GT 710 Auto = host) | `FF_VULKAN_MEMORY=auto` kept the frame outputs in host-cached memory (#1228, faster on a GT 710). On an RTX 5080 the shader's writes across PCIe set a ~30-40 ms floor per 7 M-pixel shallow frame (period-3 bulb, periodicity on: 209 ms host vs 6.8 ms VRAM, GPU dispatch time). Auto now times the escape-time representative frame in both layouts once per device and driver (GPU time with the copy out), keeps VRAM outputs only when ≥ 10 % faster, and stores the choice (`VulkanOutputPlacement`). GT 710: host 3.22 ms vs VRAM 4.55 ms, keeps host. `host-outputs` pins the old layout. `--vulkanplacementprobe`, `S2294VulkanOutputPlacementTests` |
| #2296 — Shallow GPU bands sized from measured throughput | ✅ shipped; RTX 5080 signed off on PR #2301 (2026-12-19) | The #1481 TDR bands (1e9 iteration-pixels each) were smaller than one wave of threads on an RTX 5080, so a frame cost bands × its slowest pixel's latency: 1.4–13.6× slower than one band. Now `ShallowBandBudget` learns a budget per device and shader: sample frames (the first 6, then 1 in 8) run a step-counting variant, steps ÷ GPU dispatch time gives a throughput that bounds the device's from below, and the budget is 100 ms of it (×4 a frame at most, never below 1e9). Other frames run the uncounted kernel, byte-identical. GT 710: every budget stays at 1e9 (2.9e8–6.3e9 steps/s), non-sample frames within noise of before. `FF_SHALLOW_ADAPTIVE=0` keeps the fixed budget. `--gpubandprobe shallow`, `--gpuperiodicityprobe speed` (prints bands and budget), `S2296ShallowBandBudgetTests`. **Calibration (follow-up, after the 5080 run):** a frame's own rate never found the budget on deep-cap exterior views: S1340's Elephant valley (3072×1728, cap 20 000) stayed latency-bound in 106 bands, 63 ms against 3.0 ms in one band. Now the first frame of a shader over 2.5e8 iteration-pixels first runs a short synthetic frame of the same shader, every pixel interior and the periodicity check off, so every pixel runs to the cap: the worst case. Its rate sets the budget directly (100 ms of it). It also lowers a heavy shader's floor so that a floor band stays under 500 ms: the GT 710's orbit colour kernel went from 1.0–1.5 s to ≤ 0.5 s worst case, at 0–6 % frame time. On the GT 710 the calibrated rates match the worst-case frames within 3 %, and calibration costs 30–115 ms once per shader. `S2296ShallowCalibrationTests`; `--gpubandprobe shallow` now times the worst case |
| #2295 — Shallow wavefront schedule tuned per device | ✅ shipped (GT 710 + RTX 5080 measured) | The shallow kernels' schedule (one thread per pixel, or the #1340 wavefront at 2^11–2^18 threads) is timed once per device + driver + kernel source on a representative frame (seahorse valley, 1080p, 1000 iterations, through the real bands) and the winner stored with the group shapes (`gpu-group-shapes.json`, slot `sp-wavefront`); the built-in 2^18 stays unless another beats it by 3 %. Since #1481's bands a GT 710 dispatch holds a few hundred thousand pixels, so 2^18 threads left each about two: its light frames ran 0.81–0.95× against one thread per pixel. Tuned (D3D11 8192, Vulkan 32768 threads, ~1 s once) the 1080p probe views run 0.91–1.98× (rabbit Julia with periodicity 0.81 → 0.91×, Burning Ship 1.15 → 1.29×). Claiming 4 or 16 pixels per atomic was slower (lanes lose coherence). The RTX 5080's 0.91× (#2295) came through #2296's bands and #2294's host outputs; in one band it ran 0.85–1.50×. Tuned, the 5080 picks 131072 threads on both backends (D3D11 0.20 ms against 0.35 ms one thread per pixel and 0.47 ms at 2^18): D3D11 1080p probe views 0.86–1.52× (seahorse 1.18–1.48×, minibrot and Phoenix with periodicity 1.52× / 1.43×); the losses are frames of about 0.1 ms (whole set 0.86×, rabbit Julia with periodicity 0.92×) and 2 % or less elsewhere. On that card the representative frame takes 0.2–0.5 ms, so near-equal candidates may swap between machines (Vulkan: 131072 0.29 ms, one thread per pixel 0.31 ms). S1340's speed check stays inconclusive there (every view under its 30 ms floor at 3072×1728). `FF_GPU_WAVEFRONT_TUNE=0` keeps the untuned 2^18; `--gpuwavefrontprobe` prints the tuning and a default column; S1340's speed claim is now about the tuned default |
| #2302 — Shallow band target from compute preemption | ✅ shipped (spike); no gain on the RTX 5080 (dispatch granularity) | A band waits for its slowest pixel, so a big frame at a high cap paid one pixel's whole run per band: on the RTX 5080 the cap-100k whole set at 3072×2304 ran 39.8 ms in 6 bands against 11.8 ms in one (3.4×). Windows starts a TDR only when the GPU can neither finish nor preempt its task within the 2 s timeout, so a device whose compute work the OS can preempt at an instruction boundary (DXGI_ADAPTER_DESC2.ComputePreemptionGranularity) gets a 1000 ms band target (half the timeout, in case the preemption does not happen); every other device keeps 100 ms. D3D11 reads its adapter; Vulkan finds the DXGI adapter by its device LUID. GT 710: DMA-buffer granularity, 100 ms, unchanged (`--gpubandprobe shallow` as before). `FF_SHALLOW_BAND_MS` sets the target on every device (10–1500); `--gpuinfo` prints each adapter's granularity and each kernel's target; `--gpubandprobe long` runs one controlled ~1.5 s dispatch where the device is instruction-preemptible. **RTX 5080 run 2026-12-20:** compute preemption at dispatch granularity (graphics: pixel), so its target stays 100 ms and nothing changes there; `long` skips both backends, `--gpubandprobe shallow` keeps its bound (each band's worst case ~100 ms, limit 200), S2302/S2296 68/68. The tails remain: cap-100k frames +2 to +32 ms against one band (whole set 39.0 / 44.5 ms D3D11 / Vulkan against 11.9 / 12.7). `FF_SHALLOW_BAND_MS` can lengthen bands by hand, at the cost of desktop stalls up to that long on all-interior frames. Overlapping and resumable bands are parked ideas (`Docs/Technical/Idea-Parking-Lot.md`) |
| #1640 — Batch fixed cost per image       | ✅ shipped | Found by rith's FF 0.7.1 benchmark (#1638; bibliography `#rith-benchmark-thread`): about half of a `--batch` image's wall time was outside the render. 4K seahorse at 6.4e5 (i5-13420H, `--gpu off`, warm), wall − render 1.25 s → 0.50 s (0.55 s with the watermark, was 1.6 s). PNG: `Engine/Imaging/ParallelPngWriter.cs` filters (Up) and deflates row strips in parallel (pigz-style sync-flush strips, Adler-32 combine, one IDAT per strip) and writes opaque frames as RGB: 710 ms → 65 ms, 8.36 → 8.02 MB, decoded pixels identical (0 of 8.3 M differ); every PNG/TIFF save uses it, live exports too. The watermark is painted before the one encode instead of decode-repaint-re-encode (opaque PNG frames; translucent and other formats keep the old route): 1.55 s → 0.13 s. `--gpu auto` opens the device only when a calculator can dispatch on it (`HeadlessGpu.KernelFactory`, `MandelbrotCalculator.CpuOnlyView`), so a deep frame without `FF_GPU_PERTURB` skips the 0.1–0.3 s open. A still image loads the region library and user-code stores only for `--region` / `--equation` (−0.18 s). `--verbose` prints the split (`timing  : pre-Main, stores, gpu setup, render, encode+write`). Left: user themes 0.18 s (121 themes, reflection JSON), process start cold ~1 s (ReadyToRun not tried) |
| #1620 — Batch relief raymarch + froxel on the GPU | ✅ shipped | Follow-up to #1611: the poster path passed no relief kernel, so every `--batch` relief traced on the CPU while the live view (Relief2DGpuRaymarch, on by default) used the GPU. `HeadlessGpu.ReliefKernel` / `FroxelKernel` are now built on the first relief frame: on Windows over the escape-time kernel's D3D11 device, context and gate (`MandelbrotGpuKernel.SharedDevice`, as live shares the renderer's), elsewhere each with a Vulkan context of its own (as live). PosterRenderer hands them to `HeightfieldRaymarch2D.Render`, so stills, video and slideshow frames all take them. GT 710 (D3D11), Seahorse view at 2000×: 1080p relief 1,222 → 296 ms, 4K 3,698 → 987 ms (no device loss; the kernel already tiles its dispatches, #1044, and drops to the CPU trace on a lost device), 1080p froxel fog 1,471 → 343 ms. GPU vs CPU trace: mean about 1 level per pixel, 4.1 % of pixels by more than 8 levels (froxel: 1.2 %); the kernel is gated against its CPU twin (`--reliefgpuraymarch`), not the full trace, and the GPU fog scatters from Light 1 only (Relief3D-Guide §7). Batch now matches live; `--relief-cpu` (new, emitted by the Command builder for Ctrl+Shift+G off) gives the CPU trace byte-identically. `S1620BatchGpuReliefTests` |
| #1621 — GPU deep kernels take the periodic reference | ✅ shipped | #1614's truncated reference (refLen = p + 1) was kept off frames the GPU deep kernels may run because it moved 94 % of a p128 GPU frame. Cause: the SA prelude allowed a skip to k = refLen, but the GPU reference buffer holds Z_0..Z_{refLen-1}, so m = refLen read past its end; a full orbit almost never reaches that k, a period-128 one (refLen 129) often does. The skip now stops at refLen − 1 (one HLSL source for D3D11 + Vulkan) and the `gpuDeepMayRun` exclusion is gone. p128 at 1.3e13: periodic vs full GPU frame 2.35 % of pixels on D3D11 (GT 710), as on the CPU (2.35 %); GPU vs CPU unchanged (5.9 %); Vulkan exact-iteration samples 39/40 either way (`S1621GpuPeriodicReferenceTests`). Speed: no change on p128 (its 3,840-step orbit is cheap); the high-period minibrots where #1614 pays off are past the GPU deep cap (1e50) |
| P0 — Buffer pooling                     | ✅ shipped | `PostPassBufferPool` + `GpuBufferPool` |
| P1 — Raymarch micro-opts                | ✅ shipped | `1L<<k` + `ExpNegSmall` Padé |
| P2 — Low-res interactive preview        | ✅ shipped | `LowResPreview` helper, 10 raymarchers (`ILowResPreviewCalculator`). Since #1373 the host uses it: a 3D camera orbit is a progressive (Fast) move, and the DynamicResolution preview stage renders the live 3D calculator at the level's scale (⅛ … ½, nearest-upscaled), then the unchanged full frame. 1080p CPU: Mandelbulb 491 ms full → 37 ms ¼ / 10 ms ⅛; Mandelbox 1530 → 366 / 94 ms; User Bulb 22 s → 1.4 s / 0.36 s |
| #1333 — Dynamic preview resolution       | ✅ shipped | The 2D progressive ladder's first stage (Mandelbrot, relief, Julibrot pair) is chosen from measured frame cost by `Engine/Rendering/DynamicResolution.cs`: half-octave levels ⅛ … full, a fixed + per-pixel cost model, a 0.75 / 1.25 × target dead band. Default target 33 ms (Control Center → Performance). GT 710 1080p: Relief 3D drag p90 87 → 33 ms at ⅛; a shallow CPU drag shows a finer first preview (12.5% of the pixels, was 6.25%) still inside the target. `--dynresprobe` |
| #1334 — GPU band pipelining            | ✅ shipped | Deep perturbation bands (both backends) are now whole 8-row thread groups. A band of, say, 4 rows used to dispatch 8 rows from its row base, so the next band's rows ran again; deep 1080p frames from maxIter ≈ 2600 up ran rows up to 8×. Vulkan bands no longer wait for each other: a UBO slice per band, one wait after band 0 for the too-slow abort (#2012: bands 0 and 1), and the readback in the last band. GT 710 960×540 seahorse 1e5, byte-identical, maxIter 1000 / 3000 / 10000: D3D11 669 / 758 / 1605 → 566 / 631 / 801 ms; Vulkan 719 / 838 / 1822 → 611 / 686 / 876 ms. `--gpubandprobe`. Frame-to-frame overlap (async kernel calls, double-buffered outputs, upload ring, Buddhabrot chunk lookahead): #1375 |
| #1339 — Thread-group shape auto-tune     | ✅ shipped | The 2D GPU kernels (D3D11 + Vulkan) no longer assume 8×8 thread groups. Each slot (SP escape time, fp64 perturbation, fp32 perturbation) times 6 shapes on its first frame, once per device + driver + kernel source. The winner is kept in `ShaderCache/gpu-group-shapes.json`; 8×8 stays unless another shape is ≥ 3% faster. Byte-identical in every shape. GT 710: SP 1080p 16×16 (D3D11) / 16×8 (Vulkan), −11% / −13%; fp32 perturbation 16×8, −14% / −12%; fp64 perturbation keeps 8×8 (every other shape is slower). One-time pause 0.3–0.6 s per slot, ~2 s for fp64 perturbation on this weak-fp64 card. `FF_GPU_GROUP_SHAPE`, `--gpugroupshapeprobe`. The relief / froxel raymarchers: #1377 |
| #1377 — Group shapes for relief / froxel | ✅ shipped | The froxel passes get their own slots (`froxel-integrate`, `froxel-composite`), tuned on a fixed relief + froxel frame and timed per pass with GPU timestamps. GT 710 at 1280×720: composite 32×4 on D3D11 −26% (3.05 → 2.27 ms), 16×16 on Vulkan −10%; integrate keeps 8×8. One-time pause ~0.9 s. The relief raymarch (`relief`) is opt-in (`FF_GPU_GROUP_SHAPE=relief=auto`): on the GT 710, 8×8 wins and every other shape is 1.2–6× slower, while tuning compiles the big relief shader once per candidate (FXC ~3 min each, a 15-minute first frame; Vulkan 38 s). Relief tiles are now whole groups of the shape in force. Byte-identical in every shape (colour, AOV, froxel). `--gpugroupshapeprobe [relief | relief=WxH]` |
| #1343 — Solid-region skipping (Mariani–Silver) | ✅ shipped | Opt-in Mandelbrot parameter (Fractal params → Speed → "Skip solid in-set regions", `--param SolidRegionSkip=true` via the region snapshot; off by default, byte-identical). CPU paths (shallow SIMD and deep perturbation, `MandelbrotCalculator.SolidRegions.cs`): masked passes (the #1344 pixel mask) compute a 64-px grid of tile borders; a tile whose border is in-set with identical per-pixel data is filled by copying it, a tile with no in-set border pixel computes its interior, others split down to 16 px. Whole-frame passes (post-process themes, interior alpha) run once on the finished frame; a position-coloured interior (multiplier, atoms) never fills wrongly. 960×540 (`--solidregionprobe`): parabolic cusp at 1e5 7.7 s → 0.9 s (8.7×), period-3 minibrot 2.4×, deep interiors 4–7×; views whose interior is the main cardioid (already free on the shallow path) 0.54–0.89×. Not exact: an escaping filament thinner than a pixel can be filled (0–49 px of 518k per probe view; 0.005 % over 12 random boundary views). **#1394 Auto** (on by default with the skip, "Only where it pays", `--param SolidRegionAuto=false` forces): the grid rows are computed first; a frame where under 4 % of their pixels lie in runs of ≥ 32 in-set pixels outside the main cardioid / period-2 bulb (those cost nothing on the shallow path) is computed whole in a second pass. 16 probe views at 960×540 and 1920×1080: every view the forced skip slowed down measured 0.4–2.6 % (whole set, seahorse / elephant valley, a satellite bulb, a small minibrot) and Auto now renders them at 0.90–0.97× instead of 0.56–0.96×; every view it sped up measured ≥ 5.7 % and keeps its gain (1080p: period-3 minibrot 3.4×, parabolic cusp 9.5×, a minibrot interior 12.6×, a minibrot filling 7 % of the frame 1.3×). Also no pixel is computed twice: a SIMD pass computes whole 4/8-lane batches, so a 1-px grid column leaves its batch neighbours computed and later passes skip them; a fill must agree with every computed pixel inside the tile (Siegel cardioid edge, 960×540: wrong fills 49 → 15). **#1394 part 2 — Julia / Multibrot** (`EscapeTimeCalculator`, the same option and Auto): the subdivision moved to `SolidRegionSubdivision.cs`, shared through `ISolidRegionTarget`; the escape-time SIMD and scalar cores take the pixel mask. Safe for these two because the not-yet-escaped set after N steps, ∩ₖ<N { \|Pₖ\| < R } with Pₖ a polynomial in the pixel coordinate, has no holes (maximum modulus); Burning Ship, Tricorn, Phoenix, Magnet, Glynn and Spider stay off, as do the domain warp and a per-row cap. Neither family has a closed-form in-set test, so every inside pixel costs the cap. 960×540 CPU (Auto): Julia rabbit 1.2–1.3× (5000 iterations 1.5×), rabbit zoomed to its inside 3.7×, basilica 1.6×, San Marco 2.3×, Siegel disk 1.5× (14 wrong px), Multibrot d = 3 2.2×, d = 4 2.5×, d = 8 (scalar) 3.7×, a frame inside a d = 3 bulb 10.8×; Julia sets with no inside (dendrite, dust, the default constant) are declined at 0.95–0.98×; no pixel is computed twice (scalar core included). **#1394 part 1 — the GPU** (D3D11 and Vulkan, shallow and deep kernels): a pixel mask (`GpuPixelMask`, the kernels' `gMask` SRV t15; header word 0 = no mask) is checked once per pixel before its loop, a masked dispatch writes and reads back only the marked pixels (same shader, same bytes), so the GPU frames subdivide like CPU ones. A sparse pass runs the wavefront schedule and bands sized by their marked pixels (a deep band lasts as long as its slowest pixel: 68 one-group bands made 3.5 % of a 50 000-iteration frame cost a fifth of it). The colour kernel now writes zeros for an in-set pixel's final z / dz (the CPU writeback's), not the orbit's last z, which kept every tile border of a GPU-coloured frame mixed. Auto on a GPU frame: the whole grid in one probe pass; deep subdivides at ≥ 10 % costly share; the shallow kernel with its periodicity check on (#1342, which settles most interiors) is computed whole with no probe (1.0×), forced still subdivides it. GT 710, 960×540 (`FF_SOLID_GPU=1 --solidregionprobe`), exact on every view (0 px differ), Auto: a deep minibrot framed wider and wider 18 % costly 1.26×, 42 % 1.9×, 82 % 3.7× (17.3 s → 4.6 s), deep frames all inside 1.7–2.0×; deep views with little or no interior declined at 0.77–0.92× (the probe pass); shallow frames 0.95–1.19× (computed whole), forced 0.46–1.8× (all-interior frames 1.5–1.8×). **#1394 part 4 — pan frames** (#1330 pan reuse): a panned deep frame subdivides its exposed strips (`ISolidRegionTarget.SolidRegions`, `MandelbrotCalculator.PanExposed`): each strip at least 128 px each way gets its own 64-px grid, its outer lines on the kept pixels beside it (already computed, free), and fills stay inside the strip; a narrower strip is computed whole as before. Auto measures the strips' own rows. `FF_SOLID_CASES=pan --solidregionprobe` (the pan alone, best of 5, 0 px differ on every case): 1080p, a third / quarter of the frame exposed on a period-3 minibrot, 1.57–1.74× (282 → 173 ms); a deep minibrot interior at 1e14, already cheap with the #1802 periodicity check, 1.0–1.3×; strips of exterior declined at 0.93–1.01×. Remaining: the generated (CalculatorGen) families → follow-up; **#1811 — the generated (CalculatorGen) polynomials** Z²–Z⁵: the template asks a `FrameMask` which pixels to compute, in its scalar, AVX2, double-double, quad-double and perturbation-engine paths, and offers itself for the fill only where the step is a polynomial in z and c (`AstHelpers.IsPolynomialInZAndC`). A frame rendered in several passes keeps one reference orbit (`PerturbationEngine.FrameReference`, also the deep Julia / Multibrot frames). `--solidregionprobe` with `FF_SOLID_CASES=generated`, Auto: deep views inside the set 22–31× at 960×540; the whole set 0.91–1.05× there and 1.06–1.20× at 1920×1080, a period-3 minibrot 1.5× / 2.2× (#1979 already stops most in-set pixels early). `FF_SOLID_CASES=replay` replays full renders through the fill, 60 boundary views per family: escaping pixels among the filled ones 0.0021 % (Z²), 0.0026 % (Z³), 0.0025 % (Tricorn), 0.0227 % (Burning Ship, up to 252 px in a frame). Burning Ship and Tricorn stay off: their iterates are not polynomials in c, so nothing rules holes out. Known gap: #2369 (Auto can pick the fill on Julia sets whose inside is cheap) |
| #1338 — Learned denoiser (Intel Open Image Denoise) | ✅ shipped | Opt-in (Lighting & FX → "Denoise (Intel OIDN)", `--oidn`, carried by `--lighting-preset`; off by default, byte-identical). The OIDN 2.5.1 runtime is never bundled: Control Center → System → "Denoiser (Intel OIDN)…" downloads the official release, checks its pinned SHA-256 and keeps only the CPU runtime + licences in the user data folder (`Engine/Imaging/OidnInstaller.cs`); `OidnDenoiser` loads it at runtime (function pointers, CPU device) and a missing runtime renders as off (the batch warns). Applied colour-only to the finished frame of every 3D family (CPU and GPU route, `ScreenSpacePost.FinishFrame3D`; not low-res drag previews, not AOV views) and of the relief raymarch (replacing À-Trous / SVGF). Measured (`--oidnprobe`, 320×180, PSNR vs reference): 3D 1 spp vs 16 spp +1.4–4.7 dB (À-Trous: −4.8…+3.4), thin-lens DoF 4 vs 64 taps +0.8 dB and visually close (À-Trous −1.6), relief ss1 +0.8 dB; OIDN beats À-Trous on every case but a Buddhabrot tie. Albedo + normal guides made it worse (1 spp guides carry the same aliasing). Visually it softens fine fractal colour detail (step-count colouring reads as noise). Buddhabrot: tested, not shipped — it invents filament structure. Cost ~0.1 s at 640×360, ~1 s at 1080p (CPU). **#1392 live cost:** the live view no longer waits for it — a settled frame is shown raw at once and the denoise runs in the background (`Engine/Imaging/OidnAsync.cs`), then the exact synchronous result swaps in (matched by frame content; a newer frame or drag cancels it through OIDN's progress monitor, which lets go ~150 ms after the cancel). 1080p CPU (`--oidnprobe live`): Mandelbulb on screen at 0.52 s instead of 1.34 s, KIFS 0.67 s instead of 3.76 s, Mandelbox 4.4 s instead of 7.4 s; the denoised frame arrives when the synchronous pass would have shown it. Synchronous still: batch / export, video and slideshow runs, live recording, true stereo, supersampled 3D (each sample is denoised before the average), the debug HUD. **#1470 quality:** `--oidn-quality` / Lighting & FX ▸ Denoise ▸ Quality (Default, Fast, Balanced, High); Default is byte-identical. Measured on 12 threads: Fast 67 ms against 124 ms at 640×360 and 570 ms against 1118 ms at 1080p, −1.1…+0.1 dB on the 3D and relief cases; Balanced and High give Default's exact pixels on the CPU. Remaining: GPU devices, colour softening |
| #1336 — Distance-field cache for 3D camera moves | ✅ shipped | Opt-in (Control Center → Performance → "Distance-field cache for 3D camera moves", off by default). KIFS and User Bulb (CPU raymarch): the DE is baked once per fractal into a sparse brick volume (`Engine/Rendering/Lighting/DistanceFieldCache.cs`) on background threads below normal priority — a probe pass shrinks the bounding cube to the surface, a coarse grid of 8³-voxel cells stores corner DE values, cells the DE cannot reach the hit threshold in (judged by the DE gradient over the 4×4×4 corners around the cell, so loose DEs like User Bulb's 0.5·r/dr are not all "near", and a feature centred in a cell is not lost) read the trilinear corners, the rest get bricks of trilinear samples, nearest the camera first (a cell without its brick yet reads the true DE, so the cache is usable from the coarse grid on). The voxel follows the view (64–512 across the cube, ≤ 1.5 px at the subject; unused beyond 4 px). While only the camera moves the frames march, shade and shadow on the field; when the view settles the host renders one frame on the true DE, exactly the option-off frame. Batch / export never install the cache (output unchanged). 480×270 (`--distancefieldprobe`, orbit, default lighting): User Bulb z^8 (numerical DE) 444 → 29 ms (15×), KIFS Menger / Octahedron 1.5×, MandelboxRot 3.8×; the bake (background) takes 0.07–0.65 s for KIFS and ~3 s for User Bulb. Features thinner than a voxel can vanish from the preview. The other CPU families and the GPU paths → #1390 (parts 1 + 4 below) |
| #1390 — Distance-field cache: more families, level from hits | 🟡 parts 1 + 4 shipped | **Families:** every CPU 3D family was wired and measured (`--distancefieldprobe`, 480×270, orbit). The field pays on **Mandelbulb** (120 → 40 ms, 3.0×, preview error 3.8 levels) and **Mandelbox** (328 → 66 ms, 5.0×), which now march it (`FieldOrDe<TDe>`: the field while one is acquired, the family DE otherwise — the same frame without a cache). The other six stay on their DE: Quaternion Julia / Mandelbrot and Bicomplex gain nothing (0.98–1.05×: the DE costs what a field sample does), Coquaternion and the Julibrot volume get slower (0.78× / 0.68×), and Kleinian is slower and wrong (0.36×, error 70: its limit set is detail at every scale, mostly thinner than a voxel, so rays pass through — part 3). **Level (part 4):** the voxel level comes from the nearer quartile of the previous frame's hit distances (every 8th pixel of every 8th row; Mandelbulb, Mandelbox, KIFS report them), not the distance to the cube centre: Mandelbulb level 7 → 8 (error 5.3 → 3.8), Mandelbox error 26 → 23, KIFS MandelboxRot 34 → 28; the remaining Mandelbox error is pixel-scale surface noise. Open: part 2 (GPU kernels), part 3 (sub-voxel features) |
| #1337 — Temporal 3D AO / soft shadows     | ✅ shipped | Opt-in (Control Center → Performance → "Temporal 3D lighting", off by default). While a 3D view moves, the CPU raymarch path (`ShadingPipeline.Shade`, the ten CPU families and the relief preview) recomputes each pixel's AO and soft shadows only every 4th frame (an ordered-dither slot) and otherwise takes them from the previous frame: the hit is projected into the previous camera and the nearest of the four samples around it is reused when the point its values were computed at is within a pixel and its normal agrees, never older than 4 frames (`Engine/Rendering/Lighting/TemporalLighting.cs`). AO and shadows are deterministic and view-independent, so this is amortisation, not noisy accumulation. When the view settles the host renders one more frame without reuse: exactly the full frame. Batch / export never install the cache (output unchanged). 480×270 (`--temporallightingprobe`), a slow dolly + pan: moving frames 1.01–1.25× faster with AO 5 + one light's shadows, 1.20–1.55× with AO 8 + three lights × 64 steps; error mean 0.1–0.65 levels, 0–1.5% of pixels > 8 levels (fractal AO / shadows change from one pixel to the next, which bounds reuse and accuracy). The GPU 3D kernels and the GPU relief kernels → #1388 |
| #1340 — Wavefront GPU scheduling         | ✅ shipped | The SP escape-time kernel and the deep fp64 perturbation kernels (plain and SA / BLA; D3D11 + Vulkan) can run as persistent threads: a fixed number of threads pull pixels from an atomic counter and iterate them 32 steps (or loop trips) at a time, so a lane whose pixel finished takes the next one instead of idling until its warp's slowest pixel is done. Both schedules are one compiled shader (a cbuffer flag), so the output is bit-identical. SP: on by default; GT 710 1080p D3D11 1.0–1.1× on uniform views (whole set, filled Julia), 1.5–1.7× seahorse valley, 1.6× / 3.4× elephant valley (periodicity off / on), 1.9–2.0× minibrot and Phoenix; Vulkan 1024×576 1.1–3.7×. Deep: a refill re-runs the SA skip search lane by lane, so balanced frames run up to ~15% slower; by default (Auto) the next GPU deep frame takes the wavefront schedule only when this one's warp waste (Σ over 8×8 tiles of 64 · max iteration / Σ iterations) is ≥ 1.4: the "Marina" preset (2.24) 1.72×, every losing preset ≤ 1.24. `FF_GPU_WAVEFRONT=0`, `FF_GPU_WAVEFRONT_PERTURB=0/1`, `--gpuwavefrontprobe [deep]`. Not yet: the orbit-colour, float-exp / fp32 and deep orbit kernels (#1384); wave-intrinsic refills for the deep kernels (#1385); Auto's first frame and other GPUs (#1386) |
| #1384 — Wavefront for the other kernels | ✅ shipped | The wavefront (persistent-thread) schedule of #1340 now covers the shallow orbit colour kernel, the deep orbit kernel (`CSPerturbOrbit`) and the fp32 deep kernels (`CSPerturbFX` / `CSPerturbF32`, the default deep path without fp64), on D3D11 and Vulkan: one compiled shader each with a `gWave` flag, per-band counters, orbit accumulators restarted at each pixel a lane takes; bit-identical. The orbit colour kernel follows the shallow default (on); the deep ones follow Auto (the warp waste). GT 710, D3D11: orbit colour 960×540 1.13–6.1× (elephant valley 612 → 101 ms, period-3 minibrot 2.5×); deep orbit 480×270 Marina 1.47×, fp32 Marina 1.33×; balanced views run one thread per pixel. `--gpuwavefrontprobe orbit` / `deepkernels` |
| #1386 — Wavefront Auto: seed the first frame | 🟡 part 1 shipped | A first deep frame of a view used to run one thread per pixel (no warp waste to go on). Now a GPU deep drag preview seeds the full-resolution frame's Auto choice for free, and opt-in (`FF_GPU_WAVEFRONT_SEED=1`) a first frame, a jump or a batch still runs a ¼-resolution seed dispatch first (same orbit, SA, BLA). A low-res frame's own warp waste overstates the full frame's, and at the full frame's tile footprint it understates it; the estimate is their geometric mean, which made the right call on all 8 shipped deep presets (GT 710, 1080p; Marina 2.14 full → 1.74 estimated, Deep Mini 1.14 → 1.23). Seeded first frame: Marina 14.0 → 8.5 s (1.65×), the other 7 presets 0.88–0.95× (the seed costs 5–12%), hence opt-in. Output bit-identical. Part 2 (constants on other vendors) open. `--gpuwavefrontprobe deep` |
| #1341 — Persisted Vulkan pipeline cache   | ✅ shipped | The compute, relief and froxel Vulkan kernels each keep a `VkPipelineCache` on disk next to the SPIR-V blobs (#456 already cached the SPIR-V). It is loaded at kernel creation and saved after every new pipeline. A file passes to the driver only if its SHA-256 envelope and Vulkan header (vendor, device, pipelineCacheUUID) match this device; anything else starts empty. GT 710 (NVIDIA, whose driver keeps its own disk cache), time in `vkCreateComputePipelines` per session: compute 12 pipelines 13 → 5.5 ms, relief 40 → 15 ms, froxel 3.1 → 1.2 ms. Expect more on drivers without their own cache (Mesa / AMD / Intel on Linux). `FF_VK_PIPELINE_CACHE=0`, `--vkpipelinecacheprobe` |
| #1344 — Adaptive anti-aliasing           | ✅ shipped | Mandelbrot (`Engine/Rendering/Supersampling.cs`, `MandelbrotCalculator.PixelMask`). The quality preset's sub-pixel AA takes its extra samples only for pixels next to the set boundary or a colour step above a threshold, in a spread-out order, each until its mean settles. Unmarked pixels keep the one-sample colour; a marked pixel that takes every sample is exactly the full-supersample colour. Off by default (`FractalParameters.AdaptiveAa`; Control Center Mandelbrot params; `--param AdaptiveAa=true`). 640×360 CPU at the defaults (threshold 12, tolerance 1.5): deep spiral 1e14 2×2 490 → 29 ms, 4×4 7.6 s → 0.27 s; minibrot 3–4×; shallow views 1.1–1.7×; mean error vs full ≤ 0.21 levels, p99 ≤ 2. `--adaptiveaaprobe`. The same change moved MSAA into Engine, so `--batch` and export now anti-alias High / Ultra / Extreme like the live view (they skipped it). Their TAA too since #1380: a batch / exported still runs the same temporal samples the live view settles with, through the shared accumulator (`--no-taa` skips them; video / scene frames stay MSAA-only); **#1382 (3D):** the ten 3D raymarchers take it too (`IAdaptiveAaCalculator`: the CPU march honours a pixel mask; the mask is the colour test alone, silhouettes being colour steps), with the same Fractal params → Anti-aliasing controls and `--param AdaptiveAa=true`. Only while every pass of the frame is per-pixel (`ScreenSpacePost.PixelLocal3D`: no SSAO, bloom, lens, edge ink, screen-space DoF, froxel fog, OIDN, debug HUD, depth stereo, temporal-lighting / distance-field cache) — otherwise full supersampling as before; tone mapping and thin-lens DoF are per-pixel. 640×360 CPU, default lighting (`--adaptiveaaprobe`): 2×2 1.3–5.5×, 4×4 1.6–10× (Kleinian 10×, User Bulb 37.6 → 10.1 s), mean error ≤ 0.32 levels; **#1382 (2D):** the other 2D families take it too — `EscapeTimeCalculator` (Julia, Burning Ship, Tricorn, Multibrot, Phoenix, Magnet 1 / 2, Glynn, Spider: the #1394 pixel mask of its SIMD and scalar cores, the shallow GPU kernel's mask where it has one), Newton / Nova, Halley, Secant, the transcendental Julia sets, Lyapunov and user equations (each computes a pixel from its own coordinate, so a masked frame is exact). The mask is the set boundary (where the family has escape counts) plus the colour test; a masked sample does not subdivide (#1394). Same Fractal params → Anti-aliasing controls, region snapshot and `--param AdaptiveAa=true`. 640×360 CPU (`--adaptiveaaprobe`, `FF_AA_CASES=2d`): 2×2 1.1–13.6×, 4×4 1.1–21.6× (Multibrot 7 10.3 s → 0.49 s, user equation 2.9 s → 0.13 s, Magnet 2 1.24 s → 57 ms; the default Julia dust 1.1×, a Lyapunov view with 96 % of its pixels marked 1.0×), mean error ≤ 0.30 levels, p99 ≤ 3; adaptive contrast used to discard the AA, fixed in #1381 (every sample is equalised with the CDF of the unjittered sample, then averaged; live MSAA + TAA, `--batch` and export); **#1814:** also the generated families and Compile & Load equations (`IGeneratedCalculator`, `FrameMask`), Teardrop, Sandbox, Precision Field, Chaotic Billiard, Slit Cascade, Talbot Carpet, Julibrot Pair and the Black Hole + Ring fates. Views that read the whole frame report `MaskExact` false and are sampled in full (photon detections, domain contour lines, the Talbot slice overlay, LIC, split height, joint equalisation, basin fields, solid blocks). 640×360 CPU, default settings (`FF_AA_CASES=rest`), 2×2 / 4×4: generated Z² 2.2× / 3.1×, generated Burning Ship 2.0× / 2.1×, Teardrop 3.3× / 5.0×, Sandbox 6.2× / 7.6×, Precision Field 1.4× / 1.5×, billiard 3.5× / 3.5×, Julibrot Pair 8.6× / 19×; Slit Cascade 1.2× / 0.8× and Talbot 0.8× / 0.8×, whose pictures change at nearly every pixel. Mean error ≤ 0.12 levels, except Precision Field 0.66 and Julibrot Pair 0.83 (4×4): filaments thinner than a pixel, inside black areas, are not seen by the neighbour test. Not covered, because a pixel is not computed on its own there: Logistic, Attractor, Buddhabrots, Flame, IFS, L-System, Apollonian, Indra's Pearls, Billiard Rays, Microlensing, Cosmic Web, Math Plane |
| P3 — `IDistanceEstimator` struct generic| ✅ shipped | Generic `Shade<TDe>` + 5 concrete DE structs (Mandelbulb, Mandelbox, QJulia, QMandel, Bicomplex, Kleinian). KIFS + UserBulb still route through `DelegateDeAdapter`; complex closures, lower-priority follow-up |
| P4 — Adaptive volumetric LOD            | ✅ shipped | `VolumeStepsFalloff` knob (default 0.5) |
| P5 — Bloom blur SIMD                    | ✅ shipped | Vector&lt;float&gt; horizontal + vertical interior pass; scalar edge tails |
| P6 — Bundle GPU dispatch single sync    | ✅ shipped | `ScreenSpacePost.BeginGpuFrame` / `EndGpuFrame` + shared device color buffer across SSAO/tonemap/edge |
| P7 infrastructure                        | ✅ shipped | `GpuRaymarchParams`, `GpuAcceleratorHost` (singleton ILGPU context+accelerator), `GpuKernelUtils` (BuildPrimaryRay / SphereClip / LambertShade / CheapPalette), `LightingFxData.UseGpuRender` flag (default off) |
| P7a — Mandelbulb / Mandelbox / Menger GPU | ✅ shipped | `MandelbulbGpuCalculator` + `MandelboxGpuCalculator` + `MengerGpuCalculator` (KIFS Menger fold; Sierpinski still CPU). Cheap-palette shading on the GPU branch — SSAO/tonemap/bloom/shadow/AO/edge/DoF/volumetric drop silently when `UseGpuRender` is on; P7c lifts those |
| P7b — QJulia / QMandel / Bicomplex / Kleinian / KIFS-Sierpinski GPU | ✅ shipped | `QJuliaGpuCalculator` + `QMandelGpuCalculator` + `BicomplexGpuCalculator` + `KleinianGpuCalculator` (fixed 4-sphere tetrahedral preset, centres packed scalar-by-scalar) + `SierpinskiGpuCalculator` (sibling to Menger; KifsCalculator dispatches by fold). Same cheap-palette shading as P7a — P7c lifts the full pipeline |
| P7c.1 — GPU shading: 3-light + shadow + AO + fog | ✅ shipped | `GpuShadingParams` + `GpuKernelUtils.ComposePixel/CheapAlbedo/SkyGradient`. All 7 P7-pattern kernels (Mandelbulb / Mandelbox / Menger / Sierpinski / QJulia / QMandel / Bicomplex / Kleinian) carry per-fractal inline `SoftShadow` + DE-cone AO loops calling the local DE — ILGPU can't take a generic DE struct at `LoadAutoGroupedStreamKernel` level. Cheap-palette albedo. Scalar exp-fog (volumetric ships in P7c.2) |
| P7c.2 — GPU volumetric in-scatter         | ✅ shipped | `GpuShadingParams` extended with VolumeSteps + FogHeightFalloff + VolumeNoise* + VolumeSelfShadow* + VolumeStepsFalloff + SceneTime. `GpuKernelUtils` gains kernel-side Hash3D / ValueNoise3D / FbmCloud3D / VolumetricDensityMul / CloudSelfShadow / ExpNegSmall + ComposeSurfaceNoFog / ApplyScalarFog / PackBgra. All 8 P7-pattern kernels run the per-pixel volume march inline (per-step SoftShadow toward Light1 calls each fractal's own DE) and pick volumetric vs scalar exp-fog by `VolumeSteps > 0`. Unlocks 12b-volumetric on GPU |
| P7c.3 — GPU reflection (secondary ray)    | ✅ shipped | `GpuShadingParams` extended with ReflectStrength + ReflectSteps + ReflectMaxDist + Metallic (mirrors `LightingFxData.ReflectionStrength/ReflectionSteps/Metallic`). `GpuKernelUtils` gains kernel-side Reflect3D + FresnelMix (Schlick F0=0.04+0.96·metallic) + ReflectShade (sky-tint env proxy with exp(-tR·0.15) hit attenuation — HDRI IBL is GPU-blocked until P7c.4). All 8 P7-pattern kernels run a per-pixel reflect-march inline against the local fractal DE (ILGPU can't take a generic DE through `LoadAutoGroupedStreamKernel`, same reason as P7c.1 SoftShadow + P7c.2 volumetric). Reflection block sits between surface compose and the volumetric/scalar-fog branch so god-rays cover the reflection. ReflectStrength==0 → bit-identical legacy. Unlocks 16b |
| P7c.4 — GPU PBR/SSS/IBL/triplanar/caustics | ✅ shipped | `GpuShadingParams` extended with Roughness + SpecularStrength + SubSurfaceStrength + TriplanarKind + TriplanarScale + TriplanarStrength + TriplanarTint + IblStrength + CausticsStrength + CausticsFloorY + CausticsScale + CausticsColor + CausticsAnimSpeed (mirrors the matching `LightingFxData` fields). `GpuKernelUtils` gains kernel-side `GgxSpecLight` (Cook-Torrance D·G·F per directional light, per-channel F0=0.04+(albedo-0.04)·Metallic), `BurleySssLight` (distortion=0.3 / power=4 back-light lobe), `TriplanarSample2D` (Wood / Marble / Rock / Checker procedurals indexed by int kind), `ApplyTriplanar` (squared-normal-weighted projection blend), `EvaluateCaustics` (mirrors the CPU two-sin-cascade ⁶ pattern), and `ComposeSurfacePbr` — the new full-pipeline composer that walks triplanar → 3-light diffuse + GGX spec + Burley SSS → AO → IBL ambient blend → metal-suppress-diffuse → albedo multiply → caustics. All 8 P7-pattern kernels swapped their `ComposeSurfaceNoFog` call for `ComposeSurfacePbr`. All P7c.4 knobs default-zero — bit-identical legacy when off. Cheap-palette albedo still feeds the PBR layer; per-pixel color-map GPU port stays a separate future phase. HDRI env sampling stays GPU-blocked — sky-gradient at the surface normal is the same MVP fallback the CPU pipe uses |
| P7c.5 — GPU post stack + colour-map albedo (#1172) | ✅ shipped | The 8 ILGPU kernels emit the CPU Shade's depth / normal / pre-clamp HDR G-buffers and the calculators run `ScreenSpacePost.ApplyPost3D` (SSAO, froxel, screen DoF, tonemap + bloom, edge ink; through `GpuPostKernels` when `UseGpuPost`). The step-hash albedo is replaced by `GpuAlbedoLut` (the active colour map baked over the CPU smooth axis, 9x9 normal grid for normal-dependent themes) sampled by `GpuKernelUtils.SurfaceAlbedo`. GPU vs CPU mean drift 0.03-1.3 (was 2.7-79). Thin-lens + tonemap moved to the GPU in #1181 |
| P7c.6 — GPU HDRI environment (#1173-B) | ✅ shipped | The HDRI that P7c.3/P7c.4 left GPU-blocked: `GpuHdriEnv` resolves the frame's HDRI exactly as `ShadingPipeline.SkyColorHdri` does and uploads relief's flattened `ReliefHdriBuffer` (cached per image); `GpuKernelUtils.SampleHdri` is a line-for-line twin of `ReliefHdriBuffer.Sample` (equirect, roughness² mip, bilinear u-wrap / v-clamp). `MissColor`, the IBL ambient in `ComposeSurfacePbr` and `ReflectShade` route through it; the Solid-sky env ambient (flat top colour) is mirrored too. Gradient scenes byte-identical. Per-frame upload like the other LUTs (device residency is #1181) |

Current state — frame budget at 1920×1080 on a representative scene
(Mandelbulb, key+fill light, SSAO 16 samples, soft shadow 24 steps, AO
on, bloom on):

| Stage                                  | Approx CPU cost | Notes |
|----------------------------------------|-----------------|-------|
| Primary raymarch (`Calculate` + Shade) | 80–95 %         | DE-bound; `double` math; delegate-dispatched DE |
| `ApplyToneMapBloom` (CPU path)         | 3–8 %           | GPU path roughly 0.5–1 ms |
| `ApplyHdrDof` (CPU)                    | 0–4 %           | Only when DoF aperture > 0 |
| `ApplySsao` (CPU)                      | 1–3 %           | GPU path ~0.3 ms |
| `ApplyEdgeInk`                         | <1 %            | GPU path negligible |
| `ApplyLensPost`                        | <1 %            | One full-res snapshot clone per frame |

After GPU tonemap+bloom landed, the raymarch is the dominant cost on every
non-trivial 3D scene. Post-pass work is no longer the bottleneck; raymarch
+ DE delegate dispatch is.

---

## Phase ordering (ascending lift, descending impact)

1. **P0** — Buffer pooling (post-pass scratch + GPU device buffers)
2. **P1** — Cheap raymarch micro-opts (`Math.Pow(2,k)`, `Math.Exp` approx)
3. **P2** — Resolution-scaled interactive preview in 6 raymarchers
4. **P3** — `IDistanceEstimator` struct generic — devirtualize DE inner loops
5. **P4** — Adaptive volumetric LOD (step count by depth)
6. **P5** — Bloom blur SIMD
7. **P6** — Bundle GPU dispatch into single device sync
8. **P7** — **DE-GPU port** (the big one — unblocks 12b-volumetric, 16b, 20b)

---

## P0 — Buffer pooling

**Current state.** `BuildBloomPyramid` allocates 4× `float[3*n]` per frame
(emissive, two mip levels, output buffer). `ApplyHdrDof` allocates 3×
more for the skewed-blur passes plus one CoC buffer. `ApplyLensPost` and
byte `ApplyDof` clone the entire `ColorBuffer`. At 1920×1080 that's
~150 MB of fresh allocation every frame.

`GpuPostKernels.TryApplySsao` / `TryApplyToneMapBloom` / `TryApplyEdgeInk`
each call `_acc.Allocate1D` 3–7× per dispatch. CUDA's allocator is fast
but not free; OpenCL/Velocity allocators are ~10× slower.

**Why.** GC stutter at interactive framerates. Visible as periodic frame
hitches under heavy effect stacks. Also wastes ~3× memory bandwidth
reading/writing freshly-zeroed pages.

**Scope.**

1. Add `Engine/Rendering/Lighting/PostPassBufferPool.cs`:
   - `ThreadStatic` pool keyed by `(byteSize, kind)`.
   - `Rent(int n3)` returns `float[]`; `Return(float[])` reclaims.
   - Bound pool size to 4 buffers per size class so resolution changes
     don't permanently retain old buffers.
2. Replace `new float[3 * n]` sites in `ScreenSpacePost.cs` with
   `using var buf = PostPassBufferPool.RentScope(3 * n)` (struct that
   returns on dispose).
3. GPU side: add `GpuBufferPool` in `GpuPostKernels.cs` keyed by
   `(typeSize, elementCount)`. Rent on dispatch, return on
   `Synchronize`. Survives one frame inside the pool, recycled next.

**Touch points.** `Engine/Rendering/Lighting/ScreenSpacePost.cs`,
`Engine/Rendering/Lighting/GpuPostKernels.cs`. New file
`PostPassBufferPool.cs`.

**Risk.** Pool retains memory across resolution changes — bound the pool
size and clear on `ClearGBuffer` to avoid leak on resize.

**Expected win.** Eliminates ~150 MB/frame GC pressure; smooths
interactive frametimes by 5–15 % under heavy effect stacks.

---

## P1 — Raymarch micro-opts

**Current state.**

- `ShadingPipeline.cs:169` and `:390`:
  `double d = i.Epsilon * Math.Pow(2, k);` in DE-cone AO. Called
  `AoSamples` times per pixel. `Math.Pow(2, k)` is ~25 ns on x64;
  `1 << k` cast to double is ~1 ns.
- `ShadingPipeline.cs:236` and `:578`: `T *= Math.Exp(-density * stepSize)`
  in volumetric in-scatter. Called `VolumeSteps` times per pixel.
  `Math.Exp` is ~15 ns; a Padé approximation valid for small arguments
  is ~3 ns.

**Why.** Hot inner loops. At 1920×1080 with AO=8 + Volume=32, that's
8M `Math.Pow` calls + 32M `Math.Exp` calls per frame.

**Scope.**

1. Replace `Math.Pow(2, k)` with `(double)(1 << k)` in both AO sites.
2. Introduce `ExpNegSmall(x)` static helper using Padé (2,2) approx for
   `x ∈ [0, 0.5]`, fall back to `Math.Exp` outside. Call site:
   ```
   double a = density * stepSize;
   T *= a < 0.5 ? ExpNegSmall(a) : Math.Exp(-a);
   ```

**Touch points.** `Engine/Rendering/Lighting/ShadingPipeline.cs`.

**Risk.** Visual divergence at extreme densities. Padé(2,2) accuracy
~1e-4 in the valid range — well below visible.

**Expected win.** 2–5 % on AO-heavy scenes, 8–15 % on volumetric-heavy
scenes.

---

## P2 — Resolution-scaled interactive preview

**Current state.** `UserBulbCalculator` already implements a low-res
preview path (`lowRes` branch in `Calculate`, renders at half-res then
upscales). The other six 3D raymarchers (Mandelbulb, Mandelbox, KIFS,
QJulia, QMandel, Bicomplex, Kleinian) render at full resolution
unconditionally.

**Why.** Interactive UI (rotate / pan / zoom) needs sub-100 ms
frametimes for smooth navigation. At 1920×1080 a Mandelbulb full-res
render is 200–500 ms on a 16-core CPU. Half-res preview cuts that to
50–125 ms with no perceptible quality loss during motion.

**Scope.**

1. Extract `UserBulbCalculator`'s low-res render → upscale pattern into
   `Engine/Rendering/LowResPreview.cs` static helper. API:
   ```
   public static (uint[] buffer, float[] depth, float[] normal, float[] hdr)
       AllocatePreviewBuffers(int width, int height, double scale);
   public static void UpscaleToFullRes(
       uint[] preview, int pw, int ph,
       uint[] full, int fw, int fh);
   ```
2. Wire each of the six remaining 3D calculators to call the helper when
   `IsInteractive` is true. Final render goes through the existing
   full-res path.
3. Tunable: `LowResPreview.ScaleFactor` field on `FractalParameters`
   (default 0.5). Mirrors the existing UserBulb knob.

**Touch points.** All seven 3D calculators' `Calculate` methods. New
file `LowResPreview.cs`. UI binding: `FractalParamsView` numeric input.

**Risk.** Preview can mask aliasing or detail issues that only show
up at full res. Mitigated by always doing a deferred full-res pass when
the user stops interacting (existing `FractalRenderHost` debounce).

**Expected win.** 2–4× interactive framerate on the six raymarchers
that don't have preview today.

---

## P3 — `IDistanceEstimator` struct generic

**Current state.** `Engine/Rendering/Lighting/ShadingPipeline.cs:30`:
```csharp
public delegate double DistanceEstimator(double x, double y, double z);
```

Every call to `de(...)` inside `SoftShadow`, AO loop, reflection march,
and volumetric in-scatter is an indirect virtual dispatch (~3 ns
overhead vs ~1 ns for a direct call). On a heavy scene that's
`(Shadow=24 + AO=8 + Refl=24 + Vol=32×Shadow=24) = ~830 DE calls /
pixel`. At 1920×1080 = 1.7 billion indirect calls/frame.

**Why.** JIT cannot inline through a delegate. Each indirect dispatch
is a cache-miss-prone instruction-pointer chase. The DE itself is
typically 30–80 ns of math; the dispatch overhead is 3–5 % of that.
Devirtualized + inlined, the DE becomes part of the calling function's
hot loop body and benefits from cross-function CSE.

**Scope.**

1. Introduce `IDistanceEstimator` interface in
   `Abstractions/Rendering/Lighting/`:
   ```csharp
   public interface IDistanceEstimator
   {
       double Evaluate(double x, double y, double z);
   }
   ```
2. Refactor each calculator's DE closure into a `readonly struct`
   implementing the interface. Captured parameters become struct
   fields:
   ```csharp
   public readonly struct MandelbulbDe : IDistanceEstimator
   {
       public readonly double Power;
       public readonly int Iter;
       public MandelbulbDe(double power, int iter) { Power = power; Iter = iter; }
       public double Evaluate(double x, double y, double z) =>
           MandelbulbCalculator.MandelbulbDE(x, y, z, Power, Iter, out _);
   }
   ```
3. Re-sign `ShadingPipeline.Shade`, `SoftShadow`, etc. as generic on
   `TDe : struct, IDistanceEstimator`:
   ```csharp
   public static uint Shade<TDe>(in ShadingInputs i, …, in TDe de)
       where TDe : struct, IDistanceEstimator { … }
   ```
4. Call sites pass the struct directly:
   ```csharp
   var de = new MandelbulbDe(power, iter);
   ColorBuffer[idx] = ShadingPipeline.Shade(in inputs, baseColor, in fx,
       in de, idx, depthBuf, normalBuf, hdrBuf);
   ```
5. Keep the delegate-based `Shade` overload as a thin wrapper that
   boxes the delegate into an `IDistanceEstimator` adapter struct, so
   migration is incremental.

**Touch points.** `Engine/Rendering/Lighting/ShadingPipeline.cs`
(signature changes + helper generics), all seven 3D calculators
(define DE struct + switch call site), `Abstractions/Rendering/Lighting/`
(new interface).

**Risk.** Generic instantiation blowup — each calculator triggers a
fresh `Shade<TDe>` codegen. ~7 instantiations × ~3 KB IL each = small.
JIT compile time increases by ~50 ms on first frame per fractal —
amortized after warmup.

**Expected win.** 8–15 % raymarch speedup. Biggest single CPU-side
lever before DE-GPU port.

---

## P4 — Adaptive volumetric LOD

**Current state.** `ShadingPipeline.cs:206`:
```csharp
double stepSize = i.TotalT / vs;
```

Volumetric in-scatter walks `VolumeSteps` samples uniformly across the
ray length, regardless of distance to camera. Distant pixels with long
ray total-T get the same scattering quality as near pixels but require
the same expensive DE-shadow probe per step.

**Why.** Visual contribution of in-scatter on distant pixels is
already attenuated by `T` falling toward zero. Past a certain depth,
extra samples produce no visible difference but cost full DE+shadow.

**Scope.**

1. Adaptive step count:
   ```csharp
   int vs = fx.VolumeSteps;
   if (i.TotalT > 4.0)
       vs = Math.Max(4, (int)(vs / (1.0 + (i.TotalT - 4.0) * 0.5)));
   ```
2. Add `VolumeStepsFalloff` knob to `LightingFxData` (default 0.5,
   0 = no LOD = legacy bit-identical).

**Touch points.** `Engine/Rendering/Lighting/ShadingPipeline.cs`,
`Abstractions/Rendering/Lighting/LightingFxData.cs`,
`UI.Avalonia/ViewModels/FractalParamsViewModel.Lighting.cs`.

**Risk.** Visible banding if falloff is too aggressive on scenes with
distant dense fog. Default conservative; expose knob.

**Expected win.** 30–60 % on volumetric-heavy scenes with deep depth
range.

---

## P5 — Bloom blur SIMD

**Current state.** `ScreenSpacePost.DownsampleAndBlur` runs scalar
5-tap separable Gaussian inside `Parallel.For`. Each tap reads 3
floats per pixel. AVX2 `Vector<float>` carries 8 floats / op on
modern x64.

**Why.** Blur is purely sequential per-pixel math — perfect SIMD fit.
Currently ~2–3 ms per bloom build at 1920×1080. SIMD'd: ~0.5–0.8 ms.

**Scope.**

1. Rewrite horizontal blur loop using `Vector<float>` over the
   interleaved BGR layout. Care needed: 3-float stride doesn't divide
   evenly into 8-float lanes; pack `float[w*h*4]` (RGBA) for SIMD
   path, unpack on output.
2. Vertical pass same pattern.
3. Keep scalar fallback for `Vector.IsHardwareAccelerated == false`.

**Touch points.** `Engine/Rendering/Lighting/ScreenSpacePost.cs`
(`DownsampleAndBlur`).

**Risk.** Layout change (3-float → 4-float interleaved internally)
adds a copy in / copy out. Net win only when blur cost dominates the
copy; verified on AVX2 desktops.

**Expected win.** ~4× faster bloom build on CPU path. Mostly relevant
when GPU bloom is unavailable.

---

## P6 — Bundle GPU dispatch into single device sync

**Current state.** `GpuPostKernels.TryApplySsao`,
`TryApplyToneMapBloom`, and `TryApplyEdgeInk` each call
`_acc.Synchronize()` internally and copy results back to host before
returning. With all three enabled the host stalls 3× per frame waiting
for device.

**Why.** Each `Synchronize` is a full host-device round trip
(~100–500 µs depending on driver). Bundling all three into a single
device queue with one final sync removes two round trips.

**Scope.**

1. Add `GpuPostKernels.BeginFrame()` / `EndFrame()` API. Inside, all
   `TryApply*` calls queue kernels and copy-out commands but skip
   `Synchronize`. `EndFrame` does the single sync + copy-out.
2. `ScreenSpacePost` dispatches all GPU-eligible passes inside the
   begin/end pair. CPU-only passes (lens, HUD) wait until after
   `EndFrame`.
3. Keep current per-call API for callers that don't want to batch.

**Touch points.** `Engine/Rendering/Lighting/GpuPostKernels.cs`,
`Engine/Rendering/Lighting/ScreenSpacePost.cs`, each calculator's
post-pass sequence (one optional wrap).

**Risk.** Error handling — a failure in one pass currently falls back
to CPU for that pass only. Batched mode needs to either fall back to
CPU for the whole batch on any kernel failure, or track per-pass
failures and recover.

**Expected win.** 0.5–1.5 ms saved per frame when all GPU passes
active. Bigger on slow accelerators.

---

## P7 — DE-GPU port (the big one)

**Current state.** Each fractal's distance estimator runs as a C# method
called per-pixel from the calculator's `Calculate` loop on CPU.
`MandelbulbDE`, `MandelboxDE`, `MengerSpongeDE`, `QuatJuliaDE`,
`QuatMandelDE`, `BicomplexDE`, `KleinianDE`, `UserBulbDE` — eight DEs
totalling ~600 lines of math, all `double` precision.

`UserBulbGpuCalculator` already runs the UserBulb DE on ILGPU as a
proof-of-concept. The pattern there is the template for the rest.

**Why.** Three open phases blocked on this:

- **12b-volumetric** — GPU port of in-scatter requires DE callable from
  inside a kernel. Currently impossible (managed delegate).
- **16b** — recursive reflection bounces with GGX importance sampling.
  Cost scales linearly with `MaxBounces` × DE evals; on GPU it's
  affordable, on CPU it isn't.
- **20b** — true per-eye stereo doubles the raymarch cost. On GPU
  that's a non-issue; on CPU it halves framerate.

Plus the raymarch hot loop itself is the 80–95 % cost bucket and the
only remaining big CPU lever.

**Scope (the multi-day refactor).**

1. **Define GPU DE convention.** Each DE rewritten as a `static` method
   marked `[ILGPUKernel]`-compatible (no `Math.Pow` with non-const
   exponent, no `out` params, `float` precision only on GPU and `double`
   on CPU). Match the `UserBulbGpuCalculator` pattern.
2. **Per-fractal GPU kernel.** Rewrite each calculator's `Calculate`
   inner loop as an ILGPU kernel. Mirror existing CPU pattern: ray
   construction → sphere-trace loop → on-hit compute normal via
   gradient-tetra → write color/depth/normal/HDR.
3. **Shading on GPU.** Lift `ShadingPipeline.Shade` to a static GPU
   helper that takes the DE as a `struct` generic argument (mirrors
   the P3 CPU plan). Single source compiles to CPU + GPU.
4. **G-buffer co-resident on device.** Once Shade runs on GPU, the
   depth + normal + HDR buffers stay device-resident and feed directly
   into the 12b GPU post-pass without a host copy.
5. **CPU fallback path retained.** Every calculator keeps its CPU
   `Calculate` for headless servers without an accelerator and for
   bit-identity regression testing.
6. **Calculator dispatch.** `FractalRenderHost` selects GPU calculator
   when `UseGpuRender` flag is on and accelerator is available;
   otherwise CPU. Mirrors the existing `UseGpuPost` pattern.

**Touch points.** Roughly:

- New: `Engine/Calculators/Gpu/*GpuCalculator.cs` — seven new files,
  one per 3D fractal (UserBulb already exists).
- Modified: `Engine/Rendering/Lighting/ShadingPipeline.cs` — generic
  TDe parameter, GPU-friendly math (no `Math.Pow` with var exponent).
- Modified: `Engine/Rendering/Lighting/GpuPostKernels.cs` — accept
  device-resident G-buffers as input instead of copying from host.
- Modified: `Engine/Rendering/FractalRenderHost.cs` — GPU calculator
  dispatch routing.
- New: `Abstractions/Rendering/Lighting/IDistanceEstimator.cs` —
  shared with P3.

**Risk.**

- **Precision divergence.** GPU runs `float`; CPU runs `double`. The
  CPU and GPU paths will not be bit-identical even with the same DE.
  Document expected magnitude; visual regression tests need a
  tolerance band.
- **Driver fragmentation.** ILGPU's CUDA + OpenCL backends handle the
  same kernel differently. Validate on at least one of each before
  shipping default-on.
- **Maintenance burden.** Two implementations of every DE going
  forward. Mitigated by keeping the math in a single `static` helper
  that compiles for both — the GPU calculator just calls the same
  helper from inside a kernel.
- **Recursive calls.** ILGPU kernels can't recurse. Any DE that uses
  recursion (Kleinian's inversion cascade is iterative — fine; check
  KIFS, Mandelbox — fine) is portable. Document any DE that isn't.

**Expected win.** 10–30× raymarch speedup on a mid-range GPU vs CPU.
Unlocks 12b-volumetric, 16b, 20b. Eliminates the hardware-bound
ceiling.

**Time estimate.** One DE per day for the first three (Mandelbulb,
Mandelbox, KIFS — established patterns), faster after that. Plus 1–2
days for shading + dispatch refactor. Total: ~10 working days for the
full set + plumbing.

---

## Cross-cutting work

- **Visual regression harness.** P3 / P5 / P7 all change pixel output.
  A scripted `--batch --headless` render → SHA256 on each of the 7
  raymarchers at default knob values, with a tolerance band for the
  GPU paths, would catch regressions early.
  Built as `Tools/VisualRegression` (#1292, 42 cases). Since #1780 it hashes the decoded pixels
  (`PngPixelHash`), not the PNG bytes: PR #1645's encoder change had failed every case with no
  pixel changed. Two cases cover translucent output (`--interior-alpha` 128 and 0).
- **Frame-time HUD.** Phase 19's debug HUD already shows light directions
  and param bars. Extend with a per-stage frame-time microbar
  (raymarch / SSAO / tonemap / bloom / DoF / lens / edge) so the
  user can see at a glance where time is going. Cheap;
  `Stopwatch.GetTimestamp()` deltas around each `Apply*` call.
- **Pool telemetry.** P0 + P6 add pools. Expose pool hit/miss counts
  via a debug flag so undersized pools don't silently degrade perf.
- **Default-zero gating remains the rule.** Every new perf knob
  (`VolumeStepsFalloff`, `LowResPreview.ScaleFactor`, `UseGpuRender`)
  defaults to the legacy value so old scenes render identically.

---

## Summary table

| Phase | Lift     | Impact (interactive) | Unlocks |
|-------|----------|----------------------|---------|
| P0    | ½ day    | 5–15 % smoother      | —       |
| P1    | 1 hour   | 2–15 %               | —       |
| P2    | 2 days   | 2–4×                 | —       |
| P3    | 1 day    | 8–15 %               | P7      |
| P4    | 2 hours  | 30–60 % (vol scenes) | —       |
| P5    | 1 day    | 4× bloom CPU         | —       |
| P6    | ½ day    | 0.5–1.5 ms / frame   | —       |
| P7    | ~10 days | 10–30× raymarch      | 12b-vol, 16b, 20b |

After P0–P6 ships, you are CPU-raymarch-bound until P7 lands. After P7,
you are GPU-shader-bound — orders of magnitude headroom for higher
sample counts, recursive bounces, true stereo, and the remaining
deferred Lighting/FX work.

---

## GPU compute-kernel path (D3D / Vulkan) — separate from ILGPU P7

The P7 lift above is the **ILGPU** raymarch path (`UseGpuRender`). The 2D
Mandelbrot escape kernel, the **Relief 3D** oblique raymarch, and the froxel
volume pass run on a different backend — hand-written HLSL compiled to D3D11
`cs_5_0` (FXC) or Vulkan `cs_6_0` SPIR-V (DXC), in `Rendering.D3D` /
`Rendering.Vulkan`. Two perf notes on that path:

### Compiled-shader disk cache — #456 (landed, PR #578)

Those kernels were compiled from HLSL **at runtime on first use** and cached
only for the process lifetime, so every launch paid a one-time FXC/DXC compile
before the first GPU render appeared — a few seconds on typical hardware, longer
on weak boxes/drivers (the relief **DOF** variant's lens-loop is the single
slowest compile). `Abstractions/ShaderBlobCache` now persists the compiled blob
to disk (FXC bytecode / DXC SPIR-V) and reloads it on later launches, so the
first render is as fast as a warm one.

- **Key** = SHA-256 of the exact HLSL source + entry point + profile + compiler
  flags + a bumped format-version tag. A source/flag change ⇒ different key ⇒
  fresh compile; never keyed on mtime, so a stale blob is never loaded.
- **Pure accelerator.** Any miss / corruption / read failure falls back to
  compiling from source (the old path); a driver-rejected blob is deleted and
  recompiled. Correctness never depends on a cache hit.
- **Scope.** Startup latency only — **per-frame dispatch cost is unchanged.**
- **Location** `AppDataPaths.Root/ShaderCache/` (not the install dir).
  Opt-out `FF_NO_SHADER_CACHE=1`; `ShaderBlobCache.ClearAll()` wipes it.
- Wired through `D3DShaderCache.CompileOrLoad` (Mandelbrot base/palette/perturb,
  relief pinhole+DOF, froxel integrate+composite) and `DxcCompiler.CompileToSpirv`
  (relief / froxel / Mandelbrot Vulkan). 11 tests (`ShaderBlobCacheTests`).
- A build-time precompile (ship blobs in the package) is a possible follow-on;
  the runtime disk cache is the low-risk first slice.

### Relief 3D per-frame cost — accretion, not regression

Relief 3D can feel slower than it did months ago. That is **feature accretion,
not a regression** — the relief kernel grew a per-pixel term with every roadmap
slice (S4 AOVs, S5 glass, S6 fog mask, S8 point/spot lights, plus earlier
shadows / AO / IBL / triplanar / reflections / FBM cloud noise / HDRI / DOF).
Cost is multiplicative and nested; worst-case DE-evaluations per pixel:

```
DofTaps × ( MaxSteps                         primary sphere-trace
          + 3·ShadowSteps                    soft shadow, 3 lights
          + AoSamples                        DE-cone AO
          + MaxBounces·ReflSteps             reflections
          + VolSteps·(3·ShadowSteps          volumetric in-scatter, shadowed
                      + NoiseOctaves + 16) )  + FBM + cloud self-shadow
```

Each DE-evaluation is itself the fractal's iterated estimator. Ranked hotspots:

1. **Volumetric fog with shadows on** — `VolSteps × 3 × ShadowSteps` DE-evals per
   pixel dominates everything else.
2. **DOF** — an outer multiplier on the *entire* trace (`DofTaps×`). Already kept
   out of the default shader (PR #454 / f6fa8b3); #456 also removes its slow
   first-compile.
3. Reflections × bounces, then AO, then shadows.

Low-end hardware makes this worse: FP-heavy compute with no FP64 acceleration on
consumer GPUs, and synchronous `Map` readback (PCIe / unified-memory bound on
weak IGPs). The path is already reasonably tuned — adaptive volumetric LOD
(`VolumeStepsFalloff`, P4), empty-space-skip max-height mip, self-shadow steps
clamped to 16, DOF/perturb TDR row-banding, lazy DOF compile. There is **no cheap
free lunch left in the shader itself**; cost is inherent to how many effects are
stacked. The biggest user-facing lever is content, not code: lighter default
presets (fewer `VolSteps` / `ShadowSteps` when both are on) or an auto-quality
clamp on weak GPUs — feature work, tracked separately, not a bug.
