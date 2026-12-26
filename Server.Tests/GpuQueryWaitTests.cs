// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2394 - the D3D11 kernels' wait for a pass: it must end when the device is lost. It used to poll
// "until S_OK", which a lost device never answers.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;

using Xunit;

namespace FracturingFog.Server.Tests;

public class GpuQueryWaitTests
{
    private const int DeviceRemoved = unchecked((int)0x887A0005);

    private static int Run(int[] answers, out int polls, CancellationToken ct = default)
    {
        int n = 0;
        int hr = GpuQueryWait.Until(() =>
        {
            Assert.True(n < 1000, "still polling");   // a wait that ignores the answer fails instead of hanging
            return answers[Math.Min(n++, answers.Length - 1)];
        }, ct);
        polls = n;
        return hr;
    }

    [Fact]
    public void Ends_When_The_Pass_Is_Done()
    {
        Assert.Equal(0, Run([1, 1, 1, 0], out int polls));
        Assert.Equal(4, polls);
    }

    [Fact]
    public void Ends_When_The_Device_Is_Lost()
    {
        Assert.Equal(DeviceRemoved, Run([1, 1, DeviceRemoved], out int polls));
        Assert.Equal(3, polls);
    }

    [Fact]
    public void Ends_When_Cancelled()
        => Assert.Equal(1, Run([1], out _, new CancellationToken(true)));

    /// <summary>No kernel polls a query with a loop of its own that ignores an error.</summary>
    [Fact]
    public void Every_D3D11_Query_Wait_Handles_An_Error()
    {
        string dir = Path.Combine(ToolRuns.FindSource(AppContext.BaseDirectory)!, "Rendering.D3D");
        var files = Directory.GetFiles(dir, "*.cs");
        Assert.NotEmpty(files);
        var bad = files.Where(f => Regex.IsMatch(File.ReadAllText(f), @"while\s*\(.*GetData\(")).Select(Path.GetFileName);
        Assert.Empty(bad);
    }
}
