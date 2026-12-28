// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2433: can Direct3D 12 and Vulkan write the texture that Avalonia imports? Both open the same
// Direct3D 11 texture (NT handle, keyed mutex). Direct3D 12 has no keyed mutex, so a shared fence
// orders its work inside the lock of a small Direct3D 11 device. Vulkan takes the lock itself
// (VK_KHR_win32_keyed_mutex). Sources: Docs/Resources-Bibliography.md#render-surface.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Silk.NET.Core;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace FracturingFog.Probes.RenderSurface;

internal static unsafe class D3D12Writer
{
    /// <summary>Copy a frame into the shared texture on a Direct3D 12 queue. Returns the time of one frame.</summary>
    public static double Write(ID3D11Device dev11, ID3D11DeviceContext ctx11, SharedImage img, uint[] px, IDXGIAdapter1 adapter, int times)
    {
        D3D12.D3D12CreateDevice(adapter, FeatureLevel.Level_11_0, out ID3D12Device? d).CheckError();
        using (d)
        {
            using var q = d!.CreateCommandQueue(new CommandQueueDescription(CommandListType.Direct));
            using var tex = d.OpenSharedHandle<ID3D12Resource>(img.Handle);
            using var fence = d.CreateFence(0, Vortice.Direct3D12.FenceFlags.Shared);
            IntPtr fh = d.CreateSharedHandle(fence, null, null!);
            using var dev5 = dev11.QueryInterface<ID3D11Device5>();
            using var ctx4 = ctx11.QueryInterface<ID3D11DeviceContext4>();
            using var fence11 = dev5.OpenSharedFence<ID3D11Fence>(fh);
            uint pitch = (uint)(img.W * 4 + 255) & ~255u;
            using var up = d.CreateCommittedResource(new HeapProperties(HeapType.Upload), HeapFlags.None, ResourceDescription.Buffer((ulong)pitch * (ulong)img.H), ResourceStates.GenericRead);
            using var alloc = d.CreateCommandAllocator(CommandListType.Direct);
            using var list = d.CreateCommandList<ID3D12GraphicsCommandList>(0, CommandListType.Direct, alloc, null);
            list.Close();
            using var ev = new AutoResetEvent(false);
            ulong n = 0; double ms = 0;
            for (int t = 0; t < times; t++)
            {
                var sw = Stopwatch.StartNew();
                byte* m; up.Map(0, null, &m).CheckError();
                fixed (uint* s = px) for (int y = 0; y < img.H; y++) System.Buffer.MemoryCopy(s + (long)y * img.W, m + (long)y * pitch, pitch, img.W * 4L);
                up.Unmap(0);
                img.Mutex.AcquireSync(t == 0 ? 0u : 1u, 2000);
                ctx4.Signal(fence11, ++n); ctx11.Flush();
                q.Wait(fence, n).CheckError();
                alloc.Reset(); list.Reset(alloc, null);
                list.ResourceBarrierTransition(tex, ResourceStates.Common, ResourceStates.CopyDest);
                var foot = new PlacedSubresourceFootPrint { Offset = 0, Footprint = new SubresourceFootPrint(Vortice.DXGI.Format.B8G8R8A8_UNorm, (uint)img.W, (uint)img.H, 1, pitch) };
                list.CopyTextureRegion(new TextureCopyLocation(tex, 0), 0, 0, 0, new TextureCopyLocation(up, foot), null);
                list.ResourceBarrierTransition(tex, ResourceStates.CopyDest, ResourceStates.Common);
                list.Close(); q.ExecuteCommandList(list);
                q.Signal(fence, ++n).CheckError();
                ctx4.Wait(fence11, n);
                img.Mutex.ReleaseSync(1);
                ctx11.Flush();
                fence.SetEventOnCompletion(n, ev).CheckError();
                if (!ev.WaitOne(5000)) throw new TimeoutException("the Direct3D 12 queue never finished");
                ms = sw.Elapsed.TotalMilliseconds;
            }
            return ms;
        }
    }
}

internal static unsafe class VulkanWriter
{
    /// <summary>What the driver says, then a frame written into the shared texture. Returns a line for the log.</summary>
    public static string Write(SharedImage img, uint[] px, long luid, int times)
    {
        var vk = Vk.GetApi();
        var app = new ApplicationInfo { SType = StructureType.ApplicationInfo, ApiVersion = Vk.Version11 };
        var ici = new InstanceCreateInfo { SType = StructureType.InstanceCreateInfo, PApplicationInfo = &app };
        Check(vk.CreateInstance(&ici, null, out var inst), "instance");
        Device dev = default;
        try
        {
            uint n = 0; vk.EnumeratePhysicalDevices(inst, &n, null);
            var pds = new PhysicalDevice[n]; fixed (PhysicalDevice* p = pds) vk.EnumeratePhysicalDevices(inst, &n, p);
            PhysicalDevice pd = default; string name = "";
            foreach (var c in pds)
            {
                var id = new PhysicalDeviceIDProperties { SType = StructureType.PhysicalDeviceIDProperties };
                var p2 = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &id };
                vk.GetPhysicalDeviceProperties2(c, &p2);
                if (id.DeviceLuidvalid && *(long*)id.DeviceLuid == luid) { pd = c; name = SilkMarshal.PtrToString((nint)p2.Properties.DeviceName)!; }
            }
            if (pd.Handle == 0) return "no Vulkan device on Avalonia's adapter";
            uint en = 0; vk.EnumerateDeviceExtensionProperties(pd, (byte*)null, &en, null);
            var ex = new ExtensionProperties[en]; fixed (ExtensionProperties* p = ex) vk.EnumerateDeviceExtensionProperties(pd, (byte*)null, &en, p);
            var have = ex.Select(e => SilkMarshal.PtrToString((nint)e.ExtensionName)!).ToHashSet();
            string[] need = ["VK_KHR_external_memory_win32", "VK_KHR_win32_keyed_mutex", "VK_KHR_dedicated_allocation", "VK_KHR_get_memory_requirements2", "VK_KHR_external_memory"];
            var miss = need.Where(e => !have.Contains(e)).ToArray();
            if (miss.Length > 0) return $"{name}: missing {string.Join(", ", miss)}";

            const ExternalMemoryHandleTypeFlags Kind = ExternalMemoryHandleTypeFlags.D3D11TextureBit;
            var ext = new PhysicalDeviceExternalImageFormatInfo { SType = StructureType.PhysicalDeviceExternalImageFormatInfo, HandleType = Kind };
            var fi = new PhysicalDeviceImageFormatInfo2 { SType = StructureType.PhysicalDeviceImageFormatInfo2, PNext = &ext, Format = Silk.NET.Vulkan.Format.B8G8R8A8Unorm, Type = ImageType.Type2D, Tiling = ImageTiling.Optimal, Usage = ImageUsageFlags.TransferDstBit };
            var ep = new ExternalImageFormatProperties { SType = StructureType.ExternalImageFormatProperties };
            var fp = new ImageFormatProperties2 { SType = StructureType.ImageFormatProperties2, PNext = &ep };
            Check(vk.GetPhysicalDeviceImageFormatProperties2(pd, &fi, &fp), "the driver refuses Direct3D 11 textures");
            var feat = ep.ExternalMemoryProperties.ExternalMemoryFeatures;
            if (!feat.HasFlag(ExternalMemoryFeatureFlags.ImportableBit)) return $"{name}: Direct3D 11 textures cannot be imported ({feat})";

            uint fam = 0, qn = 0; vk.GetPhysicalDeviceQueueFamilyProperties(pd, &qn, null);
            var qs = new QueueFamilyProperties[qn]; fixed (QueueFamilyProperties* p = qs) vk.GetPhysicalDeviceQueueFamilyProperties(pd, &qn, p);
            for (uint i = 0; i < qn; i++) if ((qs[i].QueueFlags & (QueueFlags.GraphicsBit | QueueFlags.ComputeBit)) != 0) { fam = i; break; }
            float one = 1; var qi = new DeviceQueueCreateInfo { SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = fam, QueueCount = 1, PQueuePriorities = &one };
            var names = (byte**)SilkMarshal.StringArrayToPtr(need);
            var dci = new DeviceCreateInfo { SType = StructureType.DeviceCreateInfo, QueueCreateInfoCount = 1, PQueueCreateInfos = &qi, EnabledExtensionCount = (uint)need.Length, PpEnabledExtensionNames = names };
            Check(vk.CreateDevice(pd, &dci, null, out dev), "device");
            vk.GetDeviceQueue(dev, fam, 0, out var queue);
            if (!vk.TryGetDeviceExtension(inst, dev, out KhrExternalMemoryWin32 emw)) return "no external memory entry points";

            var emi = new ExternalMemoryImageCreateInfo { SType = StructureType.ExternalMemoryImageCreateInfo, HandleTypes = Kind };
            var ic = new ImageCreateInfo { SType = StructureType.ImageCreateInfo, PNext = &emi, ImageType = ImageType.Type2D, Format = Silk.NET.Vulkan.Format.B8G8R8A8Unorm, Extent = new Extent3D((uint)img.W, (uint)img.H, 1), MipLevels = 1, ArrayLayers = 1, Samples = SampleCountFlags.Count1Bit, Tiling = ImageTiling.Optimal, Usage = ImageUsageFlags.TransferDstBit, SharingMode = SharingMode.Exclusive };
            Check(vk.CreateImage(dev, &ic, null, out var image), "image");
            var mh = new MemoryWin32HandlePropertiesKHR { SType = StructureType.MemoryWin32HandlePropertiesKhr };
            Check(emw.GetMemoryWin32HandleProperties(dev, Kind, img.Handle, &mh), "handle properties");
            vk.GetImageMemoryRequirements(dev, image, out var mr);
            var ded = new MemoryDedicatedAllocateInfo { SType = StructureType.MemoryDedicatedAllocateInfo, Image = image };
            var imp = new ImportMemoryWin32HandleInfoKHR { SType = StructureType.ImportMemoryWin32HandleInfoKhr, PNext = &ded, HandleType = Kind, Handle = img.Handle };
            uint bits = mh.MemoryTypeBits & mr.MemoryTypeBits; if (bits == 0) bits = mh.MemoryTypeBits;
            var ma = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, PNext = &imp, AllocationSize = mr.Size, MemoryTypeIndex = (uint)System.Numerics.BitOperations.TrailingZeroCount(bits) };
            Check(vk.AllocateMemory(dev, &ma, null, out var mem), "import");
            Check(vk.BindImageMemory(dev, image, mem, 0), "bind");

            ulong size = (ulong)img.W * (ulong)img.H * 4;
            var bc = new BufferCreateInfo { SType = StructureType.BufferCreateInfo, Size = size, Usage = BufferUsageFlags.TransferSrcBit };
            Check(vk.CreateBuffer(dev, &bc, null, out var buf), "buffer");
            vk.GetBufferMemoryRequirements(dev, buf, out var br);
            vk.GetPhysicalDeviceMemoryProperties(pd, out var mp);
            uint ht = 0; for (; ht < mp.MemoryTypeCount; ht++) if ((br.MemoryTypeBits >> (int)ht & 1) != 0 && mp.MemoryTypes[(int)ht].PropertyFlags.HasFlag(MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit)) break;
            var ba = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = br.Size, MemoryTypeIndex = ht };
            Check(vk.AllocateMemory(dev, &ba, null, out var bmem), "host memory"); vk.BindBufferMemory(dev, buf, bmem, 0);
            void* map; Check(vk.MapMemory(dev, bmem, 0, size, 0, &map), "map");

            var pc = new CommandPoolCreateInfo { SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = fam, Flags = CommandPoolCreateFlags.ResetCommandBufferBit };
            Check(vk.CreateCommandPool(dev, &pc, null, out var pool), "pool");
            var ca = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo, CommandPool = pool, Level = CommandBufferLevel.Primary, CommandBufferCount = 1 };
            CommandBuffer cmd; Check(vk.AllocateCommandBuffers(dev, &ca, &cmd), "command buffer");
            var fc = new FenceCreateInfo { SType = StructureType.FenceCreateInfo }; Check(vk.CreateFence(dev, &fc, null, out var fence), "fence");

            double ms = 0;
            for (int t = 0; t < times; t++)
            {
                var sw = Stopwatch.StartNew();
                fixed (uint* s = px) System.Buffer.MemoryCopy(s, map, size, size);
                var bi = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit };
                vk.BeginCommandBuffer(cmd, &bi);
                var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
                var to = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.Undefined, NewLayout = ImageLayout.TransferDstOptimal, SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored, Image = image, SubresourceRange = range, DstAccessMask = AccessFlags.TransferWriteBit };
                vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &to);
                var bic = new BufferImageCopy { ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new Extent3D((uint)img.W, (uint)img.H, 1) };
                vk.CmdCopyBufferToImage(cmd, buf, image, ImageLayout.TransferDstOptimal, 1, &bic);
                var rel = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.TransferDstOptimal, NewLayout = ImageLayout.General, SrcQueueFamilyIndex = fam, DstQueueFamilyIndex = Vk.QueueFamilyExternal, Image = image, SubresourceRange = range, SrcAccessMask = AccessFlags.TransferWriteBit };
                vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.BottomOfPipeBit, 0, 0, null, 0, null, 1, &rel);
                vk.EndCommandBuffer(cmd);
                ulong aq = t == 0 ? 0u : 1u, rk = 1; uint tmo = 2000;
                var km = new Win32KeyedMutexAcquireReleaseInfoKHR { SType = StructureType.Win32KeyedMutexAcquireReleaseInfoKhr, AcquireCount = 1, PAcquireSyncs = &mem, PAcquireKeys = &aq, PAcquireTimeouts = &tmo, ReleaseCount = 1, PReleaseSyncs = &mem, PReleaseKeys = &rk };
                var si = new SubmitInfo { SType = StructureType.SubmitInfo, PNext = &km, CommandBufferCount = 1, PCommandBuffers = &cmd };
                Check(vk.QueueSubmit(queue, 1, &si, fence), "submit");
                Check(vk.WaitForFences(dev, 1, &fence, true, 5_000_000_000), "wait"); vk.ResetFences(dev, 1, &fence);
                ms = sw.Elapsed.TotalMilliseconds;
            }
            vk.DestroyFence(dev, fence, null); vk.DestroyCommandPool(dev, pool, null); vk.DestroyBuffer(dev, buf, null); vk.FreeMemory(dev, bmem, null);
            vk.DestroyImage(dev, image, null); vk.FreeMemory(dev, mem, null);
            return $"{name}: written, {ms:0.0} ms a frame";
        }
        finally { if (dev.Handle != 0) vk.DestroyDevice(dev, null); vk.DestroyInstance(inst, null); }
    }

    private static void Check(Silk.NET.Vulkan.Result r, string what) { if (r != Silk.NET.Vulkan.Result.Success) throw new InvalidOperationException($"{what}: {r}"); }
}
