// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2514 — a theme's colour strip that moves as Warp moves the theme, drawn on Avalonia's render thread. The strips of a
// whole turn lie under each other in one small picture (PaletteWarp.Strips); what is drawn is the row of the phase,
// between two rows a mix of both. The UI thread does nothing while it runs.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;

using FracturingFog.UI.Avalonia.Services;

using SkiaSharp;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>The colours of <see cref="WarpStrip"/>: rows of <paramref name="Samples"/> colours over one turn.</summary>
public sealed record WarpFrames(uint[] Pixels, int Samples)
{
    public const int Width = 32, Turn = 48;

    public int Phases => Pixels.Length / Samples;

    /// <summary>From what <c>IColorThemeService.SampleWarp</c> gives.</summary>
    public static WarpFrames? Of(Func<string, int, int, uint[]?>? sample, string theme)
        => sample?.Invoke(theme, Width, Turn) is { Length: Width * Turn } p ? new WarpFrames(p, Width) : null;
}

/// <summary>The phase of every strip, so that they all move together. As fast as Warp moves the picture.</summary>
public static class WarpClock
{
    private static readonly object s_gate = new();
    private static double s_rate = 0.15, s_turns;
    private static long s_at = Stopwatch.GetTimestamp();

    /// <summary>Turns a second.</summary>
    public static double Rate
    {
        get { lock (s_gate) return s_rate; }
        set { lock (s_gate) { Advance(Stopwatch.GetTimestamp()); s_rate = value; } }
    }

    public static double Turns(long now) { lock (s_gate) { Advance(now); return s_turns; } }

    private static void Advance(long now)
    {
        if (now <= s_at) return;
        s_turns += s_rate * (now - s_at) / Stopwatch.Frequency;
        s_turns -= Math.Floor(s_turns);
        s_at = now;
    }
}

public sealed class WarpStrip : Control
{
    /// <summary>Null: the strip draws nothing, and what lies behind it is seen.</summary>
    public static readonly StyledProperty<WarpFrames?> FramesProperty = AvaloniaProperty.Register<WarpStrip, WarpFrames?>(nameof(Frames));

    public WarpFrames? Frames { get => GetValue(FramesProperty); set => SetValue(FramesProperty, value); }

    private CompositionCustomVisual? _visual;
    private readonly SeenWatch _watch;
    private WarpFrames? _sent;

    public WarpStrip()
    {
        IsHitTestVisible = false;
        _watch = new SeenWatch(this, Follow);
    }

    /// <summary>It moves: it has colours, can be seen, and the system does not ask for less motion.</summary>
    public bool Runs => _sent != null;

    // The element's own visual is made anew when it is in a window again.
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _visual?.SendHandlerMessage(Handler.Stop);
        ElementComposition.SetElementChildVisual(this, null);
        _visual = null;
        _sent = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FramesProperty) Follow();
        else if (change.Property == BoundsProperty && _visual != null) _visual.Size = new(Bounds.Width, Bounds.Height);
    }

    private void Follow()
    {
        var want = Frames is { } f && _watch.Seen && !MotionPreference.Reduced ? f : null;
        if (ReferenceEquals(want, _sent)) return;
        if (want != null && _visual == null)
        {
            if (ElementComposition.GetElementVisual(this) is not { } own) return;
            _visual = own.Compositor.CreateCustomVisual(new Handler());
            _visual.Size = new(Bounds.Width, Bounds.Height);
            ElementComposition.SetElementChildVisual(this, _visual);
        }
        _sent = want;
        _visual?.SendHandlerMessage(want ?? Handler.Stop);
    }

    /// <summary>The rows as a picture that repeats downwards.</summary>
    internal static SKImage Picture(WarpFrames f)
        => SKImage.FromPixelCopy(new SKImageInfo(f.Samples, f.Phases, SKColorType.Bgra8888, SKAlphaType.Opaque), MemoryMarshal.AsBytes(f.Pixels.AsSpan()), f.Samples * 4);

    internal static void Draw(SKCanvas canvas, SKImage rows, float width, float height, double turns)
    {
        // The middle of the first and of the last colour lie on the edges, as in the still swatch; the phase's row fills the height.
        float sx = width / (rows.Width - 1);
        const float tall = 1e5f;
        var place = new SKMatrix(sx, 0, -0.5f * sx, 0, tall, height / 2 - (float)((turns * rows.Height + 0.5) * tall), 0, 0, 1);
        using var shader = rows.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Repeat, new SKSamplingOptions(SKFilterMode.Linear), place);
        using var paint = new SKPaint { Shader = shader };
        canvas.DrawRect(0, 0, width, height, paint);
    }

    /// <summary>Lives on Avalonia's render thread.</summary>
    private sealed class Handler : CompositionCustomVisualHandler
    {
        public static readonly object Stop = new();

        // Warp itself moves 20 times a second.
        private static readonly long s_step = Stopwatch.Frequency / 30;

        private SKImage? _rows;
        private bool _turning;
        private long _drawn;

        public override void OnMessage(object message)
        {
            _rows?.Dispose();
            _rows = message is WarpFrames f ? Picture(f) : null;
            Invalidate();
            if (_rows == null || _turning) return;
            _turning = true;
            RegisterForNextAnimationFrameUpdate();
        }

        public override void OnAnimationFrameUpdate()
        {
            _turning = _rows != null;
            if (!_turning) return;
            long now = Stopwatch.GetTimestamp();
            if (now - _drawn >= s_step) { _drawn = now; Invalidate(); }
            RegisterForNextAnimationFrameUpdate();
        }

        public override void OnRender(ImmediateDrawingContext context)
        {
            if (_rows == null || context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } skia) return;
            using var lease = skia.Lease();
            Draw(lease.SkCanvas, _rows, (float)EffectiveSize.X, (float)EffectiveSize.Y, WarpClock.Turns(Stopwatch.GetTimestamp()));
        }
    }
}
