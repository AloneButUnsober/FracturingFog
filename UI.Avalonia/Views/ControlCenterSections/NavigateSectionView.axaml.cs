// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Control Center section (#2062-#2065); state on ControlCenterViewModel.</summary>
public sealed partial class NavigateSectionView : UserControl
{
    public NavigateSectionView() => AvaloniaXamlLoader.Load(this);
}
