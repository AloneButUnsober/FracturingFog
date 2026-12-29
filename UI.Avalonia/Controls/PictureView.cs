// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2439 / #2467: the control that draws the finished pictures with Avalonia's render thread. The render
// window has one (RenderSurfaceView), and so has every editor that shows the render (RenderMirrorView);
// they all take the pictures from the same PictureMailbox. Spike: Docs/Technical/Render-Surface-Spike.md.
// API: Avalonia 12.2 documentation, composition custom visuals
// (Docs/Resources-Bibliography.md#avalonia-12x-docs).

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;
using Avalonia.Threading;
using FracturingFog.Render;
using SkiaSharp;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Shows the pictures of a <see cref="PictureMailbox"/>, each over the whole of the control. It
/// takes none, and nobody waits for it, while it is hidden or its window is minimised.</summary>
public sealed class PictureView(PictureMailbox box, PictureMailbox.Rank rank) : Control
{
    private PictureMailbox.Reader? _reader;
    private CompositionCustomVisual? _visual;
    private TopLevel? _top;
    private bool _showing, _judging;
    private int _taken, _told, _pictureW, _pictureH;

    /// <summary>How fast the screen turns over and whether drawing keeps up; null outside a window.</summary>
    public RedrawMeter? Meter => _reader?.Meter;

    /// <summary>See <see cref="RedrawMeter.Judging"/>.</summary>
    public bool Judging { set { _judging = value; if (_reader != null) _reader.Meter.Judging = value; } }

    /// <summary>Something else is drawn from now on: measure anew before saying <see cref="TooSlow"/> again.</summary>
    public void JudgeAgain()
    {
        _reader?.Resized();
        if (_showing) _visual?.SendHandlerMessage(Handler.Wake);
    }

    /// <summary>The screen pixels the control covers, and the screen's scale. Zero outside a window.</summary>
    public (int W, int H, double Scale) ScreenSize { get; private set; }

    /// <summary>The size of the picture drawn last.</summary>
    public PixelSize PictureSize => new(Volatile.Read(ref _pictureW), Volatile.Read(ref _pictureH));

    /// <summary>Pictures drawn since the last call.</summary>
    public int TakeCount() => Interlocked.Exchange(ref _taken, 0);

    // All raised on the UI thread.
    public event EventHandler? ScreenSizeChanged;
    /// <summary>The control appeared and there is no picture for it: the host should hand over the last one again.</summary>
    public event EventHandler? PictureWanted;
    /// <summary>One or more pictures were drawn.</summary>
    public event EventHandler? PictureShown;
    public event EventHandler? TooSlow;
    public event EventHandler? NoGraphics;

    // ── in and out of the window ────────────────────────────────────────

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top == null || ElementComposition.GetElementVisual(this) is not { } own) return;
        _top.ScalingChanged += OnMoved;
        _top.PropertyChanged += OnWindowChanged;
        LayoutUpdated += OnMoved;
        var reader = _reader = box.Open(rank);
        reader.Stop();   // until it shows
        reader.Meter.Judging = _judging;
        var visual = _visual = own.Compositor.CreateCustomVisual(new Handler(this, reader));
        reader.WakeRequested = () => Dispatcher.UIThread.Post(
            () => { if (_showing && _visual == visual) visual.SendHandlerMessage(Handler.Wake); }, DispatcherPriority.Send);
        visual.Size = new(Bounds.Width, Bounds.Height);
        ElementComposition.SetElementChildVisual(this, visual);
        Follow();
        Measure();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_top != null)
        {
            _top.ScalingChanged -= OnMoved;
            _top.PropertyChanged -= OnWindowChanged;
            LayoutUpdated -= OnMoved;
        }
        _top = null;
        _showing = false;
        _reader?.Stop();
        _reader = null;
        _visual?.SendHandlerMessage(Handler.Close);
        _visual = null;
        ElementComposition.SetElementChildVisual(this, null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty)
        {
            if (_visual != null) _visual.Size = new(Bounds.Width, Bounds.Height);
            Measure();
        }
        else if (change.Property == IsVisibleProperty) Follow();
    }

    private void OnWindowChanged(object? s, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty || e.Property == Window.WindowStateProperty) Follow();
    }

    private void Follow()
    {
        bool show = _visual != null && IsVisible && _top is { IsVisible: true } and not Window { WindowState: WindowState.Minimized };
        if (show == _showing || _reader == null) return;
        _showing = show;
        if (!show)
        {
            _reader.Stop();
            _visual?.SendHandlerMessage(Handler.Release);
            return;
        }
        _reader.Expect();
        _visual!.SendHandlerMessage(Handler.Wake);
        if (!box.HasPicture) PictureWanted?.Invoke(this, EventArgs.Empty);
    }

    // ── size ────────────────────────────────────────────────────────────

    // Also after every layout: the user interface scale changes how many screen pixels the same bounds cover.
    private void OnMoved(object? s, EventArgs e) => Measure();

    private void Measure()
    {
        if (_top == null || !(Bounds.Width > 0) || !(Bounds.Height > 0)) return;
        double screen = _top.RenderScaling;
        double ui = this.TransformToVisual(_top) is { M11: > 0 } m ? m.M11 : 1;
        var (w, h) = GpuSurfaceControl.ScreenPixels(Bounds.Size * ui, screen, OperatingSystem.IsMacOS());
        var now = (w, h, GpuSurfaceControl.PixelsPerUnit(screen, OperatingSystem.IsMacOS()));
        if (now == ScreenSize) return;
        ScreenSize = now;
        _reader?.Resized();
        ScreenSizeChanged?.Invoke(this, EventArgs.Empty);
    }

    // Render thread → UI thread, one message at a time.
    private void OnTaken(int w, int h)
    {
        Volatile.Write(ref _pictureW, w);
        Volatile.Write(ref _pictureH, h);
        Interlocked.Increment(ref _taken);
        if (PictureShown == null || Interlocked.Exchange(ref _told, 1) == 1) return;
        Dispatcher.UIThread.Post(() => { Volatile.Write(ref _told, 0); PictureShown?.Invoke(this, EventArgs.Empty); }, DispatcherPriority.Render);
    }

    private void OnTooSlow() => Dispatcher.UIThread.Post(() => TooSlow?.Invoke(this, EventArgs.Empty));
    private void OnNoGraphics() => Dispatcher.UIThread.Post(() => NoGraphics?.Invoke(this, EventArgs.Empty));

    /// <summary>Lives on Avalonia's render thread.</summary>
    private sealed class Handler(PictureView owner, PictureMailbox.Reader reader) : CompositionCustomVisualHandler
    {
        public static readonly object Wake = new(), Release = new(), Close = new();
        private SKImage? _image;
        private IntPtr _context;
        private bool _turning, _told;

        public override void OnMessage(object message)
        {
            if (message != Wake)
            {
                _image?.Dispose();
                _image = null;
                if (message == Close) reader.Close();   // now nothing draws from its picture any more
                return;
            }
            reader.Start();
            _told = false;
            Invalidate();   // a picture may wait already: not a turn later than need be
            if (_turning) return;
            _turning = true;
            RegisterForNextAnimationFrameUpdate();
        }

        public override void OnAnimationFrameUpdate()
        {
            var turn = reader.Next(Stopwatch.GetTimestamp());
            if (turn == PictureMailbox.Turn.Draw) Invalidate();
            if (!_told && reader.Meter is { Judging: true, TooSlow: true }) { _told = true; owner.OnTooSlow(); }
            _turning = turn != PictureMailbox.Turn.Stop;
            if (_turning) RegisterForNextAnimationFrameUpdate();
        }

        public override void OnRender(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } skia) { owner.OnNoGraphics(); return; }
            using var lease = skia.Lease();
            var gr = lease.GrContext;
            bool fresh = reader.Take();
            if (reader.Held is not { Width: > 0 } p) return;
            if (fresh) owner.OnTaken(p.Width, p.Height);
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
