// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>The ASCII FX panel (#229, #2499), over the shell's AsciiFxPanelViewModel.</summary>
public sealed partial class AsciiFxPanelView : UserControl
{
    public AsciiFxPanelView()
    {
        AvaloniaXamlLoader.Load(this);
        Themes.RedesignTheme.Apply(this);
        var save = this.FindControl<Button>("SavePresetButton")!;
        save.Click += (_, _) =>
        {
            if (DataContext is AsciiFxPanelViewModel vm)
                EditorHeader.AskCopyName(save, vm.SuggestedPresetName, vm.SavePreset, "Name of the preset", "Save preset");
        };
        this.FindControl<Button>("DeleteNow")!.Click += (_, _) => this.FindControl<Button>("DeletePresetButton")!.Flyout!.Hide();
    }

    /// <summary>In a window of its own. The title says how many effects are on.</summary>
    public static PanelHostWindow CreateWindow(AsciiFxPanelViewModel vm)
    {
        var win = new PanelHostWindow(new AsciiFxPanelView(), new PanelHostOptions("ASCII FX", Width: 400, Height: 680, MinWidth: 360, MinHeight: 300,
            SizeToContentHeight: false, CanResize: true, Background: new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1C)))) { DataContext = vm };
        win.Bind(Window.TitleProperty, new Binding(nameof(vm.Title)));
        return win;
    }

    // The name is as good as the switch.
    private void OnNameTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is AsciiFxRow { HasSwitch: true, CanUse: true } row) row.IsOn = !row.IsOn;
    }
}
