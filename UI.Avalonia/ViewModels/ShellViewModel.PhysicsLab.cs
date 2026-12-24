// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ShellViewModel.PhysicsLab.cs (#2256, Physics Lab P5b)
//
// The Physics Lab window's shell side: the lazily built PhysicsLabViewModel over the live
// parameters, its visibility (MainWindow.SyncPhysicsLab shows / hides the window), the entry points
// (Params form, Control Center Home, Library Open, Quick Switch, the Start view) and the Inspect
// hand-off: after J sends a User System path to Math Plane, Math Studio shows "← Back to Physics
// Lab" (and Alt+← there or on the render) restores the system's view and opens the Lab again.

using System;
using System.Reactive;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class ShellViewModel
{
    private PhysicsLabViewModel? _physicsLab;
    private bool _isPhysicsLabVisible;
    private ReactiveCommand<Unit, Unit>? _showPhysicsLabCmd;
    private (FractalType Type, double Cx, double Cy, double Zoom)? _labReturn;

    /// <summary>#2257 — set by the host: a Params view model over the live view (and its detach), for the
    /// Lab's inspector sections.</summary>
    public Func<(FractalParamsViewModel Vm, Action Detach)?>? UserSystemParamsFactory { get; set; }

    private UserSystemBadgesViewModel? _physicsBadges;

    /// <summary>#2258 — the Route / Model / Drift badges of the live User System view (status bar and
    /// the Lab's header); the host sets its CancelRender / Rerender.</summary>
    public UserSystemBadgesViewModel PhysicsBadges => _physicsBadges ??= new UserSystemBadgesViewModel(
        () => Main.ViewState.FractalParameters, () => Main.SelectedFractalType)
    {
        Rerender = () => Main.RenderHost.Trigger(),
    };

    private FrameBadgesViewModel? _statusBadges;

    /// <summary>#2272 — the status bar's badges, for every fractal type.</summary>
    public FrameBadgesViewModel StatusBadges => _statusBadges ??= new FrameBadgesViewModel(Main.RenderHost, PhysicsBadges);

    /// <summary>The Lab's view model (built on first use).</summary>
    public PhysicsLabViewModel PhysicsLab => _physicsLab ??= CreatePhysicsLab();

    /// <summary>The Physics Lab window; MainWindow.SyncPhysicsLab shows / hides it.</summary>
    public bool IsPhysicsLabVisible
    {
        get => _isPhysicsLabVisible;
        set
        {
            this.RaiseAndSetIfChanged(ref _isPhysicsLabVisible, value);
            if (!value) _physicsLab?.DropSections();   // #2257 — no frame subscription while hidden
        }
    }

    /// <summary>The live type is a User System type (Control Center Home shows "Edit system…").</summary>
    public bool IsUserSystemType => Main.SelectedFractalType is FractalType.UserSystemBasins or FractalType.UserSystemVolume;

    /// <summary>Open (or bring forward) the Physics Lab on the live system.</summary>
    public ReactiveCommand<Unit, Unit> ShowPhysicsLabCommand => _showPhysicsLabCmd ??= ReactiveCommand.Create(OpenPhysicsLab);

    public void OpenPhysicsLab()
    {
        PhysicsLab.SyncFromParams();
        IsPhysicsLabVisible = true;
    }

    /// <summary>Open a system (example or saved) and the Lab on it (Library Open, Quick Switch).</summary>
    public bool OpenUserSystemInLab(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        PhysicsLab.RequestOpen(name);
        IsPhysicsLabVisible = true;
        return true;
    }

    private PhysicsLabViewModel CreatePhysicsLab()
    {
        var lab = new PhysicsLabViewModel(() => Main.ViewState.FractalParameters, () => Main.SelectedFractalType)
        {
            ViewProvider = () => (Main.ViewState.CenterX, Main.ViewState.CenterY, Main.ViewState.Zoom),
            SectionsFactory = () => UserSystemParamsFactory?.Invoke(),   // #2257
            Badges = PhysicsBadges,                                        // #2258
        };
        lab.Applied += () =>
        {
            Main.RenderHost.Trigger();
            RegionApplied?.Invoke(this, EventArgs.Empty);   // the Params form re-reads the text and slots
        };
        lab.OpenSystemRequested += name =>
        {
            OpenUserSystem(name);
            lab.SyncFromParams();   // built-in examples land through the region jump's RegionApplied too
        };
        lab.UseUserSystemRequested += () => SwitchToUserSystem(keepView: false);
        lab.ConvertRequested += () =>
        {
            string? text = Main.SelectedFractalType switch
            {
                FractalType.UserPotentialBasins => UserSystemConvert.FromUserPotential(Main.ViewState.FractalParameters, Main.ViewState.FractalParameters, out _),
                FractalType.UserHamiltonianBasins => UserSystemConvert.FromUserHamiltonian(Main.ViewState.FractalParameters, Main.ViewState.FractalParameters, out _),
                _ => null,
            };
            if (text == null) return;
            var p = Main.ViewState.FractalParameters;
            p.UserSysText = text;
            p.ResetUserSysSlots();
            SwitchToUserSystem(keepView: true);   // all three families map pixels the same way
            lab.ReloadFromParams();
        };
        RegionApplied += (_, _) => lab.SyncFromParams();
        Main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.SelectedFractalType)) return;
            lab.TypeChanged();
            this.RaisePropertyChanged(nameof(IsUserSystemType));
        };
        return lab;
    }

    /// <summary>Switch the live type to User System (the Start view's "Write your own" and
    /// "Convert"): keep the view, or snap to the family's default.</summary>
    private void SwitchToUserSystem(bool keepView)
    {
        var vs = Main.ViewState;
        double cx = vs.CenterX, cy = vs.CenterY, zoom = vs.Zoom;
        Main.SelectedFractalType = FractalType.UserSystemBasins;
        if (keepView) { vs.CenterX = cx; vs.CenterY = cy; vs.Zoom = zoom; }
        Main.RenderHost.Trigger();
        RegionApplied?.Invoke(this, EventArgs.Empty);
    }

    // ── Inspect hand-off (J → Math Studio → ← Back to Physics Lab) ─────────────

    /// <summary>Called after J sent a path: remember the system's view so Back can return to it.</summary>
    private void NoteLabReturn(FractalType type, double cx, double cy, double zoom)
    {
        if (type is not (FractalType.UserSystemBasins or FractalType.UserSystemVolume)) { ClearLabReturn(); return; }
        _labReturn = (type, cx, cy, zoom);
        MathPlane.ReturnLabel = "← Back to Physics Lab";
    }

    private void ClearLabReturn()
    {
        _labReturn = null;
        MathPlane.ReturnLabel = null;
    }

    /// <summary>"← Back to Physics Lab" / Alt+←: the system's type and view again, and the Lab.
    /// False (key unused) when no path was sent from a system.</summary>
    public bool ReturnToPhysicsLab()
    {
        if (_labReturn is not { } r) return false;
        ClearLabReturn();
        var vs = Main.ViewState;
        Main.SelectedFractalType = r.Type;
        vs.CenterX = r.Cx; vs.CenterY = r.Cy; vs.Zoom = r.Zoom;
        Main.RenderHost.Trigger();
        RegionApplied?.Invoke(this, EventArgs.Empty);
        OpenPhysicsLab();
        return true;
    }
}
