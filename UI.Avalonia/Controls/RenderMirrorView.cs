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
    // #2068 A | B compare: the A image over the left part of the frame.
    private readonly Image _aImage = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, IsVisible = false };
    private readonly Border _divider = new() { Width = 2, Background = new SolidColorBrush(Color.Parse("#FFCC00")), HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false, IsHitTestVisible = false };
    private readonly Border _knob = new()
    {
        Width = 40, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(Color.Parse("#E0141414")),
        BorderBrush = new SolidColorBrush(Color.Parse("#FFCC00")), BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsVisible = false,
        Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.SizeWestEast),
        Child = new TextBlock { Text = "A | B", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#FFCC00")), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };
    private readonly Border _aLabel = CompareLabel("A · saved theme", HorizontalAlignment.Left);
    private readonly Border _bLabel = CompareLabel("B · your edit", HorizontalAlignment.Right);
    private double _split = 0.5;
    private bool _dragKnob;

    private static Border CompareLabel(string text, HorizontalAlignment h) => new()
    {
        Background = new SolidColorBrush(Color.Parse("#CC141414")), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 2),
        Margin = new Thickness(6), HorizontalAlignment = h, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false, IsHitTestVisible = false,
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#DCDCDC")) },
    };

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
        _fitted.Children.Add(_aImage);
        _fitted.Children.Add(_sponge);
        _fitted.Children.Add(_divider);
        _fitted.Children.Add(_aLabel);
        _fitted.Children.Add(_bLabel);
        _fitted.Children.Add(_knob);
        _knob.PointerPressed += (_, e) => { _dragKnob = true; e.Pointer.Capture(_knob); e.Handled = true; };
        _knob.PointerMoved += (_, e) =>
        {
            if (!_dragKnob || _fitted.Bounds.Width <= 0) return;
            _split = Math.Clamp(e.GetPosition(_fitted).X / _fitted.Bounds.Width, 0, 1);
            LayoutCompare();
        };
        _knob.PointerReleased += (_, e) => { _dragKnob = false; e.Pointer.Capture(null); };
        _fitted.SizeChanged += (_, _) => LayoutCompare();
        var root = new Grid();
        root.Children.Add(_empty);
        root.Children.Add(_fitted);
        root.Children.Add(_top);
        root.Children.Add(_bottom);
        root.Children.Add(_corner);
        Content = root;
        SizeChanged += (_, _) => FitImage();
    }

    private Control? _frameOverlay;

    /// <summary>#2078 — a control laid exactly over the mirrored frame (inside the
    /// letterbox), e.g. the Scene Editor's camera path and safe frame. It does not
    /// take pointer input: drags and wheel still reach the render.</summary>
    public Control? FrameOverlay
    {
        get => _frameOverlay;
        set
        {
            if (ReferenceEquals(_frameOverlay, value)) return;
            if (_frameOverlay != null) _fitted.Children.Remove(_frameOverlay);
            _frameOverlay = value;
            if (value != null)
            {
                value.IsHitTestVisible = false;
                _fitted.Children.Insert(_fitted.Children.IndexOf(_sponge) + 1, value);
            }
        }
    }

    /// <summary>Overlay centred at the top of the viewport (preview target, toggles).</summary>
    public object? TopOverlay { get => _top.Content; set => _top.Content = value; }

    /// <summary>Overlay strip along the bottom (e.g. a timeline).</summary>
    public object? BottomOverlay { get => _bottom.Content; set => _bottom.Content = value; }

    /// <summary>Widget in the bottom-right corner (light compass, stats).</summary>
    public object? CornerOverlay { get => _corner.Content; set => _corner.Content = value; }

    /// <summary>#2068: a copy of the frame on show (for the A side of A | B compare), or null.</summary>
    public Bitmap? CaptureBitmap()
    {
        if (_bitmap == null || _frameW <= 0) return null;
        var copy = new WriteableBitmap(new PixelSize(_frameW, _frameH), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var src = _bitmap.Lock())
        using (var dst = copy.Lock())
        {
            int rowBytes = _frameW * 4;
            var row = new byte[rowBytes];
            for (int y = 0; y < _frameH; y++)
            {
                Marshal.Copy(src.Address + y * src.RowBytes, row, 0, rowBytes);
                Marshal.Copy(row, 0, dst.Address + y * dst.RowBytes, rowBytes);
            }
        }
        return copy;
    }

    /// <summary>#2068: the A image for A | B compare (left of the divider). Null clears it.</summary>
    public Bitmap? CompareImage
    {
        get => _aImage.Source as Bitmap;
        set { _aImage.Source = value; LayoutCompare(); }
    }

    private bool _comparing;

    /// <summary>#2068: show A | B compare (needs <see cref="CompareImage"/>).</summary>
    public bool IsComparing
    {
        get => _comparing;
        set { _comparing = value; LayoutCompare(); }
    }

    /// <summary>Labels for the two sides.</summary>
    public void SetCompareLabels(string a, string b)
    {
        ((TextBlock)_aLabel.Child!).Text = a;
        ((TextBlock)_bLabel.Child!).Text = b;
    }

    private void LayoutCompare()
    {
        bool on = _comparing && _aImage.Source != null;
        _aImage.IsVisible = _divider.IsVisible = _knob.IsVisible = _aLabel.IsVisible = _bLabel.IsVisible = on;
        if (!on) return;
        double w = _fitted.Bounds.Width, h = _fitted.Bounds.Height;
        double x = Math.Round(w * _split);
        _aImage.Clip = new RectangleGeometry(new Rect(0, 0, x, h));
        _divider.Margin = new Thickness(x - 1, 0, 0, 0);
        _knob.Margin = new Thickness(x - _knob.Width / 2, 0, 0, 0);
    }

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
