// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views.ParamForms;

/// <summary>#2073 - interior alpha and background rows for the 2D families; shared by the Rendering tab and the template forms
/// that show it in their own tabs.</summary>
public sealed partial class InteriorAlphaPanel : UserControl
{
    public InteriorAlphaPanel() => AvaloniaXamlLoader.Load(this);
}
