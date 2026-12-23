// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// The physics families' shared outcome colouring (#2262): Colour by (fate, time, steps, final angle),
// "hue = fate, brightness = channel", the palette density and the state variable read as an angle.
// Hénon-Heiles and the user systems keep their own channel settings and share the shading switch.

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
        foreach (var n in new[] { nameof(PhysicsColourBy), nameof(PhysicsShadeFates), nameof(PhysicsChannelScale), nameof(PhysicsAngleState) })
            this.RaisePropertyChanged(n);
        RaisePhysicsColouring();
    }

    private void RaisePhysicsColouring()
    {
        this.RaisePropertyChanged(nameof(PhColourRows));
        this.RaisePropertyChanged(nameof(PhUsesChannel));
        this.RaisePropertyChanged(nameof(PhPicksAngle));
        this.RaisePropertyChanged(nameof(UserSysPicksAngle));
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
