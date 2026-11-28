// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

using FracturingFog;
using FracturingFog.UI.Avalonia.ViewModels;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>
/// #2065 "This fractal": a Params summary, then the current type's own editor.
/// The editor is chosen by <see cref="FractalType"/> and built on demand, so
/// the heavy Math Plane editors exist only while their type is active.
/// </summary>
public sealed partial class ThisFractalSectionView : UserControl
{
    private IDisposable? _sub;
    private FractalType? _shown;

    public ThisFractalSectionView()
    {
        AvaloniaXamlLoader.Load(this);
        DataContextChanged += (_, _) => Hook();
        DetachedFromVisualTree += (_, _) => { _sub?.Dispose(); _sub = null; };
        AttachedToVisualTree += (_, _) => Hook();
    }

    private void Hook()
    {
        _sub?.Dispose();
        _sub = null;
        if (DataContext is not ControlCenterViewModel vm) return;
        _sub = vm.Shell.Main.WhenAnyValue(m => m.SelectedFractalType).Subscribe(Show);
    }

    private void Show(FractalType type)
    {
        if (_shown == type) return;
        _shown = type;
        var host = this.FindControl<ContentControl>("TypeEditorHost");
        if (host == null) return;
        host.Content = type switch
        {
            FractalType.MathPlane => new MathPlaneSectionView(),
            FractalType.MathPlane3D => new MathPlane3DSectionView(),
            _ => null,
        };
    }
}
