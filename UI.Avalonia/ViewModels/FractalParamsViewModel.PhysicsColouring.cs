// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// The physics families' shared outcome colouring (#2262): Colour by (fate, time, steps, final angle),
// "hue = fate, brightness = channel", the palette density and the state variable read as an angle.
// Hénon-Heiles and the user systems keep their own channel settings and share the shading switch.
// #2234: the exponent the Lyapunov colouring shows, shared by all of them.
// #2263: the window, the sum and the p of the Lagrangian descriptor colourings, shared too.

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class FractalParamsViewModel
{
    private PhysicsColourBy _phColourBy;
    private bool _phShadeFates;
    private double _phChannelScale = 1.0;
    private int _phAngleState;
    private string[] _phAngleNames = Array.Empty<string>();

    private static readonly Array s_physicsColourBys = Enum.GetValues(typeof(PhysicsColourBy));
    public Array PhysicsColourBys => s_physicsColourBys;

    private void LoadPhysicsColouring()
    {
        _phColourBy = _p.PhysicsColourBy;
        _phShadeFates = _p.PhysicsShadeFates;
        _phChannelScale = _p.PhysicsChannelScale;
        _phAngleState = _p.PhysicsAngleState;
        SyncAngleNames();
        _phLyapunov = _p.PhysicsLyapunovIndex;
        (_phLagWindow, _phLagNorm, _phLagPower) = (_p.PhysicsLagrangianWindow, _p.PhysicsLagrangianNorm, _p.PhysicsLagrangianPower);
        foreach (var n in new[] { nameof(PhysicsLagrangianWindow), nameof(PhysicsLagrangianNormIndex), nameof(PhysicsLagrangianPower), nameof(PhysicsLyapunovIndex), nameof(PhysicsColourBy), nameof(PhysicsShadeFates), nameof(PhysicsChannelScale), nameof(PhysicsAngleState) })
            this.RaisePropertyChanged(n);
        RaisePhysicsColouring();
    }

    private void RaisePhysicsColouring()
    {
        this.RaisePropertyChanged(nameof(PhysicsSolidBlocks));
        this.RaisePropertyChanged(nameof(SolidBlocksWaiting));
        this.RaisePropertyChanged(nameof(SolidBlocksWaitingText));
        this.RaisePropertyChanged(nameof(PhColourRows));
        this.RaisePropertyChanged(nameof(PhUsesChannel));
        this.RaisePropertyChanged(nameof(PhPicksAngle));
        this.RaisePropertyChanged(nameof(PicksLyapunov));
        this.RaisePropertyChanged(nameof(UserSysPicksAngle));
        RaiseLagrangian();
    }

    /// <summary>#2263 — the rows of the Lagrangian descriptor, after its settings, the colouring or the system changed.</summary>
    private void RaiseLagrangian()
    {
        foreach (var n in new[] { nameof(PicksLagrangian), nameof(PhPicksLagrangian), nameof(PicksLagrangianPower), nameof(LagrangianNote), nameof(PhLagrangianNote) })
            this.RaisePropertyChanged(n);
    }

    /// <summary>The shared Colour by rows show: a family without its own channel setting, on a view of fates
    /// (the ring's section view draws orbits).</summary>
    public bool PhColourRows => PhysicsColouringCapabilities.UsesColourBy(FractalType) && !(IsBlackHoleRingOrbits && BhRingIsSection);

    public PhysicsColourBy PhysicsColourBy
    {
        get => _phColourBy;
        set { if (!Set(ref _phColourBy, value)) return; _p.PhysicsColourBy = value; RaisePhysicsColouring(); Fire(); }
    }

    public bool PhUsesChannel => PhColourRows && _phColourBy != PhysicsColourBy.Fate;

    public bool PhysicsShadeFates
    {
        get => _phShadeFates;
        set { if (!Set(ref _phShadeFates, value)) return; _p.PhysicsShadeFates = value; Fire(); }
    }

    /// <summary>#2049 — solid blocks (Hénon-Heiles and the black hole shadows have their own switch).</summary>
    public bool PhysicsSolidBlocks
    {
        get => _p.PhysicsSolidBlocks;
        set
        {
            if (value == _p.PhysicsSolidBlocks) return;
            _p.PhysicsSolidBlocks = value;
            this.RaisePropertyChanged();
            Fire();
        }
    }

    /// <summary>#2049 — solid blocks are on but the colours are not flat, so they do nothing yet.</summary>
    public bool SolidBlocksWaiting => (IsHenonHeilesBasins ? _p.HenonHeilesSolidBlocks
            : _p.PhysicsSolidBlocks && PhysicsColouringCapabilities.UsesSolidBlocks(FractalType))
        && !PhysicsColouringCapabilities.FlatOutcomes(FractalType, _p);

    public string SolidBlocksWaitingText => "Solid blocks are waiting for flat colours: " + (IsHenonHeilesBasins
        ? "colour by Exit and turn off Shade exits by escape time."
        : IsUserSystemBasins ? "colour by Fate and set Shade by time to 0."
        : "colour by Fate and set Shading, in the colour legend, to 0.");

    public double PhysicsChannelScale
    {
        get => _phChannelScale;
        set { if (!Set(ref _phChannelScale, Clamp(value, 0.01, 100.0))) return; _p.PhysicsChannelScale = _phChannelScale; Fire(); }
    }

    /// <summary>A user Hamiltonian's Final angle picks its variable; the other families have one angle.</summary>
    public bool PhPicksAngle => IsUserHamiltonianBasins && _phColourBy == PhysicsColourBy.FinalAngle;
    public bool UserSysPicksAngle => IsUserSystemBasins && _usColourBy == UserSystemColourBy.FinalAngle;

    /// <summary>The state variables the Final angle can read (the first eight).</summary>
    public IReadOnlyList<string> PhysicsAngleNames => _phAngleNames;

    /// <summary>Index into <see cref="PhysicsAngleNames"/>; a picker whose list was replaced reports -1, which is ignored.</summary>
    public int PhysicsAngleState
    {
        get => _phAngleState;
        set
        {
            if (value < 0) { this.RaisePropertyChanged(); return; }
            if (!Set(ref _phAngleState, Math.Clamp(value, 0, 7))) return;
            _p.PhysicsAngleState = _phAngleState;
            Fire();
        }
    }

    private int _phLyapunov = 1;

    /// <summary>#2234 — the colouring shows an exponent of the Lyapunov spectrum.</summary>
    public bool PicksLyapunov => PhysicsColouringCapabilities.ShowsLyapunov(FractalType, _p);

    /// <summary>#2234 — the picker's rows, in <see cref="PhysicsLyapunovIndex"/> order.</summary>
    public IReadOnlyList<string> PhysicsLyapunovChoices { get; } =
        new[] { "Sum of all (volume growth)", "1st (the largest)", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th" };

    /// <summary>#2234 — 0 for the sum, else the exponent; a picker whose list was replaced reports -1, which is ignored.</summary>
    public int PhysicsLyapunovIndex
    {
        get => _phLyapunov;
        set
        {
            if (value < 0) { this.RaisePropertyChanged(); return; }
            if (!Set(ref _phLyapunov, Math.Clamp(value, 0, 8))) return;
            _p.PhysicsLyapunovIndex = _phLyapunov;
            Fire();
        }
    }

    private double _phLagWindow = 10.0, _phLagPower = 0.5;
    private LagrangianNorm _phLagNorm;

    /// <summary>#2263 — the colouring shows a Lagrangian descriptor this type can measure.</summary>
    public bool PicksLagrangian => PhysicsColouringCapabilities.UsesLagrangian(FractalType) && PhysicsColouringCapabilities.AsksForLagrangian(FractalType, _p);
    /// <summary>The same outside the user systems, whose Colouring section has the rows itself.</summary>
    public bool PhPicksLagrangian => PicksLagrangian && !IsUserSystemFamily;
    public bool PicksLagrangianPower => PicksLagrangian && _phLagNorm == LagrangianNorm.PNorm;

    /// <summary>#2263 — how far along the orbit, each way.</summary>
    public double PhysicsLagrangianWindow
    {
        get => _phLagWindow;
        set { if (!Set(ref _phLagWindow, Clamp(value, 0.01, 100000.0))) return; _p.PhysicsLagrangianWindow = _phLagWindow; Fire(); }
    }

    /// <summary>#2263 — the picker's rows, in <see cref="LagrangianNorm"/> order.</summary>
    public IReadOnlyList<string> PhysicsLagrangianNorms { get; } = new[] { "Arc length", "p-norm (sharper creases)" };

    /// <summary>#2263 — a picker whose list was replaced reports -1, which is ignored.</summary>
    public int PhysicsLagrangianNormIndex
    {
        get => (int)_phLagNorm;
        set
        {
            if (value < 0) { this.RaisePropertyChanged(); return; }
            if (!Set(ref _phLagNorm, (LagrangianNorm)Math.Clamp(value, 0, 1))) return;
            _p.PhysicsLagrangianNorm = _phLagNorm;
            RaiseLagrangian();
            Fire();
        }
    }

    public double PhysicsLagrangianPower
    {
        get => _phLagPower;
        set { if (!Set(ref _phLagPower, Clamp(value, 0.05, 1.0))) return; _p.PhysicsLagrangianPower = _phLagPower; Fire(); }
    }

    /// <summary>#2263 — why the chosen descriptor shows something else ("" when it does not).</summary>
    public string LagrangianNote
    {
        get
        {
            if (!PhysicsColouringCapabilities.AsksForLagrangian(FractalType, _p)) return "";
            if (!PhysicsColouringCapabilities.UsesLagrangian(FractalType))
                return "This type has no Lagrangian descriptor: its orbits run on a clock of their own, or in coordinates that break down near the hole or the singularity. The launches keep their fate colours.";
            if (!IsUserSystemBasins || !_usIsMap) return "";
            return _usColourBy switch
            {
                UserSystemColourBy.LagrangianBackward => "A map runs one way only, so it has no backward sum. The launches keep their fate colours.",
                UserSystemColourBy.LagrangianSum => "A map runs one way only, so the sum is the forward part.",
                _ => "",
            };
        }
    }

    /// <summary>The note outside the user systems.</summary>
    public string PhLagrangianNote => IsUserSystemFamily ? "" : LagrangianNote;

    private void SyncAngleNames()
    {
        string[] names = IsUserSystemFamily ? _usStateNames.Take(8).ToArray()
            : IsUserHamiltonianBasins
                ? new[] { "x", "y", "z", "w" }.Take(Math.Clamp(_uhN, 1, 4)).Concat(new[] { "px", "py", "pz", "pw" }.Take(Math.Clamp(_uhN, 1, 4))).ToArray()
                : Array.Empty<string>();
        if (names.SequenceEqual(_phAngleNames)) return;
        _phAngleNames = names;
        this.RaisePropertyChanged(nameof(PhysicsAngleNames));
        this.RaisePropertyChanged(nameof(PhysicsAngleState));
    }
}
