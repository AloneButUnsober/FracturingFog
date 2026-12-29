// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2433: three ways to put a finished CPU frame on the screen.
//   native  today: a child window (GpuSurfaceControl) with FF's own DirectXRenderer
//   shared  a keyed-mutex texture that Avalonia imports (CompositionDrawingSurface)
//   upload  Avalonia's render thread uploads the frame itself (composition custom visual)
//   app     what the app uses since #2439: RenderSurfaceView behind SurfaceRenderer
// Present is called on a worker thread, as FractalRenderHost does, and returns when the next frame
// may start. API: Avalonia 12.2 documentation and the GpuInterop sample
// (Docs/Resources-Bibliography.md#avalonia-12x-docs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;
using Avalonia.Threading;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.Controls;
using SkiaSharp;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Format = Vortice.DXGI.Format;

namespace FracturingFog.Probes.RenderSurface;

internal interface IRoute : IDisposable
{
    string Name { get; }
    Control View { get; }
    Task Ready { get; }
    void Present(uint[] bgra, int w, int h);
}

internal sealed class NativeRoute : IRoute
{
    private readonly GpuSurfaceControl _host = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DirectXRenderer? _r;
    private readonly object _gate = new();
    private readonly int _queue;

    /// <summary>queue 0: as shipped (one frame waiting since #2438). 3: Windows' default, as shipped before.</summary>
    public NativeRoute(int queue = 0)
    {
        _queue = queue;
        _host.SurfaceReady += (_, _) =>
        {
            var s = _host.Surface!;
            void Fit()
            {
                double k = TopLevel.GetTopLevel(_host)?.RenderScaling ?? 1;
                int w = Math.Max(1, (int)Math.Round(_host.Bounds.Width * k)), h = Math.Max(1, (int)Math.Round(_host.Bounds.Height * k));
                lock (_gate)
                    if (_r == null) { if (w > 1 && h > 1) { _r = new DirectXRenderer(s.Handle, w, h); Limit(); _ready.TrySetResult(); } }
                    else _r.Resize(w, h);
            }
            s.Resized += (_, _) => Dispatcher.UIThread.Post(Fit);
            Dispatcher.UIThread.Post(Fit);
        };
    }

    private void Limit()
    {
        if (_queue == 0 || !_r!.TryGetD3D11(out var d, out _)) return;
        using var g = d.QueryInterface<IDXGIDevice1>();
        g.MaximumFrameLatency = (uint)_queue;
    }

    public string Name => _queue == 0 ? "native" : "native, queue " + _queue;
    public Control View => _host;
    public Task Ready => _ready.Task;
    public DirectXRenderer Renderer => _r!;

    [DllImport("user32.dll")] private static extern unsafe bool GetClientRect(IntPtr h, int* r);

    /// <summary>The size the shipped control reports (FF calculates that many pixels), and the real size of its window.</summary>
    public unsafe (int W, int H, int RealW, int RealH) Sizes()
    {
        int* r = stackalloc int[4]; GetClientRect(_host.Surface!.Handle, r);
        return (_host.Surface.PixelWidth, _host.Surface.PixelHeight, r[2], r[3]);
    }

    public void Present(uint[] bgra, int w, int h) { lock (_gate) { _r!.UpdateTexture(bgra, w, h); _r.Render(); } }

    public void Dispose() { lock (_gate) _r?.Dispose(); }
}

/// <summary>#2439: the shipped surface and the shipped renderer in front of it, wired as AvaloniaShellBootstrap does.</summary>
internal sealed class AppRoute : IRoute
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _gate = new();
    private SurfaceRenderer? _r;
    private uint[]? _last;
    private int _lw, _lh;
    public readonly RenderSurfaceView Surface = new();
    /// <summary>When DrawsPictures changed: Stopwatch time and the new value.</summary>
    public readonly List<(long At, bool Draws)> Changes = [];

    public AppRoute(RenderSurfaceChoice choice = RenderSurfaceChoice.Composition)
    {
        Surface.SurfaceReady += (_, _) =>
        {
            Surface.Use(new RenderSurfacePolicy(choice, offered: true));
            _r = new SurfaceRenderer(new DirectXRenderer(Surface.Handle, 1, 1), Surface);
            Surface.Resized += (_, _) => { lock (_gate) _r.Resize(Surface.PixelWidth, Surface.PixelHeight); _ready.TrySetResult(); };
            Surface.DrawsPicturesChanged += (_, _) =>
            {
                Changes.Add((Stopwatch.GetTimestamp(), Surface.DrawsPictures));
                lock (_gate) { if (_last != null) _r.UpdateTexture(_last, _lw, _lh); _r.Render(); }
            };
        };
    }

    public string Name => "app";
    public Control View => Surface;
    public Task Ready => _ready.Task;
    public SurfaceRenderer Renderer => _r!;
    public void Present(uint[] bgra, int w, int h) { lock (_gate) { (_last, _lw, _lh) = (bgra, w, h); _r!.UpdateTexture(bgra, w, h); _r.Render(); } }
    public void Dispose() { lock (_gate) _r?.Dispose(); }
}

/// <summary>A control that shows one CompositionDrawingSurface, or another one's.</summary>
internal sealed class SurfaceView : Control
{
    private readonly TaskCompletionSource<(CompositionDrawingSurface, ICompositionGpuInterop)> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CompositionDrawingSurface? _shared;
    public CompositionSurfaceVisual? Visual { get; private set; }

    public SurfaceView(CompositionDrawingSurface? shared = null) => _shared = shared;

    public Task<(CompositionDrawingSurface Surface, ICompositionGpuInterop Interop)> Ready => _ready.Task;

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        try
        {
            var c = ElementComposition.GetElementVisual(this)!.Compositor;
            var s = _shared ?? c.CreateDrawingSurface();
            Visual = c.CreateSurfaceVisual();
            Visual.Surface = s;
            Visual.Size = new(Bounds.Width, Bounds.Height);
            ElementComposition.SetElementChildVisual(this, Visual);
            var interop = await c.TryGetCompositionGpuInterop() ?? throw new NotSupportedException("no GPU interop on this backend");
            _ready.TrySetResult((s, interop));
        }
        catch (Exception ex) { _ready.TrySetException(ex); }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty && Visual != null) Visual.Size = new(Bounds.Width, Bounds.Height);
    }
}

/// <summary>One texture both devices see. Key 0: ours to write. Key 1: Avalonia's to read.</summary>
internal sealed class SharedImage : IDisposable
{
    public readonly ID3D11Texture2D Tex;
    public readonly IDXGIKeyedMutex Mutex;
    public readonly IntPtr Handle;
    public readonly bool Nt;
    public readonly int W, H;
    public ICompositionImportedGpuImage? Imported;
    public Task? Shown;

    public SharedImage(ID3D11Device dev, int w, int h, bool nt)
    {
        W = w; H = h; Nt = nt;
        Tex = dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1,
            BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, 1, 0,
            nt ? ResourceOptionFlags.SharedKeyedMutex | ResourceOptionFlags.SharedNTHandle : ResourceOptionFlags.SharedKeyedMutex));
        Mutex = Tex.QueryInterface<IDXGIKeyedMutex>();
        if (nt) { using var r1 = Tex.QueryInterface<IDXGIResource1>(); Handle = r1.CreateSharedHandle(null, Vortice.DXGI.SharedResourceFlags.Read | Vortice.DXGI.SharedResourceFlags.Write, null!); }
        else { using var r = Tex.QueryInterface<IDXGIResource>(); Handle = r.SharedHandle; }
    }

    /// <summary>UI thread.</summary>
    public ICompositionImportedGpuImage Import(ICompositionGpuInterop interop) => Imported ??= interop.ImportImage(
        new PlatformHandle(Handle, Nt ? KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureNtHandle : KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle),
        new PlatformGraphicsExternalImageProperties { Width = W, Height = H, Format = PlatformGraphicsExternalImageFormat.B8G8R8A8UNorm, TopLeftOrigin = true });

    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    public void Dispose()
    {
        Mutex.Dispose(); Tex.Dispose();
        if (Nt) CloseHandle(Handle);
    }
}

internal sealed class SharedRoute : IRoute
{
    private readonly SurfaceView _view = new();
    private readonly bool _nt, _opaque;
    private ID3D11Device? _dev;
    private ID3D11DeviceContext? _ctx;
    private ID3D11Texture2D? _upload;
    private ID3D11Query? _done;
    private int _uw, _uh, _next;
    private SharedImage[] _ring = [];
    private CompositionDrawingSurface? _surface;
    private ICompositionGpuInterop? _interop;

    public SharedRoute(bool nt = false, bool opaque = true) { _nt = nt; _opaque = opaque; Ready = Start(); }

    public string Name => "shared";
    public Control View => _view;
    public SurfaceView SurfaceView => _view;
    public Task Ready { get; }
    public ICompositionGpuInterop Interop => _interop!;
    public CompositionDrawingSurface Surface => _surface!;
    public ID3D11Device Device => _dev!;
    public ID3D11DeviceContext Context => _ctx!;
    /// <summary>Hand a frame over only when the GPU has finished it, so Avalonia never waits for it.</summary>
    public bool WaitForCopy { get; set; }
    /// <summary>Return when the frame before has landed, so one frame is prepared while one is shown.</summary>
    public bool Ahead { get; set; }
    private Task? _last;
    /// <summary>GPU work to queue before the copy.</summary>
    public Action? Before { get; set; }

    private async Task Start()
    {
        (_surface, _interop) = await _view.Ready;
        OpenDevice();
    }

    public void OpenDevice()
    {
        FracturingFog.Rendering.D3DAdapters.CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport, null, out _dev, out _ctx).CheckError();
        _done = _dev!.CreateQuery(new QueryDescription(QueryType.Event, QueryFlags.None));
    }

    /// <summary>Throw the device away with frames in flight, as a driver reset does, and make a new one.</summary>
    public void LoseDevice() { _last = null; CloseDevice(); OpenDevice(); }

    private void CloseDevice()
    {
        var old = _ring; _ring = []; _uw = _uh = 0;
        Dispatcher.UIThread.Post(() => { foreach (var i in old) _ = i.Imported?.DisposeAsync(); });
        foreach (var i in old) i.Dispose();
        _upload?.Dispose(); _upload = null; _done?.Dispose(); _ctx?.Dispose(); _dev?.Dispose();
    }

    private void Fit(int w, int h)
    {
        if (w == _uw && h == _uh) return;
        var old = _ring;
        if (old.Length > 0) Dispatcher.UIThread.Post(() => { foreach (var i in old) _ = i.Imported?.DisposeAsync(); });
        foreach (var i in old) i.Dispose();
        _upload?.Dispose();
        _upload = _dev!.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        _ring = [new(_dev!, w, h, _nt), new(_dev!, w, h, _nt), new(_dev!, w, h, _nt)];
        (_uw, _uh, _next) = (w, h, 0);
    }

    /// <summary>Time to get a frame onto the card, and from there to Avalonia's answer.</summary>
    public (double Copy, double Shown) Cost(uint[] px, int w, int h)
    {
        long t = Stopwatch.GetTimestamp(), mid = 0; bool wait = WaitForCopy; WaitForCopy = true;
        Handing = () => mid = Stopwatch.GetTimestamp();
        Present(px, w, h);
        long end = Stopwatch.GetTimestamp(); Handing = null; WaitForCopy = wait;
        return (Desktop.Ms(mid - t), Desktop.Ms(end - mid));
    }

    private Action? Handing;

    public unsafe void Present(uint[] bgra, int w, int h)
    {
        Fit(w, h);
        var img = _ring[_next]; _next = (_next + 1) % _ring.Length;
        var map = _ctx!.Map(_upload!, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        fixed (uint* src = bgra)
            for (int y = 0; y < h; y++) CopyRow(src + (long)y * w, (uint*)((byte*)map.DataPointer + (long)y * map.RowPitch), w, _opaque);
        _ctx.Unmap(_upload!, 0);
        img.Mutex.AcquireSync(0, 5000);
        Before?.Invoke();
        _ctx.CopyResource(img.Tex, _upload!);
        img.Mutex.ReleaseSync(1);
        if (WaitForCopy) { _ctx.End(_done!); while (!_ctx.IsDataAvailable(_done!)) Thread.Sleep(0); }
        else _ctx.Flush();
        Handing?.Invoke();
        var shown = Show(img);
        (Ahead ? _last : shown)?.GetAwaiter().GetResult();
        _last = shown;
    }

    public Task Show(SharedImage img) => img.Shown = Dispatcher.UIThread.InvokeAsync(() => _surface!.UpdateWithKeyedMutexAsync(img.Import(_interop!), 1, 0), DispatcherPriority.Send);

    /// <summary>Copy a row; optionally with alpha set to 255, which the native swap chain ignores and Avalonia does not.</summary>
    public static unsafe void CopyRow(uint* s, uint* d, int n, bool opaque)
    {
        if (!opaque) { Buffer.MemoryCopy(s, d, n * 4L, n * 4L); return; }
        int i = 0; var a = Vector256.Create(0xFF000000u);
        for (; i <= n - 8; i += 8) (Vector256.Load(s + i) | a).Store(d + i);
        for (; i < n; i++) d[i] = s[i] | 0xFF000000u;
    }

    public void Dispose() { CloseDevice(); Dispatcher.UIThread.Post(() => _surface?.Dispose()); }
}

internal sealed class UploadRoute : IRoute
{
    private sealed class Frame(uint[] px, int w, int h) { public readonly uint[] Px = px; public readonly int W = w, H = h; public readonly ManualResetEventSlim Taken = new(); }

    private sealed class Handler : CompositionCustomVisualHandler, IDisposable
    {
        private Frame? _new;
        private SKImage? _tex;
        public bool Smooth = true;
        public string? Error;
        /// <summary>Draw the same picture again on every turn, with nothing new.</summary>
        public volatile bool Redraw;
        /// <summary>Wait for the card after each step and note the time (only for the cost table).</summary>
        public bool Timed;
        public double UploadMs, DrawMs;

        public void Put(Frame f) => Interlocked.Exchange(ref _new, f)?.Taken.Set();
        public override void OnMessage(object message) { if (message is "stop") { _tex?.Dispose(); _tex = null; } else RegisterForNextAnimationFrameUpdate(); }
        public override void OnAnimationFrameUpdate() { if (Redraw || Volatile.Read(ref _new) != null) Invalidate(); RegisterForNextAnimationFrameUpdate(); }

        public override unsafe void OnRender(ImmediateDrawingContext ctx)
        {
            if (ctx.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature f) { Error = "no Skia lease"; return; }
            using var lease = f.Lease();
            if (Interlocked.Exchange(ref _new, null) is { } n)
            {
                fixed (uint* p = n.Px)
                {
                    using var ram = SKImage.FromPixels(new SKImageInfo(n.W, n.H, SKColorType.Bgra8888, SKAlphaType.Opaque), (IntPtr)p, n.W * 4);
                    var old = _tex;
                    long t = Stopwatch.GetTimestamp();
                    _tex = lease.GrContext != null ? ram.ToTextureImage(lease.GrContext) : ram.ToRasterImage(true);
                    if (Timed) lease.GrContext?.Flush(true, true);
                    UploadMs = Desktop.Ms(Stopwatch.GetTimestamp() - t);
                    old?.Dispose();
                }
                n.Taken.Set();
            }
            long t1 = Stopwatch.GetTimestamp();
            if (_tex != null)
                lease.SkCanvas.DrawImage(_tex, new SKRect(0, 0, _tex.Width, _tex.Height), new SKRect(0, 0, (float)EffectiveSize.X, (float)EffectiveSize.Y),
                    new SKSamplingOptions(Smooth ? SKFilterMode.Linear : SKFilterMode.Nearest));
            if (Timed) { lease.GrContext?.Flush(true, true); DrawMs = Desktop.Ms(Stopwatch.GetTimestamp() - t1); }
        }

        public void Dispose() { }
    }

    private sealed class HandlerView : Control
    {
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Handler _h;
        public CompositionCustomVisual? Visual;
        public HandlerView(Handler h) => _h = h;
        public Task Ready => _ready.Task;

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            var c = ElementComposition.GetElementVisual(this)!.Compositor;
            Visual = c.CreateCustomVisual(_h);
            Visual.Size = new(Bounds.Width, Bounds.Height);
            ElementComposition.SetElementChildVisual(this, Visual);
            Visual.SendHandlerMessage("start");
            _ready.TrySetResult();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == BoundsProperty && Visual != null) Visual.Size = new(Bounds.Width, Bounds.Height);
        }
    }

    private readonly Handler _h = new();
    private readonly HandlerView _view;
    public UploadRoute() => _view = new(_h);

    public string Name => "upload";
    public Control View => _view;
    public Task Ready => _view.Ready;

    public (double Upload, double Draw) Cost(uint[] px, int w, int h) { _h.Timed = true; Present(px, w, h); Thread.Sleep(80); _h.Timed = false; return (_h.UploadMs, _h.DrawMs); }

    /// <summary>Return when the frame before has been taken.</summary>
    public bool Ahead { get; set; }
    private Frame? _before;
    public bool Redraw { get => _h.Redraw; set => _h.Redraw = value; }
    private readonly uint[][] _own = [[], []];
    private int _turn;

    public unsafe void Present(uint[] bgra, int w, int h)
    {
        // A copy of our own with alpha 255: Skia uses the alpha even of a picture that is marked opaque.
        ref uint[] own = ref _own[_turn ^= 1];
        if (own.Length != w * h) own = new uint[w * h];
        fixed (uint* s = bgra, d = own) SharedRoute.CopyRow(s, d, w * h, true);
        var f = new Frame(own, w, h);
        _h.Put(f);
        if (Ahead) (f, _before) = (_before ?? f, f);
        if (f == _before) return;
        if (!f.Taken.Wait(5000)) throw new TimeoutException("the render thread never took the frame " + _h.Error);
    }

    public void Dispose() => Dispatcher.UIThread.Post(() => _view.Visual?.SendHandlerMessage("stop"));
}

/// <summary>Counts Avalonia's render-thread frames as a marker, so a stop of the UI shows on the desktop.</summary>
internal sealed class UiPulse : Control
{
    private CompositionCustomVisual? _v;
    /// <summary>Keep the marker's cells at 8 screen pixels.</summary>
    public void Scale(double k) => _v?.SendHandlerMessage(k);

    /// <summary>Render-thread frames so far, all windows.</summary>
    public static int Frames;

    private sealed class Handler : CompositionCustomVisualHandler
    {
        private int _n;
        private double _k = 1;
        public override void OnMessage(object message) { if (message is double k) _k = k; else RegisterForNextAnimationFrameUpdate(); }
        public override void OnAnimationFrameUpdate() { _n++; Interlocked.Increment(ref Frames); Invalidate(); RegisterForNextAnimationFrameUpdate(); }
        public override void OnRender(ImmediateDrawingContext c)
        {
            for (int i = 0; i < Marker.Cells; i++)
                c.FillRectangle(Marker.Bit(_n, i) ? Brushes.White.ToImmutable() as IImmutableBrush : Brushes.Black.ToImmutable() as IImmutableBrush, new Rect(i * Marker.Cell / _k, 0, Marker.Cell / _k, Marker.Rows / _k));
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        var c = ElementComposition.GetElementVisual(this)!.Compositor;
        var v = _v = c.CreateCustomVisual(new Handler());
        v.Size = new(Marker.Width, Marker.Rows);
        ElementComposition.SetElementChildVisual(this, v);
        v.SendHandlerMessage("start");
    }
}
