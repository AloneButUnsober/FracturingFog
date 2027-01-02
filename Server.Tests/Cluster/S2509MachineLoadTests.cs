// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Threading;

using FracturingFog.Server.Cluster;

using Xunit;

namespace FracturingFog.Server.Tests.Cluster;

/// <summary>#2509 — what a worker says about its computer.</summary>
public class S2509MachineLoadTests
{
    [Fact]
    public void Load_Is_The_Busy_Share_Of_The_Time_Between_Two_Looks()
    {
        Assert.Equal(75, MachineLoad.Percent((100, 1000), (125, 1100)), 9);
        Assert.Equal(0, MachineLoad.Percent((100, 1000), (200, 1100)), 9);
        Assert.Equal(-1, MachineLoad.Percent((100, 1000), (100, 1000)));
        Assert.Equal(-1, MachineLoad.Percent((100, 1000), (50, 1100)));
    }

    [Fact]
    public void Linux_Counters_Are_Read_With_Waiting_As_Idle_And_Guest_Time_Once()
    {
        Assert.Equal((40ul + 5, 10ul + 1 + 20 + 40 + 5 + 2 + 3 + 4), MachineLoad.ProcStat("cpu  10 1 20 40 5 2 3 4 7 0"));
        Assert.Null(MachineLoad.ProcStat("cpu0 10 1 20 40"));
        Assert.Null(MachineLoad.ProcStat("cpu  10 x 20 40"));
        Assert.Equal(12345L * 1024, MachineLoad.MemAvailable(["MemTotal:       99999 kB", "MemAvailable:   12345 kB"]));
        Assert.Equal(0, MachineLoad.MemAvailable(["MemTotal: 1 kB"]));
    }

    [Fact]
    public void This_Computer_Answers()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return;
        var load = new MachineLoad();
        double p = -1;
        // The counters move in steps of a clock tick.
        for (int i = 0; i < 50 && p < 0; i++) { Thread.Sleep(50); p = load.CpuPercent(); }
        Assert.InRange(p, 0, 100);
        Assert.InRange(MachineLoad.FreeRamBytes(), 1, 1L << 50);
    }
}
