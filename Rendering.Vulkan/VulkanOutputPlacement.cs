// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// VulkanOutputPlacement.cs — #2294: where VulkanBufferPlacement.Auto keeps a
// discrete GPU's frame outputs (iter / smooth / final z / colour / trap / orbit
// means, the Buddhabrot histogram), chosen once per device by measurement.
//
// #1228 kept them in host-cached memory: the shader writes them across PCIe while
// it computes, in the shadow of the compute. On a GT 710 that was the faster
// layout (staging them in VRAM added a copy after the dispatch: 1080p +3.5 ms at
// 64 iterations, +10 ms at 1024). On an RTX 5080 the compute is ~100x faster and
// the writes are not shadowed any more: a ~30-40 ms floor on every 7 M-pixel shallow
// frame, far worse with the periodicity check on (most threads finish early and
// write while the rest still run). With the outputs in VRAM, Vulkan tracked D3D11
// within ~10-30 % (#2294 comments, 2026-12-19).
//
// So Auto times the escape-time representative frame (GpuGroupShapes.Representative:
// seahorse 512x384, 1000 iterations) in both layouts, GPU time including the copy
// out (#1329 timestamps), and keeps the outputs in VRAM only when that beats host
// memory by MinGain. The choice is stored per device and driver next to the group
// shapes (ShaderCache/vulkan-output-placement.json), so the measurement (a few small
// frames) runs once per machine. Unified memory never stages, so it never measures.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using FracturingFog.Abstractions;

namespace FracturingFog.Rendering.Vulkan;

public static class VulkanOutputPlacement
{
    /// <summary>VRAM outputs must be at least this much faster than host outputs
    /// (timer noise can't flip a tie towards the extra copy).</summary>
    public const double MinGain = 0.10;

    /// <summary>Part of the store key: a new rule re-measures.</summary>
    public const string RuleVersion = "2294.1";

    private static readonly object s_lock = new();
    private static Dictionary<string, string>? s_table;
    private static string? s_tablePath;
    private static int s_measureRuns;

    public static string StorePath => Path.Combine(ShaderBlobCache.CacheDir, "vulkan-output-placement.json");

    /// <summary>Tests: null = measure (the default); true / false = Auto keeps the
    /// outputs in VRAM / host memory without measuring.</summary>
    public static bool? ProcessOverride { get; set; }

    /// <summary>Measurements this process ran (tests).</summary>
    public static int MeasureRuns => System.Threading.Volatile.Read(ref s_measureRuns);

    /// <summary>The last measurement this process ran (probes, logs).</summary>
    public static (string Key, bool Vram, double HostMs, double DeviceMs)? LastMeasurement { get; private set; }

    /// <summary>The store key of a device (VulkanGroupShapes.DeviceKey: backend, adapter, driver).</summary>
    public static string Key(string deviceKey) => $"{deviceKey}|{RuleVersion}";

    /// <summary>The rule: VRAM outputs when they beat host outputs by <see cref="MinGain"/>.
    /// A missing or failed measurement keeps the #1228 layout (host).</summary>
    public static bool Choose(double hostMs, double deviceMs)
        => double.IsFinite(hostMs) && double.IsFinite(deviceMs) && hostMs > 0 && deviceMs > 0
           && deviceMs * (1 + MinGain) <= hostMs;

    /// <summary>The stored choice for <paramref name="key"/>, if any.</summary>
    public static bool? Stored(string key)
    {
        lock (s_lock)
        {
            if (!Table().TryGetValue(key, out string? v)) return null;
            string head = v.Split(' ')[0];
            return head == "vram" ? true : head == "host" ? false : null;
        }
    }

    /// <summary>Remember a measurement (best effort: an I/O failure only means the next
    /// process measures again).</summary>
    public static void Store(string key, bool vram, double hostMs, double deviceMs)
    {
        lock (s_lock)
        {
            System.Threading.Interlocked.Increment(ref s_measureRuns);
            LastMeasurement = (key, vram, hostMs, deviceMs);
            var t = Table();
            t[key] = string.Create(CultureInfo.InvariantCulture, $"{(vram ? "vram" : "host")} host={hostMs:0.###}ms vram={deviceMs:0.###}ms");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
                string tmp = StorePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(t, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tmp, StorePath, overwrite: true);
            }
            catch { }
        }
    }

    /// <summary>Test hook: forget the in-memory copy of the store (re-read on next use).</summary>
    public static void ForgetLoadedStore() { lock (s_lock) { s_table = null; s_tablePath = null; } }

    private static Dictionary<string, string> Table()
    {
        string path = StorePath;
        if (s_table != null && s_tablePath == path) return s_table;
        var t = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (File.Exists(path))
            {
                var read = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
                if (read != null) foreach (var (k, v) in read) t[k] = v;
            }
        }
        catch { /* unreadable: start empty; the next store rewrites it */ }
        s_table = t;
        s_tablePath = path;
        return t;
    }
}
