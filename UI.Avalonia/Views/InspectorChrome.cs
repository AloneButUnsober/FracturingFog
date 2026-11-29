// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// #2060 / #2061 — the form-specific pieces the Lighting &amp; FX and Relief 3D
/// inspectors host in their top bar, banner and footer (design boards 6, 7).
/// Built in code with reflection bindings, like the inspector rows, so they
/// bind to the inspector's DataContext (FractalParamsViewModel).
/// </summary>
internal static class InspectorChrome
{
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));
    private static readonly IBrush Normal = new SolidColorBrush(Color.Parse("#EEEEEE"));

    /// <summary>
    /// Binds once the control is in the visual tree with a DataContext, and
    /// re-binds whenever either changes. These controls are built before the
    /// dialog is shown; a reflection binding made while they were detached
    /// stayed unresolved (Command null) even after the inherited DataContext
    /// arrived, while one made after attach resolves.
    /// </summary>
    public static void Late(Control c, AvaloniaProperty p, Func<Binding> make)
    {
        void Apply() { if (c.DataContext != null && c.IsAttachedToVisualTree()) c.Bind(p, make()); }
        c.AttachedToVisualTree += (_, _) => Apply();
        c.DataContextChanged += (_, _) => Apply();
    }

    public static Button Btn(string text, Action? click = null, string? tip = null, params string[] extraClasses)
    {
        var b = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center };
        b.Classes.Add("ffbtn");
        foreach (var c in extraClasses) b.Classes.Add(c);
        if (click != null) b.Click += (_, _) => click();
        if (tip != null) ToolTip.SetTip(b, tip);
        return b;
    }

    private static MenuItem Item(string header, Action click)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => click();
        return mi;
    }

    /// <summary>The #305 two-click reset (label / armed yellow / command from the VM).</summary>
    public static Button ArmedReset(string labelProp, string armedProp, string commandProp, string tip)
    {
        var b = Btn("Defaults", tip: tip);
        Late(b, ContentControl.ContentProperty, () => new Binding(labelProp));
        Late(b, Button.CommandProperty, () => new Binding(commandProp));
        Late(b, global::Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty, () => new Binding(armedProp)
        {
            Converter = new FuncValueConverter<object?, IBrush>(v => v is true ? Yellow : Normal),
        });
        Late(b, global::Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty, () => new Binding(armedProp)
        {
            Converter = new FuncValueConverter<object?, IBrush>(v => v is true ? Yellow : new SolidColorBrush(Color.Parse("#3A3A3A"))),
        });
        return b;
    }

    // Wraps so a narrow (compact, #2066) panel puts the preset bar on two lines.
    public static WrapPanel Row(params Control[] children)
    {
        var p = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static Border Separator() => new() { Width = 1, Height = 26, Background = new SolidColorBrush(Color.Parse("#3A3A3A")), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Lighting &amp; FX top bar: FX preset · Recall · Save… · ⋯ │ A / B compare (Keep).</summary>
    public static Control LightingHeader(Action recall, Action save, Action delete, Action import, Action export,
        Action abToggle, Action abKeep)
    {
        var label = new TextBlock { Text = "FX preset", Foreground = new SolidColorBrush(Color.Parse("#9B9B9B")), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(label, "Your own saved Lighting & FX looks — the full lighting/FX block. Pick one and click Recall to apply it. Save snapshots the current settings under a name. Also listed in the Asset Manager.");
        var combo = new ComboBox { Width = 220, PlaceholderText = "[no presets yet]", VerticalAlignment = VerticalAlignment.Center };
        Late(combo, ItemsControl.ItemsSourceProperty, () => new Binding("UserFxPresets"));
        Late(combo, global::Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty, () => new Binding("SelectedUserFxPreset") { Mode = BindingMode.TwoWay });
        var more = Btn("⋯", tip: "Delete, import or export presets");
        more.Flyout = new MenuFlyout
        {
            Items =
            {
                Item("Delete selected preset", delete),
                Item("Import presets…", import),
                Item("Export selected preset…", export),
            },
        };
        var ab = Btn("A / B compare", abToggle,
            "A / B compare: the first click remembers the current look as A while you keep editing B; each click after that swaps between them. Keep ends it on the look that is showing.", "primary");
        Late(ab, ContentControl.ContentProperty, () => new Binding("AbCompareLabel"));
        var keep = Btn("Keep", abKeep, "End the comparison and keep the look that is showing.");
        Late(keep, Visual.IsVisibleProperty, () => new Binding("IsAbComparing"));
        return Row(label, combo,
            Btn("Recall", recall, "Apply the selected preset to the current view."),
            Btn("Save…", save, "Save the current Lighting & FX settings as a named preset."),
            more, Separator(), ab, keep);
    }

    /// <summary>Lighting &amp; FX Relief-context banner (#652). Yellow = colour-blind-safe advisory.</summary>
    public static Control ReliefBanner()
    {
        var b = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#33FFCC00")), BorderBrush = Yellow, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 8),
            Child = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, Foreground = Yellow, FontSize = 12,
                Text = "Relief 3D: lights, shadows, AO, fog and volumetrics all apply — and Tone Map, Exposure, Bloom, Lens, SSAO, Edge ink and Stereo apply too (over the relief HDR beauty + G-buffer; Stereo uses the depth-parallax warp). Still 3D-fractal only: Depth of field. Tone Map maps HDR to display; View ▸ View Transform is a look on top. For Relief depth-of-field, use the Relief 3D dialog's own aperture / focus.",
            },
        };
        Late(b, Visual.IsVisibleProperty, () => new Binding("IsReliefLightingContext"));
        return b;
    }
}
