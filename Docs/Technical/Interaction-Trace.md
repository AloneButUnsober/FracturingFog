# Interaction Trace (input to screen)

Issue #1762, slice S6 of the live / interactive responsiveness epic #1756.

The interaction trace follows a drag, pan or edit from the moment the pointer event reaches FF to
the moment its frame is on screen. It records where the time goes on each thread. The #86 trace
(`FF_GPU_PERTURB_DEBUG`) starts at `Trigger`, so it can't show the UI thread's part. It also
writes one formatted line per event straight to the file, which adds cost to the threads it
measures.

## Recording a trace

1. Start FF with the variable set. In PowerShell:

   ```powershell
   $env:FF_INTERACTION_TRACE = "1"; .\FracturingFog.exe
   ```

2. Do the interaction. Pause about a second between tests, so the analyser can tell them apart.
3. Close FF. The trace is `%TEMP%\ff_interaction_trace.csv`. It is rewritten each time FF starts,
   so copy it somewhere first if you want to keep it.
4. Analyse it:

   ```bash
   python Tools/InteractionTrace/analyze_interaction_trace.py "$TEMP/ff_interaction_trace.csv"
   ```

   Use `--json` for machine-readable output and `--gap-ms N` to change how long a pause splits
   two interactions (default 400 ms).

When the variable is off, each trace point is a static call that reads one field and returns. It
allocates nothing (a guard test checks this). When the variable is on, a record is a struct
written into a fixed ring of 131,072 records with one interlocked increment. A background
thread writes the ring to the file every 100 ms. If the ring laps before it is written, the file
says how many records were dropped.

## What is recorded

One CSV row per event: `t_us,thread,kind,seq,a,b`. `t_us` is microseconds since the trace
started, on the Stopwatch clock. `seq` is the frame job's upload sequence number, the same number
the #86 trace and the newest-wins gate use. The header names the fractal types.

| Kind | Where | `a` | `b` |
|---|---|---|---|
| `PointerMove` | render surface, UI thread | OS-to-handler delay, ms (-1 unknown) | points coalesced into the event (1 on the Windows native surface) |
| `InputOther` | press / release / wheel / key | OS-to-handler delay, ms | input kind (1 press, 2 release, 3 wheel, 4 key) |
| `InputHandled` | handler returned | handler time, µs | input kind (0 move) |
| `RenderHint` | `MainViewModel` | 0 full, 1 fast (progressive), 2 interactive (Math Plane editor) | |
| `PacerRequest` | `InteractiveTriggerPacer` | 0 started, 1 forced, 2 collapsed into the pending request | |
| `PacerFire` | pacer starts the pending request | 0 on a landed frame, 1 by its watchdog | |
| `TriggerEnter` | `FractalRenderHost.Trigger` | | fractal type |
| `TriggerExit` | Trigger returned | `ApplyView` µs | flags: 1 kept in flight, 2 cancelled a frame in flight, 4 progressive, 8 3D, 16 on the UI thread |
| `CalcStart` / `CalcEnd` | calc thread | stage (0 final) | `CalcEnd`: 1 cancelled. `CalcEnd` is stamped when the job returns, after its upload was queued, so the upload's `UploadStart` can come first (#2291); the hand-off is `UploadQueued`. |
| `UploadBarrier` | calc thread waited for the previous upload | wait, µs | |
| `UploadQueued` / `UploadStart` / `UploadEnd` | upload hand-off to the thread pool | stage | |
| `PostPipeline` | final frame's post-FX, overlays and HUD | µs | |
| `PostStage` | one stage of that post pipeline (#1763) | the stage: 1 relief, 2 grade / copy, 3 relief post, 4 view transform, 5 debug HUD, 6 interior composite, 7 moiré, 8 stereo, 9 turn, 10 pre-overlay snapshot, 11 heatmap, 12 grid / watermark / selection box, 13 3D math overlay, 14 math overlay, 15 transition, 16 perf HUD, 17 full-res snapshot (after Present), 18 depth lookup | µs (every stage is marked; a skipped one shows about 0) |
| `Present` | `UpdateTexture` + `Render` (a vsync'd Present blocks here) | µs | stage; -1 re-present, -2 resize, -3 external buffer |
| `Landed` | the host's `FrameLanded` | stage | |
| `Dropped` | calculated but not shown | 1 cancelled, 2 final superseded, 3 preview superseded | |
| `UiLag` | UI-thread probe | post-to-run delay, µs | |
| `Resize` | host resize | width | height |
| `StartupPhase` | a startup step finished (#1773) | the step (see below) | µs since the process started |

**Where the render surface's input arrives.** On Windows the swap chain is a native child HWND
that receives every mouse message itself, so the Avalonia `InputSponge` never sees them.
`FracturingFog.Win/NativeMouseForwarder.cs` subclasses that HWND and forwards the messages to the
input controller. The trace marks them there, using `GetMessageTime` for the OS stamp. On the
other platforms `AvaloniaInputAdapter` marks them, using the Avalonia event's time stamp.

**OS-to-handler delay.** Avalonia stamps a pointer event with the OS message time. On Windows
that is `GetMessageTime`, milliseconds since boot. The trace subtracts it from
`Environment.TickCount`, which counts on the same clock, and both move in steps of about 15.6 ms.
So the delay is coarse, but it shows when the UI thread is too busy to read its message queue.
Other platforms stamp from other clocks. A difference outside 0–10 s is recorded as -1.

**Coalesced points.** This is `PointerEventArgs.GetIntermediatePoints(...).Count`: how many raw
moves were merged into the one event FF handled.

**UI lag probe.** `UI.Avalonia/Services/UiLagProbe.cs` posts a stamped callback to the UI thread
every 10 ms, with one in flight at a time, and records how long it waited. It also tells the
trace which thread is the UI thread.

## What the analyser reports

The analyser splits the trace into interactions: runs of input with no pause longer than
`--gap-ms`. Input here means presses and releases, wheel steps, keys, render requests and window
resizes. A bare pointer move doesn't count, because hovering over the image moves the mouse
without rendering. It follows each one for up to 1.5 s, so that its last frames land. For each
interaction it gives the p50 / p95 / max of:

- **Input.** Moves per second, coalesced points, OS-to-handler delay, handler time by input kind,
  and UI lag. UI lag while idle is reported separately as a baseline.
- **Pacer.** Requests that started a render, were forced or were collapsed, and fires on landing
  or by the watchdog.
- **Trigger.** Count and rate, time in `Trigger`, `ApplyView` time, how many ran on the UI
  thread, and frames kept or cancelled in flight.
- **Calc thread.** Queue wait from Trigger to calc start, upload-barrier wait, calculation time
  for previews and finals, cancelled frames, and the share of the drag the calc thread was busy.
- **Upload.** Thread-pool delay, post pipeline (and each of its stages that took 50 µs or more,
  #1763), Present time by stage, total upload time, and the share of the drag Present was busy.
- **Screen.** Frames landed and per second, the gaps between them, and frames dropped by reason.
- **Input to screen.** For each move made with a button held (or, when there are none, each
  render request), the time until the first landed frame that comes from a Trigger started after
  it. With the OS stamp added, this is OS-to-screen. It does not
  include the display's own scan-out.

It then prints verdicts that tie the numbers to the epic's slices:

| Verdict | Fires when |
|---|---|
| S5/S6: UI thread busy | OS-to-handler p95 is longer than one display refresh (16.7 ms) |
| S5: slow handler | the move handler p95 is over 4 ms |
| S5: UI lag | posted work waits over 8 ms (p95) |
| S5: Trigger on the UI thread | Trigger p95 is over 4 ms and it ran on the UI thread |
| S2: barrier wait | the calc thread spent over 10% of the drag waiting for the previous upload |
| S2: serial pipeline | Present is busy over 50% of the drag and the calc thread under 50%. The verdict estimates the frame rate if they overlapped: 1000 / max(calc, Present). |
| S3: 2D cancels | a 2D drag had frames cancelled mid-calculation |
| S4: Math Plane 3D | a Math Plane 3D frame's median calculation is longer than one refresh |
| S7: post pipeline | the post pipeline is over 25% of a final frame |
| S7: pool delay | uploads waited over 4 ms (p95) for a thread-pool thread |
| S8 resize | the interaction had window resizes. The verdict gives the UI lag, the frames calculated at the old size and shown after the swap chain was resized, and the uploads still running when the swap chain was resized. |

`--selftest` checks the analysis against a small hand-built trace with known answers. CI runs it
in the tools workflow.

## First reading: the host test with a vsync stub

`InteractionTraceTests` drags through the real `FractalRenderHost`, paced by the S1 pacer, with a
renderer stub whose `Render` blocks the way a vsync'd Present does. Its trace, run through the
analyser on the development machine:

| | 2D Mandelbrot pan, 320×200 | Mandelbulb, progressive, 480×320 |
|---|---|---|
| Triggers / frames landed during input | 22 / 20 (33.5/s) | 21 / 19 (31.8/s) |
| Calculation, median | 2.5 ms final | 4.5 ms preview |
| Present, median | 25.3 ms | 25.3 ms |
| Present busy / calc busy | 90% / 14% | 92% / 32% |
| Handler to screen, p50 / p95 | 43 / 60 ms | 45 / 60 ms |

Since S1, the pacer starts the next render only when a frame lands, and a frame lands only after
its Present. So calculation and Present run one after the other, never at the same time. That is
the S2 headroom (#1758): overlapping the next calculation with the current Present. It needs a
second upload buffer and a pacer release at upload start, not at landing. (Measured as a no-go
for paced input in 2026-12: see *#1758 rework: measured with a vsync model* below. A vsync'd
Present blocks only until the next vblank, so the serial pipeline already overlaps enough.)

## First live reading (2026-11-13, user's machine, about 1280×744, 60 Hz)

This trace was recorded before the native mouse forwarder was traced, so it has no pointer-move
records. The input side is read from the render hints instead.

| Interaction | Frames shown / s | Longest gap | Calc median | Present median | Handler to screen p50 / p95 | UI lag p95 |
|---|---|---|---|---|---|---|
| 2D pan | 59 | 37 ms | 14.6 ms final | 0.4 ms | 25 / 33 ms | 0.5 ms |
| 2D wheel zoom (2 bursts) | 4–10 | **1071 ms** | 15–23 ms | 0.4 ms | 46–208 / 101–1052 ms | 0.6 ms |
| 2D deep pan (previews) | 52 | 42 ms | 15.5 ms preview | 0.4 ms | 29 / 37 ms | 0.4 ms |
| Mandelbulb orbit | 46–48 | 28 ms | 19 ms preview, 240 ms final | 0.5 ms | 31 / 41 ms | 0.5 ms |
| Quaternion Julia orbit | 45–53 | 55 ms (307 once) | 19 ms preview, 63 ms final | 0.4 ms | 31 / 41 ms | 0.5 ms |
| Math Plane 3D orbit | 62–64 | 33 ms | 2.2 ms | 12.7 ms (vsync wait) | 25 / 32 ms | 0.4 ms |
| Math Plane 2D drag | 60–62 | 84 ms | 1.1 ms | 13.8 ms (vsync wait) | 25 / 32 ms | 0.4 ms |
| Window resize (9 drags, 116 steps) | 0–20 | 256 ms | 13–27 ms | — | — | 35–66 ms (max 195) |
| 2D pan, perf HUD on | 60 | 52 ms | 4.1 ms preview | 9.6 ms preview | 25 / 33 ms | 0.8 ms |

What it says about the remaining slices:
- **Drags and pans are at the display rate,** limited by the calculation or by vsync. Latency is
  about 1.5 refreshes from handler to screen. The UI thread is idle during drags (lag p95
  under 1 ms), so S5 (#1761) has little to win for drags.
- **S2 (#1758):** this only gains where Present waits for vsync (Math Plane at 60–64/s) or where
  calculation is about one refresh long. The 2D and 3D drags here are calc-bound, at 14–19 ms
  per frame, so S2 alone won't raise them.
- **S3 (#1759):** few 2D frames were cancelled while dragging, because the S1 pacer already keeps
  the view still under a frame. Wheel zoom is a different story: it isn't paced, and it cancels
  frame after frame (#1769). Since #1769 a wheel step (any `RenderHint.Full`) is a paced
  progressive request; in `S1769WheelBurstPacingTests` (36 steps 42 ms apart over 190 ms frames)
  the old coalesce showed 0 new images in 1.5 s and the pacer 16–18 a second, longest gap about
  140 ms. A live re-trace is still to come.
- **S3 (#1759), done another way:** after #1769, traces of paced wheel bursts and pans in a test
  harness (2D Mandelbrot and Burning Ship, frames of 31–191 ms) showed 0–17 Triggers that
  cancelled a 2D frame in 1.5 s. The pacer forced none of the Mandelbrot ones: they were
  progressive stages superseded by the next step, already out of date. The forced ones (Burning
  Ship, no preview: 4–6) cancel the frame in flight, even a calculated one being uploaded.
  So instead of per-calculator view snapshots, the pacer asks the host
  (`KeepInFlightFrame`: a preview stage, a frame whose last full render took ≤ 50 ms, or a frame
  being uploaded) and holds the force while that holds, up to HardStaleMs. Forced cancels fell
  from 4–6 to 2 in those runs. Non-paced Triggers still cancel 2D frames.
- **S2 (#1758), tried and moved to its own branch:** freeing the calculators' buffers at the
  Present (the upload barrier as a count, no second buffer needed) and releasing the pacer there
  doubled cheap drags in the test (14 ms Present stub: 31 → 60 images/s). The live trace on the
  GT 710 box showed it adds one to two display periods of latency where Present is the limit, for
  no gain in rate (see *Live reading: batch 2D* below). It is reworked on
  `perf/present-overlap-1758`; this branch keeps the pacer on `FrameLanded`.
- **S2 (#1758), rework result: no-go.** With a test display that blocks like a vsync'd flip swap
  chain, the pacer released at landing already shows a new frame every refresh while frames fit
  in a period, and releasing it at the Present adds a period of latency for the same rate. The
  rework found #2328 instead (the pacer counted a follow-on stage's landing as its own). See
  *#1758 rework: measured with a vsync model* below.
- **S5 (#1761), done (2026-12-22):** the live traces of both machines show the UI thread idle
  during drags (move handler p95 under 0.1 ms, posted work waits p95 about 1 ms), so S5 trims work
  that grows with open UI rather than raising the frame rate. Counted in `S1761UiChurnTests`: a
  Math Plane 3D orbit move raised 15 property changes (the whole map block) and now raises the
  camera's 2; each finished frame refreshed both Math Plane sections (49 changes, the inactive one
  included) and now re-raises only what changed since the bindings were last told (0 when nothing
  did), with at most one refresh waiting on the UI thread. The status bar was left as it is: a
  Trigger re-sets the same "Calculating…" text (no change raised), and the frame text only
  alternates with it when a full frame over 250 ms finishes mid-drag, which neither trace showed.
- **S4 (#1760):** Math Plane 3D already runs at the refresh rate (2.2 ms calc) on Draft.
- **S4 (#1760), done (2026-12-22):** on High, Ultra and Extreme the host supersampled every Math
  Plane 3D frame 4–16 times, drags included, and the AA did nothing: the jitter moved the centre,
  which the Math Plane 3D camera never reads. The calculator now shifts its projection by the
  jitter (`ISubPixelJitter`), and an interactive frame skips the AA (`IDeferAaWhileInteractive`):
  an AA settle of the same view follows it and any new move cancels the settle. In
  `S1760MathPlane3DDragAaTests` a torus orbit drag on High lands frames at the Draft rate (22/s
  each in Debug). The raster passes run in row bands, byte-identical to the serial loop
  (`S1760ParallelRasterTests`). 1080p frame, before → after: torus 13.6 → 8.3 ms, Mandelbulb mesh
  54 → 21 ms; at 4K 47 → 21 and 181 → 54 ms. Cosmic Web and User System volume have the same
  no-op AA: #2330.
- **S7 (#1763):** the post pipeline is 0.7–1.0 ms. That is small next to a 15 ms calculation.
- **S7 (#1763), done (2026-12-22):** each stage is now traced (`PostStage`). With every overlay and
  post option off the pipeline was three full-frame copies: the neutral-grade copy, the pre-overlay
  snapshot and the full-res snapshot, 0.6 ms each at 1080p and 2.5 ms at 4K. The full-res snapshot
  now swaps buffers with the snapshot pool, and the two copies left run in parallel chunks (memory
  bound: 2.5 → 2.0 ms at 4K). Stages summed, before → after: 1080p plain 1.86 → 1.06 ms, grid and
  watermark 2.45 → 1.59, everything on 4.84 → 3.22; 4K plain 7.47 → 4.10, grid and watermark
  8.16 → 5.17, everything on 9.91 → 6.63. The no-op stages (interior composite, moiré) already
  returned without touching the buffer. Left as they are: the grade copy and the snapshot are
  needed while anything draws on the frame (removing the snapshot copy on overlay-free frames would
  give one buffer three roles); grid and watermark (0.65 ms at 1080p, 1.1 ms at 4K) stay on the CPU,
  as GPU compositing would need per-backend overlay code for about 1 ms. `S1763UploadPipelineTests`
  checks a fresh frame, a post-FX repaint and a selection-box repaint byte for byte over a matrix of
  grade, view-transform and overlay settings.
- **Resize (#1768):** blocks the UI thread up to 195 ms a step. 41 of 116 frames calculated at
  the old size were shown after the swap chain was resized (the flashing). 6 uploads were reading
  the calculator's buffers when a resize swapped them (the likely cause of the banding).

## Second live reading: window resize (#1768)

The second trace was recorded on 2026-11-13 with native mouse tracing. While a window edge was
dragged (110 resize steps):
- 24 frames calculated at the old size were shown after the swap chain had been resized;
- 14 uploads were still reading the calculators' buffers when a resize swapped them;
- the UI thread stalled for up to 135 ms.

The first trace showed the same pattern: 41 of 116 frames, 6 uploads, and stalls of up to 195 ms.

Before the fix, `FractalRenderHost.Resize` did four things in this order:
1. resized the swap chain and presented it;
2. cancelled the frame in flight;
3. waited for the calc thread only;
4. reallocated the buffers.

Each window size step also posted its own `Resize` to the UI thread, so stale steps queued up
behind a slow one. With #1768:
- a frame job (calc thread) and its upload (thread pool) hold a shared buffer gate. `Resize`
  cancels the frame, then takes the gate exclusively, so it waits for both before it resizes the
  swap chain or any buffer. The calc thread waits for the upload barrier before it takes the
  gate; otherwise it would deadlock against a waiting resize.
- the bootstrap keeps one resize post pending at a time, and that post applies the newest size.

`ResizeTearTests` resizes the real host in a burst between sizes of different aspect, with a
vsync-blocking renderer stub. It checks:
- every image after a swap-chain resize has the new size, apart from the one re-present that
  bridges the resize;
- the plain view's images are byte-equal to a fresh host's settled frames;
- the last image is the settled frame of the last size.

Before the fix, the three cases showed 47, 23 and 45 old-size images; after it, 0.

## Startup (#1773)

With the trace on, FF also records when each startup step finishes. The time is measured from
`Process.StartTime`, so it includes the runtime's own start and the time before the trace file
opened. The analyser prints the steps in order, each with its time since process start and since
the step before, and names the three longest.

The steps:
1. `Main` entered, then the shell starting (`Program.cs`).
2. Avalonia ready, the main window created, the splash shown (`App.axaml.cs`).
3. The main window opened, and the native render surface created (`MainWindow`).
4. In `AvaloniaShellBootstrap.OnSurfaceReady`, the parts of the bootstrap:
   - the renderer;
   - the saved user calculators warm-loaded;
   - the render host;
   - GPU setup (the D3D11 kernels, or the Vulkan decision);
   - services;
   - the persisted libraries;
   - the view-model tree.
5. The view models bound to the window, and the first render started.
6. The first frame completed, and the splash dismissed (`App.axaml.cs`).

For a cold start (the first run after a reboot, or after a long idle), record one trace. For a
warm start, record another straight after closing FF.

One fix landed with the timeline. FF used to create a Vulkan instance and list its devices at
every start, though a Windows start with the D3D11 hook never looks at the answer. That costs
359 ms on a cold start (23 ms warm). `GpuComputeSelection.Decide` now takes the device probe as a
function and calls it only when Vulkan compute is wanted: on Linux by default, or with
`--renderer vulkan`.

### First startup reading (2026-11-14, user's machine, three saved user calculators)

The first frame landed 22.8 s after the process started.

| Step | Duration |
|---|---|
| Process start to `Main` (runtime start, assembly load) | 4.0 s |
| Avalonia ready (platform, XAML application) | 3.0 s |
| Main window and splash | 0.6 s |
| Renderer (D3D11 device and swap chain) | 1.0 s |
| **Saved user calculators warm-loaded** | **12.6 s** |
| Render host, GPU setup, services | 0.1 s |
| Persisted libraries | 0.5 s |
| View-model tree | 0.6 s |
| Window bound to the first frame | 0.4 s |

The warm-load Roslyn-compiled each saved calculator (`CalculatorGenHotLoad.LoadAllPersisted`) on
the UI thread, before the window was bound. Nothing at startup uses the result: it only primes
the Compile & Load cache. It now runs on a low-priority background thread and records
`saved calculators loaded` when it finishes. A Compile & Load during the warm-load may compile the
same equation twice. The cache is locked (#1259), so that is wasted work, never corrupt state.

A warm start on the fixed build (same machine, a few minutes later) gave:

| Step | Cold, before | Cold after a reboot, after | Warm, after |
|---|---|---|---|
| Process start to `Main` | 4.0 s | 2.8 s | 0.09 s |
| Avalonia ready | 3.0 s | 1.6 s | 0.33 s |
| Main window and splash | 0.6 s | 0.4 s | 0.34 s |
| Renderer | 1.0 s | 0.66 s | 0.04 s |
| Saved calculators warm-loaded | 12.6 s, blocking | in the background, done at 13.4 s | in the background, done at 6.7 s |
| Libraries + view models | 1.1 s | 0.97 s | 0.84 s |
| **First frame completed** | **22.8 s** | **6.97 s** | **2.06 s** |

So most of the time before `Main` and in Avalonia start-up is cold-start cost (disk, first
load and JIT), not FF's own work. The build traced is a `dotnet build` Release output, which has
no ReadyToRun code; the Windows installer also publishes with `PublishReadyToRun=false`, so a
shipped build JITs its whole startup path too (#1776). The installer now publishes with ReadyToRun composite (#1776). Measured on a warm
start: first frame 2026 ms -> 1173 ms; saved-calculator warm-load 6.4 s -> 3.0 s; output
byte-identical. The cost is +160 MB installed, about +66 MB compressed. On the warm start the largest steps left on the UI thread are the
view-model tree (0.46 s) and the persisted libraries (0.38 s).

## Third finding: every calculator allocated up front (#1772)

The trace from the #1768 fix build showed that the swap-chain resize stopped racing, but each
resize call still blocked the UI thread: p50 28.5 ms, p95 122 ms. 21 ms (p50) and 94 ms (p95) of
that came after the swap-chain resize, where `ResizeLocked` resized all ~50 alt calculators.

A probe measured the cost at 1280×744:
- the host constructor and each `Resize` allocated **634 MB**, although only one calculator
  draws the view;
- working set climbed to about 1 GB over three construct-and-resize runs.

Since #1772, each alt calculator is made the first time it is used (`LazyCalc`), at the current
size, with the current colour map and 2D GPU state. Resize, the colour-map broadcast and the GPU
switch reach only the calculators made so far.

`ApplyView` used to sync the escape-time and TearDrop calculators on every view, and that alone
made both of them at startup. It now syncs them only when they exist or are about to draw the
view.

`LazyCalculatorTests` checks four things:
- a Mandelbrot start makes no alt calculator;
- the constructor and a resize allocate 81 MB instead of 634 MB;
- a type first used after a resize and a colour change renders byte-equal to a fresh host;
- a calculator that was made, then recoloured and resized, renders byte-equal to a fresh host too.

## Live reading: batch 2D (2026-12-22, GT 710 box over RDP, Debug and Release)

The user traced the `perf/frame-pipeline-2d` build (#1769, #1759, #1758) on the i5-13420H +
GT 710 machine: wheel bursts and pans on 2D Mandelbrot, Mandelbulb and Mirror Spheres orbits, and
Math Plane drags. Release figures below; Debug matches.

Correction (2026-12-22, after the trace): the session ran over Remote Desktop. RDP delivers about
30–32 frames a second, so the ~31 ms "display period" below is RDP's pacing, not the GT 710's
display. The reasoning holds with that period; a local 60 Hz display has a 16.7 ms one.

| Interaction | Frames shown / s | Longest gap | Calc median | Present median | Handler to screen p50 / p95 |
|---|---|---|---|---|---|
| 2D wheel bursts (9) | 10–18 (5 once) | 78–307 ms (773 ms once, see below) | 18–37 ms preview, 33–99 ms final | 0.3–0.4 ms | 27–48 / 32–88 ms (282 / 722 once) |
| 2D pan, level-2 previews (2) | 28–32 | 105–177 ms | 27 ms preview | 0.3–0.4 ms | 35–36 / 59–83 ms |
| 2D pan at a ~95 ms view (2) | 10–11 | 253–287 ms | 2–4 ms preview, ~95 ms level 0 | 0.4 ms | 102–108 / 193–201 ms |
| Mandelbulb orbit (10) | 30–38 (8 in one 0.7 s orbit) | 31–134 ms (500 once) | ~5 ms preview (plus ~26 ms barrier wait) | 30–31 ms | 95–107 / 113–121 ms |
| Math Plane drag (2) | 31–32 | 146–226 ms | 0.8 ms | 30 ms | 73–75 / 91 ms |

What it says:
- **#1769 holds.** No wheel burst came near the old 1071 ms gap from cancelled frames. The one
  773 ms gap was a full-resolution final that took about 890 ms to stop after a wheel Trigger
  cancelled it (#2325). The pacer had already started the next render.
- **#2326:** at one view, DynamicResolution started ~95 ms pan frames at level 0 (no preview). The
  pacer forced two of three of them about 87 ms in, just before they finished. At another view the
  same pans started at level 2 and ran at 28–32/s with no cancels.
- **#1758 adds latency on this machine.** Here (over RDP) a Present takes a whole ~31 ms period
  whenever frames arrive back to back (a 2D frame that arrives late presents in 0.4 ms). The
  display gives about 32 frames a second at most. Releasing the pacer at `FramePresenting`
  overlaps the next calculation with that Present, as designed. But the finished frame then waits
  for the current Present before its own: Math Plane's upload takes 60 ms (30 waiting, 30
  presenting), so handler to screen is about 75 ms for no gain in rate. Mandelbulb is worse: the
  pacer counts any frame's `FramePresenting`, so two paced frames stay in flight. Its calculation
  is about 5 ms, but each job waits about 26 ms on the upload barrier (held by the upload waiting
  for the gate), and a Trigger reaches the screen about 93 ms later, three display periods. The
  test stub's fixed 14 ms Present overstated the gain: a vsync'd Present waits only until the next
  vblank, so a serial pipeline already runs at the display rate when calculation fits in a period.
  So #1758 was split off the batch: the PR for #1769 and #1759 keeps the pacer on `FrameLanded`,
  and the overlap is reworked on `perf/present-overlap-1758` (overlap only when calculation is the
  bottleneck, and count only the paced frame's own Present).
- Later finding (#2328): two paced frames in flight on Mandelbulb is not only an overlap effect.
  With the pacer on `FrameLanded` too, a follow-on stage's landing was counted as the paced
  frame's, so 3D drags ran two paced jobs deep. Fixed on `perf/present-overlap-1758`.

## #1758 rework: measured with a vsync model (2026-12-22)

The first #1758 build was tested against a stub whose Present always slept 14 ms. A vsync'd flip
swap chain does not do that: with one frame queued, a Present returns at once when the queue slot
is free (the frame is shown at the next vblank) and blocks only while a frame is still queued,
until that frame is shown. `Server.Tests/FlipQueueDisplay.cs` models this. It matches both live
traces: a late frame presents in under a millisecond, frames that come back to back block for up
to one period.

With that model, the next calculation already overlaps the queued frame's wait: frame k+1 is
calculated while frame k waits in the queue for its vblank. So:
- **Frames cheaper than a period:** the pacer released at landing (serial) shows a new frame on
  every refresh. Releasing it at the Present (overlap) shows the same frames one period later.
- **Frames dearer than a period:** the queue slot is free when each frame arrives, a Present does
  not block, and there is nothing to overlap. Both release points give the same rate and latency.

A probe (host test, 2D Mandelbrot pan, 160 moves 6 ms apart, pacer driven directly) measured the
distinct frames shown and the time from the newest move a frame includes to its vblank:

| Frame cost | Period | Serial: frames/s, latency p50 / p95 | Overlap: frames/s, latency p50 / p95 |
|---|---|---|---|
| 2.6 ms | 6.9 ms (144 Hz) | 60 / s, 17 / 20 ms | 63 / s, 22 / 26 ms |
| 2.6 ms | 16.7 ms (60 Hz) | 29 / s (*), 36 / 39 ms | 29 / s (*), 52 / 56 ms |
| 2.6 ms | 31 ms (RDP) | 17 / s (*), 65 / 68 ms | 18 / s (*), 94 / 98 ms |
| 38 ms | 16.7 ms | 39 / s, 34 / 57 ms | 39 / s, 36 / 57 ms |
| 38 ms | 31 ms | 29 / s, 63 / 68 ms | 29 / s, 65 / 97 ms |
| 80 ms | 16.7 ms | 8 / s, 102 / 111 ms | 8 / s, 93 / 99 ms |
| 80 ms | 31 ms | 7 / s, 104 / 122 ms | 7 / s, 87 / 124 ms |

(*) Undercounted: at that window size moves of under a pixel gave equal images (73 distinct for
161 views). Through MainViewModel with one-pixel moves (`S1758FlipQueuePacingTests`) the serial
pacer shows 58–60 new frames a second at 60 Hz and 31–32 at 31 ms. The 80 ms rows are noise
either way: one frame per many moves.

A Mandelbulb orbit (1280×744 Draft, 100 moves 20 ms apart) gave serial 42 / s and overlap 38 / s
at 60 Hz, and 32 / s each at 31 ms.

Result: no-go for paced input; the pacer stays on `FrameLanded`. Two things came out of it:
- **#2328:** on that Mandelbulb run with the serial pacer, 74 of 83 Triggers found a job in flight.
  The pacer counted any landing as its own frame's: a chain's follow-on stage, started while no
  move was pending, landed while the paced Trigger queued behind it, and the pacer fired again.
  `FrameLanded` now passes `FrameLandedEventArgs` (`AnswersLatestTrigger`, from the host's
  Trigger generation) and MainViewModel counts only those landings. `S2328PacerLatestTriggerTests`:
  0 of 42–48 paced Triggers keep a job in flight (39 of 43 with the filter removed).
- **`S1758FlipQueuePacingTests`** guards the serial result: a cheap pan through MainViewModel shows
  a new frame on at least 80 % of refreshes at 60 Hz and at 31 ms.

Left as an idea, not measured: starting a progressive chain's next stage when the preview is
committed rather than after its Present returns would save up to one period per stage, and only
when a stage is cheaper than a period. It needs the upload barrier as a count again (the first
#1758 build had it), for at most a period off a chain's settle time.

## One waiting frame: #2438 (2026-12-28, GT 710 over RDP)

The model above has one queued frame. The app had up to three (Windows' default) until #2438 set the
limit to one; `FF_FRAME_QUEUE=3` brings the old queue back for comparison. In a trace, "to screen"
ends when Present returns, so a frame still waiting in the queue counts as shown: **do not compare
that number between queue lengths**. The delay to the desktop is what `Probes/RenderSurface -- pace`
measures: 126 ms with three, 64 ms with one, at 32 frames a second both times.

The same 4 s Mandelbrot pan in the app:

| Window | Queue | Landed a second | Gap between frames p50 / p95 | Full frames / previews | Jobs cancelled |
|---|---|---|---|---|---|
| 1280x719 | 3 | 31.1-31.7 | 31 / 33-34 ms | 118-120 / 6 | 1-2 |
| 1280x719 | 1 | 31.0-31.2 | 31 / 32 ms | 120 / 4 | 0 |
| 3284x1180 | 3 | 22.8-24.5 | 22-23 / 89-92 ms | 0-2 / 91-96 | 33-38 |
| 3284x1180 | 1 | 29.1-29.5 | 31-41 / 50-51 ms | 28-58 / 59-89 | 3-25 |

Three runs each, in turn, on `c7066f98` (the window resized by the render host only). The motion is
steadier with one, most of all in the large view, which also shows more full frames and cancels fewer
jobs. A single run on the first version of the change had shown fewer full frames with one (5 against
32); three runs do not bear that out. The old queue was measured with `FF_FRAME_QUEUE=3`, not with the
build before the change. Not measured: the app on the RTX 5080, and the GT 710 at the machine.

## Live reading: #2328 (2026-12-22, RTX 5080 locally, GT 710 over RDP)

The user traced `perf/present-overlap-1758` (pacer on `FrameLanded`, the #2328 filter) on both
machines: 2D Mandelbrot pans and Mandelbulb orbits, Release.

| Machine | Interaction | Frames shown / s | Calc median | Present median | Handler to screen p50 / p95 | Kept in flight |
|---|---|---|---|---|---|---|
| RTX 5080 | 2D pan, cheap (2) | 94–98 (input 96 moves/s) | ~1 ms | 0.2 ms | 1 / 2–8 ms | 0 |
| RTX 5080 | 2D pan, previews (3) | 48–60 | 12 ms preview, 33–42 ms final | 0.3 ms | 21–22 / 31–33 ms | 0 |
| RTX 5080 | Mandelbulb orbit (4) | 35–43 | 20–22 ms preview | 0.3–0.9 ms | 31–35 / 43–46 ms | 0–1 |
| GT 710, RDP | 2D pan, no preview (3) | 22–31 | 29 ms final | 0.4 ms | 42–49 / 57–85 ms | 0 |
| GT 710, RDP | 2D pan, previews (1) | 28 | 18 ms preview | 0.6 ms | 41 / 50 ms | 0 |
| GT 710, RDP | Mandelbulb orbit (3) | 30–32 | 19 ms preview | 9–12 ms | 39–44 / 53–62 ms | 0–4 |

What it says:
- **#2328 holds on both machines.** Pairing each 3D Trigger with what started it: of the Triggers
  the pacer fired on a landing, 0 of 189 (GT 710) and 0 of 228 (RTX 5080) found a job in flight.
  The few kept ones (5 and 2) were idle starts at the beginning of a drag, queued behind a running
  stage, as intended. Before the fix the overlap build kept 46 of 48 on the GT 710.
- **Mandelbulb latency on the GT 710 over RDP** fell from 95–107 / 113–121 ms (the first #1758
  build, two jobs deep) to 39–44 / 53–62 ms, at the same 30–32 frames a second (RDP's rate).
- **The RTX 5080 never waits in Present** (0.2–0.9 ms): its display takes frames faster than these
  drags make them. Cheap 2D pans follow the mouse one Trigger per move (245 of 245 requests found
  the pacer idle). Mandelbulb is calculation-bound at 20–22 ms previews.
- The long gaps in both traces are pauses between drags: each drag's first request reaches the
  screen 10–30 ms after it arrives, or after cancelling the previous release's full-resolution
  final (~1.1 s for Mandelbulb on both machines).
- The analyzer's S2 hints suggested the overlap; they now say a long Present is the display's
  rate (#1758), and a long barrier wait points at two jobs in flight (#2328). Occupancy shares are
  no longer printed for windows under 50 ms (they read as thousands of per cent).

## Survey of the other interactions (#1764, 2026-12-22)

Host-level probes in Release with the flip-queue vsync display at 60 Hz (`FlipQueueDisplay`), edits
or moves 8 ms apart, as a slider or pointer drag sends them. Resize was measured live earlier
(#1768, above) and wheel bursts in batch 2D (#1769).

| Interaction | Result | Follow-up |
|---|---|---|
| Box zoom (right-drag) | 0 ms on the UI thread per move; the selection-box worker repaints once per vblank (29 repaints in 480 ms, gaps 16.7 ms, 1080p and 4K); release 0.2 ms | none |
| Fractal type switch (toolbar) | one Trigger, one calculation, nothing cancelled; first frame in 140-340 ms for the 2D types, 0.6 s (1080p) / 2.0 s (4K) for Mandelbulb, which is calculation cost | none |
| Brightness / contrast / gamma slider | each setter runs the whole post pipeline and the Present on the UI thread: 16.7 ms a tick (the Present waits for the vblank); 60 ticks took 1000 ms instead of 480 | #2332 |
| Colour edits, Mandelbrot | the cheap recolour runs on the UI thread: p50 22 ms, p95 120 ms, max 184 ms per edit at 1080p; 60 edits took 2.0 s | #2332 |
| Colour edits, other types | a direct, unpaced `Trigger()` per edit: Burning Ship 57 of 60 calculations cancelled and no frame shown during the edits; Mandelbulb 1 frame (3D keep-in-flight) | #2333 |
| Parameter sliders (Control Center, menus) | the same direct `RenderHost.Trigger()` (about 15 sites in `ShellViewModel` alone); not measured, read from the code | #2333 |

Not covered by a probe: region recall (a one-shot Trigger like the type switch) and any of these on
a large live window. The user's 2E live traces cover the drags; a live trace of a colour or grade
slider drag would confirm #2332 / #2333 on real displays.

## Files

- `Abstractions/Render/InteractionTrace.cs`: switch, record kinds and the ring writer.
- `Engine/Rendering/FractalRenderHost.cs`: Trigger, calc thread, upload, Present, landed and
  dropped.
- `Abstractions/Render/InteractiveTriggerPacer.cs`: pacer decisions.
- `FracturingFog.Win/NativeMouseForwarder.cs`: mouse arrival on the Windows swap-chain HWND
  (`GetMessageTime`) and handler time.
- `UI.Avalonia/Input/AvaloniaInputAdapter.cs`: pointer, wheel and key arrival and handler time
  (non-Windows surfaces, and keys).
- `UI.Avalonia/ViewModels/MainViewModel.cs`: render hints, and it starts the lag probe.
- `UI.Avalonia/Services/UiLagProbe.cs`: UI-thread lag probe.
- `Tools/InteractionTrace/analyze_interaction_trace.py`: analyser; see the
  [README](../../Tools/InteractionTrace/README.md).
- `Server.Tests/InteractionTraceTests.cs`: allocation guard, ring round-trip and lap, and the
  host-drag invariants.
- `Server.Tests/ResizeTearTests.cs`: resize bursts against the real host (#1768).
- `Server.Tests/LazyCalculatorTests.cs`: lazy calculator allocation (#1772).
