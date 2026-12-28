// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1045 (GPU parity plan G0.5): --d3ddevicelossprobe. The D3D11 presenter
// recovers from a device loss instead of crashing or freezing. The host half
// (kernels re-attached on a new DeviceGeneration) is Server.Tests'
// S1045DeviceLossHostTests; this half needs a window and a D3D11 device, which the
// net10.0 test project cannot load.
//
// A hidden Win32 window carries a real DirectXRenderer; a FractalRenderHost on it
// builds a real MandelbrotGpuKernel through the bootstrap's factory. A device
// loss is injected where a real one surfaces (Present returns, Map and
// ResizeBuffers throw DXGI_ERROR_DEVICE_REMOVED; a real driver reset cannot be
// caused safely). Checked:
//   - each site: no exception, a new device (different native object),
//     DeviceGeneration + 1, the renderer presents / uploads / resizes again;
//   - the host rebuilds its kernel on the new device and a GPU frame from it
//     equals the frame before the loss, pixel for pixel;
//   - a failed recreate (driver still resetting) keeps the renderer lost and
//     silent, retries after the pause, and recovers;
//   - past the per-session cap the renderer stays lost without throwing and
//     says to restart.
//
// #2438: a window resized many times a second, wired as in the app (RendererFactory,
// then the host): every call that reaches the D3D11 presenter holds the host's lock.
//
// #2438: the D3D12 presenter (opt-in) on a visible window: its wait for the screen
// never gets stuck, it is resized on one thread while another draws, and a draw or
// a resize that fails leaves it able to draw the next frame.
//
// Exit 0 = pass or SKIP (no D3D11 hardware device / window); 1 = failure.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using FracturingFog.Abstractions;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.ViewState;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace FracturingFog
{
    internal static class D3DDeviceLossProbe
    {
        private const int W = 320, H = 240;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowExW(int exStyle, string className, string? windowName, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct Msg { public IntPtr Hwnd; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; }

        [DllImport("user32.dll")]
        private static extern bool PeekMessageW(out Msg msg, IntPtr hwnd, uint first, uint last, uint remove);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessageW(ref Msg msg);

        private const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
        private const uint WS_POPUP = 0x80000000, WS_VISIBLE = 0x10000000;

        private static bool s_ok = true;

        private static void Check(bool cond, string what)
        {
            Console.WriteLine($"  {(cond ? "ok  " : "FAIL")} {what}");
            if (!cond) s_ok = false;
        }

        // A recreate that fails while the driver is still resetting: a fresh
        // renderer on its own window (the first one used its recoveries).
        private static void RetryCase(uint[] frame)
        {
            IntPtr hwnd = CreateWindowExW(0, "STATIC", "ff-device-loss-probe-2", WS_POPUP, 0, 0, W, H,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            try
            {
                using var renderer = new DirectXRenderer(hwnd, W, H);
                renderer.UpdateTexture(frame, W, H);
                renderer.Render();
                renderer.SimulateRecreateFailures(2);
                renderer.SimulateDeviceLoss(DirectXRenderer.DeviceLossSite.Present);
                renderer.Render();
                Check(renderer.DeviceLost && renderer.DeviceGeneration == 0,
                    $"failed recreate: still lost, status \"{renderer.DeviceStatus}\"");
                renderer.Render(); renderer.UpdateTexture(frame, W, H); renderer.Resize(W + 4, H);
                Check(renderer.DeviceLost, "failed recreate: no retry before the pause, nothing thrown");
                renderer.ExpireRecreateDelay(); renderer.Render();
                Check(renderer.DeviceLost, "second recreate fails too");
                renderer.ExpireRecreateDelay(); renderer.Render();
                Check(!renderer.DeviceLost && renderer.DeviceGeneration == 1,
                    $"third attempt recovers (generation {renderer.DeviceGeneration}), status \"{renderer.DeviceStatus}\"");
                renderer.UpdateTexture(frame, W, H); renderer.Render(); renderer.Resize(W, H); renderer.Render();
                Check(!renderer.DeviceLost, "retried device presents, uploads and resizes");
            }
            catch (Exception ex) { Check(false, $"retry case threw {ex.GetType().Name}: {ex.Message}"); }
            finally { DestroyWindow(hwnd); }
        }

        // #2438 — a rebuilt device starts with Windows' own limit of three again.
        private static void CheckQueue(DirectXRenderer renderer, string what)
        {
            uint got = 0;
            if (renderer.TryGetD3D11(out var dev, out _))
                using (var dxgi = dev!.QueryInterface<Vortice.DXGI.IDXGIDevice1>()) got = dxgi.MaximumFrameLatency;
            Check(got == FrameQueue.Limit, $"{what}: at most {got} frame(s) wait for the screen (want {FrameQueue.Limit})");
        }

        // #2438 — the D3D12 presenter waits on its swap chain's handle once a frame. A wait too many
        // (a frame that is not presented, a resize that loses the flag) shows as a wait of a second.
        private static void D3D12QueueCase(uint[] frame)
        {
            IntPtr hwnd = CreateWindowExW(0, "STATIC", "ff-frame-queue-probe", WS_POPUP | WS_VISIBLE, 0, 0, W, H,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            string? adapter = Environment.GetEnvironmentVariable(D3DAdapters.EnvName);
            try
            {
                DirectX12Renderer renderer;
                try { renderer = new DirectX12Renderer(hwnd, W, H); }
                catch (Exception)
                {
                    // This card has no feature level 12.0: Windows' software adapter does.
                    Environment.SetEnvironmentVariable(D3DAdapters.EnvName, "Basic Render");
                    try { renderer = new DirectX12Renderer(hwnd, W, H); }
                    catch (Exception ex) { Console.WriteLine($"  skip D3D12: {ex.Message}"); return; }
                }
                using (renderer)
                {
                    double worst = 0;
                    void Draw(int n)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                            renderer.UpdateTexture(frame, W, H); renderer.Render();
                            worst = Math.Max(worst, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                        }
                    }
                    renderer.Render(); renderer.Render(); renderer.Render();   // no picture yet: nothing is presented
                    Draw(20);
                    renderer.Resize(W + 16, H); Draw(10);
                    renderer.Resize(W, H); Draw(10);
                    renderer.VSync = false; Draw(20);
                    renderer.VSync = true; Draw(10);
                    Check(!renderer.DeviceRemoved && worst < 700,
                        $"{renderer.RendererDescription}: 70 frames, two resizes, vsync off and on; longest frame {worst:F0} ms");
                    if (renderer.DeviceRemoved) return;
                    ResizeWhileDrawing(renderer, hwnd);
                    AfterFailures(renderer, frame);
                }
            }
            catch (Exception ex) { Check(false, $"D3D12 case threw {ex.GetType().Name}: {ex.Message}"); }
            finally { Environment.SetEnvironmentVariable(D3DAdapters.EnvName, adapter); DestroyWindow(hwnd); }
        }

        /// <summary>The window, as the app's GpuSurfaceControl shows it to the renderer.</summary>
        private sealed class ProbeSurface(IntPtr hwnd, int width, int height) : IGpuSurface
        {
            public GpuSurfaceKind Kind => GpuSurfaceKind.Win32Hwnd;
            public IntPtr Handle => hwnd;
            public int PixelWidth { get; private set; } = width;
            public int PixelHeight { get; private set; } = height;
            public double DpiScale => 1;
            public event EventHandler? Resized;
            public event EventHandler? HandleLost { add { } remove { } }
            public void SetSize(int w, int h) { PixelWidth = w; PixelHeight = h; Resized?.Invoke(this, EventArgs.Empty); }
        }

        /// <summary>Counts the calls that reach the presenter without the host's lock.</summary>
        private sealed class LockWatch(IFractalRenderer inner) : IFractalRenderer
        {
            public object? HostLock;
            public int Draws, Resizes, Unlocked;
            private void Note(ref int count)
            {
                Interlocked.Increment(ref count);
                if (HostLock != null && !Monitor.IsEntered(HostLock)) Interlocked.Increment(ref Unlocked);
            }
            public void UpdateTexture(uint[] colorBuffer, int width, int height) { Note(ref Draws); inner.UpdateTexture(colorBuffer, width, height); }
            public void Render() { Note(ref Draws); inner.Render(); }
            public void Resize(int width, int height) { Note(ref Resizes); inner.Resize(width, height); }
            public string RendererDescription => inner.RendererDescription;
            public bool VSync { get => inner.VSync; set => inner.VSync = value; }
            public int DeviceGeneration => inner.DeviceGeneration;
            public string? DeviceStatus => inner.DeviceStatus;
            public void Dispose() => inner.Dispose();
        }

        // #2438 — the D3D11 device context takes one thread at a time, and the host's lock is what
        // sees to that, for the presenter and the GPU kernels alike. Two threads in it seldom show
        // (a hang or a failed ResizeBuffers in about one run of six), so the lock itself is checked.
        private static void HostLockCase()
        {
            IntPtr hwnd = CreateWindowExW(0, "STATIC", "ff-host-lock-probe", WS_POPUP | WS_VISIBLE, 0, 0, W, H,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            var backend = RendererFactory.Win32HwndBackend;
            try
            {
                LockWatch? watch = null;
                RendererFactory.Win32HwndBackend = (h, w, ht, _) => watch = new LockWatch(new DirectXRenderer(h, w, ht));
                var surface = new ProbeSurface(hwnd, W, H);
                var renderer = RendererFactory.Create(surface);
                using var host = new FractalRenderHost(renderer, new FractalViewState(), W, H, ColorPalette.BuiltIns[0]);
                watch!.HostLock = typeof(FractalRenderHost).GetField("_d3dGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
                surface.Resized += (_, _) => host.Resize(surface.PixelWidth, surface.PixelHeight);
                var rnd = new Random(2438);
                var time = System.Diagnostics.Stopwatch.StartNew();
                while (time.ElapsedMilliseconds < 2000)
                {
                    while (PeekMessageW(out var msg, IntPtr.Zero, 0, 0, 1)) DispatchMessageW(ref msg);
                    int nw = rnd.Next(200, 800), nh = rnd.Next(150, 600);
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, nw, nh, SWP_NOZORDER | SWP_NOACTIVATE);
                    surface.SetSize(nw, nh);
                    Thread.Sleep(5);   // the frame that the resize asked for gets going
                }
                Check(watch.Unlocked == 0 && watch.Resizes > 20 && watch.Draws > 20,
                    $"D3D11 through the host: {watch.Resizes} resizes and {watch.Draws} draws, {watch.Unlocked} of them without the host's lock");
            }
            catch (Exception ex) { Check(false, $"D3D11 host case threw {ex.GetType().Name} 0x{ex.HResult:X8}: {ex.Message}"); }
            finally { RendererFactory.Win32HwndBackend = backend; DestroyWindow(hwnd); }
        }

        // #2438 — as in the app during a window edge drag, before RendererFactory stopped resizing: the
        // thread pool draws under the host's lock, and the UI thread resizes straight from the window's
        // event without that lock, and also under it (FractalRenderHost.ResizeLocked).
        private static void ResizeWhileDrawing(DirectX12Renderer renderer, IntPtr hwnd)
        {
            const int maxW = 800, maxH = 600;
            var picture = new uint[maxW * maxH];
            for (int i = 0; i < picture.Length; i++) picture[i] = 0xFF000000u | (uint)(i * 2654435761u >> 8);
            var hostLock = new object();
            Exception? error = null;
            string where = "";
            int w = W, h = H, draws = 0, resizes = 0;
            bool stop = false;
            void Try(string what, Action act)
            {
                try { act(); }
                catch (Exception ex) { if (Interlocked.CompareExchange(ref error, ex, null) == null) where = what; Volatile.Write(ref stop, true); }
            }

            var drawing = new Thread(() =>
            {
                while (!Volatile.Read(ref stop))
                    Try("draw", () => { lock (hostLock) { renderer.UpdateTexture(picture, Volatile.Read(ref w), Volatile.Read(ref h)); renderer.Render(); draws++; } });
            }) { IsBackground = true };
            drawing.Start();
            var rnd = new Random(2438);
            var time = System.Diagnostics.Stopwatch.StartNew();
            while (time.ElapsedMilliseconds < 2000 && !Volatile.Read(ref stop))
            {
                while (PeekMessageW(out var msg, IntPtr.Zero, 0, 0, 1)) DispatchMessageW(ref msg);
                int nw = rnd.Next(200, maxW), nh = rnd.Next(150, maxH);
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, nw, nh, SWP_NOZORDER | SWP_NOACTIVATE);
                Try("window's resize", () => renderer.Resize(nw, nh));
                resizes++;
                // Not every step: the drawing thread holds the host's lock nearly all the time, and a
                // resize that waits for it cannot meet a draw.
                if (resizes % 8 == 0)
                    Try("host's resize", () => { lock (hostLock) { renderer.Resize(nw, nh); renderer.Render(); } });
                Volatile.Write(ref w, nw); Volatile.Write(ref h, nh);
            }
            Volatile.Write(ref stop, true);
            drawing.Join();
            Check(error == null && !renderer.DeviceRemoved && draws > 10 && resizes > 10,
                $"resized {resizes} times on one thread while another drew {draws} frames"
                + (error != null ? $": {error.GetType().Name} 0x{error.HResult:X8} in the {where}" : renderer.DeviceRemoved ? ": device lost" : ""));
        }

        private static T Field<T>(DirectX12Renderer renderer, string name)
            => (T)typeof(DirectX12Renderer).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;

        // #2438 — a draw that fails half way must not leave the command list open (every later draw then
        // failed with E_FAIL), nor a resize that fails the back buffers disposed.
        private static void AfterFailures(DirectX12Renderer renderer, uint[] frame)
        {
            var swapChain = Field<IDXGISwapChain3>(renderer, "_swapChain");
            void Next(string what)
            {
                try
                {
                    uint shown = swapChain.LastPresentCount;
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    renderer.UpdateTexture(frame, W, H); renderer.Render(); renderer.Render();
                    double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                    shown = swapChain.LastPresentCount - shown;
                    Check(!renderer.DeviceRemoved && shown == 2 && ms < 700, $"{what}: {shown} of the next two frames shown, in {ms:F0} ms");
                }
                catch (Exception ex) { Check(false, $"{what}: the next frame threw {ex.GetType().Name} 0x{ex.HResult:X8}"); }
            }

            // No back buffers for one draw: it throws between the list's Reset and its Close.
            var targets = Field<ID3D12Resource[]>(renderer, "_renderTargets");
            var kept = (ID3D12Resource[])targets.Clone();
            Array.Clear(targets);
            bool threw = false;
            try { renderer.Render(); } catch (NullReferenceException) { threw = true; }
            kept.CopyTo(targets, 0);
            Check(threw, "a draw was made to fail");
            Next("after a failed draw");

            // Windows refuses to resize while someone holds a back buffer.
            bool refused = false;
            using (swapChain.GetBuffer<ID3D12Resource>(0))
                try { renderer.Resize(W + 32, H); } catch (SharpGenException) { refused = true; }
            Check(refused, "a resize was made to fail");
            Next("after a failed resize");
            try { renderer.Resize(W + 48, H); Next("after the resize that follows"); }
            catch (Exception ex) { Check(false, $"the resize after a failed one threw {ex.GetType().Name} 0x{ex.HResult:X8}"); }
        }

        public static int Run()
        {
            // The host notes a device loss for the next launch's safe mode (#1671): not in the user's folder.
            string temp = Path.Combine(Path.GetTempPath(), "FracturingFog.DeviceLossProbe", Guid.NewGuid().ToString("N"));
            AppDataPaths.SetProcessRootOverride(temp);
            try { return RunCases(); }
            finally { try { Directory.Delete(temp, recursive: true); } catch { } }
        }

        private static int RunCases()
        {
            IntPtr hwnd = CreateWindowExW(0, "STATIC", "ff-device-loss-probe", WS_POPUP, 0, 0, W, H,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
            {
                Console.WriteLine("d3ddevicelossprobe SKIP: no window.");
                return 0;
            }
            try
            {
                DirectXRenderer renderer;
                try { renderer = new DirectXRenderer(hwnd, W, H); }
                catch (Exception ex)
                {
                    Console.WriteLine($"d3ddevicelossprobe SKIP: no D3D11 device ({ex.Message}).");
                    return 0;
                }
                using var host = new FractalRenderHost(renderer, new FractalViewState(), W, H, ColorPalette.BuiltIns[0]);
                host.GpuKernelFactory = (r, gate) =>
                    r is DirectXRenderer dx && dx.TryGetD3D11(out var dev, out var ctx)
                        ? new MandelbrotGpuKernel(dev, ctx, gate) : null;
                host.UseGpuCompute = true;

                var calc = (MandelbrotCalculator)typeof(FractalRenderHost)
                    .GetField("_calculator", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
                calc.Resize(W, H);
                calc.CenterX = -0.5; calc.CenterY = 0; calc.Zoom = 1; calc.MaxIterations = 256;

                int[] Frame(out bool gpu)
                {
                    calc.Calculate();
                    gpu = calc.LastFrameUsedGpuCompute;
                    return (int[])calc.IterationBuffer.Clone();
                }

                var frame = new uint[W * H];
                for (int i = 0; i < frame.Length; i++) frame[i] = 0xFF000000u | (uint)(i * 2654435761u >> 8);

                Console.WriteLine($"d3ddevicelossprobe {W}x{H}");
                var before = Frame(out bool gpu0);
                Check(gpu0 && before.Distinct().Count() > 10, "GPU frame before the loss");
                renderer.UpdateTexture(frame, W, H);
                renderer.Render();
                Check(renderer.DeviceGeneration == 0 && !renderer.DeviceLost, "generation 0, not lost");
                CheckQueue(renderer, "first device");

                int gen = 0;
                foreach (var site in new[] { DirectXRenderer.DeviceLossSite.Present,
                                             DirectXRenderer.DeviceLossSite.Upload,
                                             DirectXRenderer.DeviceLossSite.Resize })
                {
                    renderer.TryGetD3D11(out var oldDev, out _);
                    IntPtr oldPtr = oldDev?.NativePointer ?? IntPtr.Zero;
                    var oldKernel = calc.GpuKernel;
                    renderer.SimulateDeviceLoss(site);
                    try
                    {
                        if (site == DirectXRenderer.DeviceLossSite.Present) renderer.Render();
                        else if (site == DirectXRenderer.DeviceLossSite.Upload) renderer.UpdateTexture(frame, W, H);
                        else renderer.Resize(W + 16 * (gen + 1), H);
                    }
                    catch (Exception ex) { Check(false, $"{site}: threw {ex.GetType().Name}: {ex.Message}"); }
                    gen++;
                    renderer.TryGetD3D11(out var newDev, out _);
                    Check(!renderer.DeviceLost && renderer.DeviceGeneration == gen && newDev != null && newDev.NativePointer != oldPtr,
                        $"{site}: device rebuilt (generation {renderer.DeviceGeneration}), status \"{renderer.DeviceStatus}\"");
                    CheckQueue(renderer, $"{site}");
                    try
                    {
                        renderer.UpdateTexture(frame, W, H);
                        renderer.Render();
                        renderer.Resize(W, H);
                        renderer.Render();
                        Check(!renderer.DeviceLost, $"{site}: presents, uploads and resizes on the new device");
                    }
                    catch (Exception ex) { Check(false, $"{site}: new device failed: {ex.Message}"); }

                    host.SyncGpuKernelsWithDevice();
                    var after = Frame(out bool gpu1);
                    Check(calc.GpuKernel != null && !ReferenceEquals(calc.GpuKernel, oldKernel),
                        $"{site}: host rebuilt the kernel");
                    Check(gpu1 && after.SequenceEqual(before),
                        $"{site}: GPU frame on the new device equals the frame before the loss");
                }

                // Past the cap (3 recoveries a session) the renderer stays lost.
                renderer.SimulateDeviceLoss(DirectXRenderer.DeviceLossSite.Present);
                try
                {
                    renderer.Render();
                    renderer.ExpireRecreateDelay();
                    renderer.Render(); renderer.UpdateTexture(frame, W, H); renderer.Resize(W + 8, H);
                    Check(renderer.DeviceLost && renderer.DeviceGeneration == gen
                          && renderer.DeviceStatus?.Contains("restart", StringComparison.Ordinal) == true,
                        $"past the cap: stays lost without throwing, status \"{renderer.DeviceStatus}\"");
                }
                catch (Exception ex) { Check(false, $"past the cap: threw {ex.Message}"); }

                RetryCase(frame);
                // On threads of their own: before #2438 a resize could also wait for ever.
                foreach (var (name, act) in new (string, Action)[] { ("D3D11 host", HostLockCase), ("D3D12", () => D3D12QueueCase(frame)) })
                {
                    var thread = new Thread(() => act()) { IsBackground = true };
                    thread.Start();
                    if (!thread.Join(30_000)) Check(false, $"the {name} case is stuck");
                }

                Console.WriteLine(s_ok ? "d3ddevicelossprobe OK" : "d3ddevicelossprobe FAIL");
                return s_ok ? 0 : 1;
            }
            finally
            {
                DestroyWindow(hwnd);
            }
        }
    }
}
