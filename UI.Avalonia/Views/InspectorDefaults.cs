// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// #2060 / #2061 — the inspector's "default" values: a throw-away
/// <see cref="FractalParamsViewModel"/> over a fresh <see cref="FractalParameters"/>
/// (the same defaults the Reset buttons restore). Only read, never written.
/// </summary>
internal static class InspectorDefaults
{
    public static object? Create()
        => new FractalParamsViewModel(FractalType.Mandelbrot, new FractalParameters());
}
