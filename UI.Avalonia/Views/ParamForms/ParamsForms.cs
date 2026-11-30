// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views.ParamForms;

/// <summary>#2072 — builds the form control for a <see cref="ParamsTemplate"/>
/// (the registry decides which template a fractal type uses).</summary>
public static class ParamsForms
{
    public static UserControl Create(ParamsTemplate t) => t switch
    {
        ParamsTemplate.ChaosMaps => new ChaosMapsForm(),
        ParamsTemplate.OrbitDensity => new OrbitDensityForm(),
        ParamsTemplate.Raymarch3D => new Raymarch3DForm(),
        ParamsTemplate.Generative => new GenerativeForm(),
        ParamsTemplate.Billiards => new BilliardsForm(),
        ParamsTemplate.PhysicsBasins => new PhysicsBasinsForm(),
        ParamsTemplate.GravityOptics => new GravityOpticsForm(),
        ParamsTemplate.PhysicsWaves => new PhysicsWavesForm(),
        ParamsTemplate.Special => new SpecialForm(),
        _ => new EscapeTime2DForm(),
    };
}
