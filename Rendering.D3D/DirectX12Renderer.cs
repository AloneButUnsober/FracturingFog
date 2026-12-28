// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// DirectX12Renderer.cs  — Vortice.DirectX 3.8.3
//
// Full-screen textured quad renderer using D3D12.
// Mirrors the visual output of DirectXRenderer (D3D11) exactly.
//
// Design overview
// ───────────────
//   • Double-buffered FlipDiscard swap chain (FrameCount = 2).
//   • One committed DEFAULT-heap texture for the fractal image.
//   • One committed UPLOAD-heap buffer used to transfer CPU pixels to the
//     texture each time UpdateTexture() is called.
//   • A single root signature with one descriptor table (SRV slot 0) and
//     one static linear-clamp sampler.
//   • HLSL is the same full-screen-triangle shader as the D3D11 version.
//   • Synchronisation uses one ID3D12Fence per frame slot.
//
// Thread safety
//   Every public method may be called from any thread.  UpdateTexture() just
//   stores the buffer and marks a dirty flag; the actual GPU upload happens at
//   the beginning of Render() on whatever thread calls it.  Render(), Resize()
//   and Dispose() take turns (_drawGate): the render host has a lock of its
//   own, but RendererFactory calls Dispose() straight from the window's event,
//   on the UI thread, without it, and used to call Resize() that way (#2438).

using SharpGen.Runtime;
using System;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;
using Vortice.DXGI;
using Vortice.Mathematics;
using static Vortice.Direct3D12.D3D12;
using static Vortice.DXGI.DXGI;

namespace FracturingFog;

/// <summary>
/// DirectX 12 renderer implementing IFractalRenderer.
/// Preferred over DirectXRenderer when the GPU supports Feature Level 12.0+.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DirectX12Renderer : IFractalRenderer
{
    // ── Constants ─────────────────────────────────────────────────────────────
    private const int FrameCount = 2;
    private const Format TexFormat = Format.B8G8R8A8_UNorm;
    private const int D3D12TexAlign = 512;  // D3D12_TEXTURE_DATA_PLACEMENT_ALIGNMENT
    private const int D3D12RowAlign = 256;  // D3D12_TEXTURE_DATA_PITCH_ALIGNMENT

    // ── Device / queue / swap chain ───────────────────────────────────────────
    private ID3D12Device2 _device = null!;
    private ID3D12CommandQueue _cmdQueue = null!;
    private IDXGISwapChain3 _swapChain = null!;

    // ── Per-frame command recording ───────────────────────────────────────────
    private ID3D12CommandAllocator[] _allocators = null!;
    private ID3D12GraphicsCommandList _cmdList = null!;

    // ── Render targets ────────────────────────────────────────────────────────
    private ID3D12DescriptorHeap _rtvHeap = null!;
    private ID3D12Resource[] _renderTargets = [];   // empty while there are none (a resize that failed)
    private int _rtvDescSize;

    // ── Texture / SRV ─────────────────────────────────────────────────────────
    private ID3D12Resource? _texture;
    private ID3D12Resource? _uploadBuf;
    private ID3D12DescriptorHeap _srvHeap = null!;

    // ── Pipeline ──────────────────────────────────────────────────────────────
    private ID3D12RootSignature _rootSig = null!;
    private ID3D12PipelineState _pso = null!;

    // ── Synchronisation ───────────────────────────────────────────────────────
    private ID3D12Fence _fence = null!;
    private ulong[] _fenceValues = null!;
    private IntPtr _fenceEvent;

    // ── State ─────────────────────────────────────────────────────────────────
    private int _width, _height;
    private int _frameIndex;
    private volatile bool _disposed;

    // #2438: one draw, resize or dispose at a time (see "Thread safety" above). Without it a window
    // edge drag resized the swap chain in the middle of a frame drawn on another thread: that draw
    // found no back buffer, or an allocator in use, and the app ended.
    private readonly object _drawGate = new();

    // #375: device-removed / TDR guard. On DXGI_ERROR_DEVICE_REMOVED the whole
    // D3D12 device is dead — every subsequent submit / present / resize throws
    // the same HRESULT, and letting it escape unhandled took the process down
    // (crash on pan or maximise, reliably on some GPUs and under RDP). Once we
    // see it we latch this flag, log the removed reason once, and turn Render /
    // Resize / UpdateTexture into no-ops so the app keeps running (frozen last
    // frame) instead of crashing. Recovery today = relaunch; DX11 is the default
    // backend and DX12 is opt-in (--renderer dx12), so a lost device no longer
    // bricks the session.
    private volatile bool _deviceRemoved;

    // Pending CPU→GPU upload (set by UpdateTexture, consumed by Render).
    // _pendingPixels always points at a buffer this renderer OWNS (a snapshot
    // taken in UpdateTexture), never the caller's array — see the issue #25
    // note there. _freeBuf is a single recycled spare so the snapshot copy
    // reuses one allocation across frames instead of churning the GC.
    private readonly object _pendingLock = new();
    private uint[]? _pendingPixels;
    private uint[]? _freeBuf;
    private int _pendingW, _pendingH;
    private bool _pendingDirty;

    // ── IFractalRenderer ──────────────────────────────────────────────────────
    public string RendererDescription => _adapterName.Length == 0 ? "DirectX 12" : $"DirectX 12 ({_adapterName})";   // #2196
    private string _adapterName = "";

    /// <summary>#375 — true once the D3D12 device was lost (TDR /
    /// DXGI_ERROR_DEVICE_REMOVED). The renderer then stops presenting instead of
    /// throwing; a host that wants live recovery can observe this and swap in a
    /// fresh renderer (the DX11 backend is the stable default).</summary>
    public bool DeviceRemoved => _deviceRemoved;

    /// <inheritdoc/>
    public bool VSync { get; set; } = true;

    // ── Availability probe ────────────────────────────────────────────────────

    /// <summary>Returns true when D3D12 Feature Level 12.0 is available.</summary>
    public static bool IsAvailable()
    {
        try
        {
            var hr = D3D12CreateDevice(null, FeatureLevel.Level_12_0,
                out ID3D12Device? d);
            d?.Dispose();
            return hr.Success;
        }
        catch { return false; }
    }

    // ── Construction ──────────────────────────────────────────────────────────

    public DirectX12Renderer(IntPtr hwnd, int width, int height)
    {
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);

        CreateDevice();
        CreateCommandInfrastructure();
        CreateSwapChain(hwnd);
        CreateRtvHeap();
        CreateRenderTargetViews();
        CreateSrvHeap();
        CreatePipelineState();
        CreateFence();
    }

    // ── Init helpers ──────────────────────────────────────────────────────────

    private void CreateDevice()
    {
#if DEBUG
        if (D3D12GetDebugInterface(out ID3D12Debug? dbg).Success && dbg != null)
        { dbg.EnableDebugLayer(); dbg.Dispose(); }
#endif
        // #2196 — the same adapter as the D3D11 devices (high-performance GPU, FF_GPU_ADAPTER
        // overrides); the default adapter when that one cannot make a 12.0 device.
        ID3D12Device2? dev = null;
        using (var adapter = FracturingFog.Rendering.D3DAdapters.AdapterForD3D12())
        {
            if (adapter != null && D3D12CreateDevice(adapter, FeatureLevel.Level_12_0, out ID3D12Device2? onAdapter).Success)
                dev = onAdapter;
        }
        if (dev == null) D3D12CreateDevice(null, FeatureLevel.Level_12_0, out dev).CheckError();
        _device = dev!;
        _adapterName = FracturingFog.Render.GpuAdapterChoice.ShortName(FracturingFog.Rendering.D3DAdapters.NameForLuid(_device.AdapterLuid));
    }

    private void CreateCommandInfrastructure()
    {
        _cmdQueue = _device.CreateCommandQueue(
            new CommandQueueDescription(CommandListType.Direct, flags: CommandQueueFlags.DisableGpuTimeout));

        _allocators = new ID3D12CommandAllocator[FrameCount];
        for (int i = 0; i < FrameCount; i++)
            _allocators[i] = _device.CreateCommandAllocator(CommandListType.Direct);

        _cmdList = _device.CreateCommandList<ID3D12GraphicsCommandList>(
            CommandListType.Direct, _allocators[0]);
        _cmdList.Close();
    }

    // #2438: D3D12 limits the waiting frames through the swap chain, and only when it was made with
    // this flag (every ResizeBuffers has to repeat it). Present then no longer waits: the renderer
    // waits on the handle before each frame.
    private const SwapChainFlags SwapFlags = SwapChainFlags.FrameLatencyWaitableObject;
    private const uint FrameSlotTimeoutMs = 1000;
    private IntPtr _frameSlot;
    private bool _slotTaken;   // waited for, and nothing presented since (the draw failed)

    private void CreateSwapChain(IntPtr hwnd)
    {
        using var factory = CreateDXGIFactory2<IDXGIFactory4>(false);

        var desc = new SwapChainDescription1
        {
            Width = (uint)_width,
            Height = (uint)_height,
            Format = TexFormat,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = (uint)FrameCount,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = AlphaMode.Unspecified,
            Flags = SwapFlags,
        };

        using var sc1 = factory.CreateSwapChainForHwnd(_cmdQueue, hwnd, desc);
        _swapChain = sc1.QueryInterface<IDXGISwapChain3>();
        _swapChain.MaximumFrameLatency = FracturingFog.Rendering.FrameQueue.Limit;
        _frameSlot = _swapChain.FrameLatencyWaitableObject;
        _frameIndex = (int)_swapChain.CurrentBackBufferIndex;
        factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter);
    }

    private void CreateRtvHeap()
    {
        _rtvHeap = _device.CreateDescriptorHeap(new DescriptorHeapDescription
        {
            Type = DescriptorHeapType.RenderTargetView,
            DescriptorCount = (uint)FrameCount,
        });
        _rtvDescSize = (int)_device.GetDescriptorHandleIncrementSize(
            DescriptorHeapType.RenderTargetView);
    }

    private void CreateRenderTargetViews()
    {
        var targets = new ID3D12Resource[FrameCount];
        try
        {
            var handle = _rtvHeap.GetCPUDescriptorHandleForHeapStart();
            for (uint i = 0; i < FrameCount; i++)
            {
                targets[i] = _swapChain.GetBuffer<ID3D12Resource>(i);
                _device.CreateRenderTargetView(targets[i], null, handle);
                handle.Ptr += (nuint)_rtvDescSize;
            }
        }
        catch
        {
            foreach (var rt in targets) rt?.Dispose();
            throw;
        }
        _renderTargets = targets;   // both or none
    }

    private void ReleaseRenderTargets()
    {
        var targets = _renderTargets;
        _renderTargets = [];
        foreach (var rt in targets) rt.Dispose();
    }

    private void CreateSrvHeap()
    {
        _srvHeap = _device.CreateDescriptorHeap(new DescriptorHeapDescription
        {
            Type = DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView,
            DescriptorCount = 1,
            Flags = DescriptorHeapFlags.ShaderVisible,
        });
    }

    private void CreatePipelineState()
    {
        // ── Root signature: one SRV descriptor table + one static sampler ─────
        var range = new DescriptorRange1(DescriptorRangeType.ShaderResourceView, 1, 0);
        var param = new RootParameter1(
            new RootDescriptorTable1(range),
            ShaderVisibility.Pixel);

        var staticSampler = new StaticSamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            ShaderRegister = 0,
            RegisterSpace = 0,
            ShaderVisibility = ShaderVisibility.Pixel,
        };

        var rootDesc = new VersionedRootSignatureDescription(
            new RootSignatureDescription1(
                RootSignatureFlags.AllowInputAssemblerInputLayout,
                new[] { param },
                new[] { staticSampler }));

        //_device.SerializeRootSignature(rootDesc, out Blob? rsBlob, out Blob? errBlob).CheckError();
        D3D12.D3D12SerializeVersionedRootSignature(rootDesc, out Blob? rsBlob);
        _rootSig = _device.CreateRootSignature(rsBlob);
        rsBlob?.Dispose();

        // ── HLSL — identical full-screen triangle to the D3D11 version ─────────
        const string hlsl = @"
Texture2D<float4>  g_Tex  : register(t0);
SamplerState       g_Samp : register(s0);
struct VSOut { float4 Pos : SV_Position; float2 UV : TEXCOORD0; };
VSOut VS(uint vid : SV_VertexID)
{
    float2 uv = float2((vid << 1) & 2, vid & 2);
    VSOut o;
    o.Pos = float4(uv.x * 2.0f - 1.0f, 1.0f - uv.y * 2.0f, 0.0f, 1.0f);
    o.UV  = uv;
    return o;
}
float4 PS(VSOut i) : SV_Target { return g_Tex.Sample(g_Samp, i.UV); }";

        Vortice.D3DCompiler.Compiler.CreateBlob(SharpGen.Runtime.PointerUSize.Zero, out Blob? vsBlob); //, out psBlob);
        Vortice.D3DCompiler.Compiler.CreateBlob(SharpGen.Runtime.PointerUSize.Zero, out Blob? vsErr);
        try
        {
            Vortice.D3DCompiler.Compiler.Compile(hlsl, "VS","", "vs_5_0", out vsBlob, out vsErr).CheckError();
        }
        catch (Exception)
        {
            if (vsErr != null)
            {
                throw new Exception(vsErr != null ? vsErr.AsString() : "Unknown error during vertex shader compilation.");
            }
        }
        finally
        {
            vsErr?.Dispose();
        }

        Vortice.D3DCompiler.Compiler.CreateBlob(SharpGen.Runtime.PointerUSize.Zero, out Blob? psBlob);
        Vortice.D3DCompiler.Compiler.CreateBlob(SharpGen.Runtime.PointerUSize.Zero, out Blob? psErr);
        try
        {
            Vortice.D3DCompiler.Compiler.Compile(hlsl, "PS", "", "ps_5_0", out psBlob, out psErr).CheckError();
        }
        catch (Exception)
        {
            if (psErr != null)
            {
                throw new Exception(psErr != null ? psErr.AsString() : "Unknown error during vertex shader compilation.");
            }
        }
        finally
        {
            psErr?.Dispose();
        }

        if (vsBlob == null || psBlob == null)
            throw new InvalidOperationException("D3D12 shader compilation failed.");

        ShaderBytecode vsBytecode = new ShaderBytecode(vsBlob.AsBytes());
        ReadOnlyMemory<byte> psBytes = psBlob.AsBytes();
        ShaderBytecode errBytecode = new ShaderBytecode(psBlob.AsBytes());
        ReadOnlyMemory<byte> vsBytes = vsBlob.AsBytes();

        _pso = _device.CreateGraphicsPipelineState(new GraphicsPipelineStateDescription
        {
            RootSignature = _rootSig,
            VertexShader = vsBytes,
            PixelShader = psBytes,
            PrimitiveTopologyType = PrimitiveTopologyType.Triangle,
            RenderTargetFormats = new[] { TexFormat },
            SampleDescription = new SampleDescription(1, 0),
            RasterizerState = RasterizerDescription.CullNone,
            BlendState = BlendDescription.Opaque,
            DepthStencilState = DepthStencilDescription.None,
        });
        vsBlob.Dispose();
        psBlob.Dispose();
    }

    private void CreateFence()
    {
        _fenceValues = new ulong[FrameCount];
        _fence = _device.CreateFence(0);
        _fenceEvent = CreateEventW(IntPtr.Zero, false, false, null);
    }

    // ── UpdateTexture (thread-safe) ───────────────────────────────────────────

    public void UpdateTexture(uint[] colorBuffer, int width, int height)
    {
        if (_disposed || _deviceRemoved) return;
        int n = width * height;
        if (n <= 0 || colorBuffer.Length < n) return;

        // Snapshot the caller's pixels into a buffer WE own before returning.
        // The actual GPU upload is deferred to the render thread
        // (FlushPendingUpload), which copies row-by-row. The transition paths
        // (slideshow / video cross-fade) reuse a single array across steps and
        // overwrite it between presents on another thread; without this
        // snapshot the deferred row copy could read a half-overwritten array →
        // a torn frame with a horizontal seam (issue #25 — horizontal banding,
        // worse on slow hardware because the render thread lags further behind).
        //
        // SPSC hand-off: pull the spare buffer under the lock, fill it OUTSIDE
        // the lock (we hold it exclusively — it is neither pending nor in
        // flush), then publish it as the new pending frame.
        uint[]? buf;
        lock (_pendingLock)
        {
            buf = _freeBuf;
            _freeBuf = null;
        }
        if (buf == null || buf.Length < n)
            buf = new uint[n];
        Array.Copy(colorBuffer, buf, n);

        lock (_pendingLock)
        {
            // A prior frame that Render never consumed can be recycled rather
            // than dropped to the GC.
            if (_pendingPixels != null)
                _freeBuf ??= _pendingPixels;
            _pendingPixels = buf;
            _pendingW = width;
            _pendingH = height;
            _pendingDirty = true;
        }
    }

    // ── Device-removed / TDR handling (#375) ───────────────────────────────────

    // DXGI_ERROR_DEVICE_REMOVED / DXGI_ERROR_DEVICE_RESET HRESULTs.
    private const int DXGI_ERROR_DEVICE_REMOVED = unchecked((int)0x887A0005);
    private const int DXGI_ERROR_DEVICE_RESET   = unchecked((int)0x887A0007);

    /// <summary>
    /// Decide whether a SharpGen failure is a lost device and, if so, latch
    /// <see cref="_deviceRemoved"/> and log the removed reason once. The
    /// authoritative signal is <c>ID3D12Device.DeviceRemovedReason</c> (a failing
    /// reason means the device is gone regardless of which call surfaced it); the
    /// HRESULT is a secondary check. Returns false for a genuine non-device error
    /// so the caller can rethrow it as the bug it is.
    /// </summary>
    private bool HandleIfDeviceRemoved(SharpGenException ex, string where)
    {
        Result reason = Result.Ok;
        bool queryFailed = false;
        try { reason = _device.DeviceRemovedReason; }
        catch { queryFailed = true; }   // device object itself unusable → treat as removed

        bool removed = queryFailed
            || reason.Failure
            || ex.HResult == DXGI_ERROR_DEVICE_REMOVED
            || ex.HResult == DXGI_ERROR_DEVICE_RESET;
        if (!removed) return false;

        if (!_deviceRemoved)
        {
            _deviceRemoved = true;
            string msg =
                $"D3D12 device lost in {where} (HRESULT 0x{ex.HResult:X8}, reason 0x{reason.Code:X8}). " +
                "Rendering halted to avoid a crash — restart the app. DX11 is the default backend; " +
                "opt back into D3D12 with --renderer dx12.";
            System.Diagnostics.Debug.WriteLine("[DirectX12Renderer] " + msg);
            try { Console.Error.WriteLine(msg); } catch { /* no console */ }
        }
        return true;
    }

    // ── Render ────────────────────────────────────────────────────────────────

    public void Render()
    {
        lock (_drawGate)
        {
            if (_disposed || _deviceRemoved) return;
            try
            {
                RenderCore();
            }
            catch (SharpGenException ex)
            {
                // A lost device fails soft (stop presenting); anything else is a real
                // bug and still throws.
                if (!HandleIfDeviceRemoved(ex, "Render")) throw;
            }
            finally { AbandonList(); }
        }
    }

    // ── Command list ──────────────────────────────────────────────────────────

    // #2438: a list left open by a failed draw keeps its allocator in use, and every later draw then
    // fails in Reset (E_FAIL). So the list is closed whatever happens between Begin and Submit.
    private bool _listOpen;

    private void BeginList(ID3D12PipelineState? pso)
    {
        _allocators[_frameIndex].Reset();
        _cmdList.Reset(_allocators[_frameIndex], pso);
        _listOpen = true;
    }

    private void SubmitList()
    {
        _listOpen = false;
        _cmdList.Close();
        _cmdQueue.ExecuteCommandList(_cmdList);
    }

    private void AbandonList()
    {
        if (!_listOpen) return;
        _listOpen = false;
        try { _cmdList.Close(); }
        catch (SharpGenException) { /* it reports the error of the draw that failed; the list is closed */ }
    }

    private void RenderCore()
    {
        // Upload any pending CPU texture before drawing.
        FlushPendingUpload();
        if (_deviceRemoved) return;   // upload latched a lost device

        if (_texture == null || _renderTargets.Length == 0) return;

        // #2438: until the screen has room for a frame. One wait per Present, so not before the
        // returns above, nor again after a draw that failed; the limit in time keeps a stuck display
        // from hanging the app.
        if (_frameSlot != IntPtr.Zero && !_slotTaken) WaitForSingleObject(_frameSlot, FrameSlotTimeoutMs);
        _slotTaken = true;

        _frameIndex = (int)_swapChain.CurrentBackBufferIndex;
        WaitForFrame(_frameIndex);

        BeginList(_pso);

        // Transition back buffer: Present → RenderTarget
        _cmdList.ResourceBarrierTransition(
            _renderTargets[_frameIndex],
            ResourceStates.Present,
            ResourceStates.RenderTarget);

        var rtvHandle = _rtvHeap.GetCPUDescriptorHandleForHeapStart();
        rtvHandle.Ptr += (nuint)(_frameIndex * _rtvDescSize);

        _cmdList.OMSetRenderTargets(rtvHandle);
        _cmdList.ClearRenderTargetView(rtvHandle,
            new Vortice.Mathematics.Color4(0f, 0f, 0f, 1f));

        _cmdList.SetGraphicsRootSignature(_rootSig);
        _cmdList.SetDescriptorHeaps(_srvHeap);
        _cmdList.SetGraphicsRootDescriptorTable(0,
            _srvHeap.GetGPUDescriptorHandleForHeapStart());

        _cmdList.RSSetViewport(new Viewport(0f, 0f, _width, _height, 0f, 1f));
        _cmdList.RSSetScissorRect(new RectI(0, 0, _width, _height));
        _cmdList.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _cmdList.DrawInstanced(3, 1, 0, 0);

        // Transition back buffer: RenderTarget → Present
        _cmdList.ResourceBarrierTransition(
            _renderTargets[_frameIndex],
            ResourceStates.RenderTarget,
            ResourceStates.Present);

        SubmitList();
        _swapChain.Present(VSync ? 1u : 0u, PresentFlags.None);
        _slotTaken = false;
        SignalFrame(_frameIndex);
    }

    // ── Pending upload ────────────────────────────────────────────────────────

    private unsafe void FlushPendingUpload()
    {
        uint[]? pixels;
        int pw, ph;
        lock (_pendingLock)
        {
            if (!_pendingDirty || _pendingPixels == null) return;
            pixels = _pendingPixels;
            pw = _pendingW;
            ph = _pendingH;
            _pendingDirty = false;
            // Detach: from here `pixels` is owned exclusively by this flush, so
            // a concurrent UpdateTexture cannot pick it as its spare and start
            // overwriting it mid-copy.
            _pendingPixels = null;
        }

        // Frames still being drawn read the texture and use the allocator that the copy needs.
        WaitForAllFrames();

        // (Re-)create texture and upload buffer when dimensions change.
        bool needNew = _texture == null
            || (int)_texture.Description.Width != pw
            || (int)_texture.Description.Height != ph;
        try
        {
            if (needNew)
            {
                ReleaseTexture();

                var texDesc = ResourceDescription.Texture2D(
                    TexFormat, (uint)pw, (uint)ph, 1, 1);

                _texture = _device.CreateCommittedResource(
                    HeapProperties.DefaultHeapProperties,
                    HeapFlags.None,
                    texDesc,
                    ResourceStates.CopyDest);

                // Upload buffer size: one row per row, aligned to D3D12 pitch rules.
                int rowPitch = AlignUp(pw * 4, D3D12RowAlign);
                ulong uploadSz = (ulong)(rowPitch * ph);
                uploadSz = AlignUp64(uploadSz, D3D12TexAlign);

                _uploadBuf = _device.CreateCommittedResource(
                    HeapProperties.UploadHeapProperties,
                    HeapFlags.None,
                    ResourceDescription.Buffer(uploadSz),
                    ResourceStates.GenericRead);

                // Create SRV pointing at the new texture.
                _device.CreateShaderResourceView(
                    _texture,
                    new ShaderResourceViewDescription
                    {
                        Format = TexFormat,
                        ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Texture2D,
                        Shader4ComponentMapping = D3D12DefaultShader4ComponentMapping,
                        Texture2D = new Vortice.Direct3D12.Texture2DShaderResourceView { MipLevels = 1 },
                    },
                    _srvHeap.GetCPUDescriptorHandleForHeapStart());
            }
            else
            {
                // The texture is there already: back to CopyDest.
                BeginList(null);
                _cmdList.ResourceBarrierTransition(
                    _texture!,
                    ResourceStates.PixelShaderResource,
                    ResourceStates.CopyDest);
                SubmitList();

                WaitForFence(Signal());
            }

            // Map upload buffer and copy rows.
            int srcPitch = pw * 4;
            int dstPitch = AlignUp(srcPitch, D3D12RowAlign);

            void* mapped = null;
            _uploadBuf!.Map(0, null, &mapped).CheckError();
            fixed (uint* srcPtr = pixels)
            {
                byte* src = (byte*)srcPtr;
                byte* dst = (byte*)mapped;
                for (int row = 0; row < ph; row++)
                    Buffer.MemoryCopy(
                        src + (long)row * srcPitch,
                        dst + (long)row * dstPitch,
                        srcPitch, srcPitch);
            }
            // `pixels` is fully consumed — hand it back as the spare so the
            // next UpdateTexture reuses this allocation.
            lock (_pendingLock) { _freeBuf ??= pixels; }
            _uploadBuf.Unmap(0, null);

            // Record CopyTextureRegion command.
            BeginList(null);

            var foot = new PlacedSubresourceFootPrint
            {
                Footprint = new SubresourceFootPrint
                {
                    Format = TexFormat,
                    Width = (uint)pw,
                    Height = (uint)ph,
                    Depth = 1,
                    RowPitch = (uint)dstPitch,
                }
            };
            _cmdList.CopyTextureRegion(
                new TextureCopyLocation(_texture!, 0), 0, 0, 0,
                new TextureCopyLocation(_uploadBuf, foot), null);

            // Transition texture to PixelShaderResource for rendering.
            _cmdList.ResourceBarrierTransition(
                _texture!,
                ResourceStates.CopyDest,
                ResourceStates.PixelShaderResource);
            SubmitList();

            WaitForFence(Signal());   // the copy is done
        }
        catch (SharpGen.Runtime.SharpGenException sharpEX)
        {
            // #2438: half made, or left as a copy target. Without it nothing is drawn (the screen
            // keeps its picture) and the next upload makes a new one.
            AbandonList();
            ReleaseTexture();

            // #375: a lost device during upload latches _deviceRemoved and is
            // swallowed (RenderCore checks the flag and bails); any other GPU
            // error is a genuine bug and still propagates.
            if (!HandleIfDeviceRemoved(sharpEX, "upload")) throw;
        }
    }

    private void ReleaseTexture()
    {
        _texture?.Dispose();
        _texture = null;
        _uploadBuf?.Dispose();
        _uploadBuf = null;
    }

    // ── Resize ────────────────────────────────────────────────────────────────

    public void Resize(int width, int height)
    {
        lock (_drawGate)
        {
            if (_disposed || _deviceRemoved || width < 1 || height < 1) return;
            if (width == _width && height == _height && _renderTargets.Length != 0) return;

            try
            {
                WaitForAllFrames();

                ReleaseRenderTargets();

                _swapChain.ResizeBuffers(
                    0, (uint)width, (uint)height,
                    Format.Unknown, SwapFlags).CheckError();

                _width = width;
                _height = height;
                _frameIndex = (int)_swapChain.CurrentBackBufferIndex;

                CreateRenderTargetViews();
            }
            catch (SharpGenException ex)
            {
                // #375: maximise / DPI change on a lost device threw
                // DXGI_ERROR_DEVICE_REMOVED here unhandled (the captured crash stack).
                // Fail soft; a real error still throws.
                if (HandleIfDeviceRemoved(ex, "Resize")) return;

                // #2438: the swap chain keeps its old buffers when it refuses, so draw to those
                // again. Without targets Render does nothing until a resize works.
                if (_renderTargets.Length == 0)
                    try { CreateRenderTargetViews(); } catch (SharpGenException) { /* the first error is thrown */ }
                throw;
            }
        }
    }

    // ── Fence helpers ─────────────────────────────────────────────────────────

    // #2438: every signal takes the next number of one counter. Uploads used to signal the frame's
    // number + 2000 and frames their own lower one after it, so the fence went back and forth, and a
    // wait for a frame returned while the GPU still drew it. Its allocator was then reset in use, and
    // the device was lost (three of four runs of --d3ddevicelossprobe with one waiting frame).
    private ulong _lastFence;

    private ulong Signal()
    {
        _cmdQueue.Signal(_fence, ++_lastFence);
        return _lastFence;
    }

    private void WaitForFence(ulong value)
    {
        if (_fence.CompletedValue >= value) return;
        _fence.SetEventOnCompletion(value, _fenceEvent);
        _ = WaitForSingleObject(_fenceEvent, uint.MaxValue);
    }

    private void SignalFrame(int frame) => _fenceValues[frame] = Signal();

    private void WaitForFrame(int frame) => WaitForFence(_fenceValues[frame]);

    private void WaitForAllFrames()
    {
        for (int i = 0; i < FrameCount; i++) WaitForFrame(i);
    }

    // ── Alignment helpers ─────────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int AlignUp(int value, int alignment)
        => (value + alignment - 1) & ~(alignment - 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong AlignUp64(ulong value, int alignment)
        => ((value + (ulong)alignment - 1) / (ulong)alignment) * (ulong)alignment;

    // D3D12 constant for default shader component mapping (RGBA → RGBA).
    private const uint D3D12DefaultShader4ComponentMapping = 0x00001688u;

    // ── P/Invoke for Win32 event handles ──────────────────────────────────────
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr CreateEventW(
        IntPtr lpEventAttributes, bool bManualReset,
        bool bInitialState, string? lpName);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    // ── Disposal ──────────────────────────────────────────────────────────────

    public void Dispose()
    {
        lock (_drawGate)
        {
            if (_disposed) return;
            _disposed = true;

            WaitForAllFrames();
            CloseHandle(_fenceEvent);

            _fence.Dispose();
            _pso.Dispose();
            _rootSig.Dispose();
            _srvHeap.Dispose();
            ReleaseTexture();
            ReleaseRenderTargets();
            _rtvHeap.Dispose();
            if (_allocators != null)
                foreach (var a in _allocators) a.Dispose();
            _cmdList.Dispose();
            if (_frameSlot != IntPtr.Zero) { CloseHandle(_frameSlot); _frameSlot = IntPtr.Zero; }
            _swapChain.Dispose();
            _cmdQueue.Dispose();
            _device.Dispose();
        }
    }
}
