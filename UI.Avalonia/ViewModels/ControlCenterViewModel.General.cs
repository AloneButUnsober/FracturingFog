// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ControlCenterViewModel.General.cs
//
// Explore ▸ Find for the families beyond z² + c — finder S7 (#1191).
// Multibrot (and the Generated z³/z⁴/z⁵), Burning Ship, Tricorn and
// autonomous User Equations get Zoom to minibrot, Snap to spiral and Julia
// morph through the double-precision R² Newton engine (GeneralFinder over an
// IOrbitMap). Detect period stays z² + c only. Like the Mandelbrot finders
// these only move centre / zoom / quality / first-render iterations, which the
// --batch Command builder already captures.
//
// #1242 adds: Go to angle for z^d + c with base-d angles (BaseAngle,
// MultibrotRay), and the critical points of a User Equation, one of which can
// be applied as the z₀ seed (CriticalPoints). The seed changes the render; it
// reaches the batch through the region snapshot (--param UserEquationSeed=…).
//
// #1916 (epic #1253, D11) — past zoom 1e13 (these families render to 1e290 on the perturbation
// engine) Zoom to minibrot and Snap to spiral run DeepGeneralFinder (BigFloat orbits, the exact centre,
// the log zoom) for Multibrot, Tricorn and Burning Ship. The jump is MinibrotJump.AtDeep, as the deep
// z² + c finder's. #1952: a User Equation too, where the engine renders it past double (its BigFloat map comes
// from the host, Shell.CreateDeepEquationMap); base-d angles land past double (DeepMultibrotRay), and the
// Julia morph goes on there (Finder.cs, DeepMorphStepAsync).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;

using ReactiveUI;

using FracturingFog.Abstractions.Explore;
using FracturingFog.FFMath;
using FracturingFog.Models;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class ControlCenterViewModel
{
    private FinderTrack TrackOf(FractalType t) => OrbitMaps.TrackFor(t);

    /// <summary>The current family's map for the general finders, built on the
    /// UI thread from a snapshot of its parameters. Null (with the reason) when
    /// the family has none, the User Equation does not compile or depends on
    /// n / prev, or the view is past double precision.</summary>
    private IOrbitMap? BuildOrbitMap(out string why)
    {
        var vs = Shell.Main.ViewState;
        why = "";
        var fp = vs.FractalParameters;
        if (vs.Zoom > AutoExplorer.DoubleMaxZoom)
        {
            // #1916 — the deep finders take the families with a BigFloat orbit.
            if (vs.FractalType != FractalType.UserEquation)
            {
                if (OrbitMaps.For(vs.FractalType, fp) is IDeepOrbitMap deep) return deep;
                why = $"{vs.FractalType}'s finders stop at zoom 1e13.";
                return null;
            }
            // #1952 — a User Equation, when it renders past double.
            var (eq, reason) = Shell.CreateDeepEquationMap?.Invoke(fp) ?? (null, null);
            if (eq == null)
                why = "Past zoom 1e13 the finders need an equation that renders there; this one does not"
                    + (string.IsNullOrWhiteSpace(reason) ? "." : $" ({reason}).");
            return eq;
        }
        if (vs.FractalType != FractalType.UserEquation)
        {
            var map = OrbitMaps.For(vs.FractalType, fp);
            if (map == null) why = $"No finder for {vs.FractalType} — use Auto-explore.";
            return map;
        }

        var step = ParseUserStep(fp, out why);
        if (step == null) return null;
        if (!UserEquationMap.IsAutonomous(step))
        {
            why = "This equation depends on n / iter / prev, so it has no fixed minibrots — use Auto-explore.";
            return null;
        }
        try
        {
            // #1952 — with a BigFloat step behind it where there is one: the same map in double, and the
            // searches can go on past double from here.
            if (Shell.CreateDeepEquationMap?.Invoke(fp).Map is { } withBig) return withBig;
            string seedSrc = fp.UserEquationSeed?.Trim() ?? "";
            var seed = seedSrc.Length > 0 ? SandboxExpression.Parse(seedSrc) : null;
            return new UserEquationMap(step, seed, fp.EscapeRadius, fp.UserEquationSource!.Trim());
        }
        catch (Exception ex)
        {
            why = $"The z₀ seed does not compile: {ex.Message}";
            return null;
        }
    }

    // Parses the User Equation's step the way the calculator compiles it.
    private static SandboxExpression? ParseUserStep(FractalParameters fp, out string why)
    {
        why = "";
        string src = fp.UserEquationSource ?? "";
        if (string.IsNullOrWhiteSpace(src)) { why = "The User Equation has no source."; return null; }
        try
        {
            string dsl = FracturingFog.CalculatorGen.EquationPreprocessor.Preprocess(src, out FracturingFog.CalculatorGen.PreprocessDiagnostic? diag);
            if (diag != null) { why = $"The equation does not compile: {diag.Message}"; return null; }
            return SandboxExpression.Parse(dsl);
        }
        catch (Exception ex)
        {
            why = $"The equation does not compile: {ex.Message}";
            return null;
        }
    }

    private static V2 ToV2(in DeepComplex c) => new(c.Re.X0, c.Im.X0);
    private static DeepComplex ToDeep(V2 v) => new(v.X, v.Y);

    // S2 for the general families.
    private Task GeneralZoomToMinibrotAsync()
    {
        var map = BuildOrbitMap(out string why);
        if (map == null) { FinderStatus = why; return Task.CompletedTask; }
        var vs = Shell.Main.ViewState;
        if (vs.Zoom > AutoExplorer.DoubleMaxZoom && map is IDeepOrbitMap deepMap) return GeneralZoomToMinibrotDeepAsync(deepMap);   // #1916
        var (w, h) = Shell.Main.RenderHost.LastPresentedSize;
        var centre = ToV2(vs.GetCenter());
        double radius = PeriodDetector.ViewDiskRadius(vs.Zoom, w, h);
        FinderStatus = $"Searching for a minibrot ({map.Name})…";
        return RunFinderAsync(async ct =>
        {
            int lastShown = 0;
            void OnPeriod(int p)
            {
                if (p - lastShown < 16 && lastShown != 0) return;
                lastShown = p;
                global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (IsFinderBusy) FinderStatus = $"Searching… trying period {p}"; });
            }
            var g = await Task.Run(() => GeneralFinder.FindMinibrot(map, centre, radius, onPeriod: OnPeriod, ct: ct), ct);
            if (g.Status == GeneralStatus.PastDouble && map is IDeepOrbitMap pd && pd.DeepNuclei)
            {
                // #1954 — double could not resolve the candidates here (by a Misiurewicz point
                // ‖∂z_p/∂c‖ grows like λ^p): search the view in BigFloat instead.
                FinderStatus = $"Double precision cannot resolve the minibrots here; searching past double ({map.Name})…";
                await DeepMinibrotSearchAsync(pd, ct);
                return;
            }
            if (!g.Found || !(g.Zoom > 0))
            {
                FinderStatus = g.Status == GeneralStatus.PastDouble
                    ? $"No minibrot found: double precision cannot resolve the candidates in this view (zoom {Fmt(vs.Zoom)}). Pan or zoom out and retry."
                    : $"No minibrot found in view (zoom {Fmt(vs.Zoom)}). Pan or zoom out and retry.";
                return;
            }
            if (g.Zoom > AutoExplorer.DoubleMaxZoom)
            {
                // #1916 — polish the nucleus in BigFloat and jump past double, where the family renders there.
                if (map is IDeepOrbitMap dm && dm.DeepNuclei)
                {
                    double rl = Math.Log10(radius);
                    var seed = FFMath.ExactCentre.FromDeep(ToDeep(g.Point), DeepGeneralFinder.PrecisionFor(rl));
                    var deep = await Task.Run(() => DeepGeneralFinder.FindNucleus(dm, seed, g.Period, rl, ct), ct);
                    if (deep.Found) { ApplyDeepGeneral(deep, map); return; }
                }
                FinderStatus = $"Found a period-{g.Period} minibrot, but framing it needs zoom {Fmt(g.Zoom)} — past double precision (1e13).";
                return;
            }
            var plan = MinibrotJump.At(ToDeep(g.Point), g.Zoom, g.Period, vs.Quality, vs.IterLocked, vs.LockedIterations);
            if (plan is not MinibrotJumpPlan p) return;
            string note = ApplyPlan(p);
            FinderStatus = $"Period {g.Period} minibrot ({map.Name}) → zoom {Fmt(p.Zoom)}.{note}";
        });
    }

    // #1916 — S2 past double: DeepGeneralFinder on the exact centre and the log view radius.
    private Task GeneralZoomToMinibrotDeepAsync(IDeepOrbitMap map)
    {
        if (!map.DeepNuclei)
        {
            FinderStatus = NoDeepNuclei(map);
            return Task.CompletedTask;
        }
        FinderStatus = $"Searching for a minibrot ({map.Name}, past double)…";
        return RunFinderAsync(ct => DeepMinibrotSearchAsync(map, ct));
    }

    // Why the deep minibrot search does not run on a map (#1952).
    private static string NoDeepNuclei(IDeepOrbitMap map)
        => $"No minibrot search past zoom 1e13 for {map.Name}. " + (map.WhyNoNuclei is { } why ? why + ". " : "") + "Snap to spiral works.";

    // The BigFloat minibrot search over the current view (#1916), also run when the
    // double search is past double at a shallower zoom (#1954).
    private async Task DeepMinibrotSearchAsync(IDeepOrbitMap map, System.Threading.CancellationToken ct)
    {
        var vs = Shell.Main.ViewState;
        var (w, h) = Shell.Main.RenderHost.LastPresentedSize;
        double zl = vs.ZoomLog10;
        var exact = vs.CenterExact ?? FFMath.ExactCentre.FromDeep(vs.GetCenter(), FFMath.BigFloat.PrecisionForZoom(zl));
        double rl = DeepNucleusFinder.ViewDiskRadiusLog10(zl, w, h);
        void OnPeriod(int p) => global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (IsFinderBusy) FinderStatus = $"Searching… trying period {p}"; });
        var g = await Task.Run(() => DeepGeneralFinder.FindMinibrot(map, exact, rl, onPeriod: OnPeriod, ct: ct), ct);
        if (!g.Found)
        {
            FinderStatus = $"No minibrot found in view (zoom {Fmt(vs.Zoom)}). Pan or zoom out and retry.";
            return;
        }
        ApplyDeepGeneral(g, map);
    }

    // Jump to a deep minibrot, within the family's render limit (FamilyDepth).
    private void ApplyDeepGeneral(in DeepGeneralNucleus g, IOrbitMap map, string prefix = "")
    {
        var vs = Shell.Main.ViewState;
        double maxLog = Math.Log10(FamilyDepth.MaxZoomFor(vs.FractalType, map));
        if (!(g.ZoomLog10 <= maxLog))
        {
            FinderStatus = $"{prefix}Found a period-{g.Period} minibrot, but framing it needs zoom 1e{g.ZoomLog10:F0} — past {vs.FractalType}'s limit (1e{maxLog:F0}).";
            return;
        }
        var plan = MinibrotJump.AtDeep(g.Point, g.ZoomLog10, g.Period, vs.Quality, vs.IterLocked, vs.LockedIterations);
        string note = ApplyPlan(plan);
        FinderStatus = $"{prefix}Period {g.Period} minibrot ({map.Name}) → zoom {FracturingFog.ViewState.ZoomLog.Format(plan.Zoom, plan.ZoomLog10, 4)}.{note}";
    }

    // #1952 — a base-d ray that landed on a Misiurewicz point past double: the exact point, framed by the
    // log context radius, in the tier that depth needs (as ApplyDeepMisiurewiczLanding for z² + c).
    private void ApplyDeepGeneralMisiurewicz(in DeepGeneralRayLanding landing, string prefix)
    {
        var main = Shell.Main;
        var vs = main.ViewState;
        var m = landing.Misiurewicz;
        var (w, h) = main.RenderHost.LastPresentedSize;
        double zoomLog10 = Math.Log10(PeriodDetector.ViewDiskRadius(1.0, w, h)) - landing.ContextRadiusLog10;
        double maxLog = Math.Log10(FamilyDepth.MaxZoomFor(vs.FractalType));
        if (!(zoomLog10 <= maxLog))
        {
            FinderStatus = $"{prefix}Misiurewicz point M({m.Preperiod},{m.Period}), but framing it needs zoom 1e{zoomLog10:F0} — past {vs.FractalType}'s limit (1e{maxLog:F0}).";
            return;
        }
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
        double mult = Math.Pow(2, m.MultiplierLog2);
        FinderStatus = $"{prefix}Misiurewicz point M({m.Preperiod},{m.Period}), zoom {FracturingFog.ViewState.ZoomLog.Format(zoom, zoomLog10, 4)}: the pattern repeats every ×{Fmt(mult)} zoom.";
        SetLoopTarget(m.Point.ToDeep(), mult, null, m.Period, juliaPreview: false, exact: m.Point);
    }

    // #1916 — S3 past double: the exact click point and the log reach.
    private void GeneralSnapDeep(IDeepOrbitMap map, FFMath.ExactCentre click, double reachLog10)
    {
        FinderStatus = $"Searching for a spiral / branch point ({map.Name}, past double)…";
        _ = RunFinderAsync(ct => DeepSnapAsync(map, click, reachLog10, ct));
    }

    // The BigFloat Misiurewicz search by the click (#1916), also run when the double
    // search is past double at a shallower zoom (#1954).
    private async Task DeepSnapAsync(IDeepOrbitMap map, FFMath.ExactCentre click, double reachLog10, System.Threading.CancellationToken ct)
    {
        var vs = Shell.Main.ViewState;
        var m = await Task.Run(() => DeepGeneralFinder.FindNearMisiurewicz(map, click, reachLog10, ct: ct), ct);
        if (!m.Found)
        {
            FinderStatus = $"No spiral / branch point within {SnapPickRadiusPx} px of the click. Click nearer its centre, or zoom in.";
            return;
        }
        Shell.RecordNavChange();
        vs.SetCenterExact(m.Point);
        Shell.Main.RenderHost.Trigger();
        double mult = Math.Pow(2, m.MultiplierLog2);
        FinderStatus = $"Misiurewicz point M({m.Preperiod},{m.Period}): the pattern repeats every ×{Fmt(mult)} zoom.";
        SetLoopTarget(m.Point.ToDeep(), mult, null, m.Period, juliaPreview: false, exact: m.Point);
    }

    // S3 for the general families: recentre on the Misiurewicz point.
    private void GeneralSnap(IOrbitMap map, V2 click, double reach)
    {
        var vs = Shell.Main.ViewState;
        FinderStatus = $"Searching for a spiral / branch point ({map.Name})…";
        _ = RunFinderAsync(async ct =>
        {
            var m = await Task.Run(() => GeneralFinder.FindNearMisiurewicz(map, click, reach, ct: ct), ct);
            if (m.Status == GeneralStatus.PastDouble && map is IDeepOrbitMap pd)
            {
                // #1954 — double could not resolve a candidate by the click: search in BigFloat.
                FinderStatus = $"Double precision cannot resolve the point here; searching past double ({map.Name})…";
                double rl = Math.Log10(reach);
                await DeepSnapAsync(pd, FFMath.ExactCentre.FromDeep(ToDeep(click), DeepGeneralFinder.PrecisionFor(rl)), rl, ct);
                return;
            }
            if (!m.Found)
            {
                FinderStatus = $"No spiral / branch point within {SnapPickRadiusPx} px of the click. Click nearer its centre, or zoom in.";
                return;
            }
            Shell.RecordNavChange();
            vs.SetCenter(ToDeep(m.Point));
            Shell.Main.RenderHost.Trigger();
            string turn = m.TurnDegrees is double t ? $", turning {t:0.#}°" : "";
            FinderStatus = $"Misiurewicz point M({m.Preperiod},{m.Period}): the pattern repeats every ×{Fmt(m.Multiplier)} zoom{turn}.";
            // #1235 — a loop when the cycle is conformal (no J_c: z² + c only).
            SetLoopTarget(ToDeep(m.Point), m.Multiplier, m.TurnDegrees, m.Period, juliaPreview: false);
        });
    }

    // ── #1242: base-d external angles for z^d + c ───────────────────────

    // The Multibrot map of the current family, or null (z² + c, other families).
    private MultibrotMap? CurrentMultibrot()
    {
        var vs = Shell.Main.ViewState;
        return TrackOf(vs.FractalType) == FinderTrack.General
            ? OrbitMaps.For(vs.FractalType, vs.FractalParameters) as MultibrotMap
            : null;
    }

    // The angle hint for the current family: binary (with addresses) for z² + c,
    // base d for z^d + c.
    private string DescribeAngleForView(string text)
    {
        var vs = Shell.Main.ViewState;
        if (TrackOf(vs.FractalType) != FinderTrack.General) return DescribeAngle(text);
        if (CurrentMultibrot() is not MultibrotMap mm) return "External angles apply to z² + c and z^d + c (Mandelbrot, Multibrot) only.";
        int d = mm.Degree;
        if (d > BaseAngle.MaxBase) return $"Angles are supported up to degree {BaseAngle.MaxBase}.";
        if (string.IsNullOrWhiteSpace(text)) return $"Base-{d} angle for {mm.Name}, e.g. .(01)  .0(1)  1/{d * d - 1}";
        if (LooksLikeAddress(text)) return $"Internal addresses are z² + c only; enter a base-{d} angle or a fraction p/q.";
        if (!BaseAngle.TryParse(text, d, out var a, out var err)) return err ?? "Not an angle.";
        var (n, q) = a!.Fraction;
        string frac = q.ToString().Length <= 24 ? $" = {n}/{q}" : "";
        string kind = a.IsPeriodic
            ? $"periodic, period {a.Period}: lands on a period-{a.Period} minibrot (root or co-root)"
            : $"preperiod {a.Preperiod}, period {a.Period}: lands on a Misiurewicz point";
        return $"{a} (base {d}){frac} — {kind}.";
    }

    private Task GeneralGoToAngleAsync()
    {
        var vs = Shell.Main.ViewState;
        if (CurrentMultibrot() is not MultibrotMap mm)
        {
            FinderStatus = $"External angles apply to z² + c and z^d + c (Mandelbrot, Multibrot) only — not {vs.FractalType}.";
            return Task.CompletedTask;
        }
        int d = mm.Degree;
        string text = AngleText;
        AngleInfo = DescribeAngleForView(text);
        if (d > BaseAngle.MaxBase) { FinderStatus = AngleInfo; return Task.CompletedTask; }
        if (LooksLikeAddress(text) || !BaseAngle.TryParse(text, d, out var angle, out var err))
        {
            FinderStatus = LooksLikeAddress(text) ? "Internal addresses are z² + c only." : AngleInfo;
            return Task.CompletedTask;
        }
        FinderStatus = $"Tracing the base-{d} ray at {angle}…";
        return RunFinderAsync(async ct =>
        {
            var landing = await Task.Run(() => MultibrotRay.Land(mm, angle!, ct: ct), ct);
            string prefix = $"Ray {angle} (base {d}) → ";
            // #1952 — not landed in double, or landed past what double frames: trace it again in BigFloat.
            var (lw, lh) = Shell.Main.RenderHost.LastPresentedSize;
            bool deeper = landing.Status switch
            {
                RayLandingStatus.Component => !(landing.Nucleus.Zoom > 0 && landing.Nucleus.Zoom <= AutoExplorer.DoubleMaxZoom),
                RayLandingStatus.Misiurewicz => !(PeriodDetector.ViewDiskRadius(1.0, lw, lh) / landing.ContextRadius <= AutoExplorer.DoubleMaxZoom),
                _ => true,
            };
            if (deeper)
            {
                FinderStatus = $"Tracing the base-{d} ray at {angle} in arbitrary precision…";
                var deep = await Task.Run(() => DeepMultibrotRay.Land(mm, angle!, ct: ct), ct);
                switch (deep.Status)
                {
                    case RayLandingStatus.Component: ApplyDeepGeneral(deep.Nucleus, mm, prefix); break;
                    case RayLandingStatus.Misiurewicz: ApplyDeepGeneralMisiurewicz(deep, prefix); break;
                    default: FinderStatus = $"{prefix}{deep.Detail ?? landing.Detail ?? "could not land the ray."}"; break;
                }
                return;
            }
            switch (landing.Status)
            {
                case RayLandingStatus.Component:
                {
                    var g = landing.Nucleus;
                    var plan = MinibrotJump.At(ToDeep(g.Point), g.Zoom, g.Period, vs.Quality, vs.IterLocked, vs.LockedIterations);
                    if (plan is not MinibrotJumpPlan p) return;
                    string note = ApplyPlan(p);
                    FinderStatus = $"{prefix}period {g.Period} minibrot ({mm.Name}) → zoom {Fmt(p.Zoom)}.{note}";
                    break;
                }
                case RayLandingStatus.Misiurewicz:
                {
                    var m = landing.Misiurewicz;
                    var main = Shell.Main;
                    var (w, h) = main.RenderHost.LastPresentedSize;
                    double zoom = PeriodDetector.ViewDiskRadius(1.0, w, h) / landing.ContextRadius;
                    Shell.RecordNavChange();
                    vs.SetCenter(ToDeep(m.Point));
                    vs.Zoom = zoom;
                    var q = MinibrotJump.QualityFor(vs.Quality, zoom);
                    if (!ReferenceEquals(q, vs.Quality))
                    {
                        vs.Quality = q;
                        main.SetQualitySilent(q);
                        Menu.SetQualitySilent(q.Name);
                    }
                    main.RenderHost.Trigger();
                    string turn = m.TurnDegrees is double t ? $", turning {t:0.#}°" : "";
                    FinderStatus = $"{prefix}Misiurewicz point M({m.Preperiod},{m.Period}), zoom {Fmt(zoom)}: the pattern repeats every ×{Fmt(m.Multiplier)} zoom{turn}.";
                    SetLoopTarget(ToDeep(m.Point), m.Multiplier, m.TurnDegrees, m.Period, juliaPreview: false);
                    break;
                }
                default:
                    FinderStatus = $"{prefix}{landing.Detail ?? "could not land the ray."}";
                    break;
            }
        });
    }

    // ── #1242: User Equation critical points → z₀ seed ──────────────────

    private IReadOnlyList<CriticalPoint> _criticalPoints = Array.Empty<CriticalPoint>();
    private IReadOnlyList<string> _criticalPointItems = Array.Empty<string>();
    private int _criticalPointIndex = -1;
    private string _criticalPointInfo = "";

    public ReactiveCommand<Unit, Unit> FindCriticalPointsCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> UseCriticalPointCommand { get; private set; } = null!;

    /// <summary>True for a User Equation (the critical-point row shows).</summary>
    public bool IsUserEquation => Shell.Main.SelectedFractalType == FractalType.UserEquation;

    public IReadOnlyList<string> CriticalPointItems
    {
        get => _criticalPointItems;
        private set { this.RaiseAndSetIfChanged(ref _criticalPointItems, value); this.RaisePropertyChanged(nameof(HasCriticalPoints)); }
    }

    public bool HasCriticalPoints => _criticalPointItems.Count > 0;

    public int CriticalPointIndex
    {
        get => _criticalPointIndex;
        set { this.RaiseAndSetIfChanged(ref _criticalPointIndex, value); this.RaisePropertyChanged(nameof(CanUseCriticalPoint)); }
    }

    /// <summary>The picked point does not move with c, so a constant seed reproduces it.</summary>
    public bool CanUseCriticalPoint
        => _criticalPointIndex >= 0 && _criticalPointIndex < _criticalPoints.Count && !_criticalPoints[_criticalPointIndex].DependsOnC;

    public string CriticalPointInfo
    {
        get => _criticalPointInfo;
        private set => this.RaiseAndSetIfChanged(ref _criticalPointInfo, value);
    }

    private void InitCriticalPoints()
    {
        FindCriticalPointsCommand = ReactiveCommand.Create(FindCriticalPoints);
        UseCriticalPointCommand = ReactiveCommand.Create(UseCriticalPoint,
            this.WhenAnyValue(x => x.CriticalPointIndex, x => x.CriticalPointItems, (_, _) => CanUseCriticalPoint));
        Shell.Main.WhenAnyValue(m => m.SelectedFractalType).Subscribe(_ =>
        {
            this.RaisePropertyChanged(nameof(IsUserEquation));
            AngleInfo = DescribeAngleForView(AngleText);
            ClearCriticalPoints();
        });
    }

    private void ClearCriticalPoints()
    {
        _criticalPoints = Array.Empty<CriticalPoint>();
        CriticalPointItems = Array.Empty<string>();
        CriticalPointIndex = -1;
        CriticalPointInfo = "";
    }

    private void FindCriticalPoints()
    {
        ClearCriticalPoints();
        var vs = Shell.Main.ViewState;
        if (vs.FractalType != FractalType.UserEquation) { CriticalPointInfo = "Critical points apply to a User Equation."; return; }
        var step = ParseUserStep(vs.FractalParameters, out string why);
        if (step == null) { CriticalPointInfo = why; return; }
        if (!UserEquationMap.IsAutonomous(step)) { CriticalPointInfo = "This equation depends on n / iter / prev, so its critical points move every step."; return; }
        var c = vs.GetCenter();
        var found = CriticalPoints.Find(step, new System.Numerics.Complex(c.Re.X0, c.Im.X0), out string? err);
        if (found == null) { CriticalPointInfo = err ?? "No critical points."; return; }
        if (found.Count == 0) { CriticalPointInfo = "No critical point found within |z| ≤ 16 (f′ never vanishes there)."; return; }
        _criticalPoints = found;
        CriticalPointItems = found.Select(p =>
            $"z = {p.SeedText}" + (p.Multiplicity > 1 ? $" (×{p.Multiplicity})" : "") + (p.DependsOnC ? " — moves with c" : "")).ToList();
        string current = string.IsNullOrWhiteSpace(vs.FractalParameters.UserEquationSeed) ? "0" : vs.FractalParameters.UserEquationSeed!.Trim();
        int match = -1;
        for (int i = 0; i < found.Count && match < 0; i++)
            if (!found[i].DependsOnC && found[i].SeedText == current) match = i;
        CriticalPointIndex = match >= 0 ? match : found.ToList().FindIndex(p => !p.DependsOnC);
        int moving = found.Count(p => p.DependsOnC);
        CriticalPointInfo = $"{found.Count} critical point{(found.Count == 1 ? "" : "s")}; z₀ is now {current}"
            + (match >= 0 ? " (a critical point)." : " (not a critical point).")
            + (moving > 0 ? $" {moving} move{(moving == 1 ? "s" : "")} with c (value shown at the view centre): write its formula into the User Equation z₀ seed instead." : "");
    }

    private void UseCriticalPoint()
    {
        if (!CanUseCriticalPoint) return;
        var p = _criticalPoints[_criticalPointIndex];
        string seed = p.SeedText;
        string? value = seed == "0" ? null : seed;   // blank = z₀ = 0
        if (Shell.SetUserEquationSeed is { } set) set(value);
        else
        {
            Shell.Main.ViewState.FractalParameters.UserEquationSeed = value;
            Shell.Main.RenderHost.Trigger();
        }
        CriticalPointInfo = $"z₀ = {seed}: the render now shows this critical point's parameter set. The seed rides along in the Command builder (--param UserEquationSeed).";
    }
}
