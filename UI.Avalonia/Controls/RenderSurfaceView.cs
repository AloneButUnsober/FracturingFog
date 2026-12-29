// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2439: the render window's picture. Avalonia's render thread uploads and draws it (PictureView; spike
// #2433, Docs/Technical/Render-Surface-Spike.md); the native child window is the other way, and the way
// out when a graphics card cannot redraw a window of this size in time.

using System;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using FracturingFog.Abstractions;
using FracturingFog.Render;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>
/// Shows the finished pictures, either drawn by Avalonia (then panels and popups can lie over them) or in
/// a native child window (<see cref="GpuSurfaceControl"/>). It is the <see cref="IGpuSurface"/> the
/// renderer gets; the native window exists either way, because the GPU kernels borrow its device.
/// While an editor has the render docked, that view decides the size (<see cref="RenderAt"/>) and this one
/// shows the same picture, fitted.
/// </summary>
public sealed class RenderSurfaceView : Panel, IPictureSurface
{
    private readonly GpuSurfaceControl _native = new();
    private readonly PictureView _picture;
    private RenderSurfacePolicy _policy = new(RenderSurfaceChoice.Native, false);
    private volatile bool _draws, _onScreen = true;
    private long _own;   // width and height in one, for the renderer's thread
    private double _scale = 1;
    private Window? _window;

    public RenderSurfaceView()
    {
        _picture = new PictureView(Pictures, PictureMailbox.Rank.Window) { IsVisible = false };
        _picture.ScreenSizeChanged += (_, _) => MeasurePicture();
        _picture.PictureWanted += (_, _) => PictureWanted?.Invoke(this, EventArgs.Empty);
        _picture.TooSlow += (_, _) =>
        {
            if (!_draws) return;
            if (DrawLess?.Invoke() == true) _picture.JudgeAgain();
            else if (_policy.TooSlow(Area)) Follow();
        };
        _picture.NoGraphics += (_, _) => { if (_policy.Unavailable()) Follow(); };
        Children.Add(_native);
        Children.Add(_picture);
        _native.SurfaceReady += (_, _) =>
        {
            var s = _native.Surface!;
            (_own, _scale) = (Pack(s.PixelWidth, s.PixelHeight), s.DpiScale);
            s.Resized += (_, _) => { if (!_draws) SetSize(s.PixelWidth, s.PixelHeight, s.DpiScale); };
            s.HandleLost += (_, _) => { Pictures.Stop(); HandleLost?.Invoke(this, EventArgs.Empty); };
            SurfaceReady?.Invoke(this, EventArgs.Empty);
        };
        _settled = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _settled.Tick += (_, _) => { _settled.Stop(); if (_policy.Resized(Area)) Follow(); };
    }

    /// <summary>#2472: asked when drawing does not keep up, before the native window takes over: go without
    /// something that costs time. True when there was something.</summary>
    public Func<bool>? DrawLess { get; set; }

    /// <summary>The native window exists and a renderer can be made for this surface.</summary>
    public event EventHandler? SurfaceReady;

    // ── who draws ───────────────────────────────────────────────────────

    public PictureMailbox Pictures { get; } = new();
    public bool DrawsPictures => _draws;
    public bool OnScreen => _onScreen;
    public event EventHandler? DrawsPicturesChanged;
    public event EventHandler? PictureWanted;

    /// <summary>What was measured of the screen while Avalonia draws; null before the window is there.</summary>
    public RedrawMeter? Meter => _picture.Meter;

    /// <summary>Why the native window took over by itself, for the status bar; null when it did not.</summary>
    public string? WhyNative => _draws ? null : _policy.Reason;

    public void Use(RenderSurfacePolicy policy)
    {
        _policy = policy;
        _picture.Judging = policy.Watches;
        Follow();
    }

    private void Follow()
    {
        if (_policy.Draws == _draws) return;
        _draws = _policy.Draws;
        if (_draws)
        {
            _picture.IsVisible = true;
            MeasurePicture();
            DrawsPicturesChanged?.Invoke(this, EventArgs.Empty);
            _native.IsVisible = false;
        }
        else
        {
            DrawsPicturesChanged?.Invoke(this, EventArgs.Empty);   // the native window has the picture before it appears
            _native.IsVisible = true;
            _picture.IsVisible = false;
        }
    }

    // A minimised window shows nothing, so nothing is drawn for it; it asks for the picture when it is back.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window != null) _window.PropertyChanged += OnWindowChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_window != null) _window.PropertyChanged -= OnWindowChanged;
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowChanged(object? s, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Window.WindowStateProperty) return;
        bool on = _window!.WindowState != WindowState.Minimized;
        if (on == _onScreen) return;
        _onScreen = on;
        if (on && !_draws) PictureWanted?.Invoke(this, EventArgs.Empty);
    }

    // ── size ────────────────────────────────────────────────────────────

    private readonly DispatcherTimer _settled;
    private (int W, int H, double Scale)? _docked;
    private Rect _at;
    private Thickness _beside;

    private static long Pack(int w, int h) => (long)w << 32 | (uint)h;
    public (int W, int H) OwnPixels { get { long v = Interlocked.Read(ref _own); return ((int)(v >> 32), (int)v); } }
    private long Area { get { var (w, h) = OwnPixels; return (long)w * h; } }

    private void SetSize(int w, int h, double scale)
    {
        if (OwnPixels == (w, h) && Math.Abs(scale - _scale) < 0.001) return;
        Interlocked.Exchange(ref _own, Pack(w, h));
        _scale = scale;
        if (_policy.Watches) { _settled.Stop(); _settled.Start(); }   // not in the middle of dragging the window's edge
        Resized?.Invoke(this, EventArgs.Empty);
    }

    private void MeasurePicture()
    {
        if (_draws && _picture.ScreenSize is { W: > 0 } s) SetSize(s.W, s.H, s.Scale);
    }

    /// <summary>#2467: render at the size of a docked view, or (null) at this view's own again. UI thread.</summary>
    public void RenderAt((int W, int H, double Scale)? docked)
    {
        if (_docked == docked) return;
        _docked = docked;
        InvalidateArrange();
        UpdateLayout();   // this view has its own size again before anybody asks for it
        Resized?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Where in this view the picture is: everywhere, or fitted while a docked view decides its size.</summary>
    public Rect PictureBounds => _at;

    /// <summary>What is left of this view on the four sides of the picture. For what has to lie exactly over
    /// it: right during <see cref="PictureMoved"/> too, when <see cref="Visual.Bounds"/> is still the old size.</summary>
    public Thickness BesidePicture => _beside;

    /// <summary>Raised during layout when <see cref="PictureBounds"/> or <see cref="BesidePicture"/> changed.</summary>
    public event EventHandler? PictureMoved;

    protected override Size ArrangeOverride(Size finalSize)
    {
        var at = new Rect(finalSize);
        if (_docked is { } d && finalSize is { Width: >= 1, Height: >= 1 })
        {
            var (w, h) = DockedRenderLayout.Fit(finalSize.Width, finalSize.Height, d.W, d.H);
            (w, h) = (Math.Max(1, Math.Floor(w)), Math.Max(1, Math.Floor(h)));
            at = new Rect(Math.Floor((finalSize.Width - w) / 2), Math.Floor((finalSize.Height - h) / 2), w, h);
        }
        foreach (var c in Children) c.Arrange(at);
        var beside = new Thickness(at.X, at.Y, Math.Max(0, finalSize.Width - at.Right), Math.Max(0, finalSize.Height - at.Bottom));
        if (at != _at || beside != _beside)
        {
            (_at, _beside) = (at, beside);
            PictureMoved?.Invoke(this, EventArgs.Empty);
        }
        return finalSize;
    }

    // ── IGpuSurface ─────────────────────────────────────────────────────

    public GpuSurfaceKind Kind => _native.Surface?.Kind ?? GpuSurfaceKind.Win32Hwnd;
    public IntPtr Handle => _native.Surface?.Handle ?? IntPtr.Zero;
    public int PixelWidth => _docked?.W ?? OwnPixels.W;
    public int PixelHeight => _docked?.H ?? OwnPixels.H;
    public double DpiScale => _docked?.Scale ?? _scale;
    public event EventHandler? Resized;
    public event EventHandler? HandleLost;

    public bool TryPixel(int x, int y, out byte r, out byte g, out byte b)
    {
        var (w, h) = OwnPixels;
        bool ok = Pictures.TryPixel(x, y, w, h, out uint c) && _draws;
        (r, g, b) = ((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        return ok;
    }
}
