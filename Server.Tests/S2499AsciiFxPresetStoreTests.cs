// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Text.Json;

using FracturingFog.Imaging;

using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2499: the table of ASCII effects.</summary>
public sealed class S2499AsciiFxPresetStoreTests
{
    [Fact]
    public void Rows_Fit_The_Settings()
    {
        var defaults = new AsciiFxSettings();
        foreach (var r in AsciiFxCatalog.Rows)
        {
            Assert.Contains(r.Group, AsciiFxCatalog.Groups);
            if (r.Switch != null) Assert.False(r.IsOn(defaults));
            if (r.Value != null) Assert.InRange(System.Convert.ToDouble(typeof(AsciiFxSettings).GetProperty(r.Value)!.GetValue(defaults)), r.Min, r.Max);
            Assert.All(r.Under, u => Assert.Contains(AsciiFxCatalog.Rows, x => x.Switch == u && x.IsEffect));
        }
    }

    [Fact]
    public void Built_In_Presets_Are_In_Range_And_A_File_Is_Brought_There()
    {
        foreach (var p in AsciiFxPresets.All)
        {
            var fx = new AsciiFxSettings();
            p.Apply(fx);
            string before = JsonSerializer.Serialize(fx);
            AsciiFxCatalog.Clamp(fx);
            Assert.Equal(before, JsonSerializer.Serialize(fx));
        }
        var bad = JsonSerializer.Deserialize<AsciiFxSettings>("""{ "ParticleCount": 2000000000, "QuantizeLevels": 0, "TrailDecay": 5, "SwapRamp": "" }""")!;
        AsciiFxCatalog.Clamp(bad);
        Assert.Equal((200, 2, 0.98, "░▒▓█"), (bad.ParticleCount, bad.QuantizeLevels, bad.TrailDecay, bad.SwapRamp));
    }
}
