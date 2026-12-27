// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ControlCenterViewModel.Finder.cs
//
// Explore ▸ Find group — interesting-location finder (epic #1184).
//   S1 (#1185) "Detect period": the ball scan's lowest period candidate in the
//              view (a lower bound; read-only).
//   S2 (#1186) "Zoom to minibrot": find a minibrot whose nucleus is really in
//              the view (Abstractions/Explore/NucleusFinder.FindMinibrot) and
//              frame it the way the home view frames the whole set.
//   S4 (#1188) "Go to angle": parse an external angle (.(011), .01(10), 1/7),
//              show its internal address, trace its parameter ray inward and
//              land on the minibrot / Misiurewicz point it ends at
//              (ExternalAngle, ExternalRay.Land).
//   S5 (#1189) "Julia morph": each click finds a minibrot near the target and
//              steps to the log-midpoint depth toward it (JuliaMorph), where
//              its embedded Julia set doubles the pattern; clicks stack layers.
//              The morph path is plain navigation, so the existing Video zoom /
//              --video-motion zoom into the final view renders it.
//              #1438: the path is a list of views (MorphPathStep). Clicking one goes
//              back to it, Clear empties it, Save keeps it with a region, and the
//              Julia morph video motion flies through it (MorphFlight).
//   S7 (#1191) Multibrot, Burning Ship, Tricorn and User Equation get Zoom to
//              minibrot / Snap to spiral / Julia morph through the R² Newton
//              engine — see ControlCenterViewModel.General.cs.
//   S6 (#1190) "Surprise me" / "Descend": heuristic auto-explore for every 2D
//              family — see ControlCenterViewModel.Explore.cs.
//   S3 (#1187) "Snap to spiral": arm a one-shot click on the render
//              (IFractalInputController.PointPickHandler); the click is
//              snapped to the simplest Misiurewicz point within reach
//              (MisiurewiczFinder.FindNear) and the view recentres on it.
// Every action only moves centre / zoom / quality / first-render iterations,
// all of which the --batch Command builder already captures from the live view.

using System;
using System.Globalization;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Threading;

using ReactiveUI;

using FracturingFog.Abstractions.Explore;
using FracturingFog.Models;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class ControlCenterViewModel
{
    private CancellationTokenSource? _finderCts;

    // #1827 — Julia-morph clicks wait for the step's frame (MorphClickGate); the frame hook is
    // added on the first step.
    private readonly MorphClickGate _morphGate = new();
    private bool _morphFrameHooked;
    private string _morphLayerStatus = "", _morphLayerNote = "";
    private string _finderStatus = "Find minibrots and spirals in view (Mandelbrot, Multibrot, Burning Ship, Tricorn, User Equation).";
    private bool _isFinderBusy;
    private bool _isPickArmed;

    /// <summary>Snap-to-spiral reach around the click, in screen pixels.</summary>
    public const int SnapPickRadiusPx = 48;

    public ReactiveCommand<Unit, Unit> DetectPeriodCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> ZoomToMinibrotCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> SnapToSpiralCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> GoToAngleCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> JuliaMorphCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> UndoMorphStepCommand { get; private set; } = null!;

    /// <summary>Morph target reach around the click, in screen pixels.</summary>
    public const int MorphPickRadiusPx = 48;

    // #1438 — the path: the view before the first step, then each layer with the first-render
    // iteration hint it was applied with. _morphAt is the one last gone to; a new step from an
    // earlier layer replaces the ones after it. _morphType is the family the path belongs to.
    private readonly System.Collections.Generic.List<MorphPathStep> _morphSteps = new();
    private int _morphAt;
    private FractalType _morphType;
    private bool _isMorphing;

    /// <summary>True while Julia morph keeps re-arming the click after each step.</summary>
    public bool IsMorphing
    {
        get => _isMorphing;
        private set => this.RaiseAndSetIfChanged(ref _isMorphing, value);
    }

    /// <summary>#1438 — the morph path so far, one clickable entry per view (the start view first).</summary>
    public System.Collections.ObjectModel.ObservableCollection<MorphPathEntry> MorphPathEntries { get; } = new();

    public bool HasMorphSteps => _morphSteps.Count > 1;

    public ReactiveCommand<Unit, Unit> ClearMorphPathCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> SaveMorphPathCommand { get; private set; } = null!;
    public ReactiveCommand<int, Unit> GoToMorphStepCommand { get; private set; } = null!;

    private bool _showDetectedPeriod = true;

    /// <summary>#1438 — Detect period also marks the minibrot it finds with a box on the picture.</summary>
    public bool ShowDetectedPeriod
    {
        get => _showDetectedPeriod;
        set
        {
            this.RaiseAndSetIfChanged(ref _showDetectedPeriod, value);
            if (!value) Shell.Main.RenderHost.SetMarkerBox(null);
        }
    }

    /// <summary>#2193 — the session's morph path as 2D camera keys: the view before the
    /// first step, then each layer (empty when there are no steps).</summary>
    public System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Animation.View2DKey> MorphPathKeys
        => HasMorphSteps ? MorphPath.Keys(_morphSteps)
            : System.Array.Empty<FracturingFog.Abstractions.Animation.View2DKey>();

    /// <summary>#1438 — a copy of the path to save with a region of the live view, or null when
    /// there is none for the live fractal type.</summary>
    public System.Collections.Generic.List<MorphPathStep>? MorphPathForSaving()
        => HasMorphSteps && _morphType == Shell.Main.ViewState.FractalType ? MorphPath.Clone(_morphSteps) : null;

    private string _angleText = "";
    private string _angleInfo = "e.g. .(001)  .0(01)  .01(10)  1/7";

    /// <summary>External angle typed in the Find group.</summary>
    public string AngleText
    {
        get => _angleText;
        set
        {
            this.RaiseAndSetIfChanged(ref _angleText, value);
            AngleInfo = DescribeAngleForView(value);
        }
    }

    /// <summary>Live parse of <see cref="AngleText"/>: exact form, fraction,
    /// internal address — or why it does not parse.</summary>
    public string AngleInfo
    {
        get => _angleInfo;
        private set => this.RaiseAndSetIfChanged(ref _angleInfo, value);
    }
    public ReactiveCommand<Unit, Unit> CancelFinderCommand { get; private set; } = null!;

    /// <summary>Readout line under the Find buttons.</summary>
    public string FinderStatus
    {
        get => _finderStatus;
        private set => this.RaiseAndSetIfChanged(ref _finderStatus, value);
    }

    public bool IsFinderBusy
    {
        get => _isFinderBusy;
        private set
        {
            this.RaiseAndSetIfChanged(ref _isFinderBusy, value);
            this.RaisePropertyChanged(nameof(CanCancelFinder));
        }
    }

    /// <summary>True while Snap to spiral waits for a click on the render.</summary>
    public bool IsPickArmed
    {
        get => _isPickArmed;
        private set
        {
            this.RaiseAndSetIfChanged(ref _isPickArmed, value);
            this.RaisePropertyChanged(nameof(CanCancelFinder));
        }
    }

    /// <summary>Cancel is offered while a search runs or a click is armed.</summary>
    public bool CanCancelFinder => IsFinderBusy || IsPickArmed;

    /// <summary>The octuple-double finders (and Detect period / angles) model
    /// f_c(z) = z² + c only; Multibrot, Burning Ship, Tricorn and User Equation
    /// take the general track (S7 #1191); the rest Auto-explore only.</summary>
    private static bool FinderSupports(FractalType t)
        => OrbitMaps.TrackFor(t) == FinderTrack.Mandelbrot;

    private static string NoFinder(FractalType t)
        => $"No exact finder for {t} — use Auto-explore below.";

    private void InitFinder()
    {
        var idle = this.WhenAnyValue(x => x.IsFinderBusy, busy => !busy);
        DetectPeriodCommand   = ReactiveCommand.CreateFromTask(DetectPeriodAsync, idle);
        ZoomToMinibrotCommand = ReactiveCommand.CreateFromTask(ZoomToMinibrotAsync, idle);
        SnapToSpiralCommand   = ReactiveCommand.Create(ArmSnapToSpiral, idle);
        GoToAngleCommand      = ReactiveCommand.CreateFromTask(GoToAngleAsync, idle);
        JuliaMorphCommand     = ReactiveCommand.Create(ArmJuliaMorph, idle);
        UndoMorphStepCommand  = ReactiveCommand.Create(UndoMorphStep, idle);
        ClearMorphPathCommand = ReactiveCommand.Create(ClearMorphPath, idle);   // #1438
        SaveMorphPathCommand  = ReactiveCommand.Create(() => Shell.SaveMorphPathAsRegion(), idle);
        GoToMorphStepCommand  = ReactiveCommand.Create<int>(GoToMorphStep, idle);
        if (Shell.RecalledMorphPath is { } recalled) LoadMorphPath(recalled.Path, recalled.Type);
        InitExplore();
        InitLoop();
        InitLocationCopy();
        InitCriticalPoints();   // #1242
        CancelFinderCommand   = ReactiveCommand.Create(() =>
        {
            _finderCts?.Cancel();
            _morphGate.Clear();   // #1827
            if (IsPickArmed || IsMorphing)
            {
                IsMorphing = false;
                DisarmPick();
                FinderStatus = HasMorphSteps ? "Julia morph stopped. Video ▸ zoom into this view renders the morph path." : "Cancelled.";
            }
        });
    }

    // Snapshot of the live view taken on the UI thread; finders run off it.
    // #1866 (C7a) — past 1e100 (Deep) the view also carries its exact centre and the log10
    // of its zoom and disk radius: DeepNucleusFinder runs on those.
    private readonly record struct FinderView(FFMath.DeepComplex Centre, double Zoom, double Radius,
        bool Deep = false, FFMath.ExactCentre Exact = default, double ZoomLog10 = double.NaN, double RadiusLog10 = double.NaN)
    {
        public string ZoomText => Deep
            ? FracturingFog.ViewState.ZoomLog.Format(Zoom, ZoomLog10, 4)
            : Zoom.ToString("G4", CultureInfo.InvariantCulture);
    }

    private bool TryFinderView(out FinderView view)
    {
        var vs = Shell.Main.ViewState;
        if (!FinderSupports(vs.FractalType))
        {
            FinderStatus = $"Detect period applies to z² + c (Mandelbrot) only — not {vs.FractalType}.";
            view = default;
            return false;
        }
        var (w, h) = Shell.Main.RenderHost.LastPresentedSize;
        double zl = vs.ZoomLog10;
        if (zl > DeepNucleusFinder.ZoomLog10Threshold)
        {
            // #1866 — past the Extreme tier: the BigFloat finder on the exact centre (the
            // limbs' own value when the view has none).
            var exact = vs.CenterExact ?? FFMath.ExactCentre.FromDeep(vs.GetCenter(), FFMath.BigFloat.PrecisionForZoom(zl));
            double rl = DeepNucleusFinder.ViewDiskRadiusLog10(zl, w, h);
            view = new FinderView(vs.GetCenter(), vs.Zoom, Math.Pow(10, rl), true, exact, zl, rl);
            return true;
        }
        view = new FinderView(vs.GetCenter(), vs.Zoom, PeriodDetector.ViewDiskRadius(vs.Zoom, w, h));
        return true;
    }

    // Runs `work` off the UI thread with a fresh cancellation token; busy state,
    // cancellation and the "Cancelled." readout are handled here.
    private async Task RunFinderAsync(Func<CancellationToken, Task> work)
    {
        ClearLoopTarget();   // #1235 — the loop belongs to the last snap only
        SetLocation("");
        _finderCts?.Cancel();
        var cts = new CancellationTokenSource();
        _finderCts = cts;
        IsFinderBusy = true;
        try { await work(cts.Token); }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_finderCts, cts)) FinderStatus = "Cancelled.";
        }
        finally
        {
            if (ReferenceEquals(_finderCts, cts))
            {
                IsFinderBusy = false;
                _finderCts = null;
            }
            cts.Dispose();
        }
    }

    private Task DetectPeriodAsync()
    {
        if (!TryFinderView(out var v)) return Task.CompletedTask;
        FinderStatus = "Scanning…";
        bool show = ShowDetectedPeriod;
        Shell.Main.RenderHost.SetMarkerBox(null);
        return RunFinderAsync(async ct =>
        {
            var d = await Task.Run(() => v.Deep
                ? DeepNucleusFinder.Detect(v.Exact, v.RadiusLog10, ct: ct)   // #1866
                : PeriodDetector.Detect(v.Centre, v.Radius, ct: ct), ct);
            string z = v.ZoomText;
            FinderStatus = d.Stop switch
            {
                PeriodStop.Found        => $"Lowest period candidate in view: {d.Period} (zoom {z}). Zoom to minibrot finds the real one.",
                PeriodStop.Escaped      => $"No minibrot in view — the whole view escapes (zoom {z}).",
                PeriodStop.BallTooLarge => $"No period found within {d.Iterations} iterations (zoom {z}). Zoom in and retry.",
                _                       => $"No period up to {PeriodDetector.DefaultMaxPeriod:N0} (zoom {z}).",
            };
            if (show && d.Stop == PeriodStop.Found) await ShowDetectedAsync(v, d.Period, ct);   // #1438
        });
    }

    // #1438 — Detect period's box. The scan's number is a bound for the whole view and has no place
    // in it, so the box marks the first minibrot whose nucleus is really there (Zoom to minibrot's
    // search), and the readout says so when its period is another one.
    private async Task ShowDetectedAsync(FinderView v, int candidate, CancellationToken ct)
    {
        string scan = FinderStatus;
        FinderStatus = $"Lowest period candidate in view: {candidate}. Looking for the minibrot to mark…";
        var vs = Shell.Main.ViewState;
        var (w, h) = Shell.Main.RenderHost.LastPresentedSize;
        int period = 0;
        (int X, int Y, int W, int H)? box = null;
        if (v.Deep)
        {
            var deep = await Task.Run(() => DeepNucleusFinder.FindMinibrot(v.Exact, v.RadiusLog10, ct: ct), ct);
            if (deep.Found) { period = deep.Period; box = MinibrotBox.For(deep, vs, w, h); }
        }
        else
        {
            var found = await Task.Run(() => NucleusFinder.FindMinibrot(v.Centre, v.Radius, ct: ct), ct);
            if (found.Found) { period = found.Period; box = MinibrotBox.For(found, vs, w, h); }
        }
        // The view moved while the search ran: its box would mark the wrong place.
        bool sameView = vs.ZoomLog10.Equals(v.Deep ? v.ZoomLog10 : Math.Log10(v.Zoom)) && vs.GetCenter().Equals(v.Centre);
        if (box is not { } b || !sameView)
        {
            FinderStatus = sameView ? scan + " None could be confirmed here, so nothing is marked." : scan;
            return;
        }
        Shell.Main.RenderHost.SetMarkerBox(b);
        FinderStatus = period == candidate
            ? $"Period {period} (zoom {v.ZoomText}): the box marks its minibrot."
            : $"Lowest period candidate in view: {candidate} (zoom {v.ZoomText}). The box marks the first minibrot really here: period {period}.";
    }

    private Task ZoomToMinibrotAsync()
    {
        var type = Shell.Main.ViewState.FractalType;
        if (TrackOf(type) == FinderTrack.General) return GeneralZoomToMinibrotAsync();
        if (TrackOf(type) == FinderTrack.None) { FinderStatus = NoFinder(type); return Task.CompletedTask; }
        if (!TryFinderView(out var v)) return Task.CompletedTask;
        FinderStatus = "Searching for a minibrot…";
        return RunFinderAsync(async ct =>
        {
            // Progress: the period being tried, throttled to the UI thread.
            int lastShown = 0;
            void OnPeriod(int p)
            {
                if (p - lastShown < 16 && lastShown != 0) return;
                lastShown = p;
                Dispatcher.UIThread.Post(() => { if (IsFinderBusy) FinderStatus = $"Searching… trying period {p}"; });
            }

            if (v.Deep)
            {
                // #1866 — past 1e100: BigFloat / floatexp search, exact centre + log zoom.
                var deep = await Task.Run(() => DeepNucleusFinder.FindMinibrot(v.Exact, v.RadiusLog10, onPeriod: OnPeriod, ct: ct), ct);
                if (!deep.Found)
                {
                    FinderStatus = $"No minibrot found in view (zoom {v.ZoomText}). Pan or zoom out and retry.";
                    return;
                }
                ApplyDeepMinibrotJump(deep);
                await ShowDeepComponentAnglesAsync(deep, ct);   // #1873
                return;
            }
            var found = await Task.Run(() => NucleusFinder.FindMinibrot(v.Centre, v.Radius, onPeriod: OnPeriod, ct: ct), ct);
            if (!found.Found)
            {
                FinderStatus = found.Status == NucleusStatus.PrecisionLimit
                    ? "Too deep: beyond octuple-double precision."
                    : $"No minibrot found in view (zoom {Fmt(v.Zoom)}). Pan or zoom out and retry.";
                return;
            }
            // #1866 — a minibrot found in a shallower view whose framing lies past 1e100:
            // carry its nucleus on in BigFloat on the same view disk (OD places it only to
            // ~1e-125, far coarser than such a minibrot) and frame it there.
            var shallowVs = Shell.Main.ViewState;
            if (MinibrotJump.Plan(found, shallowVs.Quality, shallowVs.IterLocked, shallowVs.LockedIterations) is null)
            {
                var deep = await Task.Run(() => DeepNucleusFinder.CarryOn(found, v.Centre, v.Radius, ct: ct), ct);
                if (deep.Found) { ApplyDeepMinibrotJump(deep); await ShowDeepComponentAnglesAsync(deep, ct); return; }
            }
            ApplyMinibrotJump(found);
            await ShowComponentAnglesAsync(found, ct);   // #1237
        });
    }

    private void ApplyMinibrotJump(in NucleusResult found, string prefix = "")
    {
        var main = Shell.Main;
        var vs = main.ViewState;
        var plan = MinibrotJump.Plan(found, vs.Quality, vs.IterLocked, vs.LockedIterations);
        if (plan is not MinibrotJumpPlan p)
        {
            FinderStatus = $"{prefix}Period {found.Period} minibrot is beyond the deepest zoom (1e100).";
            return;
        }

        string note = ApplyPlan(p);
        FinderStatus = $"{prefix}Period {found.Period} minibrot, size {found.Size.Magnitude:G3} → zoom {Fmt(p.Zoom)} ({p.Quality.Name}).{note}";
    }

    // #1866 (C7a) — a minibrot found past 1e100: its framing as an exact centre and log zoom.
    // The external angles stay OD-only for now, so they are not shown.
    private void ApplyDeepMinibrotJump(in DeepNucleusResult found, string prefix = "")
    {
        var vs = Shell.Main.ViewState;
        var plan = MinibrotJump.PlanDeep(found, vs.Quality, vs.IterLocked, vs.LockedIterations);
        string note = ApplyPlan(plan);
        string size = "1e" + found.SizeLog10.ToString("F1", CultureInfo.InvariantCulture);
        FinderStatus = $"{prefix}Period {found.Period} minibrot, size {size} → zoom "
            + $"{FracturingFog.ViewState.ZoomLog.Format(plan.Zoom, plan.ZoomLog10, 4)} ({plan.Quality.Name}).{note}";
    }

    // Apply a planned view change (nav history, centre, zoom, tier promotion,
    // first-render iteration hint) and return an iterations note, if any.
    private string ApplyPlan(in MinibrotJumpPlan p)
    {
        var main = Shell.Main;
        var vs = main.ViewState;
        Shell.RecordNavChange();
        // #1866 — a deep plan carries the exact centre and, past double, the log zoom.
        if (p.CenterExact is { } exact) vs.SetCenterExact(exact);
        else vs.SetCenter(p.Center);
        if (FracturingFog.ViewState.ZoomLog.BeyondDouble(p.ZoomLog10)) vs.SetZoomLog10(p.ZoomLog10);
        else vs.Zoom = p.Zoom;
        if (!ReferenceEquals(p.Quality, vs.Quality))
        {
            vs.Quality = p.Quality;
            main.SetQualitySilent(p.Quality);
            Menu.SetQualitySilent(p.Quality.Name);
        }
        if (!vs.IterLocked) vs.PreferredIterations = p.PreferredIterations;
        main.RenderHost.Trigger();

        string beyond = p.BeyondTierCap && !vs.IterLocked
            ? $" Using {p.PreferredIterations:N0} iterations, past {p.Quality.Name}'s {p.Quality.IterMax:N0}: slow."   // #1858
            : "";
        return !p.IterationsShort ? beyond
            : vs.IterLocked ? $" Iterations are locked at {vs.LockedIterations:N0}; ~{p.WantedIterations:N0} resolve it."
            : $" ~{p.WantedIterations:N0} iterations resolve it; using {p.PreferredIterations:N0} (the explore ceiling).";
    }

    private void ArmSnapToSpiral()
    {
        var vs = Shell.Main.ViewState;
        if (TrackOf(vs.FractalType) == FinderTrack.None)
        {
            FinderStatus = NoFinder(vs.FractalType);
            return;
        }
        Shell.Main.Input.PointPickHandler = OnSnapPick;
        IsPickArmed = true;
        FinderStatus = "Click a spiral centre or branch point in the render…";
    }

    private void DisarmPick()
    {
        if (Shell.Main.Input.PointPickHandler != null) Shell.Main.Input.PointPickHandler = null;
        IsPickArmed = false;
    }

    // The armed click: world point + reach in world units, then the search.
    // Runs on the UI thread (input callback); the search goes async.
    private bool OnSnapPick(FracturingFog.Input.PointerInput e)
    {
        IsPickArmed = false;   // the controller has already cleared its one-shot hook
        var vs = Shell.Main.ViewState;
        var track = TrackOf(vs.FractalType);
        if (track == FinderTrack.None)
        {
            // The type changed while armed: let the press act normally.
            FinderStatus = NoFinder(vs.FractalType);
            return false;
        }
        var camera = new FracturingFog.ViewState.ViewCamera(vs);
        var click = camera.WorldFromScreen(e.X, e.Y, e.ClientWidth, e.ClientHeight);
        double reach = SnapPickRadiusPx * camera.Scale(e.ClientWidth, e.ClientHeight);
        if (track == FinderTrack.General)
        {
            var map = BuildOrbitMap(out string why);
            if (map == null) { FinderStatus = why; return true; }
            if (vs.Zoom > AutoExplorer.DoubleMaxZoom && map is IDeepOrbitMap deepMap)   // #1916
            {
                GeneralSnapDeep(deepMap, camera.ExactWorldFromScreen(e.X, e.Y, e.ClientWidth, e.ClientHeight),
                                Math.Log10(SnapPickRadiusPx) + camera.ScaleLog10(e.ClientWidth, e.ClientHeight));
                return true;
            }
            GeneralSnap(map, ToV2(click), reach);
            return true;
        }
        if (vs.ZoomLog10 > DeepNucleusFinder.ZoomLog10Threshold)
        {
            // #1868 (C7b) — past 1e100: the exact click point and the log reach, BigFloat search.
            var exactClick = camera.ExactWorldFromScreen(e.X, e.Y, e.ClientWidth, e.ClientHeight);
            double reachLog10 = Math.Log10(SnapPickRadiusPx) + camera.ScaleLog10(e.ClientWidth, e.ClientHeight);
            FinderStatus = "Searching for a spiral / branch point…";
            _ = RunFinderAsync(async ct =>
            {
                var dm = await Task.Run(() => DeepMisiurewiczFinder.FindNear(exactClick, reachLog10, ct: ct), ct);
                if (!dm.Found)
                {
                    FinderStatus = $"No spiral / branch point within {SnapPickRadiusPx} px of the click. Click nearer its centre, or zoom in.";
                    return;
                }
                Shell.RecordNavChange();
                vs.SetCenterExact(dm.Point);
                Shell.Main.RenderHost.Trigger();
                double dTurn = dm.Multiplier.Phase * 180.0 / System.Math.PI;
                FinderStatus = $"Misiurewicz point M({dm.Preperiod},{dm.Period}): the pattern repeats every ×{Fmt(dm.Multiplier.Magnitude)} zoom, turning {dTurn:0.#}°.";
                // #1878 — the loop video past 1e100 too (exact centre, log zoom in the batch loop).
                SetLoopTarget(dm.Point.ToDeep(), dm.Multiplier.Magnitude, dTurn, dm.Period, juliaPreview: true, exact: dm.Point);
                await ShowDeepMisiurewiczAnglesAsync(dm, reachLog10, ct);   // #1873
            });
            return true;
        }
        FinderStatus = "Searching for a spiral / branch point…";
        _ = RunFinderAsync(async ct =>
        {
            var m = await Task.Run(() => MisiurewiczFinder.FindNear(click, reach, ct: ct), ct);
            if (!m.Found)
            {
                FinderStatus = m.Status == MisiurewiczStatus.PrecisionLimit
                    ? "Too deep: beyond octuple-double precision."
                    : $"No spiral / branch point within {SnapPickRadiusPx} px of the click. Click nearer its centre, or zoom in.";
                return;
            }
            Shell.RecordNavChange();
            vs.SetCenter(m.Point);
            Shell.Main.RenderHost.Trigger();
            double turn = m.Multiplier.Phase * 180.0 / System.Math.PI;
            FinderStatus = $"Misiurewicz point M({m.Preperiod},{m.Period}): the pattern repeats every ×{Fmt(m.Multiplier.Magnitude)} zoom, turning {turn:0.#}°.";
            SetLoopTarget(m.Point, m.Multiplier.Magnitude, turn, m.Period, juliaPreview: true);   // #1235
            await ShowMisiurewiczAnglesAsync(m, reach, ct);   // #1237
        });
        return true;
    }

    // ── S4: external angles ──────────────────────────────────────────────

    private static bool LooksLikeAddress(string text) => text.Contains('→') || text.Contains("->");

    private static string DescribeAngle(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "e.g. .(001)  .0(01)  .01(10)  1/7  or an address 1 → 2 → 4";
        if (LooksLikeAddress(text))
            return AddressAngles.TryParse(text, out _, out var aerr)
                ? "Internal address — Go finds its component's angle pair and lands there."
                : aerr ?? "Not an internal address.";
        if (!ExternalAngle.TryParse(text, out var a, out var err)) return err ?? "Not an angle.";
        var (n, d) = a!.Fraction;
        string frac = d.ToString().Length <= 24 ? $" = {n}/{d}" : "";
        string kind = a.IsPeriodic
            ? $"periodic, period {a.Period}: lands on a minibrot's root"
            : $"preperiod {a.Preperiod}, period {a.Period}: lands on a Misiurewicz point";
        // Show the whole address when it is short; mark a cut one with "…"
        // (a cut periodic address names a different, shallower component).
        const int MaxShown = 24;
        var address = a.InternalAddress(maxTerms: MaxShown);
        bool complete = a.IsPeriodic && address.Count > 0 && address[^1] == a.Period;
        string addr = string.Join(" → ", address) + (complete ? "" : " → …");
        return $"{a}{frac} — {kind}. Internal address {addr}.";
    }

    private Task GoToAngleAsync()
    {
        var vs = Shell.Main.ViewState;
        if (TrackOf(vs.FractalType) == FinderTrack.General) return GeneralGoToAngleAsync();   // #1242
        if (!FinderSupports(vs.FractalType))
        {
            FinderStatus = $"External angles apply to z² + c and z^d + c (Mandelbrot, Multibrot) only — not {vs.FractalType}.";
            return Task.CompletedTask;
        }
        string text = AngleText;
        ExternalAngle? angle = null;
        string? err = null;
        if (!LooksLikeAddress(text) && !ExternalAngle.TryParse(text, out angle, out err))
        {
            FinderStatus = err ?? "Not an angle.";
            return Task.CompletedTask;
        }
        FinderStatus = angle != null ? $"Tracing the ray at {angle}…" : "Resolving the internal address…";
        return RunFinderAsync(async ct =>
        {
            string pairNote = "";
            if (angle == null)
            {
                // #1237 — internal address → the component's angle pair.
                if (!AddressAngles.TryParse(text, out var steps, out err)) { FinderStatus = err ?? "Not an internal address."; return; }
                var resolved = await Task.Run(() => AddressAngles.ToAngles(steps, out err), ct);
                if (resolved == null) { FinderStatus = err ?? "No component has that address."; return; }
                angle = resolved.Lower;
                pairNote = $" Angles {resolved.Lower} and {resolved.Upper}" + (resolved.Ambiguous
                    ? $" ({AddressAngles.Format(resolved.Resolved)}; other conjugates exist — add sublimb angles like 1_2/3 to pick one)."
                    : $" ({AddressAngles.Format(resolved.Resolved)}).");
                SetLocation($"Address {AddressAngles.Format(resolved.Resolved)}: angles {resolved.Lower}, {resolved.Upper}",
                            resolved.Lower.ToString(), AddressAngles.Format(resolved.Resolved));
            }
            var landing = await Task.Run(() => ExternalRay.Land(angle!, ct: ct), ct);
            string prefix = $"Ray {angle} → ";
            // #1870 (C7c) — past OD: the OD trace could not land the ray, or it landed
            // somewhere only the Unbounded tier frames. Trace it again in BigFloat.
            var gvs = Shell.Main.ViewState;
            bool deeper = landing.Status switch
            {
                RayLandingStatus.Failed => true,
                RayLandingStatus.Component => MinibrotJump.Plan(landing.Nucleus, gvs.Quality, gvs.IterLocked, gvs.LockedIterations) is null,
                RayLandingStatus.Misiurewicz => !(MisiurewiczZoom(landing.ContextRadius) <= QualityPreset.Extreme.ZoomMax),
                _ => false,
            };
            if (deeper)
            {
                FinderStatus = $"Tracing the ray at {angle} in arbitrary precision…";
                var deep = await Task.Run(() => DeepExternalRay.Land(angle!, ct: ct), ct);
                switch (deep.Status)
                {
                    case RayLandingStatus.Component:
                        ApplyDeepMinibrotJump(deep.Nucleus, prefix);
                        break;
                    case RayLandingStatus.Misiurewicz:
                        ApplyDeepMisiurewiczLanding(deep, prefix);
                        break;
                    default:
                        FinderStatus = $"{prefix}{deep.Detail ?? landing.Detail ?? "could not land the ray."}";
                        break;
                }
                if (pairNote.Length > 0 && deep.Status != RayLandingStatus.Failed) FinderStatus += pairNote;
                return;
            }
            switch (landing.Status)
            {
                case RayLandingStatus.Component:
                    ApplyMinibrotJump(landing.Nucleus, prefix);
                    break;
                case RayLandingStatus.Misiurewicz:
                    ApplyMisiurewiczLanding(landing, prefix);
                    break;
                default:
                    FinderStatus = $"{prefix}{landing.Detail ?? "could not land the ray."}";
                    break;
            }
            if (pairNote.Length > 0 && landing.Status != RayLandingStatus.Failed) FinderStatus += pairNote;
        });
    }

    // Centre on the Misiurewicz point, zoomed so the view radius is the ray's
    // context radius (the hub plus its first ring of structure).
    // The zoom that makes the view radius the ray's context radius.
    private double MisiurewiczZoom(double contextRadius)
    {
        var (w, h) = Shell.Main.RenderHost.LastPresentedSize;
        return PeriodDetector.ViewDiskRadius(1.0, w, h) / contextRadius;
    }

    // #1870 (C7c) — a Misiurewicz landing past OD: the exact point, framed by the log
    // context radius, in the tier that depth needs.
    private void ApplyDeepMisiurewiczLanding(in DeepRayLanding landing, string prefix)
    {
        var main = Shell.Main;
        var vs = main.ViewState;
        var m = landing.Misiurewicz;
        var (w, h) = main.RenderHost.LastPresentedSize;
        double zoomLog10 = Math.Log10(PeriodDetector.ViewDiskRadius(1.0, w, h)) - landing.ContextRadiusLog10;
        double zoom = FracturingFog.ViewState.ZoomLog.FromLog10(zoomLog10);
        Shell.RecordNavChange();
        vs.SetCenterExact(m.Point);
        if (FracturingFog.ViewState.ZoomLog.BeyondDouble(zoomLog10)) vs.SetZoomLog10(zoomLog10);
        else vs.Zoom = zoom;
        var q = MinibrotJump.QualityFor(vs.Quality, zoom);
        if (!ReferenceEquals(q, vs.Quality))
        {
            vs.Quality = q;
            main.SetQualitySilent(q);
            Menu.SetQualitySilent(q.Name);
        }
        main.RenderHost.Trigger();
        double turn = m.Multiplier.Phase * 180.0 / System.Math.PI;
        FinderStatus = $"{prefix}Misiurewicz point M({m.Preperiod},{m.Period}), zoom {FracturingFog.ViewState.ZoomLog.Format(zoom, zoomLog10, 4)}: "
            + $"the pattern repeats every ×{Fmt(m.Multiplier.Magnitude)} zoom, turning {turn:0.#}°.";
    }

    private void ApplyMisiurewiczLanding(in RayLanding landing, string prefix)
    {
        var main = Shell.Main;
        var vs = main.ViewState;
        var m = landing.Misiurewicz;
        var (w, h) = main.RenderHost.LastPresentedSize;
        double unitRadius = PeriodDetector.ViewDiskRadius(1.0, w, h);   // view radius at zoom 1
        double zoom = unitRadius / landing.ContextRadius;
        if (!(zoom <= QualityPreset.Extreme.ZoomMax))
        {
            FinderStatus = $"{prefix}M({m.Preperiod},{m.Period}) is beyond the deepest zoom (1e100).";
            return;
        }
        Shell.RecordNavChange();
        vs.SetCenter(m.Point);
        vs.Zoom = zoom;
        var q = MinibrotJump.QualityFor(vs.Quality, zoom);
        if (!ReferenceEquals(q, vs.Quality))
        {
            vs.Quality = q;
            main.SetQualitySilent(q);
            Menu.SetQualitySilent(q.Name);
        }
        main.RenderHost.Trigger();
        double turn = m.Multiplier.Phase * 180.0 / System.Math.PI;
        FinderStatus = $"{prefix}Misiurewicz point M({m.Preperiod},{m.Period}), zoom {Fmt(zoom)}: the pattern repeats every ×{Fmt(m.Multiplier.Magnitude)} zoom, turning {turn:0.#}°.";
    }

    // ── S5: Julia morph ──────────────────────────────────────────────────

    private void ArmJuliaMorph()
    {
        var vs = Shell.Main.ViewState;
        if (TrackOf(vs.FractalType) == FinderTrack.None)
        {
            FinderStatus = NoFinder(vs.FractalType);
            return;
        }
        IsMorphing = true;
        _morphGate.Clear();   // #1827
        Shell.Main.Input.PointPickHandler = OnMorphPick;
        IsPickArmed = true;
        FinderStatus = HasMorphSteps
            ? "Julia morph: click the next target to add a layer (Cancel to stop)."
            : "Julia morph: click a point in the pattern to double it around that point (Cancel to stop).";
    }

    private void RearmMorph()
    {
        // #1827 — not while the step's frame is still on its way: the screen shows the previous
        // layer, and a click there would be read in the new one's coordinates.
        if (!IsMorphing || _morphGate.AwaitingFrame) return;
        Shell.Main.Input.PointPickHandler = OnMorphPick;
        IsPickArmed = true;
    }

    private bool OnMorphPick(FracturingFog.Input.PointerInput e)
    {
        IsPickArmed = false;   // one-shot hook already cleared by the controller
        var vs = Shell.Main.ViewState;
        var track = TrackOf(vs.FractalType);
        if (track == FinderTrack.None)
        {
            IsMorphing = false;
            FinderStatus = NoFinder(vs.FractalType);
            return false;
        }
        IOrbitMap? map = null;
        if (track == FinderTrack.General)
        {
            map = BuildOrbitMap(out string why);
            if (map == null) { IsMorphing = false; FinderStatus = why; return true; }
        }
        var camera = new FracturingFog.ViewState.ViewCamera(vs);
        var target = camera.WorldFromScreen(e.X, e.Y, e.ClientWidth, e.ClientHeight);
        double reach = MorphPickRadiusPx * camera.Scale(e.ClientWidth, e.ClientHeight);
        double zoom = vs.Zoom;
        double zoomLog10 = vs.ZoomLog10;
        FinderStatus = "Julia morph: searching near the target…";
        if (map == null && zoomLog10 > DeepNucleusFinder.ZoomLog10Threshold)
        {
            // #1876 (C7d) — past 1e100: the exact target and log reach, BigFloat search, and a
            // log-scale step on the exact nucleus.
            var exactTarget = camera.ExactWorldFromScreen(e.X, e.Y, e.ClientWidth, e.ClientHeight);
            double reachLog10 = Math.Log10(MorphPickRadiusPx) + camera.ScaleLog10(e.ClientWidth, e.ClientHeight);
            _ = RunFinderAsync(async ct =>
            {
                try
                {
                    var q = await Task.Run(() => DeepNucleusFinder.FindMinibrot(exactTarget, reachLog10, ct: ct), ct);
                    if (!q.Found)
                    {
                        FinderStatus = $"No minibrot within {MorphPickRadiusPx} px of that point — click elsewhere in the pattern.";
                        return;
                    }
                    ApplyMorphStep(JuliaMorph.PlanDeep(q, zoomLog10, vs.Quality, vs.IterLocked, vs.LockedIterations), q.Period);
                }
                finally { Dispatcher.UIThread.Post(RearmMorph); }
            });
            return true;
        }
        // #1952 — a general family past double, by the click itself or because the double search or the step
        // ends there: the exact target and log reach, the BigFloat search, a log-scale step.
        var deepMap = map as IDeepOrbitMap;
        var generalTarget = deepMap == null ? default : camera.ExactWorldFromScreen(e.X, e.Y, e.ClientWidth, e.ClientHeight);
        double generalReach = Math.Log10(MorphPickRadiusPx) + camera.ScaleLog10(e.ClientWidth, e.ClientHeight);
        if (deepMap != null && vs.Zoom > AutoExplorer.DoubleMaxZoom)
        {
            if (!deepMap.DeepNuclei) { IsMorphing = false; FinderStatus = NoDeepNuclei(deepMap); return true; }
            _ = RunFinderAsync(async ct =>
            {
                try { await DeepMorphStepAsync(deepMap, generalTarget, generalReach, zoomLog10, ct); }
                finally { Dispatcher.UIThread.Post(RearmMorph); }
            });
            return true;
        }
        _ = RunFinderAsync(async ct =>
        {
            try
            {
                NucleusResult odFound = default;   // #1876: kept for the hand-off past 1e100
                bool pastDouble = false;           // #1954: the general search could not resolve a candidate
                // The target minibrot: nucleus, period and the zoom framing it.
                var (found, nucleus, period, minibrotZoom) = map == null
                    ? await Task.Run(() =>
                    {
                        var q = NucleusFinder.FindMinibrot(target, reach, ct: ct);
                        odFound = q;
                        return (q.Found, q.Nucleus, q.Period, q.Found ? 1.0 / q.Size.Magnitude : 0.0);
                    }, ct)
                    : await Task.Run(() =>
                    {
                        var g = GeneralFinder.FindMinibrot(map, ToV2(target), reach, ct: ct);
                        pastDouble = g.Status == GeneralStatus.PastDouble;
                        return (g.Found && g.Zoom > 0, ToDeep(g.Point), g.Period, g.Zoom);
                    }, ct);
                if (!found && pastDouble && deepMap is { DeepNuclei: true })
                {
                    FinderStatus = "Julia morph: searching past double precision…";
                    await DeepMorphStepAsync(deepMap, generalTarget, generalReach, zoomLog10, ct);
                    return;
                }
                if (!found)
                {
                    FinderStatus = pastDouble
                        ? $"The minibrots within {MorphPickRadiusPx} px of that point are too fine for double precision — click elsewhere in the pattern."
                        : $"No minibrot within {MorphPickRadiusPx} px of that point — click elsewhere in the pattern.";
                    return;
                }
                double maxZoom = map == null ? QualityPreset.Extreme.ZoomMax : AutoExplorer.DoubleMaxZoom;
                var step = JuliaMorph.Plan(nucleus, period, minibrotZoom, zoom, vs.Quality, vs.IterLocked, vs.LockedIterations,
                                           maxZoom: maxZoom);
                if (!step.Ok && step.Refusal == JuliaMorphRefusal.TooDeep && map == null && odFound.Found)
                {
                    // #1876 — the step lands past 1e100: carry the minibrot on in BigFloat
                    // (on the search disk) and take the step there.
                    var deep = await Task.Run(() => DeepNucleusFinder.CarryOn(odFound, target, reach, ct: ct), ct);
                    if (deep.Found)
                    {
                        ApplyMorphStep(JuliaMorph.PlanDeep(deep, zoomLog10, vs.Quality, vs.IterLocked, vs.LockedIterations), period);
                        return;
                    }
                }
                if (!step.Ok && step.Refusal == JuliaMorphRefusal.TooDeep && deepMap is { DeepNuclei: true })
                {
                    // #1952 — the step lands past double: the same minibrot, polished in BigFloat.
                    var seed = FFMath.ExactCentre.FromDeep(nucleus, DeepGeneralFinder.PrecisionFor(generalReach));
                    var deep = await Task.Run(() => DeepGeneralFinder.FindNucleus(deepMap, seed, period, generalReach, ct), ct);
                    if (deep.Found) { ApplyDeepGeneralMorph(deep, deepMap, zoomLog10); return; }
                }
                if (!step.Ok)
                {
                    FinderStatus = step.Refusal == JuliaMorphRefusal.NotDeeper
                        ? $"The period-{period} minibrot there is not deeper than this view — click further out in the pattern."
                        : $"That step would pass the deepest zoom ({Fmt(maxZoom)}).";
                    return;
                }
                ApplyMorphStep(step, period);
            }
            finally
            {
                // Re-arm after the search settles (also after a miss), unless
                // the user cancelled meanwhile.
                Dispatcher.UIThread.Post(RearmMorph);
            }
        });
        return true;
    }

    // #1952 — a morph step of a general family past double.
    private async Task DeepMorphStepAsync(IDeepOrbitMap map, FFMath.ExactCentre target, double reachLog10, double zoomLog10, CancellationToken ct)
    {
        var q = await Task.Run(() => DeepGeneralFinder.FindMinibrot(map, target, reachLog10, ct: ct), ct);
        if (!q.Found)
        {
            FinderStatus = $"No minibrot within {MorphPickRadiusPx} px of that point — click elsewhere in the pattern.";
            return;
        }
        ApplyDeepGeneralMorph(q, map, zoomLog10);
    }

    private void ApplyDeepGeneralMorph(in DeepGeneralNucleus q, IOrbitMap map, double zoomLog10)
    {
        var vs = Shell.Main.ViewState;
        double maxLog = Math.Log10(FamilyDepth.MaxZoomFor(vs.FractalType, map));
        var step = JuliaMorph.PlanDeep(q, zoomLog10, vs.Quality, vs.IterLocked, vs.LockedIterations, maxZoomLog10: maxLog);
        if (step.Refusal == JuliaMorphRefusal.TooDeep) { FinderStatus = $"That step would pass {vs.FractalType}'s deepest zoom (1e{maxLog:F0})."; return; }
        ApplyMorphStep(step, q.Period);
    }

    // Apply a planned morph step and record it in the morph path (#1876: shared by the
    // OD, deep and hand-off routes).
    private void ApplyMorphStep(in JuliaMorphStep step, int period)
    {
        if (!step.Ok)
        {
            FinderStatus = $"The period-{period} minibrot there is not deeper than this view — click further out in the pattern.";
            return;
        }
        var vs = Shell.Main.ViewState;
        if (_morphSteps.Count > 0 && _morphType != vs.FractalType) _morphSteps.Clear();   // another family's path
        int dropped = 0;
        if (_morphSteps.Count == 0)
        {
            _morphType = vs.FractalType;
            _morphSteps.Add(MorphPathStep.FromView(vs, 0, vs.IterLocked ? 0 : vs.PreferredIterations));
        }
        else if (_morphAt < _morphSteps.Count - 1)
        {
            // #1438 — a step taken from an earlier layer: the path branches there.
            dropped = _morphSteps.Count - 1 - _morphAt;
            _morphSteps.RemoveRange(_morphAt + 1, dropped);
        }
        string note = ApplyPlan(step.Plan);
        if (dropped > 0) note = $" It replaces the {(dropped == 1 ? "layer" : $"{dropped} layers")} after layer {_morphAt}.{note}";
        string z = FracturingFog.ViewState.ZoomLog.Format(step.Plan.Zoom, step.Plan.ZoomLog10, 4);
        _morphSteps.Add(MorphPathStep.FromView(vs, period, step.Plan.PreferredIterations));
        _morphAt = _morphSteps.Count - 1;
        RefreshMorphEntries();
        _morphLayerStatus = $"Morph layer {_morphAt}: toward the period-{period} minibrot, zoom {z} ({step.Plan.Quality.Name}).";
        _morphLayerNote = note;
        // #1827 — the next click waits for this layer's frame (OnMorphFrameCompleted re-arms).
        HookMorphFrames();
        _morphGate.StepApplied();
        FinderStatus = $"{_morphLayerStatus} Rendering it: click the next target once it is on screen.{note}";
    }

    private void HookMorphFrames()
    {
        if (_morphFrameHooked) return;
        Shell.Main.RenderHost.FrameCompleted += OnMorphFrameCompleted;
        _morphFrameHooked = true;
    }

    // #1827 — a frame completed (any thread): once it shows the current view, take clicks again.
    private void OnMorphFrameCompleted(object? sender, FracturingFog.Render.RenderFrameInfo info)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var vs = Shell.Main.ViewState;
            if (!_morphGate.FrameCompleted(in info, vs.CenterX, vs.ZoomLog10)) return;
            if (!IsMorphing) return;
            RearmMorph();
            if (IsPickArmed) FinderStatus = $"{_morphLayerStatus} Click the next target.{_morphLayerNote}";
        });
    }

    // Drop the last layer and show the one before it. #1438: by its own view, not by Back, so it
    // is right after the user has gone somewhere else in between.
    private void UndoMorphStep()
    {
        if (!HasMorphSteps || !MorphTypeMatches()) return;
        int undone = _morphSteps.Count - 1;
        _morphSteps.RemoveAt(undone);
        ShowMorphStep(undone - 1);
        if (_morphSteps.Count == 1) _morphSteps.Clear();   // only the start view is left: no path
        RefreshMorphEntries();
        FinderStatus = undone > 1 ? $"Undid layer {undone}." : "Undid the first layer.";
    }

    private void ClearMorphPath()
    {
        _morphSteps.Clear();
        _morphAt = 0;
        RefreshMorphEntries();
        Shell.RecalledMorphPath = null;
        FinderStatus = IsMorphing ? "Morph path cleared: the next click starts a new one from this view." : "Morph path cleared.";
    }

    private void GoToMorphStep(int index)
    {
        if (index < 0 || index >= _morphSteps.Count || !MorphTypeMatches()) return;
        ShowMorphStep(index);
        RefreshMorphEntries();
        string z = FracturingFog.ViewState.ZoomLog.Format(
            FracturingFog.ViewState.ZoomLog.FromLog10(_morphSteps[index].ZoomLog10), _morphSteps[index].ZoomLog10, 4);
        FinderStatus = (index == 0 ? $"The view the morph started from, zoom {z}." : $"Morph layer {index}, zoom {z}.")
            + (index < _morphSteps.Count - 1 ? " A morph step from here replaces the layers after it." : "");
    }

    private bool MorphTypeMatches()
    {
        if (Shell.Main.ViewState.FractalType == _morphType) return true;
        FinderStatus = $"This morph path belongs to {_morphType}: switch to it first.";
        return false;
    }

    // Show one of the path's views: exact centre, zoom, tier and its own iteration count.
    private void ShowMorphStep(int index)
    {
        var s = _morphSteps[index];
        var key = s.ToKey();
        if (!FracturingFog.Abstractions.Animation.View2DTrack.TryCentre(key, out var centre)) return;
        var main = Shell.Main;
        var vs = main.ViewState;
        Shell.RecordNavChange();
        new FracturingFog.Abstractions.Animation.View2DPose(centre, s.ZoomLog10, s.RotationDeg).ApplyTo(vs);
        var q = MinibrotJump.QualityFor(vs.Quality, vs.Zoom);
        if (!ReferenceEquals(q, vs.Quality))
        {
            vs.Quality = q;
            main.SetQualitySilent(q);
            Menu.SetQualitySilent(q.Name);
        }
        vs.PreferredIterations = vs.IterLocked ? 0 : s.Iterations;
        // #1827 — until this view's frame is on screen the window may still show the one left,
        // so an armed morph click waits for it as after a step.
        if (IsMorphing)
        {
            HookMorphFrames();
            DisarmPick();
            _morphGate.StepApplied();
            _morphLayerStatus = index == 0 ? "Back at the morph's start view." : $"Back at morph layer {index}.";
            _morphLayerNote = "";
        }
        main.RenderHost.Trigger();
        _morphAt = index;
    }

    /// <summary>#1438 — show the path saved with a region that was just opened.</summary>
    internal void LoadMorphPath(System.Collections.Generic.IReadOnlyList<MorphPathStep> path, FractalType type)
    {
        if (!MorphPath.IsUsable(path)) return;
        _morphSteps.Clear();
        _morphSteps.AddRange(MorphPath.Clone(path)!);
        _morphType = type;
        int at = MorphPath.IndexOfView(_morphSteps, Shell.Main.ViewState);
        _morphAt = at >= 0 ? at : _morphSteps.Count - 1;
        RefreshMorphEntries();
    }

    private void RefreshMorphEntries()
    {
        MorphPathEntries.Clear();
        if (HasMorphSteps)
            for (int i = 0; i < _morphSteps.Count; i++)
                MorphPathEntries.Add(new MorphPathEntry(i, _morphSteps[i].Describe(i), i == _morphAt, GoToMorphStepCommand));
        this.RaisePropertyChanged(nameof(HasMorphSteps));
    }

    // ── #1237: location → angles ───────────────────────────────────────

    private string _locationAngleInfo = "";

    /// <summary>The external angles (and internal address) of the last
    /// minibrot / Misiurewicz point the finder went to, once computed.</summary>
    public string LocationAngleInfo
    {
        get => _locationAngleInfo;
        private set
        {
            this.RaiseAndSetIfChanged(ref _locationAngleInfo, value);
            this.RaisePropertyChanged(nameof(HasLocationAngles));
        }
    }

    public bool HasLocationAngles => _locationAngleInfo.Length > 0;

    private string _locationAngle = "", _locationAddress = "";

    /// <summary>The found point's (lower) external angle, for Copy angle.</summary>
    public string LocationAngle
    {
        get => _locationAngle;
        private set { this.RaiseAndSetIfChanged(ref _locationAngle, value); this.RaisePropertyChanged(nameof(HasLocationAngle)); }
    }

    /// <summary>The found component's angled internal address, for Copy address.</summary>
    public string LocationAddress
    {
        get => _locationAddress;
        private set { this.RaiseAndSetIfChanged(ref _locationAddress, value); this.RaisePropertyChanged(nameof(HasLocationAddress)); }
    }

    public bool HasLocationAngle => _locationAngle.Length > 0;
    public bool HasLocationAddress => _locationAddress.Length > 0;

    public ReactiveCommand<Unit, Unit> CopyLocationAngleCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> CopyLocationAddressCommand { get; private set; } = null!;

    private void InitLocationCopy()
    {
        CopyLocationAngleCommand = ReactiveCommand.Create(
            () => CopyFinderText(LocationAngle, "Angle"), this.WhenAnyValue(x => x.HasLocationAngle));
        CopyLocationAddressCommand = ReactiveCommand.Create(
            () => CopyFinderText(LocationAddress, "Address"), this.WhenAnyValue(x => x.HasLocationAddress));
    }

    private void CopyFinderText(string text, string what)
    {
        if (text.Length == 0) return;
        Shell.RequestCopyToClipboard(text);
        FinderStatus = $"{what} copied: {text} — paste it into Angle and press Go to come back here.";
    }

    private void SetLocation(string info, string angle = "", string address = "")
    {
        LocationAngleInfo = info;
        LocationAngle = angle;
        LocationAddress = address;
    }

    // #1873 — past the angle search's reach say so at once, rather than search and fail.
    private bool AnglesOutOfReach(int preperiod, int period)
    {
        if (LocationAngles.WithinReach(preperiod, period)) return false;
        string what = preperiod > 0 ? $"M({preperiod},{period})" : $"period {period}";
        SetLocation($"Its external angles are not searched: {what} is past the angle search's reach "
            + $"({LocationAngles.MaxAnglePeriod} digits; each digit is a ray step, and the cost grows with its square).");
        return true;
    }

    private async Task ShowComponentAnglesAsync(NucleusResult found, CancellationToken ct)
    {
        if (AnglesOutOfReach(0, found.Period)) return;
        SetLocation("Finding its external angles…");
        var angles = await Task.Run(() => LocationAngles.ComponentAngles(found, ct), ct);
        if (angles.Count == 0) { SetLocation("Its external angles could not be verified."); return; }
        string address = await Task.Run(() => AngledAddressText(angles[0]), ct);
        SetLocation($"Angles {string.Join(", ", angles)} · address {address}", angles[0].ToString(), address);
    }

    // The angled internal address (pastes back to exactly this component);
    // the plain address when the angled one cannot be resolved.
    private static string AngledAddressText(ExternalAngle angle)
    {
        var angled = AddressAngles.AngledAddressOf(angle);
        return angled != null ? AddressAngles.Format(angled) : string.Join(" → ", angle.InternalAddress(64));
    }

    private async Task ShowMisiurewiczAnglesAsync(MisiurewiczResult m, double scale, CancellationToken ct)
    {
        if (AnglesOutOfReach(m.Preperiod, m.Period)) return;
        SetLocation("Finding its external angles…");
        var angles = await Task.Run(() => LocationAngles.MisiurewiczAngles(m, scale, ct), ct);
        if (angles.Count == 0) { SetLocation("Its external angles could not be verified."); return; }
        // A Misiurewicz point has no internal address (addresses name components).
        SetLocation($"{(angles.Count == 1 ? "Angle" : $"{angles.Count} rays land here:")} {string.Join(", ", angles)}",
                    angles[0].ToString());
    }

    // #1873 (C7e) — the angles of a minibrot found past 1e100. Each candidate is verified by
    // landing it in arbitrary precision, which takes seconds per angle at depth.
    private async Task ShowDeepComponentAnglesAsync(DeepNucleusResult found, CancellationToken ct)
    {
        if (AnglesOutOfReach(0, found.Period)) return;
        SetLocation("Finding its external angles (arbitrary precision: this can take a while)…");
        var angles = await Task.Run(() => DeepLocationAngles.ComponentAngles(found, ct), ct);
        if (angles.Count == 0) { SetLocation("Its external angles could not be verified."); return; }
        string address = await Task.Run(() => AngledAddressText(angles[0]), ct);
        SetLocation($"Angles {string.Join(", ", angles)} · address {address}", angles[0].ToString(), address);
    }

    // #1873 — the angles of a Misiurewicz point snapped past 1e100.
    private async Task ShowDeepMisiurewiczAnglesAsync(DeepMisiurewiczResult m, double scaleLog10, CancellationToken ct)
    {
        if (AnglesOutOfReach(m.Preperiod, m.Period)) return;
        SetLocation("Finding its external angles (arbitrary precision: this can take a while)…");
        var angles = await Task.Run(() => DeepLocationAngles.MisiurewiczAngles(m, scaleLog10, ct), ct);
        if (angles.Count == 0) { SetLocation("Its external angles could not be verified."); return; }
        SetLocation($"{(angles.Count == 1 ? "Angle" : $"{angles.Count} rays land here:")} {string.Join(", ", angles)}",
                    angles[0].ToString());
    }

    private static string Fmt(double v) => v.ToString("G4", CultureInfo.InvariantCulture);
}

/// <summary>#1438 — one view of the morph path in the Find list; <see cref="Go"/> goes there.</summary>
public sealed record MorphPathEntry(int Index, string Text, bool IsCurrent, ReactiveCommand<int, Unit> Go)
{
    public global::Avalonia.Media.FontWeight Weight => IsCurrent ? global::Avalonia.Media.FontWeight.SemiBold : global::Avalonia.Media.FontWeight.Normal;
    public string Marker => IsCurrent ? "▸" : "";
}
