// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FractalParamsViewModel.AmazingOctahedron.cs
//
// #2229 - the Amazing Octahedron rows of the 3D raymarched Params form. The values live in
// FractalParameters only (no copies here), so an outside change - a preset, an animation, the
// mouse camera - shows on the next refresh.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class FractalParamsViewModel
{
    public bool IsAmazingOctahedron => FractalType == FractalType.AmazingOctahedron;

    private void Store<T>(T value, T old, Action<T> store, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(value, old)) return;
        store(value);
        this.RaisePropertyChanged(name);
        Fire();
    }

    public double AmazingOctaScale { get => _p.AmazingOctaScale; set => Store(Clamp(value, -5, 5), _p.AmazingOctaScale, v => _p.AmazingOctaScale = v); }
    public double AmazingOctaFold { get => _p.AmazingOctaFold; set => Store(Clamp(value, 0, 5), _p.AmazingOctaFold, v => _p.AmazingOctaFold = v); }
    public double AmazingOctaInversionRadius { get => _p.AmazingOctaInversionRadius; set => Store(Clamp(value, 0.01, 10), _p.AmazingOctaInversionRadius, v => _p.AmazingOctaInversionRadius = v); }
    public double AmazingOctaInnerRadius { get => _p.AmazingOctaInnerRadius; set => Store(Clamp(value, 0, 10), _p.AmazingOctaInnerRadius, v => _p.AmazingOctaInnerRadius = v); }
    public double AmazingOctaShellRadius { get => _p.AmazingOctaShellRadius; set => Store(Clamp(value, 0, 10), _p.AmazingOctaShellRadius, v => _p.AmazingOctaShellRadius = v); }
    public int AmazingOctaIterations { get => _p.AmazingOctaIterations; set => Store((int)Clamp(value, 1, 200), _p.AmazingOctaIterations, v => _p.AmazingOctaIterations = v); }
    public double AmazingOctaBailout { get => _p.AmazingOctaBailout; set => Store(Clamp(value, 1, 1e9), _p.AmazingOctaBailout, v => _p.AmazingOctaBailout = v); }
    public double AmazingOctaDeMultiplier { get => _p.AmazingOctaDeMultiplier; set => Store(Clamp(value, 0.01, 1), _p.AmazingOctaDeMultiplier, v => _p.AmazingOctaDeMultiplier = v); }
    public int AmazingOctaMaxSteps { get => _p.AmazingOctaMaxSteps; set => Store((int)Clamp(value, 16, 4096), _p.AmazingOctaMaxSteps, v => _p.AmazingOctaMaxSteps = v); }
    public double AmazingOctaEpsilon { get => _p.AmazingOctaEpsilon; set => Store(Clamp(value, 1e-5, 0.05), _p.AmazingOctaEpsilon, v => _p.AmazingOctaEpsilon = v); }

    public AmazingOctaStepRule AmazingOctaStepRule { get => _p.AmazingOctaStepRule; set => Store(value, _p.AmazingOctaStepRule, v => _p.AmazingOctaStepRule = v); }
    public Array AmazingOctaStepRules => s_amazingOctaStepRules;   // cached: a new array per read resets the ComboBox selection
    private static readonly Array s_amazingOctaStepRules = Enum.GetValues(typeof(AmazingOctaStepRule));

    public bool AmazingOctaJulia { get => _p.AmazingOctaJulia; set => Store(value, _p.AmazingOctaJulia, v => _p.AmazingOctaJulia = v); }
    public double AmazingOctaJuliaX { get => _p.AmazingOctaJuliaX; set => Store(Clamp(value, -5, 5), _p.AmazingOctaJuliaX, v => _p.AmazingOctaJuliaX = v); }
    public double AmazingOctaJuliaY { get => _p.AmazingOctaJuliaY; set => Store(Clamp(value, -5, 5), _p.AmazingOctaJuliaY, v => _p.AmazingOctaJuliaY = v); }
    public double AmazingOctaJuliaZ { get => _p.AmazingOctaJuliaZ; set => Store(Clamp(value, -5, 5), _p.AmazingOctaJuliaZ, v => _p.AmazingOctaJuliaZ = v); }

    public AmazingOctaColorSource AmazingOctaColorSource
    {
        get => _p.AmazingOctaColorSource;
        set
        {
            Store(value, _p.AmazingOctaColorSource, v => _p.AmazingOctaColorSource = v);
            this.RaisePropertyChanged(nameof(AmazingOctaUsesTrap));
        }
    }
    public Array AmazingOctaColorSources => s_amazingOctaColorSources;
    private static readonly Array s_amazingOctaColorSources = Enum.GetValues(typeof(AmazingOctaColorSource));
    /// <summary>The colour iterations feed the trap; the step + depth colours do not use them.</summary>
    public bool AmazingOctaUsesTrap => _p.AmazingOctaColorSource != AmazingOctaColorSource.StepDepth;
    public int AmazingOctaColorIterations { get => _p.AmazingOctaColorIterations; set => Store((int)Clamp(value, 1, 200), _p.AmazingOctaColorIterations, v => _p.AmazingOctaColorIterations = v); }

    public double AmazingOctaCameraTheta { get => _p.AmazingOctaCameraTheta; set => Store(Clamp(value, -10, 10), _p.AmazingOctaCameraTheta, v => _p.AmazingOctaCameraTheta = v); }
    public double AmazingOctaCameraPhi { get => _p.AmazingOctaCameraPhi; set => Store(Clamp(value, 0.01, 3.13), _p.AmazingOctaCameraPhi, v => _p.AmazingOctaCameraPhi = v); }
    public double AmazingOctaCameraDistance { get => _p.AmazingOctaCameraDistance; set => Store(Clamp(value, 0.1, 500), _p.AmazingOctaCameraDistance, v => _p.AmazingOctaCameraDistance = v); }
}
