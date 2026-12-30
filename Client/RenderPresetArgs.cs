// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Client/RenderPresetArgs.cs
// #2506 - a saved render preset (client-render-presets.json, made by the former request form)
// as the ordinary batch flags, for the Command panel. The file itself is only read.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using FracturingFog.Batch;
using FracturingFog.Models;
using FracturingFog.Server.Protocol;

namespace FracturingFog.Client;

public static class RenderPresetArgs
{
    /// <summary>The preset as batch arguments (without <c>--remote</c> and the connection), and in
    /// <paramref name="lost"/> what the flags have no word for. <paramref name="hasWatermark"/> tells whether a
    /// custom watermark of that name is saved here.</summary>
    public static IReadOnlyList<string> From(RenderOptionPreset preset, Func<string, bool> hasWatermark, out IReadOnlyList<string> lost)
    {
        var r = preset.Request;
        var a = new List<string>();
        var gone = new List<string>();
        void Add(string flag, string? value = null) { a.Add(flag); if (value != null) a.Add(value); }
        static string D(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        static string I(int v) => v.ToString(CultureInfo.InvariantCulture);

        bool video = string.Equals(r.Mode, "video", StringComparison.OrdinalIgnoreCase);
        if (video) Add(BatchFlags.Mode, "video");
        bool region = !string.IsNullOrWhiteSpace(r.RegionName);
        if (region) Add(BatchFlags.Region, r.RegionName!);
        // With a region a Mandelbrot type and a value of 0 meant "the region's own", for the server too.
        if (!region || !string.Equals(r.FractalType, "Mandelbrot", StringComparison.OrdinalIgnoreCase)) Add(BatchFlags.Fractal, r.FractalType);
        if (!region || r.CenterX is not (null or 0) || r.CenterY is not (null or 0))
        {
            if (r.CentreExact() is { } exact)
            {
                var (x, y) = exact.ToStrings();
                Add(BatchFlags.X, x); Add(BatchFlags.Y, y);
            }
            else
            {
                Add(BatchFlags.X, Limbs(r.CenterX ?? 0, r.CenterXLo, r.CenterX2, r.CenterX3, r.CenterX4, r.CenterX5, r.CenterX6, r.CenterX7));
                Add(BatchFlags.Y, Limbs(r.CenterY ?? 0, r.CenterYLo, r.CenterY2, r.CenterY3, r.CenterY4, r.CenterY5, r.CenterY6, r.CenterY7));
            }
        }
        if (r.ZoomLog10 is double deep) Add(BatchFlags.Zoom, FracturingFog.ViewState.ZoomLog.Format(double.MaxValue, deep));
        else if (r.Zoom is double z && z > 0) Add(BatchFlags.Zoom, D(z));
        if (r.Iterations is int n && n > 0) Add(BatchFlags.Iter, I(n));
        Add(BatchFlags.Theme, r.ThemeName);
        if (!string.Equals(r.QualityName, BatchDefaults.QualityName, StringComparison.OrdinalIgnoreCase)) Add(BatchFlags.Quality, r.QualityName);

        int w = r.Width, h = r.Height;
        if (!video && r.PosterInchesW is > 0 && r.PosterInchesH is > 0 && r.PosterDpi is > 0)
        {
            // The server's size is of the picture it renders; the flags name the file, which is turned.
            w = (int)Math.Ceiling(r.PosterInchesW.Value * r.PosterDpi.Value);
            h = (int)Math.Ceiling(r.PosterInchesH.Value * r.PosterDpi.Value);
            Add(BatchFlags.Dpi, I(r.PosterDpi.Value));
            if (r.PosterPortrait) { (w, h) = (h, w); Add(BatchFlags.Rotate); }
        }
        Add(BatchFlags.Width, I(w));
        Add(BatchFlags.Height, I(h));

        if (video)
        {
            Add(BatchFlags.Seconds, D(r.VideoSeconds));
            Add(BatchFlags.Fps, I(r.VideoFps));
            Add(BatchFlags.StartZoom, D(r.VideoStartZoom));
            if (r.VideoReverse) Add(BatchFlags.Reverse);
            if (!string.Equals(r.Lossless, "none", StringComparison.OrdinalIgnoreCase)) Add(BatchFlags.Lossless, r.Lossless);
            if (r.KeepFrames == true) gone.Add("keeping the frames on the server");
        }
        if (r.UseClientWatermark && !string.IsNullOrWhiteSpace(r.ClientWatermarkJson))
        {
            string name = "";
            try { name = UserWatermarkStore.DeserializeOne(r.ClientWatermarkJson!)?.Name ?? ""; } catch (System.Text.Json.JsonException) { }
            if (!video && name.Length > 0 && hasWatermark(name)) Add(BatchFlags.WatermarkName, name);
            else gone.Add("its watermark" + (name.Length > 0 ? $" '{name}'" : ""));
        }
        if (!string.Equals(r.ReturnMode, "inline", StringComparison.OrdinalIgnoreCase)) gone.Add("leaving the file on the server (it is sent back to --out)");
        if (r.RequestedMaxMinutes is int m && m > 0) Add(BatchFlags.MaxMinutes, I(m));
        if (!string.IsNullOrWhiteSpace(r.OutputName)) Add(BatchFlags.Name, r.OutputName!);
        if (!string.IsNullOrWhiteSpace(preset.SuggestedOutputPath)) Add(BatchFlags.Out, preset.SuggestedOutputPath!);
        lost = gone;
        return a;
    }

    private static string Limbs(params double[] v)
    {
        int n = Array.FindLastIndex(v, x => x != 0) + 1;
        return string.Join("|", v.Take(Math.Max(n, 1)).Select(x => x.ToString("R", CultureInfo.InvariantCulture)));
    }
}
