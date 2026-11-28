// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Services;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// #2056 — attaches the shared picker flyout to a button: opening resets the
/// filters and focuses search; a pick or Esc closes it. The same
/// <see cref="PickerViewModel"/> may back several buttons (docked and floating
/// toolbar); each button gets its own flyout instance.
/// </summary>
internal static class PickerFlyoutHost
{
    public static void Attach(Button button, Func<PickerViewModel?> vm)
    {
        var view = new PickerFlyoutView();
        // Popups sit outside the per-window UI-scale transform (#809), so the
        // picker carries its own, kept in step with UiScaleService.
        var scale = new ScaleTransform(UiScaleService.Scale, UiScaleService.Scale);
        var scaled = new LayoutTransformControl { LayoutTransform = scale, Child = view };
        void OnScale(double s) { scale.ScaleX = s; scale.ScaleY = s; }
        UiScaleService.ScaleChanged += OnScale;
        button.DetachedFromVisualTree += (_, _) => UiScaleService.ScaleChanged -= OnScale;
        button.AttachedToVisualTree += (_, _) =>
        {
            UiScaleService.ScaleChanged -= OnScale;
            UiScaleService.ScaleChanged += OnScale;
            OnScale(UiScaleService.Scale);
        };
        var flyout = new Flyout
        {
            Content = scaled,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            ShowMode = FlyoutShowMode.Standard,
        };
        flyout.FlyoutPresenterClasses.Add("ffPicker");
        PickerViewModel? hooked = null;
        void Close() => flyout.Hide();
        view.CloseRequested += Close;

        flyout.Opening += (_, _) =>
        {
            var model = vm();
            if (!ReferenceEquals(hooked, model))
            {
                if (hooked != null) hooked.CloseRequested -= Close;
                hooked = model;
                if (hooked != null) hooked.CloseRequested += Close;
            }
            view.DataContext = model;
            model?.ResetFilters();
        };
        flyout.Opened += (_, _) => view.FocusSearch();
        button.Flyout = flyout;
    }
}
