// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views.ParamForms;

/// <summary>#2075 - adaptive anti-aliasing for the 3D raymarchers; shared by the 3D raymarched form and the Rendering tab.</summary>
public sealed partial class Raymarch3DAaPanel : UserControl
{
    public Raymarch3DAaPanel() => AvaloniaXamlLoader.Load(this);
}
