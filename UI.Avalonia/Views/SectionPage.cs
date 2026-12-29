// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2480: a Control Center section in a panel beside the toolbox: the same view on the same view
/// model as the docked and the detached one.</summary>
internal sealed class SectionPage : UserControl, IPickerView
{
    public SectionPage(ControlCenterSection section)
    {
        Focusable = true;   // for Esc
        var view = ControlCenterDetachService.NewSectionView(section);
        view.Margin = new Thickness(12);
        view.Loaded += (_, _) => RedesignTheme.CapsSectionHeaders(view);
        Content = new ScrollViewer { Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        DataContextChanged += (_, _) => view.DataContext = (DataContext as SectionPanelModel)?.Center;
    }

    public void FocusSearch() => Focus();
    public bool ClearSearch() => false;
}

/// <summary>A section has nothing to browse: Esc and × only close it.</summary>
internal sealed class SectionPanelModel(ControlCenterViewModel center) : IPickerModel
{
    public ControlCenterViewModel Center { get; } = center;
    public event Action? CloseRequested { add { } remove { } }
    public bool Browsing { get; set; }
    public IBrowseUndo? Undo { get; set; }
    public void Opening() { }
    public void Keep() { }
    public void Revert() { }
    public void Closed() { }
    public void PointerLeft() { }
}
