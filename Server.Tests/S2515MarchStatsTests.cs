// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Linq;
using System.Threading;

using FracturingFog.Hosting;
using FracturingFog.Models;

using Xunit;

namespace FracturingFog.Server.Tests
{
    /// <summary>#2515: the steps of the User Bulb's rays are counted, and regions for the theme editor's previews are chosen.</summary>
    public class S2515MarchStatsTests
    {
        private static UserBulbCalculator Render(int steps, int w = 96, int h = 60)
        {
            var c = new UserBulbCalculator(w, h)
            {
                ColorMap = ColorPalette.BuiltIns[0],
                FractalParameters = new FractalParameters { UserBulbSource = "z^8 + c", UserBulbMaxSteps = steps },
            };
            c.Calculate(CancellationToken.None);
            return c;
        }

        [Fact]
        public void Fewer_Steps_Leave_More_Rays_Unfinished()
        {
            var few = Render(16).LastMarch!;
            var many = Render(512).LastMarch!;
            Assert.InRange(few.Rays, 1, 96 * 60);
            Assert.Equal(few.Rays, many.Rays);
            Assert.InRange(few.StepsPerRay, 1, 16);
            Assert.True(many.Steps > few.Steps);
            Assert.True(few.OutOfSteps > many.OutOfSteps, $"{few.OutOfSteps} against {many.OutOfSteps}");
        }

        [Fact]
        public void A_Pass_Over_Some_Pixels_Keeps_The_Count_Of_The_Frame()
        {
            var c = Render(64);
            var whole = c.LastMarch;
            Assert.NotNull(whole);
            c.PixelMask = Enumerable.Range(0, 96 * 60).Select(i => (byte)(i % 7 == 0 ? 1 : 0)).ToArray();
            c.Calculate(CancellationToken.None);
            Assert.Same(whole, c.LastMarch);
        }

        [Fact]
        public void Preview_Regions_Suit_The_Theme_And_Are_Not_Too_Deep()
        {
            var service = new HostColorThemeService(null!);
            ColorThemeDef Of(ColorThemeKindDef kind) => new()
            {
                Name = "x", Category = "User", Kind = kind,
                Stops = { new ColorStopDef { Position = 0, R = 255 }, new ColorStopDef { Position = 1, B = 255 } },
            };
            var plain = service.ThemePreviewRegions(Of(ColorThemeKindDef.Gradient));
            Assert.True(plain.Count > 50);
            Assert.All(plain, r => Assert.True(service.GetRegionZoom(r) <= 1e12));
            Assert.Equal(FractalType.Mandelbrot, service.EnumerateRegionInfos().First(r => r.Name == plain[0]).Type);
            // Gate colours are for the billiards, which have them.
            var gates = service.ThemePreviewRegions(Of(ColorThemeKindDef.Categorical));
            Assert.NotEmpty(gates);
            var types = service.EnumerateRegionInfos().ToDictionary(r => r.Name, r => r.Type);
            Assert.All(gates, r => Assert.NotEqual(FractalType.Mandelbrot, types[r]));
            Assert.Contains(gates, r => types[r] == FractalType.BilliardRays);

            // Brightness is part of the picture.
            var dark = Of(ColorThemeKindDef.Gradient);
            dark.Brightness = -100;
            var px = service.RenderThemePreview(plain[0], dark, 64, 40, CancellationToken.None)!;
            Assert.All(px, p => Assert.Equal(0u, p & 0xFFFFFF));
            Assert.Contains(service.RenderThemePreview(plain[0], Of(ColorThemeKindDef.Gradient), 64, 40, CancellationToken.None)!, p => (p & 0xFFFFFF) != 0);
            Assert.Null(service.RenderThemePreview(plain[0], dark, 64, 40, new CancellationToken(true)));
        }
    }
}
