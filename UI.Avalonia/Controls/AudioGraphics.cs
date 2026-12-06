// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Controls/AudioGraphics.cs
//
// #2084 — small drawn controls for the Fractured Waves form and the shared
// audio binding editor:
//   SignalSparkline    — a 0..1 history line (binding card's live signal).
//   ResponseCurveThumb — the binding's shaping curve (curve, invert, gain, bias)
//                        with a marker at the live input.
//   LevelBar           — a 0..1 horizontal fill (drive / level meter).
//   BandWeightBars     — the 5 analyzer bands: live level bars with a draggable
//                        beat-weight handle in each (replaces the EQ sliders).
//   FluxGraph          — the beat detector's weighted spectral flux with beat
//                        markers and a draggable sensitivity threshold line.
// The flux threshold is the detector's own rule (BeatThreshold): mean + k·std
// of the adaptive window, k = 2.5 − 1.5·sensitivity.

using System;
using System.Collections.Generic;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

using FracturingFog.Audio;

namespace FracturingFog.UI.Avalonia.Controls;

internal static class AudioPalette
{
    public static readonly IBrush Track = new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x26));
    public static readonly IBrush Fill = new SolidColorBrush(Color.FromRgb(0x4A, 0x8F, 0xD9));
    public static readonly IBrush FillDim = new SolidColorBrush(Color.FromArgb(0x90, 0x4A, 0x8F, 0xD9));
    public static readonly IBrush Label = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0));
    public static readonly IPen Line = new Pen(new SolidColorBrush(Color.FromRgb(0x7F, 0xC4, 0xFF)), 1.5);
    public static readonly IPen Grid = new Pen(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A)), 1);
    // Yellow, not red: the author is red/green colour-blind (project UI rule).
    public static readonly IPen Threshold = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00)), 1.5);
    public static readonly IBrush Handle = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00));
    public static readonly IPen Beat = new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)), 1);

    public static FormattedText Text(string s, double size = 9) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default), size, Label);
}

/// <summary>A 0..1 history drawn as a line, oldest at the left.</summary>
public sealed class SignalSparkline : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<SignalSparkline, IReadOnlyList<double>?>(nameof(Values));

    /// <summary>How many samples the full width holds (the line grows in from the right).</summary>
    public static readonly StyledProperty<int> CapacityProperty =
        AvaloniaProperty.Register<SignalSparkline, int>(nameof(Capacity), 64);

    static SignalSparkline() => AffectsRender<SignalSparkline>(ValuesProperty, CapacityProperty);

    public SignalSparkline() { Height = 28; MinWidth = 60; }

    public IReadOnlyList<double>? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public int Capacity { get => GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }

    public override void Render(DrawingContext g)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        g.FillRectangle(AudioPalette.Track, new Rect(0, 0, w, h), 3);
        var v = Values;
        if (v is not { Count: > 1 }) return;
        int cap = Math.Max(v.Count, Capacity);
        double dx = w / Math.Max(1, cap - 1);
        double x0 = w - dx * (v.Count - 1);
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            for (int i = 0; i < v.Count; i++)
            {
                var p = new Point(x0 + i * dx, h - 2 - Math.Clamp(v[i], 0, 1) * (h - 4));
                if (i == 0) c.BeginFigure(p, false); else c.LineTo(p);
            }
            c.EndFigure(false);
        }
        g.DrawGeometry(null, AudioPalette.Line, geo);
    }
}

/// <summary>The binding's response: input signal (x) → drive (y), both 0..1.</summary>
public sealed class ResponseCurveThumb : Control
{
    public static readonly StyledProperty<AudioResponseCurve> CurveProperty =
        AvaloniaProperty.Register<ResponseCurveThumb, AudioResponseCurve>(nameof(Curve));
    public static readonly StyledProperty<bool> InvertProperty =
        AvaloniaProperty.Register<ResponseCurveThumb, bool>(nameof(Invert));
    public static readonly StyledProperty<double> GainProperty =
        AvaloniaProperty.Register<ResponseCurveThumb, double>(nameof(Gain), 1.0);
    public static readonly StyledProperty<double> BiasProperty =
        AvaloniaProperty.Register<ResponseCurveThumb, double>(nameof(Bias));
    public static readonly StyledProperty<double?> MarkerProperty =
        AvaloniaProperty.Register<ResponseCurveThumb, double?>(nameof(Marker));

    static ResponseCurveThumb() =>
        AffectsRender<ResponseCurveThumb>(CurveProperty, InvertProperty, GainProperty, BiasProperty, MarkerProperty);

    public ResponseCurveThumb() { Width = 40; Height = 28; }

    public AudioResponseCurve Curve { get => GetValue(CurveProperty); set => SetValue(CurveProperty, value); }
    public bool Invert { get => GetValue(InvertProperty); set => SetValue(InvertProperty, value); }
    public double Gain { get => GetValue(GainProperty); set => SetValue(GainProperty, value); }
    public double Bias { get => GetValue(BiasProperty); set => SetValue(BiasProperty, value); }
    public double? Marker { get => GetValue(MarkerProperty); set => SetValue(MarkerProperty, value); }

    public override void Render(DrawingContext g)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        g.FillRectangle(AudioPalette.Track, new Rect(0, 0, w, h), 3);
        var b = new AudioModulationBinding { Curve = Curve, Invert = Invert, Gain = Gain, Bias = Bias };
        const int n = 24;
        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            for (int i = 0; i <= n; i++)
            {
                double x = i / (double)n;
                var p = new Point(2 + x * (w - 4), h - 2 - b.DriveOf(x) * (h - 4));
                if (i == 0) c.BeginFigure(p, false); else c.LineTo(p);
            }
            c.EndFigure(false);
        }
        g.DrawGeometry(null, AudioPalette.Line, geo);
        if (Marker is double m)
        {
            double x = Math.Clamp(m, 0, 1);
            var p = new Point(2 + x * (w - 4), h - 2 - b.DriveOf(x) * (h - 4));
            g.DrawEllipse(AudioPalette.Handle, null, p, 2.5, 2.5);
        }
    }
}

/// <summary>A horizontal 0..1 fill (null = empty track).</summary>
public sealed class LevelBar : Control
{
    public static readonly StyledProperty<double?> ValueProperty =
        AvaloniaProperty.Register<LevelBar, double?>(nameof(Value));

    static LevelBar() => AffectsRender<LevelBar>(ValueProperty);

    public LevelBar() { Height = 8; MinWidth = 40; }

    public double? Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public override void Render(DrawingContext g)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        g.FillRectangle(AudioPalette.Track, new Rect(0, 0, w, h), (float)(h / 2));
        if (Value is double v && v > 0)
            g.FillRectangle(AudioPalette.Fill, new Rect(0, 0, Math.Clamp(v, 0, 1) * w, h), (float)(h / 2));
    }
}

/// <summary>
/// The analyzer's 5 bands: a live level bar per band, and in each bar a
/// draggable handle for the band's beat weight (0..200 %, 100 % at mid-height).
/// <see cref="Weights"/> binds two-way (a new array is pushed on each drag step).
/// </summary>
public sealed class BandWeightBars : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> LevelsProperty =
        AvaloniaProperty.Register<BandWeightBars, IReadOnlyList<double>?>(nameof(Levels));

    public static readonly StyledProperty<IReadOnlyList<double>?> WeightsProperty =
        AvaloniaProperty.Register<BandWeightBars, IReadOnlyList<double>?>(nameof(Weights),
            defaultBindingMode: BindingMode.TwoWay);

    public const double MaxWeight = 2.0;
    private static readonly string[] Names = { "Bass", "LowMid", "Mid", "HighMid", "High" };
    private const double LabelH = 14;
    private int _drag = -1;

    static BandWeightBars() => AffectsRender<BandWeightBars>(LevelsProperty, WeightsProperty);

    public BandWeightBars() { Height = 120; MinWidth = 200; Cursor = new Cursor(StandardCursorType.SizeNorthSouth); }

    public IReadOnlyList<double>? Levels { get => GetValue(LevelsProperty); set => SetValue(LevelsProperty, value); }
    public IReadOnlyList<double>? Weights { get => GetValue(WeightsProperty); set => SetValue(WeightsProperty, value); }

    private double BarAreaH => Math.Max(1, Bounds.Height - LabelH * 2);

    /// <summary>Weight for a pointer at <paramref name="y"/> in a bar area <paramref name="h"/> tall (top = 200 %).</summary>
    public static double WeightAt(double y, double h, double top = LabelH)
        => Math.Round(Math.Clamp((top + h - y) / h, 0, 1) * MaxWeight * 20) / 20;   // 5 % steps

    public override void Render(DrawingContext g)
    {
        double w = Bounds.Width;
        if (w <= 0) return;
        double h = BarAreaH, top = LabelH;
        double slot = w / 5, bw = slot * 0.62;
        var lv = Levels; var wt = Weights;
        for (int i = 0; i < 5; i++)
        {
            double x = i * slot + (slot - bw) / 2;
            g.FillRectangle(AudioPalette.Track, new Rect(x, top, bw, h), 3);
            double level = lv != null && i < lv.Count ? Math.Clamp(lv[i], 0, 1) : 0;
            if (level > 0) g.FillRectangle(AudioPalette.FillDim, new Rect(x, top + h * (1 - level), bw, h * level), 3);
            // 100 % guide.
            g.DrawLine(AudioPalette.Grid, new Point(x, top + h / 2), new Point(x + bw, top + h / 2));
            double weight = wt != null && i < wt.Count ? Math.Clamp(wt[i], 0, MaxWeight) : 1.0;
            double hy = top + h * (1 - weight / MaxWeight);
            g.FillRectangle(AudioPalette.Handle, new Rect(x - 3, hy - 2, bw + 6, 4), 2);
            var pct = AudioPalette.Text(((int)Math.Round(weight * 100)).ToString(CultureInfo.InvariantCulture) + "%");
            g.DrawText(pct, new Point(i * slot + (slot - pct.Width) / 2, 0));
            var name = AudioPalette.Text(Names[i]);
            g.DrawText(name, new Point(i * slot + (slot - name.Width) / 2, top + h + 2));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (Bounds.Width <= 0) return;
        _drag = Math.Clamp((int)(p.X / (Bounds.Width / 5)), 0, 4);
        e.Pointer.Capture(this);
        SetWeight(p.Y);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag < 0) return;
        SetWeight(e.GetPosition(this).Y);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = -1;
        e.Pointer.Capture(null);
    }

    private void SetWeight(double y)
    {
        var w = new double[5];
        var cur = Weights;
        for (int i = 0; i < 5; i++) w[i] = cur != null && i < cur.Count ? cur[i] : 1.0;
        double v = WeightAt(y, BarAreaH);
        if (Math.Abs(w[_drag] - v) < 1e-9) return;
        w[_drag] = v;
        SetCurrentValue(WeightsProperty, w);
    }
}

/// <summary>
/// The beat detector's weighted spectral flux (oldest at the left) with a tick at
/// each frame that fired a beat, and the onset threshold as a yellow line the user
/// drags to set <see cref="Sensitivity"/> (two-way).
/// </summary>
public sealed class FluxGraph : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> FluxProperty =
        AvaloniaProperty.Register<FluxGraph, IReadOnlyList<double>?>(nameof(Flux));
    public static readonly StyledProperty<IReadOnlyList<bool>?> BeatsProperty =
        AvaloniaProperty.Register<FluxGraph, IReadOnlyList<bool>?>(nameof(Beats));
    public static readonly StyledProperty<double> MeanProperty =
        AvaloniaProperty.Register<FluxGraph, double>(nameof(Mean));
    public static readonly StyledProperty<double> StdProperty =
        AvaloniaProperty.Register<FluxGraph, double>(nameof(Std));
    public static readonly StyledProperty<double> SensitivityProperty =
        AvaloniaProperty.Register<FluxGraph, double>(nameof(Sensitivity), 0.5, defaultBindingMode: BindingMode.TwoWay);

    private bool _drag;

    static FluxGraph() =>
        AffectsRender<FluxGraph>(FluxProperty, BeatsProperty, MeanProperty, StdProperty, SensitivityProperty);

    public FluxGraph() { Height = 90; MinWidth = 200; Cursor = new Cursor(StandardCursorType.SizeNorthSouth); }

    public IReadOnlyList<double>? Flux { get => GetValue(FluxProperty); set => SetValue(FluxProperty, value); }
    public IReadOnlyList<bool>? Beats { get => GetValue(BeatsProperty); set => SetValue(BeatsProperty, value); }
    public double Mean { get => GetValue(MeanProperty); set => SetValue(MeanProperty, value); }
    public double Std { get => GetValue(StdProperty); set => SetValue(StdProperty, value); }
    public double Sensitivity { get => GetValue(SensitivityProperty); set => SetValue(SensitivityProperty, value); }

    /// <summary>Top of the y axis: above the tallest frame and the strictest threshold.</summary>
    public static double Scale(IReadOnlyList<double>? flux, double mean, double std)
    {
        double max = mean + BeatThreshold.Multiplier(0f) * std;
        if (flux != null) foreach (var f in flux) if (f > max) max = f;
        return max > 0 ? max * 1.1 : 1.0;
    }

    /// <summary>The sensitivity whose threshold sits at flux value <paramref name="v"/>.</summary>
    public static double SensitivityAt(double v, double mean, double std)
        => std > 1e-12 ? BeatThreshold.SensitivityFor((float)((v - mean) / std)) : 0.5;

    public override void Render(DrawingContext g)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        g.FillRectangle(AudioPalette.Track, new Rect(0, 0, w, h), 3);
        var flux = Flux;
        double mean = Mean, std = Std, top = Scale(flux, mean, std);
        double Y(double v) => h - 2 - Math.Clamp(v / top, 0, 1) * (h - 4);

        if (flux is { Count: > 1 })
        {
            double dx = w / (flux.Count - 1);
            var beats = Beats;
            for (int i = 0; i < flux.Count; i++)
                if (beats != null && i < beats.Count && beats[i])
                    g.DrawLine(AudioPalette.Beat, new Point(i * dx, 0), new Point(i * dx, h));
            var geo = new StreamGeometry();
            using (var c = geo.Open())
            {
                for (int i = 0; i < flux.Count; i++)
                {
                    var p = new Point(i * dx, Y(flux[i]));
                    if (i == 0) c.BeginFigure(p, false); else c.LineTo(p);
                }
                c.EndFigure(false);
            }
            g.DrawGeometry(null, AudioPalette.Line, geo);
        }
        else
        {
            var t = AudioPalette.Text("waiting for sound…", 11);
            g.DrawText(t, new Point((w - t.Width) / 2, (h - t.Height) / 2));
        }

        if (std > 1e-12)
        {
            double ty = Y(mean + BeatThreshold.Multiplier((float)Sensitivity) * std);
            g.DrawLine(AudioPalette.Threshold, new Point(0, ty), new Point(w, ty));
            g.FillRectangle(AudioPalette.Handle, new Rect(w - 10, ty - 4, 8, 8), 2);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Std <= 1e-12) return;
        _drag = true;
        e.Pointer.Capture(this);
        SetFromY(e.GetPosition(this).Y);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag) SetFromY(e.GetPosition(this).Y);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = false;
        e.Pointer.Capture(null);
    }

    private void SetFromY(double y)
    {
        double h = Bounds.Height;
        if (h <= 4) return;
        double top = Scale(Flux, Mean, Std);
        double v = Math.Clamp((h - 2 - y) / (h - 4), 0, 1) * top;
        SetCurrentValue(SensitivityProperty, Math.Round(SensitivityAt(v, Mean, Std) * 100) / 100);
    }
}
