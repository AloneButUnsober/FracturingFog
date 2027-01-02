// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2067: another view of the live render, for editor windows. Since #2467 it takes the pictures from
// where the render window takes them (IFractalRenderHost.Pictures) and draws them with the same control
// (PictureView), so nothing is copied for it and nothing of it runs on the UI thread. Overlays (pill bar,
// bottom strip, corner widgets) are ordinary controls on top.
// Spikes: Docs/Technical/Docked-Render-Host-Spike-2067.md, Render-Surface-Spike.md.
//
// A docked view decides the size the render is calculated at (Decides, set by RenderStage): then the
// picture covers the whole view, one picture pixel to one screen pixel. Any other view (a small preview,
// a second docked editor) shows the picture fitted into it.
//
// Input: the same AvaloniaInputAdapter as the render window drives the shared IFractalInputController.
// The input area covers exactly the picture, and the controller works in client-relative coordinates
// (PointerInput carries the client size), so drag / wheel / double-click map onto the same view.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

using FracturingFog.Input;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.Input;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Live mirror of the render, with overlay slots (#2067).</summary>
public sealed class RenderMirrorView : UserControl
{
    private readonly IFractalRenderHost _host;
    private readonly IFractalInputController? _input;
    private readonly PictureView _picture;
    private readonly PictureMailbox? _ownBox;   // a host that has no mailbox: filled from its events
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
    private readonly ContentControl _topRight = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
    private readonly ContentControl _corner = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 10, 10) };
    private readonly TextBlock _empty = new()
    {
        Text = "Waiting for the first frame…", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#9B9B9B")),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private PixelSize _fittedTo;
    private bool _attached, _decides;
    private IDisposable? _inputToken;
    private readonly Stopwatch _fpsClock = Stopwatch.StartNew();
    private int _framesThisSecond;

    /// <summary>Frames drawn in the last second (for a stats corner).</summary>
    public int MirrorFps { get; private set; }

    /// <summary>Size of the frame on show, in render pixels.</summary>
    public PixelSize FrameSize => _picture.PictureSize;

    /// <summary>#2467 — the render is calculated at the size of this view. Set by RenderStage.</summary>
    public bool Decides
    {
        get => _decides;
        set
        {
            if (_decides == value) return;
            _decides = value;
            FitImage();
            UpdateLayout();
        }
    }

    /// <summary>The screen pixels the picture covers, and the screen's scale; zero before the view is laid out.</summary>
    public (int W, int H, double Scale) ScreenSize => _picture.ScreenSize;

    /// <summary><see cref="ScreenSize"/> changed. UI thread.</summary>
    public event EventHandler? ScreenSizeChanged;

    /// <summary>#2467 — a key pressed over the picture that its controller has no use for.</summary>
    public event EventHandler<global::Avalonia.Input.KeyEventArgs>? KeyLeftOver;

    /// <summary>Raised on the UI thread after a new frame is shown.</summary>
    public event EventHandler? FrameShown;

    /// <param name="rank">Whether the host waits for this view (<see cref="PictureMailbox.Rank"/>).</param>
    public RenderMirrorView(IFractalRenderHost host, IFractalInputController? input, PictureMailbox.Rank rank = PictureMailbox.Rank.Extra)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _input = input;
        _picture = new PictureView(host.Pictures ?? (_ownBox = new PictureMailbox()), rank);
        _picture.PictureShown += OnPictureShown;
        _picture.PictureWanted += (_, _) => { if (_ownBox != null) FillOwn(null, EventArgs.Empty); else _host.ShowLastPictureAgain(); };
        _picture.ScreenSizeChanged += (_, _) => ScreenSizeChanged?.Invoke(this, EventArgs.Empty);
        // On the parent: the controller listens on the sponge itself and has had its turn by then.
        _fitted.KeyDown += (_, e) => { if (!e.Handled) KeyLeftOver?.Invoke(this, e); };
        ClipToBounds = true;
        Background = new SolidColorBrush(Color.Parse("#0E0E0E"));
        UnitDragBehavior.SetKeepsRightDrag(this, true);   // #2468: orbit and zoom box, not the workspace

        _fitted.Children.Add(_picture);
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
        root.Children.Add(_topRight);
        root.Children.Add(_bottom);
        root.Children.Add(_corner);
        Content = root;
        SizeChanged += (_, _) => FitImage();
        _top.SizeChanged += OnOverlaySized;
        _topRight.SizeChanged += OnOverlaySized;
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

    /// <summary>Small widget in the top-right corner.</summary>
    public object? TopRightOverlay { get => _topRight.Content; set => _topRight.Content = value; }

    /// <summary>Overlay strip along the bottom (e.g. a timeline).</summary>
    public object? BottomOverlay { get => _bottom.Content; set => _bottom.Content = value; }

    /// <summary>Widget in the bottom-right corner (light compass, stats).</summary>
    public object? CornerOverlay { get => _corner.Content; set => _corner.Content = value; }

    /// <summary>#2068: a copy of the frame on show (for the A side of A | B compare), or null.</summary>
    public Bitmap? CaptureBitmap()
    {
        var px = _host.SnapshotPresentedFrame(out int w, out int h);
        if (w <= 0 || h <= 0 || px.Length < w * h) return null;
        // Opaque: interior-alpha frames carry alpha 0, which would show as holes.
        var copy = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var dst = copy.Lock();
        var ints = MemoryMarshal.Cast<uint, int>(px.AsSpan()).ToArray();
        for (int y = 0; y < h; y++) Marshal.Copy(ints, y * w, dst.Address + y * dst.RowBytes, w);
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
        if (_ownBox != null)
        {
            _host.FrameBufferChanged += FillOwn;
            _host.FrameLanded += FillOwn;   // drag previews (no buffer-changed event)
        }
        // The pointer in screen pixels, as over the render window; a right click without a drag keeps
        // Avalonia's menu, which this window has none of its own for.
        if (_input != null) _inputToken = AvaloniaInputAdapter.Attach(_sponge, _input, new SurfaceInput { Inspect = Inspect, OwnMenu = false });
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!_attached) return;
        _attached = false;
        _host.FrameBufferChanged -= FillOwn;
        _host.FrameLanded -= FillOwn;
        _inputToken?.Dispose();
        _inputToken = null;
    }

    // May run on a render thread.
    private void FillOwn(object? sender, EventArgs e)
    {
        if (_ownBox is not { Wanted: true }) return;
        var frame = _host.SnapshotPresentedFrame(out int w, out int h);
        if (w <= 0 || h <= 0 || frame.Length < w * h) return;
        lock (_ownBox) { _ownBox.Write(frame, w, h); _ownBox.Hand(pace: false); }
    }

    // The theme editor's Inspect: the colour under a click.
    private bool Inspect(int x, int y)
    {
        if (AvaloniaShell.InspectColourHook is not { } take) return false;
        var (w, h, _) = _picture.ScreenSize;
        return (_ownBox ?? _host.Pictures)!.TryPixel(x, y, w, h, out uint c) && take((byte)(c >> 16), (byte)(c >> 8), (byte)c);
    }

    private void OnPictureShown(object? sender, EventArgs e)
    {
        _empty.IsVisible = false;
        if (_picture.PictureSize != _fittedTo) FitImage();
        _framesThisSecond += _picture.TakeCount();
        if (_fpsClock.ElapsedMilliseconds >= 1000)
        {
            MirrorFps = _framesThisSecond;
            _framesThisSecond = 0;
            _fpsClock.Restart();
        }
        FrameShown?.Invoke(this, EventArgs.Empty);
    }

    private Control? _topRightTaken;

    /// <summary>Something the editor itself lays over the top right corner; <see cref="TopRightOverlay"/> goes
    /// under it.</summary>
    public Control? TopRightTaken
    {
        get => _topRightTaken;
        set
        {
            if (ReferenceEquals(_topRightTaken, value)) return;
            if (_topRightTaken != null) _topRightTaken.SizeChanged -= OnOverlaySized;
            _topRightTaken = value;
            if (value != null) value.SizeChanged += OnOverlaySized;
            PlaceTopRight();
        }
    }

    private void OnOverlaySized(object? s, SizeChangedEventArgs e) => PlaceTopRight();

    // Beside the pill bar where there is room, else under it.
    private void PlaceTopRight()
    {
        const double gap = 8, edge = 10;
        double above = _topRightTaken?.Bounds.Height ?? 0;
        if (above <= 0 && (Bounds.Width - _top.Bounds.Width) / 2 < _topRight.Bounds.Width + edge + gap) above = _top.Bounds.Height;
        _topRight.Margin = new Thickness(0, above > 0 ? edge + above + gap : edge, edge, 0);
    }

    // The view that decides the size is covered by the picture, which has its size or will have it in a
    // moment. In the others the picture and its input area keep the render's aspect (letterboxed), so a
    // client-relative pointer position is the same point of the view.
    private void FitImage()
    {
        _fittedTo = _picture.PictureSize;
        PlaceTopRight();
        var (fw, fh) = _decides ? (Bounds.Width, Bounds.Height) : DockedRenderLayout.Fit(Bounds.Width, Bounds.Height, _fittedTo.Width, _fittedTo.Height);
        if (fw <= 0 || fh <= 0) return;
        _fitted.Width = _decides ? fw : Math.Floor(fw);
        _fitted.Height = _decides ? fh : Math.Floor(fh);
    }
}
