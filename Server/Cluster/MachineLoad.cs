// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace FracturingFog.Server.Cluster;

/// <summary>How busy this computer is, for a worker's heartbeat (#2509): the load of all its CPU threads
/// since the last call, and its free memory. Windows and Linux; "not known" elsewhere.</summary>
public sealed class MachineLoad
{
    private (ulong Idle, ulong All)? _before = Times();

    /// <summary>0..100 since the last call (the first: since this object was made); -1 when not known.</summary>
    public double CpuPercent()
    {
        var now = Times();
        var was = _before;
        _before = now;
        return now is { } n && was is { } w ? Percent(w, n) : -1;
    }

    internal static double Percent((ulong Idle, ulong All) was, (ulong Idle, ulong All) now)
    {
        // Counters that did not move, or went back after the computer slept, say nothing.
        if (now.All <= was.All || now.Idle < was.Idle) return -1;
        return Math.Clamp(100.0 * (1 - (double)(now.Idle - was.Idle) / (now.All - was.All)), 0, 100);
    }

    /// <summary>Bytes of memory that programs can still take; 0 when not known.</summary>
    public static long FreeRamBytes()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
                return GlobalMemoryStatusEx(ref m) ? (long)m.AvailPhys : 0;
            }
            if (OperatingSystem.IsLinux()) return MemAvailable(File.ReadLines("/proc/meminfo"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EntryPointNotFoundException or DllNotFoundException) { }
        return 0;
    }

    /// <summary>The CPU's name; empty when not known.</summary>
    public static string CpuModel()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "") as string)?.Trim() ?? "";
            if (OperatingSystem.IsLinux())
                return File.ReadLines("/proc/cpuinfo").FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal))?.Split(':', 2)[^1].Trim() ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return "";
    }

    private static (ulong, ulong)? Times()
    {
        try
        {
            // The kernel's time contains the idle time.
            if (OperatingSystem.IsWindows()) return GetSystemTimes(out ulong idle, out ulong kernel, out ulong user) ? (idle, kernel + user) : null;
            if (OperatingSystem.IsLinux()) return ProcStat(File.ReadLines("/proc/stat").First());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException) { }
        return null;
    }

    /// <summary>The first line of /proc/stat: "cpu user nice system idle iowait irq softirq steal guest …";
    /// guest time is in user already.</summary>
    internal static (ulong Idle, ulong All)? ProcStat(string line)
    {
        var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (f.Length < 5 || f[0] != "cpu") return null;
        ulong all = 0, idle = 0;
        for (int i = 1; i < Math.Min(f.Length, 9); i++)
        {
            if (!ulong.TryParse(f[i], NumberStyles.None, CultureInfo.InvariantCulture, out ulong v)) return null;
            all += v;
            if (i is 4 or 5) idle += v;
        }
        return (idle, all);
    }

    /// <summary>"MemAvailable:   12345 kB" from /proc/meminfo, in bytes.</summary>
    internal static long MemAvailable(IEnumerable<string> lines)
    {
        foreach (var l in lines)
            if (l.StartsWith("MemAvailable:", StringComparison.Ordinal))
                return long.TryParse(l.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1), NumberStyles.None, CultureInfo.InvariantCulture, out long kb) ? kb * 1024 : 0;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
}
