// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Control Center "Performance" section: GPU, deep-zoom route, preview and 3D, diagnostics (#2504). See
/// ControlCenterDetachService for the detach rationale.</summary>
public sealed partial class PerformanceSectionView : UserControl
{
    public PerformanceSectionView()
    {
        AvaloniaXamlLoader.Load(this);
        // Closed at first, but never hiding a bypass that is on.
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ViewModels.ControlCenterViewModel { Menu.DiagnosticsOn: true })
                this.FindControl<Expander>("DiagnosticsBox")!.IsExpanded = true;
        };
    }
}
