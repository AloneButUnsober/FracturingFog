// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>Render-window toolbar content shared by the docked strip in
/// <see cref="MainWindow"/> and the floating <see cref="ToolbarWindow"/> (#514).
/// Binds against the inherited ShellViewModel DataContext. Per instance it wires
/// the Region/Theme combos' right-click sort/filter flyouts, the Type picker
/// flyout (#2056), the ‹ › / wheel steppers and the "…" overflow menu.</summary>
public sealed partial class ToolbarView : UserControl
{
    private ShellViewModel? _shell;
    private bool _attached;
    private ToolbarOverflowPanel? _mainRow;

    public ToolbarView()
    {
        AvaloniaXamlLoader.Load(this);
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        _shell = DataContext as ShellViewModel;
        if (_shell == null || _attached) return;

        // Attach once — the build callbacks read the live _shell so they stay
        // correct across DataContext swaps.
        ComboSortMenu.Attach(this.FindControl<ComboBox>("ToolbarRegionCombo"),
            BuildRegionComboMenu);
        ComboSortMenu.Attach(this.FindControl<ComboBox>("ToolbarThemeCombo"),
            () => _shell?.FloatingMenu.BuildThemeSortMenu() ?? Array.Empty<ComboMenuItem>());

        // #2056 Type picker: a flyout hosting the shared picker view; the
        // mouse wheel over the button steps through the filtered list.
        if (this.FindControl<Button>("TypePickerButton") is { } typeButton)
        {
            PickerFlyoutHost.Attach(typeButton, () => _shell?.Main.TypePicker);
            typeButton.AddHandler(PointerWheelChangedEvent, (_, ev) =>
            {
                _shell?.Main.TypePicker.Step(ev.Delta.Y > 0 ? -1 : +1);
                ev.Handled = true;
            }, RoutingStrategies.Bubble);
        }
        // Wheel over the (closed) theme combo steps the theme.
        if (this.FindControl<ComboBox>("ToolbarThemeCombo") is { } themeCombo)
        {
            themeCombo.AddHandler(PointerWheelChangedEvent, (_, ev) =>
            {
                if (themeCombo.IsDropDownOpen) return;
                _shell?.FloatingMenu.StepTheme(ev.Delta.Y > 0 ? -1 : +1);
                ev.Handled = true;
            }, RoutingStrategies.Tunnel);
        }

        _mainRow = this.FindControl<ToolbarOverflowPanel>("MainRow");
        if (this.FindControl<Button>("OverflowButton") is { } more)
            more.Click += (_, _) => ShowOverflowMenu(more);

        _attached = true;
    }

    private void OnTypeStepPrev(object? sender, RoutedEventArgs e) => _shell?.Main.TypePicker.Step(-1);
    private void OnTypeStepNext(object? sender, RoutedEventArgs e) => _shell?.Main.TypePicker.Step(+1);
    private void OnThemeStepPrev(object? sender, RoutedEventArgs e) => _shell?.FloatingMenu.StepTheme(-1);
    private void OnThemeStepNext(object? sender, RoutedEventArgs e) => _shell?.FloatingMenu.StepTheme(+1);

    // Region combo right-click menu: "Edit region…" + separator, then the
    // FloatingMenu's filter-by-fractal-type entries (RegionSortMode). Rebuilt on
    // every open so the filter's checked state stays live.
    private IReadOnlyList<ComboMenuItem> BuildRegionComboMenu()
    {
        var items = new List<ComboMenuItem>
        {
            ComboMenuItem.Item("Edit region…", false,
                () => _shell?.ShowRegionEditorCommand.Execute().Subscribe()),
        };
        if (_shell != null)
        {
            items.Add(ComboMenuItem.Separator);
            items.AddRange(_shell.FloatingMenu.BuildRegionSortMenu());
        }
        return items;
    }

    // "…" menu: one entry (or submenu) per cluster the overflow panel pushed
    // out of the row, built fresh on every open.
    private void ShowOverflowMenu(Control anchor)
    {
        if (_shell == null || _mainRow == null) return;
        var shell = _shell;
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var c in _mainRow.OverflowedChildren)
        {
            switch (c.Name)
            {
                case "ParamsCluster":
                    flyout.Items.Add(Item("Params…", () => shell.ShowFractalParamsCommand.Execute().Subscribe()));
                    break;
                case "QualityCluster":
                {
                    var sub = new MenuItem { Header = "Quality" };
                    foreach (var q in shell.Main.QualityPresets)
                    {
                        var preset = q;
                        sub.Items.Add(Check(q.Name, ReferenceEquals(shell.Main.SelectedQuality, q),
                            () => shell.Main.SelectedQuality = preset));
                    }
                    flyout.Items.Add(sub);
                    break;
                }
                case "RegionCluster":
                    flyout.Items.Add(Check("Regions: all types", shell.FloatingMenu.RegionsAllTypes,
                        () => shell.FloatingMenu.RegionsAllTypes = !shell.FloatingMenu.RegionsAllTypes));
                    break;
                case "RegionEditCluster":
                    flyout.Items.Add(Item("Edit region…", () => shell.ShowRegionEditorCommand.Execute().Subscribe()));
                    break;
                case "ThemeCluster":
                    flyout.Items.Add(Item("Previous theme", () => shell.FloatingMenu.StepTheme(-1)));
                    flyout.Items.Add(Item("Next theme", () => shell.FloatingMenu.StepTheme(+1)));
                    break;
                case "ThemeEditCluster":
                    flyout.Items.Add(Item("Edit theme…", () => shell.ShowColorThemeEditorCommand.Execute().Subscribe()));
                    break;
                case "RecordCluster":
                    flyout.Items.Add(Check("Record (F9)", shell.IsLiveRecording,
                        () => shell.IsLiveRecording = !shell.IsLiveRecording));
                    break;
                case "MotionCluster":
                    flyout.Items.Add(Check("Warp (palette cycling)", shell.Main.PaletteCycleEnabled,
                        () => shell.Main.PaletteCycleEnabled = !shell.Main.PaletteCycleEnabled));
                    flyout.Items.Add(Check("Pulse (audio view-breathe)", shell.Main.AudioViewBreathe,
                        () => shell.Main.AudioViewBreathe = !shell.Main.AudioViewBreathe));
                    break;
                case "HelpCluster":
                    flyout.Items.Add(Item("Help… (F1)", () => shell.ShowHelpCommand.Execute().Subscribe()));
                    break;
            }
        }
        if (flyout.Items.Count > 0) flyout.ShowAt(anchor);
    }

    private static MenuItem Item(string header, Action onClick)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => onClick();
        return mi;
    }

    private static MenuItem Check(string header, bool isChecked, Action onClick)
    {
        var mi = new MenuItem
        {
            Header = header,
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = isChecked,
        };
        mi.Click += (_, _) => onClick();
        return mi;
    }
}
