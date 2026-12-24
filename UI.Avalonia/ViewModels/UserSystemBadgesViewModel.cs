// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemBadgesViewModel.cs (#2258, Physics Lab P5d)
//
// The three badges of a User System view, shown in the status bar under the render and in the
// Physics Lab's header (the render surface is a native window that covers any Avalonia overlay, so
// the badges sit beside it, not on it):
//   * Route: GPU fp32 / GPU fp64 / CPU, with the reason the frame took that route
//     (UserSystemFrameReport.Route; the reasons come from UserSystemCalculator and OdeGpuFrame).
//   * Model: Conservative / Dissipative / Driven from the text (RealSystemModelClass), plus
//     "Physics simulation" / "Illustrative" for a built-in example or a saved copy of one.
//   * Drift: median and max relative energy drift of the last frame, steps per launch and launches
//     that used the whole step budget. Not a check for a dissipative or driven model (its energy is
//     meant to change); yellow for a conservative one whose median drift is over
//     DriftWarnFactor x the integrator tolerance.
// Plus the slow-render state (progress, Cancel, quarter-size quick look) and the node-budget refusal
// with its breakdown. The formatting is static and tested (S2258); the live part polls the
// Abstractions statics the calculator writes.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;

using FracturingFog.Models;
using FracturingFog.Render;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#2258 — why a User System frame took its route.</summary>
public enum UserSysRouteReason
{
    OnGpu, NotRequested, ComputeOff, NoDevice, ParityProbe, EmitterRefusal,
    NodeBudget, TextError, CompileFailed, CpuForced, Cancelled, Other,
}

/// <summary>#2258 — the Route badge: a label ("GPU fp32", "GPU fp64", "CPU"), the reason, and the flyout text.</summary>
public sealed record UserSysRouteBadge(string Label, UserSysRouteReason Reason, string ReasonText, string Detail)
{
    public bool OnCpu => !Label.StartsWith("GPU", StringComparison.Ordinal);

    public static UserSysRouteBadge Of(GpuRoute route, bool cancelled = false)
    {
        string label = route.State == GpuRouteState.Gpu ? "GPU " + (route.Mode ?? "fp64") : "CPU";
        var (reason, text) = route.State switch
        {
            GpuRouteState.Gpu => (UserSysRouteReason.OnGpu, "on " + (route.Reason ?? "the GPU")),
            GpuRouteState.NotRequested => (UserSysRouteReason.NotRequested, "GPU not asked for (CPU backend)"),
            _ => (route.Reason ?? "") switch
            {
                "GPU compute off" => (UserSysRouteReason.ComputeOff, "GPU compute is off"),
                "no GPU backend" => (UserSysRouteReason.NoDevice, "no GPU device"),
                "CPU faster" => (UserSysRouteReason.ParityProbe, "parity probe: the CPU measured faster"),
                "system not on GPU" => (UserSysRouteReason.EmitterRefusal, "the GPU emitter refuses this system"),
                "node budget" => (UserSysRouteReason.NodeBudget, "past the node budget"),
                "system text error" => (UserSysRouteReason.TextError, "the system text has an error"),
                "GPU compile failed" => (UserSysRouteReason.CompileFailed, "the GPU shader did not compile"),
                "CPU forced" => (UserSysRouteReason.CpuForced, "CPU forced by FF_GPU_USER_SYSTEM"),
                var other => (UserSysRouteReason.Other, other.Length > 0 ? other : "CPU"),
            },
        };
        string detail = route.Detail ?? route.Reason ?? "";
        if (cancelled)
        {
            text = "cancelled · last route " + text;
            reason = UserSysRouteReason.Cancelled;
            detail = "The last frame was cancelled before it finished; the route shown is the one before it. " + detail;
        }
        return new(label, reason, text, detail.Trim());
    }
}

/// <summary>#2258 — the Drift readout over a frame report.</summary>
public enum UserSysDriftState { None, Ok, Warning, NotACheck }

public sealed record UserSysDriftReadout(UserSysDriftState State, string Label, string Detail)
{
    /// <summary>A conservative model whose median drift is over this many times the integrator
    /// tolerance gets the yellow state (a per-step tolerance adds up over a launch's steps).</summary>
    public const double DriftWarnFactor = FracturingFog.Render.TrustLimits.DriftFactor;

    public static UserSysDriftReadout Of(UserSystemFrameReport? r, RealSystemModelKind model, double tolerance)
    {
        if (r == null || r.Launches == 0) return new(UserSysDriftState.None, "", "");
        string steps = $"{r.StepsMean.ToString("0.#", CultureInfo.InvariantCulture)} steps per launch (most {r.StepsMax:N0})"
                       + (r.AtStepCap > 0 ? $" · {r.AtStepCap:N0} launch{(r.AtStepCap == 1 ? "" : "es")} at the step cap ({r.StepBudget:N0})" : "");
        // #2234 — the declared invariants, beside the energy.
        bool invariants = !double.IsNaN(r.InvariantMedian);
        string kept = invariants ? $"invariants {Sci(r.InvariantMedian)} median · {Sci(r.InvariantMax)} max" : "";
        if (invariants) steps = "Invariant drift |I_end - I_0| relative to the size of I's terms, the worst of the declared invariants per launch. " + steps;
        if (r.DriftCount == 0)
            return invariants ? new(UserSysDriftState.Ok, kept, steps)
                : new(UserSysDriftState.None, "no energy line",
                "The system declares no energy, so the drift is not measured. " + steps);
        string label = $"drift {Sci(r.DriftMedian)} median · {Sci(r.DriftMax)} max" + (invariants ? " · " + kept : "");
        string what = $"Relative energy drift |E_end - E_0| / |E_0| over {r.DriftCount:N0} launches. " + steps;
        if (model is RealSystemModelKind.Dissipative or RealSystemModelKind.Driven)
            return new(UserSysDriftState.NotACheck, label + " · not a check",
                $"Not a check: a {model.ToString().ToLowerInvariant()} model is meant to change its energy. " + what);
        double limit = FracturingFog.Render.TrustLimits.Drift(tolerance, false);
        bool fixedStep = double.IsNaN(tolerance);   // #2235
        if (model == RealSystemModelKind.Conservative && r.DriftMedian > limit)
            return new(UserSysDriftState.Warning, "⚠ " + label,
                $"The energy should be kept, but the median drift is over {Sci(limit)} "
                + (fixedStep ? "with a fixed step: take a shorter step in the 'method' line. "
                    : $"({DriftWarnFactor:0} × the tolerance): lower the tolerance or the largest step. ") + what);
        return new(UserSysDriftState.Ok, label, what);
    }

    public static string Sci(double v) => double.IsNaN(v) ? "—" : v == 0 ? "0" : v.ToString("0.0e+0", CultureInfo.InvariantCulture);
}

/// <summary>#2258 — the badges and the slow-render / node-budget states for the live User System view.</summary>
public sealed class UserSystemBadgesViewModel : ViewModelBase, IDisposable
{
    /// <summary>A frame running this long shows the slow-render state.</summary>
    public static readonly TimeSpan SlowAfter = TimeSpan.FromSeconds(1.5);

    private readonly Func<FractalParameters?> _params;
    private readonly Func<FractalType> _type;
    private readonly CompositeDisposable _subs = new();
    private UserSystemFrameReport? _report;
    private string? _classText;
    private RealSystemModelClass? _class;
    private bool _visible, _slow;
    private string _slowText = "";

    public UserSystemBadgesViewModel(Func<FractalParameters?> parameters, Func<FractalType> type, bool live = true)
    {
        _params = parameters;
        _type = type;
        CancelCommand = ReactiveCommand.Create(() => CancelRender?.Invoke());
        QuickLookCommand = ReactiveCommand.Create(() => { UserSystemQuickLook.Request(); CancelRender?.Invoke(); Rerender?.Invoke(); });
        RenderFullCommand = ReactiveCommand.Create(() => Rerender?.Invoke());
        if (!live) return;
        _report = UserSystemFrameReport.Last;
        _subs.Add(Observable.FromEvent<UserSystemFrameReport>(h => UserSystemFrameReport.Published += h, h => UserSystemFrameReport.Published -= h)
            .Sample(TimeSpan.FromMilliseconds(200))
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(Update));
        _subs.Add(Observable.Interval(TimeSpan.FromMilliseconds(250))
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => Tick()));
    }

    /// <summary>Set by the host: cancel the frame in flight; render the view again.</summary>
    public Action? CancelRender { get; set; }
    public Action? Rerender { get; set; }

    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<Unit, Unit> QuickLookCommand { get; }
    public ReactiveCommand<Unit, Unit> RenderFullCommand { get; }

    /// <summary>A User System type is live.</summary>
    public bool IsVisible => _visible;

    /// <summary>Take a frame report (the live subscription calls this; public for tests).</summary>
    public void Update(UserSystemFrameReport? r)
    {
        _report = r;
        Raise();
    }

    /// <summary>Re-read the live type, text and progress (polled).</summary>
    public void Tick()
    {
        bool vis = _type() is FractalType.UserSystemBasins or FractalType.UserSystemVolume;
        bool slow = vis && UserSystemRenderProgress.Running && UserSystemRenderProgress.Elapsed >= SlowAfter;
        string text = slow ? SlowLine(UserSystemRenderProgress.Fraction, UserSystemRenderProgress.Elapsed, UserSystemRenderProgress.IsOnGpu) : "";
        string? sys = vis ? _params()?.UserSysText : null;
        bool changed = vis != _visible || slow != _slow || text != _slowText || !string.Equals(sys, _classText, StringComparison.Ordinal);
        _visible = vis; _slow = slow; _slowText = text;
        if (changed) Raise();
    }

    public static string SlowLine(double fraction, TimeSpan elapsed, bool onGpu)
        => onGpu ? $"Rendering on the GPU… {elapsed.TotalSeconds:0} s"
                 : $"Rendering… {fraction * 100:0}% · {elapsed.TotalSeconds:0} s";

    // ── Route ──
    public UserSysRouteBadge Route => UserSysRouteBadge.Of(_report?.Route ?? GpuRoute.NotRequested, _report?.Cancelled == true);
    public string RouteLabel => Route.Label;
    public string RouteReasonText => Route.ReasonText;
    public string RouteDetail => Route.Detail;
    public bool RouteOnCpu => Route.OnCpu;

    // ── Model ──
    public RealSystemModelClass? ModelClass
    {
        get
        {
            string? text = _params()?.UserSysText;
            if (!string.Equals(text, _classText, StringComparison.Ordinal))
            {
                _classText = text;
                _class = RealSystem.TryParse(text, out var sys, out _) && sys != null ? RealSystemModelClass.Of(sys) : null;
            }
            return _class;
        }
    }
    public string ModelLabel => ModelClass?.Label ?? "—";
    public string ModelReason => ModelClass?.Reason ?? "The system text does not parse.";
    /// <summary>"Illustrative" (an example's author marked it a toy model), "Physics simulation" (another
    /// built-in example, or a saved copy of one), or empty for the user's own text.</summary>
    public string ProvenanceLabel
    {
        get
        {
            var e = UserSystemStore.Instance.FindBySource(_params()?.UserSysText);
            if (e == null) return "";
            if (e.Illustrative) return "Illustrative";
            return UserSystemStore.GetBuiltIn(e.Name) != null || e.CopiedFrom != null ? "Physics simulation" : "";
        }
    }
    public bool HasProvenance => ProvenanceLabel.Length > 0;

    // ── Drift ──
    public UserSysDriftReadout Drift => UserSysDriftReadout.Of(_report, ModelClass?.Kind ?? RealSystemModelKind.Unclassified,
                                                                _report?.Tolerance ?? _params()?.UserSysTolerance ?? 1e-8);
    public string DriftLabel => Drift.Label;
    public string DriftDetail => Drift.Detail;
    public bool HasDrift => Drift.Label.Length > 0;
    public bool DriftIsWarning => Drift.State == UserSysDriftState.Warning;
    public bool DriftIsNotACheck => Drift.State == UserSysDriftState.NotACheck;

    // ── States ──
    public bool IsSlow => _slow;
    public string SlowText => _slowText;
    public bool IsQuickLook => _report?.QuickLook == true;
    /// <summary>The node-budget refusal with its breakdown (empty otherwise).</summary>
    public string BudgetText => Route.Reason == UserSysRouteReason.NodeBudget || (_report?.Error?.Contains("distinct operations", StringComparison.Ordinal) ?? false)
        ? _report?.Error ?? "" : "";
    public bool HasBudget => BudgetText.Length > 0;

    private void Raise()
    {
        foreach (var n in s_props) this.RaisePropertyChanged(n);
    }

    private static readonly string[] s_props =
    {
        nameof(IsVisible), nameof(Route), nameof(RouteLabel), nameof(RouteReasonText), nameof(RouteDetail), nameof(RouteOnCpu),
        nameof(ModelClass), nameof(ModelLabel), nameof(ModelReason), nameof(ProvenanceLabel), nameof(HasProvenance),
        nameof(Drift), nameof(DriftLabel), nameof(DriftDetail), nameof(HasDrift), nameof(DriftIsWarning), nameof(DriftIsNotACheck),
        nameof(IsSlow), nameof(SlowText), nameof(IsQuickLook), nameof(BudgetText), nameof(HasBudget),
    };

    public void Dispose() => _subs.Dispose();
}
