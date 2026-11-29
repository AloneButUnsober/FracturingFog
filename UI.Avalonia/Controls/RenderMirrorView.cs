// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2067: a second, Avalonia-drawn view of the live render for editor windows.
//
// The render window's surface is a native child window (GpuSurfaceControl),
// which Windows draws above every Avalonia pixel, so it cannot carry overlays
// and moving it between windows rebuilds the swap chain. Instead this control
// copies each frame that reaches the screen (IFractalRenderHost.FrameBufferChanged /
// FrameLanded + SnapshotPresentedFrame; the ASCII view and live recording use
// the same buffer-changed feed) into a
// WriteableBitmap. No second GPU device or swap chain; one BGRA copy per
// uploaded frame, skipped while the control is hidden. Overlays (pill bar,
// bottom strip, corner widgets) are ordinary controls on top.
// Spike: Docs/Technical/Docked-Render-Host-Spike-2067.md.
//
// Input: the same AvaloniaInputAdapter as the render window drives the shared
// IFractalInputController. The input area is sized to the fitted image, and the
// controller works in client-relative coordinates (PointerInput carries the
// client size), so drag / wheel / double-click map onto the same view.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

using FracturingFog.Input;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.Input;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Live mirror of the render, with overlay slots (#2067).</summary>
public sealed class RenderMirrorView : UserControl
{
    private readonly IFractalRenderHost _host;
    private readonly IFractalInputController? _input;
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Border _sponge = new() { Background = Brushes.Transparent, Focusable = true };
    private readonly Grid _fitted = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _top = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 0, 0) };
    private readonly ContentControl _bottom = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 10) };
    private readonly ContentControl _corner = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 10, 10) };
    private readonly TextBlock _empty = new()
    {
        Text = "Waiting for the first frame…", Foreground = new SolidColorBrush(Color.Parse("#9B9B9B")),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private WriteableBitmap? _bitmap;
    private byte[] _scratch = Array.Empty<byte>();
    private int _frameW, _frameH;
    private int _queued;
    private bool _dirty = true;
    private bool _attached;
    private IDisposable? _inputToken;
    private readonly Stopwatch _fpsClock = Stopwatch.StartNew();
    private int _framesThisSecond;

    /// <summary>Frames mirrored in the last second (for a stats corner).</summary>
    public int MirrorFps { get; private set; }

    /// <summary>Size of the frame being mirrored, in render pixels.</summary>
    public PixelSize FrameSize => new(_frameW, _frameH);

    /// <summary>Raised on the UI thread after a new frame is shown.</summary>
    public event EventHandler? FrameShown;

    public RenderMirrorView(IFractalRenderHost host, IFractalInputController? input)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _input = input;
        ClipToBounds = true;
        Background = new SolidColorBrush(Color.Parse("#0E0E0E"));

        _fitted.Children.Add(_image);
        _fitted.Children.Add(_sponge);
        var root = new Grid();
        root.Children.Add(_empty);
        root.Children.Add(_fitted);
        root.Children.Add(_top);
        root.Children.Add(_bottom);
        root.Children.Add(_corner);
        Content = root;
        SizeChanged += (_, _) => FitImage();
    }

    /// <summary>Overlay centred at the top of the viewport (preview target, toggles).</summary>
    public object? TopOverlay { get => _top.Content; set => _top.Content = value; }

    /// <summary>Overlay strip along the bottom (e.g. a timeline).</summary>
    public object? BottomOverlay { get => _bottom.Content; set => _bottom.Content = value; }

    /// <summary>Widget in the bottom-right corner (light compass, stats).</summary>
    public object? CornerOverlay { get => _corner.Content; set => _corner.Content = value; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_attached) return;
        _attached = true;
        _host.FrameBufferChanged += OnFrameBufferChanged;
        _host.FrameLanded += OnFrameBufferChanged;   // drag previews (no buffer-changed event)
        if (_input != null) _inputToken = AvaloniaInputAdapter.Attach(_sponge, _input);
        _dirty = true;
        Pump();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!_attached) return;
        _attached = false;
        _host.FrameBufferChanged -= OnFrameBufferChanged;
        _host.FrameLanded -= OnFrameBufferChanged;
        _inputToken?.Dispose();
        _inputToken = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Hidden while floating: frames only mark the view dirty; catch up on show.
        if (change.Property == IsVisibleProperty && IsVisible && _dirty) Pump();
    }

    // May run on a render thread: coalesce to one pending UI-thread copy.
    private void OnFrameBufferChanged(object? sender, EventArgs e)
    {
        _dirty = true;
        if (Interlocked.Exchange(ref _queued, 1) == 1) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _queued, 0);
            Pump();
        }, DispatcherPriority.Render);
    }

    private void Pump()
    {
        if (!_attached || !IsEffectivelyVisible || !_dirty) return;
        _dirty = false;
        uint[] frame;
        int w, h;
        try { frame = _host.SnapshotPresentedFrame(out w, out h); }
        catch { return; }
        if (w <= 0 || h <= 0 || frame.Length < w * h) return;
        Show(frame, w, h);
    }

    private void Show(uint[] frame, int w, int h)
    {
        if (_bitmap == null || _frameW != w || _frameH != h)
        {
            // Opaque: the swap chain ignores alpha, and interior-alpha frames
            // carry alpha 0 that a premultiplied bitmap would show as holes.
            _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            _frameW = w;
            _frameH = h;
            _image.Source = _bitmap;
            FitImage();
        }
        int bytes = w * h * 4;
        if (_scratch.Length < bytes) _scratch = new byte[bytes];
        Buffer.BlockCopy(frame, 0, _scratch, 0, bytes);
        using (var fb = _bitmap.Lock())
        {
            if (fb.RowBytes == w * 4) Marshal.Copy(_scratch, 0, fb.Address, bytes);
            else for (int y = 0; y < h; y++) Marshal.Copy(_scratch, y * w * 4, fb.Address + y * fb.RowBytes, w * 4);
        }
        _image.InvalidateVisual();
        _empty.IsVisible = false;

        _framesThisSecond++;
        if (_fpsClock.ElapsedMilliseconds >= 1000)
        {
            MirrorFps = _framesThisSecond;
            _framesThisSecond = 0;
            _fpsClock.Restart();
        }
        FrameShown?.Invoke(this, EventArgs.Empty);
    }

    // The image and its input area keep the render's aspect (letterboxed), so a
    // client-relative pointer position is the same point of the view.
    private void FitImage()
    {
        var (fw, fh) = DockedRenderLayout.Fit(Bounds.Width, Bounds.Height, _frameW, _frameH);
        if (fw <= 0 || fh <= 0) return;
        _fitted.Width = Math.Floor(fw);
        _fitted.Height = Math.Floor(fh);
    }
}
