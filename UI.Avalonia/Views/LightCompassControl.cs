// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LightCompassControl.cs
//
// In-editor directional-light compass for the Color Theme Editor. Draws a
// top-down (XZ-plane) projection of the theme's Key / Fill / Rim light rig so
// the user sees where each light points while dragging the X/Y/Z fields —
// the same convention as the on-canvas debug HUD compass
// (ScreenSpacePost.DrawLightCompass): screen X = world X, screen Y = -world Z,
// line length = the light's horizontal magnitude (a light pointing straight
// down the Y axis collapses to the centre dot).
//
// It reads the live LightSourceRowVm values off the bound
// ColorThemeEditorViewModel and repaints on its LightsChanged event.
//
// #2068: with IsInteractive the K / F / R handles can be dragged to aim each
// light (CompassMath.Aim keeps the light's length and up / down side; the
// distance from the centre sets how far it leans from vertical). Dragging
// writes Lx / Ly / Lz through the row, which marks the theme edited and
// previews it like typing the numbers. LightPicked tells the editor which
// light was grabbed (it switches the Key / Fill / Rim tab).

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

public sealed class LightCompassControl : Control
{
    /// <summary>The editor VM whose Key/Fill/Rim rows are visualised.</summary>
    public static readonly StyledProperty<ColorThemeEditorViewModel?> SourceProperty =
        AvaloniaProperty.Register<LightCompassControl, ColorThemeEditorViewModel?>(nameof(Source));

    public ColorThemeEditorViewModel? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    private ColorThemeEditorViewModel? _hooked;

    /// <summary>#2068: allow dragging the K / F / R handles.</summary>
    public static readonly StyledProperty<bool> IsInteractiveProperty =
        AvaloniaProperty.Register<LightCompassControl, bool>(nameof(IsInteractive));

    public bool IsInteractive { get => GetValue(IsInteractiveProperty); set => SetValue(IsInteractiveProperty, value); }

    /// <summary>Raised with "K", "F" or "R" when a handle is grabbed.</summary>
    public event EventHandler<string>? LightPicked;

    private LightSourceRowVm? _drag;

    private (double Cx, double Cy, double R) Geometry()
    {
        double w = Bounds.Width, h = Bounds.Height;
        return (w * 0.5, h * 0.5, Math.Min(w, h) * 0.5 - 10);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var vm = Source;
        if (!IsInteractive || vm == null) return;
        var (cx, cy, r) = Geometry();
        if (r < 4) return;
        var p = e.GetPosition(this);
        LightSourceRowVm? best = null;
        string tag = "";
        double bestD = 14;   // px grab radius around a handle
        foreach (var (row, t, on) in new[] { (vm.KeyLight, "K", true), (vm.FillLight, "F", true), (vm.RimLight, "R", vm.UseRim) })
        {
            if (row == null || !on) continue;
            var (hx, hy) = CompassMath.HandlePoint(row.Lx, row.Ly, row.Lz, cx, cy, r);
            double d = Math.Sqrt((p.X - hx) * (p.X - hx) + (p.Y - hy) * (p.Y - hy));
            if (d < bestD) { bestD = d; best = row; tag = t; }
        }
        if (best == null) return;
        _drag = best;
        LightPicked?.Invoke(this, tag);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag == null) return;
        var (cx, cy, r) = Geometry();
        var p = e.GetPosition(this);
        var (lx, ly, lz) = CompassMath.Aim(_drag.Lx, _drag.Ly, _drag.Lz, (p.X - cx) / r, -(p.Y - cy) / r);
        _drag.Lx = (float)Math.Round(lx, 3);
        _drag.Ly = (float)Math.Round(ly, 3);
        _drag.Lz = (float)Math.Round(lz, 3);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag != null) e.Pointer.Capture(null);
        _drag = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            if (_hooked != null) _hooked.LightsChanged -= OnLightsChanged;
            _hooked = Source;
            if (_hooked != null) _hooked.LightsChanged += OnLightsChanged;
            InvalidateVisual();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_hooked != null) { _hooked.LightsChanged -= OnLightsChanged; _hooked = null; }
    }

    private void OnLightsChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess()) InvalidateVisual();
        else Dispatcher.UIThread.Post(InvalidateVisual);
    }

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);

        double w = Bounds.Width, h = Bounds.Height;
        if (w < 8 || h < 8) return;

        double cx = w * 0.5, cy = h * 0.5;
        double radius = Math.Min(w, h) * 0.5 - 10;
        if (radius < 4) return;

        // Backdrop + frame.
        var bg = new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0));
        ctx.DrawRectangle(bg, null, new RoundedRect(new Rect(0, 0, w, h), 6));

        var ringPen = new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0xC8, 0xC8, 0xC8)), 1);
        var tickPen = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0xC8, 0xC8, 0xC8)), 1);
        var center = new Point(cx, cy);
        ctx.DrawEllipse(null, ringPen, center, radius, radius);
        // Crosshair.
        ctx.DrawLine(tickPen, new Point(cx - radius, cy), new Point(cx + radius, cy));
        ctx.DrawLine(tickPen, new Point(cx, cy - radius), new Point(cx, cy + radius));

        // Axis hints: +Z up, +X right (matches the on-canvas HUD projection).
        var axisBrush = new SolidColorBrush(Color.FromArgb(0x90, 0xB4, 0xB4, 0xB4));
        DrawLabel(ctx, "+Z", cx - 6, cy - radius - 12, axisBrush);
        DrawLabel(ctx, "+X", cx + radius + 2, cy - 6, axisBrush);

        var vm = Source;
        if (vm == null) return;

        DrawLight(ctx, vm.KeyLight, "K", cx, cy, radius, true);
        DrawLight(ctx, vm.FillLight, "F", cx, cy, radius, true);
        DrawLight(ctx, vm.RimLight, "R", cx, cy, radius, vm.UseRim);
    }

    private static void DrawLight(
        DrawingContext ctx, LightSourceRowVm? row, string tag,
        double cx, double cy, double radius, bool active)
    {
        if (row == null || !active) return;

        double lx = row.Lx, ly = row.Ly, lz = row.Lz;
        double len = Math.Sqrt(lx * lx + ly * ly + lz * lz);
        if (len < 1e-6) return;
        // Normalise so the endpoint distance encodes only the horizontal tilt:
        // a near-vertical light lands close to centre, a grazing light at the rim.
        double nx = lx / len, nz = lz / len;
        double ex = cx + nx * radius;
        double ey = cy - nz * radius;

        var col = Color.FromRgb(row.DiffR, row.DiffG, row.DiffB);
        var brush = new SolidColorBrush(col);
        // Halo underlay keeps light lines legible against the disc + crosshair.
        var haloPen = new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), 3.2);
        var linePen = new Pen(brush, 1.8);
        var p0 = new Point(cx, cy);
        var p1 = new Point(ex, ey);
        ctx.DrawLine(haloPen, p0, p1);
        ctx.DrawLine(linePen, p0, p1);

        // Endpoint dot + tag.
        ctx.DrawEllipse(brush, null, p1, 3.5, 3.5);
        DrawLabel(ctx, tag, ex + 4, ey - 7, brush);
    }

    private static void DrawLabel(DrawingContext ctx, string text, double x, double y, IBrush brush)
    {
        var ft = new FormattedText(
            text, System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default), 10, brush);
        ctx.DrawText(ft, new Point(x, y));
    }
}

/// <summary>#2068: the compass projection and its inverse (pure, unit-tested).
/// Screen X = world X, screen up = world +Z; the handle sits at the light's
/// unit direction's horizontal part times the radius.</summary>
public static class CompassMath
{
    /// <summary>Where a light's handle is drawn.</summary>
    public static (double X, double Y) HandlePoint(double lx, double ly, double lz, double cx, double cy, double radius)
    {
        double len = Math.Sqrt(lx * lx + ly * ly + lz * lz);
        if (len < 1e-9) return (cx, cy);
        return (cx + lx / len * radius, cy - lz / len * radius);
    }

    /// <summary>
    /// New light vector for a handle dragged to (<paramref name="u"/>, <paramref name="v"/>)
    /// in radius units (u = right = +X, v = up = +Z). Keeps the vector's length
    /// and the sign of its Y (above / below); a drag past the rim lays it flat.
    /// </summary>
    public static (double X, double Y, double Z) Aim(double lx, double ly, double lz, double u, double v)
    {
        double len = Math.Sqrt(lx * lx + ly * ly + lz * lz);
        if (len < 1e-9) len = 1;
        double h = Math.Sqrt(u * u + v * v);
        if (h > 1) { u /= h; v /= h; h = 1; }
        double y = Math.Sqrt(Math.Max(0, 1 - h * h)) * (ly < 0 ? -1 : 1);
        return (u * len, y * len, v * len);
    }
}
