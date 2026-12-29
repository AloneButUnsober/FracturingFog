// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2439: the render window's picture. Avalonia's render thread uploads and draws it (spike #2433,
// Docs/Technical/Render-Surface-Spike.md); the native child window is the other way, and the way out
// when a graphics card cannot redraw a window of this size in time.
// API: Avalonia 12.2 documentation, composition custom visuals
// (Docs/Resources-Bibliography.md#avalonia-12x-docs).

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;
using Avalonia.Threading;
using FracturingFog.Abstractions;
using FracturingFog.Render;
using SkiaSharp;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>
/// Shows the finished pictures, either drawn by Avalonia (then panels and popups can lie over them) or in
/// a native child window (<see cref="GpuSurfaceControl"/>). It is the <see cref="IGpuSurface"/> the
/// renderer gets; the native window exists either way, because the GPU kernels borrow its device.
/// </summary>
public sealed class RenderSurfaceView : Panel, IPictureSurface
{
    private readonly GpuSurfaceControl _native = new();
    private readonly PictureView _picture;
    private RenderSurfacePolicy _policy = new(RenderSurfaceChoice.Native, false);
    private volatile bool _draws;
    private int _w, _h;
    private double _scale = 1;

    public RenderSurfaceView()
    {
        _picture = new PictureView(this) { IsVisible = false };
        Children.Add(_native);
        Children.Add(_picture);
        _native.SurfaceReady += (_, _) =>
        {
            var s = _native.Surface!;
            (_w, _h, _scale) = (s.PixelWidth, s.PixelHeight, s.DpiScale);
            s.Resized += (_, _) => { if (!_draws) SetSize(s.PixelWidth, s.PixelHeight, s.DpiScale); };
            s.HandleLost += (_, _) => { Pictures.Stop(); HandleLost?.Invoke(this, EventArgs.Empty); };
            SurfaceReady?.Invoke(this, EventArgs.Empty);
        };
        _settled = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _settled.Tick += (_, _) => { _settled.Stop(); if (_policy.Resized((long)_w * _h)) Follow(); };
    }

    /// <summary>The native window exists and a renderer can be made for this surface.</summary>
    public event EventHandler? SurfaceReady;

    // ── who draws ───────────────────────────────────────────────────────

    public PictureMailbox Pictures { get; } = new();
    public bool DrawsPictures => _draws;
    public event EventHandler? DrawsPicturesChanged;

    /// <summary>Why the native window took over by itself, for the status bar; null when it did not.</summary>
    public string? WhyNative => _draws ? null : _policy.Reason;

    public void Use(RenderSurfacePolicy policy)
    {
        _policy = policy;
        Pictures.Meter.Judging = policy.Watches;
        Follow();
    }

    private void Follow()
    {
        if (_policy.Draws == _draws) return;
        _draws = _policy.Draws;
        if (_draws)
        {
            Pictures.Resized();
            _picture.IsVisible = true;
            MeasurePicture();
            DrawsPicturesChanged?.Invoke(this, EventArgs.Empty);
            _native.IsVisible = false;
        }
        else
        {
            Pictures.Stop();
            DrawsPicturesChanged?.Invoke(this, EventArgs.Empty);   // the native window has the picture before it appears
            _native.IsVisible = true;
            _picture.IsVisible = false;
        }
    }

    // Render thread → UI thread.
    private void OnTooSlow() => Dispatcher.UIThread.Post(() => { if (_draws && _policy.TooSlow((long)_w * _h)) Follow(); });
    private void OnNoGraphics() => Dispatcher.UIThread.Post(() => { if (_policy.Unavailable()) Follow(); });

    // ── size ────────────────────────────────────────────────────────────

    private readonly DispatcherTimer _settled;

    private void SetSize(int w, int h, double scale)
    {
        if (w == _w && h == _h && Math.Abs(scale - _scale) < 0.001) return;
        (_w, _h, _scale) = (w, h, scale);
        Pictures.Resized();
        if (_policy.Watches) { _settled.Stop(); _settled.Start(); }   // not in the middle of dragging the window's edge
        Resized?.Invoke(this, EventArgs.Empty);
    }

    private void MeasurePicture()
    {
        if (!_draws || !(_picture.Bounds.Width > 0) || !(_picture.Bounds.Height > 0)) return;
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var (w, h) = GpuSurfaceControl.ScreenPixels(_picture.Bounds.Size, scale, OperatingSystem.IsMacOS());
        SetSize(w, h, GpuSurfaceControl.PixelsPerUnit(scale, OperatingSystem.IsMacOS()));
    }

    // ── IGpuSurface ─────────────────────────────────────────────────────

    public GpuSurfaceKind Kind => _native.Surface?.Kind ?? GpuSurfaceKind.Win32Hwnd;
    public IntPtr Handle => _native.Surface?.Handle ?? IntPtr.Zero;
    public int PixelWidth => _w;
    public int PixelHeight => _h;
    public double DpiScale => _scale;
    public event EventHandler? Resized;
    public event EventHandler? HandleLost;

    public bool TryPixel(int x, int y, out byte r, out byte g, out byte b)
    {
        bool ok = Pictures.TryPixel(x, y, _w, _h, out uint c) && _draws;
        (r, g, b) = ((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        return ok;
    }

    // ── the control that carries the visual ─────────────────────────────

    private sealed class PictureView : Control
    {
        private readonly RenderSurfaceView _owner;
        private CompositionCustomVisual? _visual;
        private TopLevel? _top;

        public PictureView(RenderSurfaceView owner)
        {
            _owner = owner;
            owner.Pictures.WakeRequested = () => Dispatcher.UIThread.Post(
                () => _visual?.SendHandlerMessage(PictureHandler.Wake), DispatcherPriority.Send);
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _top = TopLevel.GetTopLevel(this);
            if (_top != null) _top.ScalingChanged += OnScaling;
            if (ElementComposition.GetElementVisual(this) is not { } own) return;
            _visual = own.Compositor.CreateCustomVisual(new PictureHandler(_owner));
            _visual.Size = new(Bounds.Width, Bounds.Height);
            ElementComposition.SetElementChildVisual(this, _visual);
            _visual.SendHandlerMessage(PictureHandler.Wake);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _owner.Pictures.Stop();
            _visual?.SendHandlerMessage(PictureHandler.Release);
            _visual = null;
            ElementComposition.SetElementChildVisual(this, null);
            if (_top != null) _top.ScalingChanged -= OnScaling;
            _top = null;
            base.OnDetachedFromVisualTree(e);
        }

        private void OnScaling(object? s, EventArgs e) => _owner.MeasurePicture();

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == BoundsProperty)
            {
                if (_visual != null) _visual.Size = new(Bounds.Width, Bounds.Height);
                _owner.MeasurePicture();
            }
            else if (change.Property == IsVisibleProperty)
                _visual?.SendHandlerMessage(IsVisible ? PictureHandler.Wake : PictureHandler.Release);
        }
    }

    /// <summary>Lives on Avalonia's render thread.</summary>
    private sealed class PictureHandler(RenderSurfaceView owner) : CompositionCustomVisualHandler
    {
        public static readonly object Wake = new(), Release = new();
        private readonly PictureMailbox _box = owner.Pictures;
        private SKImage? _image;
        private IntPtr _context;
        private bool _turning, _told;

        public override void OnMessage(object message)
        {
            if (message == Release) { _image?.Dispose(); _image = null; return; }
            _box.Start();
            _told = false;
            Invalidate();   // a picture may wait already: not a turn later than need be
            if (_turning) return;
            _turning = true;
            RegisterForNextAnimationFrameUpdate();
        }

        public override void OnAnimationFrameUpdate()
        {
            var turn = _box.Next(Stopwatch.GetTimestamp());
            if (turn == PictureMailbox.Turn.Draw) Invalidate();
            if (!_told && _box.Meter is { Judging: true, TooSlow: true }) { _told = true; owner.OnTooSlow(); }
            _turning = turn != PictureMailbox.Turn.Stop;
            if (_turning) RegisterForNextAnimationFrameUpdate();
        }

        public override void OnRender(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } skia) { owner.OnNoGraphics(); return; }
            using var lease = skia.Lease();
            var gr = lease.GrContext;
            bool fresh = _box.Take();
            if (_box.Held is not { Width: > 0 } p) return;
            // After a driver reset Avalonia draws with another context, and the texture is gone with the old one.
            if (fresh || _image == null || _context != (gr?.Handle ?? IntPtr.Zero) || (gr != null && !_image.IsValid(gr)))
            {
                _image?.Dispose();
                _image = Upload(p, gr);
                _context = gr?.Handle ?? IntPtr.Zero;
            }
            DrawPicture(lease.SkCanvas, _image, (float)EffectiveSize.X, (float)EffectiveSize.Y);
        }

        private static SKImage Upload(PictureMailbox.Picture p, GRContext? gr)
        {
            var info = new SKImageInfo(p.Width, p.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var ram = SKImage.FromPixels(info, Marshal.UnsafeAddrOfPinnedArrayElement(p.Pixels, 0), p.Width * 4);
            // Without a graphics card the picture is drawn from memory, which is ours until the next one is taken.
            if (gr == null || ram.ToTextureImage(gr) is not { } tex) return ram;
            ram.Dispose();
            return tex;
        }
    }

    /// <summary>One picture pixel to one screen pixel when the picture has the size of the view (give or
    /// take the pixel that rounding can cost), else scaled to it.</summary>
    internal static void DrawPicture(SKCanvas canvas, SKImage image, float width, float height)
    {
        var m = canvas.TotalMatrix;
        var on = m.MapRect(new SKRect(0, 0, width, height));
        if (m.SkewX == 0 && m.SkewY == 0 && Math.Abs(on.Width - image.Width) <= 1.01f && Math.Abs(on.Height - image.Height) <= 1.01f)
        {
            float x = MathF.Round(on.Left), y = MathF.Round(on.Top);
            canvas.Save();
            canvas.ResetMatrix();
            canvas.DrawImage(image, new SKRect(0, 0, image.Width, image.Height), new SKRect(x, y, x + image.Width, y + image.Height), new SKSamplingOptions(SKFilterMode.Nearest));
            canvas.Restore();
            return;
        }
        canvas.DrawImage(image, new SKRect(0, 0, image.Width, image.Height), new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear));
    }
}
