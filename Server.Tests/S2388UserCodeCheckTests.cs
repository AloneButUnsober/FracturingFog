// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Export;
using FracturingFog.Imaging;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

// #2388 — a render to disk refuses a user text that does not compile. The check is held against the
// renderer itself: what it refuses draws one flat colour, what it lets through does not.
[Collection(FractalRegionLibraryCollection.Name)]
public class S2388UserCodeCheckTests
{
    private static bool RendersFlat(FractalType t, FractalParameters fp)
        => PosterRenderer.RenderToPixels(new PosterRequest
        {
            FractalType = t, Width = 40, Height = 30, CenterX = 0, CenterY = 0, Zoom = 0.6, MaxIterations = 64,
            Quality = QualityPreset.Draft, ColorMap = new HsvPalette(), FractalParameters = fp,
            Path = string.Empty, Format = ImageFileFormat.Png,
        }, CancellationToken.None, out _, out _).Distinct().Count() == 1;

    public static TheoryData<FractalType, string, bool> Texts() => new()
    {
        { FractalType.UserEquation, "z*z + c", true },
        { FractalType.UserEquation, "nosuchfn(z) + c", false },
        { FractalType.UserEquation, "z*z + ", false },
        { FractalType.Sandbox, "z*z + c", true },
        { FractalType.Sandbox, "nosuchfn(z) + c", false },
        { FractalType.UserBulb, "z^8 + c", true },
        { FractalType.UserBulb, "nosuchfn(z) + c", false },
        { FractalType.UserPotentialBasins, FractalParameters.UserPotentialDefaultSource, true },
        { FractalType.UserPotentialBasins, "x^2 + nosuch(y)", false },
        { FractalType.UserHamiltonianBasins, FractalParameters.UserHamDefaultSource, true },
        { FractalType.UserHamiltonianBasins, "px^2 + nosuch(y)", false },
        { FractalType.UserSystemBasins, FractalParameters.UserSysDefaultText, true },
        { FractalType.UserSystemBasins, "x' = nosuch(", false },
    };

    private static FractalParameters With(FractalType t, string text)
    {
        var p = new FractalParameters();
        switch (t)
        {
            case FractalType.UserPotentialBasins: p.UserPotentialSource = text; break;
            case FractalType.UserHamiltonianBasins: p.UserHamSource = text; break;
            case FractalType.UserSystemBasins: p.UserSysText = text; break;
            default: Assert.True(UserCodeSource.TryApplyInline(t, text, p, out _)); break;
        }
        return p;
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public void The_check_agrees_with_the_renderer(FractalType t, string text, bool good)
    {
        string? why = UserCodeCheck.Error(t, With(t, text), out string? ignored);
        Assert.Equal(good, why == null);
        if (!good) Assert.False(string.IsNullOrWhiteSpace(why));
        Assert.Null(ignored);
        Assert.Equal(!good, RendersFlat(t, With(t, text)));
    }

    [Fact]
    public void Missing_text_is_not_an_error_and_other_families_are_not_checked()
    {
        foreach (var t in new[] { FractalType.UserEquation, FractalType.Sandbox, FractalType.UserBulb })
        {
            var p = With(t, "  ");
            p.UserBulbChain.Clear();
            Assert.True(UserCodeCheck.IsMissing(t, p));
            Assert.Null(UserCodeCheck.Error(t, p));
        }
        var broken = new FractalParameters { UserEquationSource = "nosuchfn(z)" };
        Assert.Null(UserCodeCheck.Error(FractalType.Mandelbrot, broken));
    }

    [Fact]
    public void A_chain_or_a_potential_takes_the_place_of_the_equation()
    {
        var bulb = new FractalParameters { UserBulbSource = "", UserBulbChain = new() { new UserBulbChainStep { Source = "z^8 + c" } } };
        Assert.False(UserCodeCheck.IsMissing(FractalType.UserBulb, bulb));
        Assert.Null(UserCodeCheck.Error(FractalType.UserBulb, bulb));
        bulb.UserBulbChain[0].Source = "nosuchfn(z)";
        Assert.NotNull(UserCodeCheck.Error(FractalType.UserBulb, bulb));

        var phi = new FractalParameters { UserEquationSource = "", UserEquationPotential = "x^2 + y^2" };
        Assert.False(UserCodeCheck.IsMissing(FractalType.UserEquation, phi));
        Assert.Null(UserCodeCheck.Error(FractalType.UserEquation, phi));
        phi.UserEquationPotential = "x^2 + nosuch(y)";
        Assert.NotNull(UserCodeCheck.Error(FractalType.UserEquation, phi));
    }

    [Fact]
    public void A_broken_side_expression_is_reported_but_does_not_stop_the_render()
    {
        var p = new FractalParameters { UserEquationSource = "z*z + c", UserEquationSeed = "nosuchfn(c)" };
        Assert.Null(UserCodeCheck.Error(FractalType.UserEquation, p, out string? ignored));
        Assert.StartsWith("z0 seed", ignored);
        p.UserEquationSeed = "c"; p.UserEquationBailoutCondition = "abs(z - prev) <";
        Assert.Null(UserCodeCheck.Error(FractalType.UserEquation, p, out ignored));
        Assert.StartsWith("bailout condition", ignored);
        var b = new FractalParameters { UserBulbSource = "z^8 + c", UserBulbDeBody = "nosuchfn(z)" };
        Assert.Null(UserCodeCheck.Error(FractalType.UserBulb, b, out ignored));
        Assert.Contains("DE body", ignored);
    }

    [Fact]
    public void No_built_in_region_is_refused()
    {
        var bad = new List<string>();
        int seen = 0;
        foreach (var r in FractalRegionLibrary.Instance.All)
        {
            if (!UserCodeCheck.Applies(r.FractalType)) continue;
            seen++;
            if (UserCodeCheck.Error(r) is { } why) bad.Add($"{r.Name}: {why}");
        }
        Assert.True(seen > 5, $"{seen} regions");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void A_scene_with_a_broken_shot_names_it_and_writes_nothing()
    {
        var lib = FractalRegionLibrary.Instance;
        string name = "FF-2388-" + Guid.NewGuid().ToString("N");
        string outDir = Path.Combine(Path.GetTempPath(), "FracturingFog", name);
        var region = new FractalRegion { Name = name, FractalType = FractalType.UserEquation, Zoom = 1, Iterations = 50, Params = new RegionFractalParams { UserEquationPotential = "x^2 + nosuch(y)" } };
        try
        {
            Assert.True(lib.AddUserRegion(region));
            Assert.NotNull(UserCodeCheck.Error(region));
            var scene = new SceneData
            {
                Name = name,
                Shots =
                {
                    new SceneShot { Name = "a", FractalType = FractalType.Mandelbrot, DurationSeconds = 0.1, Transition = SceneTransitionKind.Cut },
                    new SceneShot { Name = "b", RegionName = name, DurationSeconds = 0.1, Transition = SceneTransitionKind.Cut },
                },
            };
            var r = SceneVideoRenderer.Render(scene, new SceneVideoOptions
            {
                Width = 24, Height = 16, OutputPath = outDir, KeepFrames = true,
                Settings = new SceneRenderSettings { Fps = 10, MotionBlurSubframes = 1 },
            }, null, CancellationToken.None);
            Assert.False(r.Ok);
            Assert.Equal(0, r.FramesWritten);
            Assert.Contains("Shot 2", r.Message);
            Assert.Contains(name, r.Message);
            Assert.False(Directory.Exists(outDir));
        }
        finally { lib.RemoveUserRegion(name); }
    }
}
