// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1313 — the User Bulb dialog's lighting (three lights, shadow softness, AO, fog,
// background gradient) lived only in the live session, so a batch or Command-builder
// render of a User Bulb dropped it. The fields are now --param keys that are NOT part
// of the User Bulb region snapshot. These tests hold both halves:
//   • every field goes headless: live params → Command builder → parse → --param
//     overlay reproduces each value exactly, and stock lighting emits none of them;
//   • the region family does not own them: #960's recall reset leaves the live
//     dialog lighting alone, and a region save is unchanged by it.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1313UserBulbLightingParamTests
{
    internal static readonly string[] Keys =
    {
        "UserBulbLightTheta", "UserBulbLightPhi", "UserBulbLight1Intensity", "UserBulbLight1Color",
        "UserBulbLight2Theta", "UserBulbLight2Phi", "UserBulbLight2Intensity", "UserBulbLight2Color",
        "UserBulbLight3Theta", "UserBulbLight3Phi", "UserBulbLight3Intensity", "UserBulbLight3Color",
        "UserBulbShadowSoft", "UserBulbAOSamples", "UserBulbAOStrength", "UserBulbFogDensity",
        "UserBulbBgTopColor", "UserBulbBgBottomColor",
    };

    private static PropertyInfo Prop(string name) =>
        typeof(FractalParameters).GetProperty(name) ?? throw new InvalidOperationException(name);

    // Every lighting field moved off its default (each by a different amount).
    private static FractalParameters Lit()
    {
        var p = new FractalParameters();
        int i = 0;
        foreach (var k in Keys)
        {
            var pi = Prop(k);
            object v = pi.GetValue(p)!;
            i++;
            pi.SetValue(p, v switch
            {
                double d => (object)(d + 0.125 * i),
                int n => (object)(n + i),
                uint u => (object)(u ^ (0x00010203u * (uint)i)),
                _ => throw new InvalidOperationException(k),
            });
        }
        return p;
    }

    [Fact]
    public void Every_Field_Is_A_Param_Key()
    {
        foreach (var k in Keys) Assert.Contains(k, RegionFractalParams.KeyNames);
    }

    [Fact]
    public void The_Command_Builder_Carries_The_Dialog_Lighting_Through_A_Parse()
    {
        var live = Lit();
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.UserBulb, Parameters = live,
            FamilyParams = RegionFractalParams.CommandKeyValues(FractalType.UserBulb, live),
        });
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var o, out var err), err);
        var overlay = RegionFractalParams.FromKeyValues(o.Params, FractalType.UserBulb, out var perr);
        Assert.True(overlay != null, perr);
        var replay = new FractalParameters();
        overlay!.ApplyTo(replay);
        foreach (var k in Keys)
            Assert.Equal(Prop(k).GetValue(live), Prop(k).GetValue(replay));
        Assert.DoesNotContain(report.Gaps, g => g.Contains("UserBulbFog", StringComparison.Ordinal));
    }

    [Fact]
    public void Stock_Lighting_Emits_No_Lighting_Keys_And_Other_Families_None()
    {
        Assert.Null(RegionFractalParams.UserBulbLightingSnapshot(new FractalParameters()));
        var stock = RegionFractalParams.CommandKeyValues(FractalType.UserBulb, new FractalParameters());
        Assert.DoesNotContain(stock, kv => Keys.Contains(kv.Key));
        var julia = RegionFractalParams.CommandKeyValues(FractalType.Julia, Lit());
        Assert.DoesNotContain(julia, kv => Keys.Contains(kv.Key));
    }

    [Fact]
    public void Region_Recall_Leaves_The_Dialog_Lighting_Alone()
    {
        var owned = RegionFractalParams.FamilyProperties(FractalType.UserBulb).Select(pi => pi.Name).ToHashSet();
        foreach (var k in Keys) Assert.DoesNotContain(k, owned);

        // An older User Bulb region (no lighting saved) recalled over a lit session.
        var live = Lit();
        var region = new FractalRegion { Name = "old bulb", FractalType = FractalType.UserBulb, Params = null };
        region.ApplyFamilyParams(live);
        var want = Lit();
        foreach (var k in Keys)
            Assert.Equal(Prop(k).GetValue(want), Prop(k).GetValue(live));
    }

    [Fact]
    public void A_Region_Save_Is_Unchanged_By_The_Dialog_Lighting()
    {
        var stock = RegionFractalParams.Snapshot(FractalType.UserBulb, new FractalParameters())?.ToKeyValues() ?? Array.Empty<KeyValuePair<string, string>>();
        var lit = RegionFractalParams.Snapshot(FractalType.UserBulb, Lit())?.ToKeyValues() ?? Array.Empty<KeyValuePair<string, string>>();
        Assert.Equal(stock, lit);
    }
}
