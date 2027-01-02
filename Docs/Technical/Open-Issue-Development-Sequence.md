# Open-Issue Development Sequence (2026-12-16)

A sequenced work plan for every open GitHub issue, written so that work can be handed
from one session to the next. It replaces the 2026-10-14 work order (#1298) as the
current sequence. The issues stay the canonical task list (CLAUDE.md → *Dev tracking*);
this document only orders and groups them.

- **Snapshot:** 246 open issues on 2026-12-16 (11 open epics / trackers, about 200 code
  issues, 11 research spikes, 7 hardware or visual sign-offs, 5 parked).
- **Appendix A** maps every open issue to exactly one batch.
- **§9** is the status board. Every session updates it before it ends.

---

## 1. How to use this document (session hand-off protocol)

**At the start of a session**

1. Read §9 (status board). Pick the first batch marked `next`, or the batch named in
   the last session-log line.
2. Read that batch's entry in §5 to §8: its issues, the shared files, the order inside
   the batch, and its test plan.
3. Check each issue's `Recommended effort` line. If the session's effort level differs,
   stop and tell the user. They switch it (CLAUDE.md → *Recommended effort per issue*).
4. `git switch main && git pull`. Check `git config user.email` shows the ABUDev
   noreply address.
5. Re-read each issue's body and comments with `gh issue view N --comments`. Issues move
   faster than this document.

**During a batch**

- One branch per batch, named after its first issue. One commit per issue, each with its
  own `Closes #N`, all in one PR (feedback memory *bundle related issues*).
- Per issue: targeted tests, the help checks and the citation guard only.
- Per batch: **one** full suite, bounded (`timeout` plus `--blame-hang-timeout`), right
  before the PR. Ask the user before starting it, because it takes 45 to 60+ minutes on
  the dev PC. Run it earlier only when the batch touches shared code (see §4.2).
- New bugs found on the way: file an issue, and add it to §9 under *Intake*. Don't widen
  the batch unless the bug blocks it.

**At the end of a session**

- Update §9: batch state, PR numbers, what is left, and the exact next step.
- Add one line to the session log (§9.3).
- If an epic's slice closed, tick it in the epic issue's body too.

---

## 2. Priority rules used for the order

As set by the user on 2026-12-16, in this order:

1. Harmful bugs: wrong output, results accepted silently, memory blow-ups, broken batch
   parity, and test noise that hides regressions.
2. Work that completes an open epic or a long-running project.
3. Correctness issues and enhancements.
4. Open research spikes.
5. A balanced rotation across all remaining development (§8).

Two extra rules keep the list from growing back:

- **WIP limit for epics.** At most **two** feature epics in active development at once
  (epics in §8 count; close-out batches in §6 do not). A new epic waits until one closes,
  unless the user decides otherwise and records it in §9.
- **New ideas go to the parking lot, then to the back.** A new feature idea is not filed
  as an issue. It becomes a card in the [Idea Parking Lot](Idea-Parking-Lot.md). Only a
  card the user promotes is filed, and it goes at the end of its §8 track. A frontier idea
  is promoted as one spike first; on go, only its next one or two slices are filed. The
  full rules are in CLAUDE.md → *Brainstorm and design sessions*. Bugs are the exception:
  they are filed at once, go to *Intake* and are triaged into the next debt slot (every
  fourth batch in §8 is a debt batch).
- **WIP overrides are logged.** When the user starts an epic past the WIP limit, add a row
  to §9.4.

---

## 3. Epic and tracker audit

Checkboxes in several epic bodies are stale. State checked against closed issues on
2026-12-16:

| Epic / tracker | Done | Open | Close-out action |
|---|---|---|---|
| #389 3D rendering roadmap | every slice (S1-S12) | none | **Close** (P0). |
| #1305 Fractal QR codes | S1-S7 (PR #1403 / #1404) | none | **Close** (P0). |
| #1408 3D-look QR codes | A #1409, B #1410, C #1411 | none | **Close** (P0). |
| #1298 Work order 2026-10-14 | - | - | **Close as superseded** by this document (P0). |
| #1665 Deep-route calibration | S1-S4, S5 on this machine | #1789 on another machine | Run #1789 on the RTX 5080 box (HW queue) → closes #1665 and #1663. |
| #2077 Camera model | slices 1-3 (#2187, #2188, #2193) | #2223, #2224 | Batch 2C → close. |
| #1667 Environment panel | S1 #1668, S2 #1669 | S3 #1670, S4 #1671, S5 #1672, S6 #2018 | Batch 2C → close. |
| #2159 Physics in the equation language | P0, P1, P3, P5 (+P5c/P5d), P6, P7, P8, P10 | P2 (= #2149), P4 #2163, #2249, colour C1-C8 | Batches 2B, 2H, 2I, 3A-3D. **Recommendation:** move P9 (scalar hooks) out to its host slices (#2131, #2140, #2141, #2144, #2145, #2136, #2142), so P9 does not hold the epic open. |
| #2048 Physics refinement | P1 mostly (GPU template, fp32 route) | P1 remainder #2049, P2-P5 | 2B finishes P1; P2-P5 in track T-PHY. |
| #2195 Use the hardware | U0 #2196, U1 #2197 | U2 #2198, U3 #2199, U4 #2200 | Batches 2F, 2G. |
| #1756 Live responsiveness | S1 #1757, S6 #1762 | S2-S5, S7, S8, #1769 | Batches 2D, 2E. |
| #2233 Dynamical systems instrument | none | O1-O5, P1, S1, F1-F4 | Split over 3B-3D and track T-DYN. |
| #2134 Cosmic Web II | spike #2190 | A0-A13, #2416 | Track T-COS. |
| #2148 Orbital chaos | none | B1-B6 | B1 in 3B; B2-B6 in track T-ORB. |
| #1533 3D billiard scene | none | B1-B4 | Track T-3D. |
| #850 Frontier fractals | many | #863/#868, #904, #918/#930/#931, spikes | Track T-FRO and phase 4. |
| #863 Dual-orbit escape geometry | S1-S4, S7-S9 | S5 #868 (optional, design-gated) | **Ask the user:** close the tracker and keep #868 as a stand-alone optional issue. |
| #350 C++ codegen | none | slices #351-#355 | Track T-INF (low priority; nothing depends on it). |

Also for P0 (verify, then close if confirmed):

- **#1530** (regenerate the docs site for the Billiards guide): `Docs/site/User/Billiard-Guide.html`
  and the billiard help pages exist, and `help-checks.yml` now runs `DocSiteGen --check`.
- **#1705** (remove the Power Mode button): no `PowerMode` / "Power Mode" string is left in
  `UI.Avalonia/`. Check that the Advanced and Environment panels show by default and that
  the Deep Zoom Diagnostic section moved, then close or narrow it.
- **#1638** (benchmark results) is a reference record, not a task. Keep it open as
  reference or close it and link it from `Docs/Technical/Benchmark-Subsystem.md`. Ask the user.

---

## 4. Overlap analysis: shared foundations

The physics epics (#2048, #2159, #2233, #2134, #2148) were filed over three weeks, and
several slices in different epics plan the same machinery. Each foundation below must be
**built once**, in the first slice listed, and reused by the rest. When a later slice
starts, its first step is to read what the foundation slice built.

### 4.1 Foundations

| ID | Shared foundation | Issues that need it (build in the **first**) | Decision |
|---|---|---|---|
| F-A | **Variational equations / tangent dynamics** in the ODE template and `RealExpression` (Jacobian) | **#2149** B1 (MEGNO, FLI; also Physics DSL P2), #2234 O1 (Lyapunov spectrum, FTLE), #2263 C3 (Lagrangian descriptors), #2150 B2, #2153 B5, #2238 O5, #2048 follow-up "FTLE / LCS" | Build the variational system once in #2149, CPU and GPU. O1 adds re-orthonormalisation (spectrum) and FTLE on top, not a second derivative path. Compare with the dual-orbit FTLE (#1128). |
| F-B | **Basin measures**: uncertainty exponent, boundary dimension, basin entropy S_b / S_bb, Wada test | **#2285**, #2264 C4 (per-pixel colouring), #2234 O1 ("basin entropy for every system"), #2048 follow-up "basin readouts" | Extract the code in `DualOrbitEscapeCalculator.Ensemble.cs` (#1127) into a shared, family-agnostic module in #2285. C4 colours with it; O1 calls it. The #2048 follow-up is then already covered: don't file it. |
| F-C | **Trust and diagnostics surface**: per-pixel undecided / step-cap / drift flags, a run report, status badges | **#2272** (badge framework for every type), #2265 C5 (overlay), #2235 O2 (report, convergence, symplectic), #2258 (done, User System badges) | One per-pixel flag buffer feeds the badge, the overlay and the report. Order: #2272 → C5 (undecided and step-cap first) → O2 → C5 drift (after O1). Symplectic integrators live in O2. The #2048 follow-up is then covered: don't file it. |
| F-D | **Seeded counter-based RNG** | **#2128** (DSL `hash` / `rand`), #2129, #2130, #2240 S1 (SDE noise) | Choose one hash / RNG in #2128, interpreter and CalcGen bit-identical, credited once. S1 uses the same function for per-pixel noise, keyed by (pixel, sample, step). Don't add a second RNG. **Built by #2128**: `SeededHash` (pcg4d, Jarzynski & Olano 2020); #2129 added a run number and a random seed (`SeededHash.Draw`). The flame's chaos game (#2130) keeps its own generator. |
| F-E | **GPU FFT and large buffers** | **#2156** A0, #2243 F3 (spectral field methods), #2142 A8, #2140 A6, #2136 A2, #2143 A9 | Build A0 as general 2D and 3D FFT infrastructure (not Cosmic-only), so F3 reuses it. If T-DYN reaches F3 first, F3 builds A0's 2D part with this rule. |
| F-F | **Thin-lens potential ψ → inverse ray shooting** | #1948 (microlensing, done), **#2410** or **#2140** A6 (whichever comes first), #2411, Physics DSL P9 lens hook (in #2410) | **Specified by the #2131 spike** ([Mandelbrot-Lens-Spike.md](Mandelbrot-Lens-Spike.md)): one shooter over any ray map (star field, potential of M / Julia sets, ψ text, ψ grid for A6), with blocks that cannot reach the view skipped. A 1024² grid of ψ is enough for a full view. |
| F-G | **Test-particle fate engine** (many independent particles in a time-dependent potential, coloured by fate) | **#2286** spike defines it; #2141 A7, #2144 A10, #2145 A11, #2150 B2, #2151 B3 | **Specified by the #2286 spike** ([Solar-System-Fates-Spike.md](Solar-System-Fates-Spike.md)): the engine is User System; no second one. Each slice is a system text (potential, movers, launch set, fate rule). Still to build once: the particle view (#2406), before A7, A10, A11 and B3. B2 also needs a cheaper method for long runs, as part of its own slice. |
| F-H | **Density accumulator** (log density, histogram equalisation) | **#2268** C8, #2239 P1 (bifurcation diagrams), #2413 (period map, from spike #2132), Buddhabrot (existing), #1529 | Build one accumulator in C8 on top of the Buddhabrot equalisation. P1 reuses it. The #2132 spike found that no complex weight is needed: count by n mod p ([report](Spectral-Buddhabrot-Spike.md)). |
| F-I | **Cluster statistics / percolation readout** | **#2052** P4, #2143 A9, #2238 O5 (Ising case) | #2052 owns it; A9 and O5 call it. |
| F-J | **3D volume rendering for physics** | **#2053** P5 (Froxel3D), #2283, #2138 (dust lanes), #2167 (done) | #2053 first; #2283 renders through it. |
| F-K | **Software double transcendentals in HLSL** | **#2163**, #2049 remainder (Magnetised BH, Mixmaster, BH ring fp64) | Already decided on #2049 (2026-12-03 comment): build once in #2163. |
| F-L | **Keep data on the GPU** | #2274 / #1327 (Vulkan device-local), #1350 (G-buffers), #1371 (resident present), #2206 / #2028 (deep-route host pass) | Same pattern, different kernels. Fix Vulkan memory first (1F), because it distorts every Vulkan measurement after it. |
| F-M | **Outcome interface for colouring** | **#2261** C1, #2262 C2, #2267 C7, #1525 (Billiard Rays ColorGen inputs), #1202 (User Bulb GPU orbit metrics) | C1 defines a general per-pixel outcome record; C2, C7 and #1525 are consumers. One batch (2H). |
| F-N | **Float-float δ / Z on the GPU** | #2030 (fp32 SA / BLA / plain), #1819 (float-exp LA) | Same technique in two kernel families; one batch (3E). |
| F-O | **Three-body family** | #2281, #2282, #2284, #2285, #2283 | Split by kind: bug (1D), measures (3A), features (3L), volume (T-PHY). |
| F-P | **Narrow numeric fields across the UI** | #2270 (design review), #1214 (Kleinian sphere fields), #2096 | Design pass done 2026-12 (boards 51–53). Built as Num.Kind (F-R) in Phase 4U (§8.1a). |
| F-Q | **Render surface in the Avalonia tree** (composition GPU interop; CPU and native fallbacks) | **U-S1** spike → U4 / U5 (Phase 4U); then overlays, docked studios, #1523, #1526, #1371, #1375, #1758, #1273 | Confirmed 2026-12-24. Spike **done** (#2433): go, by uploading frames on Avalonia's render thread, not by a shared texture ([Render-Surface-Spike.md](Render-Surface-Spike.md)). Read the present-path issues before U4 (#2439). See [UI-Phase-4U plan](UI-Phase-4U-Avalonia-12.2-Plan.md) §3. |
| F-R | **Responsive rules**: container queries, FlexPanel, Num.Kind control themes + guard tests | **U7**, **U8** (Phase 4U); every form after | Replaces code-behind breakpoints. New Phase 5 forms use it from the start. |
| F-S | **Tool-window chrome** (drawn decorations, TitleBarDecorations, corner preference) | **U11**; pickers, toolbox, minis, #825 | Phase 4U. |
| F-T | **Code-editor shell** (header, DslCodeEditor, problems bar, docked render, rail, bottom drawer) | **U10**, **U16**; Equation Studio, Sandbox, ColorGen, Physics Lab, #2220, #355 | Phase 4U. |
| F-U | **Read-only tables** (Avalonia TableView) | **U26**; Cluster, Jobs, Workers, Connections, Derived maths, Library list mode | Phase 4U. Editable tables stay custom. |

### 4.2 Shared code that forces an early full suite

From the testing rules (memory *targeted tests, full suite per batch*): run the suite
early, not only at the end, when a batch touches `MandelbrotCalculator` statics,
`FractalRenderHost`, `BatchRenderer` / export, stores, or test infrastructure. Batches that
do: **1B, 1C, 1D, 1E, 2D, 2E, 3E, 3F, 3G, 3N**. Plan two suite runs for those (early and
final). Every other batch plans one.

---

## 5. Phase 0 and Phase 1: housekeeping and harmful bugs

**Release target:** the user plans to ship **0.7.3** once Phase 1 (1A-1F) is merged
(decided 2026-12-19). Phase 1 is the release gate: release notes list its fixes, and the
RTX 5080 confirmations for 1B and 1F (§8.3) should be done before tagging. Phase 2 work
starts on `main` after the tag.

### P0 — Housekeeping (no code, no suite; effort low)

Needs the user's OK for each close.

- Close finished epics #389, #1305, #1408. Close #1298 as superseded (link this document).
- Verify and close #1530 and #1705 (see §3). Decide on #1638 and #863.
- Tick stale epic checklists: #2159 (P0, P1, P3, P5, P6, P7, P8, P10 done), #2195 (U0, U1),
  #1756 (S1, S6), #2077 (slices 1-3), #1667 (S1, S2), #2048 (#2049 partial).
- Review stale remote branches: `docs/rnd-novel-concepts`, `feat/input-latency-trace-1762`,
  `feat/math-plane-3d-ui-1716`, `perf/startup-trace-1773` (unmerged), plus the merged
  `feat/nova-early-outs` and `feat/nova-deep-1959`. Keep `feat/semigroup-julia-calc-sg3-918`
  (parked for #930) and `cla-signatures`.
- The untracked `nova-early-outs-report.md` in the repo root (prepared for pauldelbrot):
  ask the user whether it goes under `Docs/` (with a bibliography check) or stays local.

### 1A — GPU steps that accept NaN (xhigh; 1 suite)

| Order | Issue | Note |
|---|---|---|
| 1 | #2280 | fp32 ODE template accepts NaN stages. Fix `Finite` by exponent bits, as #2163 did for fp64. |
| 2 | #2279 | Black Hole Shadows kernel: same `v - v == 0` fold. |

- **Why first:** both silently accept wrong steps and produce plausible but wrong pictures.
- **Shared files:** `Rendering.D3D/OdeKernelSource.cs`, `Rendering.D3D/BlackHoleKernelSource.cs`.
  Put one `Finite` helper in a shared HLSL prelude and use it in both.
- **Tests:** the minimal reproduction from #2280 on D3D11 and Vulkan; an exponent-bit
  `Finite` unit check (NaN, ±Inf, denormals); the existing BH GPU-vs-CPU parity tests.
- **Done (2026-12-19, branch `fix/gpu-nan-finite-2280`):** the plain exponent-bit test was not
  enough (it is what folded in fp32 on the RTX 5080), so the shared helper
  `Rendering.D3D/GpuFiniteSource.cs` XORs the bits with `FiniteZero`, a cbuffer word the hosts
  always write as 0. No measurable cost; FXC IEEE strictness cost +35% to 3.2x and was not used.
  The black-hole kernel's `v - v == 0` was removed by FXC and DXC at compile time, so #2279
  reproduced on the GT 710 (`--bhgpuprobe nanstep`: fails before, passes after). #2280 never
  reproduced on the GT 710. RTX 5080 sign-off (2026-12-19, Debug and Release builds): before
  (`461edb20`) the ODE template failed on Vulkan fp32 only (unrolled and stage loop: accepted at
  t = 1, y = NaN; D3D11 hardware rejected it) and the black-hole kernel failed on 5 of 6 backend /
  precision pairs (WARP fp64 rejected); after (branch tip) both pass everywhere.

### 1B — Test-signal hygiene (high to xhigh; 2 suites)

| Order | Issue | Note |
|---|---|---|
| 1 | #2278 | Three speed tests always fail on fast GPUs. Don't loosen thresholds (the issue says so). |
| 2 | #2174 | Live `FractalRenderHost` waits + process-cancel timing (group of four tests; S1333 dynamic resolution and DualOrbitProgressive added 2026-12-19). |
| 3 | #1743, #1770, #1932 | Same family: live-host frame waits under load. |
| 4 | #1353, #1752 | One-off flakes: GIF delays, QR pre-QR buffer. |
| 5 | #2291 | JobStore transient-handle holder starved on the pool (test-side); InteractionTrace CalcEnd stamped after UploadStart (check the stamp placement first). Filed 2026-12-19. |

- **Why this early:** every later batch relies on one trustworthy full suite. Known flakes
  force reruns, which cost more suites than this batch does.
- Validate flake fixes with a looped class run under synthetic load, not with repeated
  full suites.
- #2278 needs the RTX 5080 box for its "both cards" done-when. Do the GT 710 half here and
  put the confirmation in the HW queue.

### 1C — Deep orbit, finder and Julia morph (xhigh; 2 suites)

| Order | Issue | Note |
|---|---|---|
| 1 | #1828 | Reference-orbit arrays sized to the cap: 3.6 GB at p951,094. |
| 2 | #1826 | Share the main reference orbit with preview sidecars and the rescue probe. Same arrays as #1828. |
| 3 | #1827 | Julia morph: queue or cancel clicks during a deep step. |
| 4 | #1426 | Morph / Descend land on solid regions: iteration cap and partial-solid rescue. |
| 5 | #1954 | `GeneralFinder` accepts spurious nuclei near Misiurewicz points (wrong result). |

- **Shared files:** `MandelbrotCalculator` reference-orbit code, `IterationRescue`,
  `NucleusFinder` / `GeneralFinder`, the morph path.
- #1826, #1827 and #1828 are the remaining parts of #1427 (memory *Orbit pile-up #1427*).

### 1Cb — Fast-GPU shallow performance (xhigh; 1 suite + RTX 5080)

Added 2026-12-19 from the 1B RTX 5080 runs (#2278 → `--gpuperiodicityprobe speed`). Placed
after 1C at the user's request. Performance bugs, not feature work: no WIP slot.

| Order | Issue | Note |
|---|---|---|
| 1 | #2296 | Shallow TDR row bands (fixed 1e9-iteration budget, #1481) make fast GPUs latency-bound: D3D11 frames 1.4-13.6x slower than one band on the RTX 5080. Size bands from measured throughput; keep the GT 710 TDR-safe. |
| 2 | #2294 | Vulkan `Auto` placement keeps frame outputs in host memory: a ~30-40 ms PCIe floor on discrete GPUs (up to 20-30x slower). With `device-outputs`, Vulkan matched D3D11. Choose placement per device. |
| 3 | #2295 | Shallow wavefront 0.91x on the 5080, measured through #2296 and #2294. Re-measure after them; decide `Auto` only then. |
| 4 | #2278 | What is left: S1330's pan cost growing with the frame on the 5080 box, and the 5080 sign-off of the three sized speed checks. |
| 5 | #2298 | CPU, not GPU (added from 1C): the SIMD rows' block periodicity check compares only at window ends (lengths 16-1024), so period-3+ bulb interiors run to the cap. Needs exterior bit-identity and a frame-time check; no 5080 run. |
| 6 | #2302 | Follow-up of #2296 (filed 2026-12-19 from the PR #2301 5080 re-run): frames over 100 ms of worst-case work still band, and each band waits for its slowest pixels (cap 100k whole set 3072x2304: 6 bands, 3.4x one band). Spike first: preemption-aware band target, checked with a controlled long dispatch on the 5080; GT 710 keeps 100 ms. |

- **Shared files:** `MandelbrotKernelSource` (bands), `MandelbrotGpuKernel`,
  `VulkanComputeKernel` / `VulkanHostMemory` (placement), `GpuWavefront`.
- Measure with `--gpuperiodicityprobe speed` and the env overrides `FF_SHALLOW_BANDROWS`,
  `FF_VULKAN_MEMORY` (memory *Fast-GPU perf #2294-#2296*). Every item needs the RTX 5080
  box for its done-when; do the code and GT 710 safety here, then queue the 5080 runs (§9 HW
  queue).
- **Status 2026-12-19:** all five coded on `perf/fast-gpu-1cb` (§9.1); #2298 and the S1330
  fix are done on the GT 710 box; the GPU items wait for the 5080 run list in §8.3.
- **Status 2026-12-19 (later):** PR #2300 merged. 5080 runs: #2294 met (Auto picks VRAM;
  1080p seahorse 29.1 → 4.0 ms, 4K period-3 bulb 257 → 19.8 ms); S1330 9.3x and S1342 pass.
  #2296 is only partly met: deep-cap exterior views stay latency-bound (S1340's Elephant
  valley: 63 ms in 106 bands, 3.0 ms in one; S1340 fails at 0.91x). Follow-up on
  `perf/shallow-calibration-2296`: each shader calibrates its worst-case rate first
  (§9.1). #2295 waits for that run.
- **Status 2026-12-19 (re-run on PR #2301):** calibration works on the 5080. Every shader
  calibrates (base and colour 1.3e12 steps/s, orbit 1.4–1.9e11), and a budget's worth of
  all-at-cap work takes 100–106 ms against the 100 ms target. Every view in #2296's evidence
  table now matches its one-band time: whole set 10k 21.8 → 1.6 ms, seahorse 10k 32.6 → 6.9 ms,
  period-3 bulb 10k on 30.3 → 4.7 ms. That is #2296's done-when. Elephant valley went from
  63 ms to 3.2 ms (3072x1728). Still open: frames over 100 ms of worst-case work still band,
  and each band waits for its slowest pixels. At cap 100k: whole set 3072x2304 in 6 bands is
  39.8 / 16.3 ms (off / on) against 11.8 / 5.0 ms in one; minibrot "on" 10.7 against 6.6 ms;
  Rabbit 1.12x. S1340 is now inconclusive on the 5080 (every view under its 30 ms floor), so
  it cannot decide #2295. The one-band `--gpuwavefrontprobe` numbers (0.85–1.50x, the slow
  ones under 2 ms) now describe the default. S2296 56/56, S1342 and S1330 (7.5x) pass. The
  probe's 1080p check expected two bands or more; it now asks for at least work / budget.
- **Status 2026-12-19 (#2295, branch `perf/shallow-wavefront-2295`):** PR #2301 merged
  (#2296 closed; band tails in #2302). #2295 re-measured: since #1481's bands, 2^18 wavefront
  threads left a GT 710 thread about two pixels per band, so its light frames ran 0.81–0.95×
  against one thread per pixel (a regression of #1340's "never slower"). Fix: each backend
  tunes the shallow schedule once per device (one thread per pixel, or the wavefront at
  2^11–2^18 threads, timed on a 1080p seahorse frame, stored with the group shapes). GT 710:
  D3D11 8192, Vulkan 32768 threads; probe views 0.91–1.98× (was 0.81–1.93×); S1340 1.08–2.00×.
  S1340's speed claim is now about the tuned default. PR #2303.
- **Status 2026-12-20 (5080 run on PR #2303):** the 5080 picks 131072 threads on both
  backends (D3D11 0.20 ms vs 0.35 ms one thread per pixel, 0.47 ms at 2^18). D3D11 1080p
  probe views 0.86–1.52× (was 0.84–1.53× at 2^18): gains on mixed views (seahorse
  1.18–1.48×, minibrot / Phoenix with periodicity 1.52× / 1.43×); losses only on frames of
  about 0.1 ms (whole set 0.86×, rabbit with periodicity 0.92×), 2 % or less elsewhere.
  S1340's speed check stays inconclusive on the 5080 (all views under 30 ms at 3072×1728);
  S2295 7/7 passed there. The claim is restated per device with these numbers. Known limit:
  on the 5080 the tuning frame takes 0.2–0.5 ms, so near-equal candidates may swap
  (Vulkan 131072 0.29 ms vs one thread per pixel 0.31 ms).
- **Status 2026-12-20 (#2302, branch `perf/band-tails-2302`):** PR #2303 merged (#2295 closed).
  #2302's spike and fix in one branch: Windows starts a TDR only when the GPU can neither
  finish nor preempt its task within 2 s (Microsoft Learn's TDR page), so a device whose
  compute work the OS can preempt at an instruction boundary (DXGI_ADAPTER_DESC2) gets a
  1000 ms band target; every other device keeps 100 ms. GT 710 reads DMA buffer: 100 ms,
  `--gpubandprobe shallow` unchanged, `--gpubandprobe long` skips. Vulkan finds its DXGI
  adapter by LUID (GT 710 LUID matched). With a stand-in instruction hook the GT 710's #1481
  frame runs in 2 bands instead of 9, bit-identical. The 5080 run (§8.3) decides go / no-go:
  its granularity, a controlled 1.5 s dispatch, and the three cap-100k rows.
- **Result 2026-12-20 (#2302): no-go on the RTX 5080, closed as the spike result.** The 5080
  reports compute preemption at dispatch granularity, so its target stays 100 ms and nothing
  changes on either machine; the tails remain (cap-100k frames +2 to +32 ms against one band;
  whole set 39.0 vs 11.9 ms on D3D11). PR #2304 merges the mechanism (any card that reports
  instruction granularity gets 1000 ms), `FF_SHALLOW_BAND_MS`, the `--gpuinfo` preemption rows
  and `--gpubandprobe long`. Also found: the Vulkan band loop has no barrier between bands
  (one submission each), yet its bands ran one after another on the 5080; cause not
  established. Overlapping and resumable bands are parked as idea cards, not filed.
- **1Cb done 2026-12-20.** #2294 and #2278 signed off on main (5106a6d8) and closed. #2294:
  the 5080's Vulkan `Auto` stores VRAM outputs (VRAM/host 0.10-0.16x), the GT 710's host
  (VRAM 1.17-1.44x slower); S1342 passes on both (5080 bulb 7.4x, GT 710 8.3x). #2278: S1342
  passes on both; S1330 and S1340 pass on the GT 710 (16.4x; 1.08-2.00x) and report
  inconclusive on the 5080 (too fast for their floors; S1330 at 58.0 of 60 ms). Next: 1D.

### 1D — Wrong output users see (medium to high; 2 suites)

| Issue | Note |
|---|---|
| #1405 | User Bulb shows the default source but renders "Source is empty". Cause known. |
| #2290 | Poster / Wallpaper exports don't match the live image grade: `CreatePosterRequest` never sets `HistogramEq` (Adaptive dropped); check Brightness / Contrast / Gamma per family and batch parity. Filed 2026-12-19. Do first in 1D. |
| #1673 | Nova wallpaper ignores the live post-FX: one repro of #2290; closes with it. |
| #2281 | Three-Body Lagrange: the Jacobi C control looks live but does nothing. |
| #938 | User Equation / DSL renders may have lost 3D colour themes. Investigate first; close if not reproducible. |
| #31 | CalcGen guide shows the wrong image (docs only). |

- **1D done on `fix/export-grade-2290` (2026-12-20)**, one commit per issue.
  - #2290 + #1673: `CreatePosterRequest` now carries `HistogramEq` (Adaptive). The live
    frame and the export agree to 0 px in Mandelbrot, Julia, Nova, Mandelbulb, Relief 3D
    and Henon-Heiles (Mandelbrot was 1337 px off, Nova 5762, Julia 3881). New `--gamma`
    flag (catalog, builder, live seed). Still with no grade: the scene video renderer, the
    server render engine and the escape-angle compare poster (outside #2290).
  - #1405: the editor's default source was never written to the parameters, and it was C#,
    which the DSL-only calculator rejects. Now the built-in square triplex in DSL.
  - #938: 3D themes light the interpreter, Sandbox and CalcGen paths. The generated
    template's Adaptive recolour dropped the normals (flat under a 3D theme once Adaptive >
    0). Fixed with per-pixel normal buffers.
  - #2281: the C bar greys out in the Lagrange view (caption, no input); the C box shows
    greyed with the reason. The engine check: the Lagrange render is identical for two C.
  - #31: both Tricorn images re-rendered; the CalcGen one was a Mandelbrot. Its exterior is
    brighter by design (no distance estimate for anti-holomorphic CalcGen equations).

### 1E — Batch-parity violations (high; 2 suites)

CLAUDE.md treats a live-only feature that batch drops as a bug.

| Issue | Note |
|---|---|
| #1311 | Batch slideshow renders Animation-type presets and the adaptive sweep as static. |
| #1688 | Batch slideshow ignores region audio bindings from `--audio`. Same file (`BatchRenderer.RenderSlideshow` / `RenderVideoSlideshowLegs`). |
| #1313 | User Bulb dialog lighting (AO, fog, lights, shadow, background) not expressible headless. |

Each needs the Command builder round-trip test and help in the same change.

- **1E done on `fix/batch-parity-1e` (2026-12-20)**, one commit per issue.
  - #1311: shared `SlideshowLegMotion` (Abstractions) holds the live rules: which legs
    animate, the region's animation (`AnimationLegPicker`), the sweep value per frame (the
    interactive tick loop) and the animation clock. Image / Animation legs render every frame
    when they animate or sweep (animation from the region's start, #987); Video legs play the
    animation on the leg clock and sweep per frame. Slideshow mode now loads the animation
    library (it was empty). Exe: sweep preset 79 of 79 frame steps change, animated presets
    80 of 80 distinct. A beat-timed sweep falls back to once per leg (needs live audio).
  - #1688: `--audio` drives each leg's region bindings (plus `--audio-preset` /
    `--audio-bind`) on the show's frame clock, so the music runs across legs, and is muxed
    in (not a GIF). The three audio flags are offered in slideshow mode. Exe: a bound leg
    moves on 56 of 59 frame steps; AAC stream in the MP4.
  - #1313: the 18 User Bulb dialog lighting fields are `--param` keys, kept out of
    `Snapshot(UserBulb)` so #960's recall reset never owns them (a saved region is unchanged);
    the Command builder emits the ones off their default. Exe: fog and AO change the image.
    The dialog's light, shadow and background knobs are dead live as well; filed #2307.

### 1F — Vulkan buffers in host memory (xhigh; 1 suite)

| Issue | Note |
|---|---|
| #2274 | Most Vulkan compute kernels: 10-20× slower than D3D11 on discrete GPUs. |
| #1327 | Relief and froxel Vulkan kernels, the same fix. |

- Measure on the GT 710 (Vulkan) before and after; confirm on the RTX 5080 in the HW queue.
- Respect the #1228 finding: staging the outputs was slower on the GT 710. Decide per
  buffer kind (inputs device-local, outputs by measurement) and keep `FF_VULKAN_MEMORY`.
- **1F done on `perf/vulkan-device-local-1f` (2026-12-20)**, code and tests; RTX 5080 run
  pending (§8.3).
  - Shared `VulkanBuffers` (the #1228 staging lifted out of `VulkanComputeKernel`) with a
    residency per buffer (`VulkanResidency`): Upload (inputs read many times: VRAM behind
    staging), Device (GPU only: ODE state, froxel volume and history), Readback (ODE count),
    Output and Stream (outputs and read-once inputs: where #2294's stored choice puts
    outputs). All six kernels (black hole, Cosmic Web, froxel, ODE, relief, User System
    volume) and `VulkanComputeKernel` use it; `FF_VULKAN_MEMORY` applies to all.
  - GT 710 (`--vkmemprobe`, new; host = the old layout): ODE trace 133.6 -> 108.8 ms, the
    raymarches and black hole within 5 % (compute-bound on this card), relief 1080p 477 ->
    479 ms (VRAM outputs 408 ms, left to the measured choice), froxel 10.0 -> 9.9 ms.
    `--odegpuprobe` Damped Pendulum Wells fp32 523 -> 254 ms. Outputs byte-identical in
    every layout; ODE exit times move ~1e-12 between runs in any layout (clock-driven pass
    budget), so S2274 compares them to 1e-9.
  - Probes `--usvolprobe`, `--cwvolprobe`, `--odegpuprobe`, `--bhgpuprobe`,
    `--vkrelieftileprobe` exit 0. Linux (#1455) not checked: no Linux machine here.

---

## 6. Phase 2: complete open epics and long-running projects

### 2A — Citation contract debt (medium; no suite: guard + help checks)

- #1451: trace the *Citations awaiting verification* entries. Also confirm the
  fractalforums topic 5693 details for #1979 / #1980.
- Doc-only, so it suits a **suite window** (§7.2).

### 2B — Physics GPU completion (xhigh; 1 suite)

| Order | Issue | Note |
|---|---|---|
| 1 | #2163 | Software double transcendentals in HLSL (F-K); fp64 GPU route for user systems. |
| 2 | #2049 | Remainder: Magnetised BH, Mixmaster and BH ring on the GPU in fp64 (uses #2163); Part B solid-basin skip. Closes P1 of #2048. |
| 3 | #2249 | GPU route for user-system maps, attractor rules and stroboscopic sections. |

- Done when: #2049 and #2163 close, and #2159's engine slices are all done.
- Shared files: `OdeKernelSource.cs`, `Engine/Scattering/UserSystemGpu.cs`, the ODE host pattern.

### 2C — UI epic close-outs: camera model and Environment panel (medium to xhigh; 1 suite)

| Order | Issue | Epic |
|---|---|---|
| 1 | #2224 | Scene timeline Camera lane edits 2-D keys (#2077). |
| 2 | #2223 | Live view rotation for the 2D camera track (#2077). xhigh: live view is a native swapchain. |
| 3 | #1670 | Env S3: Restart with view hand-off (#1667). |
| 4 | #1671 | Env S4: safe mode for risky switches. |
| 5 | #1672 | Env S5: Command builder emits the environment prefix (batch parity). |
| 6 | #2018 | Env S6: environment recipes for performance testing. |

- Closes #2077 and #1667.
- If effort switching is a burden, split #2223 into its own session.

### 2D — Interactivity I: the frame pipeline (xhigh; 2 suites)

Order from the epic (#1756), with the user-visible bug first:

| Order | Issue | Note |
|---|---|---|
| 1 | #1769 | Wheel-zoom bursts: gaps up to 1 s. |
| 2 | #1759 | S3: 2D calculators snapshot their view so 2D frames can finish in flight. |
| 3 | #1758 | S2: overlap the next calculation with Present (ping-pong upload buffer). Reworked: measured as a no-go; fix #2328 instead. |

- Epic method: measure before and after, mutation checks, **a live trace from the user
  before merging**. Plan the PR around the user's availability.
- 2D notes (2026-12-21): #1769 sends every `RenderHint.Full` through the pacer (the coalesce
  timer is gone). #1759 was done another way, by the user's choice: the pacer asks the host
  `KeepInFlightFrame` before forcing a start, and no per-calculator snapshot is needed for paced
  input. #1758 needed no ping-pong buffer (the upload barrier as a count, freed at the Present,
  the pacer released on a new `FramePresenting`), but the live trace (2026-12-22, GT 710 box)
  showed it adds one to two display periods of latency where Present is the limit, for no gain in
  rate. By the user's choice it was split off: reverted on this branch and reworked on
  `perf/present-overlap-1758`. Measurements are in `Interaction-Trace.md` (S2 / S3 bullets and
  *Live reading: batch 2D*). Bugs from the trace: #2325, #2326.
- 2D rework notes (2026-12-22): the GT 710 trace was over RDP, which presents at ~32/s, so its
  ~31 ms Present was RDP's pacing. With a test display that blocks like a vsync'd flip swap chain
  (`FlipQueueDisplay`), the pacer released at landing already shows a new frame every refresh
  while frames fit in a period, and the overlap only adds a period of latency: #1758 is a no-go
  for paced input (*#1758 rework* in `Interaction-Trace.md`). The rework found #2328 (the pacer
  counted a follow-on stage's landing as its own, so 3D drags kept two paced jobs in flight),
  fixed on `perf/present-overlap-1758` with a guard test for the serial result.

### 2E — Interactivity II: UI thread and secondary paths (high; 2 suites)

| Order | Issue |
|---|---|
| 1 | #1761 S5: cut UI-thread churn per pointer move and per frame. |
| 2 | #1760 S4: Math Plane 3D interactive speed. |
| 3 | #1763 S7: measure and trim the per-frame upload post pipeline. |
| 4 | #1764 S8: survey the other interactions; file follow-ups. Closes #1756. |

### 2F / 2G — Use the hardware (high, then xhigh; 1 suite each)

- **2F:** #2199 U3 (cluster tiling for physics / basin families), then #2198 U2 (animation
  look-ahead cache). Independent of each other, both high.
- **2G:** #2200 U4 (live cluster mode). Needs U3. Merged in PR #2340; the test on a real cluster is
  §8.1b, after Phase 4U. #2195 closes there.

### 2H — Physics colour I: the outcome interface (high; 1 suite)

| Order | Issue | Note |
|---|---|---|
| 1 | #2261 | C1: general per-pixel outcome record + ColorGen inputs (F-M). |
| 2 | #2262 | C2: hue = fate, brightness = channel for every physics family. |
| 3 | #2267 | C7: per-category colour override + legend for every categorical family. |
| 4 | #1525 | Billiard Rays ColorGen inputs on the same interface. |

### 2I — Physics colour II (high / medium; 1 suite)

- #2266 C6: bivariate theme kind (from Dual Orbit).
- #2268 C8: log-density colouring; build the shared accumulator (F-H).

C3, C4 and C5 depend on foundations F-A, F-B and F-C, so they sit in phase 3. With 2B, 2H,
2I, 3A-3D done, #2159 can close (with P9 moved out, §3).

---

## 7. Phase 3: correctness and enhancements

### 7.1 Batches

| Batch | Issues (in order) | Effort | Suites | Notes |
|---|---|---|---|---|
| **3A** Basin measures | #2285 → #2264 | high | 1 | Builds F-B. Closes C4. |
| **3B** Variational core | #2149 | xhigh | 1 | Builds F-A (CPU + GPU). Also Physics DSL P2. |
| **3C** Observables | #2234 → #2263 | xhigh | 1 | O1 reuses F-A and F-B; C3 on F-A. |
| **3D** Trust surface | #2272 → #2265 → #2235 | high / xhigh | 1 | Builds F-C. Status-bar declutter first. |
| **3E** GPU deep precision | #2030, #1819 (F-N), then #1809, #1822 (GPU LA kernels) | xhigh | 2 | Same kernel sources (`LaKernelSource`, fp32 deep kernels). #1820 is measured in the HW queue afterwards. |
| **3F** GPU deep host overhead | #2206, #2028, #2014 | xhigh | 2 | #2206 and #2028 are the same symptom (host pass outside the GPU). #2014 is a 5950X regression report (rith); reproduce with the bench-kit first. |
| **3G** Deep-zoom family follow-ups | #1938, #1940, #1952, #1936 | xhigh | 2 | Leftovers of epic #1253 (PerturbationEngine). |
| **3H** CalcGen parity and early-outs | #1811, #1814, #860, #1979 (remaining families), #1980 (User Equation) | xhigh | 1 | All in CalculatorGen emitters and the generated families. Nova / Newton parts of #1979 / #1980 already merged (PR #1983). |
| **3I** Equation DSL | #2127, #2128 → #2129 → #2130 | high / xhigh | 1 | #2128 builds F-D. `SandboxExpression`, `CalcGenLowering`. |
| **3J** User Bulb DSL | #2228 → #2229, #1202, #115, #274, #275 | high / xhigh | 1 | #2228 (running shell DE) blocks #2229 and #2231. |
| **3K** Fragmentarium import | #2230 → #2231 | high / xhigh | 1 | After 3J. |
| **3L** Three-body features | #2282, #2284 | high / medium | 1 | Relief physical-field height; Manev potential (read the paper named in #2284 first). |
| **3M** Billiard Rays | #1522, #1523, #1524, #1528, #1532 | high / medium | 1 | All `BilliardRaysCalculator` / inset. |
| **3N** Batch, CLI and export | #1210, #2027, #1546, #1283, #1470, #1649, #773 | medium / high | 2 | Every item adds or changes a flag: catalog guard tests apply. |
| **3O** Control Center and theme UI | #2111, #1245, #780, #2361 | medium / high | 1 | Moves approved 2026-12-24 (Phase 4U, §8.1a): #2118 → U30, #825 → U11, #256 → U20; #1276 closes as superseded by #2072 (one form per template). Check #780 against the Library (#2070 / #2071) and close it if covered. |
| **3P** Forms | #872, #1438 | medium / high | 1 | Moves approved 2026-12-24 (Phase 4U, §8.1a): #2270, #1214 → 4U-D; #2096 → 4U-F; #532, #871 (U19), #256, #2220, #523 → 4U-E; #525 → U30. The design passes for #2270 / #2096 are done (boards 47–53). |
| **3Q** Docs | #533, #1474 | medium | 0 | Suite-window fillers. |

**Approved by the user 2026-12-24 (Phase 4U, §8.1a):** the 3O / 3P items that Phase 4U rebuilds move there, so they are
not built twice: #1214 → 4U-D; #532, #871 → fold into U19; #2220 → after U16; #525, #2118 → U30; #825 → U11;
#256 → U20; #1276 → close as superseded by #2072; #780 → check against the Library and close if covered; #2096 and
#2270 → design done, their code is U24-U27 and U7 / U9; #523 → after U22. 3O keeps #2111, #1245, #780 (check), #2361;
3P keeps #872, #1438. Full table: [UI-Phase-4U plan](UI-Phase-4U-Avalonia-12.2-Plan.md) §8.1.

#### 7.1.1 Moved: test and refine the live tile cluster

Batch 3R now runs after Phase 4U and before Phase 5: see §8.1b (user, 2026-12-27). Phase 3 ends with 3Q.

### 7.2 Suite windows

A full suite takes 45-60+ minutes. Doc-only issues (2A, 3Q, #31) can be done while it
runs, **in a separate worktree**: the help tests read `Docs/`, so editing docs in the
checkout under test can break the running suite. Each doc-only PR still runs the
citation guard and the help checks.

---

## 8. Phases 4 and 5: research spikes, then a balanced rotation

### 8.1 Phase 4 — research spikes

Spikes give a design-doc entry, a probe and follow-up issues. A spike that only adds docs
and a `Probes/` program runs targeted tests, the guard and the help checks; a full suite
only if it changes engine code. Order by how much open work each one unblocks:

| Order | Spike | Unblocks |
|---|---|---|
| 1 (done, PR #2407) | #2286 solar-system particle fates | F-G: A7, A10, A11, B2, B3 share its engine. |
| 2 (done, PR #2409) | #2133 perturbation deep zoom for ODE basins | #2048 follow-up "deep zoom for basins": slice 1 is #2408. |
| 3 (done, PR #2412) | #2131 Mandelbrot gravitational lens | F-F specified; slices #2410 and #2411. |
| 4 (done, PR #2414) | #2132 spectral Buddhabrot | F-H needs no complex weight; slice #2413. |
| 5 (done, PR #2415) | #2183 parabolic implosion beyond quadratic | Go: #930 is built for z^d + c without tables (high), then #931; #918 closes with them. |
| 6 (done, PR #2417) | #2190 early universe | Go: slice #2416 (presets, no engine work). A physical matter spectrum goes with A2 / A8. |
| 7 (done, PR #2420) | #2191 end-of-the-world branes | Go: slice #2419 (presets, no engine work). The dimension operator serves the parked card for #2238. Bug found: #2418. |
| 8 (done, PR #2421) | #1527 Billiard Rays prior-art pass | Note corrected: crossings between different trajectories are published. Guide and help made no claim, so they stay. |
| 9 (done, PR #2423) | #1271 OD reference-orbit accuracy past 1e70 | The 1e100 limit stays: at most 2.3e-26 pixels off. Bug found: #2422 (missed period, speed). |
| 10 (done, PR #2426) | #66 point clouds | Go as an export: about 4 times nearer to rough surfaces than the mesh. Slice #2425. Bug found: #2424 (the Menger fold is not the Menger sponge). |
| 11 (done, PR #2431) | #70 large-file handling | Go: raw frames into ffmpeg (#2429), server files straight to disk (#2430). Bugs found: #2427 (lost frames cut a video short without a word), #2428 (size limits; a wide JPEG ends the app). |
| 12 (done, PR #2440) | #2433 **U-S1** render surface inside Avalonia (confirmed 2026-12-24) | Go, with another U4 (#2439): frames are uploaded on Avalonia's render thread; the native window stays for large views on old cards. Bugs found: #2437 (soft picture on scaled screens), #2438 (drags up to two refreshes late). RTX 5080 run done: the go stands. |
| 13 | #2434 **U-S2** Fluent2 under the Redesign tokens (confirmed 2026-12-24) | Phase 4U batch 4U-G (adopt / decline). **Done 2026-12-28: decline** ([report](Fluent2-Theme-Spike.md)). |
| 14 | #2378 Magnet 1 as a Potts magnet: temperature plane, free energy, quantum time (one batch; promoted 2026-12-25) | **Done 2026-12-28: go** ([report](Potts-Magnet-Spike.md)). Slices #2453 (presets) and #2452 (free energy; a weighted orbit sum for later colour work). The rate curve is dropped. |
| 15 | #2381 self-similar engraving theme: line art on the fractal's own field lines (one batch; promoted 2026-12-25) | **Done 2026-12-28: go** ([report](Engraving-Spike.md)). Slice #2456 (a built-in theme, after #2455). Leaves a line-art grid that later marks can reuse. Bug #2455. |

### 8.1a Phase 4U — Avalonia 12.2 and UI redesign completion (confirmed 2026-12-24)

**Status: confirmed by the user 2026-12-24.** It runs after Phase 4 and before Phase 5; the placement override is
logged in §9.4. The 3O / 3P moves are approved (§7.1 note). The character UI (#72) stays in T-INF. Full plan, issue list, tests and impacts:
[UI-Phase-4U-Avalonia-12.2-Plan.md](UI-Phase-4U-Avalonia-12.2-Plan.md). Design inputs: `Docs/Design/UI-Redesign-2026-11/`
specs 11–17 (boards 47–74).

One feature epic, #2432, holds the phase; Phase 5 epics wait until it closes, so the WIP limit (§2) holds. File
the epic, U-S1, U-S2, U1 and U7 first; later batches' issues are filed one or two batches ahead (CLAUDE.md →
*Brainstorm and design sessions*).

| Batch | Issues (provisional IDs) | Effort | Suites | Notes |
|---|---|---|---|---|
| **4U-A** (done 2026-12-28, PR #2458, #2466) Platform + responsive foundations | #2435 U1 bump Avalonia 12.0.5 → 12.2.2 (+ AvaloniaEdit, ReactiveUI.Avalonia, PaletteBuilder) → #2459 U2 baselines for the forms → #2436 U7 Num.Kind → #2460 U8 container queries / FlexPanel | high | 2 | F-R. 12.1 changed dirty-rect / stencil defaults; 12.2 removed mutable `StreamGeometryImpl`. |
| **4U-B** Render surface: **merged 2026-12-29, PR #2470** | #2439 U4 upload on Avalonia's render thread, native window as the way out (built 2026-12-28), #2464, #2465 (done 2026-12-28) → #2467 U6 docked studios show the same picture, dock-driven size, render window minimised while docked (built 2026-12-28), #2468 right-drag over the docked picture (done 2026-12-29), #2469 (done 2026-12-29) | xhigh | 2 + HW | F-Q. Re-read #1758, #1371, #1375, #1273 first. U-S1 is a go; U5 (D3D12 / Vulkan export) moved to #1371. #2437 and #2438 first. Does not need 4U-A. |
| **4U-C** Chrome, overlays, pickers, toolbox | #2471 U11 tool-window chrome (+ #825, for every window that can be resized) → #2472 U12 overlay host on the main render → #2475 U13 in-window help drawer → #2479 U14 movable pickers (board 54) → #2480 U15 floating toolbox (board 55); done 2026-12-29 (PR #2477, #2483) | high | 1 | F-S. |
| **4U-D** Long inspectors, numeric rollout | #2484 U10 bottom drawer → #2485 U9 Num.Kind rollout on the audited forms (+ #1214, #2461, #2462, #2463, #2482) → #2270 slices: #2486 U9a (+ #2488) → #2487 U9b; #2489; done 2026-12-29 (PR #2490) | high | 1 | Board 52–53, 73. |
| **4U-E** Code shell + group 1 editors | #2491 U16 shell (Physics Lab on it; built 2026-12-29) → #2492 U17 Equation Studio (built 2026-12-29) → #2493 U18 Sandbox, in its own window (built 2026-12-29) → #2494 U19 Examples + Morph (+ #532, #871; built 2026-12-29) → #2496 U20 Region Editor (+ #256; built 2026-12-29) → #2497 U21 Watermark Editor (built 2026-12-29) → #2498 U22 ColorGen Editor (built 2026-12-29) → #2499 U23 ASCII FX (built 2026-12-29) → #2220 Math Plane scene text (built 2026-12-29); merged, PR #2500. → #523 Warp for every colour theme (done 2026-12-30, PR #2502) | high | 2 | F-T. Boards 62–69. U17 checks escape r / seed / bail-if / rotation reach `--batch`. |
| **4U-F** Phase 3 panels | #2504 U24 Remote · Performance · Environment · System (built 2026-12-30) → #2505 U25a Remote connections (built 2026-12-30) → #2506 U25b remote renders from the Command panel (built 2026-12-30) → #2508 U26 TableView + Server / Cluster (built 2026-12-30) → #2510 U27 tray icon, #71 (built 2027-01-01); #2503 Library *Apply to view* (bug, low; built 2026-12-30), #2509 idle workers count as lost (bug, medium; built 2026-12-30), #2512 server badge in the status lines (bug, medium; built 2027-01-02) | high | 1 | F-U. Boards 47–50. Closes #2096. |
| **4U-G** Polish, theme, accessibility | #2513 U28 Library list mode, Julibrot two columns (built 2027-01-02) → #2514 U29 moving previews (built 2027-01-02) → #2515 U30 with #2118 and #525 (built 2027-01-02) → #2516 U31 focus order, names, Palette Builder contrast colours (built 2027-01-02) → U-S2 decision | medium-high | 1 | Board 74. |
| **4U-H** Close-out | "As built" notes, final baselines, docs site, close the epic; re-scope #75 | medium | 0-1 | |

About 31 issues, 8 batches (4U-A to 4U-H), about 10 full suites. Character UI: T-INF (#72, designed in boards 56–61, `Docs/Design/UI-Redesign-2026-11/15-Character-UI.md`). HW queue: U1 smoke, U-S1 and U4-U6 on the RTX 5080 and the GT 710
(local and RDP), U2 visual sign-off.

### 8.1b Batch 3R — test and refine the live tile cluster (#2200; high, 1 suite if code changes)

**When:** after Phase 4U (§8.1a), before Phase 5 (§8.2). Live cluster mode merged in PR #2340, but there was no
server cluster to test it on. The user first placed the test after Phase 3 (2026-12-23) and moved it here on
2026-12-27, because the hardware is still being bought. It can move forward if a cluster is ready sooner.

**What waits for it:** only #2336, #2337 and the close of epic #2195. No Phase 4 spike and no Phase 4U batch needs
its result. Phase 4U changes the render surface (4U-B) and the remote forms (4U-F, U25 / U26), so this test runs on
the new ones. Live cluster mode stays opt-in until then.

**What is not verified yet**

| Open point | Why it matters |
|---|---|
| Speed-up with 2 or more workers on separate machines | #2200's first done-when. The only numbers are in process on one 12-core box: 1.10x with 2 workers, 1.16x with 4. |
| The `live.*` calls over a real TLS connection | The tests and `--liveclusterprobe` call the coordinator in process. The binary `live.poll` reply has not run through `FFServer` and `FFClientConnection`. |
| The **Live Cluster** block in the running app | It builds; nobody has used it. |
| Worker and connection loss on a real network | Tested in process only. |

**Step 1 — one machine (needs no cluster hardware)**

1. Add an automated loopback test: `FFServer` as master, one worker and `ConnectionLiveTransport` over
   TLS on 127.0.0.1. The merged frame must equal the frame in one piece. Give it a timeout and put it in
   the serial load-sensitive collection. This step can be done at any time.
2. By hand: run `--master`, then `--worker --master-host 127.0.0.1`, then the app with
   `cluster-client.pfx`. Tick the box, change the threshold, switch the connection, close and reopen the
   form. Expect no speed-up here, because everything shares one CPU.

**Step 2 — separate machines**

Set-up: Distributed guide §3 to §7 and §10.1. Use the same build on every machine (the master refuses a
worker from another build). Turn GPU render off on the viewing machine, or its frames stay local.

| # | Test | Pass |
|---|---|---|
| 1 | Henon-Heiles, three-body, spinning-binary and Mixmaster views that take over 300 ms here; 1, then 2 or more workers; 1080p and 4K | With 2 or more workers, the median cluster time is clearly below the local time. Record both, plus each worker's ms a tile. |
| 2 | A cheap view, under the threshold | Same frame time as with the mode off, and no network traffic. |
| 3 | Pan and zoom during a heavy frame | No tile of the old frame appears. No worker starts another tile of it. |
| 4 | Stop one worker during a frame; stop the master during a frame; unplug the network | The frame finishes here, without a hang. The mode recovers after the park time. |
| 5 | One worker much slower than this machine | Never slower than local for more than two frames in a row (the park rule). |
| 6 | Render the same view on this machine alone, at the same size and quality, without a watermark | Same pixels as the cluster frame. |
| 7 | A batch job running on the same cluster | Live frames stay quick, and the batch job still finishes. |

**Step 3 — refine from the numbers**

Change only what a measurement points to:

- tile size (192 px), threshold (300 ms), and the first local share (0.34);
- the slow rule (1.1x plus 50 ms, twice in a row) and the park times (30 s and 10 s);
- the poll wait (100 ms), the call timeout (5 s) and the reply cap (32 MB) on a slow link; raw BGRA is
  about 8 MB for a 1080p frame and 33 MB for 4K, so check whether tiles need compression;
- the build check: the master checks the workers' build, but not the viewing machine's, which renders
  tiles of the same frame.

**Done when:** steps 1 and 2 pass, the numbers are in the §9.1 row and in a comment on #2200, and help
(Distributed guide §10.1) matches any changed default. Then decide the order of #2336 (classic and deep
families) and #2337 (look-ahead cache on workers) from the measured gain, and close epic #2195.

**Effort:** high for the tests; xhigh if the results call for changes to the scheduling or cancel code.

### 8.2 Phase 5 — balanced rotation

Rotate across the tracks below. Rules:

- One batch (2-5 issues) per track per turn. Never more than two batches in a row on the
  same track.
- Every fourth batch is a **debt batch**: bugs from *Intake* (§9.2), plus anything left
  from phases 1-3.
- Respect the WIP limit (§2): at most two epics in active development.
- Within a track, keep the order shown; dependencies are stated in each issue.

| Track | Epic | Order |
|---|---|---|
| **T-PHY** Physics refinement | #2048 | #2053 P5 (F-J) → #2283 → #2051 P3 → #2052 P4 (F-I) → #2050 P2 Kerr → #2405 fate presets → #2406 particle view (F-G) → #2408 Hénon–Heiles deep zoom |
| **T-ORB** Orbital chaos | #2148 | (B1 #2149 done in 3B) → #2150 B2 → #2153 B5 → #2151 B3 → #2152 B4 → #2154 B6. B2 / B3 after spike #2286; B3 also after #2406. |
| **T-COS** Cosmic Web II | #2134 | #2156 A0 (general FFT, F-E) → #2135 A1 → #2137 A3 → #2138 A4 → #2140 A6 → #2136 A2 → #2142 A8 → #2143 A9 (after #2052) → #2139 A5 → #2141 A7 / #2144 A10 / #2145 A11 (after #2286 and #2406) → #2146 A12 → #2147 A13 → #2416 early-universe presets (medium; can go with #2405) |
| **T-DYN** Dynamical systems | #2233 | #2236 O3 → #2237 O4 → #2239 P1 (uses F-H) → #2240 S1 (uses F-D) → #2238 O5 → #2241 F1 → #2242 F2 → #2243 F3 (uses F-E) → #2244 F4 |
| **T-GPU** GPU performance | - | #2422 (bug, next debt batch) → #1494 → #1375 → #1371 → #1350 → #1385 → #1388 → #1390 → #1392 → #1289 → #60 → #1529 (only if measured worth it) |
| **T-3D** 3D, scenes and stereo | #1533 | #2418, #2424 (bugs, next debt batch) → #1534 B1 → #1535 B2 → #1536 B3 → #1537 B4; #1526; #568, #706, #1279, #1280, #1281; #109, #1020; #191; #1277, #1278; #2425 point cloud export |
| **T-PAL** Palette Builder 2 (added 2026-12-25) | to file | P1 shell → P2 Extract / Filters → P3 palettes list + stops table (locks kept on re-extract by default; stop edits in undo) → P4 Analyse → P5 Create → P6 Export window → P7 hosted / picker mode + Fractal section → P8 help. Needs Phase 4U (F-R, F-S, F-U, F-Q). Design: boards 75–80, `Docs/Design/UI-Redesign-2026-11/18-Palette-Builder.md`. Then #1307 (T-INF) ships the new app. |
| **T-FRO** Frontier fractals | #850 | #930 → #931 (spike #2183: go, all d, no tables); #904; #868 (design-gated); #1092; #2410 any thin lens (F-F) → #2411 sky through the fractal; #2413 Buddhabrot period map; #2419 brane presets (medium; can go with #2405, #2416 and #2453); #2453 Potts magnet presets → #2452 free energy channel; #2456 engraving theme (after #2455); #2478 spike: branes with tension **done 2026-12-29**, no slice ([report](EOW-Branes-Spike.md) section 8) |
| **T-INF** Cross-platform and infrastructure | #350 | #2427, #2428 (bugs, next debt batch) → #2429 → #2430; #1288 → #1307 (after T-PAL, so the packaged app is the new one) → #117 → #58 → #44 → #63 → #71 → #72 (designed: boards 56–61, `15-Character-UI.md`) → #75 (after Phase 4U, re-scoped to the new UI code) → #432 → #351-#355 (C++ codegen); host runs #1286, #1287, #61 need the user's Linux / macOS hosts |

### 8.3 Hardware and visual sign-off queue (HW)

Needs the RTX 5080 box (Intel Core Ultra 7 + RTX 5080), the user's eyes, or another host.
No code, so no suite, unless a sign-off turns up a fix. Schedule these whenever a session
runs on the 5080 box.

| Item | Where | Closes |
|---|---|---|
| #1789 deep-route calibration on another machine | RTX 5080 | #1789 → #1665, #1663 |
| #1820 float-exp GPU LA kernel as a calibration candidate | RTX 5080 | #1820 |
| #1265 modern-GPU performance sign-off | RTX 5080 | #1265 |
| #1386 wavefront Auto constants on other GPUs | RTX 5080 | #1386 (seed part may need code) |
| #2280 / #2279 NaN-step sign-off (from 1A): `--odegpuprobe nanstep`, `--bhgpuprobe nanstep` before (`461edb20`) and after (branch tip). Done 2026-12-19 (§5 1A). Left (optional): `--odegpuprobe` and `--bhgpuprobe` parity and timings | RTX 5080 | #2280 (with the PR) |
| 1Cb sign-off (#2296, #2294, #2295, #2278). **Run 2026-12-19 on PR #2300:** #2294 met (VRAM); S1330 and S1342 pass; S1340 fails at 0.91x because the bands stay latency-bound. **Left, on the calibration follow-up** (branch `perf/shallow-calibration-2296`, Release build): `--gpubandprobe shallow` (every shader calibrated, worst case ≤ 200 ms per budget's worth); `--gpuperiodicityprobe speed` at the default, then with `FF_SHALLOW_BANDROWS=4096` (#2296's done-when: the two agree within noise); `dotnet test Server.Tests --filter "FullyQualifiedName~S2296"`; then the three sized speed checks (row below). **Re-run 2026-12-19 on PR #2301:** every shader calibrated, worst case 100–106 ms per budget's worth; the probe's 12 FAILs were its own stale "≥ 2 bands at 1080p" check (fixed: at least work / budget); periodicity default = one band for #2296's table (done-when met), cap-100k frames over the budget still pay per-band tails (whole set 6 bands 3.4x); S2296, S1342, S1330 pass; S1340 inconclusive (too fast), so #2295 is decided from `--gpuwavefrontprobe` numbers, not S1340. **Signed off 2026-12-20 on main:** `--vulkanplacementprobe` Auto = VRAM (0.10-0.16x host); S1342 pass (bulb 7.4x), S2294 pass; #2294 and #2278 closed | RTX 5080 | #2296, #2295, #2278 |
| #2295 (branch `perf/shallow-wavefront-2295`, Release build): `--gpuwavefrontprobe` (prints "tuned now: …" with every candidate's time; expect a default column ≥ ~0.9x on every view and the tuned pick not slower than the 2^18 column; **run 2026-12-20:** 131072 threads, default 0.86–1.52×, losses only on ~0.1 ms frames); `dotnet test Server.Tests --filter "FullyQualifiedName~S2295\|FullyQualifiedName~S1340"` (S1340's speed check may still be inconclusive there: every view under its 30 ms floor) | RTX 5080 | #2295 |
| #2302 (branch `perf/band-tails-2302`, Release build): `--gpuinfo` (the 5080's compute preemption granularity and each kernel's band target: 1000 ms only at "instruction"); `--gpubandprobe long` (one controlled ~1.5 s single dispatch per backend, three runs; move a window meanwhile: the desktop should stay smooth, no TDR); `--gpuperiodicityprobe speed` with default bands and with `FF_SHALLOW_BANDROWS=4096` (the three cap-100k rows within noise of one band); `--gpubandprobe shallow` (bounds at the device's target); `dotnet test Server.Tests --filter "FullyQualifiedName~S2302\|FullyQualifiedName~S2296"`. **Run 2026-12-20:** compute preemption dispatch (graphics pixel), both targets 100 ms, LUID matched; `long` skipped both backends; cap-100k rows unchanged (whole set 39.0 / 44.5 ms default against 11.9 / 12.7 one band, D3D11 / Vulkan); `shallow` bound kept (~100 ms a band, limit 200); 68/68 tests. No-go: #2302 closed as the spike result | RTX 5080 | #2302 |
| #2278 confirmation (from 1B): on branch `fix/test-signal-1b`, run `dotnet test Server.Tests --filter "FullyQualifiedName~S1330PanReuseTests.A_Small_Pan\|FullyQualifiedName~S1340GpuWavefrontTests.Mixed_Views\|FullyQualifiedName~S1342GpuPeriodicityTests.Interior_Heavy" --logger "console;verbosity=detailed"`; each must pass or report inconclusive. A route still slower at the sized frame gets its own `Auto` issue. **Run 2026-12-20 on main:** S1342 pass, S1330 and S1340 inconclusive (under their floors); GT 710 all three pass; #2278 closed | RTX 5080 | #2278 |
| #2274 / #1327 confirmation (from 1F): on branch `perf/vulkan-device-local-1f` (Release build), `--vkmemprobe` and `--vkmemprobe 1920 1080` (each kernel's `host` row is the layout before; expect `auto` well ahead on the raymarches and the ODE trace, and "same as host" on every row); `--usvolprobe 960 600`, `--odegpuprobe 960 600 usersystem` (Vulkan rows against D3D11 hardware: #2274's table had them 10-20x behind); `dotnet test Server.Tests --filter "FullyQualifiedName~S2274\|FullyQualifiedName~S1228\|FullyQualifiedName~S2294"`. The PR leaves both issues open; close them on this run | RTX 5080 | #2274, #1327 |
| #2310 Physics Lab crash (branch `fix/physics-lab-picker-recursion-2310`, Release build): open the Physics Lab and pick systems in its header picker, switching back and forth between "Restricted three-body" and others (and saved systems) a dozen times; no crash. Also #2311: choose Nebulabrot, open Params (Channels page), drag both band dividers; no crash. To catch a stack trace if either recurs, launch `FracturingFog.com` from `cmd` with `2> ff-stderr.txt` | RTX 5080 | #2310, #2311 |
| #1282 GPU deband dither | visual | #1282 |
| #1290 Acid Warp auto-VJ fade and cross-fractal warp. **Signed off by the user 2026-12-19:** auto-VJ and cross-fractal warp both check out. Note: with Beat enabled, the time between changes seems short | visual | #1290 |
| #1284 EXR read check in Blender / oiiotool | third-party tool | #1284 |
| 3F confirmation (branch `perf/gpu-deep-host-2206`, Release build): `--deephostprobe 1920 1080` (the D3D11 InPT total near its GPU time, was ~221 ms for ~23, and the colour check green on both backends); `--deephostprobe 3840 2160` with `FF_DEEPHOST_VIEW="i 1e15"` and `FF_DEEPHOST_CHECK=0` (a light 4K frame, GPU colour against CPU colour). **Run 2026-12-24:** the light view (`i 1e15`) at 4K 57.6 → 18.5 ms (D3D11) and 60.1 → 19.1 (Vulkan), at 1080p 21.8 → 7.6 and 22.7 → 6.5; in-app smoke test green apart from the slow poster (#2362, also on main). **Done 2026-12-24:** InPT at 1080p on D3D11 ~221 → 24.7 ms; the colour check is 0.000 % past tolerance on all four views and both backends (largest difference 2 levels) | RTX 5080 | #2206, #2028 (closed) |
| #2439 the picture drawn by Avalonia (branch `feat/composition-surface-2439`, Release build), with a visible desktop. `FracturingFog.com --rendersurfaceprobe` (no BAD line); `dotnet run -c Release --project Probes/RenderSurface -- pixels pace slow stall big auto idle` with `FF_RSP_ROUTES=native,upload,app` (`app` as quick as `upload`, `auto` stays with Avalonia on the RTX 5080 and goes to the native window in the largest view on the GT 710). Then by hand: drag, wheel, right-click menu, Toy / Mini / Terminal / side by side, a drag to another screen. **Run on the GT 710 over remote desktop 2026-12-28:** no BAD line, `auto` goes to the native window at 3360x1320 after 1.5 s and stays with Avalonia at 1920x1080 ([Render-Surface-Spike.md](Render-Surface-Spike.md) §9). **Run on the RTX 5080 2026-12-28:** no BAD line, smoke test by hand green, 91 frames a second at 10 ms of work (67 before), `auto` stays with Avalonia at every size | GT 710 at the machine | #2439 |
| U-S1 render surface (#2433, PR #2440). **Run on the RTX 5080 2026-12-27:** no BAD line, the go stands. **Left:** the GT 710 at the machine, a screen of 60 Hz or 4K, and a screen really set to more than 100 % (#2437, fixed, checked with a pretended scale only). At the machine, not over remote desktop, `dotnet run -c Release --project Probes/RenderSurface -- all`, then `-- pace slow big`. What it has to answer: [Render-Surface-Spike.md](Render-Surface-Spike.md) §8. | GT 710; any scaled, 60 Hz or 4K screen | #2437, #2438 and #2439 use the numbers |
| `--gpudeepperiodprobe` (Release build, main): the RTX 5080 draws `nucleus3` at 1080p in 1.4 ms of GPU time on D3D11 and 30.6 ms on Vulkan. The probe says whether both take the periodicity exit and whether the frames agree. **Run 2026-12-24: OK.** Every kernel gives the same frame with the exit off, on and in diagnostic mode on both backends, and `nucleus3` at 1e40 takes 1.1-1.3 ms on both (128-354 ms without the exit). So the exit is not the cause of the gap, which was seen at 1e28; its cause is open | RTX 5080 | follow-up to #1809 / #2028 |

---

## 9. Status board

### 9.1 Batches

State: `next`, `active`, `PR #N`, `done`, `blocked (reason)`.

| Batch | State | PR(s) | Left / next step |
|---|---|---|---|
| P0 | done (2026-12-18) | #2288 | Closed #389, #1305, #1408, #1298, #1530, #1705, #1638, #863 (#868 stays open alone). Ticked #2159, #2195, #1667; status notes on #1756, #2077, #2048. Stale branches: all 7 patch-equivalent to `main`, deleted with the user's OK. `nova-early-outs-report.md` stays local (user decision). |
| 1A | done (2026-12-19) | #2292 | #2280, #2279 fixed (shared `GpuFiniteSource`); RTX 5080 nanstep sign-off done (fails before, passes after, Debug and Release). Full suite 2026-12-19: 11,817 passed, 5 failed, 18 skipped (48.5 min); the 5 pass on their own and are load flakes outside the change (#1743, #2174, #2291). Optional on the RTX 5080: `--odegpuprobe` and `--bhgpuprobe` parity and timings. |
| 1B | done (2026-12-19) | #2297 | Branch `fix/test-signal-1b`. Root cause of the live-host "no frame" flakes (#2174, #1932): live frames wait on the thread pool, and its queue stays full in the parallel phase (the 24 parallel-phase live-host classes alone fail a frame wait 2 of 2 runs; with min threads 256, 2 of 2 pass). Those classes now join the serial `LiveRenderHostCollection`; guard `S2174LiveHostSerialTests`; rule in CONTRIBUTING. #1743: S1269 times the call on its own thread. #1770: best of three drags for the timing checks. ShellQuoting cancel test: 300 s child, 120 s bound. #1353, #1752: no pool or clock dependence found, comments only (left open). #2278: speed checks sized per device (`DeviceSizedWorkload`, 30 ms floor; inconclusive below it at the largest size); GT 710 passes, RTX 5080 confirmation in the HW queue. #2291: JobStore holder on its own thread; trace order goes through `UploadQueued` (CalcEnd is stamped after the upload is queued, so it is not ordered before UploadStart). Full suite 2026-12-19: 11,826 passed, 0 failed, 18 skipped (48 m 21 s; 1A took 48.5 min). RTX 5080: the three #2278 checks still fail at sized frames; filed #2294 (Vulkan periodicity / output placement), #2295 (shallow wavefront), #2296 (shallow TDR bands make fast GPUs latency-bound; D3D11 frames 1.4-13.6x slower than one band). #2278 stays open (S1330 on the 5080 box). |
| 1C | done (2026-12-19) | #2299 | Branch `fix/deep-orbit-1c`; all five done. #1826 / #1828: one deep reference orbit per view (`SharedReferenceOrbit`, copy-on-write; `FF_SHARE_ORBIT=0` turns it off); arrays hold only the tier's limbs (QD 1e30 9.5 → 5.4 s, OD 1e60 45.6 → 18.1 s; QD orbit 122 → 68.7 MB). #1827: the next morph click waits for the new layer's frame (`MorphClickGate`; "ignore", not queue). #1426: partial-solid rescue for formula caps only (in-set ≥ 0.2 % and ≥ 2 % escaping in the cap's last octave; climbs while each ×4 colours ≥ 0.5 % and ≥ 10 % of the black, work-bounded); 41 of 158 built-in regions were partly black at the Standard formula cap; saved region counts are left alone; D3D11 counts on the GPU; Command builder seeds the raised count. #1954: GeneralFinder accepts a root only at double's noise level, else PastDouble → DeepGeneralFinder. Found on the way: #2298 (SIMD periodicity misses non-power-of-2 periods). Visual regression: all Mandelbrot cases unchanged; `apollonian-default` differs (deterministic; the baseline predates #1974, which changed Apollonian's pixel scale, and this batch touches no Apollonian code). |
| 1Cb | done (2026-12-20) | #2300, #2301, #2303, #2304 | All six closed: #2294 and #2278 signed off on main 2026-12-20 (5080: Vulkan Auto = VRAM, S1342 pass, S1330 / S1340 inconclusive as too fast; GT 710: all pass). Before: #2302 closed as a no-go spike (PR #2304): band target from compute preemption (1000 ms at instruction granularity, else 100 ms); the RTX 5080 reports dispatch granularity and the GT 710 DMA buffer, so neither changes and the 5080's band tails remain; overlapping and resumable bands parked as idea cards. Still open in 1Cb: #2278 and #2294 (5080 sign-offs). Before: #2302 on `perf/band-tails-2302`, 5080 run pending (§8.3). #2295 closed by PR #2303: the shallow schedule tuned once per device (one thread per pixel or the wavefront's best thread count; GT 710 8192 / 32768 threads, light frames 0.81 → 0.91×, probe views 0.91–1.98×; RTX 5080 131072 threads, 0.86–1.52×, losses only on ~0.1 ms frames). #2302 (band tails) waits for a spike. Before: Calibration follow-up on `perf/shallow-calibration-2296`: the first frame of a shader over 2.5e8 iteration-pixels runs a short all-interior synthetic frame of it (periodicity off, every pixel to the cap). The budget is 100 ms of that worst-case rate, and a heavy shader's floor is cut so a floor band stays ≤ 500 ms. On the GT 710 the orbit colour kernel went from 1.0–1.5 s worst case to 0.49 s; base and colour stay at the floor. 5080 re-run on PR #2301 (§8.3): calibrated to within 6 % of the worst case; #2296's evidence table matches one band; frames over 100 ms of worst-case work still band. Before: branch `perf/fast-gpu-1cb`; code done, RTX 5080 runs pending (§8.3). #2296: shallow band budget learned per shader (`ShallowBandBudget`: 100 ms × the best measured rate, ×4 a frame at most, 1e9 floor, 1e12 ceiling; sampled frames count steps with a compile-time kernel variant, others run the old kernel; `FF_SHALLOW_ADAPTIVE=0` = fixed budget); GT 710 stays at the 1e9 floor, frame times unchanged. #2294: Vulkan `Auto` times both output layouts once per device and driver and keeps VRAM only when ≥ 10 % faster (`VulkanOutputPlacement`, stored in the shader cache; `host-outputs` = old Auto); GT 710 keeps host (3.22 vs 4.55 ms). #2295: measurement only, after #2296 / #2294 land on the 5080. #2278: S1330's pan cause found and fixed: the pan's wholly exposed rows shared one row chunk (one thread), so full / pan ≈ Height / (rows × cores); pans now take one row per work item (GT 710 box 5.8x → 13.4x). #2298: SIMD rows compare every iteration (one mask for escape and match, integer lane counter); every output hash unchanged, exterior time flat, period-3 bulb 9,878 → 3 ms. |
| 1D | done (2026-12-20) | #2306 | Six issues on `fix/export-grade-2290`, one commit each (see the 1D notes). Full suite 2026-12-20: 11,999 passed, 0 failed, 17 skipped (23 min). |
| 1E | done (2026-12-20) | #2308 | #1311, #1688, #1313 on `fix/batch-parity-1e`, one commit each (see the 1E notes). Filed #2307. Full suite 2026-12-20: 12,016 passed, 0 failed, 17 skipped (23 min). |
| 1F | PR #2309 merged; HW pending | #2309 | #2274, #1327 (see the 1F notes). Full suite 2026-12-20: 12,022 passed, 0 failed, 18 skipped (50.5 min). Left: RTX 5080 run (§8.3); both issues close on that run. Crash fixes from testing: #2310, #2311 (PR #2314, merged). |
| 2A | - | - | Suite-window filler. |
| 2B | **PR #2352 merged (2026-12-23)** | #2289, #2352 | #2163 merged in PR #2289. Rest of the batch (2026-12-23), as built in Physics-DSL-DesignPlan §8.21-§8.23: #2049 part B (opt-in solid blocks for all nine basin families, on the GPU too for the seven that have a kernel: median 1.9x on the CPU over 40 presets, 4 of them with a missed island of 1-80 px at 320x200) and its GT 710 numbers (Magnetised BH fp32 0.9-1.7x; fp64 20-50x slower than the CPU; no Intel UHD at hand); #2249 (maps, attractors, sections on the GPU: 0 interior pixels differ, fp32 up to 27x). Found on the way: #2348 (pass length and Auto on slow-double GPUs) and #2349 (tiny error estimate) fixed here, #2350 (two fp32 frames differ by a few boundary pixels) filed. Full suite (xunit exe, verbose) 2026-12-23: 12,618 tests, 6 failed, 18 skipped, 55 min. All 6 pass alone, three runs of three: S2302 (#2312), four S1759 pacer tests (#2342) and S2268's cancel test (#2351, filed). RTX 5080 smoke test green (user). After merge, tick P4's follow-up #2249 in #2159 and P1 in #2048. |
| 2C | done (2026-12-21) | #2321, #2322, #2324 | #1670 and #1671 done (PR #2321, at high, user's choice). #2224, #1672, #2018 done (PR #2322, medium); Env epic #1667 closed. #2223 done (PR #2324, xhigh, with the poster preview fix); #2223 and #2077 closed. |
| 2D | active: #1769 + #1759 merged (PR #2327); #1758 measured no-go, #2328 fixed and live-traced on both machines (`perf/present-overlap-1758`) | #2327 | Live trace 2026-12-22 (GT 710): #1769 and #1759 hold; #1758 adds latency, split off by the user's choice (reverted on `perf/frame-pipeline-2d`, rework on `perf/present-overlap-1758`). Filed #2325 (final frame slow to cancel), #2326 (DynamicResolution level 0 on ~95 ms pans). Full suite after the split 2026-12-22: 12,146 passed, 0 failed, 18 skipped (51 min). Left: the PR for #1769 and #1759 (opened); #1758 rework (overlap only when calculation is the bottleneck; count only the paced frame's Present) and its own live trace. |
| 2E | done (2026-12-22) | #2334 | #1761: orbit move 15 → 2 property changes, frame refresh 49 → 0 when nothing changed. #1760: Math Plane 3D drags skip the quality AA (AA settle after), the AA now works (it was a no-op: #2330 for two more calculators), raster in row bands (1080p Mandelbulb mesh 54 → 21 ms). #1763: per-stage `PostStage` trace; full-res snapshot swaps instead of copying (4K plain 7.5 → 4.1 ms). #1764 survey (medium): box zoom and type switch clean; grade sliders and Mandelbrot colour edits block the UI thread (#2332); colour / parameter edits trigger unpaced (#2333). Full suite: 12,164 passed, 3 failed (S2302 flake #2312; S1765 pool-starvation flake, filed #2331; MathPlane3DHeavy drag, a real regression from the parallel raster, fixed by binning triangles per band), 18 skipped (51 min). Second suite after the fix: 12,166 passed, 1 failed (S2302, #2312), 18 skipped (52 min). RTX 5080 live trace (1280x728, High): Math Plane 3D drag frames one sample (2.2-2.6 ms calc), the AA settle (torus 18-24 ms, Mandelbulb mesh 37-72 ms) starts on each landing and the next move cancels it (474 of 544; stops p50 5 ms, p95 9 ms after the move), the last one lands; UI lag p95 ~1 ms; 3440x1297 2D pan with grid + watermark 112-120/s, post pipeline 1.3 ms, no full-res snapshot copy. GT 710 trace (over RDP, High): Math Plane 3D at RDP's 30-34/s (torus calc 4.6 ms, Present 25 ms), AA settles cancelled 6.8 ms p50 / 9.7 ms p95 after the next move, mesh settle 195 ms lands when the drag pauses; 3440x1303 2D pans 27-30/s from previews with finals ~1.1 s and gaps to 341 ms (the #2325 / #2326 pattern, not new); post pipeline 3.6-4 ms there. Left: the PR. |
| 2F | done (2026-12-22) | #2335 | #2199: exact sub-rect cluster tiles for the physics / basin families (`ISubRectRender`, `TilePlanner.PlanImageSubRect`, host policy `SubRectTiling`; worker re-checks). 11 families tile pixel for pixel (`S2199SubRectTileParityTests`, incl. High AA: AltJitter now uses the frame's pixel); refused: solid blocks, BH DD edges, ring section view, BH / Wada GPU trace, Relief 3D, adaptive AA, adaptive HE, moire, position-dependent backdrops, stereo / depth; Microlensing (ray shooting) not tileable. In-process `--cluster-scale` on the 12-core dev box: Henon-Heiles 1280x720 1.58x (2 workers) / 1.31x (4); BH shadow 1080p 1.09x / 0.88x (each render already uses every core: gains need separate machines). #2198: look-ahead frame cache for region animations (App Settings, off by default): background renders of frame k = pose at k / fps (the batch video's rule), loop = LCM of the tracks' repeats, Wait / Drop, MB budget with eviction behind the playhead, fresh cache on any change (fingerprint of the poster request + colour map; nothing old presented after a change notice). `--animcacheprobe` (Henon-Heiles 640x360, 2 s loop): cached frames equal `BatchRenderer.RenderOneFrame` exactly; warm-up 98.8 s (1.65 s a frame, 60 frames shown meanwhile); cached loop plays 29.6 frames/s at 30 against 0.61 live. Found and fixed: `FractalParameters.Clone` dropped four User Bulb non-escaping DE settings. Full suite: 12,208 passed, 1 failed (S1668: the probe's `FF_ANIMCACHE_TYPE` missing from the env-var catalog, fixed), 18 skipped (51 min). PR #2335. RTX 5080 smoke (2026-12-22): cached physics frames far slower than live (first frame ~1 min): the cache rendered through the export request (region GPU render switch off, so CPU fp64, plus temporal AA) while live playback runs fp32 on the GPU. Fixed: App Settings *Render cached frames* (As the live view, default: live precision + Ctrl+G; As a batch video: exact `--batch --animation` frames), no temporal AA in either (a video frame runs none). Probe now installs the GPU backends: Spinning Binary 160x90 on the GT 710 Live 869 ms (GPU) vs Final 2337 ms (CPU). RTX 5080 re-check: first frame quick, but Spinning Binary still crawled while Three Body was smooth. Cause: built-in animations loop every 25 s (750 frames at 30 fps, about 6 GB at 1080p), so the 1 GB budget never held the loop and the cache rendered full-size frames for ever; Wait crawled at 1/30 s of animation per render. Fixed (user chose auto-fit): budget 0 = automatic (a quarter of RAM, 512 MB to 16 GB); frames cached at the size that fits the loop (down to 25%), bilinearly scaled up on present; a loop that fits fills coarse to fine (every 32nd frame, then halves) and plays in real time showing the nearest cached frame; status shows pass, time to full speed and size; Wait / Skip only for loops that cannot fit or have none. Also fixed: straight Drop never presented (render-time average skipped dropped frames, lead stayed 0). Probe (Spinning Binary spin-up, 750 frames, 320x180, GT 710): Live 2.4 s a frame on the GPU vs Final 14.6 s on the CPU; first pass in 55.6 s, real time from there. Left: user re-check on the RTX 5080. |
| 2G | PR #2340 merged (2026-12-23); real-cluster test pending (§8.1b) | #2340 | #2200: live cluster mode (opt-in, Remote Render form, session only). Heavy live frames of the exact sub-rect families (#2199) go to the selected master's workers: `live.submit` / `live.poll` / `live.take` / `live.cancel`, priority tiles, raw BGRA in the poll reply; this machine renders its share with the worker's code and covers failed, unclaimed and straggling tiles (first copy wins). Only CPU frames over the threshold (this machine's last measured cost, default 300 ms); a cluster slower than this machine twice parks for 30 s, no worker or a lost connection for 10 s. Cancel drops queued tiles at once, late tiles are refused, no tile of a superseded frame is drawn (`S2200LiveCluster*Tests`). `--liveclusterprobe` (in process, 12-core dev box, Henon-Heiles 1280x720): merged frames equal the frame in one piece; speed-up 1.10x with 2 workers, 1.16x with 4 (they share this machine's cores; separate machines are the real case, not tested: no cluster available, see §7.1.1). Found by the probe and fixed: worker tiles were refused on a master with no job store. Mutation checks: every guard killed by its test (the live retry flag is moot: a failed tile is completed at once). Full suite (xunit exe, verbose) 2026-12-22: 12,269 tests, 3 failed (S2302 #2312 and S2274 #2339 load flakes, pass alone; the S2200 park test timed out under load, now in the serial collection), 18 skipped, 52 min; the first run crashed the test host (AccessViolation in LA4, #2338, not this change) and caught a WinExe glob gap (S1455, fixed). Follow-ups filed: #2336 (classic / deep families on the live cluster), #2337 (look-ahead cache on workers). |
| 2H | **PR #2343 merged (2026-12-23)** | - | #2261: ColorGen outcome inputs (fate, time, steps, final state, monitors, energy drift) on one per-pixel record for all ten physics types, CPU and GPU traces. #2262: shared fate shading, final angle and categorical drives. #2267: `CategoryColors` / `CategoryShade` / `PrimeBandColors` / `PeriodColors` per region and the legend with shares under Params. #1525: Billiard Rays `ray…` inputs on the same record. As built: Physics-DSL-DesignPlan §8.13-§8.16. Checks: pixel comparison per family and theme (`S2261`, `S2262`, `S2267`, `S1525` tests); 294 preset / theme renders of the categorical types hash the same after #2262 as after #1525. Full suite (xunit exe, verbose) 2026-12-23: 12,427 tests, 5 failed, 18 skipped, 53 min. The 5 are load flakes that pass alone, three runs of three: S2302 (#2312) and four S1759 pacer tests (#2342, filed). RTX 5080 smoke test green (user, 2026-12-23). |
| 2I | **PR #2345 merged (2026-12-23)** | #2345 | #2266: *Two Channels* theme kind, shared with Dual Orbit; as built: Physics-DSL-DesignPlan §8.17. FTLE x time waits for #2149. #2268: Math Plane `cloud` statement and the shared density accumulator (F-H, `Engine/Models/DensityAccumulator.cs`); as built: §8.18. Full suite (xunit exe, verbose) 2026-12-23: 12,488 tests, 2 failed, 18 skipped, 52 min. Both pass alone, three runs of three: S2302 (#2312) and the periodic-interior early-out time limit (#2344, filed; cause not proven). RTX 5080 smoke test green (user, 2026-12-23). |
| 3A | **PR #2346 merged (2026-12-23)** | #2346 | #2285: shared basin measures (F-B, `Engine/Models/BasinMeasures.cs`), fields, readout, `--basin-stats`; as built: Physics-DSL-DesignPlan §8.19. #2264 (C4): outline, entropy shade, three-outcome marker; §8.20. Billiard Rays left out (a pixel mixes rays of several gates). Full suite (xunit exe, verbose) 2026-12-23: 12,554 tests, 1 failed, 18 skipped, 52 min; the failure is S2302 (#2312), which passes alone three runs of three. RTX 5080 smoke green. |
| 3B | **PR #2354 merged (2026-12-23)** | #2354 | #2149: variational equations for all nine ODE basin families (on the GPU too for the seven that have a kernel), with MEGNO, FLI and FTLE as colourings, ColorGen inputs and a *Two Channels* pair; as built: Physics-DSL-DesignPlan §8.24. #2350 (GPU frames give the same bits whatever the pass budget, §8.25) and #2353 (user systems with functions: D3D11 fp64 build 119 s to 4.6 s, §8.26) in the same PR. |
| 3C | **PR #2355 merged (2026-12-24)** | #2355 | #2234: Lyapunov spectrum, launch-plane FTLE, declared invariants with drift, *Chaos at the view centre*; as built: Physics-DSL-DesignPlan §8.27. #2263: Lagrangian descriptors as colourings and ColorGen inputs, on the CPU and GPU; as built: §8.28. |
| 3D | **PR #2357 merged (2026-12-24)** | #2357 | Builds F-C. #2272: status-bar badges for every type (`FrameBadges`), the per-pixel flag buffer (`TrustField`) that #2265 and #2235 read, and typed sources for the status texts (seven calculators never reached the bar); as built: Physics-DSL-DesignPlan §8.29. #2265: the trust overlay (§8.30). #2235: `method` in the system text (symplectic, fixed step, CPU and GPU), the run report beside saved pictures and the convergence check (§8.31); O3 #2236 takes the report into its manifest. |
| 3E | **PR #2360 merged (2026-12-24)** | #2360 | F-N: two floats per number in the fp32 deep kernels (#2030) and the float-exp LA kernel (#1819). GPU LA kernels: periodicity early-out (#1809) and the climb back at stage boundaries (#1822). Scoring against exact arithmetic found two defects, filed and fixed in the same batch: #2358 (`QD.Square`, `OD * double`: with it fixed the period-448 bench view is recognised as periodic) and #2359 (`DD4.TwoProduct`). As built: `Docs/Deep-Zoom-Perturbation.md` and Period-Synchronised-LA-DesignPlan §4.8.1, §4.9. The deep-route calibration store has a new schema: each device measures once more. Full suite 2026-12-24: 12,973 tests, 0 failed, 18 skipped, 55 min. RTX 5080 smoke test green (user, 2026-12-24). |
| 3F | **done** (2026-12-24) | #2363 | `perf/gpu-deep-host-2206`, one commit per issue. #2206: the D3D11 band wait no longer sleeps a clock tick with little work queued (64×1080 in 135 bands: 185.6 → 49.3 ms). #2028: deep frames are coloured on the GPU, the other buffers follow on demand (GT 710, 4K: D3D11 683 → 589 ms). #2014: the JIT part went with #2038, the rest is the cost of #1613's correct pixels (0.7.1 had 4.1 % of the picture wrong, now 0.1 %); no code. Filed #2361, #2362. Full suite 2026-12-24: 13,023 tests, 3 failed (S1661 read its buffers after disposing the kernel; test fixed, passes), 18 skipped (57 min). |
| 3G | **done** (2026-12-24) | #2366 | `perf/deep-families-1253`, one commit per issue. #1936: Magnet rebases onto its fixed point z = 1 (one reference instead of 4-8, no glitched or direct pixels left). #1938: skip tables for Phoenix, Spider and `prev` formulas (640×360 at 1e250: 1,466 → 124 ms and 8,388 → 1,439 ms). #1940: Transcendental Julia past 1e11 on the engine (1080p sine 1e40: 2.3 s). #1952: Explore ▸ Find past 1e13 for User Equation, base-d angles and the Julia morph. Filed #2364, #2365. |
| 3H | **done** (2026-12-25) | #2374 | `feat/calcgen-parity-3h`, one commit per issue. #1979: in-set pixels whose orbit repeats stop early in every escape-time family. #1980: the opt-in chaos early-out for User Equation (off by default). #1811 and #1814: solid-region skipping for the generated polynomials, adaptive anti-aliasing for the generated and the remaining 2D families. #860: "Bail if" is compiled into generated calculators. Filed #2368, #2369 and #2373; found and fixed #2370, #2371 and #2372. |
| 3I | **done** (2026-12-25) | #2383 | `feat/equation-dsl-3i`, one commit per issue. #2127: an escape in one step past the largest number is worked out from its logarithm, and the smooth count can measure the degree (Makin's method). #2128 built F-D: `hash(x)`, `hash(x, y)` and `rand(seed)`, the same numbers live, compiled and in batch. #2129: Samples runs each pixel of a random equation up to 4096 times and shows the escape fraction, mean count or spread; a random seed draws other numbers. #2130: a flame's maps can be equations (Own maps, with a constant `c`), plus the presets Julia Inverse and Julia Coral. Found and fixed: #2377; the Apollonian regression baseline (#1974). |
| 3J | **done** (2026-12-25) | #2387 | `feat/user-bulb-3j`, one commit per issue. Built at high: #2228 (the user's own distance and `offset` for the non-escaping estimator, a \|z\| limit, the Amazing Octahedron as a saved bulb), #2318 (taken in: every bulb setting in regions, `--param` and the Command builder), #274 and #275 (loose pieces and colours in the mesh export). Built at xhigh: #2229 (Amazing Octahedron as a 3D type of its own, with a GPU kernel), #1202 with #2385 (trap, escape angle, final magnitude and component colours on the GPU; the default trap colours the surface), #115 (DE mode Analytic gives every quaternion polynomial its exact distance). Found and fixed: #2384. |
| 3K | **done** (2026-12-26) | #2389 | `feat/fragmentarium-import-3k`, one commit per issue. Built at high: #2230 (a Fragmentarium script's controls, presets, camera and light). Built at xhigh: #2231 (the script's `DE` as step, dr body and distance body, checked against the script at 200 points; a distance taken once at the end; `asin acos atan atan2`). Found and filed: #2388. A second pass of the import is a card in the [Idea Parking Lot](Idea-Parking-Lot.md). |
| 3L | **done** (2026-12-26) | #2391 | `feat/three-body-3l`, one commit per issue. Built at high: #2282 (Relief 3D height from a physical field: potential or time). Built at medium: #2284 (Manev-type Copenhagen presets, 5 to 13 points). Filed: #2390. |
| 3M | **done** (2026-12-26) | #2393 | `feat/billiard-rays-3m`, one commit per issue; the three high issues first (#1522, #1523, #1532), then #1524 and #1528 at medium. Built: #1522 (which crossings count when Escaped mode classes a ray), #1523 (hover a pixel to see the rays through it), #1532 (mirrors as solid shapes in Relief 3D), #1524 (Sweep motion: a video of the rays arriving), #1528 (layout editor: undo / redo, snap grid, typed positions). |
| 3N | **done** (2026-12-26) | #2396 | `feat/batch-cli-export-3n`, one commit per issue. Order: #2388, #2390, #1470, #1283, #1546, #2027, #1210 at medium, then #1649 and #773 at high. Built: #2388 (an equation that does not compile stops a batch render), #2390 (the relief mesh is built from the height chosen in Height from), #1470 (denoiser quality), #1283 (flatten over a colour), #1546 (watermark data fields), #2027 (live anti-aliasing samples), #1210 (benchmarks and tests in the Command panel), #1649 (Kalles Fraktaler formulas and turned views), #773 (live audio recorded to a WAV file). Found on the way and fixed: #2394 (a GPU pass waited for ever after a driver reset), #2351 (test flake). Full suite run, RTX 5080 smoke test green. Its fast test set found #2397, #2398 and #2399, all fixed and confirmed there. |
| 3O | **done** (2026-12-26) | #2400 | `feat/control-center-theme-3o`, one commit per issue. Built: #2111, #780 (the Library already exported one item; added: a .json file into one kind), #1245 (F8 pause / resume, Shift+F8 stop, one clock for every live animation), #2361 (the GPU draws the Painted themes' channel overflow, which is their look; Solar Wind MOD matches the CPU; Pastelly no longer divides by the distance). Full suite 14,345 passed, 0 failed; RTX 5080 smoke test green. |
| 3P | **done** (2026-12-27) | #2401 | `feat/forms-3p`, one commit per issue. Built: #872 (every part of a random theme has its own switch, not just the stops), #1438 (the Julia morph path is a clickable list that can be cleared and saved with a region; a Julia morph video, slideshow and batch motion flies through it; Detect period can box the minibrot). Full suite 14,424 passed, 0 failed; RTX 5080 smoke test green. |
| 3Q | **done** (2026-12-27) | #2404 | `feat/docs-3q`, one commit per issue. Built: #533 (audio docs checked against the code), #1474 (expansion prompts brought up to date), and two bugs found on the way and added by the user: #2402 (the Fractal synth plays again, with a drum on the beat), #2403 (the beats alone pace a slideshow that follows the music). Full suite 14,448 passed, 0 failed; RTX 5080 smoke test green. |
| 4 | **active** | - | Spikes in the order of §8.1. #2286 **done** (2026-12-27, PR #2407): go; three prototype system texts, F-G specified, follow-ups #2405 and #2406 filed. #2133 **done** (2026-12-27, PR #2409): go, with a limit (deep pictures of most flows are stripes); report [ODE-Deep-Zoom-Spike.md](ODE-Deep-Zoom-Spike.md), follow-up #2408 filed. #2131 **done** (2026-12-27, PR #2412): go; report [Mandelbrot-Lens-Spike.md](Mandelbrot-Lens-Spike.md), F-F specified, slices #2410 and #2411 filed. #2132 **done** (2026-12-27, PR #2414): go, simpler (visits counted by n mod p); report [Spectral-Buddhabrot-Spike.md](Spectral-Buddhabrot-Spike.md), slice #2413 filed. #2183 **done** (2026-12-27, PR #2415): go, one engine for every cusp of z^d + c, no tables; #930 rescoped. #2190 **done** (2026-12-27, PR #2417): go; fractal maps of starting fields and preheating charts run as User System texts; report [Early-Universe-Spike.md](Early-Universe-Spike.md), slice #2416 filed. #2191 **done** (2026-12-27, PR #2420): go; reflections in the boundary circles run as a User Equation, dimension to 8 digits and more; report [EOW-Branes-Spike.md](EOW-Branes-Spike.md), slice #2419 and bug #2418 filed. #1527 **done** (2026-12-27, PR #2421): R&D §2.5 corrected. #1271 **done** (2026-12-27, PR #2423): the 1e100 limit stays; report [OD-Orbit-Accuracy.md](OD-Orbit-Accuracy.md), bug #2422 filed. #66 **done** (2026-12-27, PR #2426): go as an export; report [Point-Cloud-Spike.md](Point-Cloud-Spike.md), slice #2425 and bug #2424 filed. #70 **done** (2026-12-27, PR #2431): go; report [Large-Files-Spike.md](Large-Files-Spike.md), slices #2429 and #2430, bugs #2427 and #2428 filed. #2433 (U-S1) **done** (2026-12-27): go, by upload instead of a shared texture; report [Render-Surface-Spike.md](Render-Surface-Spike.md), slice #2439, bugs #2437 and #2438 filed. RTX 5080 run **done** (PR #2440 merged): the go stands. #2437 **done** (2026-12-27, PR #2442): the render has the screen's real pixels. #2438 **done** (2026-12-28, PR #2447): one frame waits for the screen instead of three. #2434 (U-S2) **done** (2026-12-28, PR #2450): decline; report [Fluent2-Theme-Spike.md](Fluent2-Theme-Spike.md), bug #2449 filed. #2378 **done** (2026-12-28, PR #2454): go; report [Potts-Magnet-Spike.md](Potts-Magnet-Spike.md), slices #2453 and #2452, bug #2451 filed. #2381 **done** (2026-12-28, PR #2457): go; report [Engraving-Spike.md](Engraving-Spike.md), slice #2456 and bug #2455 filed. Next: Phase 4U. |
| 4U-A..4U-H | **active** (4U-G) | #2458, #2466 (4U-A), #2470 (4U-B), #2477 and #2483 (4U-C), #2490 (4U-D), #2500 and #2502 (4U-E), #2511 (4U-F) | `feat/polish-4u-g`. Phase 4U, §8.1a. Filed 2026-12-27: epic #2432, #2433 (U-S1), #2434 (U-S2), #2435 (U1), #2436 (U7). Move notes added to the 3O / 3P issues; #1276 closed as superseded by #2072. U-S1 is a go: #2439 (U4) filed. U-S2: Fluent2 declined. #2435 (U1) **done** (2026-12-28, PR #2458). #2459 (U2) **done** (2026-12-28, PR #2466): `Tools/FormRegression`. #2436 (U7) **done** (2026-12-28, PR #2466): `Num.Kind`. #2460 (U8) **done** (2026-12-28, PR #2466): container queries. **4U-A done** (2026-12-28): full suite 14,582 passed, 1 failed (#2464, the clock), RTX 5080 smoke test green. 4U-B: #2439 (U4) **built** (2026-12-28): Avalonia draws the picture, the native window is the way out. #2464 and #2465 **done** (2026-12-28). #2467 (U6), #2468 and #2469 **done** (2026-12-29). **4U-B done** (2026-12-29, PR #2470): full suite 14,633 passed, none failed, RTX 5080 smoke test green. **4U-C done** (2026-12-29, PR #2483). **4U-D done** (2026-12-29, PR #2490): full suite 14,632 passed, 1 failed (a test switch missing from the catalogue, fixed), RTX 5080 smoke test green. **4U-E done** (2026-12-30, PR #2500) but for #523: RTX 5080 smoke test green. #523 **built** (2026-12-30, PR #2502). **4U-F done** (2027-01-02, PR #2511): full suite 14,774 passed, none failed, smoke test green. |
| 3R | waiting: after Phase 4U, before Phase 5; needs a cluster (hardware being bought) | - | Test and refine the live tile cluster (#2200). See §8.1b. |
| HW | - | - | Next session on the RTX 5080 box. |

### 9.2 Intake (bugs and issues filed after 2026-12-16)

| Issue | Filed in | Placed in |
|---|---|---|
| #2290 | 2026-12-19 user report (poster / wallpaper grade) | 1D |
| #2291 | 2026-12-19 batch 1A full suite (two flakes; two more added to #2174) | 1B |
| #2294 | 2026-12-19 batch 1B RTX 5080 runs (#2278): Vulkan host-memory outputs | 1Cb |
| #2295 | 2026-12-19 batch 1B RTX 5080 runs (#2278): shallow wavefront 0.91x | 1Cb |
| #2296 | 2026-12-19 batch 1B RTX 5080 runs (#2278): shallow TDR bands latency-bound | 1Cb |
| #2298 | 2026-12-19 batch 1C (#1426 measurements): SIMD periodicity check only catches power-of-2 periods | 1Cb |
| #2302 | 2026-12-19 1Cb calibration re-run on the RTX 5080 (PR #2301): per-band tails on big high-cap frames | 1Cb |
| #2307 | 2026-12-20 batch 1E (#1313): User Bulb dialog light / shadow / background knobs don't change the render | done 2026-12-21 (PR #2315) |
| #2310 | 2026-12-20 user testing (RTX 5080): Physics Lab hard crash switching User Systems | fixed, PR #2314 |
| #2311 | 2026-12-20 user testing (RTX 5080): Nebulabrot Params hard crash | fixed, PR #2314 |
| #2312 | 2026-12-20 #2310 full suite: S2302 band-target flake | 1B-style flake work (high) |
| #2330 | 2026-12-22 batch 2E (#1760): quality AA is a no-op for Cosmic Web and User System volume (the jitter moves a centre their cameras ignore) | medium, after 2E |
| #2331 | 2026-12-22 batch 2E full suite: S1765 submit-status race test starves the thread pool | 1B-style flake work (medium) |
| #2332 | 2026-12-22 #1764 survey: grade sliders and Mandelbrot colour edits repaint synchronously on the UI thread (16-184 ms per edit) | high, next interactivity batch |
| #2333 | 2026-12-22 #1764 survey: colour and parameter edits call `Trigger()` unpaced (slow types show no frames during an edit drag) | high, next interactivity batch |
| #2313 | 2026-12-20 #2310 full suite: S1479 Vulkan relief tiling flake | 1B-style flake work (high) |
| #2316 | 2026-12-21 user testing after PR #2315 (#2307): User Bulb dialog sliders / numeric fields out of sync (likely `CallerMemberName` in `SetRender` / `SetCam`), saved bulbs render wrong, colour-banded balls after switching | fixed, PR #2319 (merged 2026-12-21); open until the user's in-app check |
| #2317 | 2026-12-21 user testing (#2316): User Bulb 3D GPU backend much slower than CPU | 2F / 2G (use the hardware; xhigh, needs the RTX 5080) |
| #2318 | 2026-12-21 #2316: User Bulb render settings have no `--param` key; no Command builder gap banner | 3J |
| #2325 | 2026-12-22 batch 2D live trace: a cancelled full-resolution final took ~890 ms to stop | 2E or later (high) |
| #2326 | 2026-12-22 batch 2D live trace: DynamicResolution starts ~95 ms pan frames at level 0; the pacer cancels most | 2E or later (high) |
| #2328 | 2026-12-22 #1758 rework: the pacer counted a follow-on stage's landing as its own (two paced jobs on 3D drags) | 2D, fixed on `perf/present-overlap-1758` |
| #2336 | 2026-12-22 batch 2G (#2200 follow-up): live cluster mode for the classic and deep families (exact sub-rect tiles, one shared reference orbit per frame) | after §8.1b (order set by its numbers; xhigh) |
| #2337 | 2026-12-22 batch 2G (#2200 follow-up): animation look-ahead cache rendering frames on workers (measure first) | after §8.1b (order set by its numbers; high) |
| #2338 | 2026-12-22 batch 2G full suite: test host crash, AccessViolation in `MandelbrotCalculator.LaTailStep4` (also 2026-12-12); about 690 tests never ran. Third crash 2026-12-28 | **done** (2026-12-28, PR #2448): lanes without a pixel counted on past the end of the reference orbit |
| #2339 | 2026-12-22 batch 2G full suite: S2274 Vulkan ODE layout parity differs under load (passes alone) | 1B-style flake work (high) |
| #2342 | 2026-12-23 batch 2H full suite: S1759 pacer keep tests, the watchdog does not fire within 2 s under load (passes alone) | 1B-style flake work (high) |
| #2344 | 2026-12-23 batch 2I full suite: periodic-interior early-out test over its 3 s limit (0.02-0.05 s otherwise, not reproduced) | 1B-style flake work (medium) |
| #2347 | 2026-12-23 PR #2346: the CLA Assistant workflow no longer runs (GitHub blocks `pull_request_target` by default on public repositories) | left blocked until the issue is addressed (user, 2026-12-23) |
| #2348 | 2026-12-23 batch 2B, GT 710 probe: a 2.3 s GPU pass (driver reset risk) and an Auto first frame of minutes on slow-double GPUs | 2B |
| #2349 | 2026-12-23 batch 2B (#2249 checks): a trajectory that decays to zero stops early on the fp64 GPU | 2B |
| #2350 | 2026-12-23 batch 2B (solid-block probe): two fp32 GPU frames of one view differ by a few boundary pixels (resumed trajectories not bit-identical) | 3B, with the ODE template change of #2149 (xhigh) |
| #2351 | 2026-12-23 batch 2B full suite: S2268 cancel test, the trace finishes before its 20 ms timer fires under load (passes alone; cause not proven) | 1B-style flake work (medium) |
| #2353 | 2026-12-23 batch 3B (#2350 checks): a user system with sin / cos builds its fp64 D3D11 shader for two minutes | 3B (xhigh) |
| #2361 | 2026-12-24 batch 3F (#2028 colour check): Painted, Painted Reversed and Solar Wind MOD have other colours on the GPU than on the CPU; Pastelly divides by a zero distance | 3O (medium; the user picks the look) |
| #2362 | 2026-12-24 batch 3F smoke test: posters, wallpapers and saved images in the app always compute on the CPU (Ultra, 78 MP, deep: ~24 min on the i5-13420H), on main too | proposed: with #191, before or as part of 3N; order set by the user (xhigh) |
| #2364 | 2026-12-24 batch 3G (#1940's precision measurement tried on other families): a deep Julia view centred on a critical point is wrong, as the zoom's own reference precision is too small (c = −1.9 at 0: every sampled pixel at 1e12, 32 of 160 at 1e30) | proposed: next debt slot (xhigh); order set by the user |
| #2365 | 2026-12-24 batch 3G: deep Nova minibrots and user formulas whose critical point is not 0 are wrong past ~1e30 (f′ from a rounded reference point; Nova 0-3 of 160 at 1e32) | proposed: with #2364 (xhigh); order set by the user |
| #2368 | 2026-12-24 batch 3H (#1814): the generated 4-lane double-double loop is rarely reached and has a latent defect | next debt slot (low priority) |
| #2369 | 2026-12-24 batch 3H (#1811): Auto subdivides cheap Julia frames where a plain frame is as fast | next calibration work (medium) |
| #2370 | 2026-12-24 batch 3H (#860): an unusual line separator in a comment ended the comment in generated C# | 3H |
| #2371 | 2026-12-24 batch 3H (#860): the generated AVX2 loop coloured pixels that are not a number as escaped | 3H |
| #2372 | 2026-12-24 batch 3H (#860): deep double-double frames of generated calculators were coloured half an iteration off | 3H |
| #2373 | 2026-12-24 batch 3H (#860, batch parity check): User Equation's Skip Jacobian is lost in batch renders and saved regions | proposed: with 3I (medium); order set by the user |
| #2376 | 2026-12-25 R&D review of rendering methods: Metropolis Buddhabrot deposits orbits without the 1/score weight, so the picture is biased (read in the code; not yet measured in FF) | proposed: next debt slot (high); order set by the user |
| #2378 | 2026-12-25 promoted idea card (*Potts magnet lab*), R&D spike | 4 (§8.1, order 13; phase set by the user, last in the list as a new idea) |
| #2380 | 2026-12-25 R&D review of colouring methods: credits are missing or wrong for stripe average, TIA, curvature average and exponential smoothing (code comments, a theme description, the ColorGen guide) | proposed: next debt slot (medium); order set by the user |
| #2381 | 2026-12-25 promoted idea card (*Self-similar engraving*), R&D spike | 4 (§8.1, order 14; phase set by the user, last in the list as a new idea) |
| #2384 | 2026-12-25 batch 3J (#275): a User Bulb map without `c` exported an empty mesh | 3J |
| #2388 | 2026-12-25 batch 3K (#2230): a batch render of a user equation that does not compile writes a blank picture and exits 0 | 3N (medium), built |
| #2390 | 2026-12-26 batch 3L (#2282): Relief 3D mesh export builds the terrain from the smooth count whatever the height source | 3N (medium), built |
| #2394 | 2026-12-26 batch 3N: D3D11 kernels wait for ever when the GPU device is lost | 3N (medium), built |
| #2395 | 2026-12-26 batch 3N: the fast test set takes 26 minutes because the slow-test list is out of date | proposed: a measuring run between batches (low); order set by the user |
| #2397 | 2026-12-26 batch 3N, fast test set on the RTX 5080: sin / cos / tan of a huge number never ends in ILGPU kernels on NVIDIA cards (User Bulb equations, generated calculators) | 3N (xhigh kind of work), built; confirmed on the RTX 5080 |
| #2398 | 2026-12-26 batch 3N, fast test set on the RTX 5080: the single-precision clock of fixed-step physics runs drifts on that card's Vulkan driver (one unprotected line of the compensated sum) | 3N, done; confirmed on the RTX 5080 |
| #2399 | 2026-12-26 batch 3N, fast test set on the RTX 5080: four tests assume a slower card (S1329, S1330, S1377, S2149) | 3N, done; confirmed on the RTX 5080 |
| #2402 | 2026-12-27 batch 3Q (#533): the Fractal synth source is silent, nothing attaches the synth since #116 | **done in 3Q** (PR #2404) |
| #2403 | 2026-12-27 batch 3Q (#533): Slideshow, Follow the music: Fade x beat unused, Video type ignores beats, Beats per region capped | **done in 3Q** (PR #2404) |
| #2418 | 2026-12-27 spike #2191: Kleinian surface normals 18.7° off in the median, ripples on large spheres | T-3D, next debt batch |
| #2422 | 2026-12-27 #1271: DD, QD and OD reference orbits miss the period of minibrot centres, so the orbit runs to the iteration cap (6 ms becomes 131 ms at 1e98) | T-GPU, next debt batch |
| #2424 | 2026-12-27 spike #66: the Kifs Menger fold has 12 copies a level instead of 20, the 8 corner cubes of the sponge are missing (fix changes saved pictures, ask first) | T-3D, next debt batch |
| #2427 | 2026-12-27 spike #70: a video frame that cannot be written cuts the video short, and the export reports success | T-INF, next debt batch |
| #2437 | 2026-12-27 spike #2433: on a screen not set to 100 % FF calculates too few pixels and the picture is stretched | **done** (2026-12-27, PR #2442); closes #1273 too |
| #2438 | 2026-12-27 spike #2433: the swap chain lets three frames wait, so light drags answer up to two refreshes late | built (2026-12-28), with two resize fixes found by its smoke test (crash on Direct3D 12; two threads in one device context on Direct3D 11); **done** (2026-12-28, PR #2447) |
| #2443 | 2026-12-28 smoke test of #2438: the status bar text is cut with an ellipsis although there is room | **done** with #2438 (2026-12-28, PR #2447) |
| #2444 | 2026-12-28 smoke test of #2438: panning a saved region raises its iterations four times (from 1757 to 7028 in the region Coral Shelf) and changes its picture | T-INF, next debt batch; ask which rule wins first |
| #2445 | 2026-12-28 full suite on the RTX 5080 machine: 16 GB of memory run out and a GPU kernel compile fails | **deferred** by the user |
| #2446 | 2026-12-28 batch #2438 full suite: the User Bulb migration test leaves a preset file behind, and a mesh export test after it fails | T-INF, next debt batch (low) |
| #2449 | 2026-12-28 spike #2434: hint text in empty text boxes has a contrast of 2.5 to 1 | T-INF, next debt batch (low) |
| #2451 | 2026-12-28 spike #2378: discs in the wrong colour where an orbit leaves in one leap (Magnet 1 and 2, equations with a pole) | T-INF, next debt batch (medium); show pictures of both rules first |
| #2455 | 2026-12-28 spike #2381: colour-language themes get 0 for nx, ny and pxScale on the shallow GPU path | T-INF, next debt batch (medium); before the engraving theme |
| #2501 | 2026-12-30 smoke test of #523 (older bug): ColorGen themes Two Tone Moon and Two Tone Red Moon do not work, Example Plasma equals Disco Interference | **deferred** by the user until Phase 4U is complete; then T-INF, with #2455 (its main cause) |
| #2507 | found with #2506: a server draws video frames without the region's Relief 3D | open, high; the client refuses or notes it until then |
| #2509 | 2026-12-30, found with #2508: idle cluster workers count as lost half of the time; workers report no CPU load, tiles or free memory | 4U-F, with #2508 (medium; built 2026-12-30). Matters for 3R: a live-cluster frame could be answered with "no workers" |
| #2503 | 2026-12-30 smoke test of #523 (older bug): Library, Colour themes, *Apply to view* changes the theme's name but not the picture | 4U-F, with its first slice (low); order set by the user |
| #2478 | 2026-12-29 promoted idea card (*Branes with tension*), R&D spike | T-FRO, end of the track (§8.2); no engine code, so it needs no place in the suite windows. Done 2026-12-29 |
| #2428 | 2026-12-27 spike #70: a JPEG over 65,500 pixels ends the app, WebP over 16,383 is saved as PNG, a watermark fails over 2 GiB of pixels | T-INF, next debt batch |
| #2385 | 2026-12-25 batch 3J (#275): the User Bulb Orbit trap driver is one flat colour at its default offset | 3J, with #1202 |

### 9.3 Session log

| Date | Batch | Result | Next step |
|---|---|---|---|
| 2026-12-16 | - | This document written; 246 open issues mapped. | Start P0 (with the user) and 1A. |
| 2026-12-16 | - | Brainstorm rules added (CLAUDE.md, Idea Parking Lot). | - |
| 2026-12-18 | P0 | 8 issues closed, epic checklists updated (238 open). | 1A (#2280, #2279; effort xhigh). |
| 2026-12-19 | - | Filed #2290 (poster / wallpaper grade parity) into 1D; 0.7.3 targeted after Phase 1. | 1A (needs effort xhigh). |
| 2026-12-19 | 2B | #2163 done, PR #2289 (started before this plan, at the user's request): FDLIBM software doubles; Magnetised BH, Mixmaster, BH ring and user systems in fp64 on the GPU; the fp64 `Finite` fold fixed. #2280 / #2279 came from this work (already in 1A). | 1A (#2280, #2279; effort xhigh), or the rest of 2B. |
| 2026-12-19 | 1A | #2280 / #2279 fixed on `fix/gpu-nan-finite-2280` (shared `GpuFiniteSource`; nanstep probe modes; S2280 tests). #2279 reproduced and fixed on the GT 710; #2280 does not reproduce there. RTX 5080: both fail before, pass after (Vulkan fp32 only for #2280). | Full suite, PR; then 1B. |
| 2026-12-19 | 1B | #2174 root cause found (thread-pool queue in the parallel phase); live-host classes made serial with a guard; #1743, #1770 and the ShellQuoting cancel test fixed test-side; #1353 / #1752 checked, comments only. | #2278 and #2291 (effort high / medium: ask), full suite, PR. |
| 2026-12-19 | 1B | #2278 sized speed checks; RTX 5080 runs (`--gpuperiodicityprobe speed`, new): D3D11 periodicity fine once bands are removed, Vulkan slow (host-memory outputs suspected); filed #2294-#2296. #2291 fixed. Full suite clean (0 failed). | PR; then 1C. Pending on the 5080: `FF_VULKAN_MEMORY=device-outputs` probe run for #2294. |
| 2026-12-19 | 1C | #1828, #1826, #1827, #1426 and #1954 done on `fix/deep-orbit-1c` (one commit each, plus the `FF_SHARE_ORBIT` catalogue entry). Filed #2298 into 1Cb. Full suite 2026-12-19: 11,871 passed, 0 failed, 18 skipped (49 m 1 s). | PR; then 1Cb. |
| 2026-12-19 | HW | #1290 Acid Warp: user signed off both items (auto-VJ fade, cross-fractal warp). Note: with Beat enabled, the time between changes seems short. | Close #1290 (user's call); the Beat timing note is the user's to file or drop. |
| 2026-12-19 | 1Cb | #2296, #2294, #2298 and the S1330 pan fix (#2278) done on `perf/fast-gpu-1cb`; GT 710 safe (band budget stays at the floor, Auto keeps host outputs). #2295 waits for the 5080. New probes `--vulkanplacementprobe`, `--simdperiodicityprobe`. | Full suite, PR; the 5080 run list (§8.3). |
| 2026-12-19 | 1Cb | PR #2300 merged. 5080 results: #2294 met; S1330 (9.3x) and S1342 pass; S1340 0.91x, because deep-cap exterior frames stayed latency-bound in their bands (a frame's own rate never showed the budget). Calibration follow-up on `perf/shallow-calibration-2296`. It also found that the GT 710's orbit colour kernel could run a #1481 floor band for 1.0–1.5 s at the cap; its floor is cut to 500 ms of its rate. | Full suite, PR; the 5080 re-run (§8.3). |
| 2026-12-19 | 1Cb | PR #2301 opened; 5080 re-run: calibration within 6 % of the worst case, #2296's table matches one band, Elephant valley 63 → 3.2 ms. Fixed the probe's stale 1080p band check. Left: cap-100k frames over the budget pay per-band tails (whole set 3.4x); #2295 to restate from `--gpuwavefrontprobe`. User: PR #2301 closes #2296; band tails filed as #2302. | #2302 spike; #2295. |
| 2026-12-19 | 1Cb | PR #2301 merged (#2296 closed). #2295: GT 710 light frames lost to excess wavefront threads in #1481's small bands (not to the per-pixel atomic: claiming 4 or 16 pixels at once was slower). Shallow schedule now tuned per device and stored; S1340 restated for the tuned default; new S2295 tests. | Full suite, PR; the 5080 run (§8.3). |
| 2026-12-20 | 1Cb | PR #2303 opened (#2295). 5080 run: tuned 131072 threads; D3D11 probe 0.86–1.52×, losses only on ~0.1 ms frames; S1340 speed check inconclusive (too fast), S2295 7/7. Claim restated per device. Build has 754 warnings, 700 of them xUnit1051 in 162 test files (from before this PR). | Merge #2303; #2302 spike. |
| 2026-12-20 | 1Cb | PR #2303 merged (#2295 closed). #2302: TDR fires only when the GPU can't finish or preempt in 2 s, so the band target follows DXGI's compute preemption granularity (instruction → 1000 ms, else 100 ms); Vulkan by LUID. GT 710 DMA buffer: unchanged. New `--gpubandprobe long`, `--gpuinfo` preemption rows, S2302 tests, `FF_SHALLOW_BAND_MS`. | Full suite, PR; the 5080 run (§8.3) decides. |
| 2026-12-20 | 1Cb | PR #2304 opened. 5080 run: compute preemption at dispatch granularity, so the target stays 100 ms and the cap-100k tails remain; probes and 68 tests pass. #2302 closed as the no-go spike result; overlapping and resumable bands parked as idea cards. | 1Cb: #2278 / #2294 sign-offs, then 1D. |
| 2026-12-20 | 1Cb | PR #2304 merged (#2302 closed). #2294 and #2278 signed off on main and closed (5080 Vulkan Auto = VRAM; S1342 pass on both; S1330 / S1340 pass on the GT 710, inconclusive on the 5080). 1Cb done. | 1D. |
| 2026-12-20 | 1D | #2290 + #1673, #1405, #938, #2281 and #31 done on `fix/export-grade-2290` (one commit per issue; #2281 and #31 at high with the user's go-ahead, recommended medium). Full suite: 11,999 passed, 0 failed, 17 skipped (23 min). | Open the PR; then 1E. |
| 2026-12-20 | 1E | PR #2306 merged (1D done). #1311, #1688 and #1313 done on `fix/batch-parity-1e` (one commit per issue). Filed #2307 (User Bulb dialog knobs dead live and headless). Full suite: 12,016 passed, 0 failed, 17 skipped (23 min). | Open the PR; then 1F (xhigh). |
| 2026-12-20 | 1F | PR #2308 merged (1E done). #2274 and #1327 on `perf/vulkan-device-local-1f`: shared `VulkanBuffers` with per-buffer residency for all Vulkan kernels; `--vkmemprobe` (new). GT 710: ODE trace 1.23x, ODE probe fp32 523 -> 254 ms, raymarches compute-bound (within 5 %); byte-identical in every layout. Full suite: 12,022 passed, 0 failed, 18 skipped (50.5 min). | PR; the 5080 run (§8.3). |
| 2026-12-20 | bug | PR #2309 merged (1F). #2310 filed and fixed on `fix/physics-lab-picker-recursion-2310`: the Physics Lab's hard crash on the RTX 5080 was a stack overflow (0xc00000fd in coreclr, from the event log; the cycle from a console run): the picker's TwoWay write-back of the rebuilt list's equal `UserSysPickItem` passed `Picked`'s reference guard (while `RaiseAndSetIfChanged` compares values), opened the system again, and the reload re-raised `IsStart`, whose layout rebuild re-parented the picker: 300 levels. Fix: value guard (Lab and Params pickers), no open inside an open, `IsStart` raised only on change. Also #2311 (Nebulabrot Params crash: `Math.Clamp` with a negative bound inside `IterationBands.Render`) fixed on the same branch; flake #2312 (S2302) filed from its suite run. | PR; the 5080 check (§8.3). |
| 2026-12-21 | #2307 | PR #2314 merged (#2310, #2311). #2307 on `fix/userbulb-dialog-lighting-2307` (user chose: the dialog edits Lighting & FX directly): the dialog's light / colour / direction / shadow / sky fields are `[JsonIgnore]` aliases of `FractalParameters.Lighting`; old saved values (never rendered) are not loaded, and region recall no longer applies the old light direction (Light 1 rides the region's Lighting snapshot); the dialog re-reads its lights on activation. Headless smoke: `--param UserBulbLightTheta=2.5` and the other keys now change the bytes. | Full suite, PR. |
| 2026-12-21 | #2316 | PR #2315 merged (#2307). #2316 on `fix/userbulb-slider-sync-2316`, PR #2319 (merged): slider / number-box sync (`[CallerMemberName]` forwarded by `SetRender` / `SetCam`; same in the ASCII FX panel); `UnclampedSlider` (a TwoWay Slider wrote its clamped value back on bind, cutting saved values); a saved bulb resets the settings it does not carry (`UserBulbEntry.ApplyTo`, shared with `--equation`); Mandelbox built-in settings. Filed #2317, #2318. Full suite: 12,063 passed, 0 failed, 8 skipped (52 min). | 2C: #1670, #1671 at high. |
| 2026-12-21 | 2C | #1670 and #1671 on `feat/env-restart-safe-2c`, PR #2321 (merged): Environment panel Restart with a view hand-off file (`--restore-view`), safe mode for Danger switches (launch marker cleared on the first frame; a leftover marker or a recorded GPU reset skips them; Shift skips all saved switches). Smoke test found two bugs, fixed in the PR: owned windows that hide on close vetoed the main window's close (now `CloseForShutdown` + `Shutdown`), and the child inherited the saved values as shell values (now removed from its environment); title badge [SAFE MODE]. Full suite: 12,078 passed, 1 failed (GIF temp-file lock, filed #2320), 8 skipped (48 min). | 2C: #2224 at medium. |
| 2026-12-21 | 2C | #2224, #1672, #2018 on `feat/scene-camera-lane-2d-2224` (one commit per issue, medium): Scene timeline Camera lane draws, adds (on the played zoom), retimes and deletes a 2-D shot's 2D keys; Command builder environment prefix for rendering `FF_*` switches (PowerShell / Cmd / Bash, parsed back, gap banner, Run applies it; `EnvPrefix`); environment recipes (7 built-ins, user recipes in env-recipes.json, panel Recipes group, `--env-recipe` on batch and launch with a log line; recipe JSON export not done). Full suite: 12,117 passed, 1 failed (S2302 band target, known flake #2312), 8 skipped (52 min). | 2C: #2223 (xhigh) left; Env epic #1667 S1-S6 done. |
| 2026-12-21 | 2C | PR #2322 merged (#2224, #1672, #2018; Command panel now shows the environment prefix as tokens); #1667 closed. #2223 on `feat/live-rotation-2d-2223` (xhigh): live view turn (`FractalViewState.ViewRotationDeg`, `ViewTurn`): the host renders a square canvas at the window's pixel size and turns it after post-FX (same resample as the export); ViewCamera turns input; Navigate Turn / Level; Capture view as key keeps the turn; stills via `PosterRequest.ViewTurnDeg` and `--view-turn`. Full suite: 12,146 passed, 2 failed (S2302 #2312 and S2160 #2323, both timing flakes, pass 3 of 3 alone), 8 skipped (51 min). | 2C done; next 2D (xhigh, needs a user live trace) or 2E. |
| 2026-12-21 | 2D | PR #2324 merged (#2223 with the poster preview fix; #2223 and #2077 closed). 2D on `perf/frame-pipeline-2d` (xhigh), one commit per issue. #1769: wheel / key-repeat zoom steps go through the pacer (test burst over 190 ms frames: 0 → 16–18 images/s). #1759: pacer keep test `KeepInFlightFrame` (preview stage, cheap last frame, or uploading), user chose the small fix over snapshots. #1758: barrier count freed at the Present plus `FramePresenting` (14 ms Present stub: cheap drags 31 → 60 images/s, paced and unpaced, whole frames only). Mutation checks for each. Full suite: 12,157 passed, 2 failed (#2312 flake; S2125 slow list, fixed), 8 skipped (52 min). | User live trace (`FF_INTERACTION_TRACE=1`: wheel burst, 2D pan, 3D drag, Math Plane drag), then push and open the PR; then 2E (high). |
| 2026-12-22 | 2D | User live trace on the GT 710 box (Debug and Release): wheel bursts no longer go near 1 s (one 773 ms gap from a final that took ~890 ms to stop, #2325); pans with level-2 previews 28-32/s; at one view DynamicResolution started ~95 ms pan frames at level 0 and the pacer cancelled two thirds just before they finished (#2326). #1758: Present takes a full ~31 ms period there, so the overlap only added latency (Math Plane ~75 ms, Mandelbulb ~106 ms handler to screen, two paced frames in flight). User chose to split: #1758 reverted on `perf/frame-pipeline-2d`, kept on `perf/present-overlap-1758` for rework. | Full suite, then the PR for #1769 and #1759; then the #1758 rework (xhigh) with a live trace on both machines, or 2E. |
| 2026-12-22 | 2D | PR #2327 merged (#1769, #1759 closed). #1758 rework on `perf/present-overlap-1758` (xhigh). Correction: the GT 710 live trace was over RDP (~32 frames/s), so its ~31 ms Present was RDP pacing; the RTX 5080 box is local. A flip-queue vsync test display (`FlipQueueDisplay`) shows the pacer released at landing already gives a new frame every refresh while frames fit in a period (probe, 2D pan at 60 Hz: serial 36 ms vs overlap 52 ms from move to vblank, same rate; 31 ms period: 65 vs 94 ms), so #1758 is a no-go for paced input. Found and fixed #2328: the pacer counted a follow-on stage's landing as its own (Mandelbulb: 74 of 83 Triggers two jobs deep); `FrameLanded` now passes `FrameLandedEventArgs.AnswersLatestTrigger`. Tests `S2328PacerLatestTriggerTests` (0 of 42-48 kept; mutant 39 of 43) and `S1758FlipQueuePacingTests` (58-60/s at 60 Hz; every-second-landing mutant 31/s). Full suite: 12,149 passed, 1 failed (S2302, flake #2312, 3/3 alone), 18 skipped (54 min). | User live traces (Mandelbulb orbit, 2D pan) on the RTX 5080 locally and the GT 710 over RDP; then PR (closes #2328; #1758 closed as measured no-go, user's call). |
| 2026-12-22 | 2D | Branch pushed; user live traces on both machines (`perf/present-overlap-1758`, Release). #2328 holds: of 3D Triggers the pacer fired on a landing, 0 of 189 (GT 710 over RDP) and 0 of 228 (RTX 5080, local) kept a job in flight; GT 710 Mandelbulb handler to screen 39-44 / 53-62 ms (was 95-107 / 113-121 in the overlap build) at RDP's 30-32/s; RTX 5080 cheap pans 94-98/s following the mouse, Mandelbulb 35-43/s calc-bound, Present never waits. Analyzer: S2 hints no longer suggest the overlap; no occupancy % for windows under 50 ms. | Push and the PR (closes #2328); close #1758 as measured no-go (user's call); then 2E (high). |
| 2026-12-22 | 2E | PR #2329 merged (#2328 closed; #1758 left open). 2E on `perf/ui-churn-2e` (high), one commit per issue. #1761: signatures of what the bindings were last told; orbit move raises the camera's 2 changes (was 15), a frame refresh re-raises only what changed (49 → 0), one refresh queued at a time. #1760: `IDeferAaWhileInteractive` (paced / progressive frame at one sample, AA settle follows, a move cancels it) and `ISubPixelJitter` (the High-Extreme AA was a no-op for Math Plane 3D; #2330 for Cosmic Web and User System volume); raster passes in row bands, byte-identical (1080p torus 13.6 → 8.3 ms, Mandelbulb mesh 54 → 21; 4K 47 → 21, 181 → 54). #1763: `PostStage` trace per stage; plain frame was three full copies; full-res snapshot swaps (1080p 1.86 → 1.06 ms, 4K 7.47 → 4.10). Mutation checks for each. | Full suite done (see the 2E row); #1764 surveyed at medium (follow-ups #2332, #2333); user live traces (Math Plane 3D orbit on High, 2D pan with grid and watermark, 3D drag; `FF_INTERACTION_TRACE=1`), then push and PR. |
| 2026-12-23 | 2F, 2G | PR #2335 merged (#2198, #2199). PR #2340 merged (#2200 closed): live cluster mode, tested in process only. The user has no server cluster available, so the real test moves to §7.1.1, after Phase 3; epic #2195 stays open until then. Filed #2336, #2337, #2338, #2339. | 2H (high). |
| 2026-12-23 | 2H | PR #2341 merged (§7.1.1). #2261, #2262, #2267 and #1525 built, one commit each; full suite run, RTX 5080 smoke green. Filed #2342. | PR for 2H, then 2I. |
| 2026-12-23 | 2I | PR #2343 merged (2H). #2266 and #2268 built; full suite run, RTX 5080 smoke green. Filed #2344. | PR for 2I. |
| 2026-12-23 | 3A | PR #2345 merged (2I); C6, C8 and P4 ticked in #2159. 3A started at high; the rest of 2B (xhigh) waits. | #2285. |
| 2026-12-23 | 3A | #2285 and #2264 built; full suite run, RTX 5080 smoke green. | PR for 3A. |
| 2026-12-23 | 2B | PR #2346 merged (3A); C4 ticked in #2159. Filed #2347. Rest of 2B at xhigh on `perf/ode-gpu-2b`: #2049's GT 710 numbers and part B, #2249; found and fixed #2348 and #2349 on the way, filed #2350. Full suite run, filed #2351. RTX 5080 smoke test green. | Merge the 2B PR, then tick #2159 and #2048. |
| 2026-12-23 | 3B | PR #2352 merged (2B); #2049, #2249, #2348, #2349 closed. #2149 built on `feat/variational-2149` at xhigh. FXC build time of the tangent kernels was the main cost (§8.24). #2350 fixed on the same branch; filed and fixed #2353 on the way. RTX 5080 smoke test green. Full suite: 12,664 tests, 1 failed (#2312, passes alone 3 of 3), 18 skipped, 52 min. | Merge PR #2354; then 3C. |
| 2026-12-23 | 3C | PR #2354 merged (3B); #2149, #2350, #2353 closed. 3C on `feat/observables-2234` at xhigh, one commit per issue. #2234: the spectrum and the launch-plane FTLE on the CPU (a GPU form is a follow-up in epic #2233). #2263: the descriptor on the CPU and the GPU; the sum has to stop where the orbit meets the exit, not at the end of its last step, or fp32 and fp64 pictures differ (§8.28). RTX 5080 smoke test green. Full suite: 12,751 tests, 1 failed (#2312, passes alone 3 of 3), 18 skipped, 55 min. | Merge the 3C PR; then 3D. |
| 2026-12-24 | 3D | PR #2355 merged (3C); #2234, #2263 closed; O1 ticked in #2233, C3 in #2159. 3D on `feat/trust-surface-2272`, one commit per issue: #2272 and #2265 at high, #2235 at xhigh. *Mixmaster - Kasner Basins* is not converged at its own tolerance (§8.31). Filed #2356 (test flake). RTX 5080 smoke test green. The full suite result is in the PR. | Merge the 3D PR, then tick C5 in #2159 and O2 in #2233. |
| 2026-12-24 | 3E | PR #2357 merged (3D); #2272, #2265, #2235 closed; C5 ticked in #2159, O2 in #2233. | #2030 at xhigh. |
| 2026-12-24 | 3E | #2030, #1819, #1809 and #1822 built at xhigh, one commit per issue; filed and fixed #2358 and #2359. Measured on the GT 710 only. Full suite and RTX 5080 smoke test green. | Merge the 3E PR; then #1820 in the HW queue (with the RTX 5080 probe numbers) and 3F. |
| 2026-12-24 | 3F | PR #2360 merged (3E); #2030, #1819, #1809, #1822, #2358, #2359 closed. 3F on `perf/gpu-deep-host-2206` at xhigh. #2206: the time outside the GPU was the band wait's `Sleep(1)`, a whole clock tick with 1.4 ms of bands queued. | #2028, then #2014 (its cause, #2038, landed in PR #2042: verify only). |
| 2026-12-24 | 3F | #2028 and #2014 done; #2361 filed. The kit's spiral at 1e33 was timed on 0.7.1, either side of #1613 and now. | Full suite and the RTX 5080 run, then the PR; then 3G (#1938, #1940, #1952, #1936; xhigh). |
| 2026-12-24 | 4U | Design session: Avalonia 12.2 re-analysis (boards 70-74) and the Phase 4U plan (`UI-Phase-4U-Avalonia-12.2-Plan.md`); §4.1 F-Q-F-U, §8.1 orders 11-12, §8.1a added as proposed; 3O / 3P moves proposed (§7.1 note). No issues filed. | User to confirm Phase 4U placement and the 3O / 3P moves. |
| 2026-12-24 | 4U | User confirmed Phase 4U after Phase 4, approved the 3O / 3P moves (§7.1, Appendix A updated), kept the character UI (#72) in T-INF. Override logged in §9.4. No issues filed yet. | On "File issues": the epic, U-S1, U-S2, U1, U7, and the 3O / 3P move notes. |
| 2026-12-25 | design | Palette Builder designed (boards 75–80, spec 18). User: a Phase 5 track (T-PAL, §8.2), not a phase of its own; locks kept on re-extract by default; the WCAG matrix colour fix goes with Phase 4U (U31), not to Intake; 3D Preview and Looks stay in the standalone app. No issues filed. | T-PAL issues are filed when the track comes up (epic + P1, P2 first). |
| 2026-12-24 | 3F | Full suite run; RTX 5080 numbers in. The user's slow poster is not from 3F (same time and same file on main): filed #2362. | PR; the RTX 5080 colour check and InPT row; then 3G. |
| 2026-12-24 | 3G | PR #2363 merged (3F); #2206, #2028, #2014 closed. RTX 5080: colour check and InPT row green. 3G on `perf/deep-families-1253` at xhigh: #1936, #1938, #1940 and #1952 built, one commit per issue; filed #2364 and #2365. Epic #1253's leftovers are then done. | PR #2366 open: full suite 13,136 passed, 0 failed; RTX 5080 smoke test green. After the merge: 3H. |
| 2026-12-24 | 3H | PR #2366 (3G) and PR #2367 (Phase 4U documents) merged. 3H on `feat/calcgen-parity-3h` at xhigh: #1979, #1980, #1811, #1814 and #860 built, one commit per issue; #2370, #2371 and #2372 found on the way and fixed; filed #2368, #2369 and #2373. | PR #2374 open: full suite 13,385 passed, 1 failed (three probe switches missing from the switch catalog, fixed and retested); RTX 5080 smoke test green. After the merge: 3I (#2127-#2130). |
| 2026-12-25 | R&D | Physics + fractals deep research: eight idea cards parked. User promoted one, *Potts magnet lab*, filed as spike #2378 and placed in Phase 4 (§8.1). Filed bug #2376 (Metropolis Buddhabrot bias). Promotion gate: no epic is active; the sources are not all read and the prior-art search was short, so both are step 0 of the spike. | Batch order unchanged. #2378 at effort high when Phase 4 reaches it. |
| 2026-12-25 | 3I | PR #2374 (3H) and PR #2375 (Palette Builder documents) merged. 3I on `feat/equation-dsl-3i`: #2127 at xhigh, #2128, #2129 and #2130 at high, one commit per issue; #2377 found on the way and fixed. #2373 stays open. | PR #2383 open: full suite 13,622 passed, 0 failed, 18 skipped; RTX 5080 smoke test green. After the merge: 3J (#2228 first). |
| 2026-12-25 | R&D | Fractal art + colour deep research: 13 idea cards added. User promoted one, *Self-similar engraving*, filed as spike #2381 and placed at the end of Phase 4 (§8.1). Filed bug #2380 (colouring credits). Promotion gate: no epic is active; the sources are known from search extracts only and the prior-art search was short, so both are step 0 of the spike. | Batch order unchanged. #2381 at effort high when Phase 4 reaches it. |
| 2026-12-25 | 3J | PR #2383 (3I) merged. 3J on `feat/user-bulb-3j`: #2228, #2318, #274 and #275 at high, then #2229, #1202 with #2385 and #115 at xhigh, one commit per issue; #2384 found on the way and fixed. | PR #2387 open: full suite 13,898 passed, 1 failed (the known flake #2312, passes alone), 19 skipped; RTX 5080 smoke test green. After the merge: 3K (#2230 first). |
| 2026-12-25 | 3K | PR #2387 (3J) merged. 3K on `feat/fragmentarium-import-3k`: #2230 (Fragmentarium controls, presets, camera and light) at high, then #2231 (the distance function) at xhigh, one commit per issue. | PR #2389 open: full suite 13,995 passed, 1 failed (the frozen parser record, updated for the new functions; passes), 19 skipped; RTX 5080 smoke test green. After the merge: 3L (#2282 first). |
| 2026-12-26 | 3L | PR #2389 (3K) merged. 3L on `feat/three-body-3l`: #2282 (Relief 3D height from a physical field) at high. Found on the way and fixed: the poster hillshade and the slideshow fade frame ignored the height source. #2390 filed. #2284 at medium: Suraj et al. 2018 read, six presets, equilibrium counts match the paper's ranges, basin maps match its figures. | PR #2391 merged: full suite in two parts (a graphics driver timeout stopped the first run), 0 failed, 19 skipped; RTX 5080 smoke test green. |
| 2026-12-26 | 3M | PR #2391 (3L) merged. 3M on `feat/billiard-rays-3m`: #1522 at high. With every crossing counted 1 of 1,705 rays escaped in the default view; 217 with NonAdjacentLegs. #1523 at high: a look-up traces the sweep again off the UI thread (20,000 rays: 3 ms, 2,000,000: 185 ms). #1532 at high: the relief takes the ground of such a field as 0; the measured ground level would have cut the disks off. #1524 at medium: the Sweep motion reveals the rays, live as one render in batches, headless frame by frame. Found on the way and fixed: live video did not hand many families the view's parameters (#2392). #1528 at medium: the two editors share one undo history per parameter set. | Done: PR #2393, smoke test green. |
| 2026-12-26 | 3N | PR #2393 (3M) merged. #2388 at medium: one check before the render for stills, videos, slideshows and scenes; it covers User Potential, User Hamiltonian and User System texts too. #2390 at medium: the export asks for the height the live frame uses, at window size, and reads Physical and raised-disk heights as finished. #1470 at medium: Quality in Lighting & FX ▸ Denoise and `--oidn-quality`; Fast halves the cost, Balanced and High give the default's exact pixels on the CPU. #1283 at medium: *Flatten over a colour* in the Poster form and `--flatten`; the Command panel carries a solid 2D background with it and reports the others; `--interior-alpha` now reaches Mandelbrot video frames too. #1546 at medium: data fields such as `{region}` and `{zoom}` in a custom watermark, on every surface that draws one; the Command panel carries a saved watermark as `--watermark-name`. #2027 at medium: Navigate → *AA samples* sets the live view's samples per pixel over the tier's (1 also skips the settling samples), kept between runs, used by exports, written as `--aa-samples`; a settled live frame equals the batch still. #1210 at medium: benchmarks and test suites in the Command panel, with a report folder and an option to keep the test files. | #1649 at high: a .kfr brings its formula (all 137 of KF 2+'s, and hybrids; FF's own type or a User Equation) and its turn, in batch and live; a User Equation step with a bare `i` no longer throws past double. #773 at high: Fractured Waves → *Record* writes the live audio to a WAV file, pauses included, and *Use this recording* makes it the File source; the setting that adds a file's sound to exported videos had no control and now has one. All nine issues built. Full suite: 14,287 passed, 4 failed (flake #2342). RTX 5080 smoke test green, but its fast test set hung in one test: the sine of a huge number never ends in ILGPU's NVIDIA code (#2397, fixed and confirmed there). The next run finished: 14,218 passed, 6 failed: two from a real fault (#2398), four in tests that assume a slower card (#2399); both fixed and confirmed there. The panel now shows a test run's progress; filed #2395 for the stale slow-test list, fixed #2394 and #2351. PR #2396 merged. |
| 2026-12-26 | 3O | PR #2396 (3N) merged. #2111, #780, #1245 at medium, then #2361: the user confirmed that the Painted themes' channel overflow is their look (clamped, they are plain HSV), so the GPU now draws it. A new live animation takes its time from `AnimationClock`, else F8 misses it. | Full suite: 14,345 passed, 0 failed. RTX 5080 smoke test green. PR #2400 merged. |
| 2026-12-27 | 3P | PR #2400 (3O) merged. #872 at medium: a switch for each part of a random theme, same theme per seed with all on. #1438 at high: the Julia morph path is data that a region can carry, and one flight (`MorphFlight`) serves live video, slideshow and batch. Found on the way and fixed: a batch slideshow ignored the preset's motion and 3D orbit; a Region Editor edit dropped the audio drive. Idea card added: a delay at each Julia morph layer. | Full suite: 14,424 passed, 0 failed. RTX 5080 smoke test green. PR #2401 merged. |
| 2026-12-27 | 3Q | PR #2401 (3P) merged. #533 and #1474 at medium. Checking the audio docs found two features orphaned since #116: the synth was never attached (#2402) and Fade x beat was never read (#2403); both fixed. The user moved 3R to after Phase 4U (§8.1b): the cluster hardware is still being bought. | PR #2404 merged: full suite 14,448 passed, 0 failed; RTX 5080 smoke test green. Phase 3 is done apart from 3R. Next: Phase 4, #2286 at high. |
| 2026-12-27 | 4: #2286 | PR #2404 (3Q) merged. #2286 at high: User System already is the test-particle fate engine; dust and Sun-Earth-Moon prototypes checked against published constants, closed formulas and a separate integration. Single precision is the fast GPU route (RTX 5080: 77x the CPU), double is slower than the CPU on both cards. | PR #2407 merged: targeted tests, help checks and guard; no full suite (no engine change). RTX 5080 GPU checks green. Next: #2133 at xhigh. |
| 2026-12-27 | 4: #2133 | PR #2407 (#2286) merged. #2133 at xhigh: one high-precision reference and one hand-over to double traces give Hénon–Heiles views at 1e-30 that match a 62-digit truth in about 99 % of the pixels, with no rebasing. The boundary dimension is the same from 1e-2 to 1e-31. Deep pictures of flows with two degrees of freedom are parallel stripes. | PR #2409 merged: go. Slice 1 filed as #2408, four more listed in the report. Probe `--odedeepzoomprobe`; targeted tests, help checks and guard, no full suite (no engine change). The user asked for a root finder for deep views that are not stripes: tried, works, parked as a card. Next: #2131 at xhigh. |
| 2026-12-27 | 4: #2131 | PR #2409 (#2133) merged. #2131 at xhigh: the potential of M is a valid thin lens; checked against closed forms, the Laurent series, external angles and the star-field lens. A brightness map takes 0.3 s on the CPU. Finished frames already hold the deflection to 1e-5 at zoom 1e10 to 1e200. | Go: slices #2410 (F-F) and #2411 filed. Probe `--mandellensprobe`; targeted tests, help checks and guard, no full suite (no engine change). Next: #2132 at high. |
| 2026-12-27 | 4: #2132 | PR #2412 (#2131) merged. #2132 at high: a phase per visit gives a period map; visits counted by n mod p give every k/p at one add per visit, on the CPU and on D3D11. Free ω is empty over the whole plane; the log-stretch phase is dropped. | Go: slice #2413 filed. Probe `--spectralbuddhaprobe`; targeted tests, help checks and guard, no full suite (no engine change). Next: #2183. |
| 2026-12-27 | 4: #2183 | PR #2414 (#2132) merged. #2183 at xhigh: β = (d+1)/(3(d−1)); 16 series terms replace the 1500-step orbits and the tables, 0.8 µs per Lavaurs map at 1e-14. Escape step counts equal plain iteration in 99.86 % or more of the pixels for d = 2, 3, 4. The plane of α is the limit of the Multibrot set at its cusp. The shipped engine's accuracy note was wrong (1.5e-7, not 2e-10) and is corrected. | Go: #930 rescoped (xhigh → high), #931 unchanged, #918 closes with them. Probe `--parabolicgateprobe`; targeted tests, help checks and guard, no full suite (only a comment changed in the engine). Next: #2190. |
| 2026-12-27 | 4: #2190 | PR #2415 (#2183) merged. #2190 at xhigh: hybrid inflation, closed universe and preheating billiard run as User System texts and match the papers; the hybrid border turns smooth below 1e-7 of the picture, the closed universe's does not. Resonance charts agree with DLMF to 6e-9 and with 18 printed rates. The n_s-r plane is a Math Plane figure. Planck's spectrum with Eisenstein & Hu gives sigma_8 = 0.829. | Go: slice #2416 filed (medium). Probe `--earlyuniverseprobe`; targeted tests, help checks and guard, no full suite (no engine change). Next: #2191. |
| 2026-12-27 | 4: #2191 | PR #2417 (#2190) merged. #2191 at xhigh: branes over several holes give a dust or a gasket. An operator reproduces McMullen's table of 1998 and the genus-2 value 0.189124003 of Dong et al. 2018, and its eigenvalue is the growth of the image sums. The shipped User Equation draws the boundary picture with the prototype's step counts at every pixel. With tension, the two-hole transition of Fujita, Takayanagi & Tonni comes out to 6e-8. | Go: slice #2419 filed (medium), bug #2418 (Kleinian normals). Probe `--eowbranesprobe`; targeted tests, help checks and guard, no full suite (no engine change). Next: #1527. |
| 2026-12-27 | 4: #1527 | PR #2420 (#2191) merged. Prior-art pass for Billiard Rays at medium: the mean number of crossings of two independent Lorentz-gas trajectories is in Phalempin 2024, and crossing angles between different geodesics in Jung & Sardari 2023. Nothing found on the bounce difference at a crossing or on the escaped class. | R&D §2.5 corrected, nine sources added. Documents only. Next: #1271. |
| 2026-12-27 | 4: #1271 | PR #2421 (#1527) merged. #1271 at xhigh: an orbit's rounding acts as one shift of the centre, found exactly with big integers. OD: 2.3e-26 pixels at 1e100, 2.3e-16 at 1e110, first wrong pixels at about 1e121. DD, QD and BigFloat are right at their limits too. | The 1e100 limit stays. Probe `--odorbitprobe`, test `S1271ReferenceOrbitAccuracyTests`, bug #2422 filed. No full suite (comments only in the engine). Next: #66 / #70. |
| 2026-12-27 | 4: #66 | PR #2423 (#1271) merged. #66 at high: points from random lines through the object are even by area (sphere, torus) and grow with the right dimension on three fractals. At equal file size a cloud is about 4 times nearer to the Mandelbulb and the sponge than the mesh. Splats without training work in the probe's own renderer, not tried in a viewer. | Go as an export. Report [Point-Cloud-Spike.md](Point-Cloud-Spike.md), probe `--pointcloudprobe`, slice #2425, bug #2424, one card. No engine code changed. Next: #70. |
| 2026-12-27 | 4: #70 | PR #2426 (#66) merged. #70 at high: video frames piped into ffmpeg are 1.4 to 3.6 times faster than PNG files with the same decoded pixels; a file over about 805 MB never reaches the client of a render server, sent straight to disk it does and about 5 times faster. Two bugs lose finished work. | Go. Report [Large-Files-Spike.md](Large-Files-Spike.md), probe `--largefilesprobe`, slices #2429 and #2430, bugs #2427 and #2428. No engine code changed. Next: U-S1. |
| 2026-12-27 | 4U | PR #2431 (#70) merged. User: "File issues". Filed epic #2432 and #2433 to #2436; move notes on eleven issues; closed #1276. Package check: no AvaloniaEdit build for 12.2 (12.0.0 accepts it), and ReactiveUI.Avalonia 14.7.1 is an old line for Avalonia 11, so U1 must not take it. | Next: #2433 (U-S1) at xhigh. |
| 2026-12-27 | 4: #2433 | U-S1 at xhigh, on the GT 710 over remote desktop. Avalonia can draw the picture with the same pixels, panels over it and a second window. Uploading on its render thread beats the planned shared texture; Direct3D 12 and Vulkan export proven, moved to #1371. Views above about 2.8 million pixels run at half rate on the GT 710, so the native window stays. Works on Avalonia 12.0.5 too. | Go. Report [Render-Surface-Spike.md](Render-Surface-Spike.md), probe `Probes/RenderSurface/`, slice #2439, bugs #2437 and #2438. No app code changed. Next: the RTX 5080 run by a session on that machine (report §8). |
| 2026-12-27 | 4: #2433 | RTX 5080 run by a session on that machine (200 Hz, at the machine): pixels equal, upload adds about 4 ms for slow frames (less than one refresh), the shared texture holds the UI during long jobs even after waiting for the card. The upload route shows about 173 of 200 frames a second at the screen's full width, native 200: the full-rate condition is missed there, judged not to matter. | The go stands. PR #2440. #2438 and #2439 updated with the numbers. Next: #2434 (needs Avalonia 12.2) or #2378. |
| 2026-12-27 | T-INF: #2437 | PR #2440 merged. The native window's real size is what FF calculates, on scaled screens too; labels, watermark and status block keep their size on the screen. Checked at a pretended 125 to 200 %; in the app at 150 % (2871x1297) a drag shows about 24 pictures a second on the GT 710. #1273 closed: both sides now count the same pixels. Smoke test on the RTX 5080 green, 2026-12-28. | PR #2442 merged. Next: #2438 at medium. |
| 2026-12-28 | T-INF: #2438 | One waiting frame in both Direct3D presenters, `FF_FRAME_QUEUE` (1 to 3) for comparison. GT 710 over remote desktop: 126 to 64 ms from frame to desktop, same 32 a second; drags steadier (the first single run also showed fewer full pictures in a very large view; three later runs show more). The Direct3D 12 presenter's fence went backwards after every upload, so it reused memory the card was still reading; the short queue lost its device in three of four runs. Fixed with one rising counter. **Left:** the RTX 5080, Direct3D 12 on a real card, the GT 710 at the machine. | Next: #2378, or #2434 on a throw-away branch. |
| 2026-12-28 | T-INF: #2438, #2443 | The RTX 5080 smoke test crashed Direct3D 12 on resize. `RendererFactory` resized the presenter from the window's event without the render host's lock, on every backend and long before #2438. Now only the host resizes, and the Direct3D 12 presenter recovers after a failed draw or resize (session on the RTX 5080, branch `fix/unlocked-resize-2438`; probe 0 of 10 before, 10 of 10 after). GT 710 over remote desktop: probe 10 of 10; in the app 1020 resizes and 51 maximise / restore on Direct3D 11, 900 and 45 on Direct3D 12 (software adapter), no hang, right size. Drags with one waiting frame, three runs each: a large view shows 29 instead of 24 pictures a second and more full ones. #2443 fixed on the same branch. Filed: #2444, #2445 (deferred). **Left:** both checks at the GT 710 itself, drag delay in the app on the RTX 5080. | PR #2447 merged. Next: #2338 at xhigh. |
| 2026-12-28 | T-INF: #2338 | The test host crash is found. In the 4-lane LA rows, a lane that has run out of pixels kept raising its reference index, because the test for the end of the reference skipped it. It read past the orbit and threw the values away, so pictures were right and the crash was rare. The view of the test that ran at the third crash fails every time at a higher iteration limit. Now such a lane stands still. Same bytes as before on six scenes, no slower. The scalar rows and the 4-lane rebasing rows (#1274) never had it. The app could crash too, where the 4-lane rows are on (`FF_LA_SIMD=1`, or chosen by the calibration). Full suite green (14,514 tests, no crash); smoke test on the RTX 5080 green. | PR #2448 merged. Next in order: #2434 (U-S2) at medium, on a throw-away branch. |
| 2026-12-28 | 4: #2434 | U-S2 at medium. Fluent2 compared with the Fluent theme on Avalonia 12.2.2, on a throw-away branch: 64 views, 2,263 controls. **Decline:** it removes none of FF's styles, asks for about 30 more overrides, turns errors pink and makes selected rows hard to see. Two build stops on the way to 12.2.2 noted for U1 (#2435). Bug #2449 filed (hint text too faint). | PR #2450 merged. Next in order: #2378 (high), then #2381 (high). |
| 2026-12-28 | 4: #2378 | Magnet 1 read as a Potts magnet, at high. The shipped Magnet 1 has the published crossings of the q plane at the right pixel (80 of 80 views, one to zoom 1e90). The temperature plane is a User Equation of one line, with the ordering point 4 and slope 16/9 at q = 3. Free energy is a picture of its own but a calm one, and the existing orbit hook carries it. The rate curve of a quench shows one corner and is dropped. Magnet 2 is the same magnet with three bonds in a row. **Go:** #2453, #2452. Bug #2451 (discs at the poles). | PR #2454 merged. Next in order: #2381 (high). |
| 2026-12-28 | 4: #2381 | Engraving theme prototype, at high. Field lines and rings nested by octave, with the exact share of ink in each pixel. Ink over tone 1 within 2.5 % in ten regions, no moire down to 1.5 pixels, no pops, right to zoom 1e80. Next to the set rings alone do the work, no orbit history. The colour language can say all of it. The user prefers it to the Field Lines themes. **Go:** #2456. Bug #2455 (themes get no normals and no pixel size on the shallow GPU path). | PR #2457 merged. Next: Phase 4U (#2435). |
| 2026-12-28 | 4U-A: #2435 | U1 at high. Avalonia 12.2.2 in the app and the Palette Builder. Visual regression 46 of 46, 76 forms compared with 12.0.5, code editors the same, every window opened on the GT 710. Colour picker width in the theme editor kept. Smoke test on the RTX 5080 green. The full suite found one fault, from #2381: `--engravingprobe` made its Direct3D 11 device past the card picker (#2196); fixed. | PR #2458 merged. Next: #2459 (U2), then #2436. |
| 2026-12-28 | 4U-A: #2459 | U2 at medium. The batch pictures did not change with 12.2.2, so instead of a new baseline for them there is now one for the forms: 166 forms, place and size of each control in the repository, pictures on the machine. Run against 12.0.5 as well: 7 forms differ in layout, all explained. | Next: #2436 (U7) at high. |
| 2026-12-28 | 4U-A: #2436 | U7 at high. `Num.Kind` with one place for display and parsing; Lighting & FX, Relief 3D and the User System sections use it. Looking at a value never changes it: tested with 17 digits, every class, and a decimal comma. New test project `UI.Tests` with real controls. A guard lists the 640 fields still to do. | Next: #2460 (U8) at high. |
| 2026-12-28 | 4U-A: #2460 | U8 at high. Panel layouts are styles under container queries; choice rows and top bars wrap. 33 forms at the borders added to the form baseline before the change, 14 slow-drag tests and 4 on the flag fields, on the real panels, a guard with the 11 files that still need their size in code. Filed #2461 (sliders without room from 560 to 700 px, older). Smoke test green on the RTX 5080. The form baseline holds there: 197 of 200 forms the same, the other three show values of the machine (#2465). Found by the user: #2462 and #2463, both older than the batch. Full suite: 14,582 passed, 18 skipped, 1 failed, a rate limiter test that depends on the clock (#2464; passes alone, three of three). | Next: PR for 4U-A. Then 4U-B: #2439 (U4) at xhigh. |
| 2026-12-28 | 4U-B: #2439 | U4 at xhigh. Avalonia uploads and draws the finished frame on its render thread; the native window is kept, hidden, as the way out, and `FF_RENDER_SURFACE` chooses. The rules for who waits for whom are in a class without user interface types and tested with a clock moved by hand. The mouse is Avalonia's. A new probe drives the whole application both ways (`--rendersurfaceprobe`): same drag, same menu, same colours, a lost device comes back. | #2464 and #2465 done as well. #2467 (U6) filed. Measured on the GT 710 over remote desktop: same pixels, slow frames one refresh later, `auto` right at three sizes. Smoke test on the RTX 5080 green, same pixels, full rate. Next: #2467. |
| 2026-12-28 | 4U-B: #2467 | U6 at xhigh. One mailbox, a reader per view; the docked view decides the render's size and the main window shows it fitted; an editor with the render stands on its own; `F7` or **Minimise render window** puts the main window on the taskbar. Minimised instead of hidden, reasons in the spike document. The probe drives a docked Color Theme Editor in the real application both ways: same pixels, same drag, 29 to 32 frames a second on the GT 710, 27 to 32 in the main window. Full suite for the batch: 14,629 passed, 18 skipped, none failed; `UI.Tests` 103 of 103. | Smoke test on the RTX 5080 green, with one finding: #2468. |
| 2026-12-29 | 4U-B: #2468 | From the smoke test: a right-drag over the docked picture moved the workspace instead of the camera. The picture and what lies over it now keep their right-drags; everywhere else the workspace still moves as one unit, and the help says so for the first time. Also fixed: the outline of the zoom box was misplaced where the picture is shown fitted. Tests with a simulated mouse in the plain frame and both Math Studios. Full suite: one failure, the test's own late timer (#2469, fixed); then 14,633 passed, 18 skipped, none failed; `UI.Tests` 107 of 107. | Smoke test on the RTX 5080 green. 4U-B merged (PR #2470). Next: 4U-C, #2471 (U11) at high. |
| 2026-12-29 | 4U-C: #2471, #825 | U11 at high. Tool windows draw their own title bar (Compact, Pin, F1, Minimise, Maximise, Close); Windows still moves, snaps and resizes them. Pin and On Top go through one place, because Windows unpins a window's neighbours with it. A size set by hand survives a UI scale change in every tool window. New `--toolwindowprobe`; form baseline moved by the bar and nothing else. Linux and macOS keep the system's bar (not tried there). | Smoke test on the RTX 5080 with the batch. Next: #2472 (U12). |
| 2026-12-29 | 4U-C: #2472, #2473 | U12 at high. Controls can lie on the main render: Math Studio's tools while the render is in its own window, and the status line with its badges (off at first), over blurred glass that `auto` gives up when the card is too slow. The probe's new check found #2473, on `main` since #2470: after un-maximising, the mouse did nothing on the render. Next: #2475 (U13). |
| 2026-12-29 | 4U-C: #2475 | U13 at medium. F1 in the main window opens the help drawer on the picture instead of the Help Centre; the Help Centre stays a window. #2473 went ahead alone in PR #2477. Next: #2479 (U14). |
| 2026-12-29 | 4U-C: #2479 | U14 at high. The Type picker, Quick Switch and the Theme gallery are panels on the picture that can be moved, sized, pinned to browse, and dragged out into a window. Next: #2480 (U15). |
| 2026-12-29 | 4U-C: #2480 | U15 at high. The Control Center's sections as a column of icons on the picture (key B, off at first), with nested menus, shortcuts and section panels. Quick Switch and the toolbox share one list of actions. | Last slice of 4U-C. Smoke test on the RTX 5080 green, after one finding: the theme gallery froze the application when it changed its window (5400 controls; only the rows in view exist now). Full suite: 14,633 passed, 18 skipped, none failed; `UI.Tests` 162 of 162. 4U-C merged (PR #2477, #2483). Next: 4U-D. |
| 2026-12-29 | R&D | The author saw that the brane picture of #2191 looks like the first three Wada mirror balls. Report section 7 (PR #2474), then the idea card *Branes with tension* (PR #2476), promoted by the user as spike #2478, four touching holes first. Promotion gate: one feature epic (#2432) of two; no open issue overlaps (#2419 is presets, #2238 a validation suite); three of four sources read in full, the rest of Rossetto et al. 2023 and its citing papers are step 0; cost one batch at xhigh. | Batch order unchanged. #2478 at effort xhigh. |
| 2026-12-29 | R&D: #2478 | At xhigh. Four touching branes lose the Wada property as soon as they have tension: beside a contact point only two openings meet. The dimension falls from 1.3057 towards 1 without a jump. Three separate holes keep the property, and their dimension falls from 0.957 (T = −0.3) to 0.491 (T = 0.9). Four of five predictions held. The same loss is known for hills at the corners of a tetrahedron (Lai et al. 2000, Fernández et al. 2022); both credited. Doubles gave false boundaries below 1e-7; the probe hands over to quad-doubles. | No slice. Next stays the batch order. |
| 2026-12-29 | 4U-D: #2484 | U10 at high. The Physics Lab has a drawer under its code for what is only read (Problems, Symbols, Derived, Basins), and its right column holds the inspector alone, with section names that follow the scroll, headers that stay in view, and *Changed only*. The drawer and the section scroller are shared controls for the editor shell (U16). | Smoke test with the batch. Next: #2485 (U9) at medium. |
| 2026-12-29 | 4U-D: #2485, #1214, #2461, #2462, #2463, #2482 | U9 at medium. The forms with tight number fields follow the number-field rule; the Kleinian spheres can be read. The Scene Editor and the Animation Editor fit narrow windows, sliders have room in Lighting & FX and Relief 3D, a lost drag on the timeline is undone, and the arrow keys work in the theme gallery from the start. | Smoke test with the batch. #2270 checked: the built sections do not cover board 52, so #2486 (high) and #2487 are filed. Next: those, then the batch's suite and PR. |
| 2026-12-29 | 4U-D: #2486, #2488 | U9a at high. The User System sections open and close, in the Params form and in the Physics Lab, and closed ones show their values on one line. The axis pickers no longer rewrite the launch line of a newly loaded system. | Next: #2487 (medium), then the batch's suite and PR. |
| 2026-12-29 | 4U-D: #2487 | U9b at medium. Launch and Integrator are on the Launch tab of the User System form; #2270 is complete with it. | Next: the batch's full suite, smoke test and PR. |
| 2026-12-29 | 4U-D: #2489 | Smoke test green except for the divider under the docked render of the Scene Editor, which resized the control bar (since #2078). It resizes the render and the timeline now. | Next: the batch's PR. |
| 2026-12-29 | 4U-D merged (PR #2490) | All twelve issues closed. | Next: 4U-E, #2491 (U16) at high. |
| 2026-12-29 | 4U-E: #2491 | U16 at high. The layout of the Physics Lab is a shared control, the code-editor shell; the Lab is its first host and looks as before. | Next: #2492 (U17) at high. |
| 2026-12-29 | 4U-E: #2492 | U17 at high. The User Equation window is the Equation Studio, on the code-editor shell: Save without a question, Revert, Auto-apply, a problem list, settings in sections. Every setting reaches `--batch`; Skip Jacobian did not, nor a saved region, and has a key now. Opening an equation clears Newton Φ, which hid it. | User: Sandbox stays in its own window. Next: #2493 (U18) at medium. |
| 2026-12-29 | 4U-E: #2493 | U18 at medium. The Sandbox editor is on the code-editor shell, in its own window. It shows the escape radius, *Bail if* and smoothing that its render always used, and a text with a problem no longer replaces the working one. | Next: U19 (Examples picker and Morph, high). |
| 2026-12-29 | 4U-E: #2494 | U19 at high. The Equation Cookbook is the Examples picker, with a picture of each entry and the saved equations. Morph exports through the Output profile, off screen, with a preview strip and *Show t on render* (closes #532 and #871 with it). Two examples had always been blank and are fixed. Filed #2495 (batch flag for a morph). | Next: U20 (Region Editor, medium). |
| 2026-12-29 | 4U-E: #2496 | U20 at medium. The Region Editor as board 66: a picture, stored beside current values, themes with an order, Save as…, and it stays open. The two lighting boxes had three outcomes, so they are one choice (Leave / Saved / Stock); the board's wording for the third was wrong. #256: a region can hold its animation until F8. | Next: U21 (Watermark Editor, medium). |
| 2026-12-29 | 4U-E: #2497 | U21 at medium. The Watermark Editor as board 67: list, a picture with the watermark on it (pixel for pixel what the screen shows), swatches with hex, edge diagram. Another name now renames; before, Save left the old one behind. The overlay is off again when only the editor had turned it on. | Next: U22 (ColorGen Editor, medium). |
| 2026-12-29 | 4U-E: #2498 | U22 at medium. The ColorGen Editor as board 68, on the shell: a code box that knows the language, problems with Apply fix, the colours of the theme in a strip, Auto-apply. Two old faults went with it: the typed category was dropped, and the swatch of a theme that colours the inside of the set showed only that colour. | Next: U23 (ASCII FX, medium). |
| 2026-12-29 | 4U-E: #2499 | U23 at medium. The ASCII FX panel as board 69: a row for each effect with switch, slider and field, Find, Only on, own presets shared with the toolbar. Presets reached the effects without what the panel has no control for (Amber Terminal was green); now whole. | Next: #2220, then the full suite. |
| 2026-12-29 | 4U-E: #2220 | At high. The scene text of Math Plane 2D and 3D in the code editor: one statement per line, colours, completion by place (object names by what the action can do, a fractal's keys with defaults), marks, steps list to caret. A completion list stayed open past its word in every language and kept the next one away; it now closes. | Next: the full suite for 4U-E, then push, smoke test, PR. |
| 2026-12-29 | 4U-E smoke test | Green on the RTX 5080, with one wish: the scene text box was small and had no size of its own. It has a grip for the height, the docked Math Studios a splitter for the panel's width, both kept (#2220). `--rendersurfaceprobe` said 11 BAD in the pickers there: its simulated drag went astray after one other pointer move, a drag by hand is good; it now aims at a place on the screen. | Next: PR for 4U-E, then #523. |
| 2026-12-30 | 4U-E merged (PR #2500) | All twelve issues closed. | Next: #523 at high. |
| 2026-12-30 | 4U-E: #523 | At high. Warp moves every colour theme: a gradient turns, a ColorGen theme that reads the new input `warp` does what it says, all others turn their hue. The live view draws a step from the finished frame, so it works at deep zoom: at zoom 2.6e39 and 1920 x 1080 a step takes 5 ms (hue) or 36 ms (gradient) and no frame is calculated, where each step was a whole frame of 0.6 to 1 s before. A step no longer cancels a frame in flight. `--warp` and `--warp-rate` for batch. | Next: full suite, smoke test, PR; then 4U-F (#2096). |
| 2026-12-30 | #523 smoke test | Green on the RTX 5080. Full suite green (14,705 passed). An older bug with three ColorGen themes was filed as #2501 and waits for the end of Phase 4U. The Library's *Apply to view* does nothing for themes: #2503, in 4U-F. Cards for a toolbar over the picture and for ColorGen themes in the Library are in the parking lot. | Next: 4U-F (U24 to U27). |
| 2026-12-30 | #523 merged (PR #2502) | 4U-E is complete. Branch `feat/phase3-panels-4u-f` for 4U-F; first slice filed: #2504 (U24). | Next: #2504 at high, then #2503 (low). |
| 2026-12-30 | 4U-F: #2504 (U24) | At high. Advanced is now Remote, Performance and System; saved windows and cards of the old section open the part that replaced it. Diagnostics start closed; while one is on, the rail has a yellow dot and the status bar says *Diagnostics on*. Environment: one row for each switch with default / off / on, the filters Changed and Developer, a restart mark, and one bar that follows the list. Close Program is Ctrl+Q in any window and asks about unsaved work, which it did not do before. A saved switch marked *live* now really reaches the running program. Nine help ledger rows follow the new menu path. The form baseline also takes in the `--warp` rows that #523 left out. | Next: #2503 (low), then U25. |
| 2026-12-30 | 4U-F: #2503 | At low. *Apply to view* and double-click on a theme in the Library take the same route as the Theme gallery: picture, names and the theme's Lighting & FX. A pick in the Color Theme Editor is now also named in the gallery. | Next: U25 Remote hub. |
| 2026-12-30 | 4U-F: #2505 (U25a) | At high. The client window is now the connections of Control Center → Remote: vault first, a list with each connection's state, *Test connection*, certificate dates with a warning from 30 days, what the server reports. A saved certificate password never comes back into a field. U25 is two issues: the Command panel cannot make every remote request yet, so the old request form stays as a closed card until #2506. | Next: #2506 at high. |
| 2026-12-30 | 4U-F: #2506 (U25b) | At high. A render on a server is a command: `--batch --remote --connection NAME` with the ordinary options, sent as one inline region, so Relief 3D, Lighting & FX, family parameters and exact deep centres arrive. A test sends every flag and checks that it arrives or is refused by name; remote stills match local CPU ones to the pixel. New `--max-minutes`. The Remote section opens the Command panel with the live view, the panel's own command or an old render preset; Run passes the vault's master password on standard input only. The request form is gone. Limits: server video frames have no Relief 3D, no view turn, no steps after the render. |
| 2026-12-30 | 4U-F: #2508 (U26), #2509 | At high. Six windows are now two parts of Control Center → Remote. *This computer as server*: state in words, start / restart / stop with a question before a render is lost, settings with Apply and Discard. *Cluster*: master, workers and jobs as tables, details beside them, tile map, master settings that list their changes. New shared parts: `ListTable` (F-U: sort by title, words when empty, columns that go when it is narrow, chosen row kept over a refresh), `Live.Source` (asks only while the part can be seen), `StateBar`, `TileMapView`. Tried against a real master and worker on this computer, which showed bug #2509. **Left:** a real cluster of several computers (3R), GPUs of a worker are not reported, a worker that ended stays in the list until it is removed. |
| 2027-01-01 | 4U-F: #2510 (U27), #71 | Control Center → System → *File locations*: nine kinds of file that had no folder setting (pictures, videos, audio, 3D models, exports, reports, work files, shader cache, generated calculators), one file read by the window, `--batch`, `--server`, `--master` and `--worker`. A chosen folder that is missing is said in words, not made and not forgotten. An optional tray icon for the server of this computer, off by default. Windows recorded the icon and a slideshow from `--batch` used the chosen work folder. **Left:** the icon's menu clicked by hand, the icon on Linux and macOS. Last slice of 4U-F: full suite, smoke test, PR (closes #2096). |
| 2027-01-02 | 4U-F: PR #2511, #2512 | Smoke test green, PR #2511 open. Two faults found after it, both #2512: the status line on the picture had no server badge and no chip for an offline render, and a click on the badge in the docked bar started a window move instead. Both lines now share one control for that end. | Full suite again for #2512, then merge; next 4U-G. |
| 2027-01-02 | 4U-F merged (PR #2511) | 4U-F is complete; #2096 closed. Full suite green for #2512 (14,774 passed), smoke test green. Branch `feat/polish-4u-g` for 4U-G; first two slices filed: #2513 (U28), #2514 (U29). | Next: #2513 at medium. |
| 2027-01-02 | 4U-G: #2513 (U28) | At medium. The Library's list is a table: sorting by title and by the box are one order for every layout, several rows by mouse or keys, Enter for the main action. In a window under about 1,050 px the Library's sort box and layout buttons were cut off; its bars wrap now. Julibrot Pair, *Field*: gallery and settings side by side from 890 px on. | Next: #2514 (U29) at medium. |
| 2027-01-02 | 4U-G: #2514 (U29) | At medium. *Show Warp* in the theme gallery, the strips of a cycling region and a small ASCII picture in the FX panel move; they stand still when they cannot be seen or the system asks for less motion. A swatch no longer depends on a running Warp when it is made. GT 710 with the remote session disconnected: no difference in a drag (31.1 ± 1.7 and 31.4 ± 1.5 frames a second), which proves little, because Avalonia hardly draws then. | Measure again with a visible desktop at the batch's smoke test (`--rendersurfaceprobe only=previews`). Next: U30 (high). |
| 2027-01-02 | 4U-G: #2515 (U30), #2118, #525 | At high. Theme editor: three saved regions in the edited theme beside the live copy, favourites shared with the theme gallery, *Delete from library…*, columns that can be dragged and that no longer squeeze the settings under 900 px. User Bulb, docked: *Julia c* (a pad for the constant), *Light* and *Stats* on the picture; the CPU route counts the steps of its rays for it. Gate-colour themes need their own rule for the previews: the compatibility check knows nothing about outcomes and let them through to the Mandelbrot set. | Next: #2516 (U31) at medium. |
| 2027-01-02 | 4U-G: #2516 (U31) | At medium. Names for 384 buttons and help targets by one rule, with a test over all forms. A text that is no number or colour keeps the focus on Tab, with a yellow frame. Tab skips the cards of the theme gallery. Contrast matrix of the Palette Builder: blue, grey and yellow with a symbol and a word. | All slices of 4U-G are built. Full suite green (14,779 passed), smoke test on the RTX 5080 green. Next: PR, then 4U-H. |

### 9.4 Active feature epics and WIP overrides

WIP limit: two feature epics in active development (§2).

| Active epic | Since | Note |
|---|---|---|
| - | - | None started under this plan yet. |

| Date | Override (epic started past the limit) | Reason given by the user |
|---|---|---|
| 2026-12-24 | Phase 4U epic "UI platform 2 — Avalonia 12.2, render surface, and redesign completion" placed after Phase 4 and before the Phase 5 tracks (not at the end of a track) | Build the 12.2 platform and the shared UI foundations once, before Phase 5 adds forms; 3O / 3P UI items that it rebuilds move into it |

---

## Appendix A — every open issue by batch

Batch codes: P0, 1A-1F, 2A-2I, 3A-3Q, 4 (spikes), 4U-A-4U-H (Phase 4U, §8.1a), T-* (§8.2 tracks), HW (§8.3),
PARK (parked or conditional: leave until the condition in the issue is met), EPIC (epic
or tracker; closes with its slices).

| Issue | Title | Effort | Batch |
|---|---|---|---|
| #31 | Bug: CalcGen User Guide incorrect image | medium | 1D |
| #44 | V5 (stretch): Vulkan compute — macOS via MoltenVK | xhigh | T-INF |
| #58 | XPlat, Linux: Audio Reactive support | high | T-INF |
| #60 | Perf, XPlat: AVX Support Sweep | high | T-GPU |
| #61 | XPlat, MacOS, Installer: Mac OSX installer smoke test | low | T-INF |
| #63 | Build:  Process to pick up generated color themes add to ColorPalettes.cs similar CalcGen | medium | T-INF |
| #66 | R&D: Implementing Point Clouds | high | 4 |
| #70 | R&D, Imaging, Video, FFMpeg: Review large file./numerous file handling | high | 4 |
| #71 | Client/Server, UI, Admin: Custom file locations | medium | T-INF |
| #72 | CLI, Client/Server, CUI: Full CLI admin program | high | T-INF |
| #75 | UI, Avalonia: Code review/reduction | high | T-INF |
| #109 | SBS stereo fidelity follow-wave: off-axis frustum, FOV, lens pre-warp, TAA parity, hole-fill | xhigh | T-3D |
| #115 | UserBulb: symbolic quaternion DE for general quaternion polynomials (z² case done) | xhigh | 3J |
| #117 | macOS eyedropper: CoreGraphics IColorSampleBridge (cross-plat parity) | high | T-INF |
| #191 | Poster: true tile-based rendering for very large / relief posters | high | T-3D |
| #256 | Region editor: opt-out of animation auto-start (default on) | medium | 4U-E (U20) |
| #274 | UserBulb mesh export: largest-connected-component / small-shell cull | high | 3J |
| #275 | UserBulb mesh export: per-vertex color (orbit-trap albedo) | high | 3J |
| #350 | R&D: C++ code generation from DSLs (tracking) | varies | T-INF |
| #351 | C++ codegen slice 1: ColorGen emitter | high | T-INF |
| #352 | C++ codegen slice 2: Sandbox emitter | high | T-INF |
| #353 | C++ codegen slice 3: CalcGen / User Equation emitter (scalar) | xhigh | T-INF |
| #354 | C++ codegen slice 4: UserBulb 3D emitter | xhigh | T-INF |
| #355 | C++ codegen slice 5: export UI on the four dialogs | medium | T-INF |
| #389 | 3D Rendering Roadmap — reuse the passes FF already computes (parent) | varies | P0 |
| #432 | Benchmark improvements | high | T-INF |
| #523 | Implement Warp for ColorGen and other algorithmic color themes | high | 4U-E, done 2026-12-30 (PR #2502) |
| #525 | Color Theme Editor - Component adjustments | medium | 4U-G (U30, done 2027-01-02) |
| #532 | Equation Morph UI adjustments | medium | 4U-E, built with #2494 |
| #533 | Update Audio Reactive documentation | medium | 3Q |
| #568 | S3: motion blur over Scene-Engine time | high | T-3D |
| #706 | S10 tail — apply a look's emission tint to the render when S5 lands | medium | T-3D |
| #773 | Audio: capture streamed (loopback/mic) audio to a file for later render (Slice B of #435) | high | 3N |
| #780 | Asset Manager: per-asset single import/export buttons (slice B of #79) | medium | 3O |
| #825 | UI scale: preserve manual grip-resize of StatusPanel/Toolbar windows across a scale change | high | 4U-C, done with #2471 2026-12-29 |
| #850 | Epic: Theoretical/frontier fractal best-bets | varies | T-FRO |
| #860 | DEFERRED: CalcGen codegen support for the DSL bailout condition (deep-zoom/SIMD transcendental) | xhigh | 3H |
| #863 | R&D: Dual-orbit escape-geometry map (parameter→escape-space scattering) | varies | T-FRO |
| #868 | Dual-orbit escape-geometry S5 (optional, design-gated): vector-field/glyph render | high | T-FRO |
| #871 | User Equation Morph - generate video function from Morph form | high | 4U-E, built with #2494 |
| #872 | Random Color Theme generator - Make color stops optional, randomize everything else | medium | 3P |
| #904 | Indra's Pearls: rational p/q cusp-group solver (deferred from S6 #897) | xhigh | T-FRO |
| #918 | Parabolic implosion: faithful semigroup-Julia renderer (Tier C, post-S6) | xhigh | PARK |
| #930 | Faithful implosion SG3: Lavaurs-set calculator (z^d + c, gate jump, complex α) + FractalType +... | high | T-FRO |
| #931 | Faithful implosion SG4: complex-α presets + faithful implosion animation | medium | T-FRO |
| #938 | Review User Equation/DSL 3D color theme support | high | 1D |
| #1020 | Autostereogram for flat 2D fractals (depth from smooth iteration / trap distance) | high | T-3D |
| #1092 | Equation language #937 follow-up (deferred): scope ColorGen DSL alignment | high | T-FRO |
| #1202 | User Bulb GPU: orbit-metric colour drivers (trap, escape angle, final magnitude, component) | xhigh | 3J |
| #1210 | Command Builder - Include options for running benchmarks and test suites | medium | 3N |
| #1214 | Kleinian Parameters dialogue reorg | medium | **done** 4U-D, 2026-12-29 (PR #2490) |
| #1245 | Global animation pause/stop keyboard shortcuts | medium | 3O |
| #1265 | Modern-GPU performance sign-off for the GPU parity work (strong fp64 / Turing+) | high | HW |
| #1271 | Measure the accuracy of the highest-precision reference orbit past 1e70 (--odorbitprobe) (SM... | xhigh | 4 |
| #1273 | Only on a fractional-DPI repro: unify the render scale onto ViewCamera | high | done with #2437 |
| #1276 | Split FractalParamsView.axaml per fractal type (5.8) | high | closed 2026-12-27 (superseded by #2072) |
| #1277 | DLA: cached-blit pan/zoom, multiple seeds and a stickiness coefficient (5.13) | high | T-3D |
| #1278 | Apollonian gasket: filled sub-gasket rendering (5.15) | high | T-3D |
| #1279 | Scenes: a graphical Bézier curve editor for keyframe easing and global tracks | high | T-3D |
| #1280 | Scenes: a rack-focus preset | medium | T-3D |
| #1281 | HDRI sky rotation (yaw) field, plus a scene global track for it | medium | T-3D |
| #1282 | GPU deband dither (F11b): on-device visual sign-off | low | HW |
| #1283 | Optional: "flatten over background" export for translucent themes (F10.6) | medium | 3N |
| #1284 | EXR export: read check in a third-party tool (Blender / oiiotool) | low | HW |
| #1286 | Cross-platform manual smoke runs on real hosts (1.S1, 1.12) | low | T-INF |
| #1287 | Release candidates: per-host install verification of the drafted artifacts (1.S2) | low | T-INF |
| #1288 | Self-test: assert the chosen compute device type per platform (1.C3) | medium | T-INF |
| #1289 | ARM64 NEON SIMD lane in CalculatorGen | xhigh | T-GPU |
| #1290 | Acid Warp: on-device visual sign-off of the auto-VJ fade and the cross-fractal warp | low | HW |
| #1298 | Work order: recommended sequence for open issues (2026-10-14) | low | P0 |
| #1305 | Epic: Fractal QR codes — scannable QR export with fractal artwork | varies | P0 |
| #1307 | Linux packaging: ship Palette Builder (AppImage / .desktop entry + icon) | medium | T-INF |
| #1311 | Batch slideshow: Animation-type presets and the adaptive sweep render static (batch parity) | high | 1E |
| #1313 | Batch parity: User Bulb dialog lighting (AO, fog, lights, shadow, bg) not expressible headless | high | 1E |
| #1327 | Vulkan relief / froxel kernels: every buffer is in host memory (#1228 follow-up) | xhigh | 1F |
| #1350 | GPU 3D post: keep the G-buffers on the device (#1181 part 1, needs fast hardware to judge) | xhigh | T-GPU |
| #1353 | Flaky: ImageExportAnimatedGifTests.Frames_CarryTimestampDerivedDelays under full-suite load | xhigh | 1B |
| #1371 | Present GPU-coloured frames straight from the GPU (D3D11 resident present, #1332 part 2) | xhigh | T-GPU |
| #1375 | Overlap frames: async GPU kernel calls + double-buffered outputs (TAA / progressive), upload... | xhigh | T-GPU |
| #1385 | Deep wavefront: coordinate refills with wave intrinsics (Vulkan) so balanced frames don't lose | xhigh | T-GPU |
| #1386 | Wavefront Auto: seed the first deep frame from the preview; tune the constants on other GPUs | xhigh | HW |
| #1388 | Temporal AO / soft-shadow reuse for the GPU 3D and GPU relief kernels | xhigh | T-GPU |
| #1390 | Distance-field cache (#1336): other CPU 3D families, GPU kernels, sub-voxel features, level ... | xhigh | T-GPU |
| #1392 | OIDN (#1338): GPU devices, live-view cost, softening of fractal colour detail | high | T-GPU |
| #1405 | User Bulb shows default source but renders 'Source is empty' until first edit | high | 1D |
| #1408 | Epic: 3D-look fractal QR codes (bevel, relief extrusion, printable) | varies | P0 |
| #1426 | Julia morph / Descend at extreme depth land on black/solid regions: explore iteration cap + ... | xhigh | 1C |
| #1438 | Julia Morph/Explore enhancements | high | 3P |
| #1451 | Bibliography: trace the 'Citations awaiting verification' entries | medium | 2A |
| #1470 | OIDN quality setting (Fast / Balanced / High) — deferred | medium | 3N |
| #1474 | Update FRACTAL_EXPANSION_PROMPTS.md | medium | 3Q |
| #1494 | GPU fp64 shallow kernel for the 1e4..1e12 zoom band (auto GPU/CPU by measurement) | xhigh | T-GPU |
| #1522 | Billiard Rays: optional 'escaped' rule that ignores near-mirror crossings | high | 3M |
| #1523 | Billiard Rays: hover a pixel to see the rays that pass through it | high | 3M |
| #1524 | Billiard Rays: video reveal leg using the progressive batches | medium | 3M |
| #1525 | ColorGen: Billiard Rays per-ray inputs (bounces, path length, gates, crossing value) | high | 2H |
| #1526 | Ray-path inset for the 3D Wada mirror spheres | high | T-3D |
| #1527 | Billiard Rays: fuller prior-art search (inter-ray crossings, escaped class) | medium | 4 |
| #1528 | Billiard layout editor: undo, snap to grid, typed disk positions | medium | 3M |
| #1529 | Billiard Rays: GPU path splat with fixed-point accumulation (only if measurement warrants) | xhigh | T-GPU |
| #1530 | Docs site: regenerate HTML for the Billiards guide and R&D updates | low | P0 |
| #1532 | Billiard Rays: disks as domes / cylinders in the Relief 3D height field | high | 3M |
| #1533 | 3D billiard scene: mirrored cylinders over the ray-density floor (tracker) | varies | T-3D |
| #1534 | 3D billiard scene B1: new 3D type, CPU trace of mirror cylinders over the density floor (#1533) | high | T-3D |
| #1535 | 3D billiard scene B2: materials - Fresnel mirrors, tint, reflectance, matte / emissive floor... | high | T-3D |
| #1536 | 3D billiard scene B3: rays as glowing tubes / beams, presets, docs (#1533) | medium | T-3D |
| #1537 | 3D billiard scene B4: GPU trace (measure first) (#1533) | xhigh | T-3D |
| #1546 | Watermark enhancements | medium | 3N |
| #1638 | Performance benchmark results | low | P0 |
| #1649 | feat(import): .kfr import beyond plain Mandelbrot (other KF formulas, powers, rotation) | high | 3N |
| #1663 | Perf audit: defaults and thresholds tuned on one low-end machine (i5-13420H + GT 710) | high | EPIC |
| #1665 | Perf: per-device calibration of the deep-zoom route (replace fixed thresholds / opt-in flags) | varies | EPIC |
| #1667 | Epic: Control Center Environment panel (FF_* switches, saved, Restart) | varies | EPIC |
| #1670 | Env S3: Restart button with view handoff (#1667) | high | 2C |
| #1671 | Env S4: Safe mode for risky switches (#1667) | high | 2C |
| #1672 | Env S5: Command builder emits the environment prefix (#1667) | medium | 2C |
| #1673 | Nova fractal - Wallpaper does not honor current Post-FX settings | high | 1D |
| #1688 | Batch slideshow: play region audio bindings from --audio | high | 1E |
| #1705 | Remove Power Mode button | medium | P0 |
| #1743 | Flaky: S1269SelectionBoxRepaintTests.SetSelectionBox_Does_Not_Wait_For_A_Blocked_Present_And... | xhigh | 1B |
| #1752 | Flaky test: S1411QrMeshTests.Poster_KeepPreQrPixels_ReturnsTheBufferBeforeTheQr | xhigh | 1B |
| #1756 | Epic: live / interactive responsiveness (drag, pan, edit) | varies | EPIC |
| #1758 | Interactivity S2: overlap the next calculation with Present (ping-pong upload buffer) | xhigh | 2D |
| #1759 | Interactivity S3: 2D calculators snapshot their view so 2D frames can finish in flight | xhigh | 2D |
| #1760 | Interactivity S4: Math Plane 3D interactive speed (no AA while dragging, parallel raster) | high | 2E |
| #1761 | Interactivity S5: cut UI-thread churn per pointer move and per frame | high | 2E |
| #1763 | Interactivity S7: measure and trim the per-frame upload post pipeline | high | 2E |
| #1764 | Interactivity S8: survey other interactions (resize, type switch, edits, wheel, box zoom) | medium | 2E |
| #1769 | Wheel zoom bursts: frames cancelled in turn, gaps up to 1 s | xhigh | 2D |
| #1770 | Flaky: DragFrameStarvationTests MathPlane3DHeavy under full-suite load | xhigh | 1B |
| #1789 | Deep-route calibration S5: validation on this + another machine, #1663 close-out (#1665) | high | HW |
| #1809 | Periodicity early-out for the GPU LA stage kernel (#1630), as #1805 did for the other deep k... | xhigh | 3E |
| #1811 | Solid-region skipping for the generated (CalculatorGen) families | xhigh | 3H |
| #1814 | Adaptive anti-aliasing for the generated (CalculatorGen) and remaining 2D families | xhigh | 3H |
| #1819 | Float-float δ / Z for the float-exp GPU LA kernel (accuracy past 1e50) | xhigh | 3E |
| #1820 | Deep-route calibration: add the float-exp GPU LA kernel as a candidate | high | HW |
| #1822 | Perf: GPU LA kernels climb back at shared stage boundaries (#1614 parity) | xhigh | 3E |
| #1826 | Perf: share the main calc's deep reference orbit with preview sidecars and the rescue probe ... | xhigh | 1C |
| #1827 | Julia morph: queue or cancel clicks while a deep step is still rendering (#1427 part 4) | high | 1C |
| #1828 | Memory: deep reference-orbit arrays are sized to the iteration cap, not the orbit (3.6 GB at... | high | 1C |
| #1875 | External angles of high-period minibrots (period > 1000) | xhigh | PARK |
| #1932 | Flake: S1906 live-host Generated Z2 'the frame never finished' under full suite | xhigh | 1B |
| #1936 | Deep Magnet: superattracting z = 1 trips the glitch test; secondary refs / direct BigFloat cost | xhigh | 3G |
| #1938 | Deep zoom: BLA (4x4) for two-state plans (Phoenix, Spider, prev) | xhigh | 3G |
| #1940 | Deep zoom: TranscendentalJulia on the engine (axis escape predicate, IDeepCentre) | xhigh | 3G |
| #1952 | Deep finders: User Equation, MultibrotRay landing and general Julia morph past 1e13 | xhigh | 3G |
| #1954 | GeneralFinder accepts spurious nuclei near Misiurewicz points (tiny step, large residual) | xhigh | 1C |
| #1979 | Brent periodicity early-out for every family that lacks it (Nova first, then escape-time fam... | xhigh | 3H |
| #1980 | Opt-in chaos early-out (derivative blow-up) for non-escaping maps: Nova, Newton, User Equation | xhigh | 3H |
| #2014 | Perf: spiral path at 1.0e33 got slower in 0.7.2 on a Ryzen 9 5950X (own 1.5 s → 2.1 s) | xhigh | 3F |
| #2018 | Env S6: environment recipes / presets for performance testing (#1667) | medium | 2C |
| #2027 | Live UI: anti-aliasing samples override (the --aa-samples option in the Control Center) | medium | 3N |
| #2028 | GPU deep: colour, smooth, DE and normals on the GPU (cut the ~200 ms host pass and 24 B/px r... | xhigh | 3F |
| #2030 | GPU fp32 deep kernels: float-float δ / Z (SA / BLA / plain), up to ~12 % of iterations off o... | xhigh | 3E |
| #2048 | Epic: Physics refinement and expansion (GPU ODE path, basin skip, Kerr black hole, pendulums... | varies | EPIC |
| #2049 | Physics P1: shared GPU path for ODE families + solid-basin skip | xhigh | 2B |
| #2050 | Physics P2: Kerr black hole shadow with a thin accretion disk | xhigh | T-PHY |
| #2051 | Physics P3: magnetic pendulum basins + double-pendulum flip map | high | T-PHY |
| #2052 | Physics P4: percolation / Ising critical clusters with D(r) against the exact dimension | xhigh | T-PHY |
| #2053 | Physics P5: volumetric Lighting/FX (Froxel3D) for the 3D physics types | xhigh | T-PHY |
| #2077 | Scenes/Engine: camera model for zooming into objects — 3D poses (Dive, Fly-through) and a 2D... | xhigh | EPIC |
| #2096 | UI redesign phase 3: review and analyse Advanced and Environment panels, and the Server / Cl... | medium | 4U-F |
| #2111 | UI: Control Center follow-ups — region thumbnails, region filters, Look counts, Lighting & F... | high | 3O |
| #2118 | Theme Editor: region preview thumbnails, library favourites, delete theme (follow-up to #2068) | high | 4U-G (U30, done 2027-01-02) |
| #2127 | User Equation normals: log-space final step + degree-agnostic smoothing for jump-escape maps... | xhigh | 3I |
| #2128 | Equation DSL: seeded hash()/rand() for random-iteration fractals | high | 3I |
| #2129 | User Equation: escape-probability mode (average K random runs per pixel) | high | 3I |
| #2130 | Flame mode: user-defined DSL map as a variation | high | 3I |
| #2131 | R&D spike: Mandelbrot gravitational lens (Green-function lensing, fractal caustics) | xhigh | 4 |
| #2132 | R&D spike: spectral (coherent) Buddhabrot - Fourier over iteration time | high | 4 |
| #2133 | R&D spike: perturbation deep zoom for ODE basin boundaries | xhigh | 4 |
| #2134 | Epic: Cosmic Web II - universe zoom (large fields, galaxies, stars, lensing, N-body, reioniz... | - | EPIC |
| #2135 | Cosmic Web II A1: camera inside the box, periodic tiling, redshift colouring, survey wedge | high | T-COS |
| #2136 | Cosmic Web II A2: large fields via streamed chunks and nested zoom grids | xhigh | T-COS |
| #2137 | Cosmic Web II A3: on-demand refinement of the clustering hierarchy on zoom | high | T-COS |
| #2138 | Cosmic Web II A4: galaxy level of detail (morphology by environment, discs, bulges, spirals) | high | T-COS |
| #2139 | Cosmic Web II A5: star-field level of detail and star surfaces | high | T-COS |
| #2140 | Cosmic Web II A6: gravitational lensing by the web (Einstein arcs) | high | T-COS |
| #2141 | Cosmic Web II A7: galaxy collisions with fate-coloured stars | xhigh | T-COS |
| #2142 | Cosmic Web II A8: particle-mesh N-body (the web forming under gravity) | xhigh | T-COS |
| #2143 | Cosmic Web II A9: reionization bubbles with percolation readout | high | T-COS |
| #2144 | Cosmic Web II A10: tidal disruption of a star by a supermassive black hole | high | T-COS |
| #2145 | Cosmic Web II A11: stellar streams around a host galaxy | high | T-COS |
| #2146 | Cosmic Web II A12: eternal-inflation bubble nucleation (fractal 'Swiss cheese') | high | T-COS |
| #2147 | Cosmic Web II A13: continuous universe zoom (web -> galaxy -> stars -> black hole) | high | T-COS |
| #2148 | Epic: Orbital dynamics and chaos maps (MEGNO/FLI, Kirkwood gaps, rings, Roche lobes, GW chirp) | - | EPIC |
| #2149 | Orbital chaos B1: chaos-indicator colourings (MEGNO, fast Lyapunov indicator) for ODE families | xhigh | 3B |
| #2150 | Orbital chaos B2: asteroid-belt and planetary stability maps (Kirkwood gaps) | high | T-ORB |
| #2151 | Orbital chaos B3: planetary rings, resonances and shepherd moons | high | T-ORB |
| #2152 | Orbital chaos B4: Roche geometry and mass transfer in close binaries | high | T-ORB |
| #2153 | Orbital chaos B5: barred-galaxy orbit families | medium | T-ORB |
| #2154 | Orbital chaos B6: gravitational-wave chirp (volume render + audio) | high | T-ORB |
| #2156 | Cosmic Web II A0: GPU FFT and large-buffer infrastructure | xhigh | T-COS |
| #2159 | Epic: Physics in the equation language (user ODE systems + Physics Lab) | varies | EPIC |
| #2163 | Physics DSL P4: software double transcendentals in HLSL (shared with #2049) + fp64 GPU route | xhigh | 2B |
| #2171 | [Parked] Engine: per-instance GPU / deep-route switches so test writers can leave the serial... | high | PARK |
| #2174 | Flaky under full-suite load: live FractalRenderHost waits (S1321, S1337, StereoHostWiring, S... | xhigh | 1B |
| #2178 | 2D view orientation: audit +Im-down convention per family; optional "imaginary axis up" | high | PARK |
| #2183 | Spike: parabolic implosion beyond quadratic — Multibrot z^d+c (résidu itératif β, Lavaurs en... | xhigh | 4 |
| #2190 | R&D spike: early universe - inflation model explorer, preheating resonance chart, primordial... | xhigh | 4 |
| #2191 | R&D spike: end-of-the-world branes as Schottky limit sets (multi-boundary AdS/BCFT, measured... | xhigh | 4 |
| #2195 | Epic: Use the hardware — GPU adapter choice, fp32 live physics, animation look-ahead, cluste... | - | EPIC |
| #2198 | U2: animation look-ahead frame cache — render upcoming frames in the background, play from t... | high | 2F |
| #2199 | U3: cluster tiling for the physics / basin families (exact sub-rectangle renders) | high | 2F |
| #2200 | U4: live cluster mode — distribute heavy live frames to workers, assemble progressively, can... | xhigh | 2G |
| #2206 | GPU deep route: ~195 ms of a 221 ms 1080p PerturbInPT frame is outside the GPU (RTX 5080) | high | 3F |
| #2220 | Math Plane 2D/3D: code editor for scene text and scripts (DSL editor parity) | high | 4U-E |
| #2223 | Live view rotation for the 2D camera track (follow-up to #2188) | xhigh | 2C |
| #2224 | Scene timeline Camera lane: show and edit a 2-D shot's 2D camera keys | medium | 2C |
| #2228 | User Bulb non-escaping DE: user distance body (running shell DE), Julia offset, /z/ bailout | high | 3J |
| #2229 | New 3D fractal type: Amazing Octahedron (Pupukuusikko's inversion-first Amazing Box, running... | xhigh | 3J |
| #2230 | Fragmentarium import A: .frag uniforms, groups and presets -> User Bulb params, camera and l... | high | 3K |
| #2231 | Fragmentarium import B: translate GLSL DE() to the User Bulb language (escape-time, running-... | xhigh | 3K |
| #2233 | Epic: FF as a dynamical systems instrument (research trust, data out, parameter space, SDEs,... | varies | EPIC |
| #2234 | Dynamical systems O1: observables library (Lyapunov spectrum, FTLE fields, basin entropy for... | xhigh | 3C |
| #2235 | Dynamical systems O2: diagnostics and convergence report + symplectic integrators | xhigh | 3D |
| #2236 | Dynamical systems O3: raw data export (physics AOVs, trajectories) and run manifest | high | T-DYN |
| #2237 | Dynamical systems O4: Python scripting client for the render server | high | T-DYN |
| #2238 | Dynamical systems O5: validation suite against published results | high | T-DYN |
| #2239 | Dynamical systems P1: parameter-space slicing and bifurcation views for user systems | high | T-DYN |
| #2240 | Dynamical systems S1: stochastic systems (`sde` kind) with seeded per-pixel noise | xhigh | T-DYN |
| #2241 | Dynamical systems F1: 2D field engine (stateful grid stepper, boundaries, CFL guard, checkpo... | xhigh | T-DYN |
| #2242 | Dynamical systems F2: field system text (fields, operators, boundaries, initial fields, method) | high | T-DYN |
| #2243 | Dynamical systems F3: spectral methods for field systems (FFT operators, ETDRK4, split-step ... | xhigh | T-DYN |
| #2244 | Dynamical systems F4: field presets and gallery (Gray–Scott, Turing, CGLE, Kuramoto–Sivashin... | medium | T-DYN |
| #2249 | Physics DSL P6 follow-up: GPU route for user-system maps, attractor rules and stroboscopic s... | xhigh | 2B |
| #2261 | Physics colour C1: ColorGen physics inputs (fate, time, steps, final state, monitors, energy... | high | 2H |
| #2262 | Physics colour C2: hue = fate, brightness = channel for every physics family + final-angle c... | high | 2H |
| #2263 | Physics colour C3: Lagrangian descriptors colouring for user systems (forward / backward arc... | xhigh | 3C |
| #2264 | Physics colour C4: basin-boundary emphasis, Wada markers and local basin entropy for all cat... | high | 3A |
| #2265 | Physics colour C5: trust overlay - mark undecided, step-capped, drifting and precision-limit... | high | 3D |
| #2266 | Physics colour C6: two-channel (bivariate) colour theme kind, promoted from Dual Orbit | high | 2I |
| #2267 | Physics colour C7: per-category colour override + legend for all categorical families | high | 2H |
| #2268 | Physics colour C8: log-density colouring for Math Plane sections, attractors and map orbits | medium | 2I |
| #2270 | Design review: User System inspector sections layout (length) and narrow numeric fields acro... | medium | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2272 | Status bar badges for every fractal type (route, precision, quality) - and unclutter the sta... | high | 3D |
| #2274 | Vulkan compute kernels: device-local buffers (10-20x slower than D3D11 on discrete GPUs) | xhigh | 1F |
| #2278 | Tests: three GPU/pan speed tests always fail on fast GPUs (S1330, S1340, S1342) | high | 1B → 1Cb (rest) |
| #2279 | Black Hole Shadows GPU kernel: Finite() by exponent bits (v - v == 0 can fold, accepting NaN... | high | 1A |
| #2280 | GPU ODE template fp32: a step with NaN stages is accepted (float Finite folded), traces run ... | xhigh | 1A |
| #2281 | Three-Body Lagrange view: the Jacobi constant C control does nothing | medium | 1D |
| #2282 | Relief 3D: physical-field height sources for the physics families | high | 3L |
| #2283 | Three-Body: 3D Newton basins of the spatial problem as a volume (under P5 #2053) | xhigh | T-PHY |
| #2284 | Manev-potential Copenhagen basins: 5 to 13 libration points (source named in the issue) | medium | 3L |
| #2285 | Basin measures for Lagrange and Newton Phi basins: boundary dimension, uncertainty exponent,... | high | 3A |
| #2286 | R&D spike: solar-system particle fates - radiation pressure, moving planets, escape/capture ... | high | 4 |
| #2290 | Poster / Wallpaper exports don't match the live view's image grade (Adaptive dropped; check... | high | 1D |
| #2291 | Flaky under full-suite load: JobStore transient-handle holder never starts; InteractionTrace CalcEnd... | medium | 1B |
| #2294 | Vulkan: frame outputs in host memory (default Auto placement) cap discrete-GPU shallow frames at... | xhigh | 1Cb |
| #2295 | GPU shallow wavefront schedule gives no gain on RTX 5080 (0.91x; on by default) | xhigh | 1Cb |
| #2296 | Shallow GPU TDR row bands make fast GPUs latency-bound (RTX 5080 frames 1.4-13.6x slower than... | xhigh | 1Cb |
| #2302 | Shallow GPU: big high-cap frames pay one tail per TDR band on fast GPUs (cap 100k whole set 3.4x... | xhigh | 1Cb |
| #2376 | Buddhabrot Metropolis sampling draws a biased picture (orbits deposited without the 1/score... | high | next debt slot (proposed) |
| #2378 | R&D spike: Magnet 1 as a Potts magnet (temperature plane, free energy, quantum time) | high | 4 |
| #2380 | Credits missing or wrong for stripe average, TIA, curvature average and exponential smoothing | medium | next debt slot (proposed) |
| #2381 | R&D spike: self-similar engraving theme (line art on the fractal's own field lines) | high | 4 |
| #2405 | Solar-system fates 1: dust and Sun-Earth-Moon presets for User System (under #2048) | medium | T-PHY |
| #2406 | Solar-system fates 2: draw User System particles at time t, coloured by fate (F-G, under #2048) | high | T-PHY |
| #2408 | Deep zoom for the Henon-Heiles exit basins (slice 1 of the #2133 spike, under #2048) | xhigh | T-PHY |
| #2410 | Any thin lens in the magnification map: Mandelbrot and Julia potential, component-centre stars, user psi (F-F, slice 1 of the #2131 spike) | high | T-FRO |
| #2411 | Sky through the fractal: gravitational lens view at any depth from stored frame buffers (slice 2 of the #2131 spike) | high | T-FRO |
| #2413 | Period map for the Buddhabrot family: visits counted by n mod p, phase and share views (slice 1 of the #2132 spike) | high | T-FRO |
| #2416 | Early-universe presets for User System: inflation starts, closed universe, preheating charts, n_s-r plane (slice 1 of the #2190 spike) | medium | T-COS |
| #2418 | Kleinian: ripples on large spheres, because the surface normal is taken from a distance without a sign | medium | T-3D |
| #2419 | End-of-the-world-brane presets: reflections in 4 and 6 boundary circles, hemispheres as a Kleinian region (slice 1 of the #2191 spike) | medium | T-FRO |
| #2422 | Perf: DD, QD and OD reference orbits miss the period of minibrot centres (orbit runs to the iteration cap) | high | T-GPU |
| #2424 | Bug: the Kifs Menger fold is not the Menger sponge (the 8 corner cubes are missing) | medium | T-3D |
| #2425 | Export point cloud: evenly spread surface points of the 3D fractals as PLY (slice 1 of the #66 spike) | high | T-3D |
| #2427 | Bug: a video frame that cannot be written cuts the video short, and the export reports success | medium | T-INF |
| #2428 | Bug: very large pictures: JPEG over 65,500 pixels ends the app, WebP over 16,383 is saved as PNG, watermark fails over 2 GiB | medium | T-INF |
| #2429 | Video: raw frames piped into ffmpeg instead of PNG files (slice 1 of the #70 spike) | high | T-INF |
| #2430 | Remote render: files over about 805 MB never reach the client; send bytes straight to disk (slice 2 of the #70 spike) | high | T-INF |
| #2461 | Bug: Lighting & FX and Relief 3D have no room for the sliders between 560 and 700 px | medium | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2462 | Bug: Scene Editor and Animation Editor: controls overlap or run out of a narrow window | medium | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2463 | Bug: scene timeline: an interrupted drag goes on without a button and changes the shot length | medium | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2464 | Flaky test: RoleAwareRateLimiterTests can get a new token while it runs | low | 4U-B, done 2026-12-28 |
| #2465 | FormRegression: hide values of the machine in the layout baseline | low | 4U-B, done 2026-12-28 |
| #2432 | Epic: UI platform 2: Avalonia 12.2, render surface, and redesign completion (Phase 4U) | varies | EPIC |
| #2433 | Spike U-S1: the main render inside the Avalonia tree, through composition GPU interop | xhigh | 4 |
| #2434 | Spike U-S2: Avalonia's Fluent2 theme under the Redesign tokens | medium | 4 |
| #2435 | U1: Avalonia 12.0.5 to 12.2.2 (app and Palette Builder) | high | 4U-A |
| #2459 | U2: baselines for the forms, so layout changes are seen | medium | 4U-A |
| #2460 | U8: container queries and FlexPanel instead of width checks in code | high | 4U-A |
| #2436 | U7: one rule for number fields (Num.Kind widths, spinners, display, guard test) | high | 4U-A |
| #2437 | Bug: soft picture on screens not set to 100 %: FF calculates in Avalonia units, not screen pixels | medium | T-INF, done 2026-12-27 |
| #2438 | Drags answer up to two refreshes late: the swap chain lets three frames wait | medium | T-INF, done 2026-12-28 |
| #2439 | U4: Avalonia draws the render itself (upload on its render thread), native window as the way out | xhigh | 4U-B, done 2026-12-29 |
| #2467 | U6: docked studios draw the render themselves, at their own size, and can hide the render window | xhigh | 4U-B, done 2026-12-29 |
| #2482 | Bug: Color Theme gallery: Left / Right and 1-4 do nothing while the search box has the keyboard | medium | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2484 | U10: bottom drawer for long inspectors, first in the Physics Lab | high | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2485 | U9: the number-field rule on the remaining forms | medium | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2486 | U9a: User System cards that open and close, with a one-line summary | high | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2487 | U9b: Launch and Integrator cards on the Launch tab of the User System form | medium | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2488 | User System: the axis pickers rewrite the launch line of a newly loaded system | low | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2489 | Scene Editor: the divider between docked render and timeline moves the controls, not the render | low | **done** 4U-D, 2026-12-29 (PR #2490) |
| #2491 | U16: code-editor shell, first host the Physics Lab | high | 4U-E, built 2026-12-29 |
| #2492 | U17: Equation Studio, the User Equation window on the code-editor shell | high | 4U-E, built 2026-12-29 |
| #2493 | U18: Sandbox on the code-editor shell, in its own window | medium | 4U-E, built 2026-12-29 |
| #2494 | U19: Examples picker and Equation Morph panel | high | 4U-E, built 2026-12-29 |
| #2495 | Batch: a flag for an equation morph video | medium | after 4U-E; needs #2494 |
| #2480 | U15: floating toolbox on the main render | high | 4U-C, done 2026-12-29 |
| #2479 | U14: movable, resizable, pinnable pickers | high | 4U-C, done 2026-12-29 |
| #2475 | U13: help drawer inside the main window | medium | 4U-C, done 2026-12-29 |
| #2473 | Bug: mouse dead on the render after the window shrinks (un-maximise, side by side); regression from #2467 | medium | 4U-C, fixed 2026-12-29, own PR #2477 |
| #2472 | U12: controls on the main render: Math Studio tools, status pill, blur | high | 4U-C, done 2026-12-29 |
| #2471 | U11: tool windows with their own title bar (Compact, Pin, F1), size kept across a UI scale change | high | 4U-C, done 2026-12-29 |
| #2468 | Bug: right-drag over the docked render moves the workspace; zoom box outline misplaced in a fitted picture | medium | 4U-B, done 2026-12-29 |
| #2469 | Flaky test: Cancelling_Stops_Within_A_Run counts its own late timer | low | 4U-B, done 2026-12-29 |
| #2443 | Bug: status bar text is cut with an ellipsis although there is room | low | T-INF, done 2026-12-28 |
| #2444 | Bug: panning a saved region changes its iterations (1757 to 7028) and its picture | medium | T-INF |
| #2445 | Tests: the full suite can run a 16 GB machine out of memory and fail a GPU kernel compile | - | T-INF, deferred |
| #2446 | Tests: the User Bulb migration test leaves a preset file that fails a mesh export test after it | low | T-INF |
| #2449 | Hint text in empty text boxes is too faint (2.5 to 1 contrast) | low | T-INF |
| #2451 | Bug: discs in the wrong colour where an orbit leaves in one leap (Magnet 1 and 2, equations with a pole) | medium | T-INF |
| #2452 | Magnet free energy: a weighted sum along the orbit as a colour channel (slice 2 of the #2378 spike) | high | T-FRO |
| #2453 | Potts magnet presets: the temperature plane of Magnet 1 and 2, regions at the published crossings (slice 1 of the #2378 spike) | medium | T-FRO |
| #2455 | Bug: colour-language themes that read nx, ny or pxScale get 0 for them on shallow GPU frames | medium | T-INF |
| #2501 | Bug: ColorGen themes Two Tone Moon and Two Tone Red Moon no longer work, Example Plasma equals Disco Interference | medium | T-INF, after Phase 4U; with #2455 |
| #2503 | Bug: Library, Colour themes: Apply to view changes the theme's name but not the picture | low | 4U-F |
| #2504 | U24: Performance, System, Environment and Remote sections in the Control Center (was Advanced) | high | 4U-F |
| #2505 | U25a: Remote section: connections with vault, state, test and certificates (was the client window) | high | 4U-F |
| #2506 | U25b: remote renders from the Command panel; the old request form goes | high | 4U-F |
| #2508 | U26: read-only tables; server and cluster in the Remote section | high | 4U-F |
| #2509 | Cluster: idle workers count as lost half of the time; workers report no load, tiles or free memory (bug) | medium | 4U-F |
| #2512 | Bug: server badge missing on the picture's status line; click on it in the docked bar does nothing | medium | 4U-F |
| #2510 | U27: tray icon for the server; custom file locations in System (with #71) | medium | 4U-F |
| #2513 | U28: Library list as a table; Julibrot Pair field gallery in two columns when wide | medium | 4U-G |
| #2514 | U29: animated previews of palette cycle, hue cycle and ASCII FX on the render thread | medium | 4U-G |
| #2515 | U30: theme editor previews, favourites, delete and columns; User Bulb picture tools | high | 4U-G |
| #2516 | U31: focus order, names for screen readers, colours of the Palette Builder contrast matrix | medium | 4U-G |
| #2507 | Bug: server video frames drop a region's Relief 3D | high | T-INF, after Phase 4U |
| #2456 | Engraving theme: line art on the field lines of the Mandelbrot set (slice 1 of the #2381 spike) | medium | T-FRO |
| #2478 | R&D spike: branes with tension, dimension and Wada property against T (four touching holes first) | xhigh | T-FRO |
