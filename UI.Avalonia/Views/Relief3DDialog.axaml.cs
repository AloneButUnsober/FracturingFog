// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// Standalone Relief 3D (2D heightfield) panel (#137). Extracted from the inline
/// block in the Params escape-time form so the compact Params dialog stays short. Bound
/// to the same <see cref="ViewModels.FractalParamsViewModel"/> as
/// <see cref="FractalParamsView"/> (the params view passes its DataContext
/// through when opening this dialog), so every Relief2D* knob routes through the
/// existing bindings. Reusable across any fractal type where
/// <c>IsRelief2DApplicable</c> is true.
/// </summary>
public sealed partial class Relief3DDialog : UserControl
{
    public Relief3DDialog()
    {
        AvaloniaXamlLoader.Load(this);
        // #2061 — settings come from the shared schema-driven inspector (board 7).
        var openFx = InspectorChrome.Btn("Open Lighting & FX", () => OnOpenLightingFxClick(this, new RoutedEventArgs()),
            "Lights, shadows, AO, fog, materials and the Intel OIDN denoiser for the oblique 3D view.", "primary");
        InspectorChrome.Late(openFx, IsEnabledProperty, () => new global::Avalonia.Data.Binding("Relief2DRaymarch"));
        var inspector = new FracturingFog.UI.Avalonia.Controls.InspectorView(
            FracturingFog.Inspector.InspectorSchemas.Relief3D,
            InspectorDefaults.Create,
            new System.Collections.Generic.Dictionary<string, System.Action>
            {
                ["OnOpenLightingFxClick"] = () => OnOpenLightingFxClick(this, new RoutedEventArgs()),
            },
            header: InspectorChrome.Row(openFx),
            settingsKey: "relief-3d",
            footerButtons: InspectorChrome.Row(
                InspectorChrome.ArmedReset("Relief3DResetLabel", "Relief3DResetArmed", "ResetRelief3DCommand",
                    "Reset the Relief 3D settings to sane defaults (keeps the Enable / Oblique-raymarch toggles). Click once to arm, again to confirm (destructive of your in-session tuning)."),
                InspectorChrome.Btn("Close", () => OnCloseClick(this, new RoutedEventArgs()))));
        // #2093: F1 / Shift+F1 / right-click help for every section and row.
        inspector.SetHelp(FracturingFog.Inspector.InspectorSchemas.Relief3DHelpTopic,
                          FracturingFog.Inspector.InspectorSchemas.Relief3DSectionHelp);
        this.FindControl<ContentControl>("InspectorHost")!.Content = inspector;
        DataContextChanged += (_, _) => inspector.DataContext = DataContext;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
        => (TopLevel.GetTopLevel(this) as Window)?.Close();

    /// <summary>#140 — open (or re-focus) the Lighting &amp; FX dialog from the
    /// Relief 3D panel. Shares this dialog's <c>FractalParamsViewModel</c> so
    /// edits propagate through the same path as the params panel's launcher.</summary>
    private void OnOpenLightingFxClick(object? sender, RoutedEventArgs e)
    {
        // Open (or re-focus) the single app-wide Lighting & FX window, owned by
        // the main window (not this panel) via WindowService, so closing Relief
        // 3D leaves it open. Shares this dialog's VM so edits re-render through
        // the same ParamChanged path.
        if (DataContext != null)
            WindowService.ShowLightingFx(DataContext, "Volumetric Lighting & FX");
    }
}
