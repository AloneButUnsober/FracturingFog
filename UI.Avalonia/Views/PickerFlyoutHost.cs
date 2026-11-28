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
/// #2056 / #2058 / #2059 — hosts the picker views in flyouts. Popups sit
/// outside the per-window UI-scale transform (#809), so each flyout carries
/// its own <see cref="LayoutTransformControl"/> kept in step with
/// <see cref="UiScaleService"/>; the <c>ffPicker</c> presenter class lifts
/// Fluent's MaxWidth / padding (ControlThemes.axaml).
/// </summary>
internal static class PickerFlyoutHost
{
    /// <summary>A flyout around <paramref name="content"/>, UI-scaled.
    /// <paramref name="lifetimeOwner"/> scopes the scale subscription.</summary>
    public static Flyout CreateScaled(Control content, Control lifetimeOwner, PlacementMode placement)
    {
        var scale = new ScaleTransform(UiScaleService.Scale, UiScaleService.Scale);
        var scaled = new LayoutTransformControl { LayoutTransform = scale, Child = content };
        void OnScale(double s) { scale.ScaleX = s; scale.ScaleY = s; }
        UiScaleService.ScaleChanged += OnScale;
        lifetimeOwner.DetachedFromVisualTree += (_, _) => UiScaleService.ScaleChanged -= OnScale;
        lifetimeOwner.AttachedToVisualTree += (_, _) =>
        {
            UiScaleService.ScaleChanged -= OnScale;
            UiScaleService.ScaleChanged += OnScale;
            OnScale(UiScaleService.Scale);
        };
        var flyout = new Flyout
        {
            Content = scaled,
            Placement = placement,
            ShowMode = FlyoutShowMode.Standard,
        };
        flyout.FlyoutPresenterClasses.Add("ffPicker");
        return flyout;
    }

    /// <summary>Shared list picker (Type picker) on a button: opening resets
    /// filters and focuses search; a pick or Esc closes it.</summary>
    public static void Attach(Button button, Func<PickerViewModel?> vm)
    {
        var (flyout, _) = CreatePicker(button, vm, PlacementMode.BottomEdgeAlignedLeft);
        button.Flyout = flyout;
    }

    /// <summary>Builds a list-picker flyout without attaching it (Quick Switch
    /// shows it centred over the window with <c>ShowAt</c>).</summary>
    public static (Flyout Flyout, PickerFlyoutView View) CreatePicker(Control owner, Func<PickerViewModel?> vm, PlacementMode placement)
    {
        var view = new PickerFlyoutView();
        var flyout = CreateScaled(view, owner, placement);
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
        return (flyout, view);
    }
}
