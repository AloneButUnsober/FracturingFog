// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views.ParamForms;

/// <summary>#2075 - the marching-cubes mesh export button; shared by the 3D raymarched form and the Rendering tab.</summary>
public sealed partial class MeshExportPanel : UserControl
{
    public MeshExportPanel() => AvaloniaXamlLoader.Load(this);
}
