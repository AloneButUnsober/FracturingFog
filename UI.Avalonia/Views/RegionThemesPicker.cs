// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia.Controls;

using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2496 — "+ Add…" of the Region Editor: the theme gallery, where a click adds a theme to the region.</summary>
internal static class RegionThemesPicker
{
    public static RegionEditorView Attach(RegionEditorView view, IColorThemeService themes, Func<FractalType> type)
    {
        ThemeGalleryViewModel? gallery = null;
        view.AddThemesRequested += button =>
        {
            // Nothing is previewed or set on the render: it is the region's list that changes.
            gallery ??= new ThemeGalleryViewModel(themes.EnumerateThemeInfos, type, () => null, _ => { },
                name => (view.DataContext as RegionEditorViewModel)?.Choose(name, true), PickerStateStore.Shared) { WarpSource = themes.SampleWarp };
            PickerPanels.Current?.Away(PickerKind.RegionThemes, () => gallery).Toggle(button);
        };
        return view;
    }
}
