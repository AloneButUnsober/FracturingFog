// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2068: Color Theme Editor redesign — gradient bar data (strip, add / remove
// stops), the pixel histogram, the light compass drag, the hex colour
// converter, and that opening a theme does not mark it edited.

using System;
using System.Linq;
using System.Reflection;

using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Converters;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class ThemeEditorRedesign2068Tests
{
    private static ColorThemeEditorViewModel Vm(ColorThemeDef? def = null)
    {
        var vm = new ColorThemeEditorViewModel(AnimationLifecycleTests.FakeService.Create(), null, null);
        if (def != null)
            typeof(ColorThemeEditorViewModel).GetMethod("LoadDef", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(vm, new object[] { def });
        return vm;
    }

    private static ColorThemeDef BlackWhite() => new()
    {
        Name = "Test", Category = "User", Kind = ColorThemeKindDef.Gradient,
        Stops =
        {
            new ColorStopDef { Position = 0f, R = 0, G = 0, B = 0 },
            new ColorStopDef { Position = 1f, R = 255, G = 255, B = 255 },
        },
        TrapPower = 0.35f, TrapScale = 2f,
    };

    // ── Strip ────────────────────────────────────────────────────────────────

    [Fact]
    public void Strip_falls_back_to_a_blend_of_the_stops()
    {
        var vm = Vm(BlackWhite());   // the fake service cannot sample a colour map
        var strip = vm.GradientStrip!;
        Assert.Equal(ColorThemeEditorViewModel.StripSamples, strip.Length);
        Assert.Equal(0xFF000000u, strip[0]);
        Assert.Equal(0xFFFFFFFFu, strip[^1]);
        uint mid = strip[strip.Length / 2] & 0xFF;
        Assert.InRange(mid, 120u, 136u);
    }

    [Fact]
    public void Blend_honours_the_midpoint()
    {
        var stops = new[]
        {
            new ColorStopDef { Position = 0f, R = 0, G = 0, B = 0, Midpoint = 0.25f },
            new ColorStopDef { Position = 1f, R = 255, G = 255, B = 255 },
        };
        var s = ColorThemeEditorViewModel.BlendStops(stops, 101);
        // Half-way colour sits at the midpoint (t = 0.25).
        Assert.InRange((int)(s[25] & 0xFF), 120, 136);
        Assert.True((s[50] & 0xFF) > 160);
    }

    [Fact]
    public void Add_stop_at_takes_the_gradient_colour_and_selects_it()
    {
        var vm = Vm(BlackWhite());
        var row = vm.AddStopAt(0.5);
        Assert.Equal(3, vm.Stops.Count);
        Assert.Same(row, vm.SelectedStop);
        Assert.Equal(0.5f, row.Position, 3);
        Assert.InRange((int)row.R, 120, 136);
        Assert.Equal("Stop 2 of 3", vm.SelectedStopLabel);
    }

    [Fact]
    public void Remove_selected_stop_keeps_two()
    {
        var vm = Vm(BlackWhite());
        vm.SelectedStop = vm.Stops[0];
        Assert.False(vm.RemoveSelectedStop());
        Assert.Equal(2, vm.Stops.Count);
        vm.AddStopAt(0.3);
        Assert.True(vm.RemoveSelectedStop());
        Assert.Equal(2, vm.Stops.Count);
        Assert.Null(vm.SelectedStop);
    }

    // ── Opening a theme is not an edit ───────────────────────────────────────

    [Fact]
    public void Writing_back_the_loaded_values_keeps_the_theme_clean()
    {
        var vm = Vm(BlackWhite());
        Assert.False(vm.IsDirty);
        // What controls do when they attach: write the value they show.
        vm.TrapPower = (double)(decimal)vm.TrapPower;      // NumericUpDown round-trips through decimal
        vm.TrapScale = vm.TrapScale;
        vm.PrimeColorAHex = vm.PrimeColorAHex;
        vm.Stops[0].Position = vm.Stops[0].Position;
        Assert.False(vm.IsDirty);
        vm.TrapPower = 1.5;
        Assert.True(vm.IsDirty);
    }

    [Fact]
    public void Float_loaded_values_compare_within_tolerance()
    {
        double fromFloat = 0.35f;                           // 0.3499999940395355
        double viaDecimal = (double)(decimal)fromFloat;     // what NumericUpDown writes back
        Assert.True(EditorValueProbe.Same(fromFloat, viaDecimal));
        Assert.False(EditorValueProbe.Same(0.35, 0.36));
    }

    private static class EditorValueProbe
    {
        private static readonly MethodInfo M = typeof(ColorThemeEditorViewModel).Assembly
            .GetType("FracturingFog.UI.Avalonia.ViewModels.EditorValue")!.GetMethod("Same")!.MakeGenericMethod(typeof(double));
        public static bool Same(double a, double b) => (bool)M.Invoke(null, new object[] { a, b })!;
    }

    // ── Histogram ────────────────────────────────────────────────────────────

    [Fact]
    public void Histogram_counts_pixels_where_their_colour_sits_on_the_strip()
    {
        var strip = ColorThemeEditorViewModel.BlendStops(BlackWhite().Stops, 256);
        // A frame that is all near-black on the left half and mid-grey on the right.
        int w = 64, h = 16;
        var frame = new uint[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                frame[y * w + x] = x < w / 2 ? 0xFF050505u : 0xFF808080u;
        var hist = GradientHistogram.Compute(frame, w, h, strip, bins: 16);
        Assert.Equal(1.0, hist.Max(), 6);
        Assert.True(hist[0] > 0.9);                // near-black → start of the strip
        Assert.True(hist[8] > 0.9 || hist[7] > 0.9);   // grey → middle
        Assert.Equal(0.0, hist[15]);
    }

    [Fact]
    public void Histogram_skips_colours_not_on_the_strip()
    {
        var strip = ColorThemeEditorViewModel.BlendStops(BlackWhite().Stops, 256);
        var frame = Enumerable.Repeat(0xFFFF0000u, 32 * 32).ToArray();   // pure red: far from any grey
        var hist = GradientHistogram.Compute(frame, 32, 32, strip);
        Assert.All(hist, v => Assert.Equal(0.0, v));
    }

    // ── Light compass ────────────────────────────────────────────────────────

    [Fact]
    public void Compass_handle_and_aim_are_inverse()
    {
        var (hx, hy) = CompassMath.HandlePoint(1, 1, 0, 100, 100, 50);
        Assert.Equal(100 + 50 / Math.Sqrt(2), hx, 6);
        Assert.Equal(100, hy, 6);

        // Drag the handle to straight "up" (+Z) at 0.6 of the radius: keeps length and Y side.
        var (x, y, z) = CompassMath.Aim(2, 1, 0, 0, 0.6);
        double len = Math.Sqrt(x * x + y * y + z * z);
        Assert.Equal(Math.Sqrt(5), len, 6);
        Assert.Equal(0, x, 6);
        Assert.True(y > 0);
        Assert.Equal(0.6 * Math.Sqrt(5), z, 6);
        var (hx2, hy2) = CompassMath.HandlePoint(x, y, z, 0, 0, 1);
        Assert.Equal(0, hx2, 6);
        Assert.Equal(-0.6, hy2, 6);
    }

    [Fact]
    public void Compass_drag_past_the_rim_lays_the_light_flat()
    {
        var (x, y, z) = CompassMath.Aim(0, -1, 0, 3, 4);   // below, dragged far out
        Assert.Equal(0, y, 6);
        Assert.Equal(0.6, x, 6);
        Assert.Equal(0.8, z, 6);
    }

    // ── Hex colour converter ─────────────────────────────────────────────────

    [Fact]
    public void Hex_converter_round_trips_and_keeps_defaults_empty()
    {
        var c = new HexColorConverter();
        Assert.Equal(Color.FromRgb(0xFF, 0xCC, 0x00), c.Convert("", typeof(Color), "FFCC00", null));
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), c.Convert("123456", typeof(Color), "FFCC00", null));
        Assert.Equal("123456", c.ConvertBack(Color.FromRgb(0x12, 0x34, 0x56), typeof(string), "FFCC00", null));
        Assert.Equal("", c.ConvertBack(Color.FromRgb(0xFF, 0xCC, 0x00), typeof(string), "FFCC00", null));

        var a = new HexColorConverter { WithAlpha = true };
        Assert.Equal(Color.FromArgb(0x80, 0x20, 0x20, 0x40), a.Convert("80202040", typeof(Color), null, null));
        Assert.Equal("80202040", a.ConvertBack(Color.FromArgb(0x80, 0x20, 0x20, 0x40), typeof(string), null, null));
    }

    [Fact]
    public void Hex_parse_rejects_bad_text()
    {
        Assert.False(HexColorConverter.TryParse("xyz", out _));
        Assert.False(HexColorConverter.TryParse("12345", out _));
        Assert.True(HexColorConverter.TryParse("#a0b0c0", out var c));
        Assert.Equal(Color.FromRgb(0xA0, 0xB0, 0xC0), c);
    }
}
