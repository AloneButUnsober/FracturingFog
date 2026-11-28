// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views.ControlCenterSections;

/// <summary>Control Center section (#2062-#2065); state on ControlCenterViewModel.</summary>
public sealed partial class HomeSectionView : UserControl
{
    public HomeSectionView()
    {
        AvaloniaXamlLoader.Load(this);
        // #2112 — board 9 is drawn wide (six tiles in a row, Workspace beside
        // Now showing); narrower windows reflow to three / two columns and stack.
        SizeChanged += (_, e) => Reflow(e.NewSize.Width);
    }

    private void Reflow(double width)
    {
        int cols = width >= 980 ? 6 : width >= 600 ? 3 : 2;
        this.FindControl<UniformGrid>("Tiles")!.Columns = cols;
        if (this.FindControl<ItemsControl>("Places")!.ItemsPanelRoot is UniformGrid places) places.Columns = cols;

        bool stack = width < 820;
        var top = this.FindControl<Grid>("TopRow")!;
        var ws = this.FindControl<Border>("WorkspaceCard")!;
        top.ColumnDefinitions = new ColumnDefinitions(stack ? "*" : "*,Auto");
        top.RowDefinitions = new RowDefinitions(stack ? "Auto,Auto" : "Auto");
        Grid.SetColumn(ws, stack ? 0 : 1);
        Grid.SetRow(ws, stack ? 1 : 0);
        ws.Width = stack ? double.NaN : 340;
    }
}
