// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1470: the OIDN speed / quality setting. The filter tests need the runtime and pass
// without it; the plumbing tests always run.

using System;
using System.Linq;
using System.Threading;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering.Lighting;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OidnRuntimeCollection.Name)]
public sealed class S1470OidnQualityTests(ITestOutputHelper output)
{
    private const int W = 160, H = 90;

    // A smooth ramp with grain: something the filters change, and differ on.
    private static uint[] Noisy(int seed)
    {
        var rng = new Random(seed);
        var px = new uint[W * H];
        for (int i = 0; i < px.Length; i++)
        {
            int v = Math.Clamp(40 + i % W + rng.Next(-40, 41), 0, 255);
            px[i] = 0xFF000000u | (uint)(v << 16 | v << 8 | (255 - v));
        }
        return px;
    }

    private static uint[] Denoise(uint[] src, OidnQuality q)
    {
        var o = (uint[])src.Clone();
        Assert.True(OidnDenoiser.TryDenoiseBgra(o, null, null, W, H, out var err, quality: q), $"{q}: {err}");
        return o;
    }

    [Fact]
    public void Every_Quality_Runs_And_One_Does_Not_Leak_Into_The_Next()
    {
        if (!OidnDenoiser.IsAvailable) { output.WriteLine("OIDN not installed: " + OidnDenoiser.LoadError); return; }
        var raw = Noisy(1);
        var before = new uint[W * H];
        Array.Copy(raw, before, before.Length);
        Assert.True(OidnDenoiser.TryDenoiseBgra(before, null, null, W, H, out var err), err);   // the call as it was
        var fast = Denoise(raw, OidnQuality.Fast);
        var balanced = Denoise(raw, OidnQuality.Balanced);
        var high = Denoise(raw, OidnQuality.High);
        Assert.NotEqual(raw, before);
        Assert.NotEqual(raw, fast);
        Assert.NotEqual(raw, balanced);
        Assert.NotEqual(high, fast);                                    // the setting reaches the filter
        Assert.Equal(before, Denoise(raw, OidnQuality.Default));        // the cached filters stay apart
    }

    [Fact]
    public void The_Live_Session_Answers_Only_The_Quality_It_Ran()
    {
        if (!OidnDenoiser.IsAvailable) { output.WriteLine("OIDN not installed"); return; }
        var raw = Noisy(2);
        using var s = new OidnAsync();
        using (s.Enter(1)) Assert.Equal(OidnAsync.Outcome.Deferred, s.Resolve((uint[])raw.Clone(), W, H, OidnQuality.Fast));
        Assert.True(SpinWait.SpinUntil(() => !s.Pending, 30000), "the job never finished");
        Assert.Equal(Denoise(raw, OidnQuality.Fast), s.TryGetResult(raw, W, H, OidnQuality.Fast));
        Assert.Null(s.TryGetResult(raw, W, H, OidnQuality.High));
        // The same frame at another quality is a new job, not the old answer.
        using (s.Enter(2)) Assert.Equal(OidnAsync.Outcome.Deferred, s.Resolve((uint[])raw.Clone(), W, H, OidnQuality.High));
        Assert.True(SpinWait.SpinUntil(() => !s.Pending, 30000), "the job never finished");
        Assert.Equal(2, s.JobsStarted);
        Assert.Equal(Denoise(raw, OidnQuality.High), s.TryGetResult(raw, W, H, OidnQuality.High));
    }

    private static readonly string[] s_base = { "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };

    [Theory]
    [InlineData("fast", OidnQuality.Fast)]
    [InlineData("Balanced", OidnQuality.Balanced)]
    [InlineData("HIGH", OidnQuality.High)]
    [InlineData("default", OidnQuality.Default)]
    public void The_Flag_Parses_And_Turns_The_Denoiser_On(string text, OidnQuality expected)
    {
        Assert.True(BatchOptions.TryParse(s_base.Concat(new[] { "--oidn-quality", text }).ToArray(), 0, out var o, out var e), e);
        Assert.Equal(expected, o.OidnQuality);
        Assert.True(o.Oidn);
    }

    [Theory]
    [InlineData("best")]
    [InlineData("4")]   // an enum number is not a name
    public void An_Unknown_Quality_Is_Refused_With_The_Names(string text)
    {
        Assert.False(BatchOptions.TryParse(s_base.Concat(new[] { "--oidn-quality", text }).ToArray(), 0, out _, out var e));
        Assert.Contains("Default, Fast, Balanced, High", e);
    }

    [Fact]
    public void The_Command_Builder_Round_Trips_It()
    {
        string cmd = BatchCommandBuilder.Build(new BatchCommandSnapshot { Oidn = true, OidnQuality = OidnQuality.Fast });
        var tokens = cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("--oidn-quality", tokens);
        Assert.DoesNotContain("--oidn", tokens);   // implied
        int at = Array.IndexOf(tokens, "--batch") + 1;
        Assert.True(BatchOptions.TryParse(tokens.Skip(at).Concat(new[] { "--out", "o.png" }).ToArray(), 0, out var back, out var e), e + " | " + cmd);
        Assert.Equal((true, (OidnQuality?)OidnQuality.Fast), (back.Oidn, back.OidnQuality));
        // Off, or at the default, it says nothing.
        Assert.DoesNotContain("--oidn", BatchCommandBuilder.Build(new BatchCommandSnapshot { OidnQuality = OidnQuality.Fast }));
        Assert.DoesNotContain("--oidn-quality", BatchCommandBuilder.Build(new BatchCommandSnapshot { Oidn = true }));
    }

    [Fact]
    public void The_Setting_Travels_In_Presets_And_The_Panel_Writes_It()
    {
        var fx = LightingFxData.CreateDefault();
        Assert.Equal(OidnQuality.Default, fx.OidnQuality);
        var on = fx; on.OidnQuality = OidnQuality.Balanced;
        Assert.NotEqual(fx.SceneSignature(), on.SceneSignature());
        Assert.Equal(OidnQuality.Balanced, LightingFxPresetData.FromFx(on).ToFx().OidnQuality);
        Assert.DoesNotContain("OidnQuality", LightingFidelity.UnexpressedFields(on));

        var p = new FractalParameters();
        var vm = new FractalParamsViewModel(FractalType.Mandelbulb, p);
        vm.OidnQuality = OidnQuality.Fast;
        Assert.Equal(OidnQuality.Fast, p.Lighting.OidnQuality);
        Assert.Equal(4, vm.OidnQualities.Count);
    }
}
