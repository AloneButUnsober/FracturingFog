// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering/FractalRenderHost.cs
//
// Concrete IFractalRenderHost — owns the IFractalRenderer + every
// per-fractal-type calculator and orchestrates the trigger / calculate /
// upload pipeline that MainForm currently does inline.
//
// Step C of the Phase 2.3 cut plan. MainForm continues to operate on its
// own private renderer + calculator instances during the transition so
// the legacy WinForms shell keeps building green; the Avalonia shell
// constructs its own FractalRenderHost via this class.
//
// Cross-platform note: brightness/contrast post-FX is straight pixel-loop
// CPU work and stays here. Grid and watermark overlays use System.Drawing
// today and are NOT ported in this pass — the Avalonia shell will redraw
// them via Avalonia.Media when step F lands. Histogram-equalization stays
// here because it lives on MandelbrotCalculator itself.

using FracturingFog.FFMath;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Calculators;
using FracturingFog.Calculators.Generated;
using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.ViewState;

namespace FracturingFog.Rendering
{
    /// <inheritdoc/>
    /// <remarks>The Video Zoom engine (IVideoZoomController) lives in the
    /// FractalRenderHost.Video.cs partial — it needs direct access to the
    /// calculator fleet, the upload pipeline and the recolor internals.</remarks>
    public sealed partial class FractalRenderHost : IFractalRenderHost
    {
        private readonly IFractalRenderer _renderer;

        // Per-fractal-type calculators. MandelbrotCalculator is the canonical
        // primary; everything else is "alt" and selected by FractalType.
        private MandelbrotCalculator _calculator;

        // Wave 2.5 — progressive rendering ¼ → ½ → full chain. Dedicated
        // sidecar MandelbrotCalculator instances permanently sized to the
        // matching downsample of the active surface. Used only when a
        // Trigger(progressive: true) fires and only on the canonical
        // Mandelbrot path (useAlt always falls through to a single full
        // render). Resize() keeps them in step with the main calc; never
        // disposed because MandelbrotCalculator owns no native handles.
        // Memory cost at 1080p: ~5 MB (quarter) + ~20 MB (half) of pinned
        // LOH on top of the main calc's ~80 MB.
        // #1333 — one sidecar per DynamicResolution level (index = level; 2 = ½,
        // 4 = ¼ are made up front as before, the others on first use), each sized
        // DynamicResolution.PreviewDims of the surface.
        private readonly MandelbrotCalculator?[] _previewCalcs = new MandelbrotCalculator?[DynamicResolution.MaxLevel + 1];

        // #1826 — the reference orbit the last Mandelbrot calculation built (a preview stage or
        // the main frame), offered to the next one: a deep progressive frame builds its orbit
        // once instead of once per stage. The calculator takes it only where it would have
        // built that same orbit (MandelbrotCalculator.OfferReferenceOrbit). Calc thread only.
        private MandelbrotCalculator.SharedReferenceOrbit? _sharedOrbit;
        // #327 — dedicated ALT (non-Mandelbrot) relief-preview sidecars, resolved by
        // FractalType (via CreateReliefFieldCalc) and configured with SyncAltStateFromMandel.
        // Give relief-eligible alt height-field types the same low-res 3D preview during
        // interaction the Mandelbrot path gets, instead of a flat held frame → 3D snap.
        // Lazily created / resized in the progressive branch; rebuilt on type change.
        private readonly IFractalCalculator?[] _altPreviewCalcs = new IFractalCalculator?[DynamicResolution.MaxLevel + 1];   // #1333: per level
        private FractalType _altPreviewType = (FractalType)(-1);
        // #1772 — the alt calculators are made on first use, at the current surface size, instead
        // of all ~50 up front: at 1280×744 that was 634 MB allocated by the constructor and again
        // by every Resize (21-94 ms of UI-thread time per window-resize step), though only one of
        // them draws the view. Each property below makes its calculator the first time it is read
        // (LazyCalc); Resize and the ColorMap broadcast reach only the ones made so far
        // (CreatedCalcs). A calculator made later starts at the current size and colour map.
        private readonly object _lazyCalcGate = new();
        private readonly System.Collections.Generic.List<IFractalCalculator> _createdCalcs = new();
        private int _lazyCalcW, _lazyCalcH;   // the size a calculator made now gets (under _lazyCalcGate)

        private T LazyCalc<T>(ref T? slot, Func<int, int, T> make) where T : class, IFractalCalculator
        {
            var c = Volatile.Read(ref slot);
            if (c != null) return c;
            lock (_lazyCalcGate)
            {
                c = slot;
                if (c != null) return c;
                c = make(_lazyCalcW, _lazyCalcH);
                c.ColorMap = _calculator.ColorMap;
                // The 2D GPU switch and kernel the host gives the escape-time and Buddhabrot-family
                // calculators (UseGpuCompute, SyncGpuKernelsWithDevice) reach only those made.
                switch (c)
                {
                    case EscapeTimeCalculator e: e.GpuKernel = _gpuKernel; e.UseGpuCompute = _calculator.UseGpuCompute; break;
                    case BuddhaFamilyCalculator b: b.GpuKernel = _gpuKernel; b.UseGpuCompute = _calculator.UseGpuCompute; break;
                }
                _createdCalcs.Add(c);
                Volatile.Write(ref slot, c);
                return c;
            }
        }

        /// <summary>#1772 — the alt calculators made so far (a snapshot).</summary>
        private IFractalCalculator[] CreatedCalcs()
        {
            lock (_lazyCalcGate) return _createdCalcs.ToArray();
        }

        /// <summary>#1772 — alt calculators made so far (diagnostics and tests).</summary>
        public int CreatedAltCalculatorCount { get { lock (_lazyCalcGate) return _createdCalcs.Count; } }

        private EscapeTimeCalculator? _escapeCalculatorSlot;
        private EscapeTimeCalculator _escapeCalculator => LazyCalc(ref _escapeCalculatorSlot, static (w, h) => new EscapeTimeCalculator(w, h));
        private IFSCalculator? _ifsCalculatorSlot;
        private IFSCalculator _ifsCalculator => LazyCalc(ref _ifsCalculatorSlot, static (w, h) => new IFSCalculator(w, h));
        private LSystemCalculator? _lsystemCalculatorSlot;
        private LSystemCalculator _lsystemCalculator => LazyCalc(ref _lsystemCalculatorSlot, static (w, h) => new LSystemCalculator(w, h));
        private AttractorCalculator? _attractorCalculatorSlot;
        private AttractorCalculator _attractorCalculator => LazyCalc(ref _attractorCalculatorSlot, static (w, h) => new AttractorCalculator(w, h));
        private BuddhabrotCalculator? _buddhabrotCalculatorSlot;
        private BuddhabrotCalculator _buddhabrotCalculator => LazyCalc(ref _buddhabrotCalculatorSlot, static (w, h) => new BuddhabrotCalculator(w, h));
        private LogisticCalculator? _logisticCalculatorSlot;
        private LogisticCalculator _logisticCalculator => LazyCalc(ref _logisticCalculatorSlot, static (w, h) => new LogisticCalculator(w, h));
        private LyapunovCalculator? _lyapunovCalculatorSlot;
        private LyapunovCalculator _lyapunovCalculator => LazyCalc(ref _lyapunovCalculatorSlot, static (w, h) => new LyapunovCalculator(w, h));
        private SlitCascadeCalculator? _slitCascadeCalculatorSlot;   // #1569
        private SlitCascadeCalculator _slitCascadeCalculator => LazyCalc(ref _slitCascadeCalculatorSlot, static (w, h) => new SlitCascadeCalculator(w, h));
        private TalbotCarpetCalculator? _talbotCarpetCalculatorSlot; // #1570
        private TalbotCarpetCalculator _talbotCarpetCalculator => LazyCalc(ref _talbotCarpetCalculatorSlot, static (w, h) => new TalbotCarpetCalculator(w, h));
        private TranscendentalJuliaCalculator? _transcendentalCalculatorSlot;
        private TranscendentalJuliaCalculator _transcendentalCalculator => LazyCalc(ref _transcendentalCalculatorSlot, static (w, h) => new TranscendentalJuliaCalculator(w, h));
        private HalleyCalculator? _halleyCalculatorSlot;
        private HalleyCalculator _halleyCalculator => LazyCalc(ref _halleyCalculatorSlot, static (w, h) => new HalleyCalculator(w, h));
        private SecantCalculator? _secantCalculatorSlot;
        private SecantCalculator _secantCalculator => LazyCalc(ref _secantCalculatorSlot, static (w, h) => new SecantCalculator(w, h));
        private NebulabrotCalculator? _nebulabrotCalculatorSlot;
        private NebulabrotCalculator _nebulabrotCalculator => LazyCalc(ref _nebulabrotCalculatorSlot, static (w, h) => new NebulabrotCalculator(w, h));
        private AntiBuddhabrotCalculator? _antiBuddhabrotCalculatorSlot;
        private AntiBuddhabrotCalculator _antiBuddhabrotCalculator => LazyCalc(ref _antiBuddhabrotCalculatorSlot, static (w, h) => new AntiBuddhabrotCalculator(w, h));
        private AntiNebulabrotCalculator? _antiNebulabrotCalculatorSlot;
        private AntiNebulabrotCalculator _antiNebulabrotCalculator => LazyCalc(ref _antiNebulabrotCalculatorSlot, static (w, h) => new AntiNebulabrotCalculator(w, h));
        private DualBuddhabrotCalculator? _dualBuddhabrotCalculatorSlot;   // #1124
        private DualBuddhabrotCalculator _dualBuddhabrotCalculator => LazyCalc(ref _dualBuddhabrotCalculatorSlot, static (w, h) => new DualBuddhabrotCalculator(w, h));
        private NewtonCalculator? _newtonCalculatorSlot;
        private NewtonCalculator _newtonCalculator => LazyCalc(ref _newtonCalculatorSlot, static (w, h) => new NewtonCalculator(w, h));
        private UserEquationCalculator? _userEquationCalculatorSlot;
        private UserEquationCalculator _userEquationCalculator => LazyCalc(ref _userEquationCalculatorSlot, static (w, h) => new UserEquationCalculator(w, h));
        private MandelbulbCalculator? _mandelbulbCalculatorSlot;
        private MandelbulbCalculator _mandelbulbCalculator => LazyCalc(ref _mandelbulbCalculatorSlot, static (w, h) => new MandelbulbCalculator(w, h));
        private AmazingOctahedronCalculator? _amazingOctahedronCalculatorSlot;   // #2229
        private AmazingOctahedronCalculator _amazingOctahedronCalculator => LazyCalc(ref _amazingOctahedronCalculatorSlot, static (w, h) => new AmazingOctahedronCalculator(w, h));
        private MandelboxCalculator? _mandelboxCalculatorSlot;
        private MandelboxCalculator _mandelboxCalculator => LazyCalc(ref _mandelboxCalculatorSlot, static (w, h) => new MandelboxCalculator(w, h));
        private KifsCalculator? _kifsCalculatorSlot;
        private KifsCalculator _kifsCalculator => LazyCalc(ref _kifsCalculatorSlot, static (w, h) => new KifsCalculator(w, h));
        private QuatJuliaCalculator? _quatJuliaCalculatorSlot;
        private QuatJuliaCalculator _quatJuliaCalculator => LazyCalc(ref _quatJuliaCalculatorSlot, static (w, h) => new QuatJuliaCalculator(w, h));
        private QuatMandelbrotCalculator? _quatMandelbrotCalculatorSlot;
        private QuatMandelbrotCalculator _quatMandelbrotCalculator => LazyCalc(ref _quatMandelbrotCalculatorSlot, static (w, h) => new QuatMandelbrotCalculator(w, h));
        private PlasmaCalculator? _plasmaCalculatorSlot;
        private PlasmaCalculator _plasmaCalculator => LazyCalc(ref _plasmaCalculatorSlot, static (w, h) => new PlasmaCalculator(w, h));
        private AcidWarpCalculator? _acidWarpCalculatorSlot;
        private AcidWarpCalculator _acidWarpCalculator => LazyCalc(ref _acidWarpCalculatorSlot, static (w, h) => new AcidWarpCalculator(w, h));
        private ApollonianCalculator? _apollonianCalculatorSlot;
        private ApollonianCalculator _apollonianCalculator => LazyCalc(ref _apollonianCalculatorSlot, static (w, h) => new ApollonianCalculator(w, h));
        private KleinianCalculator? _kleinianCalculatorSlot;
        private KleinianCalculator _kleinianCalculator => LazyCalc(ref _kleinianCalculatorSlot, static (w, h) => new KleinianCalculator(w, h));
        private MirrorSpheresCalculator? _mirrorSpheresCalculatorSlot;
        private MirrorSpheresCalculator _mirrorSpheresCalculator => LazyCalc(ref _mirrorSpheresCalculatorSlot, static (w, h) => new MirrorSpheresCalculator(w, h));
        private BicomplexMandelbrotCalculator? _bicomplexCalculatorSlot;
        private BicomplexMandelbrotCalculator _bicomplexCalculator => LazyCalc(ref _bicomplexCalculatorSlot, static (w, h) => new BicomplexMandelbrotCalculator(w, h));
        private CoquaternionMandelbrotCalculator? _coquaternionCalculatorSlot;
        private CoquaternionMandelbrotCalculator _coquaternionCalculator => LazyCalc(ref _coquaternionCalculatorSlot, static (w, h) => new CoquaternionMandelbrotCalculator(w, h));
        private DualOrbitVolumeCalculator? _dualOrbitVolumeCalculatorSlot;
        private DualOrbitVolumeCalculator _dualOrbitVolumeCalculator => LazyCalc(ref _dualOrbitVolumeCalculatorSlot, static (w, h) => new DualOrbitVolumeCalculator(w, h));
        private DlaCalculator? _dlaCalculatorSlot;
        private DlaCalculator _dlaCalculator => LazyCalc(ref _dlaCalculatorSlot, static (w, h) => new DlaCalculator(w, h));
        private RandomTileCalculator? _randomTileCalculatorSlot;
        private RandomTileCalculator _randomTileCalculator => LazyCalc(ref _randomTileCalculatorSlot, static (w, h) => new RandomTileCalculator(w, h));
        private ChaoticBilliardCalculator? _billiardCalculatorSlot;
        private ChaoticBilliardCalculator _billiardCalculator => LazyCalc(ref _billiardCalculatorSlot, static (w, h) => new ChaoticBilliardCalculator(w, h));
        private BilliardRaysCalculator? _billiardRaysCalculatorSlot;   // #1506
        private BilliardRaysCalculator _billiardRaysCalculator => LazyCalc(ref _billiardRaysCalculatorSlot, static (w, h) => new BilliardRaysCalculator(w, h));
        private MathPlaneCalculator? _mathPlaneCalculatorSlot;         // #1548
        private MathPlaneCalculator _mathPlaneCalculator => LazyCalc(ref _mathPlaneCalculatorSlot, static (w, h) => new MathPlaneCalculator(w, h));
        private MathPlane3DCalculator? _mathPlane3DCalculatorSlot;     // #1713
        private MathPlane3DCalculator _mathPlane3DCalculator => LazyCalc(ref _mathPlane3DCalculatorSlot, static (w, h) => new MathPlane3DCalculator(w, h));
        private BlackHoleShadowCalculator? _blackHoleShadowCalculatorSlot;   // #1923
        private BlackHoleShadowCalculator _blackHoleShadowCalculator => LazyCalc(ref _blackHoleShadowCalculatorSlot, static (w, h) => new BlackHoleShadowCalculator(w, h));
        private HenonHeilesCalculator? _henonHeilesCalculatorSlot;   // #1942
        private HenonHeilesCalculator _henonHeilesCalculator => LazyCalc(ref _henonHeilesCalculatorSlot, static (w, h) => new HenonHeilesCalculator(w, h));
        private ThreeBodyCalculator? _threeBodyCalculatorSlot;   // #1943
        private ThreeBodyCalculator _threeBodyCalculator => LazyCalc(ref _threeBodyCalculatorSlot, static (w, h) => new ThreeBodyCalculator(w, h));
        private MagnetisedBlackHoleCalculator? _magBhCalculatorSlot;   // #1944
        private MagnetisedBlackHoleCalculator _magBhCalculator => LazyCalc(ref _magBhCalculatorSlot, static (w, h) => new MagnetisedBlackHoleCalculator(w, h));
        private SpinningBinaryCalculator? _spinBinCalculatorSlot;   // #1945
        private SpinningBinaryCalculator _spinBinCalculator => LazyCalc(ref _spinBinCalculatorSlot, static (w, h) => new SpinningBinaryCalculator(w, h));
        private MixmasterCalculator? _mixmasterCalculatorSlot;   // #1946
        private MixmasterCalculator _mixmasterCalculator => LazyCalc(ref _mixmasterCalculatorSlot, static (w, h) => new MixmasterCalculator(w, h));
        private BlackHoleRingCalculator? _bhRingCalculatorSlot;   // #1947
        private BlackHoleRingCalculator _bhRingCalculator => LazyCalc(ref _bhRingCalculatorSlot, static (w, h) => new BlackHoleRingCalculator(w, h));
        private UserPotentialCalculator? _userPotentialCalculatorSlot;   // #1994
        private UserPotentialCalculator _userPotentialCalculator => LazyCalc(ref _userPotentialCalculatorSlot, static (w, h) => new UserPotentialCalculator(w, h));
        private UserHamiltonianCalculator? _userHamiltonianCalculatorSlot;   // #1997
        private UserHamiltonianCalculator _userHamiltonianCalculator => LazyCalc(ref _userHamiltonianCalculatorSlot, static (w, h) => new UserHamiltonianCalculator(w, h));
        private UserSystemCalculator? _userSystemCalculatorSlot;   // #2161
        private UserSystemCalculator _userSystemCalculator => LazyCalc(ref _userSystemCalculatorSlot, static (w, h) => new UserSystemCalculator(w, h));
        private MicrolensingCalculator? _microlensingCalculatorSlot;   // #1948
        private MicrolensingCalculator _microlensingCalculator => LazyCalc(ref _microlensingCalculatorSlot, static (w, h) => new MicrolensingCalculator(w, h));
        private CosmicWebCalculator? _cosmicWebCalculatorSlot;   // #2021
        private CosmicWebCalculator _cosmicWebCalculator => LazyCalc(ref _cosmicWebCalculatorSlot, static (w, h) => new CosmicWebCalculator(w, h));
        private UserSystemVolumeCalculator? _userSystemVolumeCalculatorSlot;   // #2167
        private UserSystemVolumeCalculator _userSystemVolumeCalculator => LazyCalc(ref _userSystemVolumeCalculatorSlot, static (w, h) => new UserSystemVolumeCalculator(w, h));
        private PrecisionFieldCalculator? _precisionFieldCalculatorSlot;
        private PrecisionFieldCalculator _precisionFieldCalculator => LazyCalc(ref _precisionFieldCalculatorSlot, static (w, h) => new PrecisionFieldCalculator(w, h));
        private DualOrbitEscapeCalculator? _dualOrbitCalculatorSlot;
        private DualOrbitEscapeCalculator _dualOrbitCalculator => LazyCalc(ref _dualOrbitCalculatorSlot, static (w, h) => new DualOrbitEscapeCalculator(w, h));
        private IndrasPearlsCalculator? _indrasPearlsCalculatorSlot;
        private IndrasPearlsCalculator _indrasPearlsCalculator => LazyCalc(ref _indrasPearlsCalculatorSlot, static (w, h) => new IndrasPearlsCalculator(w, h));
        private FlameRenderer? _flameCalculatorSlot;
        private FlameRenderer _flameCalculator => LazyCalc(ref _flameCalculatorSlot, static (w, h) => new FlameRenderer(w, h));
        private SandboxCalculator? _sandboxCalculatorSlot;
        private SandboxCalculator _sandboxCalculator => LazyCalc(ref _sandboxCalculatorSlot, static (w, h) => new SandboxCalculator(w, h));
        private UserBulbCalculator? _userBulbCalculatorSlot;
        private UserBulbCalculator _userBulbCalculator => LazyCalc(ref _userBulbCalculatorSlot, static (w, h) => new UserBulbCalculator(w, h));
        private TearDropCalculator? _tearDropCalculatorSlot;
        private TearDropCalculator _tearDropCalculator => LazyCalc(ref _tearDropCalculatorSlot, static (w, h) => new TearDropCalculator(w, h));
        private FracturingFog.Calculators.Generated.MandelbrotZ2Calculator? _generatedZ2CalculatorSlot;
        private FracturingFog.Calculators.Generated.MandelbrotZ2Calculator _generatedZ2Calculator => LazyCalc(ref _generatedZ2CalculatorSlot, static (w, h) => new FracturingFog.Calculators.Generated.MandelbrotZ2Calculator(w, h));
        private FracturingFog.Calculators.Generated.MandelbrotZ3Calculator? _generatedZ3CalculatorSlot;
        private FracturingFog.Calculators.Generated.MandelbrotZ3Calculator _generatedZ3Calculator => LazyCalc(ref _generatedZ3CalculatorSlot, static (w, h) => new FracturingFog.Calculators.Generated.MandelbrotZ3Calculator(w, h));
        private FracturingFog.Calculators.Generated.MandelbrotZ4Calculator? _generatedZ4CalculatorSlot;
        private FracturingFog.Calculators.Generated.MandelbrotZ4Calculator _generatedZ4Calculator => LazyCalc(ref _generatedZ4CalculatorSlot, static (w, h) => new FracturingFog.Calculators.Generated.MandelbrotZ4Calculator(w, h));
        private FracturingFog.Calculators.Generated.MandelbrotZ5Calculator? _generatedZ5CalculatorSlot;
        private FracturingFog.Calculators.Generated.MandelbrotZ5Calculator _generatedZ5Calculator => LazyCalc(ref _generatedZ5CalculatorSlot, static (w, h) => new FracturingFog.Calculators.Generated.MandelbrotZ5Calculator(w, h));
        private FracturingFog.Calculators.Generated.TricornCalculator? _generatedTricornCalculatorSlot;
        private FracturingFog.Calculators.Generated.TricornCalculator _generatedTricornCalculator => LazyCalc(ref _generatedTricornCalculatorSlot, static (w, h) => new FracturingFog.Calculators.Generated.TricornCalculator(w, h));
        private FracturingFog.Calculators.Generated.BurningShipCalculator? _generatedBurningShipCalculatorSlot;
        private FracturingFog.Calculators.Generated.BurningShipCalculator _generatedBurningShipCalculator => LazyCalc(ref _generatedBurningShipCalculatorSlot, static (w, h) => new FracturingFog.Calculators.Generated.BurningShipCalculator(w, h));
        // Dynamically loaded calculator from the UserEquation "Compile &
        // Load" path. Null when no hot-loaded calc is active; non-null
        // takes priority over the FractalType-dispatched alt calculators.
        private IFractalCalculator? _dynamicAltCalculator;

        private CancellationTokenSource? _calcCts;
        private readonly object _calcLock = new();

        // #85 — drain latch. Signaled (idle) whenever the calc thread is NOT
        // inside a job's write region; reset (busy) for the duration of
        // RunFrameJobCalc. Resize cancels the in-flight calc's token then
        // waits on this before swapping the calculator's buffer arrays, so an
        // in-flight Calculate can never index a freshly-swapped smaller array
        // out of range. Only the single dedicated calc thread touches it.
        private readonly ManualResetEventSlim _calcIdle = new(initialState: true);

        /// <summary>#1823 — no frame queued, calculating or uploading (its Present and
        /// FrameLanded included). Test / diagnostic use: a caller that needs the pipeline
        /// drained polls it, rather than waiting a fixed time after the last frame.</summary>
        public bool IsQuiescent => _calcQueue.Count == 0 && _calcIdle.IsSet && _uploadIdle.IsSet;

        /// <summary>#1759 — the frame in the pipeline is worth letting land: a progressive preview
        /// stage or a frame whose last full render took at most <see cref="FinishInFlightMaxMs"/>
        /// (the #1754 keep-in-flight test), or a calculated frame on its way to the screen. A
        /// Trigger now would cancel it (Trigger cancels the job's token, and the upload drops a
        /// cancelled frame before its Present), so the interactive pacer waits for it instead of
        /// forcing a newer render. 2D frames can't be kept by Trigger itself (their calculators
        /// read the view per row); waiting changes no view under them.</summary>
        public bool KeepInFlightFrame
        {
            get
            {
                if (!_calcIdle.IsSet)
                {
                    int stage = _inFlightStage;
                    double last = _hudLastFrameMs;
                    if (_inFlightAaSettle) return false;   // #1760 — a refinement, never worth waiting for
                    return stage > 0 || (stage == 0 && last > 0 && last <= FinishInFlightMaxMs);
                }
                return !_uploadIdle.IsSet;
            }
        }

        /// <summary>#1759 — Triggers that cancelled a frame still being calculated (diagnostics
        /// and tests; the interaction trace's "cancelled in flight").</summary>
        public long InFlightCancels => Interlocked.Read(ref _inFlightCancels);
        private long _inFlightCancels;

        // Serialises every call into the D3D11 ImmediateContext. The
        // immediate context is NOT thread-safe; before this lock landed,
        // resize on the UI thread could overlap with UpdateTexture from a
        // calc-continuation thread and the upcoming auto-present, locking
        // the driver. Every _renderer.* call inside this class — and the
        // public Present() entry point — must take this lock.
        private readonly object _d3dGate = new();

        // CPU compositor for grid + watermark. Reused across frames. Only
        // touched from the calculator continuation, which serialises with
        // every other consumer behind _d3dGate.
        // S-X7.5 (2026-06-23) — overlay compositor is SkiaSharp cross-plat
        // (FractalOverlayCompositor.cs Phase X.A / Slice A.4 port). Stale
        // IsWindows guard from the GDI+ era dropped so Grid + Watermark +
        // Perf HUD render on Linux too.
        private readonly FractalOverlayCompositor _overlay = new FractalOverlayCompositor();

        // Cached previous frame — re-uploaded on the next trigger so the
        // user sees the stale (correct) image while the next one calculates,
        // instead of black flashes at High/Ultra quality.
        //
        // S-X9d note was wrong: progressive ¼ / ½ uploads go straight through
        // _renderer.UpdateTexture without touching _lastUploadedBuffer, so it
        // always holds the last FULL-RES finished frame (pre-pan content
        // while/after a pan). _lastUploadedBuffer keeps those semantics —
        // SnapshotFrame, SaveLastFrameToPng, RepaintWithSelectionBox all
        // depend on it being the last full-res content.
        private uint[]? _lastUploadedBuffer;
        private int _lastUploadedWidth;
        private int _lastUploadedHeight;
        // Same content as _lastUploadedBuffer for full-res frames, retained
        // here for RepaintWithSelectionBox (needs the most recent pre-overlay
        // full-res frame, not a panned-but-blurry preview).
        private uint[]? _lastFullResBuffer;
        private int _lastFullResWidth;
        private int _lastFullResHeight;
        // S-X9g (2026-06-27) — last buffer that was actually presented to the
        // screen, at WHATEVER res. Updated by both the full-res upload path
        // and the progressive ¼/½ preview upload path. The stale-frame
        // re-upload that paints "something" while the next calc runs picks
        // this so a pan-stop debounce doesn't paint pre-pan content over the
        // panned preview the user just saw (= snap-back). UpdateTexture
        // handles arbitrary dims; the fullscreen quad sampler stretches a
        // ¼-res preview to back-buffer size so the position is right even
        // if the resolution is blurry until the full-res calc lands.
        private uint[]? _lastPresentedBuffer;
        private int _lastPresentedWidth;
        private int _lastPresentedHeight;
        // #86 — newest-wins present ordering. Progressive stages (¼→½→full) and
        // TAA samples queue their uploads onto the threadpool, where _uploadGate
        // serialises them but does NOT preserve submission order. A fast frame
        // (deep zoom on the GPU finishes the final stage in a blink) can present
        // before a lagging preview upload from the same trigger, so the stale
        // preview then paints over the correct final — the deep-region "stale
        // image, but Save is correct" bug. Fix: every FrameJob gets a monotonic
        // Seq at construction (construction order == present priority); a present
        // is dropped when a newer Seq already reached the screen.
        private long _uploadSeq;
        private long _lastPresentedUploadSeq = -1;
        // Pinned scratch for the progressive ¼/½ preview snapshot above.
        // Grown lazily — typical sizes are 480x270 (¼) and 960x540 (½) at
        // 1080p, so ~0.5 MB / 2 MB respectively. Pinned (POH) so the GPU
        // upload path doesn't need a per-frame GCHandle.Alloc.
        private uint[]? _uploadPreviewPool;

        // #1272 (SM-11 residual) — world-anchored progressive previews (see
        // PreviewLattice). The anchor resets on a zoom or size change. Plain 2D
        // Mandelbrot previews only: relief / alt previews keep the plain stretch.
        private FracturingFog.FFMath.DeepComplex _previewAnchor;
        private bool _previewAnchorValid;
        private double _previewAnchorZoom;
        private int _previewAnchorW, _previewAnchorH;
        // Written on the calc thread, read by the upload callback: an immutable
        // reference, so a read never sees a torn map. Null = plain stretch.
        // #1333 — per DynamicResolution level; read / written with Volatile.
        private readonly PreviewLattice.Map?[] _previewMaps = new PreviewLattice.Map?[DynamicResolution.MaxLevel + 1];
        private uint[]? _previewResamplePool;
        // Tracks the renderer's CURRENT back-buffer size (last value passed to
        // Resize). Survives _lastUploadedBuffer being nulled by Resize, so the
        // slideshow cold-start path can build a black source buffer at the right
        // dimensions before any frame has been uploaded.
        private int _currentTargetWidth;
        private int _currentTargetHeight;
        // #2223 — the live view turn (ViewTurn). While the view is turned the calculators
        // render a square canvas of side _turnCanvas (View2DRotation.CanvasSize of the
        // window) at the window's pixel size, and the upload turns it into the window frame
        // after the post-FX pipeline and before the screen-space layers (grid, watermark,
        // selection box, HUD), as the scene export does. _currentTarget* stays the
        // calculators' size (every buffer gate keys on it); _display* is the window.
        private int _displayWidth;
        private int _displayHeight;
        private volatile int _turnCanvas;
        private double _turnLog10;   // log10 zoom change that keeps the pixel size on the canvas (<= 0)
        private double _turnDeg;     // the turn the calculators were last set up for (ApplyView)
        private uint[]? _turnDstPool;       // guarded by _uploadGate
        private uint[]? _turnPreviewPool;   // the calc thread's preview stage only
        // Pre-overlay snapshot. Mirrors _lastUploadedBuffer but is captured
        // before grid+watermark composite, so file-save paths can paint a
        // fresh watermark (via ImageExport.AddWaterMark) without double-
        // compositing onto a buffer that already has one baked in.
        private uint[]? _lastPreOverlayBuffer;

        // True when the most recent buffer to reach the screen came from an
        // external PresentBuffer (slideshow cross-fade blend, video-slideshow
        // leg) rather than a real render through UploadProcessedBuffer. Those
        // presents update _lastUploadedBuffer but leave _lastPreOverlayBuffer
        // pointing at the previous real render — so the live ASCII source must
        // read _lastUploadedBuffer directly to mirror the blend, or Terminal
        // Mode would sample the stale committed frame and show no cross-fade.
        private volatile bool _lastUploadExternal;

        // Right-drag rubber-band rectangle (pixel space). Set by the shell via
        // SetSelectionBox while the user box-zooms; cleared on release. Drawn
        // on top of grid + watermark by FractalOverlayCompositor.
        private (int X, int Y, int W, int H)? _selectionBox;

        // #1438 — a box marking something found in the shown view (Detect period), with the view it
        // belongs to: drawn like the drag rectangle while the view is that one. Under _selBoxLock.
        // Unlike a drag it holds nothing back (TAA keeps refining under it).
        private (int X, int Y, int W, int H)? _markerBox;
        private MarkerView _markerView;
        private readonly record struct MarkerView(DeepComplex Centre, ExactCentre? Exact, double ZoomLog10, double Turn, FractalType Type, int W, int H);

        // #1269 (SM-4) — the outline repaint runs on its own thread, not on the
        // UI thread. The repaint presents, which needs _uploadGate and _d3dGate;
        // at deep zoom a GPU perturbation frame holds _d3dGate for its whole
        // dispatch (up to the 3 s budget), so a synchronous repaint stalled every
        // mouse move. SetSelectionBox now records the box and wakes this worker,
        // which paints only the latest box (coalescing a burst of moves).
        //
        // _selBoxLock guards _selectionBox, the request bookkeeping and the held
        // TAA job. _overlayUploads counts uploads that composited the overlay; it
        // is bumped together with the box snapshot (under _selBoxLock), so the
        // worker can tell that an upload after its request already drew the
        // current box and must not be painted over with the older frame.
        private readonly object _selBoxLock = new();
        private readonly AutoResetEvent _selBoxSignal = new(false);
        private Thread? _selBoxThread;
        private bool _selBoxRepaintPending;
        private long _selBoxRequestUploads;
        private long _overlayUploads;
        // #1269 — a TAA continuation held while a box is being drawn (each one
        // is a full deep frame competing with the outline); resumed on release.
        private bool _taaHeld;
        private FrameJob _taaHeldJob;

        // Histogram CDF cache for the adaptive slider / sweep. Building the
        // CDF is a serial pass over the full SmoothBuffer + an allocation of
        // int[bins]/double[bins]; doing it on every slider tick is what made
        // the adaptive sweep stutter at deep zoom, where calc is still
        // hogging cores. The CDF only depends on the escape-time buffers, so
        // we build it once after each Calculate completes and reuse it for
        // every slider tick that follows. Invalidated by Trigger / Resize.
        private double[]? _cachedAdaptiveCdf;
        private int _cachedAdaptiveBins;
        private int _cachedAdaptiveSourceMaxIter;
        private bool _adaptiveCdfValid;
        private readonly object _adaptiveCdfLock = new();

        // Pooled BGRA scratch buffers for UploadProcessedBuffer. Re-allocated
        // only when the frame size changes. Without this, every adaptive-
        // slider / sweep tick burned two `new uint[w*h]` calls (~16 MB at
        // 1080p) plus a full Array.Copy for the pre-overlay snapshot —
        // 320 MB/s of GC pressure at 20 ticks/sec, which was the visible
        // sweep stutter at larger window sizes.
        //
        // _uploadGate serialises every writer of these pools (calc-completion
        // continuation, RepaintWithAdaptive, RepaintWithPostFx) so they can't
        // produce torn frames on the shared buffers, and so that the stale-
        // frame re-upload in Trigger sees a coherent _lastUploadedBuffer.
        private uint[]? _uploadDstPool;
        private uint[]? _uploadPrePool;
        private readonly object _uploadGate = new();

        // Set true by the video record path while an MP4 / PNG sequence is
        // being captured. During recording the pre-overlay snapshot
        // (consumed only by interactive SaveLastFrameToPng) is suppressed —
        // an 8 MB Array.Copy at 1080p per uploaded frame, ~33 MB at 4K.
        // SaveLastFrameToPng is a user-action path and does not race the
        // record loop.
        private volatile bool _recordingActive;

        private bool _disposed;

        // T2.4: dedicated calc thread + latest-only queue. Replaces the
        // per-Trigger Task.Run + ContinueWith pair (4+ allocations per frame)
        // with a single long-lived background Thread that owns the
        // stale-upload + Calculate pass. Bounded capacity 1 with a drain on
        // each enqueue gives "latest only" semantics: bursts of Triggers
        // collapse to the most recent job before the calc thread ever sees
        // them. The calc-completion (CDF build + UploadProcessedBuffer +
        // FrameCompleted) is dispatched onto the threadpool so the calc
        // thread turns around immediately for the next job.
        private readonly BlockingCollection<FrameJob> _calcQueue =
            new BlockingCollection<FrameJob>(boundedCapacity: 1);
        private Thread? _calcThread;

        // Phase 18b — host animation clock.
        // Wakes at ~30 FPS to advance LightingFxData.SceneTime and Trigger
        // when any of (LightOrbitSpeed, CausticsAnimSpeed, VolumeNoiseSpeed)
        // is non-zero. All three at defaults (== 0) → tick skips Trigger so
        // renders stay bit-identical.
        private System.Threading.Timer? _animTimer;
        private long _animStartTicks;

        // #96 follow-up — color-theme "settle" debounce. Live editor edits take
        // the cheap Mandelbrot recolor path in ApplyColorMap (fast, but skips
        // MSAA / TAA / SSAO / histogram-eq, so band edges show un-anti-aliased
        // speckle). Each cheap recolor (re)arms this timer; when edits stop for
        // ColorSettleDelayMs the callback fires a full Trigger() so the final
        // frame carries the same quality passes a pan/zoom would — without the
        // user having to navigate to "settle" the image.
        private System.Threading.Timer? _colorSettleTimer;
        private const int ColorSettleDelayMs = 300;
        // Re-entry guard: a frame can outrun the tick period at high res, so
        // skip enqueueing another Trigger while one is still in flight.
        private int _animTickBusy;
        // Phase 18b fix — frame-in-flight gate. Set when the tick fires
        // Trigger(), cleared when AnimationFrameUploaded marks completion.
        // Without this gate, a slow 3D scene whose Calculate() exceeds 33 ms
        // gets cancelled by every subsequent tick — calc never finishes,
        // status bar stays "Calculating…" forever.
        private int _animFrameInFlight;

        // Wave 2.7 — TAA accumulator state.
        //
        // _taaAcc holds per-pixel channel sums across all samples (sample 0 =
        // original ColorBuffer + any MSAA jitter, sample N>0 = additional
        // Halton-jittered Calculate runs); #1380 moved it into Supersampling so
        // --batch / export stills accumulate the same way. _taaSampleCount is the
        // number of samples folded in; the per-frame display value is
        // sum/count rounded to byte. _taaFp* captures the view fingerprint
        // (centre / zoom / iter cap / fractal type) we accumulated against —
        // any change invalidates the accumulator. Touched only from the
        // calc thread + the upload threadpool callback (which never overlap
        // on a single FrameJob, so no lock is needed beyond visibility).
        private TemporalAccumulator? _taaAcc;
        private int _taaSampleCount;
        // #1270 — the full multi-limb centre: past ~1e10 a pan only moves the
        // tail limbs, so a double-only fingerprint would keep stale samples.
        private CentreLimbs _taaFpCentre;
        private double _taaFpZoom;
        private int _taaFpIter;
        private int _taaFpW, _taaFpH;
        private FractalType _taaFpType;
        private bool _taaValid;
        // #1381 — the adaptive-contrast CDF the TAA seed was equalised with; every
        // continuation sample is equalised with it before it is added (null = off).
        private SampleEqualizer? _taaEqualizer;

        private readonly struct FrameJob
        {
            public readonly CancellationToken Token;
            public readonly MandelbrotCalculator Calc;
            public readonly IFractalCalculator? AltCalc;
            public readonly Stopwatch Sw;
            public readonly uint[]? StaleBuf;
            public readonly int StaleW;
            public readonly int StaleH;
            public readonly int CalcW;
            public readonly int CalcH;
            // Wave 2.7 — TAA continuation marker. 0 = normal first frame
            // (stale upload + Calculate + optional MSAA). >0 = jittered TAA
            // sample N (skip stale-upload + MSAA; blend into the TAA
            // accumulator and present the running average).
            public readonly int TaaSampleIndex;
            // Wave 2.5 — progressive stage. 0 = final full-resolution stage
            // (existing path). #1333 — otherwise a DynamicResolution level:
            // 2 = half, 4 = quarter, 6 = eighth, odd levels between. When
            // non-final the calc runs on a sidecar preview calc; the upload
            // tail schedules the next stage (DynamicResolution.NextLevel:
            // 4 → 2 → 0).
            public readonly int ProgressiveStage;
            // #86 — monotonic present-priority id. Assigned at construction, so
            // a job built later (a newer trigger, or a later progressive/TAA
            // stage of the same trigger) always outranks an earlier one.
            public readonly long Seq;
            // #1424 — the Trigger this job serves (its first job and every follow-on: preview
            // stages, TAA samples, the temporal settle). Events for an older generation than
            // the latest Trigger are stale: that Trigger owns the status bar.
            public readonly long TriggerGen;
            // #1337 — the temporal-lighting settle frame: a 3D frame rendered in full
            // (no AO / shadow reuse) after an approximate interactive one.
            public readonly bool Settle;
            // #1760 — an interactive frame of a calculator that defers its quality AA while the
            // view moves (IDeferAaWhileInteractive): rendered at one sample, then followed by
            // an AA settle of the same view (AaSettle) unless a newer Trigger supersedes it.
            public readonly bool DeferAa;
            public readonly bool AaSettle;
            // #523 — a step of Warp: recolour the finished frame, calculate nothing.
            public readonly bool WarpStep;

            public FrameJob(CancellationToken token, MandelbrotCalculator calc,
                IFractalCalculator? altCalc, Stopwatch sw,
                uint[]? staleBuf, int staleW, int staleH, int calcW, int calcH,
                long seq, long triggerGen,
                int taaSampleIndex = 0, int progressiveStage = 0, bool settle = false,
                bool deferAa = false, bool aaSettle = false, bool warpStep = false)
            {
                WarpStep = warpStep;
                Settle = settle;
                DeferAa = deferAa;
                AaSettle = aaSettle;
                TriggerGen = triggerGen;
                Token = token; Calc = calc; AltCalc = altCalc; Sw = sw;
                StaleBuf = staleBuf; StaleW = staleW; StaleH = staleH;
                CalcW = calcW; CalcH = calcH;
                Seq = seq;
                TaaSampleIndex = taaSampleIndex;
                ProgressiveStage = progressiveStage;
            }
        }

        private readonly struct UploadCtx
        {
            public readonly FractalRenderHost Host;
            public readonly FrameJob Job;
            public readonly long Ms;
            // #1333 — Stopwatch ticks when this stage's calculation started (0 =
            // not measured), so the upload tail can time the whole stage.
            public readonly long StartTicks;
            // #1381 — the adaptive contrast the calc thread already applied to this
            // frame's colour (null: the upload tail equalises, as before).
            public readonly SampleEqualizer? Equalizer;
            public UploadCtx(FractalRenderHost host, FrameJob job, long ms, long startTicks = 0,
                SampleEqualizer? equalizer = null)
            { Host = host; Job = job; Ms = ms; StartTicks = startTicks; Equalizer = equalizer; }
        }

        private static readonly Action<UploadCtx> s_uploadCallback = static ctx =>
        {
            ctx.Host._bufferGate.EnterReadLock();   // #1768 — a Resize waits for this upload
            InteractionTrace.Mark(TraceKind.UploadStart, ctx.Job.Seq, ctx.Job.ProgressiveStage);   // #1762
            try { ctx.Host.RunFrameJobUpload(ctx.Job, ctx.Ms, ctx.StartTicks, ctx.Equalizer); }
            finally
            {
                InteractionTrace.Mark(TraceKind.UploadEnd, ctx.Job.Seq, ctx.Job.ProgressiveStage);   // #1762
                ctx.Host._bufferGate.ExitReadLock();
                ctx.Host._uploadIdle.Set();   // #1754 — the calc thread may write again
                ctx.Host.SettleWarp();   // #523
            }
        };

        // #1754 — the upload barrier. The upload tail reads the calculator's buffers on the
        // threadpool while the calc thread loops to the next job; set while no upload is in
        // flight. The calc thread waits for it before writing those buffers again. The
        // stale-hold's lock used to give that ordering by accident (it waited for the previous
        // upload's present); with that redundant present gone, and a 3D frame now kept running
        // across a Trigger, the barrier states it. It is held through the Present: releasing it
        // earlier lets the next upload refill the pooled dst buffer while this one is still being
        // copied to the texture (a torn frame, caught by DragFrameStarvationTests). Bounded so a
        // wedged upload can't stall rendering.
        private readonly ManualResetEventSlim _uploadIdle = new(true);

        // #1768 — the buffer gate. A frame job on the calc thread and its upload on the thread pool
        // read the calculators' buffers and dimensions; Resize reallocates them. Both hold the gate
        // shared, Resize holds it exclusive, so a resize waits for the frame in flight and its
        // upload, and no frame of the old size is presented after the swap chain is resized. Before
        // it, Resize waited for the calc thread only (DrainCalc): an upload still copying a buffer
        // read it at the new width (horizontal bands), and old-size frames reached the resized
        // swap chain (flashing while a window edge was dragged). Recursion is allowed because the
        // stereo path uploads on the calc thread.
        private readonly ReaderWriterLockSlim _bufferGate = new(LockRecursionPolicy.SupportsRecursion);
        private const int UploadBarrierTimeoutMs = 1000;

        private void QueueUpload(in UploadCtx ctx)
        {
            _uploadIdle.Reset();
            InteractionTrace.Mark(TraceKind.UploadQueued, ctx.Job.Seq, ctx.Job.ProgressiveStage);   // #1762
            ThreadPool.UnsafeQueueUserWorkItem(s_uploadCallback, ctx, preferLocal: false);
        }

        // #86 — newest-wins present gate. MUST be called while holding
        // _uploadGate. Returns false when a frame with a higher Seq has already
        // presented, meaning this upload is stale and must be dropped so it
        // cannot paint over the newer frame. Equal Seq passes (the same job's
        // stale-hold upload and its final upload share a Seq and should both
        // present, in execution order).
        private bool TryClaimPresent(long seq)
        {
            if (seq < _lastPresentedUploadSeq) return false;
            _lastPresentedUploadSeq = seq;
            return true;
        }

        // #86 diagnostic — opt-in via FF_GPU_PERTURB_DEBUG=1. Traces the present
        // path (trigger → stale-hold → progressive preview → final) so a single
        // A/B run on a live D3D box reveals whether the deep GPU final frame is
        // computed, queued, presented, or dropped by the newest-wins gate.
        //
        // Writes to a FILE, not Console.Error: the Windows shell (WinExe) has no
        // attached console, so stderr is swallowed there. Path is reported once
        // at startup (also to the debugger's Debug output, which IS visible).
        private static readonly bool s_dbg86 =
            Environment.GetEnvironmentVariable("FF_GPU_PERTURB_DEBUG") is "1" or "true" or "yes" or "on";
        private static readonly string s_dbg86Path =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ff_gpu_perturb_86.log");
        private static readonly object s_dbg86Gate = new();
        private static bool s_dbg86Announced;
        private static void Dbg86(string msg)
        {
            if (!s_dbg86) return;
            try
            {
                lock (s_dbg86Gate)
                {
                    if (!s_dbg86Announced)
                    {
                        s_dbg86Announced = true;
                        string banner = $"[#86] log opened {DateTime.Now:HH:mm:ss} -> {s_dbg86Path}";
                        Console.Error.WriteLine(banner);
                        System.Diagnostics.Debug.WriteLine(banner);
                        System.IO.File.AppendAllText(s_dbg86Path,
                            $"==== #86 trace {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===={Environment.NewLine}");
                    }
                    System.IO.File.AppendAllText(s_dbg86Path,
                        $"{DateTime.Now:HH:mm:ss.fff} [#86] {msg}{Environment.NewLine}");
                }
            }
            catch { /* diagnostic must never break the render path */ }
        }

        public FractalRenderHost(IFractalRenderer renderer, FractalViewState state, int width, int height, IColorMap initialColorMap)
        {
            _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
            ViewState = state ?? throw new ArgumentNullException(nameof(state));
            int w = Math.Max(1, width);
            int h = Math.Max(1, height);

            // Wave 0.6: route per-stage post-FX timings into _perfStats. Idempotent
            // — multiple FractalRenderHost instances would overwrite the publisher
            // but the host is owned by a single shell, so a second host means the
            // first one has already been disposed.
            FracturingFog.Rendering.Lighting.StagePerf.Publisher = _perfStats.RecordStage;

            _calculator = new MandelbrotCalculator(w, h);
            _lazyCalcW = w; _lazyCalcH = h;   // #1772 — alt calculators are made on first use
            // The render target starts at the construction size (Resize updates
            // it); the #1016 Full-SBS display letterbox and the full-res snapshot
            // gate compare frames against it.
            _currentTargetWidth = w;
            _currentTargetHeight = h;
            _displayWidth = w;    // #2223
            _displayHeight = h;
            // Wave 2.5 — progressive sidecars at ¼ and ½ resolution. Min
            // 64×64 to keep BLA / SA prelude math well-behaved at very small
            // window sizes. #1333 — the other DynamicResolution levels are made
            // on first use (PreviewCalc).
            foreach (int level in new[] { 2, 4 })
            {
                var (pw0, ph0) = DynamicResolution.PreviewDims(w, h, level);
                _previewCalcs[level] = new MandelbrotCalculator(pw0, ph0) { WavefrontSeedAllowed = false };   // #1386: previews are the seed
            }

            if (initialColorMap != null)
            {
                _calculator.ColorMap = initialColorMap;
            }

            _oidnAsync.Completed += OnLiveOidnDone;   // #1392
            FrameCompleted += (_, _) => CountCategories();   // #2267

            _calcThread = new Thread(CalcThreadLoop)
            {
                IsBackground = true,
                Name = "FractalCalc",
            };
            _calcThread.Start();

            // Phase 18b — start the 30 FPS animation tick. Period and dueTime
            // both 33 ms. The tick is a no-op until the user dials up one of
            // the animation speeds, so the wake cost is a handful of CPU µs
            // per frame on an idle scene.
            _animTimer = new System.Threading.Timer(
                AnimationTick, state: null, dueTime: 33, period: 33);

            // #96 follow-up — color-settle debounce timer, created disabled
            // (Infinite due). ApplyColorMap's cheap recolor path arms it; the
            // callback fires one full-quality Trigger() once edits go quiet.
            _colorSettleTimer = new System.Threading.Timer(
                ColorSettleTick, state: null,
                dueTime: System.Threading.Timeout.Infinite,
                period: System.Threading.Timeout.Infinite);

            // Phase 18b fix — clear the frame-in-flight gate when each
            // upload completes (success or cancellation, both fire this
            // event). Frees the next animation tick to enqueue another
            // frame instead of being silently skipped.
            AnimationFrameUploaded += (_, _) =>
                System.Threading.Interlocked.Exchange(ref _animFrameInFlight, 0);
        }

        public FractalViewState ViewState { get; }

        public event EventHandler<RenderFrameInfo>? FrameCompleted;

        // #1836 — the frame's log10 zoom: the view's log when the frame is at the view's
        // zoom (past double only the log holds it), else log10 of the frame's zoom.
        private double FrameZoomLog10(double frameZoom)
            => frameZoom.Equals(ViewState.Zoom) ? ViewState.ZoomLog10 : Math.Log10(frameZoom);
        public event EventHandler? FrameBufferChanged;
        public event EventHandler? AnimationFrameUploaded;
        public event EventHandler? FrameLanded;   // #1757
        public event EventHandler<string>? StatusRequested;
        public event EventHandler? ColorMapChanged;
        public event EventHandler? RenderCancelled;

        // #1424 — the latest Trigger's generation (Trigger increments it before raising
        // "Calculating…"). Jobs carry the generation they serve.
        private long _triggerGen;

        /// <summary>#1424 — the generation of the latest <see cref="Trigger"/> (tests,
        /// diagnostics).</summary>
        internal long TriggerGeneration => Interlocked.Read(ref _triggerGen);

        // #1424 — whether a job serves the latest Trigger. A superseded job's cancel or
        // completion must not touch the status bar: the newer Trigger posted
        // "Calculating…" and its own frame (or its own cancel) will settle it.
        private bool IsLatestTrigger(in FrameJob job) => job.TriggerGen == Interlocked.Read(ref _triggerGen);

        // #2328 — a landing answers the latest Trigger unless a newer one has started since its
        // job was made (a follow-on stage, or a 3D frame kept running across a Trigger).
        private FrameLandedEventArgs LandedArgs(in FrameJob job)
            => IsLatestTrigger(in job) ? FrameLandedEventArgs.Latest : FrameLandedEventArgs.Older;

        /// <summary>#1932 — the last exception a frame's calculation threw (null: none since
        /// the host started). Diagnostics and tests: the frame itself ends with
        /// <see cref="RenderCancelled"/>.</summary>
        public Exception? LastFrameError => Volatile.Read(ref _lastFrameError);
        private Exception? _lastFrameError;

        // #1932 — a frame whose calculation threw ends like a cancelled one: the animation gate
        // releases and the latest trigger's RenderCancelled clears "Calculating…". The error
        // is kept (LastFrameError) and logged.
        private void FailFrame(in FrameJob job, Exception ex)
        {
            Volatile.Write(ref _lastFrameError, ex);
            Console.Error.WriteLine($"[FractalRenderHost] frame {job.Seq} failed: {ex.GetType().Name}: {ex.Message}");
            try
            {
                AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                RaiseRenderCancelled(in job);
            }
            catch (Exception hx) { Console.Error.WriteLine($"[FractalRenderHost] a frame-failure handler threw: {hx.Message}"); }
        }

        // #1424 — raise RenderCancelled for the latest Trigger's job only (a stale cancel
        // replayed the previous frame's info as if the new frame were done).
        private void RaiseRenderCancelled(in FrameJob job)
        {
            if (IsLatestTrigger(in job)) RenderCancelled?.Invoke(this, EventArgs.Empty);
        }
        public event EventHandler<RefineProgressInfo>? RefineProgress;   // SM-3 (#1268)

        // ── Overlay state (CPU-composited into the BGRA buffer) ──────────
        //
        // On Windows the GpuSurfaceControl is a NativeControlHost wrapping a
        // real HWND; the OS composites that HWND above every Avalonia control
        // regardless of XAML Z-order, so an Avalonia.Media overlay can't
        // render on top of it. Instead the host blends the grid + watermark
        // into the BGRA pixel buffer on the CPU before the swap-chain upload.

        public bool ShowGrid { get; set; }

        // #1554 — the math overlay (axes + the orbit of one point) on 2D views.
        // The pinned point is a view setting (poster export and --math-overlay
        // carry it); the hover point is live only and wins while the pointer is
        // over the view.
        public bool MathOverlayEnabled { get; set; }
        public FracturingFog.ViewState.MathOverlaySpec? MathOverlayPin { get; set; }
        public int MathOverlaySteps { get; set; } = FracturingFog.ViewState.MathOverlay.DefaultSteps;
        private FracturingFog.ViewState.MathOverlaySpec? _mathOverlayHover;

        /// <summary>#1554 — the hovered point (null: none); repaints the last frame
        /// with it, without a recompute (the selection-box repaint worker).</summary>
        public void SetMathOverlayHover(double? re, double? im)
        {
            if (_disposed) return;
            _mathOverlayHover = re is double r && im is double i
                ? new FracturingFog.ViewState.MathOverlaySpec(r, i, MathOverlaySteps) : null;
            if (!MathOverlayEnabled) return;
            RequestOverlayRepaint();
        }

        /// <summary>#1554 — repaint the last frame's overlays without a recompute.</summary>
        public void RequestOverlayRepaint()
        {
            if (_disposed) return;
            lock (_selBoxLock)
            {
                _selBoxRequestUploads = Interlocked.Read(ref _overlayUploads);
                _selBoxRepaintPending = true;
                if (_selBoxThread == null)
                {
                    _selBoxThread = new Thread(SelectionBoxRepaintLoop) { IsBackground = true, Name = "FF selection-box repaint" };
                    _selBoxThread.Start();
                }
            }
            _selBoxSignal.Set();
        }

        /// <summary>#1554 — the pinned overlay an export or command reproduces (null: none).</summary>
        public FracturingFog.ViewState.MathOverlaySpec? CurrentMathOverlayPin()
            => MathOverlayEnabled && !ViewState.Is3D && MathOverlayPin is { } p ? p with { Steps = MathOverlaySteps } : null;

        /// <summary>#1554 — the overlay to draw now: hover, else the pin (steps from the setting).</summary>
        public FracturingFog.ViewState.MathOverlaySpec? CurrentMathOverlay(out bool pinned)
        {
            pinned = _mathOverlayHover == null;
            if (!MathOverlayEnabled || ViewState.Is3D) return null;
            return _mathOverlayHover ?? (MathOverlayPin is { } p ? p with { Steps = MathOverlaySteps } : null);
        }

        // ── #1734 — the math overlay on 3D views (axes, bailout sphere, orbit; B4 of #1730) ──
        // The same toggle as 2D (MathOverlayEnabled) and steps; the point is in the fractal's object
        // space. The frame it is drawn on is captured with its camera and depth at upload, so a
        // hover repaint (no recompute) draws on the same frame.

        /// <summary>#1734 — the pinned 3D point (object space).</summary>
        public FracturingFog.ViewState.MathOverlay3DSpec? MathOverlay3DPin { get; set; }
        private FracturingFog.ViewState.MathOverlay3DSpec? _mathOverlay3DHover;

        private sealed record Overlay3DFrame(FracturingFog.Rendering.Raymarch3DCamera Camera, float[]? Depth, int Width, int Height);
        private volatile Overlay3DFrame? _overlay3DFrame;

        /// <summary>#1734 — the surface point under client pixel (x, y) of the last 3D frame
        /// (object space), or null (sky, no depth, or not a 3D raymarcher frame).</summary>
        public (double X, double Y, double Z)? PickSurface3D(double clientX, double clientY, int clientWidth, int clientHeight)
        {
            if (_overlay3DFrame is not { } f || clientWidth <= 0 || clientHeight <= 0) return null;
            return FracturingFog.Rendering.MathOverlay3DRenderer.Pick(f.Camera, f.Depth,
                clientX * f.Width / clientWidth, clientY * f.Height / clientHeight);
        }

        /// <summary>#1734 — the hovered 3D point (null: none); repaints without a recompute.</summary>
        public void SetMathOverlayHover3D((double X, double Y, double Z)? p)
        {
            if (_disposed) return;
            _mathOverlay3DHover = p is { } q ? new FracturingFog.ViewState.MathOverlay3DSpec(q.X, q.Y, q.Z, MathOverlaySteps) : null;
            if (MathOverlayEnabled) RequestOverlayRepaint();
        }

        /// <summary>#1734 — the 3D overlay to draw now: hover, else the pin.</summary>
        public FracturingFog.ViewState.MathOverlay3DSpec? CurrentMathOverlay3D(out bool pinned)
        {
            pinned = _mathOverlay3DHover == null;
            if (!MathOverlayEnabled || !ViewState.Is3D) return null;
            return _mathOverlay3DHover ?? (MathOverlay3DPin is { } p ? p with { Steps = MathOverlaySteps } : null);
        }

        private volatile bool _draftPlayback;

        /// <inheritdoc/>
        public bool DraftPlayback
        {
            get => _draftPlayback;
            set => _draftPlayback = value;   // #2078
        }

        /// <inheritdoc/>
        public Func<double, double, double, double>? CurrentDistanceEstimator(FractalType type)
            => SelectAltCalculator(type) is FracturingFog.Render.IDistanceProbeSource src ? src.LastDistanceEstimator : null;   // #2077

        /// <inheritdoc/>
        public FracturingFog.Render.MarchStats? LastMarch
            => SelectAltCalculator(ViewState.FractalType) is FracturingFog.Render.IMarchStatsSource src ? src.LastMarch : null;   // #2515

        /// <summary>#1734 — the pinned 3D overlay an export or command would reproduce (null: none).</summary>
        public FracturingFog.ViewState.MathOverlay3DSpec? CurrentMathOverlay3DPin()
            => MathOverlayEnabled && ViewState.Is3D && MathOverlay3DPin is { } p ? p with { Steps = MathOverlaySteps } : null;

        // #1734 — the frame src is: the active 3D raymarcher's fresh buffer, with its camera and depth.
        private void CaptureOverlay3DFrame(uint[] src, int w, int h)
        {
            if (!MathOverlayEnabled || ViewState?.Is3D != true) { _overlay3DFrame = null; return; }
            if (SelectAltCalculator(ViewState.FractalType) is not { } alt || !ReferenceEquals(alt.ColorBuffer, src)
                || alt is not FracturingFog.Rendering.IRaymarch3DCameraSource { LastCamera: { } cam }
                || cam.Width != w || cam.Height != h) return;   // keep the last one (a snapshot re-upload)
            float[]? depth = alt is IDepthAovSource { DepthBuffer: { } d } && d.Length >= w * h ? (float[])d.Clone() : null;
            _overlay3DFrame = new Overlay3DFrame(cam, depth, w, h);
        }

        /// <inheritdoc/>
        public FracturingFog.ViewState.GridLabelSettings GridLabels { get; set; } = FracturingFog.ViewState.GridLabelSettings.Default;

        /// <inheritdoc/>
        public FracturingFog.Abstractions.Explore.ExploreHeatmap? ExploreHeatmap { get; set; }
        public bool ShowWatermark { get; set; }

        /// <summary>#511 (C) — when true, composite an export-aspect frame guide
        /// (letterbox of <see cref="ExportAspectRatio"/>, dimmed exterior + outline)
        /// into the live buffer so the user can compose within the shape the
        /// poster / wallpaper export will use. The export re-frames at its own
        /// aspect, so this is a composition guide, not a pixel-exact crop.</summary>
        public bool ShowExportAspectGuide { get; set; }

        /// <summary>#511 (C) — export frame aspect (width / height) drawn by
        /// <see cref="ShowExportAspectGuide"/>. 0 = nothing to draw.</summary>
        public double ExportAspectRatio { get; set; }

        /// <summary>#511 (A) — size of the last presented frame (what Save Image
        /// writes); the poster preview renders at this aspect.</summary>
        public (int Width, int Height) LastPresentedSize => (_lastPresentedWidth, _lastPresentedHeight);

        /// <summary>#2085 — the on-screen calculator size a poster is framed against:
        /// the same width / height <see cref="CreatePosterRequest"/> hands to
        /// PosterRenderer.WithFraming, so the Poster form's overlay and its
        /// --fit-frame match the export.</summary>
        public (int Width, int Height) PosterFrameSize => (_calculator.Width, _calculator.Height);
        public FracturingFog.Imaging.AsciiWatermarkStyle AsciiWatermarkStyle { get; set; }
            = FracturingFog.Imaging.AsciiWatermarkStyle.Block;
        /// <summary>When true, the post-FX upload composites a perf HUD
        /// (phase timings + HW summary) into the top-left of the frame.
        /// Cheap (~0.1 ms/frame) — safe to leave on during video record.</summary>
        public bool ShowPerfHud { get; set; }

        /// <summary>#2437: the screen's scale (1.5 at 150 %). Labels, watermark and status block drawn
        /// over the shown picture keep their size on the screen. Exports, which render again, do not use it.</summary>
        public double DisplayScale { get => _overlay.DisplayScale; set => _overlay.DisplayScale = value > 0 ? value : 1.0; }

        // Rolling perf collector. Sampled by the calc thread + upload path.
        private readonly PerfStats _perfStats = new();

        // #318 — last frame time (ms) for the byte-buffer HUD telemetry panel.
        // Independent of ShowPerfHud (which gates the Skia perf overlay) so the
        // baked FPS readout works whenever the telemetry panel is enabled.
        private double _hudLastFrameMs;
        // #1754 — keep-in-flight: the last Trigger's type, and the frame cost under which a
        // 3D frame in flight is finished rather than cancelled.
        private FractalType? _lastTriggerType;
        private const double FinishInFlightMaxMs = 50;
        // #1754 — the progressive stage of the job on the calc thread (-1 = idle). A preview stage
        // is sized by DynamicResolution to fit the interactive frame budget, so it is always finished.
        private volatile int _inFlightStage = -1;
        // #1760 — the job on the calc thread is an AA settle (see FrameJob.AaSettle).
        private volatile bool _inFlightAaSettle;

        /// <summary>Clear the perf HUD's rolling buffers + reset the
        /// GC-rate baseline. Used to start a clean capture window when
        /// switching regions / starting a video so the prior region's
        /// samples do not skew the averages.</summary>
        public void ResetPerfStats() => _perfStats.Reset();
        public string? RegionName { get; set; }
        public string? ThemeName { get; set; }
        public string? ProgramName { get; set; } = "Fracturing Fog";
        public string? ProgramVersion { get; set; }
        public FracturingFog.Models.WatermarkDef? ActiveWatermark { get; set; }

        /// <summary>The renderer this host drives. Exposed so the shell can
        /// call Render() in its idle loop.</summary>
        public IFractalRenderer Renderer => _renderer;

        /// <summary>The primary MandelbrotCalculator — exposed so the shell
        /// can plumb HP-diagnostic toggles (Ctrl+Shift+S / +A) and any other
        /// engine-specific knobs that have not yet been lifted into the
        /// view-state contract.</summary>
        public MandelbrotCalculator Mandelbrot => _calculator;
        /// <summary>#1373 — the alt calculator rendering the current type (null on the
        /// canonical Mandelbrot path).</summary>
        public IFractalCalculator? ActiveAltCalculator => SelectAltCalculator(ViewState.FractalType);

        public bool MandelbrotDisableAcceleration
        {
            get => _calculator.DisableAcceleration;
            set => _calculator.DisableAcceleration = value;
        }

        public bool MandelbrotDisableSeriesApproximation
        {
            get => _calculator.DisableSeriesApproximation;
            set => _calculator.DisableSeriesApproximation = value;
        }

        public bool MandelbrotDisableDdBla
        {
            get => _calculator.DisableDdBla;
            set => _calculator.DisableDdBla = value;
        }

        // SM-2 — deep-zoom rebasing A/B toggle. AllowPtRebasing is a static
        // switch on the calculator (it gates the glitch-fallback path for all
        // instances), so this passthrough drives the process-wide flag; that is
        // fine for a debug A/B control.
        public bool MandelbrotAllowPtRebasing
        {
            get => MandelbrotCalculator.AllowPtRebasing;
            set => MandelbrotCalculator.AllowPtRebasing = value;
        }

        /// <summary>SM-11b — reuse the reference orbit across progressive pan/zoom
        /// PREVIEW frames instead of recomputing it each move. Default OFF:
        /// `--panjitter` showed the FRESH per-frame render is already
        /// reference-consistent during a drag (inter-frame Δiter ≈ 0-6/px even at
        /// 40px steps), so recycling changes neither the pixels nor perceptibly
        /// the speed — the deep-zoom "jumping" is NOT reference recompute. Kept as
        /// clean plumbing (instance flag on the preview calc) for future recycle
        /// work; flip on only with a measured reason. See Docs/Deep-Zoom-Perturbation.md §6.</summary>
        public bool RecyclePreviewOrbit { get; set; } = false;

        /// <summary>#1333 — picks the first interactive stage's resolution from the
        /// measured frame cost (see <see cref="Rendering.DynamicResolution"/>).</summary>
        public DynamicResolution DynamicResolution { get; } = new();

        /// <summary>#1333 — <see cref="DynamicResolution"/> on (default) / off (the
        /// fixed ¼ → ½ → full ladder).</summary>
        public bool DynamicPreviewResolution
        {
            get => DynamicResolution.Enabled;
            set => DynamicResolution.Enabled = value;
        }

        /// <summary>#1337 — see <see cref="IFractalRenderHost.TemporalLighting3D"/>.</summary>
        public bool TemporalLighting3D { get; set; }

        /// <summary>#2197 — see <see cref="IFractalRenderHost.LivePhysicsPrecision"/>.</summary>
        public LivePrecision LivePhysicsPrecision { get; set; }

        /// <summary>#2197 — mark the next alt frame live (an interactive / playback job) or final, and
        /// pass the live precision and GPU compute switch. Every alt render goes through
        /// SyncAltStateFromMandel, which marks it final; the live job paths then mark it live.</summary>
        private void MarkLiveFrame(IFractalCalculator alt, bool live)
        {
            if (alt is not FracturingFog.Rendering.ILiveFrameCalculator lf) return;
            lf.LiveFrame = live;
            lf.LivePrecision = LivePhysicsPrecision;
            lf.GpuComputeAllowed = UseGpuCompute;
        }

        // #1337 — the live 3D view's AO / shadow history (the ALT 3D calculators), and
        // one per relief preview level (each level renders at its own size). Owned by
        // the calc thread. _temporalSettleSeq = the frame that reused, so owes a settle.
        private readonly FracturingFog.Rendering.Lighting.TemporalLighting _temporal3D = new();
        private readonly System.Collections.Generic.Dictionary<int, FracturingFog.Rendering.Lighting.TemporalLighting> _temporalRelief = new();
        private long _temporalSettleSeq = -1;

        /// <summary>#1336 — see <see cref="IFractalRenderHost.DistanceFieldCache3D"/>.</summary>
        public bool DistanceFieldCache3D { get; set; }

        // #1336 — the live 3D view's baked distance fields (bakes run in the background
        // and survive camera moves; a DE change re-bakes). Owned by the calc thread.
        private readonly FracturingFog.Rendering.Lighting.DistanceFieldCache _distanceField3D = new();

        /// <summary>#1336 — the live view's distance-field cache (diagnostics, tests).</summary>
        public FracturingFog.Rendering.Lighting.DistanceFieldCache DistanceField3DCache => _distanceField3D;

        /// <summary>#1336 — the distance-field cache installed for this 3D render (null =
        /// march the true DE). A settle job marches the true DE.</summary>
        private FracturingFog.Rendering.Lighting.DistanceFieldCache? DistanceField3DFor(in FrameJob job)
        {
            if (!DistanceFieldCache3D || !ViewState.Is3D) { _distanceField3D.Clear(); return null; }
            _distanceField3D.BeginRender();
            return job.Settle ? null : _distanceField3D;
        }

        /// <summary>#1337 — the 3D frame's temporal-lighting cache, armed for this
        /// render (null = shade in full). A settle job reuses nothing.</summary>
        private FracturingFog.Rendering.Lighting.TemporalLighting? Temporal3DFor(in FrameJob job)
        {
            if (!TemporalLighting3D || !ViewState.Is3D) { _temporal3D.Clear(); return null; }
            _temporal3D.BeginRender();
            _temporal3D.Settle = job.Settle;
            return _temporal3D;
        }

        /// <summary>#1337 — after an approximate 3D frame reaches the screen, queue one
        /// full frame of the same view (superseded by any new Trigger, like a TAA
        /// continuation).</summary>
        private void TryScheduleTemporalSettle(in FrameJob job)
        {
            if (job.AltCalc == null || job.Settle || job.Token.IsCancellationRequested) return;
            if (Interlocked.Read(ref _temporalSettleSeq) != job.Seq) return;
            var next = new FrameJob(job.Token, job.Calc, job.AltCalc, Stopwatch.StartNew(),
                staleBuf: null, staleW: 0, staleH: 0, calcW: job.CalcW, calcH: job.CalcH,
                seq: Interlocked.Increment(ref _uploadSeq), triggerGen: job.TriggerGen, settle: true);
            TryEnqueueFollowOn(in next);   // #1754 — never blocks; a newer job supersedes us
        }

        /// <summary>#1760 — after an interactive frame that skipped its quality AA reaches the
        /// screen, queue the same view with AA (superseded by any new Trigger: the pacer's next
        /// move is started from FrameLanded, before this runs, so a drag never waits for it).</summary>
        private void TryScheduleAaSettle(in FrameJob job)
        {
            if (job.Token.IsCancellationRequested) return;
            var next = new FrameJob(job.Token, job.Calc, job.AltCalc, Stopwatch.StartNew(),
                staleBuf: null, staleW: 0, staleH: 0, calcW: job.CalcW, calcH: job.CalcH,
                seq: Interlocked.Increment(ref _uploadSeq), triggerGen: job.TriggerGen, aaSettle: true);
            TryEnqueueFollowOn(in next);
        }

        /// <summary>#1754 — queue a follow-on job (the next preview stage, a TAA sample, a temporal
        /// settle) from the upload thread. Never blocks: <c>Add</c> on the bounded(1) queue waits
        /// while a newer job sits in it, and the calc thread is waiting on this upload's barrier
        /// (seen live as one-second stalls). A follow-on of a chain a newer Trigger superseded (a
        /// kept 3D frame's) is dropped: the newer job runs its own chain.</summary>
        private bool TryEnqueueFollowOn(in FrameJob next)
        {
            lock (_calcLock)
                if (_calcCts == null || next.Token != _calcCts.Token) return false;
            try { return _calcQueue.TryAdd(next); }
            catch (InvalidOperationException) { return false; /* CompleteAdding during Dispose */ }
        }

        /// <summary>#1333 — the interactive frame-time target, ms.</summary>
        public double InteractiveTargetMs
        {
            get => DynamicResolution.TargetMs;
            set => DynamicResolution.TargetMs = value;
        }

        // #1333 — the measurements belong to one fractal type and relief mode (a
        // relief preview costs far more per pixel); a change starts them over.
        private (FractalType Type, bool Relief, bool Gpu3D) _dynResKey = ((FractalType)(-1), false, false);

        private void SyncDynamicResolutionKey()
        {
            // #1373 — the GPU 3D route costs differently from the CPU one (and a 3D
            // preview frame always renders on the CPU), so a toggle relearns too.
            var key = (ViewState.FractalType, ViewState.FractalParameters.Relief2DEnabled,
                       ViewState.FractalParameters.Lighting.UseGpuRender);
            if (key == _dynResKey) return;
            _dynResKey = key;
            DynamicResolution.Reset();
        }

        // Render-context overlay lines + optional detail-limit warning, folded
        // into the perf HUD (ShowPerfHud). Kept out of the status bar so a long
        // warning can't wrap and resize the panel. Reads the live calculator
        // state; called on the render thread just before the HUD composites.
        private (System.Collections.Generic.List<string> lines, string? warning)
            BuildRenderContextOverlay()
        {
            var lines = new System.Collections.Generic.List<string>(9);
            double zoom = _calculator.Zoom;
            // Non-zero limb counts for X/Y centre. If these drop below what the
            // zoom needs (rough rule: ~1 limb per 16 zoom-decades, so ~5 limbs at
            // 1e64), the centre has been truncated somewhere and deep-zoom anchors
            // will drift — the single fastest tell for a navigation-precision bug.
            int lx = NonZeroLimbs(_calculator.CenterX, _calculator.CenterXLo, _calculator.CenterX2,
                _calculator.CenterX3, _calculator.CenterX4, _calculator.CenterX5,
                _calculator.CenterX6, _calculator.CenterX7);
            int ly = NonZeroLimbs(_calculator.CenterY, _calculator.CenterYLo, _calculator.CenterY2,
                _calculator.CenterY3, _calculator.CenterY4, _calculator.CenterY5,
                _calculator.CenterY6, _calculator.CenterY7);
            lines.Add($"type   {ViewState.FractalType}");
            lines.Add($"center {_calculator.CenterX:G10}");
            lines.Add($"       {_calculator.CenterY:G10}");
            lines.Add($"limbs  X:{lx}/8  Y:{ly}/8   px {_calculator.Width}x{_calculator.Height}");
            lines.Add($"zoom   {zoom:G4}   iter {_calculator.MaxIterations}");
            if (_calculator.Quality is { } inUse && ViewState.Quality is { } tier   // #2027
                && (inUse.AaSamples != tier.AaSamples || inUse.TaaMaxSamples != tier.TaaMaxSamples))
                lines.Add($"aa     {inUse.AaSamples}/px + {inUse.TaaMaxSamples - 1} settling ({tier.Name}: {tier.AaSamples} + {tier.TaaMaxSamples - 1})");
            lines.Add(_lastGpuRoute.HudLine);   // #1173-M — GPU, or CPU and why
            // #1787 — the deep route and where each choice came from (measured / default /
            // env / toggle), on deep frames.
            if (_calculator.IsHighPrecisionActive) lines.Add(_calculator.DescribeDeepRoute().HudLine);

            double maxUseful = _calculator.MaxUsefulZoomLog10;
            string orbit = _calculator.ReferenceOrbitEscaped
                ? $"ref-orbit escaped @ {_calculator.ReferenceOrbitLength}"
                : $"ref-orbit bounded ({_calculator.ReferenceOrbitLength})";
            lines.Add(orbit);
            lines.Add(double.IsPositiveInfinity(maxUseful)
                ? "max-detail zoom: unbounded (bounded orbit)"
                : $"max-detail zoom: ~1e{maxUseful:F0}");

            // Active diagnostic toggles (only when off/on-non-default).
            var flags = new System.Collections.Generic.List<string>(4);
            if (!MandelbrotCalculator.AllowPtRebasing) flags.Add("REBASE off");
            if (_calculator.DisableAcceleration) flags.Add("ACCEL off");
            if (_calculator.DisableSeriesApproximation) flags.Add("SA off");
            if (_calculator.DisableDdBla) flags.Add("DD-BLA off");
            if (flags.Count > 0) lines.Add("flags  " + string.Join(", ", flags));

            // Detail-limit warning when the live zoom has passed this centre's
            // δ-amplification floor (frame collapses to flat → navigation has no
            // structure to grab). Fires just as detail degrades (estimate − 1).
            string? warning = null;
            if (!double.IsPositiveInfinity(maxUseful) && zoom > 0 &&
                Math.Log10(zoom) > maxUseful - 1.0)
            {
                warning = $"detail limit ~1e{maxUseful:F0} - recenter on structure to zoom deeper";
            }
            return (lines, warning);
        }

        // #1173-M — the GPU route of the frame just presented, for the perf HUD.
        private GpuRoute _lastGpuRoute;

        // #1173-M — the route a frame took. Calculators that can run on the GPU
        // report it (IGpuRouteSource); for any other calculator the GPU switch
        // the user set (3D: Lighting.UseGpuRender, 2D: GPU compute) has no effect,
        // which is itself worth saying.
        private GpuRoute FrameGpuRoute(MandelbrotCalculator calc, IFractalCalculator? altCalc, bool useAlt)
        {
            if (!useAlt) return calc.LastGpuRoute;
            if (altCalc is IGpuRouteSource src) return src.LastGpuRoute;
            bool requested = ViewState.Is3D
                ? ViewState.FractalParameters.Lighting.UseGpuRender
                : _calculator.UseGpuCompute;
            return requested
                ? GpuRoute.Cpu("no GPU path", $"{ViewState.FractalType} has no GPU path")
                : GpuRoute.NotRequested;
        }

        private static int NonZeroLimbs(double a, double b, double c, double d,
                                        double e, double f, double g, double h)
        {
            int n = 0;
            if (a != 0) n++; if (b != 0) n++; if (c != 0) n++; if (d != 0) n++;
            if (e != 0) n++; if (f != 0) n++; if (g != 0) n++; if (h != 0) n++;
            return n;
        }

        // T3.1: GPU compute kernel constructed lazily on the first Use
        // request when a factory is installed. Null on non-D3D11 backends or
        // when the user has never enabled the feature.
        private IGpuKernel? _gpuKernel;

        /// <summary>
        /// Backend-specific kernel factory installed by the host bootstrap
        /// (cross-platform App or legacy WinExe). Engine cannot construct an
        /// IGpuKernel itself because every implementation owns
        /// renderer-specific handles (ID3D11Device for the D3D11 path, an
        /// ILGPU accelerator for the future managed path, a Silk.NET context
        /// for the GL path, etc.). The factory closure receives the active
        /// renderer + the host's D3D-serialisation gate so it can downcast,
        /// pull the native handles, and construct the right backend.
        /// Phase X.0 / Slice 0.1c — broke the direct DirectXRenderer +
        /// MandelbrotGpuKernel dependency that previously pinned this class
        /// to the WinExe.
        /// </summary>
        public Func<IFractalRenderer, object, IGpuKernel?>? GpuKernelFactory { get; set; }

        // #162 (Slice 3d) — GPU relief raymarch kernel, constructed lazily the
        // first time a frame requests the GPU relief path (opt-in
        // FractalParameters.Relief2DGpuRaymarch). Separate from _gpuKernel: the
        // escape-time IGpuKernel and the relief sphere-trace kernel are distinct
        // compute programs. _reliefKernelTried latches a null/failed construct so
        // a missing factory or a non-D3D/Vulkan backend is not retried per frame.
        private FracturingFog.Rendering.Lighting.IReliefRaymarchKernel? _reliefKernel;
        private bool _reliefKernelTried;

        /// <summary>
        /// Backend-specific relief-raymarch kernel factory installed by the host
        /// bootstrap, mirroring <see cref="GpuKernelFactory"/> for the Relief 3D
        /// sphere trace (#162). Receives the active renderer + the host's
        /// D3D-serialisation gate so the D3D installer can downcast + pull native
        /// handles; the Vulkan installer ignores both and builds a self-owned
        /// context. Null on backends without a relief kernel — the CPU raymarch
        /// runs regardless.
        /// </summary>
        public Func<IFractalRenderer, object, FracturingFog.Rendering.Lighting.IReliefRaymarchKernel?>? ReliefKernelFactory { get; set; }

        /// <summary>Lazily construct (once) and return the GPU relief kernel, or
        /// null when no factory is installed or construction fails / returns null.
        /// Called on the calc/upload path only when the opt-in flag is set.</summary>
        private FracturingFog.Rendering.Lighting.IReliefRaymarchKernel? EnsureReliefKernel()
        {
            if (_reliefKernel != null) return _reliefKernel;
            if (_reliefKernelTried) return null;
            _reliefKernelTried = true;
            if (ReliefKernelFactory == null) return null;
            try
            {
                // Share _d3dGate so a D3D relief dispatch serialises with
                // renderer.Render on the non-thread-safe immediate context, exactly
                // as the escape-time kernel does.
                _reliefKernel = ReliefKernelFactory(_renderer.DeviceOwner, _d3dGate);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"[FractalRenderHost] GPU relief kernel init failed: {ex.Message}");
                _reliefKernel = null;
            }
            return _reliefKernel;
        }

        // S6 (#408) host wiring — GPU froxel volume kernel, constructed lazily the
        // first time a frame requests a GPU relief + froxel render. Separate from the
        // relief kernel: the froxel composite is a distinct compute program (populate
        // + integrate + depth composite). Attached only alongside the relief kernel;
        // when null the froxel volumetrics fall back to the CPU post-pass.
        private FracturingFog.Rendering.Lighting.IFroxelVolumeKernel? _froxelKernel;
        private bool _froxelKernelTried;

        // S6 (#408) — persistent froxel temporal-reprojection history (previous frame's
        // per-cell scatter + extinction). Owned here so it survives across renders; the
        // froxel pass blends the current frame into it when Relief2DFroxelTemporal is on.
        // Grid-keyed, so a camera move that changes the slab re-seeds cleanly.
        private readonly FracturingFog.Rendering.Lighting.FroxelHistory _froxelHistory = new();

        /// <summary>Backend-specific froxel-volume kernel factory installed by the
        /// host bootstrap, mirroring <see cref="ReliefKernelFactory"/> for the
        /// froxel compute pass (#408). Null on backends without a froxel kernel —
        /// the CPU froxel post-pass runs regardless.</summary>
        public Func<IFractalRenderer, object, FracturingFog.Rendering.Lighting.IFroxelVolumeKernel?>? FroxelKernelFactory { get; set; }

        /// <summary>Lazily construct (once) and return the GPU froxel kernel, or null
        /// when no factory is installed or construction fails. Called only when a GPU
        /// relief + froxel render is requested.</summary>
        private FracturingFog.Rendering.Lighting.IFroxelVolumeKernel? EnsureFroxelKernel()
        {
            if (_froxelKernel != null) return _froxelKernel;
            if (_froxelKernelTried) return null;
            _froxelKernelTried = true;
            if (FroxelKernelFactory == null) return null;
            try
            {
                // Share _d3dGate so the froxel dispatch serialises with the relief
                // dispatch + renderer.Render on the immediate context.
                _froxelKernel = FroxelKernelFactory(_renderer.DeviceOwner, _d3dGate);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"[FractalRenderHost] GPU froxel kernel init failed: {ex.Message}");
                _froxelKernel = null;
            }
            return _froxelKernel;
        }

        /// <summary>
        /// Backend-specific video-encoder factory installed by the host
        /// bootstrap. Receives the temp file path + source width/height,
        /// returns a streaming IVideoWriter. Returning null disables video
        /// recording with a status banner. Engine cannot construct an
        /// IVideoWriter itself because every implementation owns
        /// platform-specific handles (Media Foundation COM on Windows via
        /// Mp4Writer in Rendering.D3D, an ffmpeg child process on Linux/macOS
        /// via the Phase X.2 FfmpegVideoWriter).
        /// </summary>
        public Func<string, int, int, FracturingFog.Imaging.IVideoWriter?>? VideoWriterFactory { get; set; }

        /// <summary>#838 — the Buddhabrot family calculators, which sample on the GPU
        /// compute kernel when the 2D GPU switch is on.</summary>
        private System.Collections.Generic.IEnumerable<BuddhaFamilyCalculator> BuddhaCalculators()
        {
            // #1772 — only those made so far; LazyCalc gives a new one the current GPU state.
            if (Volatile.Read(ref _buddhabrotCalculatorSlot) is { } a) yield return a;
            if (Volatile.Read(ref _nebulabrotCalculatorSlot) is { } b) yield return b;
            if (Volatile.Read(ref _antiBuddhabrotCalculatorSlot) is { } c) yield return c;
            if (Volatile.Read(ref _antiNebulabrotCalculatorSlot) is { } d) yield return d;
            if (Volatile.Read(ref _dualBuddhabrotCalculatorSlot) is { } e) yield return e;
        }

        /// <summary>T3.1: toggle the SP-path GPU compute dispatch on the
        /// active MandelbrotCalculator. First true assignment lazily
        /// constructs the kernel via <see cref="GpuKernelFactory"/>;
        /// subsequent toggles just flip the calc's
        /// <see cref="MandelbrotCalculator.UseGpuCompute"/> flag. Silently
        /// stays false when no factory is installed or when the factory
        /// returns null (non-D3D11 renderer).</summary>
        public bool UseGpuCompute
        {
            get => _calculator.UseGpuCompute;
            set
            {
                if (value && _gpuKernel == null)
                {
                    if (GpuKernelFactory == null) return;
                    try
                    {
                        // Share _d3dGate so kernel.Run serialises with
                        // renderer.Render — the immediate context is not
                        // thread-safe across the calc thread + upload
                        // threadpool calls.
                        _gpuKernel = GpuKernelFactory(_renderer.DeviceOwner, _d3dGate);
                        if (_gpuKernel == null) return;
                        _calculator.GpuKernel = _gpuKernel;
                        if (Volatile.Read(ref _escapeCalculatorSlot) is { } esc) esc.GpuKernel = _gpuKernel;   // #1772
                        foreach (var b in BuddhaCalculators()) b.GpuKernel = _gpuKernel;   // #838
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine(
                            $"[FractalRenderHost] GPU compute kernel init failed: {ex.Message}");
                        _gpuKernel = null;
                        _calculator.GpuKernel = null;
                        if (Volatile.Read(ref _escapeCalculatorSlot) is { } esc) esc.GpuKernel = null;   // #1772
                        foreach (var b in BuddhaCalculators()) b.GpuKernel = null;   // #838
                        return;
                    }
                }
                _calculator.UseGpuCompute = value;
                if (Volatile.Read(ref _escapeCalculatorSlot) is { } escOn) escOn.UseGpuCompute = value;   // #1772
                foreach (var b in BuddhaCalculators()) b.UseGpuCompute = value;   // #838
            }
        }

        // #1045 — the renderer device generation the GPU kernels were built on,
        // and the last device status shown.
        private int _kernelDeviceGeneration;
        private string? _lastDeviceStatus;

        /// <summary>#1045 — a renderer that rebuilt its GPU device after a loss
        /// (driver reset) moves its <see cref="IFractalRenderer.DeviceGeneration"/>
        /// on. The kernels built on the old device (escape-time, relief, froxel)
        /// are dead: drop them, so the escape-time kernel is rebuilt now if GPU
        /// compute is on, and the relief / froxel kernels on their next use. Also
        /// posts the renderer's device status to the status bar once per change.
        /// Called before each frame's calculation.</summary>
        public void SyncGpuKernelsWithDevice()
        {
            string? status = _renderer.DeviceStatus;
            if (status != null && status != _lastDeviceStatus)
            {
                _lastDeviceStatus = status;
                StatusRequested?.Invoke(this, status);
                // #1671 — a device loss (TDR, driver reset): the next launch skips risky FF_* switches.
                FracturingFog.Cli.EnvSafeMode.RecordGpuReset(status);
            }

            int gen = _renderer.DeviceGeneration;
            if (gen == _kernelDeviceGeneration) return;
            _kernelDeviceGeneration = gen;

            bool gpuOn = UseGpuCompute;
            lock (_d3dGate)
            {
                _calculator.GpuKernel = null;
                if (Volatile.Read(ref _escapeCalculatorSlot) is { } esc) esc.GpuKernel = null;   // #1772
                foreach (var b in BuddhaCalculators()) b.GpuKernel = null;
                try { _gpuKernel?.Dispose(); } catch { /* objects of a removed device */ }
                _gpuKernel = null;
                try { _reliefKernel?.Dispose(); } catch { }
                _reliefKernel = null;
                _reliefKernelTried = false;
                try { _froxelKernel?.Dispose(); } catch { }
                _froxelKernel = null;
                _froxelKernelTried = false;
            }
            Console.Error.WriteLine($"[FractalRenderHost] renderer device rebuilt (generation {gen}); GPU kernels re-created.");
            if (gpuOn) UseGpuCompute = true;   // builds a kernel on the new device
        }

        // ── Source-compiled calculators (UserEquation / Sandbox / UserBulb) ──
        // The Avalonia shell's dedicated editors live in UI.Avalonia and can't
        // see these main-project calculators directly. These thin wrappers let
        // the bootstrap drive Compile() + read the result without exposing the
        // calculator types across the project boundary. Each returns
        // (ok, error): ok mirrors IsCompiled, error is null on success.

        /// <summary>Compile the Roslyn-backed UserEquation source.</summary>
        public (bool ok, string? error) CompileUserEquation(string source)
        {
            _userEquationCalculator.Compile(source);
            // Note: previously cleared _lastUploadedBuffer to "force a fresh
            // recompute on next Trigger" — but Trigger always recomputes; the
            // null only disabled the stale-frame re-upload. ApplyRegion calls
            // CompileX during the slideshow's PickNonBlackTheme probe, and
            // nulling here made SnapshotFrame return an empty buffer in the
            // following ThemeTransitionAsync, so the cross-fade gate failed
            // and every non-Mandelbrot theme change hard-cut.
            return (_userEquationCalculator.IsCompiled,
                string.IsNullOrEmpty(_userEquationCalculator.LastError) ? null : _userEquationCalculator.LastError);
        }

        /// <summary>Compile the restricted Sandbox-DSL source.</summary>
        public (bool ok, string? error) CompileSandbox(string source)
        {
            _sandboxCalculator.Compile(source);
            return (_sandboxCalculator.IsCompiled,
                string.IsNullOrEmpty(_sandboxCalculator.LastError) ? null : _sandboxCalculator.LastError);
        }

        /// <summary>Compile the 3D UserBulb source (per-component / quat step).</summary>
        public (bool ok, string? error) CompileUserBulb(string source)
        {
            _userBulbCalculator.Compile(source);
            return (_userBulbCalculator.IsCompiled,
                string.IsNullOrEmpty(_userBulbCalculator.LastError) ? null : _userBulbCalculator.LastError);
        }

        /// <summary>Closed-form DE pattern detected for the currently-compiled
        /// UserBulb source. Routed to the editor as a "Analytic engaged" badge.</summary>
        public global::FracturingFog.Calculators.AnalyticDEPattern UserBulbAnalyticPattern
            => _userBulbCalculator.AnalyticPattern;

        /// <summary>0-based character index of the most-recent Sandbox parse
        /// error. -1 when no error or error has no position.</summary>
        public int UserBulbLastErrorPosition => _userBulbCalculator.LastErrorPosition;

        /// <summary>Length of the offending substring at
        /// <see cref="UserBulbLastErrorPosition"/>.</summary>
        public int UserBulbLastErrorLength => _userBulbCalculator.LastErrorLength;

        /// <summary>#1102 — chain step of the last parse error (-1 = single source).</summary>
        public int UserBulbLastErrorStep => _userBulbCalculator.LastErrorStep;

        /// <summary>Distance-estimator sampler for UserBulb mesh export.</summary>
        public double SampleUserBulbDE(double x, double y, double z) => _userBulbCalculator.SampleDE(x, y, z);

        /// <summary>#112 — snapshot mesh-export sampler with export-specific
        /// iteration count + Jacobian step (see
        /// <see cref="UserBulbCalculator.MakeExportSampler"/>). Independent of
        /// later param mutation, so the off-thread export is race-free.</summary>
        public Func<double, double, double, double>? MakeUserBulbExportSampler(int iterations, double jacobianH)
            => _userBulbCalculator.MakeExportSampler(iterations, jacobianH);

        /// <summary>#275 — the bulb's surface colour for a mesh vertex
        /// (<see cref="UserBulbCalculator.MakeExportColor"/>).</summary>
        public FracturingFog.Export.SampleSurfaceColor? MakeUserBulbExportColor(Func<double, double, double, double> de)
            => _userBulbCalculator.MakeExportColor(de);

        /// <summary>UserBulb sampling-space centre (mesh export origin).</summary>
        public double UserBulbCenterX => _userBulbCalculator.CenterX;
        public double UserBulbCenterY => _userBulbCalculator.CenterY;

        /// <summary>Mutable colour map applied across all calculators. Setting
        /// this updates every alt calculator so a theme switch is a single
        /// assignment from the caller's perspective. Raises
        /// <see cref="ColorMapChanged"/> after the propagation so overlay
        /// controls can refresh their contrast colour.</summary>
        public IColorMap ColorMap
        {
            get => _calculator.ColorMap;
            set
            {
                value = CategoryThemes.With(value, ViewState?.FractalParameters);   // #2267
                _calculator.ColorMap = value;
                // #1772 — the alt calculators made so far; one made later copies _calculator's.
                foreach (var c in CreatedCalcs()) c.ColorMap = value;
                ColorMapChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Samples the active colour map at five iteration depths spread
        /// across the iteration range and Rec.709-weights the resulting RGB
        /// triplets into a single luminance byte. Cheap (five Map() calls,
        /// recomputed only on theme change via <see cref="ColorMapChanged"/>)
        /// and lets the Abstractions interface stay free of the main-project
        /// <c>IColorMap</c> reference.
        /// </remarks>
        public byte OverlayContrastLuma
        {
            get
            {
                var map = _calculator.ColorMap;
                if (map == null) return 255;
                try
                {
                    int maxIter = Math.Max(1, map.MaxIterations);
                    int[] samples =
                    {
                        map.Map(0.10f * maxIter, 0.10f, maxIter, 0.0f, 0.0f),
                        map.Map(0.30f * maxIter, 0.05f, maxIter, 0.0f, 0.0f),
                        map.Map(0.50f * maxIter, 0.02f, maxIter, 0.0f, 0.0f),
                        map.Map(0.80f * maxIter, 0.005f, maxIter, 0.0f, 0.0f),
                        map.SwatchSample,
                    };
                    double sum = 0;
                    foreach (int packed in samples)
                    {
                        byte r = (byte)((packed >> 16) & 0xFF);
                        byte g = (byte)((packed >> 8) & 0xFF);
                        byte b = (byte)(packed & 0xFF);
                        sum += 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    }
                    double avg = sum / samples.Length;
                    return (byte)Math.Clamp((int)avg, 0, 255);
                }
                catch
                {
                    return 255; // fall back to "dark image" → overlay picks white
                }
            }
        }

        /// <summary>
        /// Snapshot the current view + colour state into a
        /// <see cref="PosterRequest"/> for an offscreen high-resolution render.
        /// Used by the Avalonia shell's Poster + Wallpaper commands (the shared
        /// <see cref="PosterRenderer"/> does the actual calc + save). The full
        /// quad-precision centre is copied so a Mandelbrot deep zoom survives
        /// the re-render at poster resolution.
        ///
        /// The watermark top-line and program/version sub-line are composed
        /// here, from the same RegionName / ThemeName / ProgramName /
        /// ProgramVersion the live overlay reads. Callers used to pass those
        /// strings in, and each one spelled them out slightly differently —
        /// that is how Wallpaper ended up with a "Fracturing Fog" region
        /// fallback and a version-less sub-line that no other surface had.
        /// </summary>
        public PosterRequest CreatePosterRequest(
            int width, int height, bool rotate,
            string path, FracturingFog.Imaging.ImageFileFormat format,
            FracturingFog.Models.WatermarkDef? customWatermark = null,
            PosterAspectMode aspectMode = PosterAspectMode.Aspect)
        {
            string watermark = FracturingFog.Imaging.WatermarkResolver.ComposeDefaultTopText(
                RegionName, ThemeName);
            string subText = FracturingFog.Imaging.WatermarkResolver.BuildSubText(
                ProgramName ?? "Fracturing Fog", ProgramVersion ?? string.Empty);
            var s = ViewState;
            int effIters = _calculator.MaxIterations > 0
                ? _calculator.MaxIterations
                : s.Quality.ComputeIterationsLog10(s.ZoomLog10);   // #1836

            // #610 — the cross-aspect framing (View / Letterbox) is applied at the end
            // by PosterRenderer.WithFraming (#2085: shared with the batch's --fit),
            // against the on-screen window size. Aspect = unchanged (byte-identical).
            // #1860 — past double the log carries the zoom.
            double posterZoomLog10 = s.ZoomBeyondDouble ? s.ZoomLog10 : double.NaN;
            double posterZoom = s.ZoomBeyondDouble ? FracturingFog.ViewState.ZoomLog.FromLog10(posterZoomLog10) : s.Zoom;
            uint surroundColor = _calculator.ColorMap?.OutOfBoundsColor
                ?? _calculator.ColorMap?.InSetColor ?? 0xFF000000u;

            // #508 — snapshot the interactive relief field so the offscreen poster /
            // wallpaper raymarch uses the SAME field the screen does (the dedicated
            // hi-res _reliefFieldCalc floor field when Relief2DHiResField is on, else
            // the screen-res field). Without this the poster re-derives the
            // calculator's coarser SmoothBuffer and the relief renders "flattened".
            // Copy defensively (the calc thread owns _reliefHeight). Raymarch only —
            // the emboss path is screen-space and stays on SmoothBuffer.
            float[]? reliefField = null; int reliefFieldW = 0, reliefFieldH = 0;
            if (s.FractalParameters.Relief2DEnabled && s.FractalParameters.Relief2DRaymarch
                && _reliefValid && _reliefHeight != null
                && _reliefW > 2 && _reliefH > 2
                && _reliefHeight.Length >= _reliefW * _reliefH)
            {
                reliefFieldW = _reliefW; reliefFieldH = _reliefH;
                reliefField = new float[reliefFieldW * reliefFieldH];
                Array.Copy(_reliefHeight, reliefField, reliefField.Length);
            }

            var request = new PosterRequest
            {
                FractalType = s.FractalType,
                Width = width,
                Height = height,
                CenterX = s.CenterX, CenterXLo = s.CenterXLo, CenterX2 = s.CenterX2, CenterX3 = s.CenterX3,
                CenterY = s.CenterY, CenterYLo = s.CenterYLo, CenterY2 = s.CenterY2, CenterY3 = s.CenterY3,
                CenterX4 = s.CenterX4, CenterX5 = s.CenterX5, CenterX6 = s.CenterX6, CenterX7 = s.CenterX7,
                CenterY4 = s.CenterY4, CenterY5 = s.CenterY5, CenterY6 = s.CenterY6, CenterY7 = s.CenterY7,
                Zoom = posterZoom,
                ZoomLog10 = posterZoomLog10,   // #1860
                CenterExact = s.CenterExact,   // #1840
                MaxIterations = effIters,
                // _calculator.ColorMap is always initialised (ctor sets it, and
                // ApplyColorMap only ever assigns non-null); the ! silences the
                // nullable-oblivious IColorMap read from MandelbrotCalculator.
                ColorMap = _calculator.ColorMap!,
                Quality = EffectiveQuality,   // #2027: the live view's samples
                // #1380 — an export is a still: run the quality's temporal AA so it
                // equals the frame the live view settles to. Probes / previews that
                // reuse this request turn it off.
                TemporalAa = true,
                FractalParameters = s.FractalParameters,
                // #508 — the interactive hi-res relief field (raymarch WYSIWYG).
                ReliefField = reliefField,
                ReliefFieldW = reliefFieldW,
                ReliefFieldH = reliefFieldH,
                // Image post-FX parity — carry the live brightness/contrast/gamma
                // sliders into the offscreen render so a poster/wallpaper matches
                // what UploadProcessedBuffer shows on screen (WYSIWYG). These were
                // previously dropped, so an exported poster ignored the sliders.
                Brightness = s.Brightness,
                Contrast = s.Contrast,
                Gamma = s.Gamma,
                // #2290 — and the Adaptive slider (histogram equalisation). It was
                // never set here, so every interactive poster / wallpaper rendered
                // with Adaptive = 0 (#1673). PosterRenderer applies it on the
                // calculator, as the live path does.
                HistogramEq = s.HistogramEq,
                // S2 (#389) — view-transform parity: carry the live tonemap +
                // exposure into the offscreen render so a poster matches the screen.
                ViewTransform = s.ViewTransform,
                ViewExposureEv = s.ViewExposureEv,
                // F11 deband parity — carry the interactive toggle into the
                // offscreen render so an exported still matches what the deband
                // switch shows on screen (WYSIWYG). Default-off requests stay
                // byte-identical to the pre-F11 poster output.
                BandDither = s.BandDither,
                BandDitherStrength = s.BandDitherStrength,
                Rotate = rotate,
                ViewTurnDeg = ViewTurn.Degrees(s),   // #2223 — the poster keeps the live view's turn
                SurroundColor = surroundColor,
                Path = path,
                Format = format,
                Watermark = watermark,
                SubText = subText,
                CustomWatermark = customWatermark,
                RegionName = RegionName ?? "", ThemeName = ThemeName ?? "",   // #1546: watermark fields
                // #1554 — a pinned math overlay is part of the picture (hover is not).
                MathOverlay = MathOverlayEnabled && !ViewState.Is3D && MathOverlayPin is { } mop
                    ? mop with { Steps = MathOverlaySteps } : null,
                // #1735 — so is a pinned 3D one (drawn with the export's own camera and depth).
                MathOverlay3D = CurrentMathOverlay3DPin(),
                TrustOverlay = TrustOverlay is { On: true, InExports: true } trust ? trust : null,   // #2265 — only when asked
            };
            return FracturingFog.Imaging.PosterRenderer.WithFraming(
                request, _calculator.Width, _calculator.Height, aspectMode);
        }

        // ── #1330 — pan pixel reuse ──────────────────────────────────────────
        //
        // A deep CPU frame of the main view renders on MandelbrotCalculator's
        // anchored lattice: the calculator's centre is a fixed anchor and the view's
        // position the whole-pixel offset from it, so a pan reuses the pixels still
        // on screen and computes only the exposed strips (CalculatePanned). The
        // view centre is put back on the calculator right after the frame, so
        // everything that reads it (status, regions, exports, the preview mirrors,
        // rescue) sees the view as before; the frame shows the view snapped to the
        // nearest whole pixel from the anchor (≤ 0.5 px). The anchor resets on a
        // zoom or size change and when the view drifts past LatticeMaxOffset.
        // Draft / Standard only: MSAA and TAA re-render jittered frames anyway.

        /// <summary>#1330 — reuse pixels across pans of deep CPU frames (default on).</summary>
        public static bool PanPixelReuse { get; set; } = true;

        /// <summary>#1330 — the last main frame reused panned pixels (diagnostics / tests).</summary>
        public bool LastFrameReusedPanPixels { get; private set; }

        private FracturingFog.FFMath.DeepComplex _panAnchor;
        private bool _panAnchorValid;
        private double _panAnchorZoom;
        private int _panAnchorW, _panAnchorH, _panOffX, _panOffY;

        private bool PanReuseEligible(MandelbrotCalculator calc)
        {
            if (!PanPixelReuse || !ReferenceEquals(calc, _calculator)) return false;
            var q = calc.Quality;
            if (q == null || !q.NeedsHighPrecision(calc.Zoom) || q.AaSamples > 1 || q.TaaMaxSamples > 1) return false;
            if (calc.PerRowMaxIter != null || calc.InteriorAlpha < 255) return false;
            if (calc.ColorMap is IOrbitAwareColorMap or IInteriorAwareColorMap or IPostProcessColorMap) return false;
            // Keep a GPU deep path when one would run: the lattice is CPU-only.
            if (MandelbrotCalculator.GpuPerturbationEnabled(calc.GpuKernel) && calc.GpuKernel is { SupportsPerturbation: true }
                && calc.Zoom <= MandelbrotCalculator.MaxGpuPerturbZoom)
                return false;
            return true;
        }

        private void CalculateMainFrame(MandelbrotCalculator calc, CancellationToken token)
        {
            CalculateMainFrameCore(calc, token);
            // #1786 — a device's first deep frame starts the background route calibration
            // (once per process, only where the host enabled it; never blocks this frame).
            if (calc.IsHighPrecisionActive) DeepRouteCalibration.RequestBackground(calc.GpuKernel?.DeviceKey);
        }

        private void CalculateMainFrameCore(MandelbrotCalculator calc, CancellationToken token)
        {
            LastFrameReusedPanPixels = false;
            if (!PanReuseEligible(calc)) { _panAnchorValid = false; calc.Calculate(token); return; }

            var re = new FracturingFog.FFMath.OD(calc.CenterX, calc.CenterXLo, calc.CenterX2, calc.CenterX3,
                calc.CenterX4, calc.CenterX5, calc.CenterX6, calc.CenterX7);
            var im = new FracturingFog.FFMath.OD(calc.CenterY, calc.CenterYLo, calc.CenterY2, calc.CenterY3,
                calc.CenterY4, calc.CenterY5, calc.CenterY6, calc.CenterY7);
            int w = calc.Width, h = calc.Height;
            double scale = (3.5 / Math.Max(w, h)) / calc.Zoom;
            int maxOff = Math.Max(w, h);
            bool prev = _panAnchorValid && _panAnchorZoom == calc.Zoom && _panAnchorW == w && _panAnchorH == h;
            double dxPix = prev ? (re - _panAnchor.Re).X0 / scale : 0, dyPix = prev ? (im - _panAnchor.Im).X0 / scale : 0;
            if (!prev || !(Math.Abs(dxPix) <= maxOff && Math.Abs(dyPix) <= maxOff))
            {
                _panAnchor = new FracturingFog.FFMath.DeepComplex(re, im);
                _panAnchorZoom = calc.Zoom; _panAnchorW = w; _panAnchorH = h;
                _panOffX = _panOffY = 0;
                dxPix = dyPix = 0;
                prev = false;
            }
            int ox = (int)Math.Round(dxPix), oy = (int)Math.Round(dyPix);

            // The view centre, put back after the frame. #1656 — the anchor goes in and
            // the view comes back only while the centre is still this frame's (under
            // ViewSync, as CentreJitter): a restore after Trigger's ApplyView wrote the
            // previous view over the new one.
            var orig = new CentreLimbs(re.X0, re.X1, re.X2, re.X3, re.X4, re.X5, re.X6, re.X7,
                                       im.X0, im.X1, im.X2, im.X3, im.X4, im.X5, im.X6, im.X7);
            var a = _panAnchor;
            CentreLimbs anchored;
            lock (calc.ViewSync)
            {
                if (token.IsCancellationRequested || CentreLimbs.Capture(calc) != orig) return;   // the view moved on
                calc.CenterX = a.Re.X0; calc.CenterXLo = a.Re.X1; calc.CenterX2 = a.Re.X2; calc.CenterX3 = a.Re.X3;
                calc.CenterX4 = a.Re.X4; calc.CenterX5 = a.Re.X5; calc.CenterX6 = a.Re.X6; calc.CenterX7 = a.Re.X7;
                calc.CenterY = a.Im.X0; calc.CenterYLo = a.Im.X1; calc.CenterY2 = a.Im.X2; calc.CenterY3 = a.Im.X3;
                calc.CenterY4 = a.Im.X4; calc.CenterY5 = a.Im.X5; calc.CenterY6 = a.Im.X6; calc.CenterY7 = a.Im.X7;
                anchored = CentreLimbs.Capture(calc);
            }
            calc.ImageWidth = w; calc.ImageHeight = h;
            calc.LatticeAligned = true;
            calc.LatticeMaxOffset = maxOff;
            _panAnchorValid = false;   // until this frame completes
            try
            {
                if (prev)
                {
                    calc.SubRectOffsetX = _panOffX; calc.SubRectOffsetY = _panOffY;
                    LastFrameReusedPanPixels = calc.CalculatePanned(ox - _panOffX, oy - _panOffY, token);
                }
                else
                {
                    calc.SubRectOffsetX = ox; calc.SubRectOffsetY = oy;
                    calc.Calculate(token);
                }
                _panOffX = ox; _panOffY = oy;
                _panAnchorValid = !token.IsCancellationRequested;
            }
            finally
            {
                CentreJitter.RestoreIfOwned(calc, in orig, in anchored);
                calc.ImageWidth = calc.ImageHeight = 0;
                calc.SubRectOffsetX = calc.SubRectOffsetY = 0;
                calc.LatticeAligned = false;
            }
        }

        // ── ApplyView ─────────────────────────────────────────────────────────

        public void ApplyView(int maxIters = 0)
        {
            // #1656 — the calc thread's jitter / restore passes (MSAA, TAA, the #1330
            // pan anchor) write the same centre limbs; they hold this lock and only
            // write while the centre is still theirs, so the view written here sticks.
            lock (_calculator.ViewSync) ApplyViewCore(maxIters);
        }

        private void ApplyViewCore(int maxIters)
        {
            _calculator.CenterX = ViewState.CenterX;
            _calculator.CenterXLo = ViewState.CenterXLo;
            _calculator.CenterX2 = ViewState.CenterX2;
            _calculator.CenterX3 = ViewState.CenterX3;
            // OD limbs (X4..X7) — required past the OD threshold (1e50). Dropping
            // them truncated the render centre to QD while the view state held
            // the full OD value, so deep frames rendered at a wrong centre and
            // navigation compounded against the mis-placed image.
            _calculator.CenterX4 = ViewState.CenterX4;
            _calculator.CenterX5 = ViewState.CenterX5;
            _calculator.CenterX6 = ViewState.CenterX6;
            _calculator.CenterX7 = ViewState.CenterX7;
            _calculator.CenterY = ViewState.CenterY;
            _calculator.CenterYLo = ViewState.CenterYLo;
            _calculator.CenterY2 = ViewState.CenterY2;
            _calculator.CenterY3 = ViewState.CenterY3;
            _calculator.CenterY4 = ViewState.CenterY4;
            _calculator.CenterY5 = ViewState.CenterY5;
            _calculator.CenterY6 = ViewState.CenterY6;
            _calculator.CenterY7 = ViewState.CenterY7;
            // #2223 — a turned view's canvas keeps the window's pixel size: its zoom is the
            // view's times max(w, h) / side (View2DRotation.CanvasZoomLog10), as the export.
            double zl = ViewState.ZoomLog10;
            double calcZoom = ViewState.Zoom;
            double turnLog = _turnCanvas > 0 && _calculator.Width == _turnCanvas ? _turnLog10 : 0.0;
            if (turnLog != 0.0)
            {
                bool beyond = FracturingFog.ViewState.ZoomLog.BeyondDouble(zl);
                zl += turnLog;
                calcZoom = beyond || FracturingFog.ViewState.ZoomLog.BeyondDouble(zl)
                    ? FracturingFog.ViewState.ZoomLog.FromLog10(zl)
                    : ViewState.Zoom * Math.Pow(10, turnLog);
            }
            _turnDeg = turnLog != 0.0 ? ViewTurn.Degrees(ViewState) : 0.0;
            _calculator.Zoom = calcZoom;
            _calculator.SetDepth(ViewState.CenterExact, zl);   // #1840: past OD
            _calculator.Quality = EffectiveQuality;
            // #2267 — a theme with categories of its own takes the region's colours for them.
            _calculator.ColorMap = CategoryThemes.With(_calculator.ColorMap, ViewState.FractalParameters);
            // Issue #96 — global interior alpha (Mandelbrot canonical path).
            _calculator.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;
            // #1275 — BLA tolerance (accuracy vs speed near deep minibrots).
            _calculator.BlaTolerance = ViewState.FractalParameters?.BlaTolerance ?? FracturingFog.FFMath.BlaTable.DefaultEpsilon;
            // #1343 — solid-region skipping (opt-in).
            _calculator.SolidRegionSkip = ViewState.FractalParameters?.SolidRegionSkip ?? false;
            _calculator.SolidRegionAuto = ViewState.FractalParameters?.SolidRegionAuto ?? true;   // #1394
            _calculator.LaMode = ViewState.FractalParameters?.DeepLa ?? DeepLaMode.Auto;           // #1629

            // #1426 — only a cap from the quality formula (none locked, passed or saved)
            // may be raised for a partly solid frame; the others are the user's choice.
            _iterCapFromFormula = !ViewState.IterLocked && maxIters <= 0 && ViewState.PreferredIterations <= 0;
            if (ViewState.IterLocked)
                _calculator.MaxIterations = ViewState.LockedIterations;
            else if (maxIters > 0)
                _calculator.MaxIterations = maxIters;
            else if (ViewState.PreferredIterations > 0)
                // Region-supplied iter override (cleared on first user pan/zoom).
                // Without this the live render falls back to Quality.ComputeIterations
                // and drops to a lower iter count than the cross-fade source used,
                // causing visible detail loss the moment the post-commit Trigger
                // present overwrites the faded-in offscreen buffer.
                _calculator.MaxIterations = ViewState.PreferredIterations;
            else
                _calculator.MaxIterations = ViewState.Quality.ComputeIterationsLog10(zl);   // #1836; #2223 the canvas zoom, as the export

            // SM-1 (#1267) — a solid frame of this exact view was rescued with a
            // higher cap on the calc thread; keep it for re-renders (theme, FX)
            // until the view moves.
            if (!ViewState.IterLocked && _iterRescue is { } rescue && rescue.Matches(_calculator)
                && rescue.FromIterations == _calculator.MaxIterations && rescue.Iterations > 0)
                _calculator.MaxIterations = rescue.Iterations;

            // #920 follow-up — animatable escape-iteration scale. The faithful
            // parabolic-implosion animations ramp this up as c nears a parabolic
            // root (near-parabolic orbits crawl → need more iterations), so shallow
            // frames stay fast and deep frames stay crisp. Default 1.0 = unchanged.
            double iterScale = ViewState.FractalParameters?.EscapeIterationScale ?? 1.0;
            if (iterScale > 1.0)
                _calculator.MaxIterations = (int)Math.Min(
                    2_000_000, _calculator.MaxIterations * Math.Min(iterScale, 32.0));

            // #920 user-picked p/q — when the faithful-implosion mode drives c from the
            // root, floor the iteration cap at the MEASURED near-parabolic budget
            // (ParabolicImplosionMath.RecommendedIterations): the cusp needs ~10/approach
            // (the parabolic 1/n crawl), higher-q roots the milder ~30/√approach. A floor,
            // not a blind multiply — the base cap already covers the shallow frames.
            var fp0 = ViewState.FractalParameters;
            if (fp0 is { FaithfulImplosion: true })
            {
                // a sub-root on a period-P parent bulb (P = product of the tree-address q's) has
                // period P·q → always the milder (q≥2) branch of the law; a main-cardioid root
                // (empty address) uses q directly. FaithfulEffectivePeriod folds the whole chain.
                int effQ = fp0.FaithfulEffectivePeriod;
                int need = FracturingFog.Abstractions.Animation.ParabolicImplosionMath
                    .RecommendedIterations(effQ, fp0.FaithfulImplosionApproach);
                if (need > _calculator.MaxIterations) _calculator.MaxIterations = need;
            }

            // EscapeTime + TearDrop also need the full state; the rest pick
            // up CX/CY/Zoom/MaxIter via the explicit copy block in Trigger().
            // #1772 — only when made, or about to draw this view (made now): touching them on every
            // view made both at startup.
            var applyAlt = SelectAltCalculator(ViewState.FractalType);
            if (Volatile.Read(ref _escapeCalculatorSlot) != null || applyAlt is EscapeTimeCalculator)
                SyncEscapeTimeState();
            if (Volatile.Read(ref _tearDropCalculatorSlot) != null || applyAlt is TearDropCalculator)
                SyncTearDropState();
        }

        /// <inheritdoc/>
        public int? AaSamplesOverride { get; set; }

        // #2027 — the view's tier with the samples the user chose.
        private QualityPreset EffectiveQuality => ViewState.Quality?.WithAaChoice(AaSamplesOverride)!;

        private void SyncEscapeTimeState()
        {
            _escapeCalculator.CenterX = ViewState.CenterX;
            _escapeCalculator.CenterY = ViewState.CenterY;
            _escapeCalculator.Zoom = _calculator.Zoom;   // #2223: a turned view's canvas zoom
            _escapeCalculator.Quality = EffectiveQuality;
            _escapeCalculator.MaxIterations = _calculator.MaxIterations;
            _escapeCalculator.FractalType = ViewState.FractalType;
            // FractalParameters is non-null (initialised = new()); the ?. at the
            // InteriorAlpha line above only flow-narrows it. Assert non-null here.
            _escapeCalculator.FractalParameters = ViewState.FractalParameters!;
            _escapeCalculator.ColorMap = _calculator.ColorMap;
            _escapeCalculator.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;  // #97
        }

        private void SyncTearDropState()
        {
            _tearDropCalculator.CenterX = ViewState.CenterX;
            _tearDropCalculator.CenterXLo = ViewState.CenterXLo;
            _tearDropCalculator.CenterX2 = ViewState.CenterX2;
            _tearDropCalculator.CenterX3 = ViewState.CenterX3;
            _tearDropCalculator.CenterY = ViewState.CenterY;
            _tearDropCalculator.CenterYLo = ViewState.CenterYLo;
            _tearDropCalculator.CenterY2 = ViewState.CenterY2;
            _tearDropCalculator.CenterY3 = ViewState.CenterY3;
            _tearDropCalculator.Zoom = _calculator.Zoom;   // #2223
            _tearDropCalculator.Quality = EffectiveQuality;
            _tearDropCalculator.MaxIterations = _calculator.MaxIterations;
            _tearDropCalculator.FractalParameters = ViewState.FractalParameters!;
            _tearDropCalculator.ColorMap = _calculator.ColorMap;
            _tearDropCalculator.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;  // #97
        }

        // ── Trigger ───────────────────────────────────────────────────────────

        public void TriggerFast()
        {
            int saved = _calculator.MaxIterations;
            _calculator.MaxIterations = Math.Min(128, saved);
            // #1772 — the User Bulb calculator only if it exists or draws this view (a palette
            // rotation on another type must not make it).
            var ub = ViewState.FractalType == FractalType.UserBulb ? _userBulbCalculator : Volatile.Read(ref _userBulbCalculatorSlot);
            if (ub != null) ub.LowResPreview = true;
            Trigger(progressive: false);
            _calculator.MaxIterations = saved;
            if (ub != null) ub.LowResPreview = false;
        }

        private void InvalidateAdaptiveCdf()
        {
            lock (_adaptiveCdfLock)
            {
                _adaptiveCdfValid = false;
                _cachedAdaptiveCdf = null;
            }
        }

        /// <summary>#2258 — cancel the frame in flight (the Physics Lab's slow-render Cancel); the view
        /// keeps the last finished frame until the next Trigger.</summary>
        public void CancelRender()
        {
            if (_disposed) return;
            lock (_calcLock) { _calcCts?.Cancel(); }
        }

        public void Trigger(bool progressive = false)
        {
            if (_disposed) return;
            NotifyLookAheadChanged();   // #2198 — a cached animation re-checks its settings
            EnsureTurnCanvas();   // #2223 — before the frame is set up at the calculators' size
            InteractionTrace.Mark(TraceKind.TriggerEnter, 0, 0, (long)ViewState.FractalType);   // #1762
            if (_draftPlayback) progressive = true;   // #2078 — Draft preview: always take the fast first pass
            var trigFlags = progressive ? TriggerFlags.Progressive : TriggerFlags.None;
            _oidnAsync.Cancel();   // #1392 — the view moves on: stop denoising the old frame

            // Phase 18b fix — mark a frame as in flight so the animation tick
            // doesn't cancel this Trigger 33 ms later. AnimationFrameUploaded
            // clears the flag once the upload completes (cancelled frames
            // count too — see RunFrameJobUpload).
            System.Threading.Interlocked.Exchange(ref _animFrameInFlight, 1);

            // Finding A fix: fire status BEFORE any blocking work so the user
            // sees "Calculating…" immediately on click. Previously this fired
            // after Cancel + stale-upload + ApplyView + alt-switch, so under
            // burst input the status string lagged by tens of ms at 4K, and
            // on fast frames the calc finished before status even flipped.
            long triggerGen = Interlocked.Increment(ref _triggerGen);   // #1424: before the status it owns
            StatusRequested?.Invoke(this, "Calculating…");

            // Buffers are about to be overwritten by Calculate — any cached
            // CDF is stale until the next completion repopulates it.
            InvalidateAdaptiveCdf();

            CancellationTokenSource cts;
            lock (_calcLock)
            {
                // #1754 — on a 3D view whose frames are cheap, let the frame being calculated
                // finish instead of cancelling it: a drag moves faster than a frame takes, so
                // cancel-and-restart left almost nothing on screen. The new job is queued
                // behind it (latest-only) and the finished frame is shown. 3D only: the
                // raymarchers and Math Plane 3D build their camera once at frame start, so a
                // frame that overlaps this Trigger's view update stays whole (a 2D calculator
                // reads its centre per row). Slow frames (deep zoom, heavy scenes) still cancel.
                // The kept frame's source is chained to the new one, so a later cancel (another
                // slow Trigger, Resize, Dispose) still reaches it.
                var prev = _calcCts;
                bool sameType = _lastTriggerType == ViewState.FractalType;
                _lastTriggerType = ViewState.FractalType;
                // The cost test is the frame in flight: a preview stage is budgeted to be cheap; a
                // full frame is judged by the last full frame (a live trace at 1280x744 had every
                // Mandelbulb preview cancelled because the full frame cost more than the cutoff).
                int inFlightStage = _inFlightStage;
                // #1760 — an AA settle in flight is the slow refinement of a view the user moved
                // on from: cancel it, never queue behind it.
                bool cheapInFlight = !_inFlightAaSettle && (inFlightStage > 0
                    || (inFlightStage == 0 && _hudLastFrameMs > 0 && _hudLastFrameMs <= FinishInFlightMaxMs));
                bool finishInFlight = prev != null && !prev.IsCancellationRequested && !_calcIdle.IsSet
                    && sameType && ViewState.Is3D && cheapInFlight;
                _calcCts = new CancellationTokenSource();
                if (finishInFlight)
                {
                    _calcCts.Token.Register(static s => ((CancellationTokenSource)s!).Cancel(), prev);
                    Dbg86($"KEEP-INFLIGHT stage={inFlightStage} (last full frame {_hudLastFrameMs:0} ms)");
                    trigFlags |= TriggerFlags.KeptInFlight;
                }
                else
                {
                    if (prev != null && !prev.IsCancellationRequested && !_calcIdle.IsSet)
                    {
                        trigFlags |= TriggerFlags.CancelledInFlight;   // #1762
                        Interlocked.Increment(ref _inFlightCancels);   // #1759
                    }
                    prev?.Cancel();
                }
                cts = _calcCts;
            }

            // ── P5 #264 — audio view-breathe overlay ──────────────────────────
            // Apply the transient zoom-pulse / camera-shake to ViewState so
            // ApplyView() and the alt-calc limb copy below pick it up, then
            // restore (after those copies) so ViewCamera / region save keep the
            // exact base centre + zoom. Shallow-zoom only (1e6): the deep-zoom
            // limb + perturbation-reference path must not see a per-frame wobble.
            bool breathing = ViewState.HasBreathe && ViewState.Zoom <= 1e6;
            double breatheBaseZoom = ViewState.Zoom;
            var breatheBaseCenter = ViewState.GetCenter();
            if (breathing)
            {
                double ext = 3.5 / breatheBaseZoom;   // 3.5 = ViewCamera.PlaneExtent
                ViewState.Zoom = breatheBaseZoom * ViewState.BreatheZoomFactor;
                ViewState.SetCenter(breatheBaseCenter.Translate(
                    ViewState.BreatheOffsetXFrac * ext, ViewState.BreatheOffsetYFrac * ext));
            }

            long applyT0 = InteractionTrace.Enabled ? InteractionTrace.Now() : 0;   // #1762
            ApplyView();
            long applyUs = applyT0 != 0 ? InteractionTrace.MicrosSince(applyT0) : 0;

            var token = cts.Token;
            var calc = _calculator;
            IFractalCalculator? altCalc = SelectAltCalculator(ViewState.FractalType);
            bool useAlt = altCalc != null;

            if (useAlt)
            {
                SyncAltStateFromMandel(altCalc!);
                switch (altCalc)
                {
                    case FracturingFog.Calculators.Generated.MandelbrotZ2Calculator gz2:
                        // Big+ deep zoom: opt into the perturbation + BLA paths so
                        // the generated calc tracks the legacy MandelbrotCalculator
                        // through QD-precision zooms (~1e50 ceiling). The centre
                        // limbs come through IDeepCentre in SyncAltStateFromMandel
                        // (#1906; they were copied here per type).
                        // Task #14 fixed: AVX-512 perturbation lane now
                        // promotes |z|² to DD (using refZrLo/refZiLo) and
                        // calls ColorForDd — matches scalar tail precision.
                        // Smooth count survives the log-log cast past
                        // zoom 1e12; per-decade unique-value count tracks
                        // legacy MandelbrotCalculator.
                        gz2.UsePerturbation = true;
                        gz2.UseBla          = true;
                        gz2.UseSa           = true;
                        break;
                    case FracturingFog.Calculators.Generated.MandelbrotZ3Calculator gz3:
                        gz3.UsePerturbation = true;
                        gz3.UseBla          = true;
                        break;
                    case FracturingFog.Calculators.Generated.MandelbrotZ4Calculator gz4:
                        gz4.UsePerturbation = true;
                        gz4.UseBla          = true;
                        break;
                    case FracturingFog.Calculators.Generated.MandelbrotZ5Calculator gz5:
                        gz5.UsePerturbation = true;
                        gz5.UseBla          = true;
                        break;
                }
            }

            // P5 #264 — restore base view now the calculators have captured the
            // overlayed values, so the input path never sees the wobble.
            if (breathing)
            {
                ViewState.Zoom = breatheBaseZoom;
                ViewState.SetCenter(breatheBaseCenter);
            }

            var sw = Stopwatch.StartNew();

            // Snapshot state for the stale-frame upload (runs on the
            // threadpool so the UI thread doesn't block on a 5-15 ms GPU
            // upload before Calculate even starts — Finding A render-start
            // lag fix).
            //
            // S-X9g (2026-06-27) — pick _lastPresentedBuffer (whatever res it
            // is) so a pan-stop debounce Trigger paints the most recent thing
            // the user saw (= the panned ¼/½ progressive preview) rather than
            // the pre-pan full-res frame. The previous dim-equality gate
            // forced a fall back to pre-pan content and produced a visible
            // snap-back. UpdateTexture handles arbitrary dims (the fullscreen
            // quad sampler stretches).
            int calcW = _calculator.Width;
            int calcH = _calculator.Height;
            uint[]? staleBuf;
            int staleW, staleH;
            if (_lastPresentedBuffer != null)
            {
                staleBuf = _lastPresentedBuffer;
                staleW = _lastPresentedWidth;
                staleH = _lastPresentedHeight;
            }
            else
            {
                staleBuf = null;
                staleW = staleH = 0;
            }

            // Wave 2.5 — progressive on the canonical Mandelbrot path (dynamic alt
            // slot empty), plus (#327) relief-eligible ALT height-field types so they
            // get the same low-res 3D preview during interaction, plus (#1146) the
            // always-progressive expensive alt types (Dual-Orbit Escape). Other alt
            // calcs still run a single full render as before. Tiny windows (W*H < 256 px)
            // skip progressive — overhead exceeds the win.
            bool altReliefPreview = AltPreviewEligible(useAlt, altCalc);
            // #1333 — the first stage's level comes from the measured frame cost
            // (DynamicResolution): ¼ until frames are measured, ⅛ … full after.
            // Level 0 = no preview, the final frame is fast enough on its own.
            SyncDynamicResolutionKey();
            int progressiveStage = (progressive && calcW * calcH >= 256 * 256
                                     && ((!useAlt && _dynamicAltCalculator == null) || altReliefPreview))
                ? DynamicResolution.Choose(calcW, calcH)
                : 0;

            // T2.4: enqueue onto the dedicated calc thread (latest-only).
            // Drain any queued-but-unstarted job first so a burst of Triggers
            // (wheel zoom, key-repeat) collapses to the freshest job before
            // the calc thread can pick a stale one up.
            long seq0 = System.Threading.Interlocked.Increment(ref _uploadSeq);
            // #1760 — an interactive (paced / progressive) full frame of a calculator that opts in
            // skips its quality AA; an AA settle of the same view follows once it lands.
            bool deferAa = progressive && progressiveStage == 0 && useAlt
                && altCalc is IDeferAaWhileInteractive && (altCalc.Quality?.AaSamples ?? 1) > 1;
            var job = new FrameJob(token, calc, useAlt ? altCalc : null, sw,
                staleBuf, staleW, staleH, calcW, calcH,
                seq: seq0, triggerGen: triggerGen,
                taaSampleIndex: 0, progressiveStage: progressiveStage, deferAa: deferAa);
            Dbg86($"TRIGGER seq={seq0} progressive={progressive} stage={progressiveStage} " +
                  $"zoom={ViewState.Zoom:0e+0} staleBuf={(staleBuf != null ? $"{staleW}x{staleH}" : "none")}");
            while (_calcQueue.TryTake(out _)) { }
            try { _calcQueue.Add(job); }
            catch (InvalidOperationException) { /* CompleteAdding during Dispose */ }
            if (InteractionTrace.Enabled)   // #1762
            {
                if (ViewState.Is3D) trigFlags |= TriggerFlags.Is3D;
                if (Environment.CurrentManagedThreadId == InteractionTrace.UiThreadId) trigFlags |= TriggerFlags.OnUiThread;
                InteractionTrace.Mark(TraceKind.TriggerExit, seq0, applyUs, (long)trigFlags);
            }
        }

        // Long-lived background thread. Owns the stale-frame re-upload + the
        // Calculate() call. After Calculate the upload step is handed off to
        // the threadpool so this thread immediately becomes available for the
        // next queued frame, preserving the calc↔upload overlap the old
        // Task.Run+ContinueWith path got for free.
        private void CalcThreadLoop()
        {
            try
            {
                foreach (var job in _calcQueue.GetConsumingEnumerable())
                {
                    // #85 — mark busy for the whole write region so a
                    // concurrent Resize drains (waits) before swapping arrays.
                    _calcIdle.Reset();
                    // #1392 — a 3D frame's OIDN pass defers to the background session.
                    FracturingFog.Imaging.OidnAsync.Scope? oidn = LiveOidnOnCalc(in job) ? _oidnAsync.Enter(job.Seq) : null;
                    _inFlightStage = job.ProgressiveStage;   // #1754
                    _inFlightAaSettle = job.AaSettle;   // #1760
                    InteractionTrace.Mark(TraceKind.CalcStart, job.Seq, job.ProgressiveStage);   // #1762
                    // #1754 — don't overwrite the buffers the previous frame's upload is still
                    // reading. Waited before taking the buffer gate (#1768): a Resize waiting for
                    // the gate holds new readers back, so the upload this thread waits for could
                    // not take it, and the two would stall until the barrier's timeout.
                    long barrierT0 = InteractionTrace.Enabled && !_uploadIdle.IsSet ? InteractionTrace.Now() : 0;   // #1762
                    if (!_uploadIdle.Wait(UploadBarrierTimeoutMs))
                        Dbg86($"UPLOAD-BARRIER timeout seq={job.Seq} (calc proceeds)");
                    if (barrierT0 != 0) InteractionTrace.Mark(TraceKind.UploadBarrier, job.Seq, InteractionTrace.MicrosSince(barrierT0));
                    _bufferGate.EnterReadLock();   // #1768 — a Resize waits for this job
                    try { RunFrameJobCalc(in job); }
                    catch (Exception ex)
                    {
                        // A cancelled job's exception is a by-product of the cancel (the
                        // next job, or the Resize / Dispose that cancelled it, takes over).
                        // #1932 — anything else used to be swallowed here with no event, so
                        // FrameCompleted's listeners waited forever (S1906: "the frame never
                        // finished"), the status bar kept "Calculating…" and the animation
                        // gate stayed shut. Now it ends like a cancelled frame and says why.
                        if (!job.Token.IsCancellationRequested) FailFrame(in job, ex);
                    }
                    finally
                    {
                        _bufferGate.ExitReadLock();
                        InteractionTrace.Mark(TraceKind.CalcEnd, job.Seq, job.ProgressiveStage,
                            job.Token.IsCancellationRequested ? 1 : 0);   // #1762
                        _inFlightStage = -1; _inFlightAaSettle = false; oidn?.Dispose(); _calcIdle.Set();
                        SettleWarp();   // #523
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }

        // F11: push the ViewState deband toggle into the global GradientColorMap
        // statics that the CPU (F11a) and GPU (F11b) quantise points read. One
        // knob, applied at every render entry so interactive / video / export
        // stay consistent. Default-off ⇒ statics stay false ⇒ plain quantise.
        private void ApplyBandDitherState()
        {
            FracturingFog.Models.GradientColorMap.DitherEnabled = ViewState.BandDither;
            FracturingFog.Models.GradientColorMap.DitherStrength =
                System.Math.Clamp(ViewState.BandDitherStrength, 0, 100) / 100f;
        }

        private void RunFrameJobCalc(in FrameJob job)
        {
            // (#1754's upload barrier is waited in CalcThreadLoop, before the #1768 buffer gate.)
            ApplyBandDitherState();
            TakeWarpPhase();   // #523
            if (job.WarpStep) { RunWarpStep(in job); return; }
            var token = job.Token;
            var calc = job.Calc;
            var altCalc = job.AltCalc;
            bool useAlt = altCalc != null;

            // Wave 2.5 — progressive preview stage. Run Calculate on a
            // sidecar quarter / half calc, upload its smaller buffer (the D3D
            // renderer's full-screen triangle stretches via the texture
            // sampler), then hand off to RunFrameJobUpload tail which will
            // schedule the next stage. Skips TAA / MSAA / SSAO / CDF rebuild
            // / FrameCompleted — those apply only to the final full-res
            // frame.
            if (job.ProgressiveStage > 0)
            {
                long pCalcStart = Stopwatch.GetTimestamp();
                int level = job.ProgressiveStage;   // #1333: a DynamicResolution level
                if (useAlt && altCalc is FracturingFog.Rendering.ILowResPreviewCalculator lowRes3D)
                {
                    // #1373 — a 3D raymarcher renders this stage itself at the level's
                    // scale and nearest-upscales into its full-size ColorBuffer (the
                    // P2 LowResPreview path: no temporal / distance-field state touched,
                    // post-passes at the preview size). Cleared again before the final.
                    var (lpw, _) = DynamicResolution.PreviewDims(job.CalcW, job.CalcH, level);
                    lowRes3D.LowResPreviewScaleOverride = (double)lpw / Math.Max(1, altCalc.Width);
                    lowRes3D.LowResPreview = true;
                    MarkLiveFrame(altCalc, live: true);   // #2197 — a preview stage is always live
                    try { altCalc.Calculate(token); }
                    catch (OperationCanceledException)
                    {
                        AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                        return;
                    }
                    finally
                    {
                        lowRes3D.LowResPreview = false;
                        lowRes3D.LowResPreviewScaleOverride = null;
                        MarkLiveFrame(altCalc, live: false);
                    }
                }
                else if (useAlt)
                {
                    // #327 — alt relief preview: resolve a dedicated low-res twin for the
                    // active height-field type at the same preview dims the Mandelbrot
                    // sidecars use, configure it exactly like the live alt render, and
                    // Calculate. Its SmoothBuffer / TrapBuffer drive the relief apply on the
                    // upload tail (which reads the same _altPreviewCalcs slot).
                    var (apw, aph) = DynamicResolution.PreviewDims(job.CalcW, job.CalcH, level);
                    var altPreview = EnsureAltPreviewCalc(level, apw, aph);
                    if (altPreview == null)   // type has no twin → abandon preview stage
                    {
                        AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                        return;
                    }
                    SyncAltStateFromMandel(altPreview);
                    try { altPreview.Calculate(token); }
                    catch (OperationCanceledException)
                    {
                        AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                        return;
                    }
                }
                else
                {
                    MandelbrotCalculator preview = PreviewCalc(level);
                    MirrorMandelbrotState(calc, preview);
                    // #1272 — snap the preview onto the world-anchored lattice (plain
                    // 2D only: a relief preview is an oblique projection, not a pure
                    // translation, so it keeps the plain stretch).
                    PreviewLattice.Map? map = ViewState.FractalParameters.Relief2DEnabled
                        ? null
                        : AnchorPreview(calc, preview);
                    Volatile.Write(ref _previewMaps[level], map);
                    // SM-11b — let the preview reuse its cached reference orbit across
                    // a drag so consecutive preview frames share one reference (no
                    // per-move recompute → no deep-zoom "jumping"). Only the transient
                    // preview; the committed full-res calc below stays fresh/exact.
                    preview.AllowRecycleThisRender = RecyclePreviewOrbit;
                    preview.OfferReferenceOrbit(_sharedOrbit);   // #1826: an earlier stage's orbit
                    try { preview.Calculate(token); }
                    catch (OperationCanceledException)
                    {
                        AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                        return;
                    }
                    SeedWavefrontFromPreview(calc, preview);   // #1386
                    _sharedOrbit = preview.ShareReferenceOrbit() ?? _sharedOrbit;   // #1826
                }
                long pCalcEnd = Stopwatch.GetTimestamp();
                if (ShowPerfHud)
                    _perfStats.RecordCalc((pCalcEnd - pCalcStart) * 1000.0 / Stopwatch.Frequency);

                if (token.IsCancellationRequested)
                {
                    AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                    return;
                }

                long pMs = job.Sw.ElapsedMilliseconds;
                QueueUpload(new UploadCtx(this, job, pMs, pCalcStart));
                return;
            }

            // Wave 2.7 — TAA continuation frame. Skips stale-upload, MSAA,
            // SSAO recompute, CDF rebuild. Runs one jittered Calculate, blends
            // the result into the running TAA sum, writes the averaged colour
            // back into calc.ColorBuffer, and hands off to the standard upload
            // path so brightness/contrast + grid/watermark composite still
            // applies. The accumulator was already seeded by the initial
            // (TaaSampleIndex == 0) frame.
            if (job.TaaSampleIndex > 0 && !useAlt)
            {
                long taaCalcStart = Stopwatch.GetTimestamp();
                bool ok = false;
                var taaEq = _taaEqualizer;   // #1381
                try
                {
                    ok = RunOneTaaSample(calc, job.TaaSampleIndex, taaEq, token);
                    // #1448 — the running mean replaced the colour buffer with an average
                    // of SSAO-free samples (the seed is the AA frame before SSAO), so the
                    // view lost its SSAO from the first TAA sample on. Run it on the mean,
                    // as on the first frame; the accumulator's sums stay SSAO-free.
                    if (ok && !token.IsCancellationRequested)
                        FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplySsao2D(calc, ViewState?.FractalParameters);
                }
                catch (OperationCanceledException) { ok = false; }
                long taaCalcEnd = Stopwatch.GetTimestamp();

                if (ShowPerfHud)
                    _perfStats.RecordCalc((taaCalcEnd - taaCalcStart) * 1000.0 / Stopwatch.Frequency);

                if (!ok || token.IsCancellationRequested)
                {
                    // Cancelled or fingerprint changed mid-step — drop this
                    // frame quietly (the next user-initiated Trigger will
                    // present a fresh image). Still fire AnimationFrameUploaded
                    // so any in-flight gate doesn't get stuck.
                    // S-X8 (2026-06-27) — also raise RenderCancelled so the
                    // status bar's "Calculating…" set by Trigger gets cleared
                    // instead of lingering until the next user action.
                    AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                    RaiseRenderCancelled(in job);
                    return;
                }

                long taaMs = job.Sw.ElapsedMilliseconds;
                QueueUpload(new UploadCtx(this, job, taaMs, equalizer: taaEq));
                return;
            }

            // Stale-frame re-upload so the screen shows a correct (if
            // old) image while the next frame computes. Serialised
            // against the calc-completion upload via _d3dGate, so the
            // new frame in the continuation always paints over the
            // stale here (never the reverse).
            //
            // S-X9g (2026-06-27) — dim-equality gate dropped. UpdateTexture
            // accepts any (w,h) and the fullscreen quad sampler stretches.
            // Letting a ¼-res progressive preview upload here (when that's
            // the most recent thing the user saw) keeps the displayed
            // POSITION correct through a pan-stop debounce; pre-fix the gate
            // skipped the preview because StaleW != CalcW, and the fallback
            // to the pre-pan full-res frame produced the visible snap-back.
            //
            // #1754 — no longer presented. The stale buffer is _lastPresentedBuffer, which every
            // present path sets, so it is already the image on screen (Resize clears it). Showing
            // it again cost a vsync'd Present before every calculation, and its TryClaimPresent
            // claimed this job's Seq up front, so the frame still finishing (older Seq) was refused
            // by the newest-wins gate. During a drag that left 2-6 frames a second on screen.
            if (job.StaleBuf != null)
                Dbg86($"STALE-HOLD seq={job.Seq} skipped (already on screen) {job.StaleW}x{job.StaleH}");

            SyncGpuKernelsWithDevice();   // #1045 — a rebuilt device needs fresh kernels

            // #2200 — a heavy full-size frame of a family that splits into exact tiles may go
            // to the render cluster (FractalRenderHost.LiveCluster.cs). Those families all
            // render through an alt calculator.
            if (useAlt && TryLiveClusterFrame(in job, altCalc!)) return;

            long calcStart = Stopwatch.GetTimestamp();
            SampleEqualizer? frameEq = null;   // #1381 — adaptive contrast applied on this thread

            // #318 — feed the byte-buffer HUD telemetry panel (bit 0x200) before
            // Calculate, since the 3D raymarcher calculators bake the HUD during
            // Calculate. Frame-time is the previous frame's (rolling) so the value
            // is one frame behind — standard for an FPS readout. Supersample is
            // stamped 0 here (hidden for the 3D raymarchers, which use TAA not
            // supersampling); the relief path stamps its real factor at its own
            // HUD call. Both self-hide when 0.
            FracturingFog.Rendering.Lighting.ScreenSpacePost.HudFrameMs = _hudLastFrameMs;
            FracturingFog.Rendering.Lighting.ScreenSpacePost.HudSupersample = 0;

            // #107 / #1008 — True per-eye side-by-side stereo. Only the 3D
            // raymarchers can render a stereo eye (IStereoEyeCamera), and every
            // 3D type renders through the ALT calculator — the original #107 gate
            // required !useAlt and drove the Mandelbrot calc, so it never fired
            // and the live view stayed mono (#1008). The two eye renders must run
            // here on the calc thread: RenderTrueStereo drives Calculate twice,
            // and letting the upload threadpool re-enter the shared calc while
            // this thread loops to the next job would corrupt both. Opt-in
            // (StereoMode.True + eye-sep > 0); the default Off path below is
            // unchanged. The composited buffer goes through the same upload
            // processing as a mono 3D frame (brightness / contrast / gamma / view
            // transform are per-pixel, so they apply to SBS unchanged).
            if (useAlt
                && altCalc is FracturingFog.Interefaces.IStereoEyeCamera
                && ViewState.FractalParameters is { } stParams
                && FracturingFog.Rendering.Lighting.StereoRender.WantsTrueStereo(ViewState.Is3D, stParams.Lighting))
            {
                var stFx = stParams.Lighting;
                uint[]? sbs = null;
                try
                {
                    sbs = FracturingFog.Rendering.Lighting.StereoRender.RenderTrueStereo(altCalc!, in stFx, token);
                }
                catch (OperationCanceledException) { }
                long stEnd = Stopwatch.GetTimestamp();
                if (ShowPerfHud)
                    _perfStats.RecordCalc((stEnd - calcStart) * 1000.0 / Stopwatch.Frequency);

                // Each eye is a single sample — no TAA/MSAA accumulation.
                InvalidateTaa();

                if (sbs != null && !token.IsCancellationRequested)
                {
                    var (outW, outH) = FracturingFog.Rendering.Lighting.StereoRender
                        .OutputDims(altCalc!.Width, altCalc.Height, stFx.StereoLayout);
                    bool stereoLanded = false;
                    lock (_uploadGate)
                    {
                        if (TryClaimPresent(job.Seq))
                        {
                            UploadProcessedBuffer(sbs, outW, outH);
                            stereoLanded = true;
                        }
                    }
                    if (stereoLanded)
                    {
                        InteractionTrace.Mark(TraceKind.Landed, job.Seq, 0);   // #1762
                        FrameLanded?.Invoke(this, LandedArgs(in job));   // #1757 / #2328
                    }
                    else InteractionTrace.Mark(TraceKind.Dropped, job.Seq, (long)DropReason.FinalSuperseded);
                    _lastGpuRoute = FrameGpuRoute(_calculator, altCalc, useAlt: true);   // #1173-M
                    KeepRun(null, null);   // #2235: two views in one picture
                    if (IsLatestTrigger(in job))   // #1424: a superseded frame says nothing
                    FrameCompleted?.Invoke(this, new RenderFrameInfo(
                        altCalc.CenterX, altCalc.CenterY, altCalc.Zoom, altCalc.MaxIterations,
                        job.Sw.ElapsedMilliseconds, altCalc.Width, altCalc.Height,
                        false, ViewState.IterLocked, ViewState.FractalType,
                        null, double.PositiveInfinity, _lastGpuRoute, FrameZoomLog10(altCalc.Zoom), Readout: "Side-by-side 3D"));
                }
                else
                {
                    // Cancelled (a newer frame superseded this one) — clear the
                    // status bar's "Calculating…" like the mono path does (S-X8).
                    RaiseRenderCancelled(in job);
                }
                AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                return;
            }

            try
            {
                if (useAlt)
                {
                    // #1337 — temporal AO / shadow reuse on the live 3D view (opt-in).
                    // #1336 — the baked distance field for camera moves (opt-in).
                    var temporal = Temporal3DFor(in job);
                    var distanceField = DistanceField3DFor(in job);
                    // #2197 — a live job may render cheaper arithmetic (the physics families' fp32 on
                    // the GPU); its settle job renders final. Kept through the AA samples below.
                    MarkLiveFrame(altCalc!, live: !job.Settle);
                    using (FracturingFog.Rendering.Lighting.TemporalLighting.Use(temporal))
                    using (FracturingFog.Rendering.Lighting.DistanceFieldCache.Use(distanceField))
                        altCalc!.Calculate(token);
                    bool approximate = temporal?.LastFrameApproximate == true || distanceField?.LastFrameApproximate == true
                        || (altCalc as FracturingFog.Rendering.ILiveFrameCalculator)?.LastFrameApproximate == true;
                    Interlocked.Exchange(ref _temporalSettleSeq, approximate ? job.Seq : -1);
                }
                else
                {
                    calc.OfferReferenceOrbit(_sharedOrbit);   // #1826: the previews' orbit
                    CalculateMainFrame(calc, token);   // #1330: pan pixel reuse on deep CPU frames
                    RescueSolidFrame(calc, token);   // SM-1 (#1267)
                    _sharedOrbit = calc.ShareReferenceOrbit() ?? _sharedOrbit;   // #1826
                }

                // Wave 2.6 — sub-pixel MSAA via Calculate() re-runs at jittered
                // centre coords. Canonical Mandelbrot path goes through the
                // typed helper (carries the QD/DD/OD limb state). Alt calcs
                // route through the IFractalCalculator-shaped helper when the
                // family honours centre+zoom — gates out IFS/LSystem/Plasma/
                // Flame/DLA/Apollonian/StrangeAttractor whose Calculate()
                // ignores those fields and would just re-roll noise.
                // Pixel scale: 3.5/max(W,H)/Zoom mirrors generator template.
                // #1344: Supersampling (shared with --batch and export); adaptive on
                // the Mandelbrot path when FractalParameters.AdaptiveAa is set.
                // #1381 — adaptive contrast is applied here, to sample 0 and then to
                // every jittered sample with sample 0's CDF, so the averages are of
                // equalised colours (the upload tail used to equalise the finished
                // average from the last sample's buffers, which discarded the AA).
                int heq = ViewState?.HistogramEq ?? 0;
                if (heq > 0 && !token.IsCancellationRequested)
                {
                    frameEq = SampleEqualizer.Build(useAlt ? altCalc : calc, heq);
                    frameEq?.Apply(useAlt ? altCalc! : calc);
                }
                if (!useAlt)
                {
                    int aaSamples = calc.Quality?.AaSamples ?? 1;
                    if (aaSamples > 1 && !token.IsCancellationRequested)
                        LastSupersample = Supersampling.AccumulateMandelbrot(calc, aaSamples,
                            AdaptiveAa.From(ViewState?.FractalParameters), token, frameEq);
                }
                else if (altCalc!.SupportsZoomPan)
                {
                    int aaSamples = altCalc.Quality?.AaSamples ?? 1;
                    if (aaSamples > 1 && !token.IsCancellationRequested && !job.DeferAa)   // #1760
                        LastSupersample = Supersampling.AccumulateAlt(altCalc, aaSamples, token, frameEq);
                }

                // Wave 2.7 — seed the TAA accumulator from this frame's
                // finished (possibly MSAA-averaged) ColorBuffer. Captures the
                // view fingerprint so the upload tail can decide whether to
                // queue continuation samples.
                if (!useAlt && !token.IsCancellationRequested)
                {
                    SeedTaaAccumulator(calc);
                    _taaEqualizer = frameEq;   // #1381
                }
                else if (useAlt)
                    InvalidateTaa();
            }
            catch (OperationCanceledException) { }
            if (useAlt) MarkLiveFrame(altCalc!, live: false);   // #2197 — other alt renders are final
            long calcEnd = Stopwatch.GetTimestamp();

            // Phase 8b — 2D SSAO on the canonical Mandelbrot path. Synthesises
            // depth from the smooth iteration count. Default SsaoSamples=0 keeps
            // pre-Phase-8b output bit-identical. 3D raymarchers run their own
            // SSAO inside Calculate() and aren't touched here. #1448 — the shared
            // helper --batch, export and scene video call at the same point.
            if (!useAlt && !token.IsCancellationRequested)
                FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplySsao2D(calc, ViewState?.FractalParameters);
            if (ShowPerfHud)
            {
                _perfStats.RecordCalc((calcEnd - calcStart) * 1000.0 / Stopwatch.Frequency);
                // Phase 1.b: if the SP path ran on the GPU kernel this
                // frame, sample its split timings into the same window.
                // Skipped when CPU path ran (LastDispatchMs == 0 or NaN).
                if (_gpuKernel != null
                    && calc.UseGpuCompute
                    && !calc.IsHighPrecisionActive)
                {
                    _perfStats.RecordGpuDispatch(_gpuKernel.LastDispatchMs);
                    _perfStats.RecordGpuReadback(_gpuKernel.LastReadbackMs);
                }
                // #1329 — the device-clock stage times, whenever the kernel ran
                // this frame (the SP path or the deep-zoom perturbation).
                if (_gpuKernel?.LastGpuStageTimes is { } gst
                    && ((calc.UseGpuCompute && !calc.IsHighPrecisionActive) || calc.LastFrameUsedGpuPerturbation))
                    _perfStats.RecordGpuStages(gst);
            }

            long ms = job.Sw.ElapsedMilliseconds;
            _hudLastFrameMs = ms; // #318 — HUD telemetry FPS (rolling, next frame)

            // Hand the post-calc upload to the threadpool so this calc
            // thread loops back for the next queued frame without blocking
            // on UploadProcessedBuffer (post-FX + GPU upload).
            QueueUpload(new UploadCtx(this, job, ms, calcStart, frameEq));
        }

        /// <summary>#1344 — the last frame's sub-pixel AA pass (pixels marked and
        /// pixel-samples computed); null until one ran.</summary>
        public SupersampleStats? LastSupersample { get; private set; }

        // Wave 2.7 — TAA helpers.
        //
        // Seed: reset the sum arrays to the current ColorBuffer contents
        // (which may already be MSAA-averaged) and stamp the fingerprint.
        // Blend: jitter Calculate, add into sums, write average back into
        // ColorBuffer. Invalidate: drop the accumulator (called on Resize,
        // useAlt, or fingerprint mismatch).
        private void SeedTaaAccumulator(MandelbrotCalculator calc)
        {
            int taaMax = calc.Quality?.TaaMaxSamples ?? 1;
            if (taaMax <= 1) { InvalidateTaa(); return; }

            int pixels = calc.Width * calc.Height;
            var color = calc.ColorBuffer;
            if (color.Length < pixels) { InvalidateTaa(); return; }

            _taaAcc ??= new TemporalAccumulator();
            _taaAcc.Seed(color, pixels);
            _taaSampleCount = _taaAcc.Count;
            _taaFpCentre = CentreLimbs.Capture(calc);
            _taaFpZoom = calc.Zoom;
            _taaFpIter = calc.MaxIterations;
            _taaFpW = calc.Width;
            _taaFpH = calc.Height;
            _taaFpType = ViewState.FractalType;
            _taaValid = true;
        }

        private void InvalidateTaa()
        {
            _taaValid = false;
            _taaSampleCount = 0;
            // Keep sum arrays around for reuse — they'll be re-zeroed on the
            // next SeedTaaAccumulator.
        }

        private bool TaaFingerprintMatches(MandelbrotCalculator calc)
        {
            return _taaValid
                && _taaFpCentre == CentreLimbs.Capture(calc)
                && _taaFpZoom == calc.Zoom
                && _taaFpIter == calc.MaxIterations
                && _taaFpW == calc.Width
                && _taaFpH == calc.Height
                && _taaFpType == ViewState.FractalType;
        }

        private bool RunOneTaaSample(MandelbrotCalculator calc, int sampleIndex,
            SampleEqualizer? equalizer, CancellationToken token)
        {
            if (!TaaFingerprintMatches(calc)) return false;
            int pixels = calc.Width * calc.Height;
            if (_taaAcc == null || _taaAcc.Pixels != pixels) return false;

            // Halton(idx, base) radical inverse: sub-pixel jitter that spreads far
            // better than a grid across an arbitrary sample count (#1380: shared).
            var (jx, jy) = Supersampling.TaaOffset(sampleIndex);
            double scale = (3.5 / Math.Max(calc.Width, calc.Height)) / calc.Zoom;

            // #1270 — jitter through every centre limb, so it survives past the
            // double's precision (~1e10 zoom); the reference orbit is rebuilt at
            // the jittered centre like any other view.
            // #1656 — jitter and restore only while the view is still this sample's: a
            // restore after Trigger's ApplyView put the previous centre back under the
            // newly recalled region (old centre at the new zoom; TAA settled there).
            var orig = CentreLimbs.Capture(calc);
            var jittered = orig;
            if (!CentreJitter.TryApply(calc, in orig, jx, jy, scale, token, ref jittered)) return false;
            try { CentreJitter.Calculate(calc, token); }   // #1427: the unjittered orbit
            catch (OperationCanceledException)
            {
                CentreJitter.RestoreIfOwned(calc, in orig, in jittered);
                return false;
            }
            CentreJitter.RestoreIfOwned(calc, in orig, in jittered);
            if (token.IsCancellationRequested) return false;
            equalizer?.Apply(calc);   // #1381 — the seed's CDF, before the blend

            _taaAcc.AddAndWriteMean(calc.ColorBuffer);
            _taaSampleCount = _taaAcc.Count;
            return true;
        }

        // Wave 2.7 — called at the tail of the upload step. If TAA is enabled,
        // view is still stable, and we haven't hit the cap, enqueue the next
        // jittered sample so the image keeps refining while the camera idles.
        // Any user Trigger cancels the token (which the calc thread checks) and
        // mutates the calc state (which invalidates the fingerprint), so we
        // don't need explicit cooperation to stop.
        /// <returns>True when a continuation sample was queued.</returns>
        /// <param name="held">True when the continuation was held because a
        /// selection box is on screen (#1269); <see cref="SetSelectionBox"/>
        /// resumes it on release.</param>
        private bool TryScheduleNextTaaSample(in FrameJob job, out bool held)
        {
            held = false;
            if (job.AltCalc != null) return false;
            if (job.Token.IsCancellationRequested) return false;
            var calc = job.Calc;
            int taaMax = calc.Quality?.TaaMaxSamples ?? 1;
            if (taaMax <= 1) return false;
            if (!TaaFingerprintMatches(calc)) return false;
            if (_taaSampleCount >= taaMax) return false;

            // Deep-zoom TAA no-op guard (SM-8c). A jitter the centre can't
            // represent renders a byte-identical frame, which is pure waste and
            // re-runs the upload/HUD/status path each pass. Since #1270 the
            // jitter goes through the OD centre limbs, so that floor is OD's
            // (~1e100+ zoom), not the double's (~1e10) as it used to be.
            double taaScale = (3.5 / Math.Max(calc.Width, calc.Height)) / calc.Zoom;
            if (!CentreJitter.IsResolvable(calc, taaScale)) return false;

            // #1269 (SM-4) — while a selection box is on screen, hold the next
            // sample: each one is a full frame (a deep GPU frame holds the D3D
            // gate the outline repaint needs). Released by SetSelectionBox(null);
            // a box-zoom supersedes it with a new view instead.
            lock (_selBoxLock)
            {
                if (_selectionBox.HasValue)
                {
                    _taaHeld = true;
                    _taaHeldJob = job;
                    held = true;
                    return false;
                }
            }

            // #523 — nor while Warp runs: its steps wait for a frame in flight, and a deep sample takes
            // seconds. Resumed when Warp stops.
            if (WarpOn)
            {
                _warpTaaHeld = held = true;
                _warpTaaJob = job;
                return false;
            }

            var nextJob = new FrameJob(
                job.Token, calc, altCalc: null, sw: Stopwatch.StartNew(),
                staleBuf: null, staleW: 0, staleH: 0,
                calcW: calc.Width, calcH: calc.Height,
                seq: System.Threading.Interlocked.Increment(ref _uploadSeq), triggerGen: job.TriggerGen,
                taaSampleIndex: _taaSampleCount);
            // #1754 — non-blocking; a full queue holds a newer user job, which supersedes us.
            return TryEnqueueFollowOn(in nextJob);
        }

        /// <summary>SM-1 (#1267) — the outcome of the last solid-frame rescue: the
        /// view it was for, the cap it started from and the cap that made pixels
        /// escape (0 = probed, nothing escapes up to the ceiling, so don't probe
        /// this view again).</summary>
        // #1858 (#1426 item 3) — keyed on all sixteen centre limbs: three per part used to
        // match two views past 1e50 that differ only in limbs 3..7.
        private sealed record IterRescueMemo(double Zoom, CentreLimbs Centre, int FromIterations, int Iterations)
        {
            public static IterRescueMemo For(MandelbrotCalculator c, int from, int found)
                => new(c.Zoom, CentreLimbs.Capture(c), from, found);

            public bool Matches(MandelbrotCalculator c)
                => c.Zoom == Zoom && CentreLimbs.Capture(c) == Centre;
        }

        // Written on the calc thread, read by ApplyView on the UI thread; a
        // reference swap of an immutable record.
        private volatile IterRescueMemo? _iterRescue;

        // #1426 — the view's cap came from the quality formula (ApplyView, under ViewSync).
        private volatile bool _iterCapFromFormula;

        /// <summary>#1426 — the cap the rescue raised <paramref name="calc"/>'s current view
        /// to, or 0 (reported on the frame as <see cref="RenderFrameInfo.IterationsRaised"/>).</summary>
        private int RaisedIterations(MandelbrotCalculator calc)
            => !ViewState.IterLocked && _iterRescue is { Iterations: > 0 } r && r.Matches(calc)
               && calc.MaxIterations >= r.Iterations ? r.Iterations : 0;

        /// <summary>SM-1 (#1267) — when the full-res Mandelbrot frame came out
        /// entirely in-set and the iteration count is not locked, climb the cap
        /// on a small probe and re-render at the first cap where pixels escape.
        /// #1426 — when the cap came from the quality formula, also a frame that is
        /// partly short (<see cref="IterationRescue.LooksShort"/>), with the climb
        /// going on while each step colours part of it.
        /// See <see cref="IterationRescue"/>.</summary>
        private void RescueSolidFrame(MandelbrotCalculator calc, CancellationToken token)
        {
            if (ViewState.IterLocked || token.IsCancellationRequested) return;
            var memo = _iterRescue;
            if (memo != null && memo.Matches(calc) && memo.FromIterations == calc.MaxIterations && memo.Iterations == 0)
                return;   // already probed this view: genuinely all interior (or not short)
            // #1426 — this view was raised already and renders at the raised cap. A partly
            // short frame can still look short there (late escapes, little left to colour);
            // probing it again would replace the memo with "not raised", and the next
            // re-render would drop back to the formula cap.
            if (memo != null && memo.Matches(calc) && memo.Iterations > 0 && calc.MaxIterations == memo.Iterations)
                return;
            bool partial;
            lock (calc.ViewSync) partial = _iterCapFromFormula;
            if (!IterationRescue.NeedsRescue(calc, partial)) return;

            int from = calc.MaxIterations;
            int found = IterationRescue.FindRescueIterations(calc, partial, token);
            // #1656 — memo and cap under ViewSync, and only while this frame's token is
            // live: Trigger cancels before ApplyView writes the next view, so a late
            // write here would stamp the memo with, or raise the cap of, that view.
            lock (calc.ViewSync)
            {
                if (token.IsCancellationRequested) return;
                _iterRescue = IterRescueMemo.For(calc, from, found);
                if (found <= from) return;
                calc.MaxIterations = found;
            }
            calc.Calculate(token);
        }

        // Wave 2.5 — copy view-relevant Mandelbrot state from the main calc
        // onto a sidecar preview calc. Buffer dims stay at the preview calc's
        // (smaller) size — the calc thread temporarily inherits the centre /
        // zoom / iter / quality / colour map / acceleration flags so the
        // pixel scale and ref orbit reproduce the main view at downsample.
        /// <summary>#1272 — move <paramref name="preview"/>'s centre (already mirrored
        /// from <paramref name="calc"/>) onto the world-anchored lattice of whole
        /// preview texels and return the screen → texel map (calc thread only).</summary>
        private PreviewLattice.Map? AnchorPreview(MandelbrotCalculator calc, MandelbrotCalculator preview)
        {
            int w = calc.Width, h = calc.Height, pw = preview.Width, ph = preview.Height;
            if (w <= 0 || h <= 0 || pw <= 0 || ph <= 0 || !(calc.Zoom > 0)) return null;
            double s = (3.5 / Math.Max(w, h)) / calc.Zoom;         // screen pixel
            double sp = (3.5 / Math.Max(pw, ph)) / preview.Zoom;   // preview texel
            var centre = FracturingFog.FFMath.DeepComplex.FromLimbs(
                calc.CenterX, calc.CenterXLo, calc.CenterX2, calc.CenterX3,
                calc.CenterX4, calc.CenterX5, calc.CenterX6, calc.CenterX7,
                calc.CenterY, calc.CenterYLo, calc.CenterY2, calc.CenterY3,
                calc.CenterY4, calc.CenterY5, calc.CenterY6, calc.CenterY7);

            bool fresh = !_previewAnchorValid || _previewAnchorZoom != calc.Zoom
                         || _previewAnchorW != w || _previewAnchorH != h;
            var snap = fresh ? null : PreviewLattice.Snap(centre, _previewAnchor, s, sp, w, h, pw, ph);
            if (snap == null)
            {
                // New zoom / size, or drifted far from the anchor: restart here.
                _previewAnchor = centre;
                _previewAnchorZoom = calc.Zoom;
                _previewAnchorW = w;
                _previewAnchorH = h;
                _previewAnchorValid = true;
                snap = PreviewLattice.Snap(centre, centre, s, sp, w, h, pw, ph);
            }
            var (p, map) = snap!.Value;
            preview.CenterX = p.Re.X0; preview.CenterXLo = p.Re.X1; preview.CenterX2 = p.Re.X2; preview.CenterX3 = p.Re.X3;
            preview.CenterX4 = p.Re.X4; preview.CenterX5 = p.Re.X5; preview.CenterX6 = p.Re.X6; preview.CenterX7 = p.Re.X7;
            preview.CenterY = p.Im.X0; preview.CenterYLo = p.Im.X1; preview.CenterY2 = p.Im.X2; preview.CenterY3 = p.Im.X3;
            preview.CenterY4 = p.Im.X4; preview.CenterY5 = p.Im.X5; preview.CenterY6 = p.Im.X6; preview.CenterY7 = p.Im.X7;
            return map;
        }

        /// <summary>#1386 — a GPU deep preview of the view seeds the full-resolution
        /// calculator's wavefront Auto choice (its first frame of the view had none):
        /// the preview's estimate of the full frame's warp waste
        /// (<see cref="GpuWavefront.EstimateFullWaste"/>).</summary>
        public static void SeedWavefrontFromPreview(MandelbrotCalculator calc, MandelbrotCalculator preview)
        {
            if (!preview.LastFrameUsedGpuPerturbation || preview.Width <= 0 || preview.Width >= calc.Width) return;
            if (GpuWavefront.Mode != GpuWavefront.On || GpuWavefront.PerturbMode != GpuWavefront.Auto) return;
            calc.SeedGpuWavefront(GpuWavefront.EstimateFullWaste(preview.IterationBuffer, preview.Width, preview.Height,
                calc.Width / (double)preview.Width));
        }

        private static void MirrorMandelbrotState(MandelbrotCalculator src, MandelbrotCalculator dst)
        {
            dst.CenterX   = src.CenterX;   dst.CenterXLo = src.CenterXLo;
            dst.CenterX2  = src.CenterX2;  dst.CenterX3  = src.CenterX3;
            dst.CenterX4  = src.CenterX4;  dst.CenterX5  = src.CenterX5;
            dst.CenterX6  = src.CenterX6;  dst.CenterX7  = src.CenterX7;
            dst.CenterY   = src.CenterY;   dst.CenterYLo = src.CenterYLo;
            dst.CenterY2  = src.CenterY2;  dst.CenterY3  = src.CenterY3;
            dst.CenterY4  = src.CenterY4;  dst.CenterY5  = src.CenterY5;
            dst.CenterY6  = src.CenterY6;  dst.CenterY7  = src.CenterY7;
            dst.Zoom = src.Zoom;
            dst.MaxIterations = src.MaxIterations;
            dst.Quality = src.Quality;
            dst.ColorMap = src.ColorMap;
            dst.DisableAcceleration = src.DisableAcceleration;
            dst.DisableSeriesApproximation = src.DisableSeriesApproximation;
            dst.DisableDdBla = src.DisableDdBla;
            dst.BlaTolerance = src.BlaTolerance;   // #1275
            dst.SolidRegionSkip = src.SolidRegionSkip;   // #1343
            dst.SolidRegionAuto = src.SolidRegionAuto;   // #1394
            dst.LaMode = src.LaMode;                     // #1629
        }

        /// <summary>#328 — is <paramref name="type"/> a 2D height-field type whose
        /// relief FIELD we can supersample (i.e. we can build a dedicated hi-res
        /// twin for it)? Mandelbrot plus the alt escape-time / root-finding /
        /// Apollonian families that expose <see cref="Interefaces.IHeightFieldSource"/>.
        /// Buddha family is excluded (Monte-Carlo; supersample semantics differ).</summary>
        /// <summary>#1255 — true when the live relief field for <paramref name="type"/>
        /// under <paramref name="p"/> is display-res, i.e. tracks the window size: the
        /// family has no hi-res field twin, or the hi-res field is switched off. The
        /// default plate trace caps such a field (HeightfieldRaymarch2D.TraceGrid) so a
        /// large export traces it like a live window does; a floor field keeps its
        /// established look.</summary>
        public static bool ReliefFieldTracksWindow(FractalType type, FractalParameters p)
            => !p.Relief2DHiResField || !SupportsHiResReliefField(type);

        private bool ReliefFieldIsDisplayRes
            => ReliefFieldTracksWindow(ViewState.FractalType, ViewState.FractalParameters);

        public static bool SupportsHiResReliefField(FractalType type) => type switch
        {
            FractalType.Mandelbrot => true,
            FractalType.Julia or FractalType.BurningShip or FractalType.Tricorn
                or FractalType.Multibrot or FractalType.Phoenix or FractalType.Magnet1
                or FractalType.Magnet2 or FractalType.Glynn or FractalType.Spider => true,
            FractalType.Newton or FractalType.Nova => true,
            FractalType.Halley => true,
            FractalType.Apollonian => true,
            FractalType.RandomTile => true,
            FractalType.ChaoticBilliard => true,
            FractalType.PrecisionField => true,
            FractalType.JulibrotPair => true,
            // #726 slice 2 — interpreted User Equation / DSL: a fresh
            // UserEquationCalculator recompiles the same DSL source from
            // FractalParameters, so it CAN be built + parameterised generically
            // (the hot-load compiled path is guarded out inside the capture).
            FractalType.UserEquation => true,
            _ => false,
        };

        /// <summary>#328 — construct a dedicated relief-field twin for an ALT
        /// height-field <paramref name="type"/> at the given size, or null when the
        /// type has no supersamplable alt field. The twin is a fresh instance
        /// (never a shared singleton) so the field render can't clobber the
        /// display-res buffer that is about to be uploaded. Mandelbrot is NOT built
        /// here — it uses its own dedicated MandelbrotCalculator twin (it is not an
        /// <see cref="Interefaces.IFractalCalculator"/>); this factory returns null
        /// for it.</summary>
        public static IFractalCalculator? CreateReliefFieldCalc(FractalType type, int w, int h) => type switch
        {
            FractalType.Julia or FractalType.BurningShip or FractalType.Tricorn
                or FractalType.Multibrot or FractalType.Phoenix or FractalType.Magnet1
                or FractalType.Magnet2 or FractalType.Glynn or FractalType.Spider
                    => new EscapeTimeCalculator(w, h),
            FractalType.Newton or FractalType.Nova => new NewtonCalculator(w, h),
            FractalType.Halley => new HalleyCalculator(w, h),
            FractalType.Apollonian => new ApollonianCalculator(w, h),
            FractalType.RandomTile => new RandomTileCalculator(w, h),
            FractalType.ChaoticBilliard => new ChaoticBilliardCalculator(w, h),
            FractalType.BilliardRays => new BilliardRaysCalculator(w, h),
            FractalType.BlackHoleShadow => new BlackHoleShadowCalculator(w, h),   // #1923
            FractalType.HenonHeilesBasins => new HenonHeilesCalculator(w, h),   // #1942
            FractalType.ThreeBodyBasins => new ThreeBodyCalculator(w, h),   // #1943
            FractalType.MagnetisedBlackHole => new MagnetisedBlackHoleCalculator(w, h),   // #1944
            FractalType.SpinningBinaryBasins => new SpinningBinaryCalculator(w, h),   // #1945
            FractalType.MixmasterBasins => new MixmasterCalculator(w, h),   // #1946
            FractalType.BlackHoleRingOrbits => new BlackHoleRingCalculator(w, h),   // #1947
            FractalType.UserPotentialBasins => new UserPotentialCalculator(w, h),   // #1994
            FractalType.UserHamiltonianBasins => new UserHamiltonianCalculator(w, h),   // #1997
            FractalType.UserSystemBasins => new UserSystemCalculator(w, h),   // #2161
            FractalType.MicrolensingMap => new MicrolensingCalculator(w, h),   // #1948
            FractalType.CosmicWeb => new CosmicWebCalculator(w, h),   // #2021
            FractalType.UserSystemVolume => new UserSystemVolumeCalculator(w, h),   // #2167
            FractalType.SlitCascade => new SlitCascadeCalculator(w, h),   // #1569
            FractalType.TalbotCarpet => new TalbotCarpetCalculator(w, h), // #1570
            FractalType.PrecisionField => new PrecisionFieldCalculator(w, h),
            FractalType.JulibrotPair => new DualOrbitEscapeCalculator(w, h),
            // #726 slice 2 — interpreted DSL twin; SyncAltStateFromMandel copies the
            // UserEquationSource + view so it recompiles the same equation at hi-res.
            FractalType.UserEquation => new UserEquationCalculator(w, h),
            _ => null,
        };

        /// <summary>#143 / #328 — render the smooth-count height field at a
        /// resolution floor (short axis <see cref="FractalParameters.Relief2DFieldFloor"/>,
        /// aspect preserved) into <see cref="_reliefHeight"/>, decoupling relief
        /// quality from the display size. Returns false — leaving the relief state
        /// untouched so the caller falls back to the display-res field — when the
        /// window is already at/above the floor, the active type has no
        /// supersamplable field, or the field render is cancelled. Runs on the calc
        /// thread after the main Calculate; the dedicated <see cref="_reliefFieldCalc"/>
        /// twin mirrors the active view via the same state-sync the main render
        /// uses (Mandelbrot: view + precision incl. deep-zoom limbs; alt types:
        /// view + FractalParameters via <see cref="SyncAltStateFromMandel"/>).</summary>
        /// <summary>#327 / #1146 — should the active ALT render get the low-res
        /// progressive preview? Always for <see cref="AlwaysProgressiveAlt"/> types
        /// (#1146); otherwise gated on relief enabled + raymarch + a supersamplable
        /// height-field type (#327, the 3D relief preview). Never the UserEquation hot-load (Compile &amp; Load) path (#738): a
        /// hot-loaded equation's field must come from the COMPILED calc itself
        /// (<see cref="_dynamicAltCalculator"/>), not a fresh interpreted UserEquationCalculator
        /// twin — the twin reads <c>UserEquationSource</c>, which need not be the equation
        /// that was compiled (a persisted or earlier hot-load), so it can render the wrong
        /// equation. Hot-load falls back to the display-res
        /// field off the compiled calc (below).
        /// When false the alt render keeps its existing single full-res path
        /// (byte-identical) — this only ADDS a preview stage before the unchanged final.</summary>
        private bool AltPreviewEligible(bool useAlt, IFractalCalculator? alt)
        {
            if (!useAlt) return false;
            var type = ViewState.FractalType;
            if (type == FractalType.UserEquation && _dynamicAltCalculator != null) return false;
            // #1373 — the 3D raymarchers preview on their own calculator at a reduced
            // scale (LowResPreview); DynamicResolution picks it, or no preview at all.
            if (alt is FracturingFog.Rendering.ILowResPreviewCalculator) return true;
            // #1146 — expensive per-pixel alt types preview progressively whether or
            // not relief is on (the upload tail only applies relief when it is).
            if (AlwaysProgressiveAlt(type)) return true;
            var rp = ViewState.FractalParameters;
            return rp.Relief2DEnabled && rp.Relief2DRaymarch && SupportsHiResReliefField(type);
        }

        /// <summary>#1146 — ALT types that always get the Wave 2.5 ¼ → ½ → full
        /// progressive chain during interaction (not only under relief, #327): their
        /// per-pixel cost can be orders of magnitude above a plain escape-time pixel
        /// (Dual-Orbit Escape's S13 ensemble fields cost N·(1 + L) orbits per pixel,
        /// orbit-theme / Jacobian fields re-iterate), so a single full-res pass shows
        /// nothing until it is done. Each must have a <see cref="CreateReliefFieldCalc"/>
        /// twin (the preview calc) and be configured by <see cref="SyncAltStateFromMandel"/>.
        /// The final stage is the unchanged full render.</summary>
        public static bool AlwaysProgressiveAlt(FractalType type) => type switch
        {
            FractalType.JulibrotPair => true,
            _ => false,
        };

        /// <summary>#327 — resolve (create / resize / rebuild-on-type-change) the alt
        /// relief-preview sidecar for the current <see cref="ViewState.FractalType"/> at
        /// the given preview dims. #1333 — one slot per DynamicResolution
        /// <paramref name="level"/> (mirrors the Mandelbrot <see cref="PreviewCalc"/>).
        /// Returns null when the type has no supersamplable twin.</summary>
        private IFractalCalculator? EnsureAltPreviewCalc(int level, int pw, int ph)
        {
            var type = ViewState.FractalType;
            if (_altPreviewType != type)
            {
                DropAltPreviewCalcs();
                _altPreviewType = type;
            }
            _altPreviewCalcs[level] ??= CreateReliefFieldCalc(type, pw, ph);
            var c = _altPreviewCalcs[level];
            if (c != null && (c.Width != pw || c.Height != ph)) c.Resize(pw, ph);
            return c;
        }

        private void DropAltPreviewCalcs()
        {
            for (int i = 0; i < _altPreviewCalcs.Length; i++)
            {
                (_altPreviewCalcs[i] as IDisposable)?.Dispose();
                _altPreviewCalcs[i] = null;
            }
        }

        /// <summary>#1333 — the Mandelbrot progressive sidecar for a DynamicResolution
        /// <paramref name="level"/>, made on first use and sized to the main calc.</summary>
        private MandelbrotCalculator PreviewCalc(int level)
        {
            var (pw, ph) = DynamicResolution.PreviewDims(_calculator.Width, _calculator.Height, level);
            var c = _previewCalcs[level];
            if (c == null) _previewCalcs[level] = c = new MandelbrotCalculator(pw, ph) { WavefrontSeedAllowed = false };   // #1386
            else if (c.Width != pw || c.Height != ph) c.Resize(pw, ph);
            return c;
        }

        /// <summary>#143 / #1028 — the dedicated relief field's size for a
        /// <paramref name="dispW"/>×<paramref name="dispH"/> view: short axis at the
        /// field floor (aspect kept, long axis capped at 3840). A window below the
        /// floor is raised to it; a window above it is brought down to it only under
        /// Real height with the canonical field (#1028), so every window shapes the
        /// terrain from the same field. False = use the display-res field.</summary>
        public static bool HiResReliefFieldDims(int dispW, int dispH, FractalParameters p, out int fw, out int fh)
        {
            fw = 0; fh = 0;
            if (dispW <= 2 || dispH <= 2) return false;
            int floor = Math.Clamp(p.Relief2DFieldFloor, 480, 2160);
            int shortAxis = Math.Min(dispW, dispH);
            bool canonical = p.Relief2DTrueHeight && p.Relief2DCanonicalField;
            if (shortAxis == floor || (shortAxis > floor && !canonical)) return false;

            // Scale so the short axis hits the floor; cap the long axis so a very
            // wide Span doesn't blow the field render up.
            double s = floor / (double)shortAxis;
            fw = (int)Math.Round(dispW * s);
            fh = (int)Math.Round(dispH * s);
            const int MaxLong = 3840;
            if (Math.Max(fw, fh) > MaxLong)
            {
                double s2 = MaxLong / (double)Math.Max(fw, fh);
                fw = (int)Math.Round(fw * s2);
                fh = (int)Math.Round(fh * s2);
            }
            fw = Math.Max(4, fw); fh = Math.Max(4, fh);
            return true;
        }

        private bool TryCaptureHiResReliefField(FractalType type,
            FractalParameters p, int dispW, int dispH, CancellationToken token)
        {
            if (dispW <= 2 || dispH <= 2) return false;
            if (!SupportsHiResReliefField(type)) return false;
            // #745 — a UserEquation hot-load (Compile & Load) can't use the interpreted
            // CreateReliefFieldCalc twin (it reads UserEquationSource, which need not be the
            // compiled equation — #738). Instead the alt branch builds a hi-res twin of
            // the COMPILED hot-load type itself (EnsureReliefHotLoadTwin); if that can't be
            // instantiated it returns false and the caller falls back to the compiled calc's
            // display-res SmoothBuffer (the correct #738 behaviour).
            if (!HiResReliefFieldDims(dispW, dispH, p, out int fw, out int fh))
                return false;   // display already at the floor (or above, without the canonical field)

            try
            {
                Interefaces.IHeightFieldSource? fieldSrc;
                // S11 (#592) — the orbit-trap height field captured on the twin (null =
                // smooth-only, the default). Only the Mandelbrot twin fills it.
                float[]? trapField = null;
                if (type == FractalType.Mandelbrot)
                {
                    // Mandelbrot: dedicated MandelbrotCalculator twin. Copy view +
                    // precision (deep-zoom limbs) from the primary calc, and run on
                    // the GPU whenever the main calc does. #156 — MirrorMandelbrotState
                    // copies view + precision but not the GPU config; without this the
                    // field calc always fell back to CPU (the single biggest relief
                    // cost at depth). The kernel is thread-affine to the calc thread;
                    // this capture runs on that thread AFTER the main Calculate, so the
                    // two calcs share the one kernel sequentially (no concurrent
                    // dispatch). Shallow uses the FP32 escape-time kernel; deep uses
                    // the perturbation kernel, exactly as the main calc chooses.
                    bool firstCreate = _reliefFieldCalc == null;
                    var rc = _reliefFieldCalc ??= new MandelbrotCalculator(fw, fh);
                    if (firstCreate) _reliefFieldSmoothMap = rc.ColorMap;   // default escape-time map
                    if (rc.Width != fw || rc.Height != fh) rc.Resize(fw, fh);
                    MirrorMandelbrotState(_calculator, rc);
                    // S11 (#592) — hi-res trap. The twin normally renders smooth-only via
                    // its default map (GPU ok). When the height source needs the orbit-trap
                    // field, run the SAME orbit-trap theme on the twin so it fills TrapBuffer
                    // at the hi-res floor. #1173-J — the GPU orbit kernel now writes
                    // TrapBuffer too, so the trap twin keeps the main calc's GPU config
                    // (it used to be forced to the CPU); a theme the GPU orbit path can't
                    // run falls back inside the calc to the CPU orbit path, which fills it.
                    bool needTrap = p.Relief2DHeightSource is FracturingFog.ReliefHeightSource.Trap
                                                          or FracturingFog.ReliefHeightSource.Blend
                        && _calculator.ColorMap is Interefaces.IOrbitAwareColorMap;
                    if (needTrap) rc.ColorMap = _calculator.ColorMap;
                    else if (_reliefFieldSmoothMap != null) rc.ColorMap = _reliefFieldSmoothMap;
                    rc.UseGpuCompute = _calculator.UseGpuCompute;
                    rc.GpuKernel = _calculator.GpuKernel;
                    rc.Calculate(token);
                    if (needTrap) trapField = rc.TrapBuffer;
                    fieldSrc = rc;
                }
                else
                {
                    // #328 — alt height-field type. Rebuild the twin when the active
                    // type changes (the cached instance is type-specific). #745 — for a
                    // UserEquation hot-load, the twin is a fresh instance of the COMPILED
                    // hot-load TYPE (not the interpreted CreateReliefFieldCalc), so a DSL /
                    // CalcGen Compile & Load gets a correct hi-res field. Null (no (w,h)
                    // ctor) → return false → caller uses the compiled calc's display-res field.
                    IFractalCalculator? rc;
                    if (type == FractalType.UserEquation && _dynamicAltCalculator != null)
                    {
                        rc = EnsureReliefHotLoadTwin(fw, fh);
                        if (rc == null) return false;
                    }
                    else
                    {
                        if (_reliefFieldAltCalc != null && _reliefFieldAltType != type)
                        {
                            (_reliefFieldAltCalc as IDisposable)?.Dispose();
                            _reliefFieldAltCalc = null;
                        }
                        rc = _reliefFieldAltCalc ??= CreateReliefFieldCalc(type, fw, fh);
                        if (rc == null) return false;
                        _reliefFieldAltType = type;
                    }
                    if (rc.Width != fw || rc.Height != fh) rc.Resize(fw, fh);
                    // SyncAltStateFromMandel reads the primary calc's view (kept in
                    // lock-step with ViewState by ApplyView) + the active FractalType
                    // / FractalParameters, exactly as the live alt render is
                    // configured. CPU only — these alt calcs have no GPU/perturbation
                    // path, which is fine at the shallow/mid zooms where 2D relief is
                    // used.
                    SyncAltStateFromMandel(rc);
                    rc.Calculate(token);
                    fieldSrc = rc as Interefaces.IHeightFieldSource;
                    // #726 (orbit-trap) — the alt twin ran with the live ColorMap
                    // (SyncAltStateFromMandel copies it), so an orbit-trap theme fills the
                    // twin's TrapBuffer at the hi-res floor. Pull it for a trap / blend
                    // source (User Equation / DSL). These alt calcs are CPU → no GPU-orbit
                    // TrapBuffer gap. Smooth source leaves trapField null (Build → smooth).
                    if (p.Relief2DHeightSource is FracturingFog.ReliefHeightSource.Trap
                                                   or FracturingFog.ReliefHeightSource.Blend
                        && _calculator.ColorMap is Interefaces.IOrbitAwareColorMap)
                        trapField = (rc as Interefaces.ITrapFieldSource)?.TrapBuffer;
                }

                if (token.IsCancellationRequested) return false;

                var field = fieldSrc?.SmoothBuffer;
                int hn = fw * fh;
                if (field == null || field.Length < hn) return false;
                // S11 (#592) — build the height field from the chosen source. trapField is
                // the twin's hi-res orbit-trap field (Mandelbrot + orbit theme), else null
                // → Build returns smooth unchanged (byte-identical smooth path).
                // #1029 — the Distance source reads the twin's distance estimate.
                var eff = FracturingFog.Rendering.Lighting.ReliefHeightField.For(
                    fieldSrc, field, trapField, hn, fw, fh, p, out var limits);
                PublishPhysicalLimits(type, p, limits);   // #2282
                if (_reliefHeight == null || _reliefHeight.Length < hn)
                    _reliefHeight = new float[hn];
                Array.Copy(eff, _reliefHeight, hn);
                _reliefW = fw; _reliefH = fh; _reliefValid = true;
                return true;
            }
            catch (OperationCanceledException) { return false; }
        }

        // #2282 — the panel takes these over when the user switches the physical height's automatic limits off.
        private static void PublishPhysicalLimits(FractalType type, FractalParameters p, (double Min, double Max)? limits)
        {
            if (limits is { } l) ReliefPhysicalFields.Live = new ReliefPhysicalFields.LiveLimits(type, p.Relief2DPhysicalField, l.Min, l.Max);
        }

        private void RunFrameJobUpload(FrameJob job, long ms, long startTicks = 0,
            SampleEqualizer? equalizer = null)
        {
            var token = job.Token;
            var calc = job.Calc;
            var altCalc = job.AltCalc;
            bool useAlt = altCalc != null;

            // Wave 2.5 — progressive preview upload. The sidecar's
            // ColorBuffer is at preview-calc dims; the renderer's
            // EnsureTexture recreates the texture at those dims, and the
            // full-screen quad sampler scales it to the back buffer. No
            // overlay composite, no TAA, no FrameCompleted, no perf-HUD
            // frame timing (still records calc ms above). After upload,
            // enqueue the next stage (4 → 2 → 0 final).
            if (job.ProgressiveStage > 0)
            {
                if (token.IsCancellationRequested || _disposed)
                {
                    // S-X8 (2026-06-27) — progressive intermediate cancelled
                    // before the final stage queued. Status bar would stay
                    // "Calculating…" until next user input; raise
                    // RenderCancelled so the consumer clears it now.
                    InteractionTrace.Mark(TraceKind.Dropped, job.Seq, (long)DropReason.Cancelled);   // #1762
                    AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                    RaiseRenderCancelled(in job);
                    return;
                }
                int level = job.ProgressiveStage;   // #1333
                // #327 — the preview sidecar is the Mandelbrot _previewCalcs slot on the
                // canonical path, or the alt relief-preview twin (same slot the calc
                // branch filled) for a relief-eligible alt type. Both expose ColorBuffer /
                // Width / Height + IHeightFieldSource / ITrapFieldSource, so the relief
                // apply below is source-agnostic.
                uint[]? previewSrc; int pw, ph;
                int previewPixels = 0; double previewMs = 0, previewFixedMs = 0;   // #1333: set when the stage reached the screen
                float[]? previewSmooth; float[]? previewTrap;
                object? previewField;   // #1029 / #2282: the calculator, for its other fields
                int previewOwnPixels = -1;   // #1373: the pixels a 3D preview rendered, before its upscale
                if (useAlt && altCalc is FracturingFog.Rendering.ILowResPreviewCalculator)
                {
                    // #1373 — the 3D raymarcher's own frame, already upscaled to full size.
                    previewSrc = altCalc.ColorBuffer; pw = altCalc.Width; ph = altCalc.Height;
                    previewSmooth = null; previewTrap = null; previewField = null;
                    var (lpw, lph) = DynamicResolution.PreviewDims(job.CalcW, job.CalcH, level);
                    previewOwnPixels = lpw * lph;
                }
                else if (useAlt)
                {
                    var ap = _altPreviewCalcs[level];
                    if (ap == null) { AnimationFrameUploaded?.Invoke(this, EventArgs.Empty); return; }
                    previewSrc = ap.ColorBuffer; pw = ap.Width; ph = ap.Height;
                    previewSmooth = (ap as Interefaces.IHeightFieldSource)?.SmoothBuffer;
                    previewTrap = (ap as Interefaces.ITrapFieldSource)?.TrapBuffer;
                    previewField = ap;
                }
                else
                {
                    MandelbrotCalculator preview = _previewCalcs[level]!;
                    previewSrc = preview.ColorBuffer; pw = preview.Width; ph = preview.Height;
                    previewSmooth = preview.SmoothBuffer; previewTrap = preview.TrapBuffer;
                    previewField = preview;
                }
                lock (_uploadGate)
                {
                    // #86 — a later stage / newer trigger that already presented
                    // outranks this preview; drop it so it can't paint a stale,
                    // lower-res image over the newer frame.
                    // #988 — suppressed during a slideshow region cross-fade: the
                    // low-res preview bypasses the transition-overlay blend and
                    // would pop the incoming region on screen un-blended.
                    bool claimedP = !TransitionOverlayActive && TryClaimPresent(job.Seq);
                    Dbg86($"PREVIEW  seq={job.Seq} stage={job.ProgressiveStage} claimed={claimedP} lastSeq={_lastPresentedUploadSeq} {pw}x{ph}");
                    if (!claimedP) InteractionTrace.Mark(TraceKind.Dropped, job.Seq, (long)DropReason.PreviewSuperseded);   // #1762
                    if (claimedP)
                    {
                    // #131 — apply the heightfield relief to the PREVIEW buffer at
                    // preview dims too. Without this a pan flashes between the flat
                    // low-res 2D preview (uploaded here) and the 3D relief final
                    // frame. The preview calc (Mandelbrot #131, or #327's alt twin)
                    // exposes its own SmoothBuffer at preview resolution; the raymarch is
                    // cheap at quarter/half and frames identically (aspect-based),
                    // so the 3D preview lines up with the final — no flash, no jump.
                    int pn = pw * ph;
                    if (previewSrc != null && previewSrc.Length >= pn) previewSrc = Warped(previewSrc, pn);   // #523
                    int ownPixels = previewOwnPixels > 0 ? previewOwnPixels : pn;   // #1333: the preview's own size, before any resample
                    {
                        var rp = ViewState.FractalParameters;
                        var phs = previewSmooth;
                        if (rp.Relief2DEnabled && phs != null && pn > 0
                            && phs.Length >= pn && previewSrc != null && previewSrc.Length >= pn)
                        {
                            // #155 — preview budget: supersample off + heavy
                            // per-hit FX (AO/SSAO/reflections/volumetric) dropped,
                            // cheap depth cues kept identical to the final frame.
                            var prp = FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.MakePreviewParams(rp);
                            // S11 (#592) — honour the height source in the preview too, so a
                            // trap-relief scene doesn't pop from smooth (preview) to trap
                            // (settle). The preview calc ran the same theme, so its TrapBuffer
                            // is filled when an orbit-trap theme is active (#726 — any
                            // ITrapFieldSource: Mandelbrot or User Equation / DSL).
                            phs = FracturingFog.Rendering.Lighting.ReliefHeightField.For(
                                previewField, phs, previewTrap, pn, pw, ph, rp);
                            if (_reliefPreviewScratch == null || _reliefPreviewScratch.Length < pn)
                                _reliefPreviewScratch = new uint[pn];
                            if (prp.Relief2DRaymarch)
                            {
                                // #1337 — temporal shadow reuse between consecutive previews of
                                // this level (the preview keeps full-quality shadows, #155). The
                                // final relief frame never takes the cache: it stays exact.
                                FracturingFog.Rendering.Lighting.TemporalLighting? rt = null;
                                if (TemporalLighting3D)
                                {
                                    if (!_temporalRelief.TryGetValue(level, out rt))
                                        _temporalRelief[level] = rt = new FracturingFog.Rendering.Lighting.TemporalLighting();
                                    rt.BeginRender();
                                }
                                else _temporalRelief.Clear();
                                using (FracturingFog.Rendering.Lighting.TemporalLighting.Use(rt))
                                    FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.Render(
                                        previewSrc, phs, pw, ph, pw, ph, prp, _reliefPreviewScratch, out _,
                                        displayResField: ReliefFieldIsDisplayRes);
                            }
                            else
                                FracturingFog.Rendering.Lighting.HeightfieldRelief2D.Apply(
                                    previewSrc, _reliefPreviewScratch, phs, pw, ph, prp);
                            previewSrc = _reliefPreviewScratch;
                        }
                    }
                    // #1333 — what follows (screen resample, upload) doesn't scale with
                    // the preview's own size: timed apart as the stage's fixed part.
                    long scaledEnd = Stopwatch.GetTimestamp();
                    // #1272 — an anchored preview is resampled to the screen with its
                    // sub-texel offset (the plain stretch would show the lattice snap).
                    var pmap = Volatile.Read(ref _previewMaps[level]);
                    if (!useAlt && pmap is { K: > 0 } && previewSrc != null && previewSrc.Length >= pn
                        && !ViewState.FractalParameters.Relief2DEnabled
                        && job.CalcW > 0 && job.CalcH > 0)
                    {
                        int sn = job.CalcW * job.CalcH;
                        if (_previewResamplePool == null || _previewResamplePool.Length < sn)
                            _previewResamplePool = GC.AllocateUninitializedArray<uint>(sn, pinned: true);
                        PreviewLattice.Resample(previewSrc, pw, ph, pmap, _previewResamplePool, job.CalcW, job.CalcH);
                        previewSrc = _previewResamplePool;
                        pw = job.CalcW; ph = job.CalcH; pn = sn;
                    }
                    // #2223 — a turned view's preview is a scaled canvas: turn it into the
                    // frame at the preview's scale, as the final frame's upload does.
                    int previewTurnSide = _turnCanvas;
                    if (previewSrc != null && previewTurnSide > 0 && pw == ph && previewSrc.Length >= pw * ph)
                    {
                        var (tpw, tph) = View2DRotation.FrameSizeFor(pw, previewTurnSide, _displayWidth, _displayHeight);
                        int tpn = tpw * tph;
                        if (_turnPreviewPool == null || _turnPreviewPool.Length < tpn)
                            _turnPreviewPool = GC.AllocateUninitializedArray<uint>(tpn, pinned: true);
                        View2DRotation.ResampleInto(previewSrc, pw, _turnPreviewPool, tpw, tph, _turnDeg, parallel: true);
                        previewSrc = _turnPreviewPool;
                        pw = tpw; ph = tph; pn = tpn;
                    }
                    if (previewSrc != null)
                    lock (_d3dGate)
                    {
                        long presT0 = InteractionTrace.Enabled ? InteractionTrace.Now() : 0;   // #1762
                        _presented++;
                        _renderer.UpdateTexture(previewSrc, pw, ph);
                        _renderer.Render();
                        if (presT0 != 0) InteractionTrace.Mark(TraceKind.Present, job.Seq, InteractionTrace.MicrosSince(presT0), level);
                        // #1333 — timed at the present: the next drag step cancels
                        // this chain at once, so a later check would never see it.
                        if (startTicks != 0)
                        {
                            previewPixels = ownPixels;
                            previewMs = (scaledEnd - startTicks) * 1000.0 / Stopwatch.Frequency;
                            previewFixedMs = (Stopwatch.GetTimestamp() - scaledEnd) * 1000.0 / Stopwatch.Frequency;
                        }
                    }

                    // S-X9g (2026-06-27) — snapshot the preview buffer into
                    // _lastPresentedBuffer so the next stale-upload (e.g.
                    // pan-stop debounce Trigger) re-paints the panned preview
                    // instead of the pre-pan full-res frame held in
                    // _lastUploadedBuffer. Snapshot the RELIEF-applied buffer so
                    // the debounce repaint stays 3D too. Pinned pool grows lazily.
                    if (pn > 0 && previewSrc != null && previewSrc.Length >= pn)
                    {
                        if (_uploadPreviewPool == null || _uploadPreviewPool.Length < pn)
                            _uploadPreviewPool = GC.AllocateUninitializedArray<uint>(pn, pinned: true);
                        Array.Copy(previewSrc, _uploadPreviewPool, pn);
                        _lastPresentedBuffer = _uploadPreviewPool;
                        _lastPresentedWidth = pw;
                        _lastPresentedHeight = ph;
                    }
                    }
                }
                // #1333 — the whole stage (calculation + preview relief + upload) is
                // the cost DynamicResolution steers by; only stages that reached the
                // screen count.
                if (previewPixels > 0)
                    DynamicResolution.RecordPreview(previewPixels, previewMs, previewFixedMs);
                if (previewPixels > 0)
                {
                    InteractionTrace.Mark(TraceKind.Landed, job.Seq, level);   // #1762
                    FrameLanded?.Invoke(this, LandedArgs(in job));   // #1757 — the preview is on screen (#2328: whose)
                }
                AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);

                // #2078 — Draft preview stops at the first pass: the next scene frame
                // replaces this one before a refinement would land anyway.
                if (_draftPlayback) return;

                int nextStage = DynamicResolution.NextLevel(job.ProgressiveStage);
                // #327 — carry the alt calc forward so the alt preview chain
                // (stage 4→2→0) stays on the alt path: the intermediate stage runs the
                // alt preview twin again, and the stage-0 final renders the full alt frame
                // (relief applied by the type-agnostic core path). Mandelbrot passes null.
                var nextJob = new FrameJob(
                    job.Token, calc, altCalc: useAlt ? altCalc : null, sw: job.Sw,
                    staleBuf: null, staleW: 0, staleH: 0,
                    calcW: job.CalcW, calcH: job.CalcH,
                    seq: System.Threading.Interlocked.Increment(ref _uploadSeq), triggerGen: job.TriggerGen,
                    taaSampleIndex: 0, progressiveStage: nextStage);
                TryEnqueueFollowOn(in nextJob);   // #1754 — never blocks; dropped if superseded
                return;
            }

            {
                if (token.IsCancellationRequested)
                {
                    // Cancelled render still counts as "done" for animation
                    // gating — otherwise a mid-animation cancel would leave
                    // the gate stuck.
                    // S-X8 (2026-06-27) — raise RenderCancelled so the status
                    // bar consumer drops the "Calculating…" set at Trigger
                    // entry. Without this, a cancelled deep-Extreme frame
                    // leaves the status string stuck indefinitely.
                    Dbg86($"FINAL-CANCELLED seq={job.Seq} (token cancelled before present)");
                    InteractionTrace.Mark(TraceKind.Dropped, job.Seq, (long)DropReason.Cancelled);   // #1762
                    AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);
                    RaiseRenderCancelled(in job);
                    return;
                }
                if (_disposed) return;

                // Adaptive contrast — Mandelbrot only. Build the CDF and
                // cache it so subsequent live-slider / sweep ticks can skip
                // the (serial) histogram build and just re-apply with the new
                // strength. Even at HistogramEq == 0 we build the CDF here so
                // the first slider movement off zero is instant.
                // #1332 — except on a deferred GPU frame with equalisation off: the
                // build would read the iterations / smooth back every frame just in
                // case. The slider's first tick builds it instead (the invalid cache
                // routes RepaintWithAdaptive to a fresh build).
                // #1381 — a frame the calc thread already equalised (every sample,
                // with sample 0's CDF): cache that CDF for the slider, don't recolour.
                if (!useAlt && equalizer != null)
                {
                    lock (_adaptiveCdfLock)
                    {
                        _cachedAdaptiveCdf = equalizer.Cdf;
                        _cachedAdaptiveBins = equalizer.Bins;
                        _cachedAdaptiveSourceMaxIter = equalizer.SourceMaxIter;
                        _adaptiveCdfValid = true;
                    }
                }
                else if (!useAlt && ViewState.HistogramEq == 0 && calc.GpuAuxPending != 0)
                {
                    lock (_adaptiveCdfLock) _adaptiveCdfValid = false;
                }
                else if (!useAlt)
                {
                    if (calc.BuildHistogramCdf(out double[]? cdf, out int bins, out int srcMaxIter))
                    {
                        lock (_adaptiveCdfLock)
                        {
                            _cachedAdaptiveCdf = cdf;
                            _cachedAdaptiveBins = bins;
                            _cachedAdaptiveSourceMaxIter = srcMaxIter;
                            _adaptiveCdfValid = true;
                        }
                        if (ViewState.HistogramEq > 0)
                            calc.ApplyHistogramEqualizationWithCdf(cdf!, bins, srcMaxIter, ViewState.HistogramEq / 100.0);
                    }
                    else if (ViewState.HistogramEq > 0)
                    {
                        // No escaped pixels (e.g. fully in-set) — leave the
                        // ColorBuffer alone; Calculate already coloured it.
                    }
                }
                // #145 — escape-time alt calculators (Julia, BurningShip,
                // Tricorn, Multibrot, Phoenix, Magnet1/2, Glynn, Spider) equalize
                // through the same shared core. Builds + applies inline (no
                // per-calc CDF cache on the alt path; the live slider rebuilds in
                // RepaintWithAdaptive). Non-escape-time alts skip HE entirely.
                else if (equalizer == null && ViewState.HistogramEq > 0
                    && altCalc is FracturingFog.Interefaces.ISupportsHistogramEq heAltCalc
                    && heAltCalc.BuildHistogramCdf(out double[]? altCdf, out int altBins, out int altSrc))
                {
                    heAltCalc.ApplyHistogramEqualizationWithCdf(
                        altCdf!, altBins, altSrc, ViewState.HistogramEq / 100.0);
                }

                // #102 — stash the active 2D height field (smooth iteration
                // count) so UploadProcessedBuffer can add heightfield relief on
                // top of the themed colour. Only escape-time 2D calculators
                // expose one; raymarchers / IFS / Apollonian / etc. leave it
                // invalid so relief is skipped for them.
                //
                // Capture a STABLE COPY on the base frame only (TaaSampleIndex 0,
                // final full-res progressive stage). TAA continuation samples
                // jitter the camera sub-pixel and overwrite the calc's
                // SmoothBuffer each pass; without a locked base height the relief
                // gradient + specular recompute on every jittered height and the
                // detail areas visibly sparkle for several seconds. Locking the
                // height keeps the relief pattern fixed while the colour
                // accumulates underneath — no jitter, same settled result.
                //
                // #1332 — with relief off there is nothing to stash for: every
                // reader of the field checks Relief2DEnabled, and turning relief on
                // re-renders. Skipping it keeps a deferred GPU frame's smooth and
                // distance on the GPU.
                if (job.ProgressiveStage == 0 && !ViewState.FractalParameters.Relief2DEnabled)
                {
                    _reliefValid = false;
                }
                else if (job.ProgressiveStage == 0)
                {
                    // Any escape-time 2D calculator exposes its height field via
                    // IHeightFieldSource — Mandelbrot, the EscapeTimeCalculator
                    // family, AND the CalcGen-generated calculators (generated
                    // Tricorn / Burning Ship / MandelbrotZ*). Raymarchers, IFS,
                    // Apollonian etc. don't implement it → relief skipped.
                    float[]? srcH; int hw, hh;
                    if (useAlt)
                    {
                        srcH = (altCalc as Interefaces.IHeightFieldSource)?.SmoothBuffer;
                        hw = altCalc!.Width; hh = altCalc.Height;
                    }
                    else
                    {
                        srcH = (calc as Interefaces.IHeightFieldSource)?.SmoothBuffer;
                        hw = calc.Width; hh = calc.Height;
                    }

                    if (srcH == null)
                    {
                        _reliefValid = false;
                    }
                    else if (job.TaaSampleIndex == 0)
                    {
                        // #143 / #328 — compute the height field at a resolution
                        // floor (independent of the window size) so a small window
                        // renders the same smooth terrain as a maximized one. Works
                        // for every supersamplable 2D height-field type (Mandelbrot
                        // + the alt escape-time / Newton / Halley / Apollonian
                        // families); TryCaptureHiResReliefField returns false for
                        // the rest, and for the knob-off / window-≥-floor / cancelled
                        // cases — all of which fall back to the display-res
                        // SmoothBuffer below.
                        var rp = ViewState.FractalParameters;
                        // S11 (#592) — the hi-res field twin now fills the orbit-trap field
                        // too (runs the orbit theme on the twin, CPU-forced), so trap / blend
                        // sources also get the hi-res floor; the display-res fallback below
                        // still builds the effective field for the non-hi-res cases.
                        if (rp.Relief2DEnabled && rp.Relief2DRaymarch
                            && rp.Relief2DHiResField
                            && TryCaptureHiResReliefField(ViewState.FractalType, rp, hw, hh, token))
                        {
                            // _reliefHeight / _reliefW / _reliefH / _reliefValid
                            // set inside on success.
                        }
                        else
                        {
                            int hn = hw * hh;
                            if (_reliefHeight == null || _reliefHeight.Length < hn)
                                _reliefHeight = new float[hn];
                            // S11 (#592) — build the height field from the chosen source
                            // (smooth / orbit-trap min-distance / blend). Trap = the
                            // Mandelbrot calc's TrapBuffer (empty for non-Mandelbrot or a
                            // non-orbit theme → smooth fallback inside Build).
                            // #592 / #726 — orbit-trap height comes from any ITrapFieldSource
                            // (Mandelbrot on the native path, User Equation / DSL on the alt
                            // path); Build ignores it for the smooth source / empty trap.
                            float[]? trap = useAlt
                                ? (altCalc as Interefaces.ITrapFieldSource)?.TrapBuffer
                                : (calc as Interefaces.ITrapFieldSource)?.TrapBuffer;
                            var eff = FracturingFog.Rendering.Lighting.ReliefHeightField.For(
                                useAlt ? altCalc : calc, srcH, trap, Math.Min(srcH.Length, hn), hw, hh, rp, out var limits);
                            PublishPhysicalLimits(ViewState.FractalType, rp, limits);   // #2282
                            Array.Copy(eff, _reliefHeight, Math.Min(eff.Length, hn));
                            _reliefW = hw; _reliefH = hh; _reliefValid = true;
                        }
                    }
                    // TaaSampleIndex > 0: keep the locked base height.
                }

                NoteWarpFrame(in job);   // #523
                // #86 — newest-wins: only present this final frame if no newer
                // frame's upload has already reached the screen. A superseded
                // final still runs its bookkeeping below (status label, events,
                // TAA seed) so gates never stick — it just doesn't paint.
                double finalMs = -1;   // #1333: set when the final reached the screen
                bool finalLanded = false;   // #1757
                lock (_uploadGate)
                {
                    bool claimedF = TryClaimPresent(job.Seq);
                    finalLanded = claimedF;
                    Dbg86($"FINAL    seq={job.Seq} claimed={claimedF} lastSeq={_lastPresentedUploadSeq} " +
                          $"hp={calc.IsHighPrecisionActive} gpu={calc.LastFrameUsedGpuPerturbation} {calc.Width}x{calc.Height}");
                    if (claimedF)
                    {
                        if (useAlt)
                            UploadProcessedBuffer(altCalc!.ColorBuffer, altCalc.Width, altCalc.Height);
                        else
                            UploadProcessedBuffer(calc.ColorBuffer, calc.Width, calc.Height);
                        if (job.TaaSampleIndex == 0 && startTicks != 0)
                            finalMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                    }
                }
                // #1333 — a final frame's whole cost (calculation, MSAA, post tail,
                // upload) predicts a frame rendered without a preview stage. Timed at
                // the present, as the preview stages are.
                if (finalMs >= 0)
                    DynamicResolution.Record(useAlt ? altCalc!.Width * altCalc.Height : calc.Width * calc.Height,
                        finalMs, final: true);
                if (finalLanded)
                {
                    InteractionTrace.Mark(TraceKind.Landed, job.Seq, 0);   // #1762
                    FrameLanded?.Invoke(this, LandedArgs(in job));   // #1757 / #2328
                }
                else InteractionTrace.Mark(TraceKind.Dropped, job.Seq, (long)DropReason.FinalSuperseded);

                int curW = useAlt ? altCalc!.Width : calc.Width;
                int curH = useAlt ? altCalc!.Height : calc.Height;
                int curIter = useAlt ? altCalc!.MaxIterations : calc.MaxIterations;
                double curCx = useAlt ? altCalc!.CenterX : calc.CenterX;
                double curCy = useAlt ? altCalc!.CenterY : calc.CenterY;
                double curZoom = useAlt ? altCalc!.Zoom : calc.Zoom;

                // S-X8 (2026-06-27) — only the initial sample (TaaSampleIndex
                // == 0) updates the status bar via FrameCompleted. TAA
                // continuation samples carry a cumulative job.Sw elapsed
                // that climbs with every refinement pass, so firing per
                // sample makes the status-bar ms oscillate up and down as
                // overlapping continuations cancel and restart. PerfHud +
                // AnimationFrameUploaded still fire each sample so HUD +
                // animation gating stay accurate.
                if (job.TaaSampleIndex == 0 && IsLatestTrigger(in job))   // #1424: a superseded frame says nothing
                {
                    // Detail-depth estimate is meaningful only for the canonical
                    // Mandelbrot calculator's reference orbit; alt calcs leave +∞.
                    double maxUseful = useAlt ? double.PositiveInfinity
                                              : _calculator.MaxUsefulZoomLog10;
                    _lastGpuRoute = FrameGpuRoute(calc, altCalc, useAlt);   // #1173-M
                    // #2223 — a turned view's frame reports the view's zoom and the window,
                    // not its canvas (the menu's Zoom box reads this).
                    double infoZoomLog10 = FrameZoomLog10(curZoom);
                    if (_turnCanvas > 0 && curW == _turnCanvas && curH == _turnCanvas)
                    {
                        double tl = _turnLog10;
                        bool beyond = FracturingFog.ViewState.ZoomLog.BeyondDouble(ViewState.ZoomLog10);
                        curZoom = beyond ? ViewState.Zoom : curZoom / Math.Pow(10, tl);
                        infoZoomLog10 = beyond ? ViewState.ZoomLog10 : FrameZoomLog10(curZoom);
                        curW = _displayWidth;
                        curH = _displayHeight;
                    }
                    // #2272 — the arithmetic that ran (SP / DD-PT / QD-PT …), the calculator's own
                    // readout and the trust numbers: the calculators say them (FrameTrust.cs).
                    string? lbl = ((useAlt ? altCalc! : (object)calc) as IPrecisionLabelSource)?.LastPrecisionLabel;
                    bool hp = useAlt ? lbl != null && (lbl.StartsWith("DD") || lbl.StartsWith("QD")) : calc.IsHighPrecisionActive;
                    var fp = ViewState.FractalParameters ?? new FractalParameters();
                    var done = Describe(new RenderFrameInfo(
                        curCx, curCy, curZoom, curIter, ms, curW, curH,
                        hp, ViewState.IterLocked, ViewState.FractalType, lbl, maxUseful, _lastGpuRoute,
                        infoZoomLog10,
                        IterationsRaised: useAlt ? 0 : RaisedIterations(calc)),   // #1426
                        useAlt ? altCalc! : calc, fp,
                        approximate: Interlocked.Read(ref _temporalSettleSeq) == job.Seq);
                    NoteRun(useAlt ? altCalc! : calc, in done, fp);   // #2235
                    FrameCompleted?.Invoke(this, done);
                }

                if (ShowPerfHud) _perfStats.RecordFrame(ms);

                AnimationFrameUploaded?.Invoke(this, EventArgs.Empty);

                // Wave 2.7 — once the user-visible frame is up, queue the next
                // TAA continuation if the view is still settled. Bounded(1)
                // queue means a fresh Trigger from input simply replaces our
                // continuation before it runs. Skipped for alt calcs (TAA
                // currently restricted to the canonical Mandelbrot path).
                if (useAlt) TryScheduleTemporalSettle(in job);   // #1337
                if (useAlt && job.DeferAa) TryScheduleAaSettle(in job);   // #1760
                if (!useAlt)
                {
                    bool more = TryScheduleNextTaaSample(in job, out bool held);
                    // SM-3 (#1268) — tell the status bar the image is still
                    // refining, and when it settles. A superseded view (token
                    // cancelled / fingerprint moved) says nothing: the new
                    // Trigger owns the status bar.
                    int taaTotal = calc.Quality?.TaaMaxSamples ?? 1;
                    if (more)
                        RefineProgress?.Invoke(this, new RefineProgressInfo(_taaSampleCount, taaTotal, Done: false));
                    else if (!held && job.TaaSampleIndex > 0 && !job.Token.IsCancellationRequested && TaaFingerprintMatches(calc))
                        RefineProgress?.Invoke(this, new RefineProgressInfo(_taaSampleCount, taaTotal, Done: true));
                }
            }
        }

        // ── Resize ────────────────────────────────────────────────────────────

        // #85 / #1768 — bound on Resize's wait for the frame in flight and its upload. A wedged
        // calc must not hang the UI thread: on timeout the resize goes ahead ungated (the old
        // cancel-only behaviour, which may tear that one frame).
        private const int ResizeGateTimeoutMs = 2000;

        public void Resize(int width, int height)
        {
            if (_disposed) return;
            NotifyLookAheadChanged();   // #2198 — the cache renders at the window's size
            int w = Math.Max(1, width);
            int h = Math.Max(1, height);
            InteractionTrace.Mark(TraceKind.Resize, 0, w, h);   // #1762
            ResizeGated(w, h);
            Trigger();
        }

        // The window is dw × dh. #1768 — stop the frame in flight, then wait for it and its
        // upload (the buffer gate); a cancelled job leaves the calc thread at its next row or
        // stage check.
        private void ResizeGated(int dw, int dh)
        {
            lock (_calcLock) _calcCts?.Cancel();
            bool gated = _bufferGate.TryEnterWriteLock(ResizeGateTimeoutMs);
            if (!gated) Dbg86($"RESIZE-GATE timeout {dw}x{dh} (resize proceeds ungated)");
            try { ResizeLocked(dw, dh); }
            finally { if (gated) _bufferGate.ExitWriteLock(); }
        }

        /// <summary>#2223 — switch the calculators to the turned view's square canvas (or
        /// back to the window size) when the view's turn starts or stops applying. Runs at
        /// the head of <see cref="Trigger"/>; a caller that holds the buffer gate's read side
        /// (the calc thread) cannot take its write side, so the next Trigger switches.</summary>
        private void EnsureTurnCanvas()
        {
            int dw = _displayWidth, dh = _displayHeight;
            if (dw <= 0 || dh <= 0) return;
            int want = ViewTurn.Applies(ViewState) ? View2DRotation.CanvasSize(dw, dh) : 0;
            if (want == _turnCanvas) return;
            if (_bufferGate.IsReadLockHeld || _bufferGate.IsUpgradeableReadLockHeld) return;
            ResizeGated(dw, dh);
        }

        /// <summary>#2223 — true while the calculators render a turned view's canvas.</summary>
        public bool IsViewTurned => _turnCanvas > 0;

        private void ResizeLocked(int dw, int dh)
        {
            // #2223 — the calculators' size: the window, or a turned view's square canvas.
            _displayWidth = dw;
            _displayHeight = dh;
            int turnSide = ViewTurn.Applies(ViewState) ? View2DRotation.CanvasSize(dw, dh) : 0;
            _turnLog10 = turnSide > 0 ? View2DRotation.CanvasZoomLog10(dw, dh, turnSide) : 0.0;
            _turnCanvas = turnSide;
            int w = turnSide > 0 ? turnSide : dw;
            int h = turnSide > 0 ? turnSide : dh;
            // A Trigger that slipped in before the gate (a paced render started by the frame that
            // just landed) is for the old size: cancel it and drop it from the queue.
            lock (_calcLock) _calcCts?.Cancel();
            while (_calcQueue.TryTake(out _)) { }
            _lastUploadedBuffer = null;
            // S-X9d — kill stale full-res snapshot on resize too; old buffer
            // is sized for old dims and would fail the stale-upload size gate.
            _lastFullResBuffer = null;
            _lastFullResWidth = 0;
            _lastFullResHeight = 0;
            // S-X9g — the presented-buffer tracker and its scratch pool are
            // both sized for old dims too. Drop them so the next progressive
            // upload alloc-grows fresh.
            _lastPresentedBuffer = null;
            _lastPresentedWidth = 0;
            _lastPresentedHeight = 0;
            _uploadPreviewPool = null;
            _currentTargetWidth = w;
            _currentTargetHeight = h;
            // Buffer dimensions changing → old CDF is sized for old buffers.
            InvalidateAdaptiveCdf();
            // Wave 2.7 — sum arrays sized for old buffers too.
            InvalidateTaa();
            _taaAcc = null;

            lock (_d3dGate)
            {
                _renderer.Resize(dw, dh);   // #2223: the window, not a turned view's canvas
                // Present once so the new back-buffer dimensions become
                // visible immediately even before the next calc finishes.
                long presT0 = InteractionTrace.Enabled ? InteractionTrace.Now() : 0;   // #1762
                _renderer.Render();
                if (presT0 != 0) InteractionTrace.Mark(TraceKind.Present, -1, InteractionTrace.MicrosSince(presT0), PresentStageResize);
            }
            // The frame in flight was cancelled and has left its write region, and its upload is
            // done: Resize holds the buffer gate (#1768), which replaced DrainCalc here. (The calc
            // thread may sit at the gate with _calcIdle reset, so waiting for idle would stall.)
            _calculator.Resize(w, h);
            // Wave 2.5 — keep progressive sidecars in sync with main surface.
            for (int level = 1; level <= DynamicResolution.MaxLevel; level++)
            {
                if (_previewCalcs[level] is not { } pc) continue;
                var (pw0, ph0) = DynamicResolution.PreviewDims(w, h, level);
                pc.Resize(pw0, ph0);
            }
            // #1772 — only the alt calculators made so far; one made from here on starts at w×h.
            IFractalCalculator[] made;
            lock (_lazyCalcGate) { _lazyCalcW = w; _lazyCalcH = h; made = _createdCalcs.ToArray(); }
            foreach (var c in made) c.Resize(w, h);

            ApplyView();
        }

        // ── Repaint ───────────────────────────────────────────────────────────

        public void RepaintWithPostFx()
        {
            if (_disposed) return;
            NotifyLookAheadChanged();   // #2198
            IFractalCalculator? alt = SelectAltCalculator(ViewState.FractalType);
            if (alt != null)
                UploadProcessedBuffer(alt.ColorBuffer, alt.Width, alt.Height);
            else
                UploadProcessedBuffer(_calculator.ColorBuffer, _calculator.Width, _calculator.Height);
        }

        // #520 (part 3) — active far-detail boost for the settle re-render. 0 = off
        // (normal). Read on the render thread inside the relief Render wrap; set only
        // for the duration of a synchronous RenderReliefSettleUpgrade repaint.
        private double _reliefSettleFarDetailBoost;

        /// <summary>#520 (part 3) — re-render the CURRENT frame's relief at a tighter
        /// far-detail (poster-like distant detail) and present it, WITHOUT recomputing
        /// the fractal. Called by the UI on a settle (view idle). Relief-raymarch only;
        /// a no-op otherwise. Synchronous (repaint returns after present), so the boost
        /// is scoped to this one frame. <paramref name="farDetailBoost"/> is the tighter
        /// factor to apply (clamped 0.15..1); it only ever lowers the effective value.</summary>
        public void RenderReliefSettleUpgrade(double farDetailBoost)
        {
            if (_disposed) return;
            var p = ViewState.FractalParameters;
            if (!p.Relief2DEnabled || !p.Relief2DRaymarch) return;
            _reliefSettleFarDetailBoost = Math.Clamp(farDetailBoost, 0.15, 1.0);
            try { RepaintWithPostFx(); }
            finally { _reliefSettleFarDetailBoost = 0.0; }
        }

        /// <summary>S3 click-to-focus (#400) — read the relief oblique-raymarch's
        /// camera-to-surface distance at a client pixel. Read-only: mirrors the live
        /// raymarch's albedo (<see cref="MandelbrotCalculator.ColorBuffer"/>) + field
        /// (<c>_reliefHeight</c> at <c>_reliefW×_reliefH</c>, the same hi-res field the
        /// screen uses) and traces the depth AOV via
        /// <see cref="FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.FocusDistanceAtPixel"/>.
        /// Returns false + 0 when the raymarch is off, no field is ready, or the point
        /// is sky / off-frame.</summary>
        public bool TryPickReliefDofFocus(int clientX, int clientY, int clientWidth, int clientHeight,
                                          out double focusDistance)
        {
            focusDistance = 0.0;
            if (_disposed) return false;

            var p = ViewState.FractalParameters;
            if (!p.Relief2DEnabled || !p.Relief2DRaymarch) return false;
            if (!_reliefValid || _reliefHeight == null) return false;
            if (clientWidth <= 0 || clientHeight <= 0) return false;

            uint[] albedo = _calculator.ColorBuffer;
            int w = _calculator.Width, h = _calculator.Height;
            if (w <= 2 || h <= 2 || albedo.Length < (long)w * h) return false;

            // Raymarch field-fit gate (mirror ApplyCachedRelief): the field is sampled
            // by normalised coords, so a hi-res _reliefW×_reliefH field is fine.
            if (_reliefW <= 2 || _reliefH <= 2 || _reliefHeight.Length < (long)_reliefW * _reliefH)
                return false;

            // Client point → render pixel. Clamp to the frame so an edge click still
            // resolves to a valid pixel.
            int px = (int)Math.Round((clientX + 0.5) * w / clientWidth - 0.5);
            int py = (int)Math.Round((clientY + 0.5) * h / clientHeight - 0.5);
            px = Math.Clamp(px, 0, w - 1);
            py = Math.Clamp(py, 0, h - 1);

            // Copy the albedo defensively — the calc thread owns ColorBuffer and may
            // overwrite it mid-trace. Field is only read; the raymarch never mutates it.
            var albedoCopy = new uint[(long)w * h];
            Array.Copy(albedo, albedoCopy, albedoCopy.Length);

            double d = FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.FocusDistanceAtPixel(
                albedoCopy, _reliefHeight, w, h, _reliefW, _reliefH, p, px, py);
            if (d <= FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.NoFocus) return false;

            focusDistance = d;
            return true;
        }

        /// <summary>#1026 "Lock current height" — measure the ground level and
        /// normalisation reference the live relief raymarch is using on the current
        /// field (<c>_reliefHeight</c> at <c>_reliefW×_reliefH</c>, the field the screen
        /// renders from), under the current height mode. Feeding them back as
        /// Relief2DHeightBaseline / Relief2DHeightRef in Fixed mode keeps the frame
        /// as it is while freezing the height. False when the raymarch is off or no
        /// field is ready.</summary>
        public bool TryMeasureReliefHeight(out double baseline, out double reference)
        {
            baseline = 0.0; reference = 0.0;
            if (_disposed) return false;
            var p = ViewState.FractalParameters;
            if (!p.Relief2DEnabled || !p.Relief2DRaymarch) return false;
            float[]? field = _reliefHeight;
            int fw = _reliefW, fh = _reliefH;
            if (!_reliefValid || field == null || fw <= 2 || fh <= 2 || field.Length < (long)fw * fh)
                return false;

            // Copy defensively — the calc thread refills the field for the next frame.
            var copy = new float[(long)fw * fh];
            Array.Copy(field, copy, copy.Length);
            var m = FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.MeasureHeightNormalization(
                copy, fw, fh, p, _calculator.Width, _calculator.Height, ReliefFieldIsDisplayRes);
            if (m is not { } r) return false;
            baseline = r.Baseline; reference = r.Reference;
            return true;
        }

        /// <summary>Set (or clear with null) the rubber-band rectangle drawn
        /// on top of the current frame while the user is right-drag-selecting
        /// a zoom region in 2D. Re-uploads the most recently completed frame
        /// with the rect composited on top — no recompute, so the preview
        /// stays smooth during the drag.</summary>
        public void SetSelectionBox(int? x, int? y, int? w, int? h, int clientWidth = 0, int clientHeight = 0)
        {
            if (_disposed) return;
            (int X, int Y, int W, int H)? box = null;
            if (x is int bx && y is int by && w is int bw && h is int bh)
            {
                // #2468: from the pixels of a view that shows the frame fitted to those of the frame.
                static int To(int v, int from, int to) => from > 0 && to > 0 && from != to ? (int)Math.Round((double)v * to / from) : v;
                int dw = _displayWidth, dh = _displayHeight;
                int x0 = To(bx, clientWidth, dw), y0 = To(by, clientHeight, dh);
                box = (x0, y0, To(bx + bw, clientWidth, dw) - x0, To(by + bh, clientHeight, dh) - y0);
            }
            bool resume;
            FrameJob held;
            lock (_selBoxLock)
            {
                _selectionBox = box;
                _selBoxRequestUploads = Interlocked.Read(ref _overlayUploads);
                _selBoxRepaintPending = true;
                if (_selBoxThread == null)
                {
                    _selBoxThread = new Thread(SelectionBoxRepaintLoop)
                    {
                        IsBackground = true,
                        Name = "FF selection-box repaint",
                    };
                    _selBoxThread.Start();
                }
                // #1269 — releasing the box resumes a held TAA continuation.
                resume = box == null && _taaHeld;
                held = _taaHeldJob;
                if (resume) { _taaHeld = false; _taaHeldJob = default; }
            }
            _selBoxSignal.Set();
            if (resume) TryScheduleNextTaaSample(in held, out _);
        }

        /// <summary>#1438 — draw a rectangle (render pixels) over the shown view, or clear it with
        /// null. It belongs to that view: a pan, zoom, turn or type change drops it.</summary>
        public void SetMarkerBox((int X, int Y, int W, int H)? box)
        {
            if (_disposed) return;
            lock (_selBoxLock)
            {
                if (box == null && _markerBox == null) return;
                _markerBox = box;
                _markerView = MarkerViewNow();
            }
            RequestOverlayRepaint();
        }

        /// <summary>#1438 — the marker rectangle while it applies to the current view, else null.</summary>
        public (int X, int Y, int W, int H)? MarkerBox
        {
            get
            {
                lock (_selBoxLock)
                {
                    if (_markerBox != null && _markerView != MarkerViewNow()) _markerBox = null;
                    return _markerBox;
                }
            }
        }

        // Every limb (and the exact centre): a pan at a deep zoom moves only the low digits.
        private MarkerView MarkerViewNow()
            => new(ViewState.GetCenter(), ViewState.CenterExact, ViewState.ZoomLog10, ViewState.ViewRotationDeg, ViewState.FractalType,
                   _displayWidth, _displayHeight);

        /// <summary>#1269 — true while a selection box is on screen.</summary>
        public bool SelectionBoxActive { get { lock (_selBoxLock) return _selectionBox.HasValue; } }

        // #1269 — the outline repaint worker (see _selBoxLock). Off the UI thread,
        // so a deep GPU frame holding the D3D gate delays the outline but never
        // freezes input; only the newest box is painted.
        private void SelectionBoxRepaintLoop()
        {
            while (true)
            {
                _selBoxSignal.WaitOne();
                if (_disposed) return;
                long since;
                lock (_selBoxLock)
                {
                    if (!_selBoxRepaintPending) continue;
                    _selBoxRepaintPending = false;
                    since = _selBoxRequestUploads;
                }
                try
                {
                    lock (_uploadGate)
                    {
                        // An upload since the request already composited the
                        // current box (or its absence) — e.g. the new view's first
                        // frame after a box-zoom. Repainting the older frame now
                        // would paint over it.
                        if (Interlocked.Read(ref _overlayUploads) != since) continue;
                        if (_disposed) return;
                        // S-X9e (2026-06-27) — composite over the last-known-good
                        // frame, not over calc.ColorBuffer. At deep zoom the active
                        // calc holds a partial buffer (mid-render rows / cancelled
                        // state); reading it for the selection-box repaint stamped
                        // partial-render artifacts that compounded as the user
                        // dragged. Prefer the cached full-res snapshot; fall back to
                        // RepaintWithPostFx when we don't have one yet (first-frame
                        // edge case).
                        RepaintWithSelectionBox();
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[FractalRenderHost] Selection-box repaint failed: {ex.Message}");
                }
            }
        }

        private void RepaintWithSelectionBox()
        {
            uint[]? srcBuf;
            int srcW, srcH;
            lock (_uploadGate)
            {
                if (_lastFullResBuffer != null
                    && _lastFullResWidth == _displayWidth      // #2223: an uploaded frame is window-sized
                    && _lastFullResHeight == _displayHeight)
                {
                    srcBuf = _lastFullResBuffer;
                    srcW = _lastFullResWidth;
                    srcH = _lastFullResHeight;
                }
                else
                {
                    srcBuf = null;
                    srcW = srcH = 0;
                }
            }
            if (srcBuf != null)
                // srcBuf is _lastFullResBuffer — a snapshot with post-FX
                // already baked in. Flag it so UploadProcessedBuffer does NOT
                // re-apply brightness/contrast/gamma (which would compound on
                // every selection-box repaint, e.g. repeated right-clicks).
                UploadProcessedBuffer(srcBuf, srcW, srcH, srcAlreadyProcessed: true);
            else
                RepaintWithPostFx();
        }

        /// <summary>
        /// Re-apply Adaptive (histogram equalization) at the current
        /// <see cref="FractalViewState.HistogramEq"/> strength using the
        /// cached SmoothBuffer/IterationBuffer — no recompute — then upload.
        /// Mandelbrot only; alt calculators fall through to
        /// <see cref="RepaintWithPostFx"/>. Used by the live Adaptive slider
        /// so it updates the image with the same latency as Brightness /
        /// Contrast instead of triggering a full Calculate().
        /// </summary>
        public void RepaintWithAdaptive()
        {
            if (_disposed) return;
            NotifyLookAheadChanged();   // #2198
            DropWarpRest();   // #523
            IFractalCalculator? alt = SelectAltCalculator(ViewState.FractalType);
            // #1381 — the cached buffers hold one sample (the last jittered one of a
            // supersampled / TAA frame), so this cheap recolour can't keep the AA.
            // Show it now for the slider's latency, stop the TAA chain (its samples
            // were equalised at the old strength) and settle with a full render.
            if (ColourIsAveraged(alt))
            {
                InvalidateTaa();
                ArmColorSettle();
            }
            if (alt is not (null or FracturingFog.Interefaces.ISupportsHistogramEq))
            {
                RepaintWithPostFx();
                return;
            }
            RecolourFromBuffers(alt);
            UploadProcessedBuffer(alt?.ColorBuffer ?? _calculator.ColorBuffer, alt?.Width ?? _calculator.Width, alt?.Height ?? _calculator.Height);
        }

        // The finished frame's colours again from its cached buffers, with the view's adaptive
        // contrast and 2D SSAO. alt: null (Mandelbrot) or an ISupportsHistogramEq calculator.
        private void RecolourFromBuffers(IFractalCalculator? alt)
        {
            if (alt != null)
            {
                // #145 — escape-time alt calculators recolor live from their
                // cached smooth buffers at the new strength (strength 0 recolors
                // to the plain linear mapping). No recompute; builds the CDF each
                // tick (no per-calc CDF cache on the alt path).
                if (alt is FracturingFog.Interefaces.ISupportsHistogramEq heAlt)
                    heAlt.ApplyHistogramEqualization(Math.Clamp(ViewState.HistogramEq / 100.0, 0.0, 1.0));
                return;
            }

            double strength = Math.Clamp(ViewState.HistogramEq / 100.0, 0.0, 1.0);
            if (strength > 0.0)
            {
                // Fast path: a CDF was cached at the end of the last
                // Calculate. Sweep / live-drag only changes `strength`, not
                // the pixel data, so we skip the serial histogram build and
                // the per-tick array allocations and just re-apply with the
                // current strength. This is what makes the adaptive sweep
                // smooth at deep zoom — previously every tick paid for a
                // fresh build that competed with the calc threadpool.
                double[]? cdfSnap;
                int binsSnap, srcMaxIterSnap;
                bool valid;
                lock (_adaptiveCdfLock)
                {
                    valid = _adaptiveCdfValid;
                    cdfSnap = _cachedAdaptiveCdf;
                    binsSnap = _cachedAdaptiveBins;
                    srcMaxIterSnap = _cachedAdaptiveSourceMaxIter;
                }
                if (valid && cdfSnap != null)
                {
                    _calculator.ApplyHistogramEqualizationWithCdf(cdfSnap, binsSnap, srcMaxIterSnap, strength);
                }
                else
                {
                    // First tick after Calculate (or buffers still fresh from
                    // pre-cache codepaths): pay for one build, then cache it.
                    if (_calculator.BuildHistogramCdf(out double[]? cdf, out int bins, out int srcMaxIter))
                    {
                        lock (_adaptiveCdfLock)
                        {
                            _cachedAdaptiveCdf = cdf;
                            _cachedAdaptiveBins = bins;
                            _cachedAdaptiveSourceMaxIter = srcMaxIter;
                            _adaptiveCdfValid = true;
                        }
                        _calculator.ApplyHistogramEqualizationWithCdf(cdf!, bins, srcMaxIter, strength);
                    }
                    else
                    {
                        _calculator.ApplyBandDitherRecolor(0.0);
                    }
                }
            }
            else
            {
                _calculator.ApplyBandDitherRecolor(0.0);
            }
            RecolorSsao2D();   // #1816
        }

        // #1816 — the flat view's 2D SSAO on the canonical Mandelbrot buffer after a cheap
        // recolour (adaptive contrast, a theme change, the slideshow fade target). A full
        // frame runs it after the AA and adaptive contrast; a recolour rewrites the colour
        // from the cached buffers, which dropped it until the next full render (for good at
        // Standard quality, which arms no settle render).
        private void RecolorSsao2D()
            => FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplySsao2D(_calculator, ViewState?.FractalParameters);

        /// <summary>
        /// Replace the active colour map and re-colourise the CURRENT frame so the
        /// change is visible immediately. Mandelbrot takes the cheap path
        /// (RecolorFromBuffers via <c>ApplyBandDitherRecolor(0)</c> — no recompute);
        /// alt calculators have no cheap recolor, so they fall back to a full
        /// <see cref="Trigger"/>. Replaces the old "set ColorMap + RepaintWithPostFx"
        /// path that re-uploaded the stale (old-map) buffer, so themes only took
        /// effect on the next pan/zoom.
        /// </summary>
        public void ApplyColorMap(IColorMap map)
        {
            if (_disposed || map == null) return;
            NotifyLookAheadChanged();   // #2198
            ColorMap = map; // propagate to every calculator + raise ColorMapChanged
            DropWarpRest();   // #523

            // The cheap Mandelbrot recolor path reads only the cached
            // Smooth/Distance/Iter/Normal/FinalZ/Final-dz buffers. Themes that
            // pull data the cached buffers don't carry can't be drawn from
            // them — they need a fresh Calculate:
            //   • IOrbitAwareColorMap     — needs per-iteration z samples
            //     (orbit traps, stripe / TIA, Lyapunov, Gaussian-integer,
            //     curvature, exponential smoothing).
            //   • IInteriorAwareColorMap  — needs Brent cycle-detection pass
            //     (Cycle Period, Multiplier |λ|, Atom Domains, Interior
            //     Argument, Fake DE).
            //   • IPostProcessColorMap    — needs the post-pass over the full
            //     framebuffer (Emboss Pump, Ambient Occlusion, Soft Shadow,
            //     Entropy themes); a recolor would skip it.
            // Without this, picking one of those themes only takes effect on
            // the next pan/zoom (visible bug: image stays the previous theme
            // until the user nudges the view).
            bool needsFullRender = NeedsFullRender(map);

            IFractalCalculator? altCalc = SelectAltCalculator(ViewState.FractalType);

            if (!needsFullRender && altCalc == null)
            {
                // Mandelbrot fast path — recolour from cached buffers. This is
                // cheap (keeps a slider drag responsive) but skips the MSAA /
                // TAA / SSAO / histogram-eq passes a full render runs, so band
                // edges show un-anti-aliased speckle. Arm the settle debounce:
                // when edits stop, ColorSettleTick fires a full Trigger() so the
                // final frame matches post-navigate quality (#96 follow-up).
                _calculator.ApplyBandDitherRecolor(0.0);
                RecolorSsao2D();   // #1816
                UploadProcessedBuffer(_calculator.ColorBuffer, _calculator.Width, _calculator.Height);
                ArmColorSettle();
            }
            else if (!needsFullRender && altCalc is ISupportsCheapRecolor recolorAlt)
            {
                // #194 — alt calculator with a cheap recolor path (Buddhabrot
                // family): recomposite from cached intermediates instead of
                // re-running Calculate(). For a Monte Carlo density plot the
                // sample pass dominates, so this turns a theme change from a
                // full re-sample (seconds) into a composite (milliseconds). The
                // recolour IS the same composite a full render would produce, so
                // no settle debounce is needed. ColorMap was already propagated
                // to the alt calculator above.
                DisarmColorSettle();
                recolorAlt.Recolor();
                UploadProcessedBuffer(altCalc.ColorBuffer, altCalc.Width, altCalc.Height);
            }
            else
            {
                // Alt calculator with no cheap path OR theme needs data not in
                // the cached buffers: this already IS the full render, so cancel
                // any pending settle.
                DisarmColorSettle();
                Trigger();
            }
        }

        // Does the theme read data the cached buffers do not carry (see ApplyColorMap)?
        private static bool NeedsFullRender(IColorMap map)
            => map is IOrbitAwareColorMap or IInteriorAwareColorMap or IPostProcessColorMap;

        /// <summary>
        /// (Re)start the color-settle debounce. Each cheap recolor pushes the
        /// full-render fire-time out by <see cref="ColorSettleDelayMs"/>, so a
        /// burst of live editor edits collapses into one full Trigger() after
        /// the user goes quiet.
        /// </summary>
        private void ArmColorSettle()
        {
            if (_disposed) return;
            try
            {
                _colorSettleTimer?.Change(
                    ColorSettleDelayMs, System.Threading.Timeout.Infinite);
            }
            catch (ObjectDisposedException) { /* racing Dispose — ignore. */ }
        }

        /// <summary>Cancel a pending color-settle full render (edits took the
        /// full-render branch, or the host is tearing down).</summary>
        private void DisarmColorSettle()
        {
            try
            {
                _colorSettleTimer?.Change(
                    System.Threading.Timeout.Infinite,
                    System.Threading.Timeout.Infinite);
            }
            catch (ObjectDisposedException) { /* racing Dispose — ignore. */ }
        }

        private void ColorSettleTick(object? _)
        {
            if (_disposed) return;
            // Edits have gone quiet — promote the cheap recolor to a full,
            // quality-complete render (MSAA / TAA / SSAO / histogram-eq).
            try { Trigger(); }
            catch (ObjectDisposedException) { /* racing Dispose — ignore. */ }
        }

        /// <summary>
        /// Set the active colour map and recolour the current frame into a
        /// returned BGRA copy WITHOUT presenting. Mandelbrot fast path only —
        /// returns null for alt calculators (no cheap recolor) so the caller can
        /// fall back to a hard cut. The live colour map is updated so the
        /// post-fade state is consistent. Used by the slideshow theme cross-fade.
        /// </summary>
        /// <summary>Roadmap S10-LW.1 (#690) — snapshot the active view's per-pixel smooth
        /// iteration field for the palette tool's view-parameter service. Copies the live
        /// Mandelbrot calculator's <see cref="IHeightFieldSource.SmoothBuffer"/> (in-set
        /// pixels read 0), its <c>MaxIterations</c>, and its dimensions. Returns false
        /// when the active view is not a 2D Mandelbrot escape-time view, or nothing has
        /// been computed yet — a first-cut scope (escape-time alts / relief can extend it).
        /// The buffer is copied so the caller never races the render thread's next frame.</summary>
        public bool TryGetActiveSmoothField(out float[] smooth, out int maxIterations, out int width, out int height)
        {
            smooth = System.Array.Empty<float>();
            maxIterations = 0;
            width = 0;
            height = 0;
            if (_disposed) return false;
            if (ViewState.FractalType != FractalType.Mandelbrot) return false;
            if (_calculator is not IHeightFieldSource hfs) return false;

            int w = _calculator.Width, h = _calculator.Height;
            if (w <= 0 || h <= 0) return false;
            var field = hfs.SmoothBuffer;
            if (field is null || field.Length < w * h) return false;

            var copy = new float[w * h];
            System.Array.Copy(field, copy, copy.Length);
            smooth = copy;
            maxIterations = _calculator.MaxIterations;
            width = w;
            height = h;
            return true;
        }

        public uint[]? RecolorActiveToBuffer(IColorMap map)
            => RecolorActiveToBuffer(map, _currentTargetWidth, _currentTargetHeight);

        /// <summary>
        /// Overload that pins the recolor to caller-supplied dimensions.
        /// Used by the slideshow theme cross-fade: the engine snapshots the
        /// live frame at <c>(w, h)</c>, and the returned buffer must match
        /// those dims for <c>FadeAsync</c> to interpolate against the
        /// snapshot. Mismatched lengths skipped the fade entirely (hard
        /// cut) — passing the snapshot dims here forces consistency.
        /// </summary>
        public uint[]? RecolorActiveToBuffer(IColorMap map, int w, int h)
        {
            if (_disposed || map == null) return null;
            if (w <= 0 || h <= 0) return null;
            ColorMap = map;
            DropWarpRest();   // #523
            // #2223 — a turned view's buffers are its square canvas, not a frame: no
            // offscreen recolour (callers hard-cut; the live frame shows the new map).
            if (_turnCanvas > 0) return null;
            IFractalCalculator? alt = SelectAltCalculator(ViewState.FractalType);
            // Same gate as ApplyColorMap: themes that need data the cached
            // buffers don't carry (orbit/interior/post-process) can't be drawn
            // by the cheap Mandelbrot recolor — they need a fresh Calculate.
            bool needsFullRender = NeedsFullRender(map);
            if (alt != null)
            {
                // Alt calculators have no cheap recolor — recompute into the
                // alt's ColorBuffer with the new map. Live state already
                // reflects the new ColorMap; this fills the post-fade target
                // so the caller can cross-fade against the snapshot of the
                // old frame.
                //
                // Cancel any queued or in-flight ordinary calc first so it
                // can't race our synchronous Calculate on the same alt
                // instance (mirrors RenderRegionToBuffer). And force alt
                // back to the current surface dims — without this, a race
                // with a still-in-flight calc that resized the buffer mid-
                // recolor produces a tiny altCopy. The slideshow then runs
                // RepaintWithPostFx at the alt's (now-stale) Width/Height,
                // uploads a sub-surface buffer, the swap chain stretches
                // it 2-8× to fill, and the watermark — drawn at fixed
                // 14pt into that small buffer — appears huge on screen.
                lock (_calcLock) _calcCts?.Cancel();
                while (_calcQueue.TryTake(out _)) { }

                if (alt.Width != w || alt.Height != h) alt.Resize(w, h);

                SyncAltStateFromMandel(alt);
                alt.Calculate(System.Threading.CancellationToken.None);
                // #145 — bake Adaptive HE into the alt cross-fade target too, so
                // an escape-time fractal's slideshow theme fade interpolates
                // between two HE-applied buffers (mirrors the Mandelbrot bake
                // below). Non-escape-time alts skip it.
                if (ViewState.HistogramEq > 0
                    && alt is FracturingFog.Interefaces.ISupportsHistogramEq heAlt)
                    heAlt.ApplyHistogramEqualization(ViewState.HistogramEq / 100.0);
                var altSrc = alt.ColorBuffer;
                int n = w * h;
                var altCopy = new uint[n];
                Array.Copy(altSrc, altCopy, Math.Min(altSrc.Length, n));
                PaletteWarp.Turn(altCopy, n, map, ViewState.FractalType, ViewState.FractalParameters);   // #523
                return ApplyCachedRelief(altCopy, w, h);
            }
            if (needsFullRender)
            {
                if (_calculator.Width != w || _calculator.Height != h) _calculator.Resize(w, h);
                _calculator.Calculate(System.Threading.CancellationToken.None);
            }
            else
            {
                _calculator.ApplyBandDitherRecolor(0.0);
            }

            // Wave 3.7 — bake Adaptive HE into the recolor target so the
            // slideshow cross-fade interpolates between two HE-applied
            // buffers (snapshot source has HE; without this the target was
            // pre-HE and the fade ended in a pre-HE state that the post-
            // fade `RepaintWithPostFx` then snapped onto, producing the
            // visible "HE pops on" jump at fade end). Mirrors the calc-
            // completion HE step at the top of UploadCompletedFrame.
            if (ViewState.HistogramEq > 0
                && _calculator.BuildHistogramCdf(out double[]? cdf, out int bins, out int srcMaxIter))
            {
                _calculator.ApplyHistogramEqualizationWithCdf(
                    cdf!, bins, srcMaxIter, ViewState.HistogramEq / 100.0);
            }
            RecolorSsao2D();   // #1816 — the fade target as the committed frame shows it

            var src = _calculator.ColorBuffer;
            int mn = w * h;
            var copy = new uint[mn];
            Array.Copy(src, copy, Math.Min(src.Length, mn));
            PaletteWarp.Turn(copy, mn, map, ViewState.FractalType, ViewState.FractalParameters);   // #523
            return ApplyCachedRelief(copy, w, h);
        }

        // Reapply the cached heightfield relief to an off-screen recolor buffer
        // (slideshow theme cross-fade target). The live upload path adds relief
        // in UploadProcessedBuffer; standalone buffers returned to the slideshow
        // skipped it, so a theme fade WITHIN a relief region blended a FLAT
        // recolor and popped the 3D relief back on commit. Uses the stable height
        // field captured on the region's base frame (_reliefHeight) — the view is
        // unchanged across a theme-only fade, so the cached field still matches.
        // CPU raymarch oracle (the GPU relief kernel is thread-affine to the calc
        // thread; this runs on the slideshow's background thread → pass null).
        // Returns the input unchanged when relief is off or the field mis-fits.
        private uint[] ApplyCachedRelief(uint[] buf, int w, int h)
        {
            var rp = ViewState.FractalParameters;
            if (!rp.Relief2DEnabled || !_reliefValid || _reliefHeight == null) return buf;
            int n = w * h;
            if (buf.Length < n) return buf;
            bool raymarch = rp.Relief2DRaymarch;
            // Mirror UploadProcessedBuffer's field-fit gate: the raymarch samples
            // the field by normalised coords (field may be hi-res, dims _reliefW×
            // _reliefH), the Phase 1 hillshade is screen-space (field must match w×h).
            bool fieldOk = raymarch
                ? (_reliefW > 0 && _reliefH > 0 && _reliefHeight.Length >= _reliefW * _reliefH)
                : (_reliefW == w && _reliefH == h && _reliefHeight.Length >= n);
            if (!fieldOk) return buf;
            var dst = new uint[n];
            if (raymarch)
            {
                BakeReliefVolumePalette(rp);
                // S4 (#389) — guided À-Trous denoise on the render's own float
                // normal/depth AOVs. aov is null unless the denoise is on, so this
                // is byte-identical by default (Render keeps its GPU fast path).
                var aov = FracturingFog.Imaging.ReliefDenoisePass.MakeCapture(rp, w, h);
                FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.Render(
                    buf, _reliefHeight, w, h, _reliefW, _reliefH, rp, dst, out _, null, aov,
                    displayResField: ReliefFieldIsDisplayRes);
                FracturingFog.Imaging.ReliefDenoisePass.Apply(dst, aov, w, h, rp);
            }
            else
                FracturingFog.Rendering.Lighting.HeightfieldRelief2D.Apply(
                    buf, dst, _reliefHeight, w, h, rp);
            return dst;
        }

        // #185 (slice D) — bake the active 3D color theme's gradient into the
        // transient VolumePalette LUT on the relief params' Lighting so the
        // volumetric in-scatter can be hue-remapped through the same ramp as the
        // surface. The 8 3D-fractal calculators bake this in their own Calculate;
        // the relief path never runs a fractal calculator, so the host bakes it
        // here from the active color map. No-op (clears the LUT) unless
        // VolumePaletteStrength > 0; the LUT is runtime-only (never serialized),
        // so writing it back onto the shared params is a harmless transient.
        private void BakeReliefVolumePalette(FractalParameters p)
        {
            var fx = p.Lighting;
            FracturingFog.Rendering.Lighting.VolumePaletteBaker.Bake(ref fx, _calculator.ColorMap);
            p.Lighting = fx;
        }

        // ── Internals ─────────────────────────────────────────────────────────

        /// <summary>Install a hot-loaded calculator. While set it overrides
        /// the static UserEquation slot only — switching the active
        /// FractalType to anything else still routes through
        /// SelectAltCalculatorByType, so the user can leave the hot-loaded
        /// equation and come back to it. Pass null to clear and revert to
        /// the static alt-calc table. Caller takes the lifetime — the host
        /// doesn't dispose what it doesn't own.</summary>
        public void SetDynamicAltCalculator(IFractalCalculator? alt)
        {
            NotifyLookAheadChanged();   // #2198
            _dynamicAltCalculator = alt;
            if (alt != null)
            {
                alt.Resize(_calculator.Width, _calculator.Height);
                alt.ColorMap = _calculator.ColorMap;
            }
            // #738 — installing / dropping a Compile & Load hot-load flips which calc the
            // relief height field is captured from (compiled hot-load ↔ interpreted twin /
            // display calc), but the relief sidecars are keyed only by FractalType
            // (UserEquation both ways) and _reliefHeight/_reliefValid persist — so a stale
            // twin + stale captured field survived the transition ("relief frozen / 2D
            // painted on old relief"). Invalidate so the next render rebuilds the height
            // from the current calc.
            InvalidateReliefFieldCache();
            Trigger();
        }

        /// <summary>#738 — drop the captured relief height + the cached relief-field /
        /// preview twins so the next render rebuilds the field from scratch. Called when
        /// the active calculator identity changes under a fixed FractalType (Compile &amp;
        /// Load install / drop), which the type-keyed twin caches would otherwise miss.</summary>
        private void InvalidateReliefFieldCache()
        {
            _reliefValid = false;
            (_reliefFieldAltCalc as IDisposable)?.Dispose();
            _reliefFieldAltCalc = null;
            _reliefFieldAltType = FractalType.Mandelbrot;
            DropAltPreviewCalcs();
            _altPreviewType = (FractalType)(-1);
            // #745 — drop the hot-load hi-res twin too, so the next Compile & Load rebuilds
            // it from the new compiled type.
            (_reliefHotLoadTwin as IDisposable)?.Dispose();
            _reliefHotLoadTwin = null;
            _reliefHotLoadTwinType = null;
        }

        // Common alt-calc state sync: pull centre/zoom/iter/quality/colormap
        // from the live Mandelbrot calculator and the per-engine FractalParameters
        // off ViewState onto the given alt. Used by the main render path and by
        // RecolorActiveToBuffer (slideshow theme cross-fade). Generated calc
        // tail (CenterXLo, UsePerturbation, UseBla, etc.) is set by the caller.
        // #1906 — the Mandelbrot calculator's sixteen centre limbs, which carry the view.
        private static DeepComplex DeepCentreOf(MandelbrotCalculator c) => new(
            new OD(c.CenterX, c.CenterXLo, c.CenterX2, c.CenterX3, c.CenterX4, c.CenterX5, c.CenterX6, c.CenterX7),
            new OD(c.CenterY, c.CenterYLo, c.CenterY2, c.CenterY3, c.CenterY4, c.CenterY5, c.CenterY6, c.CenterY7));

        private void SyncAltStateFromMandel(IFractalCalculator alt)
        {
            var calc = _calculator;
            MarkLiveFrame(alt, live: false);   // #2197 — final unless a live job path marks it
            alt.CenterX       = calc.CenterX;
            alt.CenterY       = calc.CenterY;
            if (alt is IDeepCentre deep) deep.SetDeepCentre(DeepCentreOf(calc), calc.CenterExact);   // #1906
            alt.Zoom          = calc.Zoom;
            if (alt is IDeepZoom dz && FracturingFog.ViewState.ZoomLog.BeyondDouble(calc.ZoomLog10)) dz.SetZoomLog10(calc.ZoomLog10);   // #1921
            alt.MaxIterations = calc.MaxIterations;
            alt.Quality       = calc.Quality;
            alt.ColorMap      = calc.ColorMap;
            HandParametersTo(alt);
            // #1734 — the 3D math overlay depth-tests against the frame's depth.
            if (alt is IDepthAovSource depthSource) depthSource.DepthRequested = MathOverlayEnabled && ViewState.Is3D;
        }

        /// <summary>The view's <see cref="FractalParameters"/> to the calculator that renders it. #2392: the one
        /// list for the live view and live video, which had a shorter one of its own.</summary>
        private void HandParametersTo(IFractalCalculator alt)
        {
            switch (alt)
            {
                case EscapeTimeCalculator e:
                    e.FractalType = ViewState.FractalType;
                    e.FractalParameters = ViewState.FractalParameters;
                    e.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;  // #97
                    break;
                case TearDropCalculator td:
                    td.FractalParameters = ViewState.FractalParameters;
                    td.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;  // #97
                    break;
                case IFSCalculator ifs: ifs.FractalParameters = ViewState.FractalParameters; break;
                case LSystemCalculator ls: ls.FractalParameters = ViewState.FractalParameters; break;
                case AttractorCalculator a: a.FractalParameters = ViewState.FractalParameters; break;
                case BuddhaFamilyCalculator b: b.FractalParameters = ViewState.FractalParameters; break;
                case NewtonCalculator n:
                    n.FractalType = ViewState.FractalType;   // #1294 — Nova vs Newton
                    n.FractalParameters = ViewState.FractalParameters;
                    n.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;  // #830
                    break;
                case UserEquationCalculator u:
                    u.FractalParameters = ViewState.FractalParameters;
                    // #382: global interior alpha (parity with the Mandelbrot
                    // canonical path at line ~1056).
                    u.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;
                    // (Its centre limbs come through IDeepCentre above, #1906.)
                    break;
                case MandelbulbCalculator m: m.FractalParameters = ViewState.FractalParameters; break;
                case MandelboxCalculator mb: mb.FractalParameters = ViewState.FractalParameters; break;
                case AmazingOctahedronCalculator ao: ao.FractalParameters = ViewState.FractalParameters; break;   // #2229
                case KifsCalculator kf: kf.FractalParameters = ViewState.FractalParameters; break;
                case QuatJuliaCalculator qj: qj.FractalParameters = ViewState.FractalParameters; break;
                case QuatMandelbrotCalculator qm: qm.FractalParameters = ViewState.FractalParameters; break;
                case PlasmaCalculator pl: pl.FractalParameters = ViewState.FractalParameters; break;
                case AcidWarpCalculator aw: aw.FractalParameters = ViewState.FractalParameters; break;
                case ApollonianCalculator ap: ap.FractalParameters = ViewState.FractalParameters; break;
                case IndrasPearlsCalculator ip: ip.FractalParameters = ViewState.FractalParameters; break;
                case KleinianCalculator kl: kl.FractalParameters = ViewState.FractalParameters; break;
                case MirrorSpheresCalculator ms: ms.FractalParameters = ViewState.FractalParameters; break;
                case BicomplexMandelbrotCalculator bc: bc.FractalParameters = ViewState.FractalParameters; break;
                case CoquaternionMandelbrotCalculator cq: cq.FractalParameters = ViewState.FractalParameters; break;
                case DualOrbitVolumeCalculator dv: dv.FractalParameters = ViewState.FractalParameters; break;
                case DlaCalculator dl: dl.FractalParameters = ViewState.FractalParameters; break;
                case RandomTileCalculator rt: rt.FractalParameters = ViewState.FractalParameters; break;
                case ChaoticBilliardCalculator cb: cb.FractalParameters = ViewState.FractalParameters; break;
                case BilliardRaysCalculator br: br.FractalParameters = ViewState.FractalParameters; break;
                case BlackHoleShadowCalculator bh: bh.FractalParameters = ViewState.FractalParameters; break;   // #1923
                case HenonHeilesCalculator hh: hh.FractalParameters = ViewState.FractalParameters; break;   // #1942
                case ThreeBodyCalculator tb: tb.FractalParameters = ViewState.FractalParameters; break;   // #1943
                case MagnetisedBlackHoleCalculator mb: mb.FractalParameters = ViewState.FractalParameters; break;   // #1944
                case SpinningBinaryCalculator sb: sb.FractalParameters = ViewState.FractalParameters; break;   // #1945
                case MixmasterCalculator mx: mx.FractalParameters = ViewState.FractalParameters; break;   // #1946
                case BlackHoleRingCalculator br: br.FractalParameters = ViewState.FractalParameters; break;   // #1947
                case UserPotentialCalculator up: up.FractalParameters = ViewState.FractalParameters; break;   // #1994
                case UserHamiltonianCalculator uh: uh.FractalParameters = ViewState.FractalParameters; break;   // #1997
                case UserSystemCalculator us: us.FractalParameters = ViewState.FractalParameters; break;   // #2161
                case UserSystemVolumeCalculator usv: usv.FractalParameters = ViewState.FractalParameters; break;   // #2167
                case MicrolensingCalculator ml: ml.FractalParameters = ViewState.FractalParameters; break;   // #1948
                case CosmicWebCalculator cw: cw.FractalParameters = ViewState.FractalParameters; break;   // #2021
                case MathPlaneCalculator mp: mp.FractalParameters = ViewState.FractalParameters; break;
                case MathPlane3DCalculator mp3: mp3.FractalParameters = ViewState.FractalParameters; break;   // #1713
                case PrecisionFieldCalculator pf: pf.FractalParameters = ViewState.FractalParameters; break;
                case DualOrbitEscapeCalculator du: du.FractalParameters = ViewState.FractalParameters; break;
                case FlameRenderer fr: fr.FractalParameters = ViewState.FractalParameters; break;
                case SandboxCalculator sb:
                    sb.FractalParameters = ViewState.FractalParameters;
                    sb.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;  // #382
                    break;
                case UserBulbCalculator ub: ub.FractalParameters = ViewState.FractalParameters; break;
                case LogisticCalculator lg: lg.FractalParameters = ViewState.FractalParameters; break;
                case LyapunovCalculator ly: ly.FractalParameters = ViewState.FractalParameters; break;
                case SlitCascadeCalculator slc: slc.FractalParameters = ViewState.FractalParameters; break;
                case TalbotCarpetCalculator tlc: tlc.FractalParameters = ViewState.FractalParameters; break;
                case TranscendentalJuliaCalculator tj:
                    tj.FractalParameters = ViewState.FractalParameters;
                    tj.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;
                    break;
                case HalleyCalculator hc:
                    hc.FractalParameters = ViewState.FractalParameters;
                    hc.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;  // #830
                    break;
                case SecantCalculator sc:
                    sc.FractalParameters = ViewState.FractalParameters;
                    sc.InteriorAlpha = ViewState.FractalParameters?.InteriorAlpha ?? 255;  // #830
                    break;
                // #831 / #1811 / #1814 — the generated calculators (Z2..Z5 / Tricorn / BurningShip and
                // a Compile & Load equation) read no FractalParameters; they are handed what applies.
                case FracturingFog.Calculators.Generated.IGeneratedCalculator g:
                    g.Take(ViewState.FractalParameters, solidRegions: ViewState.FractalType != FractalType.UserEquation);
                    break;
            }
        }

        /// <summary>Render <paramref name="region"/> into an off-screen colour
        /// buffer at the given size using the live alt-calculator fleet. Used
        /// by the slideshow cross-fade so non-Mandelbrot region transitions
        /// get a real fade instead of a hard cut.
        ///
        /// Caller must have already applied the region into <see cref="ViewState"/>
        /// (via <c>IColorThemeService.ApplyRegion</c>) so source-compiled
        /// types (UserEquation / Sandbox / UserBulb) are compiled and the
        /// per-engine <c>FractalParameters</c> are populated.
        ///
        /// Cancels any in-flight calc, configures the appropriate alt calc
        /// (Resize + SyncAlt + theme), runs Calculate synchronously on the
        /// caller's thread, and returns a copy of <c>ColorBuffer</c>. Returns
        /// null for <see cref="FractalType.Mandelbrot"/> (caller renders that
        /// path with the standalone MandelbrotCalculator) or when no alt calc
        /// is registered for the type.</summary>
        public uint[]? RenderRegionToBuffer(FractalRegion region, IColorMap? map, int w, int h)
        {
            if (_disposed || region == null || w <= 0 || h <= 0) return null;
            if (region.FractalType == FractalType.Mandelbrot) return null;

            var alt = SelectAltCalculator(region.FractalType);
            if (alt == null) return null;

            // Push region centre/zoom/iter/quality + theme into the primary
            // Mandelbrot calc so SyncAltStateFromMandel picks the right values
            // (it copies from _calculator + ViewState).
            _calculator.CenterX  = region.CenterX;  _calculator.CenterXLo = region.CenterXLo;
            _calculator.CenterX2 = region.CenterX2; _calculator.CenterX3  = region.CenterX3;
            _calculator.CenterY  = region.CenterY;  _calculator.CenterYLo = region.CenterYLo;
            _calculator.CenterY2 = region.CenterY2; _calculator.CenterY3  = region.CenterY3;
            _calculator.CenterX4 = region.CenterX4; _calculator.CenterX5 = region.CenterX5; _calculator.CenterX6 = region.CenterX6; _calculator.CenterX7 = region.CenterX7;
            _calculator.CenterY4 = region.CenterY4; _calculator.CenterY5 = region.CenterY5; _calculator.CenterY6 = region.CenterY6; _calculator.CenterY7 = region.CenterY7;
            if (region.Zoom > 0) _calculator.Zoom = region.Zoom;
            var quality = region.QualityPreset ?? QualityPreset.Standard;
            _calculator.Quality = quality;
            _calculator.MaxIterations = region.Iterations > 0
                ? region.Iterations
                : quality.ComputeIterations(_calculator.Zoom);
            if (map != null) _calculator.ColorMap = map;

            // Cancel any queued or in-flight ordinary calc so it can't race
            // our synchronous Calculate on the same alt instance. Mirrors the
            // pattern VideoLoop uses for its per-frame Calculate.
            lock (_calcLock) _calcCts?.Cancel();
            while (_calcQueue.TryTake(out _)) { }

            try
            {
                if (alt.Width != w || alt.Height != h) alt.Resize(w, h);
                SyncAltStateFromMandel(alt);
                DropWarpFrame();   // #523
                alt.Calculate(CancellationToken.None);

                var src = alt.ColorBuffer;
                if (src == null || src.Length == 0) return null;
                int n = w * h;
                var copy = new uint[n];
                Array.Copy(src, copy, Math.Min(src.Length, n));
                PaletteWarp.Turn(copy, n, alt.ColorMap, region.FractalType, ViewState.FractalParameters);   // #523
                return copy;
            }
            catch
            {
                return null;
            }
            finally
            {
                // #988 — `alt` is the LIVE calculator instance. Put it back at the
                // surface size: nothing else restores it (only a surface Resize
                // does), so a 64×36 solid-theme peek left the next live renders of
                // this type at thumbnail resolution — stretched to the window
                // ("extremely low fidelity"). The slideshow's static fade masked it
                // by always following with a full-size render; the animated region
                // fade commits live straight after the peek and exposed it.
                int tw = _currentTargetWidth, th = _currentTargetHeight;
                if (tw > 0 && th > 0 && (alt.Width != tw || alt.Height != th))
                {
                    try { alt.Resize(tw, th); } catch { /* next surface resize fixes it */ }
                }
            }
        }

        /// <summary>#138 — expose the active 2D calculator's height field + flat
        /// albedo for heightfield mesh export. Returns false when the active
        /// fractal doesn't provide an <see cref="Interefaces.IHeightFieldSource"/>
        /// (3D raymarchers, IFS, etc.). Buffers can be the calculator's live arrays;
        /// the caller must copy/consume on the same frame. #2390 — the height is the one
        /// Height from asks for, encoded for Physical and raised disks (<see
        /// cref="FracturingFog.Rendering.Lighting.PhysicalHeight.IsEncoded"/>).</summary>
        public bool TryGetHeightFieldExport(out uint[] albedo, out float[] height,
                                            out int w, out int h)
        {
            albedo = Array.Empty<uint>(); height = Array.Empty<float>(); w = 0; h = 0;
            Interefaces.IHeightFieldSource? hs;
            uint[] colBuf; int aw, ah;
            var alt = SelectAltCalculator(ViewState.FractalType);
            if (alt != null)
            {
                hs = alt as Interefaces.IHeightFieldSource;
                colBuf = alt.ColorBuffer; aw = alt.Width; ah = alt.Height;
            }
            else
            {
                hs = _calculator as Interefaces.IHeightFieldSource;
                colBuf = _calculator.ColorBuffer; aw = _calculator.Width; ah = _calculator.Height;
            }
            if (hs == null) return false;
            var sm = hs.SmoothBuffer;
            int n = aw * ah;
            if (n <= 0 || sm.Length < n || colBuf.Length < n) return false;
            albedo = colBuf; w = aw; h = ah;
            height = FracturingFog.Rendering.Lighting.ReliefHeightField.For(
                hs, sm, (hs as Interefaces.ITrapFieldSource)?.TrapBuffer, n, aw, ah, ViewState.FractalParameters);
            return true;
        }

        private IFractalCalculator? SelectAltCalculator(FractalType type)
        {
            // Dynamic hot-load slot is bound to UserEquation semantically — the
            // Compile & Load button on the UserEquation dialog produces this
            // calculator. Honouring it for every FractalType would lock the
            // dropdown on the user equation until app close.
            if (_dynamicAltCalculator != null && type == FractalType.UserEquation)
                return _dynamicAltCalculator;
            return SelectAltCalculatorByType(type);
        }

        private IFractalCalculator? SelectAltCalculatorByType(FractalType type) => type switch
        {
            FractalType.Mandelbrot => null,
            FractalType.Julia => _escapeCalculator,
            FractalType.BurningShip => _escapeCalculator,
            FractalType.Tricorn => _escapeCalculator,
            FractalType.Multibrot => _escapeCalculator,
            FractalType.Phoenix => _escapeCalculator,
            FractalType.Magnet1 => _escapeCalculator,
            FractalType.Magnet2 => _escapeCalculator,
            FractalType.Glynn => _escapeCalculator,
            FractalType.Spider => _escapeCalculator,
            FractalType.Logistic => _logisticCalculator,
            FractalType.Lyapunov => _lyapunovCalculator,
            FractalType.SlitCascade => _slitCascadeCalculator,
            FractalType.TalbotCarpet => _talbotCarpetCalculator,
            FractalType.TranscendentalJulia => _transcendentalCalculator,
            FractalType.Halley => _halleyCalculator,
            FractalType.Secant => _secantCalculator,
            FractalType.IFS => _ifsCalculator,
            FractalType.LSystem => _lsystemCalculator,
            FractalType.StrangeAttractor => _attractorCalculator,
            FractalType.BuddhaBrot => _buddhabrotCalculator,
            FractalType.Nebulabrot => _nebulabrotCalculator,
            FractalType.AntiBuddhabrot => _antiBuddhabrotCalculator,
            FractalType.AntiNebulabrot => _antiNebulabrotCalculator,
            FractalType.DualBuddhabrot => _dualBuddhabrotCalculator,
            FractalType.Newton => _newtonCalculator,
            FractalType.Nova => _newtonCalculator,
            FractalType.UserEquation => _userEquationCalculator,
            FractalType.Mandelbulb => _mandelbulbCalculator,
            FractalType.Mandelbox => _mandelboxCalculator,
            FractalType.AmazingOctahedron => _amazingOctahedronCalculator,   // #2229
            FractalType.Kifs => _kifsCalculator,
            FractalType.QuaternionJulia => _quatJuliaCalculator,
            FractalType.QuaternionMandelbrot => _quatMandelbrotCalculator,
            FractalType.Plasma => _plasmaCalculator,
            FractalType.AcidWarp => _acidWarpCalculator,
            FractalType.Apollonian => _apollonianCalculator,
            FractalType.Kleinian => _kleinianCalculator,
            FractalType.MirrorSpheres => _mirrorSpheresCalculator,
            FractalType.BicomplexMandelbrot => _bicomplexCalculator,
            FractalType.Coquaternion => _coquaternionCalculator,
            FractalType.Julibrot => _dualOrbitVolumeCalculator,
            FractalType.Dla => _dlaCalculator,
            FractalType.RandomTile => _randomTileCalculator,
            FractalType.ChaoticBilliard => _billiardCalculator,
            FractalType.BilliardRays => _billiardRaysCalculator,
            FractalType.MathPlane => _mathPlaneCalculator,
            FractalType.MathPlane3D => _mathPlane3DCalculator,
            FractalType.BlackHoleShadow => _blackHoleShadowCalculator,   // #1923
            FractalType.HenonHeilesBasins => _henonHeilesCalculator,   // #1942
            FractalType.ThreeBodyBasins => _threeBodyCalculator,   // #1943
            FractalType.MagnetisedBlackHole => _magBhCalculator,   // #1944
            FractalType.SpinningBinaryBasins => _spinBinCalculator,   // #1945
            FractalType.MixmasterBasins => _mixmasterCalculator,   // #1946
            FractalType.BlackHoleRingOrbits => _bhRingCalculator,   // #1947
            FractalType.UserPotentialBasins => _userPotentialCalculator,   // #1994
            FractalType.UserHamiltonianBasins => _userHamiltonianCalculator,   // #1997
            FractalType.UserSystemBasins => _userSystemCalculator,   // #2161
            FractalType.MicrolensingMap => _microlensingCalculator,   // #1948
            FractalType.CosmicWeb => _cosmicWebCalculator,   // #2021
            FractalType.UserSystemVolume => _userSystemVolumeCalculator,   // #2167
            FractalType.PrecisionField => _precisionFieldCalculator,
            FractalType.JulibrotPair => _dualOrbitCalculator,
            FractalType.IndrasPearls => _indrasPearlsCalculator,
            FractalType.Flame => _flameCalculator,
            FractalType.Sandbox => _sandboxCalculator,
            FractalType.UserBulb => _userBulbCalculator,
            FractalType.TearDrop => _tearDropCalculator,
            FractalType.GeneratedMandelbrotZ2 => _generatedZ2Calculator,
            FractalType.GeneratedMandelbrotZ3 => _generatedZ3Calculator,
            FractalType.GeneratedMandelbrotZ4 => _generatedZ4Calculator,
            FractalType.GeneratedMandelbrotZ5 => _generatedZ5Calculator,
            FractalType.GeneratedTricorn      => _generatedTricornCalculator,
            FractalType.GeneratedBurningShip  => _generatedBurningShipCalculator,
            _ => null
        };

        /// <summary>Pure CPU brightness + contrast pass over a BGRA uint[]
        /// followed by an upload to the renderer. Grid + watermark overlays
        /// are intentionally omitted in this host — they will be drawn by
        /// the Avalonia shell with Avalonia.Media in step F.</summary>
        // S-X9 (2026-06-27) — leak diagnostic. Set FF_LEAK_DEBUG=1 to log
        // managed-heap + working-set deltas per upload frame so we can tell
        // whether the user-reported climb is .NET-side (managed bytes climb,
        // chase allocations) or native-side (WS climbs but managed stays
        // flat, chase Mesa / Avalonia / Skia). Logs every N frames to keep
        // output legible; N defaults to 30 (≈1 s at 30 FPS) but overridable
        // via FF_LEAK_DEBUG_EVERY=<n>.
        //
        // S-X9b (2026-06-27) — first probe revealed two issues:
        //   1. Baseline at f=0 fired during the ctor's 1×1 dummy Render()
        //      before the 20-calc pool warms, making the +812 MB Linux delta
        //      mostly warm-up artifact (20 calcs × 1280×733 × ~40 B/px ≈
        //      750 MB). Skip baseline until the first frame at real surface
        //      dims (W > 64 && H > 64).
        //   2. GC.GetTotalMemory(forceFullCollection: false) reports the
        //      live heap including not-yet-collected gen-0 garbage, so what
        //      looks like a leak may be transient churn the GC just hasn't
        //      reaped yet. FF_LEAK_DEBUG_FORCEGC=1 adds a forced full-
        //      collection sample so retained-vs-transient is separable. Off
        //      by default — forcing gen-2 blocks every worker thread for tens
        //      of ms and skews the workload.
        private static readonly bool s_leakDiag =
            string.Equals(Environment.GetEnvironmentVariable("FF_LEAK_DEBUG"), "1", StringComparison.Ordinal);
        private static readonly int s_leakDiagEvery =
            int.TryParse(Environment.GetEnvironmentVariable("FF_LEAK_DEBUG_EVERY"), out var __n) && __n > 0 ? __n : 30;
        private static readonly bool s_leakDiagForceGc =
            string.Equals(Environment.GetEnvironmentVariable("FF_LEAK_DEBUG_FORCEGC"), "1", StringComparison.Ordinal);
        private long _leakDiagFrame;
        private long _leakDiagBaselineManagedBytes;
        private long _leakDiagBaselineRetainedBytes;
        private long _leakDiagBaselineWorkingSet;
        private int _leakDiagBaselineGen0, _leakDiagBaselineGen1, _leakDiagBaselineGen2;
        private bool _leakDiagBaselineTaken;

        // srcAlreadyProcessed: true when the caller hands us a buffer that has
        // ALREADY had brightness/contrast/gamma baked in (the _lastFullResBuffer
        // snapshot). Re-applying the post-FX pass to it would compound the
        // adjustment on every call — the exact bug behind "right-click darkens
        // the image, progressively darker each click": a plain right-click
        // fires two selection-box repaints (set + clear), each re-uploading the
        // already-processed snapshot, and each re-darkening it because we then
        // write the result back into that same snapshot below.
        // #102 — locked 2D height field (smooth iteration count) for the
        // heightfield-relief post-pass. A STABLE COPY captured on the base frame
        // (see the stash at calc completion), reused across TAA continuation
        // uploads so relief doesn't sparkle. _reliefValid is false when the
        // active fractal isn't an escape-time 2D type.
        private float[]? _reliefHeight;
        private bool _reliefValid;
        private int _reliefW, _reliefH;
        private uint[]? _reliefColorScratch;
        private uint[]? _reliefPreviewScratch;   // #131 — relief applied to the pan preview
        // #143 / #328 — dedicated hi-res relief FIELD calculator. When the oblique
        // raymarch is active and the display is smaller than the field floor, the
        // smooth-count height field is computed here at a resolution floor
        // (short axis Relief2DFieldFloor, aspect preserved) instead of reusing the
        // display-resolution SmoothBuffer, so relief quality is decoupled from
        // window size (small windows no longer collapse the boundary into spiky
        // needles). Lazily sized on the calc thread.
        //
        // Mandelbrot keeps a dedicated MandelbrotCalculator twin (it is not an
        // IFractalCalculator — its deep-zoom limbs / GPU-perturbation surface
        // don't generalise). #328 added a second twin for the ALT height-field
        // types (EscapeTime family, Newton/Nova, Halley, Apollonian): a fresh
        // instance of the active type, rebuilt when the type changes.
        private MandelbrotCalculator? _reliefFieldCalc;
        // S11 (#592) — the twin's default (escape-time) colour map, captured on first
        // create. The hi-res trap path swaps in the live orbit-trap theme to fill the
        // twin's TrapBuffer, then restores this for a smooth-source render.
        private IColorMap? _reliefFieldSmoothMap;
        private IFractalCalculator? _reliefFieldAltCalc;
        private FractalType _reliefFieldAltType = FractalType.Mandelbrot;

        // #745 — hi-res relief twin for a Compile & Load hot-load equation: a fresh
        // instance of the COMPILED hot-load type (keyed by that type), so a DSL / CalcGen
        // hot-load gets a correct hi-res field instead of the interpreted CreateReliefFieldCalc.
        private IFractalCalculator? _reliefHotLoadTwin;
        private Type? _reliefHotLoadTwinType;

        /// <summary>#745 — resolve (create / rebuild-on-type-change) the hi-res relief twin
        /// for the active hot-load calc: a fresh instance of <c>_dynamicAltCalculator</c>'s
        /// concrete type at the field-floor size. Returns null when there is no hot-load calc
        /// or its type has no <c>(int,int)</c> ctor — the caller then falls back to the
        /// compiled calc's display-res field.</summary>
        private IFractalCalculator? EnsureReliefHotLoadTwin(int fw, int fh)
        {
            var src = _dynamicAltCalculator;
            if (src == null) return null;
            var t = src.GetType();
            if (_reliefHotLoadTwinType != t)
            {
                (_reliefHotLoadTwin as IDisposable)?.Dispose();
                _reliefHotLoadTwin = null;
                _reliefHotLoadTwinType = t;
            }
            if (_reliefHotLoadTwin == null)
            {
                try { _reliefHotLoadTwin = (IFractalCalculator?)Activator.CreateInstance(t, fw, fh); }
                catch { _reliefHotLoadTwin = null; _reliefHotLoadTwinType = null; }
            }
            return _reliefHotLoadTwin;
        }

        // #1013 — the live autostereogram sequence: holds the pattern across
        // frames (still during interaction, a fresh one once it settles) and,
        // while a video / slideshow runs, blends the depth over time. Guarded by
        // _uploadGate (only UploadProcessedBuffer uses it).
        private readonly FracturingFog.Rendering.Lighting.AutostereoSequence _autostereoSeq = new();
        private volatile bool _autostereoSeqResetPending;   // set per video leg (video thread)

        // #1016 — display-only letterbox pool for Full-SBS frames. Guarded by
        // _d3dGate (every PresentTexture call runs under it).
        private uint[]? _sbsDisplayPool;

        /// <summary>Hand a frame to the renderer. A Full-SBS stereo frame (2W × H
        /// for a W × H view) is letterboxed first so the window's stretch-to-fit
        /// keeps each eye's proportions (#1016); every other frame goes through
        /// untouched. Display only: snapshots / recordings read the unpadded
        /// buffer. Call under <c>_d3dGate</c>.</summary>
        private void PresentTexture(uint[] buf, int w, int h)
        {
            var shown = FracturingFog.Rendering.Lighting.StereoRender.LetterboxFullSbsForDisplay(
                buf, w, h, _displayWidth, _displayHeight,   // #2223: the window
                ref _sbsDisplayPool, out int dw, out int dh);
            _presented++;
            _renderer.UpdateTexture(shown, dw, dh);
        }

        /// <summary>#1009 / #1011 — the depth for a depth-driven stereo step on a
        /// 3D raymarcher (the Fake side-by-side warp or the autostereogram): only
        /// when <paramref name="src"/> IS the active 3D calculator's fresh
        /// ColorBuffer (not a snapshot / SBS composite) and that calculator
        /// published a depth at matching dims. Null otherwise.</summary>
        private float[]? DepthStereoDepthFor(uint[] src, int w, int h)
        {
            var fp = ViewState?.FractalParameters;
            if (fp == null || !ViewState!.Is3D) return null;
            var fx = fp.Lighting;
            if (!FracturingFog.Rendering.Lighting.ScreenSpacePost.WantsDepthOutput(in fx)) return null;
            if (SelectAltCalculator(ViewState.FractalType) is not { } alt
                || !ReferenceEquals(alt.ColorBuffer, src)
                || alt is not IDepthAovSource ds
                || ds.DepthBuffer is not { } depth) return null;
            return alt.Width == w && alt.Height == h && depth.Length >= w * h ? depth : null;
        }

        // ── #1392 — background OIDN in the live view ─────────────────────────────
        // A settled frame's Intel Open Image Denoise pass (~1 s at 1080p on the CPU)
        // runs on a background thread instead of holding the frame back: the frame is
        // shown raw, then re-presented denoised (FracturingFog.Imaging.OidnAsync). A 3D
        // frame defers on the calc thread (its buffer stays raw; the upload shows the
        // result in its place), a relief frame inside the upload (its raymarch re-runs
        // on every upload and then finds the result). Anything that must hold the
        // finished frame keeps the synchronous pass: video / slideshow runs, live
        // recording, true stereo, and supersampled 3D (each sample is denoised before
        // the average). Batch and export never see a session.
        private readonly FracturingFog.Imaging.OidnAsync _oidnAsync = new();

        /// <summary>#1392 — the live view's background OIDN session (diagnostics / tests).</summary>
        public FracturingFog.Imaging.OidnAsync LiveDenoise => _oidnAsync;

        // The OIDN pass would run on the live view's current frame.
        private bool LiveOidnApplies()
        {
            if (_disposed || IsRunning || IsLiveRecording) return false;
            var fp = ViewState?.FractalParameters;
            if (fp == null) return false;
            var fx = fp.Lighting;
            return fx.OidnDenoise && fx.DebugAov == FracturingFog.Rendering.Lighting.AovView.Beauty && fx.DebugHudFlags == 0;
        }

        // A 3D frame job whose FinishFrame3D may defer: single-sample, not true stereo.
        private bool LiveOidnOnCalc(in FrameJob job)
        {
            if (job.AltCalc is not { } alt || !ViewState.Is3D || !LiveOidnApplies()) return false;
            if ((alt.Quality?.AaSamples ?? 1) > 1) return false;
            var fx = ViewState.FractalParameters.Lighting;
            return !FracturingFog.Rendering.Lighting.StereoRender.WantsTrueStereo(ViewState.Is3D, in fx);
        }

        // A job finished: re-present the frame if it is still the one on screen.
        private void OnLiveOidnDone(long tag)
        {
            if (_disposed) return;
            lock (_uploadGate)
            {
                if (tag != _lastPresentedUploadSeq || !LiveOidnApplies()) return;
                using (_oidnAsync.Enter(tag, replay: true)) RepaintWithPostFx();
            }
        }

        /// <summary>#1392 — before a user save of the last frame: let a background
        /// denoise of it finish and reach the screen (bounded wait).</summary>
        private void FinishLiveDenoise(int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (_oidnAsync.Pending && sw.ElapsedMilliseconds < timeoutMs) Thread.Sleep(10);
        }

        private void UploadProcessedBuffer(uint[] src, int w, int h, bool srcAlreadyProcessed = false)
        {
            if (!srcAlreadyProcessed && LiveOidnApplies())
            {
                using (_oidnAsync.Enter(_lastPresentedUploadSeq, FracturingFog.Imaging.OidnAsync.Replaying))
                    UploadProcessedBufferCore(src, w, h, srcAlreadyProcessed, _oidnAsync.TryGetResult(src, w, h, ViewState.FractalParameters.Lighting.OidnQuality));
                return;
            }
            UploadProcessedBufferCore(src, w, h, srcAlreadyProcessed, null);
        }

        /// <summary>#1763 — copy the first <paramref name="n"/> pixels; a large frame in parallel
        /// chunks (one core's memcpy does ~13 GB/s, well under the memory's bandwidth).</summary>
        internal static void CopyPixels(uint[] src, uint[] dst, int n)
        {
            const int MinParallel = 1 << 18;   // 256 K px (~512x512): below, one copy is cheaper
            int parts = Math.Min(Environment.ProcessorCount, n / (MinParallel / 4));
            if (n < MinParallel || parts < 2) { Array.Copy(src, dst, n); return; }
            Parallel.For(0, parts, k =>
            {
                int lo = (int)((long)k * n / parts), hi = (int)((long)(k + 1) * n / parts);
                Array.Copy(src, lo, dst, lo, hi - lo);
            });
        }

        /// <summary>#1763 — trace one post-pipeline stage: the µs since <paramref name="t"/> (0 = the
        /// trace is off: nothing to do), then start the next stage's clock.</summary>
        private void Stage(PostStage stage, ref long t)
        {
            if (t == 0) return;
            long now = InteractionTrace.Now();
            InteractionTrace.Mark(TraceKind.PostStage, _lastPresentedUploadSeq, (long)stage,
                (now - t) * 1_000_000 / Stopwatch.Frequency);
            t = now;
        }

        // denoised (#1392): a 3D frame's background OIDN result, shown in place of src.
        private void UploadProcessedBufferCore(uint[] src, int w, int h, bool srcAlreadyProcessed, uint[]? denoised)
        {
            // #1563 — a calculator's Resize sets Width/Height before it reallocates
            // ColorBuffer, and the final-frame upload reads the three separately on a
            // thread-pool thread that DrainCalc does not wait for. A buffer shorter than
            // w*h is a frame from the superseded size: drop it (the resize re-renders)
            // instead of letting Array.Copy throw and kill the process.
            if (src.Length < w * h)
            {
                System.Diagnostics.Debug.WriteLine($"[upload] dropped superseded frame: {src.Length} px for {w}x{h} (#1563)");
                return;
            }
            if (denoised != null && denoised.Length < w * h) denoised = null;
            // #1013 — a new video leg starts a fresh autostereogram sequence.
            if (_autostereoSeqResetPending)
            {
                _autostereoSeqResetPending = false;
                lock (_uploadGate) _autostereoSeq.Reset();
            }
            long st = InteractionTrace.Enabled ? InteractionTrace.Now() : 0;   // #1763 — per-stage times
            // #1009 — resolve before any pass swaps src for a scratch buffer.
            float[]? depthStereo3D = srcAlreadyProcessed ? null : DepthStereoDepthFor(src, w, h);
            if (!srcAlreadyProcessed) { CaptureOverlay3DFrame(src, w, h); NoteTrustFrame(src, w, h); }   // #1734, #2265 — before src is swapped
            Stage(PostStage.DepthLookup, ref st);
            if (denoised != null) src = denoised;   // #1392 — after the depth lookup (it keys on the calc's buffer)
            int n = w * h;
            long uploadStart = ShowPerfHud ? Stopwatch.GetTimestamp() : 0;
            long traceUploadT0 = InteractionTrace.Enabled ? InteractionTrace.Now() : 0;   // #1762
            if (s_leakDiag) LeakDiagSample(w, h);
            lock (_uploadGate)
            {

            // Reuse the pooled scratch buffer instead of allocating a fresh
            // uint[n] every call. At 1080p this is an 8 MB allocation that
            // used to happen on every adaptive-slider tick. Pinned LOH so
            // the buffer is removed from GC scan and the GPU upload path
            // does not need a per-frame GCHandle.Alloc.
            if (_uploadDstPool == null || _uploadDstPool.Length < n)
                _uploadDstPool = GC.AllocateUninitializedArray<uint>(n, pinned: true);
            var dst = _uploadDstPool;
            if (!srcAlreadyProcessed) src = Warped(src, n);   // #523 — before relief lights the colours

            // #102 — heightfield relief: modulate the themed colour with real
            // raised relief + cast shadows before the brightness/contrast pass.
            // Gated to fresh (unprocessed) escape-time 2D frames whose height
            // buffer matches these dims; snapshots (srcAlreadyProcessed) already
            // carry relief. Writes to a scratch so the calculator's ColorBuffer
            // stays flat (idempotent across re-uploads).
            bool reliefRaymarchApplied = false;
            // S2 (#396) — the live relief HDR-beauty plane, captured when a view
            // transform is armed with a neutral grade (else null → the plain 8-bit
            // transform). Read at the view-transform stage below.
            float[]? reliefHdrBeauty = null;
            // S12 (#652) — the captured relief AOV (HDR beauty + normal/depth G-buffer),
            // carried to the relief stage-2 post chain below.
            FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.ReliefAovBuffers? reliefPostAov = null;
            {
                var reliefParams = ViewState.FractalParameters;
                bool raymarch = reliefParams.Relief2DRaymarch;
                // #143 — the Phase 2 raymarch samples the field by normalised
                // coords, so the height field may be a HIGHER resolution than the
                // output/albedo grid (hi-res field decoupled from window size).
                // The Phase 1 hillshade is screen-space and needs the field at the
                // exact output dims. The hi-res field is only ever captured while
                // raymarch is on, so Phase 1 always sees a display-res field here.
                bool fieldOk = reliefParams.Relief2DEnabled && !srcAlreadyProcessed
                    && _reliefValid && _reliefHeight != null && src.Length >= n
                    && (raymarch
                        ? (_reliefW > 0 && _reliefH > 0 && _reliefHeight.Length >= _reliefW * _reliefH)
                        : (_reliefW == w && _reliefH == h && _reliefHeight.Length >= n));
                if (fieldOk)
                {
                    if (_reliefColorScratch == null || _reliefColorScratch.Length < n)
                        _reliefColorScratch = new uint[n];
                    if (raymarch)
                    {
                        // Phase 2 — oblique 3D raymarch of the (possibly hi-res)
                        // height field (perspective relief, silhouette, fog).
                        // #162 — dispatch on the GPU when the opt-in flag is set and
                        // a relief kernel is attached; Render falls back to the CPU
                        // sphere trace (full-FX oracle) otherwise. The kernel is
                        // built lazily only when the flag is on, so a non-relief GPU
                        // session never constructs it.
                        BakeReliefVolumePalette(reliefParams);   // #185 slice D
                        // S2 (#396) — live relief HDR: when a view transform is armed
                        // with a NEUTRAL grade, also capture the pre-clamp HDR beauty so
                        // the on-screen transform tonemaps real headroom (screen↔poster
                        // parity). Denoise off only — the HDR plane is the pre-denoise
                        // beauty, so a guided denoise keeps the 8-bit tonemap. Forces the
                        // CPU trace like any AOV capture; default (no transform) unchanged.
                        bool liveNeutralGrade = ViewState.Brightness == 0 && ViewState.Contrast == 0 && ViewState.Gamma == 0;
                        // S12 (#655/#652) — froxel-in-HDR. Froxel renders the beauty fog-FREE
                        // and composites the camera-frustum fog as a post-Shade pass; that
                        // pass now composites the SAME volume into the captured HDR beauty too
                        // (HeightfieldRaymarch2D → FroxelCameraVolume.Apply(..., aov.HdrBeauty)),
                        // so tonemapping the HDR beauty keeps the fog. HDR capture is therefore
                        // no longer gated off under froxel (the froxel + HDR combo forces the
                        // CPU trace, as any HDR capture does). Sky fog still arrives via the
                        // 8-bit fallback (NaN sky pixels decode from the byte buffer).
                        // S12.1 (#652) — the FX-dialog Tone Map / Bloom now run on relief
                        // too (over this same HDR beauty). So arm the HDR capture when a
                        // view transform OR an FX tonemap/bloom is active, not just the
                        // view transform. (Exposure alone is a pre-tonemap multiply, inert
                        // without an operator, so it doesn't arm on its own.)
                        var liveReliefFx = reliefParams.Lighting;
                        bool liveFxTonemap =
                            liveReliefFx.ToneMap != FracturingFog.Rendering.Lighting.ToneMapOperator.None
                            || liveReliefFx.BloomStrength > 0.0;
                        bool wantHdr = (ViewState.ViewTransform != FracturingFog.Imaging.ViewTransform.None
                                        || liveFxTonemap)
                            && liveNeutralGrade
                            && !FracturingFog.Imaging.ReliefDenoisePass.Enabled(reliefParams);
                        // S12.3/S12.4 (#652) — SSAO + edge ink key on the relief float
                        // normal + depth G-buffer. Capture it whenever either is active
                        // (independent of the HDR gate — geometry needs no headroom and
                        // the GPU relief kernel emits normal+depth, so this alone doesn't
                        // force the CPU trace).
                        // S12.5 (#652) — relief stereo (depth-parallax SBS) reads the same
                        // depth G-buffer, so arm the geom capture when stereo is wanted too.
                        bool liveFxGeom = FracturingFog.Imaging.ReliefScreenSpacePost.WantsGeom(in liveReliefFx)
                            || FracturingFog.Imaging.ReliefScreenSpacePost.WantsStereo(in liveReliefFx);
                        // S4 (#389) — capture float AOVs + guided À-Trous denoise
                        // iff on; null keeps the GPU fast path (byte-identical off).
                        // S2 (#396) — the HDR flag ORs an HDR-beauty plane into the same capture.
                        var reliefAov = FracturingFog.Imaging.ReliefDenoisePass.MakeCapture(reliefParams, w, h, wantHdr, liveFxGeom);
                        // #520 (part 3) — settle full-detail: a settle re-render boosts
                        // the far-detail (tighter distance cone → distant filaments stay
                        // tall). Override the live param transiently across this single
                        // synchronous Render (restored in finally), so no other read sees
                        // the boost. 0 = normal render (byte-identical).
                        double savedFarDetail = reliefParams.Relief2DFarDetail;
                        if (_reliefSettleFarDetailBoost > 0.0 && _reliefSettleFarDetailBoost < savedFarDetail)
                            reliefParams.Relief2DFarDetail = _reliefSettleFarDetailBoost;
                        try
                        {
                        FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.Render(
                            src, _reliefHeight!, w, h, _reliefW, _reliefH,
                            reliefParams, _reliefColorScratch, out _,
                            reliefParams.Relief2DGpuRaymarch ? EnsureReliefKernel() : null,
                            reliefAov,
                            // S6 (#408) — attach the GPU froxel kernel only when both the
                            // GPU relief path and froxel volumetrics are on; else the CPU
                            // froxel post-pass (or no fog) runs.
                            (reliefParams.Relief2DGpuRaymarch && reliefParams.Relief2DFroxelVolumetrics)
                                ? EnsureFroxelKernel() : null,
                            // S6 (#408) — persistent temporal-reprojection history (used
                            // only when Relief2DFroxelTemporal is on; forces the CPU
                            // froxel post-pass).
                            _froxelHistory,
                            displayResField: ReliefFieldIsDisplayRes);
                        }
                        finally { reliefParams.Relief2DFarDetail = savedFarDetail; }
                        FracturingFog.Imaging.ReliefDenoisePass.Apply(_reliefColorScratch, reliefAov, w, h, reliefParams);
                        reliefRaymarchApplied = true;
                        // S2 (#396) — carry the captured HDR beauty to the transform stage.
                        if (wantHdr) reliefHdrBeauty = reliefAov?.HdrBeauty;
                        // S12 (#652) — carry the whole AOV (HDR + normal/depth) to the
                        // relief stage-2 post chain.
                        reliefPostAov = reliefAov;
                    }
                    else
                        // Phase 1 — screen-space hillshade + cast-shadow post-pass.
                        FracturingFog.Rendering.Lighting.HeightfieldRelief2D.Apply(
                            src, _reliefColorScratch, _reliefHeight!, w, h, reliefParams);
                    src = _reliefColorScratch;
                }
            }

            Stage(PostStage.Relief, ref st);

            int brightness = ViewState.Brightness;
            int contrast = ViewState.Contrast;
            int gamma = ViewState.Gamma;
            bool needsProcess = !srcAlreadyProcessed
                                && (brightness != 0 || contrast != 0 || gamma != 0);

            if (needsProcess)
            {
                float contrastFactor = 1.0f + contrast / 100.0f;
                // Operate in 0..255 space so we can stay in integer-friendly
                // ranges and pack channels back without a final *255 multiply.
                float brightnessOffset255 = (brightness / 100.0f) * 255f;

                // F6 part 2 — live image gamma. Precompute a 256-entry byte LUT
                // once (pow is too costly per pixel and has no Vector256
                // intrinsic). When gamma is active we take the scalar path so
                // the LUT applies cleanly; the SIMD fast path stays intact for
                // the common brightness/contrast-only case.
                byte[]? gammaLut = gamma != 0 ? BuildGammaLut(gamma) : null;
                bool gammaActive = gammaLut != null;

                // Parallelise the brightness/contrast pass. At 2M pixels the
                // serial loop was the dominant cost of an adaptive repaint —
                // it scaled with window area, which is why the sweep
                // visibly stuttered at larger window sizes. SIMD inner loop
                // (Vector256, 8 BGRA pixels per step) gives another 4-8×.
                // T2.5: chunked Partitioner — one dispatch per worker chunk
                // (procCount * 4 total) instead of one per row.
                int chunk = h / (Environment.ProcessorCount * 4);
                if (chunk < 1) chunk = 1;
                Parallel.ForEach(Partitioner.Create(0, h, chunk), range =>
                {
                    for (int y = range.Item1; y < range.Item2; y++)
                    {
                        int rowBase = y * w;
                        int end = rowBase + w;
                        int i = rowBase;
                        // SIMD fast path only when gamma is inactive (the LUT
                        // lookup below is not vectorised).
                        if (!gammaActive && Vector256.IsHardwareAccelerated)
                        {
                            i = ProcessRowSimd(src, dst, i, end,
                                               contrastFactor, brightnessOffset255);
                        }
                        // Scalar tail (and full fallback when SIMD unavailable
                        // or gamma is active).
                        for (; i < end; i++)
                        {
                            uint p = src[i];
                            float r = ((p >> 16) & 0xFF);
                            float g = ((p >> 8) & 0xFF);
                            float b = (p & 0xFF);

                            r = (r - 127.5f) * contrastFactor + 127.5f + brightnessOffset255;
                            g = (g - 127.5f) * contrastFactor + 127.5f + brightnessOffset255;
                            b = (b - 127.5f) * contrastFactor + 127.5f + brightnessOffset255;

                            byte R = (byte)Math.Clamp(r, 0f, 255f);
                            byte G = (byte)Math.Clamp(g, 0f, 255f);
                            byte B = (byte)Math.Clamp(b, 0f, 255f);
                            if (gammaActive)
                            {
                                R = gammaLut![R];
                                G = gammaLut![G];
                                B = gammaLut![B];
                            }
                            dst[i] = 0xFF000000u | ((uint)R << 16) | ((uint)G << 8) | B;
                        }
                    }
                });
            }
            else
            {
                CopyPixels(src, dst, n);   // #1763 — in parallel
            }

            Stage(PostStage.Grade, ref st);

            // S12 (#652) — relief STAGE-2 post chain. Relief renders through
            // HeightfieldRaymarch2D (not a calculator), so it never ran the whole-buffer
            // post passes the true-3D calculators do; the FX dialog exposed Tone Map /
            // Bloom / Lens / SSAO / Edge but they were silent no-ops. Run the SAME
            // ScreenSpacePost passes over the relief buffer + its captured AOVs (HDR
            // beauty for tone map/bloom #663; normal+depth G-buffer for SSAO/edge): Tone
            // Map + Exposure + Bloom (S12.1) consume the HDR (dst → display-referred);
            // Lens (S12.2); SSAO (S12.4) + Edge ink (S12.3) on the display-referred dst.
            // When ANY pass ran, drop the HDR view-transform path (it would rebuild dst
            // from the beauty and overwrite these display-space passes) — the S2 view
            // transform below then stacks on the 8-bit dst, as it does on a 3D
            // calculator's buffer. Froxel keeps tone map gated (no HDR beauty); lens /
            // SSAO / edge still run there (they need no headroom).
            if (reliefRaymarchApplied)
            {
                var reliefFx = ViewState.FractalParameters.Lighting;
                if (FracturingFog.Imaging.ReliefScreenSpacePost.ApplyStage2(dst, reliefPostAov, w, h, in reliefFx))
                    reliefHdrBeauty = null;
            }

            Stage(PostStage.ReliefPost, ref st);

            // S2 (#389/#396) — output-stage view transform (tonemap). The final display
            // encode, layered on top of brightness/contrast/gamma. None = no-op, so
            // the buffer is byte-identical to the pre-S2 pipeline until the user
            // selects a transform. When the live relief HDR beauty was captured
            // (reliefHdrBeauty, armed above), tonemap the true-linear intermediate so
            // highlights get real headroom instead of the clamped 8-bit buffer — the
            // same producer→consumer path the poster uses, so screen and poster match.
            // Otherwise the plain 8-bit path. Applied before the debug HUD and the
            // interior-alpha composite.
            // Skip when srcAlreadyProcessed — a re-uploaded snapshot (selection box,
            // stale-frame present, recording leg) already has the transform baked in,
            // exactly like the brightness/contrast/gamma pass above; re-applying it
            // would double-tonemap (visible darken / oversaturate on right-click and
            // other snapshot re-uploads).
            // When the full-float 2D path composites the interior backdrop in linear
            // (below), the trailing 8-bit interior composite is skipped.
            bool linearComposited = false;
            if (!srcAlreadyProcessed && ViewState.ViewTransform != FracturingFog.Imaging.ViewTransform.None)
            {
                if (reliefHdrBeauty != null && reliefHdrBeauty.Length == (long)n * 3)
                {
                    var tone = FracturingFog.Imaging.LinearFloatImage
                        .FromHdrByteScale(reliefHdrBeauty, dst, w, h)
                        .ApplyViewTransform(ViewState.ViewTransform, ViewState.ViewExposureEv)
                        .ToBgra();
                    Array.Copy(tone, dst, n);
                }
                else
                {
                    // S2 (#396) — FULL-FLOAT 2D composite. Decode the graded dst to a
                    // linear-light image (coverage from src, whose alpha the post-FX
                    // pass preserved), composite the interior backdrop IN LINEAR so it
                    // is tonemapped together with the fractal instead of injected
                    // untonemapped after, then apply the view transform on the whole
                    // composited image. Opaque / no-backdrop frames leave the image
                    // untouched → FromBgra → transform → ToBgra, byte-identical to the
                    // old 8-bit ViewTransformOps.Apply (parity anchor); the 8-bit
                    // composite below then runs as a no-op. Matches the poster path so
                    // screen and saved PNG stay pixel-for-pixel identical.
                    var img = FracturingFog.Imaging.LinearFloatImage.FromBgra(dst, src, w, h);
                    linearComposited = FracturingFog.Rendering.Interior2DBackgroundCompositor.CompositeLinear(
                        img, src, ViewState.FractalParameters,
                        _calculator?.ColorMap?.InSetColor ?? 0xFF000000u, ViewState.AlphaPreview);
                    var tone = img
                        .ApplyViewTransform(ViewState.ViewTransform, ViewState.ViewExposureEv)
                        .ToBgra();
                    Array.Copy(tone, dst, n);
                }
            }

            Stage(PostStage.ViewTransform, ref st);

            // Lighting-FX debug HUD (Phase 19) for Relief 3D. The 3D raymarcher
            // calculators bake the HUD into their ColorBuffer as the last step;
            // the oblique-relief path renders through HeightfieldRaymarch2D (not a
            // calculator), so draw it here on the final buffer using the SAME
            // LightingFxData that lit the relief. Only for the Phase 2 raymarch
            // (Phase 1 hillshade doesn't use the FX light rig). Drawn before the
            // pre-overlay snapshot so screenshots include it, matching the 3D
            // calculators. Self-skips when no flags set or the frame is < 128px.
            if (reliefRaymarchApplied)
            {
                var hudFx = ViewState.FractalParameters.Lighting;
                if (hudFx.DebugHudFlags != 0)
                {
                    // #318 — the relief path DOES supersample; surface its real
                    // factor on the telemetry panel (the 3D-calc path leaves this
                    // 0 = hidden). Frame-time was already stamped in RunFrameJobCalc.
                    FracturingFog.Rendering.Lighting.ScreenSpacePost.HudSupersample =
                        ViewState.FractalParameters.Relief2DSupersample;
                    FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplyDebugHud(
                        dst, w, h, in hudFx);
                }
            }

            Stage(PostStage.DebugHud, ref st);

            // F10.5 / issue #96 — composite translucent 2D pixels (interior alpha
            // AND per-colour-stop exterior alpha) over the theme's chosen
            // Interior2DBackground. The swap-chain present ignores the alpha channel,
            // so this software composite is the ONLY thing that makes authored
            // translucency visible. Reads the true coverage byte from `src` (the
            // post-FX pass above may have force-set dst's alpha to 0xFF) and writes
            // opaque results into dst. Transparent mode / nothing-translucent /
            // srcAlreadyProcessed are no-ops inside the helper. Shared with the
            // offscreen export path (PosterRenderer) so the window and the saved PNG
            // match pixel-for-pixel.
            // Skipped when the full-float path above already composited in linear.
            if (!linearComposited)
                FracturingFog.Rendering.Interior2DBackgroundCompositor.Composite(
                    dst, src, w, h, ViewState.FractalParameters,
                    _calculator?.ColorMap?.InSetColor ?? 0xFF000000u,
                    ViewState.AlphaPreview, srcAlreadyProcessed);

            Stage(PostStage.InteriorComposite, ref st);

            // #1488 — coprime moiré, a screen-space layer over the composited frame.
            // Same choke point as PosterRenderer / the batch frames; snapshots
            // (srcAlreadyProcessed) already carry it. Strength 0 = no-op.
            if (!srcAlreadyProcessed)
            {
                var moireFx = ViewState.FractalParameters.Lighting;
                FracturingFog.Rendering.CoprimeMoire.Apply(dst, w, h, in moireFx,
                    ViewState.CenterX, ViewState.CenterY, ViewState.Zoom);   // #1633 view for the anchor
            }

            Stage(PostStage.Moire, ref st);

            // S12.5 (#652) — relief STEREO (side-by-side). Relief has no per-eye camera
            // (the 3D true-stereo path keys on ViewState.Is3D), so it reuses the single
            // composited mono buffer + its captured depth AOV for a depth-parallax warp
            // (StereoRender's "Fake" path) — the same "reuse the render we already have"
            // pattern as every other S12 relief pass. Runs LAST, on the fully composited
            // display buffer (after tone map / lens / SSAO / edge / view transform /
            // interior alpha), matching StereoRender's "call after ApplyToneMapBloom"
            // contract. The doubled SBS buffer then flows through the overlay + upload
            // tail below at the SBS dims — exactly as the 3D true-stereo path uploads its
            // own composited SBS buffer — so grid / watermark / HUD / present all size to
            // the wider frame. Skipped for snapshots (srcAlreadyProcessed), which already
            // carry whatever they need.
            // #1009 / #1011 — depth-driven stereo on a 3D raymarcher (the Fake
            // side-by-side warp, or the autostereogram): the same step as Relief, at
            // the same point (last, on the finished display buffer), over the depth
            // the calculator published. True stereo on 3D renders two eyes instead
            // and never reaches here with a fresh ColorBuffer.
            if (depthStereo3D != null)
            {
                var stereoFx = ViewState.FractalParameters.Lighting;
                var stereo = FracturingFog.Rendering.Lighting.ScreenSpacePost.ApplyDepthStereo(
                    dst, depthStereo3D, w, h, in stereoFx, out int stereoW, out int stereoH,
                    _autostereoSeq, temporal: IsRunning);
                if (stereo != null)
                {
                    w = stereoW;
                    h = stereoH;
                    dst = stereo;
                    n = w * h;
                }
            }
            else if (reliefRaymarchApplied && !srcAlreadyProcessed)
            {
                var stereoFx = ViewState.FractalParameters.Lighting;
                var sbs = FracturingFog.Imaging.ReliefScreenSpacePost.ApplyStereo(
                    dst, reliefPostAov, w, h, in stereoFx, out int stereoW, out int stereoH,
                    _autostereoSeq, temporal: IsRunning);
                if (sbs != null)
                {
                    dst = sbs;
                    w = stereoW;
                    h = stereoH;
                    n = w * h;
                }
            }

            Stage(PostStage.Stereo, ref st);

            // #2223 — a turned view: the calculators rendered its square canvas; turn it into
            // the window frame here, after the post-FX pipeline and before the screen-space
            // layers below (grid, watermark, selection box, HUD), which stay level. Same
            // resample as the scene export (View2DRotation).
            bool turnedFrame = false;
            int turnSide = _turnCanvas;
            if (!srcAlreadyProcessed && turnSide > 0 && w == turnSide && h == turnSide
                && _displayWidth > 0 && _displayHeight > 0)
            {
                int tw = _displayWidth, th = _displayHeight, tn = tw * th;
                if (_turnDstPool == null || _turnDstPool.Length < tn)
                    _turnDstPool = GC.AllocateUninitializedArray<uint>(tn, pinned: true);
                View2DRotation.ResampleInto(dst, turnSide, _turnDstPool, tw, th, _turnDeg, parallel: true);
                dst = _turnDstPool;
                w = tw;
                h = th;
                n = tn;
                turnedFrame = true;
            }

            Stage(PostStage.Turn, ref st);

            // Snapshot pre-overlay buffer so SaveLastFrameToPng can render a fresh
            // watermark via ImageExport (instead of relying on whatever the on-screen
            // ShowWatermark toggle was at upload time). Pooled so we pay one copy per
            // upload instead of one alloc + one copy. Taken AFTER the interior-alpha
            // composite above so "Save Image" / ASCII / the stale-upload fallback
            // capture the SAME honoured pixels the window shows (Transparent mode
            // leaves straight alpha, so a transparent-PNG export still works).
            // Skipped during active video recording — SaveLastFrameToPng is a
            // user-action path that does not fire mid-record.
            if (!_recordingActive)
            {
                if (_uploadPrePool == null || _uploadPrePool.Length < n)
                    _uploadPrePool = GC.AllocateUninitializedArray<uint>(n, pinned: true);
                var pre = _uploadPrePool;
                CopyPixels(dst, pre, n);   // #1763 — in parallel
                _lastPreOverlayBuffer = pre;
            }
            else
            {
                _lastPreOverlayBuffer = null;
            }
            // Real render: the pre-overlay snapshot (or ColorBuffer) is now the
            // authoritative ASCII source again.
            _lastUploadExternal = false;
            Stage(PostStage.PreOverlaySnapshot, ref st);

            // #2265 — the trust overlay: on the shown frame only, after the snapshot that saves and exports read.
            if (TrustOverlay.On) PaintTrustOverlay(dst, w, h);

            // Composite grid + watermark on top of the post-FX buffer so the
            // overlay survives every backend (Windows HWND swap-chain
            // included, where Avalonia.Media overlays are occluded). Only
            // runs when at least one toggle is on.
            // S-X7.5 (2026-06-23) — IsWindows gate dropped; compositor is Skia.
            double exportGuideAspect = ShowExportAspectGuide ? ExportAspectRatio : 0.0;
            // #1240 — the heatmap goes under the grid / watermark, and only
            // while the view is the one it was scored for.
            // #2223 — the heatmap, grid and math overlay map the plane onto a level frame:
            // not drawn over a turned one.
            if (!turnedFrame && ExploreHeatmap is { } heat && heat.Matches(ViewState.CenterX, ViewState.CenterY, ViewState.Zoom))
            {
                try { _overlay.CompositeHeatmap(dst, w, h, heat); }
                catch (Exception ex) { Console.Error.WriteLine($"[FractalRenderHost] Heatmap composite failed: {ex.Message}"); }
            }
            Stage(PostStage.Heatmap, ref st);
            // #1269 — snapshot the box and count this upload together, so the
            // selection-box worker knows whether it drew the latest box.
            (int X, int Y, int W, int H)? selectionBox;
            lock (_selBoxLock)
            {
                selectionBox = _selectionBox ?? MarkerBox;   // #1438 — the drag wins
                Interlocked.Increment(ref _overlayUploads);
            }
            bool showGrid = ShowGrid && !turnedFrame;   // #2223
            if (showGrid || ShowWatermark || selectionBox.HasValue || exportGuideAspect > 0.0)
            {
                try
                {
                    _overlay.Composite(dst, w, h, ViewState,
                        showGrid, ShowWatermark, OverlayContrastLuma,
                        RegionName, ThemeName, ProgramName, ProgramVersion,
                        ActiveWatermark,
                        selectionBox, exportGuideAspect, GridLabels, () => CurrentWatermarkFields(w, h));
                }
                catch (Exception ex)
                {
                    // Overlay must never block the render pipeline.
                    Console.Error.WriteLine($"[FractalRenderHost] Overlay composite failed: {ex.Message}");
                }
            }

            Stage(PostStage.Overlay, ref st);

            // #1734 — the math overlay on a 3D view, on the frame it was captured with (same size:
            // a stereo side-by-side frame is wider and is not drawn on).
            if (MathOverlayEnabled && ViewState.Is3D && _overlay3DFrame is { } of && of.Width == w && of.Height == h)
            {
                try
                {
                    FracturingFog.Rendering.MathOverlay3DRenderer.Draw(dst, of.Camera, of.Depth, ViewState.FractalType,
                        ViewState.FractalParameters, CurrentMathOverlay3D(out bool mo3Pinned), mo3Pinned, DisplayScale);
                }
                catch (Exception ex) { Console.Error.WriteLine($"[FractalRenderHost] 3D math overlay failed: {ex.Message}"); }
            }

            Stage(PostStage.MathOverlay3D, ref st);

            // #1554 — the math overlay, over the grid / watermark.
            if (!turnedFrame && CurrentMathOverlay(out bool moPinned) is { } mo)
            {
                try
                {
                    FracturingFog.Rendering.MathOverlayRenderer.Draw(dst, w, h, ViewState.CenterX, ViewState.CenterY, ViewState.Zoom,
                        ViewState.FractalType, ViewState.FractalParameters.EffectiveJuliaC, mo, moPinned, DisplayScale);
                }
                catch (Exception ex) { Console.Error.WriteLine($"[FractalRenderHost] Math overlay failed: {ex.Message}"); }
            }

            Stage(PostStage.MathOverlay, ref st);

            // #988 — slideshow region cross-fade: blend the frozen outgoing frame
            // over the live one (after grid/watermark so the labels fade too,
            // before the perf HUD so it stays readable). No-op when inactive.
            ApplyTransitionOverlay(dst, w, h);

            Stage(PostStage.Transition, ref st);

            // Perf HUD: composited last so it sits above grid + watermark.
            // Standalone of those toggles — user wants timings even on a
            // bare frame. Sampled phase data from _perfStats.
            // S-X7.5 (2026-06-23) — IsWindows gate dropped; HUD is Skia too.
            if (ShowPerfHud)
            {
                try
                {
                    var snap = _perfStats.Snapshot();
                    string lbl = _calculator!.LastPrecisionLabel;   // #1321 — SP / DD-PT / QD-PT / OD-PT
                    // T3.1: append GPU marker when the SP path actually ran
                    // on the GPU compute kernel this frame. Mirrors the
                    // exact same predicate the calculator uses (toggle on,
                    // kernel present, not HP, zoom within FP32 band) so the
                    // label reads "(GPU)" iff the kernel really did fire.
                    if (_calculator.UseGpuCompute
                        && _calculator.GpuKernel != null
                        && !_calculator.IsHighPrecisionActive
                        && MandelbrotCalculator.Fp32GpuResolves(_calculator.CenterX, _calculator.CenterY,
                               _calculator.Zoom, _calculator.Width, _calculator.Height))   // #1611
                    {
                        lbl += " (GPU)";
                    }
                    // V6 (#82): deep-zoom GPU perturbation marker. Uses the
                    // calculator's own per-frame latch (set only when the kernel
                    // dispatch actually succeeded, cleared on CPU fallback) so
                    // "DD (GPU)" appears iff the deep frame really ran on the GPU.
                    else if (_calculator.LastFrameUsedGpuPerturbation)
                    {
                        lbl += " (GPU)";
                    }
                    var (ctxLines, warnLine) = BuildRenderContextOverlay();
                    _overlay.CompositePerfHud(dst, w, h,
                        snap, HardwareProbe.Summary,
                        w, h, _calculator.MaxIterations, lbl,
                        ctxLines, warnLine);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[FractalRenderHost] Perf HUD composite failed: {ex.Message}");
                }
            }

            Stage(PostStage.PerfHud, ref st);

            // Stop the upload-ms clock here so its value reflects only
            // post-FX + overlay + HUD CPU work, separate from the GPU
            // upload + present cost which is measured below.
            if (ShowPerfHud)
            {
                long uploadEnd = Stopwatch.GetTimestamp();
                _perfStats.RecordUpload((uploadEnd - uploadStart) * 1000.0 / Stopwatch.Frequency);
            }
            long presentStart = ShowPerfHud ? Stopwatch.GetTimestamp() : 0;
            long tracePresentT0 = 0;
            if (traceUploadT0 != 0)   // #1762 — the post pipeline (post-FX, overlays, HUD) is done
            {
                tracePresentT0 = InteractionTrace.Now();
                InteractionTrace.Mark(TraceKind.PostPipeline, _lastPresentedUploadSeq,
                    (tracePresentT0 - traceUploadT0) * 1_000_000 / Stopwatch.Frequency);
            }
            lock (_d3dGate)
            {
                PresentTexture(dst, w, h);
                _renderer.Render();
            }
            if (tracePresentT0 != 0)
                InteractionTrace.Mark(TraceKind.Present, _lastPresentedUploadSeq, InteractionTrace.MicrosSince(tracePresentT0), 0);
            if (ShowPerfHud)
            {
                long presentEnd = Stopwatch.GetTimestamp();
                _perfStats.RecordPresent((presentEnd - presentStart) * 1000.0 / Stopwatch.Frequency);
            }
            _lastUploadedBuffer = dst;
            _lastUploadedWidth = w;
            _lastUploadedHeight = h;
            // S-X9g (2026-06-27) — full-res upload is also "what's on screen
            // right now"; mirror into the presented-buffer tracker so the
            // next stale-upload pulls from the freshest content. Cheap —
            // same pointer, no copy.
            _lastPresentedBuffer = dst;
            _lastPresentedWidth = w;
            _lastPresentedHeight = h;

            if (st != 0) st = InteractionTrace.Now();   // #1763 — Present is traced on its own
            // S-X9d (2026-06-27) — keep a separate full-res snapshot for the
            // stale-upload fallback. Updated only when this frame matches the
            // current target dims so progressive ¼/½ previews don't clobber
            // it. Source is _lastPreOverlayBuffer (= dst before grid/water/
            // selection-box composite) so SetSelectionBox can repaint over
            // it without double-stamping the overlay. Allocated lazily and
            // grown like the other pinned pools. Skip if no pre-overlay
            // snapshot was taken (recording mode suppresses it).
            if (w == _displayWidth && h == _displayHeight   // #2223: window-sized, also when turned
                && _lastPreOverlayBuffer != null)
            {
                // #1763 — swap instead of copying (it was a third full-frame copy: 2.5 ms at 4K).
                // The snapshot just taken becomes the full-res one, and the old full-res buffer
                // is the pool the next upload snapshots into, so the two are never the same
                // array: a preview-size upload writes the pool and leaves this one alone.
                // Everything reading either buffer does so under _uploadGate.
                if (!ReferenceEquals(_lastFullResBuffer, _lastPreOverlayBuffer))
                {
                    var oldFull = _lastFullResBuffer;
                    _lastFullResBuffer = _lastPreOverlayBuffer;
                    _uploadPrePool = oldFull;
                }
                _lastFullResWidth = w;
                _lastFullResHeight = h;
            }
            Stage(PostStage.FullResSnapshot, ref st);
            } // _uploadGate

            // Every upload path funnels through here — full calculations, the
            // post-FX / adaptive repaints, alpha/relief recomposites. Signal
            // buffer consumers (the live ASCII view) AFTER the gate releases so
            // their pull re-locks cleanly and sees the fresh _lastPreOverlayBuffer.
            FrameBufferChanged?.Invoke(this, EventArgs.Empty);
        }

        // S-X9 (2026-06-27) — see UploadProcessedBuffer for activation gate.
        // Reports managed-heap bytes, working set, and per-generation GC
        // collection counts. First sample at a real surface (W,H > 64) is
        // the baseline; subsequent logs print delta-from-baseline.
        //
        // S-X9b (2026-06-27) — baseline gating + forced-GC option.
        //   * Skip the ctor's 1×1 dummy frame so warm-up isn't counted as
        //     leak.
        //   * FF_LEAK_DEBUG_FORCEGC=1 runs a blocking Gen-2 collect so
        //     "retained" reflects only objects the GC can't reclaim.
        //     Compare retained-Δ vs managed-Δ to separate transient churn
        //     from real leaks. Off by default — forcing gen-2 blocks every
        //     thread for tens of ms.
        private void LeakDiagSample(int w, int h)
        {
            if (!_leakDiagBaselineTaken && (w < 65 || h < 65)) return;

            long frame = System.Threading.Interlocked.Increment(ref _leakDiagFrame) - 1;
            // S-X9f (2026-06-27) — also log the first 5 frames after baseline
            // unconditionally. One-shot user actions (region jump from combo,
            // theme pick) produce just 1-4 uploads; if those land between
            // modulo hits at the default EVERY=30 the diag drops them silently
            // and the user reports "no log lines fired" for what looked like a
            // bypass bug. Burst window guarantees those single triggers show
            // up in the log.
            if (_leakDiagBaselineTaken && frame >= 6 && (frame % s_leakDiagEvery) != 0) return;

            long managed = GC.GetTotalMemory(forceFullCollection: false);
            long retained = s_leakDiagForceGc
                ? GC.GetTotalMemory(forceFullCollection: true)
                : managed;
            int g0 = GC.CollectionCount(0);
            int g1 = GC.CollectionCount(1);
            int g2 = GC.CollectionCount(2);
            long ws;
            try { ws = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64; }
            catch { ws = -1; }

            if (!_leakDiagBaselineTaken)
            {
                _leakDiagBaselineTaken = true;
                _leakDiagBaselineManagedBytes = managed;
                _leakDiagBaselineRetainedBytes = retained;
                _leakDiagBaselineWorkingSet = ws;
                _leakDiagBaselineGen0 = g0;
                _leakDiagBaselineGen1 = g1;
                _leakDiagBaselineGen2 = g2;
                Console.Error.WriteLine(
                    s_leakDiagForceGc
                        ? $"[FF_LEAK] baseline f={frame} {w}x{h} managed={managed / (1024 * 1024)}MB retained={retained / (1024 * 1024)}MB ws={(ws < 0 ? -1 : ws / (1024 * 1024))}MB g0={g0} g1={g1} g2={g2}"
                        : $"[FF_LEAK] baseline f={frame} {w}x{h} managed={managed / (1024 * 1024)}MB ws={(ws < 0 ? -1 : ws / (1024 * 1024))}MB g0={g0} g1={g1} g2={g2}");
                return;
            }

            long dManaged = managed - _leakDiagBaselineManagedBytes;
            long dRetained = retained - _leakDiagBaselineRetainedBytes;
            long dWs = ws < 0 ? 0 : ws - _leakDiagBaselineWorkingSet;
            Console.Error.WriteLine(
                s_leakDiagForceGc
                    ? $"[FF_LEAK] f={frame} {w}x{h} managed={managed / (1024 * 1024)}MB (Δ{dManaged / (1024 * 1024):+#;-#;0}) retained={retained / (1024 * 1024)}MB (Δ{dRetained / (1024 * 1024):+#;-#;0}) ws={(ws < 0 ? -1 : ws / (1024 * 1024))}MB (Δ{dWs / (1024 * 1024):+#;-#;0}) g0={g0 - _leakDiagBaselineGen0} g1={g1 - _leakDiagBaselineGen1} g2={g2 - _leakDiagBaselineGen2}"
                    : $"[FF_LEAK] f={frame} {w}x{h} managed={managed / (1024 * 1024)}MB (Δ{dManaged / (1024 * 1024):+#;-#;0}) ws={(ws < 0 ? -1 : ws / (1024 * 1024))}MB (Δ{dWs / (1024 * 1024):+#;-#;0}) g0={g0 - _leakDiagBaselineGen0} g1={g1 - _leakDiagBaselineGen1} g2={g2 - _leakDiagBaselineGen2}");
        }

        /// <summary>
        /// Vectorized brightness/contrast inner loop. Processes 8 BGRA
        /// pixels per Vector256 step. Returns the next index to continue
        /// scalar processing from.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        /// <summary>Builds the 256-entry byte gamma LUT for the live image
        /// gamma slider (F6 part 2). Slider maps to gamma = 2^(slider/100)
        /// (+100→2 brightens, −100→0.5 darkens); the LUT stores
        /// <c>round(pow(v/255, 1/gamma) * 255)</c>.</summary>
        private static byte[] BuildGammaLut(int gammaSlider)
        {
            double gammaValue = Math.Pow(2.0, gammaSlider / 100.0);
            double exp = 1.0 / gammaValue;
            var lut = new byte[256];
            for (int v = 0; v < 256; v++)
            {
                double outN = Math.Pow(v / 255.0, exp);
                int o = (int)(outN * 255.0 + 0.5);
                lut[v] = (byte)Math.Clamp(o, 0, 255);
            }
            return lut;
        }

        private static int ProcessRowSimd(
            uint[] src, uint[] dst, int start, int end,
            float contrastFactor, float brightnessOffset255)
        {
            int vecLen = Vector256<uint>.Count;
            if (vecLen != 8 || end - start < vecLen) return start;

            var maskFF       = Vector256.Create((uint)0xFF);
            var alpha        = Vector256.Create((uint)0xFF000000);
            var contrastV    = Vector256.Create(contrastFactor);
            var halfV        = Vector256.Create(127.5f);
            var brightnessV  = Vector256.Create(brightnessOffset255);
            var zeroF        = Vector256<float>.Zero;
            var max255F      = Vector256.Create(255f);

            int i = start;
            int simdEnd = end - vecLen;

            // T3.3 — non-temporal stores when dst[start] is 32-byte aligned.
            // Each step writes 32 bytes (8 uints) so alignment is preserved
            // across the loop. The post-FX buffer is consumed by GPU upload
            // immediately — no CPU re-read — so bypassing the cache saves
            // L2 eviction pressure on 4K renders. One-time check up front
            // keeps the branch out of the hot loop.
            bool useNonTemp;
            unsafe
            {
                useNonTemp = (((nint)System.Runtime.CompilerServices.Unsafe.AsPointer(ref dst[start])) & 31) == 0;
            }

            if (useNonTemp)
            {
                unsafe
                {
                    fixed (uint* pDst = &dst[0])
                    {
                        for (; i <= simdEnd; i += vecLen)
                        {
                            var packed = Vector256.LoadUnsafe(ref src[i]);
                            var bI = (packed & maskFF).AsInt32();
                            var gI = ((packed >> 8)  & maskFF).AsInt32();
                            var rI = ((packed >> 16) & maskFF).AsInt32();
                            var b = Vector256.ConvertToSingle(bI);
                            var g = Vector256.ConvertToSingle(gI);
                            var r = Vector256.ConvertToSingle(rI);
                            b = (b - halfV) * contrastV + halfV + brightnessV;
                            g = (g - halfV) * contrastV + halfV + brightnessV;
                            r = (r - halfV) * contrastV + halfV + brightnessV;
                            b = Vector256.Max(zeroF, Vector256.Min(max255F, b));
                            g = Vector256.Max(zeroF, Vector256.Min(max255F, g));
                            r = Vector256.Max(zeroF, Vector256.Min(max255F, r));
                            var bU = Vector256.ConvertToInt32(b).AsUInt32();
                            var gU = Vector256.ConvertToInt32(g).AsUInt32() << 8;
                            var rU = Vector256.ConvertToInt32(r).AsUInt32() << 16;
                            var result = alpha | rU | gU | bU;
                            result.StoreAlignedNonTemporal(pDst + i);
                        }
                    }
                }
            }
            else
            {
                for (; i <= simdEnd; i += vecLen)
                {
                    var packed = Vector256.LoadUnsafe(ref src[i]);
                    var bI = (packed & maskFF).AsInt32();
                    var gI = ((packed >> 8)  & maskFF).AsInt32();
                    var rI = ((packed >> 16) & maskFF).AsInt32();
                    var b = Vector256.ConvertToSingle(bI);
                    var g = Vector256.ConvertToSingle(gI);
                    var r = Vector256.ConvertToSingle(rI);
                    b = (b - halfV) * contrastV + halfV + brightnessV;
                    g = (g - halfV) * contrastV + halfV + brightnessV;
                    r = (r - halfV) * contrastV + halfV + brightnessV;
                    b = Vector256.Max(zeroF, Vector256.Min(max255F, b));
                    g = Vector256.Max(zeroF, Vector256.Min(max255F, g));
                    r = Vector256.Max(zeroF, Vector256.Min(max255F, r));
                    var bU = Vector256.ConvertToInt32(b).AsUInt32();
                    var gU = Vector256.ConvertToInt32(g).AsUInt32() << 8;
                    var rU = Vector256.ConvertToInt32(r).AsUInt32() << 16;
                    var result = alpha | rU | gU | bU;
                    result.StoreUnsafe(ref dst[i]);
                }
            }
            return i;
        }

        /// <inheritdoc/>
        public void Present()
        {
            if (_disposed) return;
            lock (_d3dGate)
            {
                long presT0 = InteractionTrace.Enabled ? InteractionTrace.Now() : 0;   // #1762
                _renderer.Render();
                if (presT0 != 0) InteractionTrace.Mark(TraceKind.Present, -1, InteractionTrace.MicrosSince(presT0), PresentStageRepresent);
            }
        }

        /// <summary>#2467 — the pictures on their way to the views the user interface draws.</summary>
        public PictureMailbox? Pictures => _renderer.Pictures;

        // Pictures given to the renderer so far; under _d3dGate.
        private long _presented;

        /// <summary>#2439 — show the last picture again, after the surface changed the way it
        /// shows pictures, or (#2467) after a view appeared: neither has seen it yet.</summary>
        public void ShowLastPictureAgain()
        {
            if (_disposed) return;
            long before;
            lock (_d3dGate) before = _presented;
            var last = SnapshotPresentedFrame(out int w, out int h);
            lock (_d3dGate)
            {
                if (_disposed) return;
                // One that came in between is newer than the copy, and everybody has got it.
                if (last.Length > 0 && _presented == before) PresentTexture(last, w, h);
                _renderer.Render();
            }
        }

        // #1762 — Present records that are not a calculated frame (B; stages are >= 0).
        private const int PresentStageRepresent = -1, PresentStageResize = -2, PresentStageExternal = -3;

        /// <inheritdoc/>
        public uint[] SnapshotFrame(out int width, out int height)
        {
            // _lastUploadedBuffer is now a pooled scratch that gets overwritten
            // by the next UploadProcessedBuffer — take _uploadGate so the copy
            // is coherent.
            lock (_uploadGate)
            {
                var buf = _lastUploadedBuffer;
                if (buf == null)
                {
                    // No frame uploaded yet — still surface the renderer's
                    // current target size so callers (slideshow cold start)
                    // can size a fade-in source. Buffer stays empty so
                    // length-guarded cross-fade paths fall through.
                    width = _displayWidth;     // #2223: the window, also when turned
                    height = _displayHeight;
                    return Array.Empty<uint>();
                }
                width = _lastUploadedWidth;
                height = _lastUploadedHeight;
                int n = width * height;
                var copy = new uint[n];
                Array.Copy(buf, copy, n);
                return copy;
            }
        }

        /// <inheritdoc/>
        public uint[] SnapshotPresentedFrame(out int width, out int height)
        {
            // #2067: previews write _lastPresentedBuffer outside _uploadGate; a
            // copy racing the next preview can mix two previews, which only
            // costs one mirrored frame (the next FrameLanded repaints it).
            lock (_uploadGate)
            {
                var buf = _lastPresentedBuffer;
                int w = _lastPresentedWidth, h = _lastPresentedHeight;
                if (buf == null || w <= 0 || h <= 0 || buf.Length < (long)w * h)
                    return SnapshotFrame(out width, out height);
                width = w;
                height = h;
                var copy = new uint[w * h];
                Array.Copy(buf, copy, copy.Length);
                return copy;
            }
        }

        /// <inheritdoc/>
        public void PresentBuffer(uint[] bgra, int width, int height)
        {
            if (_disposed || bgra == null || width <= 0 || height <= 0) return;
            if (bgra.Length < (long)width * height) return;
            lock (_d3dGate)
            {
                long presT0 = InteractionTrace.Enabled ? InteractionTrace.Now() : 0;   // #1762
                PresentTexture(bgra, width, height);
                _renderer.Render();
                if (presT0 != 0) InteractionTrace.Mark(TraceKind.Present, -1, InteractionTrace.MicrosSince(presT0), PresentStageExternal);
            }
            _lastUploadedBuffer = bgra;
            _lastUploadedWidth = width;
            _lastUploadedHeight = height;
            // S-X9g — external present is also "current screen content".
            _lastPresentedBuffer = bgra;
            _lastPresentedWidth = width;
            _lastPresentedHeight = height;
            // Route the ASCII source to this presented buffer (see field note) —
            // _lastPreOverlayBuffer still points at the previous real render.
            _lastUploadExternal = true;
            // A live ASCII view mirrors the buffer via FrameBufferChanged. An
            // external present (slideshow cross-fade steps, etc.) mutates
            // _lastUploadedBuffer — the ASCII source — without going through
            // UploadProcessedBuffer, so fire the event here too or Terminal Mode
            // would snap between committed frames instead of cross-fading.
            FrameBufferChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Encode the most-recently-uploaded BGRA buffer to a PNG file at the
        /// given path. The saved image always carries the program watermark
        /// (region/theme + program-name sub-line) regardless of the on-screen
        /// <see cref="ShowWatermark"/> toggle — parity with the legacy
        /// WinForms screenshot flow in ImageCapture.cs. No-op when no frame
        /// has been rendered yet. Cross-platform via SkiaSharp in
        /// ImageExport.SavePixelsToFile (Phase X.A / Slice A.7).
        /// </summary>
        public void SaveLastFrameToPng(string path)
            => SaveLastFrame(path, FracturingFog.Imaging.ImageFileFormat.Png);

        /// <summary>
        /// Encode the most-recent rendered frame to <paramref name="path"/> in
        /// <paramref name="format"/>. <see cref="FracturingFog.Imaging.ImageFileFormat.Auto"/>
        /// (the default) infers the encoder from the file extension — including
        /// <c>.exr</c>, which routes through the scene-linear <see cref="FracturingFog.Imaging.OpenExrWriter"/>
        /// (roadmap S7) rather than Skia and carries no display watermark. All
        /// other extensions go through the SkiaSharp save path with the resolved
        /// watermark, identical to the legacy PNG screenshot. No-op before the
        /// first frame. <see cref="SaveLastFrameToPng"/> forwards here with an
        /// explicit PNG token for the sequence/back-compat callers.
        /// </summary>
        public void SaveLastFrame(
            string path,
            FracturingFog.Imaging.ImageFileFormat format = FracturingFog.Imaging.ImageFileFormat.Auto)
        {
            if (_disposed) return;
            if (string.IsNullOrEmpty(path)) return;
            FinishLiveDenoise(30000);   // #1392 — save the denoised frame, not the raw one
            // S-X7.4 (2026-06-23) — IsWindows gate dropped. The underlying
            // ImageExport.SavePixelsToFile is SkiaSharp end-to-end; the old
            // gate dates from before that migration when this method called
            // System.Drawing-bound encoder paths.

            // Prefer the pre-overlay snapshot so a fresh watermark renders at
            // file resolution instead of double-stamping the buffer's already-
            // composited one. Fall back to the post-upload buffer if no
            // pre-snapshot was captured (e.g. an externally-presented frame).
            // Copy out under _uploadGate because the source is now pooled
            // and will be overwritten by the next upload.
            uint[]? buf;
            int w, h;
            lock (_uploadGate)
            {
                var src = _lastPreOverlayBuffer ?? _lastUploadedBuffer;
                w = _lastUploadedWidth; h = _lastUploadedHeight;
                if (src == null || w <= 0 || h <= 0) return;
                int n = w * h;
                buf = new uint[n];
                Array.Copy(src, buf, n);
                if (TrustOverlay is { On: true, InExports: true }) PaintTrustOverlay(buf, w, h);   // #2265
            }

            // Resolve through the shared chain. ActiveWatermark = non-null when
            // the shell has pushed a custom watermark in via the precedence
            // resolver; null = legacy default path (region/theme + auto contrast).
            var auto = FracturingFog.Imaging.ImageExport.ComputeContrastColor(
                System.Drawing.Color.White, watermark: true, pixels: buf, imgW: w, imgH: h);
            var defaultText = new FracturingFog.Models.RgbDef(auto.R, auto.G, auto.B);
            var wm = FracturingFog.Imaging.WatermarkResolver.Resolve(
                activeCustom: ActiveWatermark,
                regionEmbedded: null,
                overrideRegionWatermark: ActiveWatermark != null,
                useCustomWatermark: ActiveWatermark != null,
                regionName: RegionName ?? string.Empty,
                themeName: ThemeName ?? string.Empty,
                programName: ProgramName ?? "Fracturing Fog",
                programVersion: ProgramVersion ?? string.Empty,
                defaultTextColor: defaultText,
                fields: () => CurrentWatermarkFields(w, h));

            FracturingFog.Imaging.ImageExport.SavePixelsToFile(
                buf, w, h, path, format,
                wm);
        }

        /// <summary>
        /// Render the most-recently-uploaded frame as character/text art (#226)
        /// and write it to <paramref name="path"/>. Consumes the real
        /// <see cref="FracturingFog.Interefaces.IColorMap"/> output — the same
        /// pre-overlay BGRA buffer the screenshot path uses — so the colored
        /// formats (ANSI / half-block / HTML / SVG) tint from the active theme.
        /// When the active calculator exposes an <see cref="Interefaces.IHeightFieldSource"/>
        /// smooth field at matching dimensions it drives the glyph ramp
        /// (banding-free); otherwise the exporter falls back to pixel luminance.
        /// The resolved watermark is stamped into every format as character-art ink
        /// (#241), matching the always-on watermark on the PNG/video paths. No-op
        /// before the first frame.
        /// </summary>
        public void SaveLastFrameAsAsciiArt(
            string path, FracturingFog.Imaging.AsciiArtOptions options)
        {
            if (_disposed) return;
            if (string.IsNullOrEmpty(path) || options == null) return;
            if (!TryGetAsciiSource(out var buf, out var smooth, out int w, out int h)) return;
            // Stamp the same resolved watermark every other export surface uses.
            // Explicit export always carries it (parity with SaveLastFrameToPng /
            // video), independent of the live-terminal ShowWatermark toggle.
            options.Watermark = BuildAsciiWatermark(w, h);
            options.WatermarkStyle = AsciiWatermarkStyle;
            FracturingFog.Imaging.AsciiArtRenderer.WriteToFile(buf, smooth, w, h, options, path);
        }

        /// <inheritdoc/>
        // Persistent cross-frame state for the stateful ASCII FX (rain / particles
        // / trails). The host owns it because the UI shell can't reference the
        // Engine-side AsciiFxState; the live pump just passes settings each frame.
        private FracturingFog.Imaging.AsciiFxState? _asciiFxState;

        // Live ASCII recording (#230): while active, every RenderLastFrameAscii
        // captures its FX'd grid at wall-clock cadence, so whatever is animating
        // (zoom video / Scene / slideshow / interactive) is recorded frame-by-frame.
        private readonly object _liveRecLock = new();
        private FracturingFog.Imaging.AsciiAnimationRecorder? _liveRec;      // capturing now
        private FracturingFog.Imaging.AsciiAnimationRecorder? _liveRecPending; // stopped, awaiting save
        private readonly System.Diagnostics.Stopwatch _liveRecClock = new();
        private double _liveRecLast;
        private const int MaxLiveRecFrames = 3600; // ~2 min at 30fps — bounds memory

        /// <summary>True while a live ASCII recording is actively capturing.</summary>
        public bool IsLiveAsciiRecording { get { lock (_liveRecLock) return _liveRec != null; } }

        /// <summary>Start capturing the live ASCII frames. Discards any prior
        /// (active or pending) capture.</summary>
        public void BeginLiveAsciiRecording()
        {
            lock (_liveRecLock)
            {
                _liveRec = new FracturingFog.Imaging.AsciiAnimationRecorder();
                _liveRecPending = null;
                _liveRecClock.Restart();
                _liveRecLast = 0.0;
            }
        }

        /// <summary>Freeze the capture (no more frames appended) and hold it as
        /// pending for a save. Returns the captured frame count.</summary>
        public int StopLiveAsciiRecording()
        {
            lock (_liveRecLock)
            {
                _liveRecClock.Stop();
                _liveRecPending = _liveRec;
                _liveRec = null;
                return _liveRecPending?.FrameCount ?? 0;
            }
        }

        /// <summary>Serialise the pending recording to a text container
        /// ("cast" / "svg" / "ans"). Null if none pending / empty.</summary>
        public string? SerializePendingRecording(string format)
        {
            FracturingFog.Imaging.AsciiAnimationRecorder? rec;
            lock (_liveRecLock) rec = _liveRecPending;
            if (rec == null || rec.FrameCount == 0) return null;
            var fmt = format?.ToLowerInvariant() switch
            {
                "svg" => FracturingFog.Imaging.AsciiAnimationFormat.AnimatedSvg,
                "ans" => FracturingFog.Imaging.AsciiAnimationFormat.AnsiSequence,
                _      => FracturingFog.Imaging.AsciiAnimationFormat.AsciinemaCast,
            };
            return rec.Serialize(fmt, new FracturingFog.Imaging.AsciiArtOptions());
        }

        /// <summary>The pending recording's grids for the MP4 exporter. Null if
        /// none pending / empty.</summary>
        public System.Collections.Generic.IReadOnlyList<FracturingFog.Render.AsciiFrame>? PendingRecordingFrames()
        {
            FracturingFog.Imaging.AsciiAnimationRecorder? rec;
            lock (_liveRecLock) rec = _liveRecPending;
            if (rec == null || rec.FrameCount == 0) return null;
            return rec.ExportFrames();
        }

        /// <summary>Drop the pending recording (save cancelled).</summary>
        public void ClearPendingRecording() { lock (_liveRecLock) _liveRecPending = null; }

        // Resolve the same watermark payload every other surface uses, for the
        // ASCII painter. The default (non-custom) text colour is a bright neutral
        // rather than the per-pixel auto-contrast the raster path samples — a
        // Terminal watermark is monochrome ink over the character art, and the
        // grid has no stable "lower-right patch" to sample at cell resolution.
        private FracturingFog.Imaging.WatermarkRender BuildAsciiWatermark(int w, int h)
            => FracturingFog.Imaging.WatermarkResolver.Resolve(
                activeCustom: ActiveWatermark,
                regionEmbedded: null,
                overrideRegionWatermark: ActiveWatermark != null,
                useCustomWatermark: ActiveWatermark != null,
                regionName: RegionName ?? string.Empty,
                themeName: ThemeName ?? string.Empty,
                programName: ProgramName ?? "Fracturing Fog",
                programVersion: ProgramVersion ?? string.Empty,
                defaultTextColor: new FracturingFog.Models.RgbDef(230, 230, 230),
                fields: () => CurrentWatermarkFields(w, h));

        /// <inheritdoc/>
        public uint[]? RenderWatermarkPreview(FracturingFog.Models.WatermarkDef def, WatermarkPreview on, int maxWidth, int maxHeight, out int width, out int height)
        {
            width = height = 0;
            uint[] frame;
            int w, h;
            if (on == WatermarkPreview.Sample)
            {
                (w, h) = (maxWidth, maxHeight);
                frame = new uint[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        // Dark to light, with some detail for the letters to stand on.
                        double v = 0.06 + 0.86 * x / w + 0.05 * Math.Sin(x * 0.045 + 6 * Math.Sin(y * 0.021));
                        frame[y * w + x] = 0xFF000000u | (uint)(255 * Math.Clamp(v * 0.92, 0, 1)) << 16 | (uint)(255 * Math.Clamp(v * 0.97, 0, 1)) << 8 | (uint)(255 * Math.Clamp(v + 0.05, 0, 1));
                    }
            }
            else
            {
                // Before the overlays, as a saved picture: the shown frame has the live watermark on it already.
                lock (_uploadGate)
                {
                    var src = _lastPreOverlayBuffer ?? _lastUploadedBuffer;
                    (w, h) = (_lastUploadedWidth, _lastUploadedHeight);
                    if (src == null || w <= 1 || h <= 1 || src.Length < w * h) return null;
                    frame = src.AsSpan(0, w * h).ToArray();
                }
            }
            // The size the watermark is laid out for: the screen's, or a saved picture's.
            var (fullW, fullH) = on == WatermarkPreview.Saved ? (3840, 2160) : (w, h);
            double fit = Math.Min(1.0, Math.Min(maxWidth / (double)fullW, maxHeight / (double)fullH));
            width = Math.Max(2, (int)Math.Round(fullW * fit));
            height = Math.Max(2, (int)Math.Round(fullH * fit));
            var wm = FracturingFog.Imaging.WatermarkResolver.Resolve(def, null, true, true, "", "",
                ProgramName ?? "Fracturing Fog", ProgramVersion ?? "", new FracturingFog.Models.RgbDef(255, 255, 255), () => CurrentWatermarkFields(fullW, fullH));
            float? scale = on == WatermarkPreview.Saved ? null : on == WatermarkPreview.Screen ? (float)DisplayScale : 1f;
            return FracturingFog.Imaging.WatermarkPainterSkia.PaintPreview(frame, w, h, wm, fullW, fullH, width, height, scale,
                on == WatermarkPreview.Screen ? OverlayContrastLuma < 128 ? new FracturingFog.Models.RgbaDef(0, 0, 0, 120) : new FracturingFog.Models.RgbaDef(255, 255, 255, 120) : null);
        }

        /// <summary>#1546 — the view's watermark field values for a picture of this size.</summary>
        private FracturingFog.Imaging.WatermarkFields CurrentWatermarkFields(int w, int h)
            => FracturingFog.Imaging.WatermarkFields.Of(ViewState, RegionName, ThemeName,
                _calculator.MaxIterations > 0 ? _calculator.MaxIterations : ViewState.Quality.ComputeIterationsLog10(ViewState.ZoomLog10), w, h);

        public FracturingFog.Render.AsciiFrame? RenderLastFrameAscii(
            int columns, double cellAspect, bool color, bool invert, bool fineRamp,
            bool rampFromColor = false, FracturingFog.Imaging.AsciiFxSettings? fx = null)
        {
            if (_disposed) return null;
            if (!TryGetAsciiSource(out var buf, out var smooth, out int w, out int h)) return null;

            var opt = new FracturingFog.Imaging.AsciiArtOptions
            {
                Format = FracturingFog.Imaging.AsciiArtFormat.PlainText, // grid producer ignores format
                Columns = Math.Max(1, columns),
                CellAspect = cellAspect > 0.1 ? cellAspect : 2.0,
                Invert = invert,
                UseSmoothField = true,
                RampFromColorLuma = rampFromColor,
                Ramp = fineRamp
                    ? FracturingFog.Imaging.AsciiArtOptions.FineRamp
                    : new FracturingFog.Imaging.AsciiArtOptions().Ramp,
            };

            var cells = FracturingFog.Imaging.AsciiArtRenderer.RenderCells(
                buf, smooth, w, h, opt, out int cols, out int rows);

            // ASCII-native FX (#229): transform the cell grid in place. The full
            // effect set arrives in `fx`; the host supplies the persistent state
            // for the stateful effects.
            if (fx != null && fx.AnyEnabled)
            {
                var state = fx.NeedsState ? (_asciiFxState ??= new FracturingFog.Imaging.AsciiFxState()) : null;
                FracturingFog.Imaging.AsciiFxChain.Apply(cells, cols, rows, opt.Ramp, fx, state);
            }

            // ASCII watermark (#241): stamp last, over the FX, so it stays legible.
            // Live Terminal honours the same ShowWatermark toggle as the render
            // window; stamped before the recording capture so REC is WYSIWYG.
            if (ShowWatermark)
                FracturingFog.Imaging.AsciiWatermark.Stamp(
                    cells, cols, rows, BuildAsciiWatermark(w, h), AsciiWatermarkStyle);

            // Live recording (#230): append this exact grid at wall-clock cadence.
            lock (_liveRecLock)
            {
                if (_liveRec != null && _liveRec.FrameCount < MaxLiveRecFrames)
                {
                    double now = _liveRecClock.Elapsed.TotalSeconds;
                    double hold = now - _liveRecLast;
                    _liveRecLast = now;
                    try { _liveRec.AddFrame(cells, cols, rows, hold); }
                    catch { /* grid-size change mid-record: skip the odd frame */ }
                }
            }

            int n = cols * rows;
            var glyphs = new char[n];
            uint[] colors = color ? new uint[n] : System.Array.Empty<uint>();
            for (int i = 0; i < n; i++)
            {
                var c = cells[i];
                glyphs[i] = c.Glyph;
                if (color) colors[i] = ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            }
            return new FracturingFog.Render.AsciiFrame(cols, rows, glyphs, colors, color);
        }

        /// <inheritdoc/>
        public string? RecordAsciiAnimation(
            int columns, double cellAspect, bool invert, bool fineRamp, bool rampFromColor,
            FracturingFog.Imaging.AsciiFxSettings fx, int frames, double fps, string format)
        {
            if (_disposed || fx is null) return null;
            if (frames <= 0) frames = 1;
            if (fps <= 0) fps = 12.0;
            if (!TryGetAsciiSource(out var buf, out var smooth, out int w, out int h)) return null;

            var opt = new FracturingFog.Imaging.AsciiArtOptions
            {
                Format = FracturingFog.Imaging.AsciiArtFormat.PlainText,
                Columns = Math.Max(1, columns),
                CellAspect = cellAspect > 0.1 ? cellAspect : 2.0,
                Invert = invert,
                UseSmoothField = true,
                RampFromColorLuma = rampFromColor,
                Ramp = fineRamp
                    ? FracturingFog.Imaging.AsciiArtOptions.FineRamp
                    : new FracturingFog.Imaging.AsciiArtOptions().Ramp,
            };

            // Re-render the same last frame each step, advancing the FX clock so
            // the animated effects play out, and accumulate into the recorder.
            var rec = new FracturingFog.Imaging.AsciiAnimationRecorder();
            RecordAsciiInto(buf, smooth, w, h, opt, fx, frames, fps,
                (cells, cols, rows, dt) => rec.AddFrame(cells, cols, rows, dt),
                BuildAsciiWatermark(w, h), AsciiWatermarkStyle);

            var fmt = format?.ToLowerInvariant() switch
            {
                "svg" => FracturingFog.Imaging.AsciiAnimationFormat.AnimatedSvg,
                "ans" => FracturingFog.Imaging.AsciiAnimationFormat.AnsiSequence,
                _      => FracturingFog.Imaging.AsciiAnimationFormat.AsciinemaCast,
            };
            return rec.Serialize(fmt, opt);
        }

        /// <inheritdoc/>
        public System.Collections.Generic.IReadOnlyList<FracturingFog.Render.AsciiFrame>? RecordAsciiFrames(
            int columns, double cellAspect, bool invert, bool fineRamp, bool rampFromColor,
            FracturingFog.Imaging.AsciiFxSettings fx, int frames, double fps)
        {
            if (_disposed || fx is null) return null;
            if (frames <= 0) frames = 1;
            if (fps <= 0) fps = 12.0;
            if (!TryGetAsciiSource(out var buf, out var smooth, out int w, out int h)) return null;

            var opt = BuildAsciiOptions(columns, cellAspect, invert, fineRamp, rampFromColor);
            var list = new System.Collections.Generic.List<FracturingFog.Render.AsciiFrame>(frames);
            RecordAsciiInto(buf, smooth, w, h, opt, fx, frames, fps, (cells, cols, rows, dt) =>
            {
                int n = cols * rows;
                var glyphs = new char[n];
                var colors = new uint[n];
                for (int i = 0; i < n; i++)
                {
                    var c = cells[i];
                    glyphs[i] = c.Glyph;
                    colors[i] = ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
                }
                list.Add(new FracturingFog.Render.AsciiFrame(cols, rows, glyphs, colors, true));
            },
            BuildAsciiWatermark(w, h), AsciiWatermarkStyle);
            return list;
        }

        private static FracturingFog.Imaging.AsciiArtOptions BuildAsciiOptions(
            int columns, double cellAspect, bool invert, bool fineRamp, bool rampFromColor) =>
            new()
            {
                Format = FracturingFog.Imaging.AsciiArtFormat.PlainText,
                Columns = Math.Max(1, columns),
                CellAspect = cellAspect > 0.1 ? cellAspect : 2.0,
                Invert = invert,
                UseSmoothField = true,
                RampFromColorLuma = rampFromColor,
                Ramp = fineRamp
                    ? FracturingFog.Imaging.AsciiArtOptions.FineRamp
                    : new FracturingFog.Imaging.AsciiArtOptions().Ramp,
            };

        // Shared record loop: re-render the same last frame `frames` times,
        // advancing the FX + transition clocks by 1/fps each step, and hand each
        // FX'd cell grid to `sink`. A fresh AsciiFxState keeps it deterministic.
        private static void RecordAsciiInto(
            uint[] buf, float[]? smooth, int w, int h,
            FracturingFog.Imaging.AsciiArtOptions opt, FracturingFog.Imaging.AsciiFxSettings fx,
            int frames, double fps,
            System.Action<FracturingFog.Imaging.AsciiCell[], int, int, double> sink,
            FracturingFog.Imaging.WatermarkRender? watermark = null,
            FracturingFog.Imaging.AsciiWatermarkStyle watermarkStyle =
                FracturingFog.Imaging.AsciiWatermarkStyle.Block)
        {
            var state = fx.NeedsState ? new FracturingFog.Imaging.AsciiFxState() : null;
            double dt = 1.0 / fps;
            for (int f = 0; f < frames; f++)
            {
                var cells = FracturingFog.Imaging.AsciiArtRenderer.RenderCells(
                    buf, smooth, w, h, opt, out int cols, out int rows);
                fx.TimeSeconds = f * dt;
                fx.TransitionTimeSeconds = f * dt;
                if (fx.AnyEnabled)
                    FracturingFog.Imaging.AsciiFxChain.Apply(cells, cols, rows, opt.Ramp, fx, state);
                // Export always carries the watermark, matching image / video save.
                if (watermark != null)
                    FracturingFog.Imaging.AsciiWatermark.Stamp(
                        cells, cols, rows, watermark, watermarkStyle);
                sink(cells, cols, rows, dt);
            }
        }

        // Shared source selection for both the ASCII file export (#226) and the
        // live ASCII display (#227): the real IColorMap pre-overlay BGRA buffer
        // plus the smooth iteration field read off whichever calculator produced
        // the last frame (alt for non-Mandelbrot types, else the concrete
        // primary), only when its dimensions match the uploaded buffer (deep-zoom
        // / MSAA / preview paths can mismatch — the exporter falls back to luma).
        private bool TryGetAsciiSource(
            out uint[] buf, out float[]? smooth, out int w, out int h)
        {
            buf = System.Array.Empty<uint>(); smooth = null; w = 0; h = 0;
            lock (_uploadGate)
            {
                // Prefer the clean pre-overlay snapshot so ASCII doesn't sample
                // baked-in grid/watermark pixels — EXCEPT after an external
                // present (slideshow blend), where that snapshot is a stale
                // committed frame and the presented buffer is the live content.
                var src = _lastUploadExternal
                    ? _lastUploadedBuffer
                    : (_lastPreOverlayBuffer ?? _lastUploadedBuffer);
                w = _lastUploadedWidth; h = _lastUploadedHeight;
                if (src == null || w <= 0 || h <= 0) { w = h = 0; return false; }
                int n = w * h;
                buf = new uint[n];
                Array.Copy(src, buf, n);
            }

            IFractalCalculator? alt = SelectAltCalculator(ViewState.FractalType);
            Interefaces.IHeightFieldSource? hfSrc;
            int cw, ch;
            if (alt != null) { hfSrc = alt as Interefaces.IHeightFieldSource; cw = alt.Width; ch = alt.Height; }
            else             { hfSrc = _calculator; cw = _calculator.Width; ch = _calculator.Height; }
            if (hfSrc != null && cw == w && ch == h)
            {
                var sb = hfSrc.SmoothBuffer;
                if (sb != null && sb.Length == (long)w * h) smooth = sb;
            }
            return true;
        }

        // Phase 18b — animation tick callback. Polls the active Lighting
        // struct for any non-zero animation speed; if none, returns without
        // touching ViewState (idle scene stays bit-identical to a stopped
        // clock). Otherwise advances SceneTime to "seconds since the first
        // tick that found a non-zero speed" and kicks a Trigger.
        //
        // SceneTime injection happens *on the timer thread* via a copy-out
        // / mutate / copy-in dance because Lighting is exposed as an
        // auto-property of a value type — a direct field write would be
        // discarded by the compiler. The mutation is a single struct
        // assignment; one tick can race a calculator's own snapshot read
        // and produce 1/30 s of phase mismatch, but the value is a smooth
        // double so the artifact is below perception threshold.
        private void AnimationTick(object? state)
        {
            if (_disposed) return;
            if (System.Threading.Interlocked.Exchange(ref _animTickBusy, 1) != 0) return;
            try
            {
                var p = ViewState.FractalParameters;
                if (p == null) return;
                var l = p.Lighting;
                bool anySpeed =
                    Math.Abs(l.LightOrbitSpeed)   > 1e-9 ||
                    Math.Abs(l.CausticsAnimSpeed) > 1e-9 ||
                    Math.Abs(l.VolumeNoiseSpeed)  > 1e-9;
                if (!anySpeed)
                {
                    // Reset clock so the next time speed becomes non-zero we
                    // re-anchor at "now" rather than carrying an ancient base.
                    _animStartTicks = 0;
                    return;
                }

                // Phase 18b fix — anchor the scene clock the moment speed becomes
                // non-zero, regardless of whether this tick will proceed to
                // Trigger. Without this, _animStartTicks was set only when the
                // gate cleared, so the first animated render snapshotted
                // SceneTime=0 → identical pixels to the user's initial frame →
                // looked like "no animation". By the time the gate clears the
                // clock has already advanced through the in-flight render.
                long now = Stopwatch.GetTimestamp();
                if (_animStartTicks == 0) _animStartTicks = now;

                // Phase 18b fix — gate on the previous frame having completed.
                // Trigger() sets _animFrameInFlight; AnimationFrameUploaded
                // clears it. Skip if a frame (user-initiated OR animation-tick
                // initiated) is still running. Without this gate, a slow 3D
                // scene whose Calculate exceeds the 33 ms tick period gets
                // cancelled by every subsequent tick — the user sees the
                // status bar stuck on "Calculating…".
                if (System.Threading.Volatile.Read(ref _animFrameInFlight) != 0)
                    return;

                double sceneTime = (now - _animStartTicks) / (double)Stopwatch.Frequency;
                l.SceneTime = sceneTime;
                p.Lighting = l;

                Trigger();
            }
            catch
            {
                // Animation tick must never tear down the host. Swallow and
                // wait for the next period.
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _animTickBusy, 0);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // #1269 — wake the selection-box worker so it sees _disposed and exits.
            // The event is not disposed: a worker that outlives the join must not
            // wait on a disposed handle.
            try { _selBoxSignal.Set(); } catch { }
            try { _selBoxThread?.Join(1000); } catch { }
            // Phase 18b — stop the animation timer first so no more Triggers
            // fire while the rest of the pipeline is being torn down.
            try { _animTimer?.Dispose(); } catch { }
            _animTimer = null;
            try { _colorSettleTimer?.Dispose(); } catch { }
            _colorSettleTimer = null;
            // #944 — abandon an in-flight instant recording (and its temp folder).
            DisposeLiveRecording();
            StopAnimationLookAhead();   // #2198 — stop cached playback before the renderer goes
            // Tear down any running video / slideshow first so its background
            // loop stops touching the calculator + renderer before disposal.
            lock (_videoLock) _videoCts?.Cancel();
            lock (_videoSlideshowLock)
            {
                _videoSlideshowCts?.Cancel();
                _videoSlideshowLegCts?.Cancel();
            }
            lock (_calcLock) _calcCts?.Cancel();
            _oidnAsync.Dispose();   // #1392

            // T2.4: stop the dedicated calc thread before tearing down the
            // renderer so a running Calculate doesn't try to use a disposed
            // device on its way out.
            try { _calcQueue.CompleteAdding(); } catch { }
            try { _calcThread?.Join(2000); } catch { }
            try { _calcQueue.Dispose(); } catch { }
            // #85 — safe now that the calc thread has joined (no more Reset/Set).
            try { _calcIdle.Dispose(); } catch { }

            // T3.1: dispose the GPU compute kernel before the renderer so its
            // UAV / staging / cbuffer / CS releases hit the device first.
            try
            {
                _calculator.GpuKernel = null;
                if (Volatile.Read(ref _escapeCalculatorSlot) is { } esc) esc.GpuKernel = null;   // #1772
                foreach (var b in BuddhaCalculators()) b.GpuKernel = null;   // #838
                _gpuKernel?.Dispose();
                _gpuKernel = null;
                // #162 — release the relief kernel's device objects before the
                // renderer too (D3D buffers/UAV/CS, or the Vulkan device it owns).
                _reliefKernel?.Dispose();
                _reliefKernel = null;
                _froxelKernel?.Dispose();
                _froxelKernel = null;
            }
            catch { }

            lock (_d3dGate) _renderer.Dispose();
        }
    }
}
