// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views.ParamForms;

/// <summary>#2072 - Billiards template form.
/// Shares the Params window's FractalParamsViewModel DataContext.</summary>
public sealed partial class BilliardsForm : UserControl
{
    public BilliardsForm()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<ListBox>("DiskList") is { } list) list.KeyDown += OnDiskKey;
    }

    // #1528 - Enter applies a typed disk value (leaving the box does too).
    private static void OnDiskKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.Source is not TextBox { DataContext: BilliardDiskRow row } box) return;
        string text = box.Text ?? "";
        switch (Grid.GetColumn(box))
        {
            case 1: row.X = text; break;
            case 2: row.Y = text; break;
            case 3: row.R = text; break;
        }
        e.Handled = true;
    }
}
