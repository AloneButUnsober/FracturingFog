// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views.ParamForms;

/// <summary>#2072 - OrbitDensity template form.
/// Shares the Params window's FractalParamsViewModel DataContext.</summary>
public sealed partial class OrbitDensityForm : UserControl
{
    public OrbitDensityForm() => AvaloniaXamlLoader.Load(this);
}
