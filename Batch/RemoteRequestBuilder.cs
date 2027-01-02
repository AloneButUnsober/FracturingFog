// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Batch/RemoteRequestBuilder.cs
// #2506 - the ordinary batch flags as a remote render request. The view, the family's
// parameters, Relief 3D and Lighting & FX travel as one inline region, the way the live
// cluster sends the live view (Hosting/LiveClusterRequest.cs), so the server resolves them
// with the code of a region recall. The flags a server has no field for never get here:
// BatchOptions refuses them by BatchFlagCatalog's table.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using FracturingFog.Hosting;
using FracturingFog.Models;
using FracturingFog.Server;
using FracturingFog.Server.Guard;
using FracturingFog.Server.Protocol;

namespace FracturingFog.Batch;

internal static class RemoteRequestBuilder
{
    /// <summary>The stamp of a turned picture without --dpi: the wire turns a picture only in poster mode,
    /// which needs a print density.</summary>
    internal const int DefaultDpi = 96;

    /// <summary>The request, with what the user should know about it in <paramref name="notes"/>. Throws
    /// <see cref="InvalidOperationException"/> with a readable reason when these options cannot be sent.</summary>
    internal static RenderRequestDto Build(BatchOptions opts, out IReadOnlyList<string> notes)
    {
        var said = new List<string>();
        notes = said;
        bool video = opts.Mode == BatchMode.Video;
        var (cx, cy, zoom, iter, type, quality, regionName) = BatchRenderer.ResolveRegion(opts);
        if (type is FractalType.UserEquation or FractalType.Sandbox or FractalType.UserBulb)
            throw new InvalidOperationException($"a server does not render {type}: it runs no equations from outside.");
        var source = !string.IsNullOrWhiteSpace(opts.RegionName) ? FractalRegionLibrary.Instance.FindByName(opts.RegionName!) : null;
        var fp = BatchRenderer.BuildFractalParameters(opts, source);
        if (video && fp.Relief2DEnabled)
            said.Add("the server's video frames are drawn without this region's Relief 3D");

        var region = new FractalRegion
        {
            Name = regionName ?? "",
            FractalType = type,
            CenterX = cx,
            CenterY = cy,
            Zoom = zoom,
            Iterations = iter,
            QualityPreset = quality,
            Params = RegionFractalParams.Snapshot(type, fp),
            Relief3D = Relief3DSettings.Snapshot(fp),
            EmbeddedWatermark = source?.EmbeddedWatermark?.Clone(),
        };
        // The rest of the centre: the command line's, else the region's own where its centre is used.
        var (exact, zoomLog10) = BatchRenderer.ResolveDepth(opts, source);
        if (BatchRenderer.CliCentre(opts) is { } c) SetLimbs(region, c);
        else if (source != null && opts.CenterX == null && opts.CenterY == null)
        {
            region.CenterXLo = source.CenterXLo; region.CenterX2 = source.CenterX2; region.CenterX3 = source.CenterX3;
            region.CenterX4 = source.CenterX4; region.CenterX5 = source.CenterX5; region.CenterX6 = source.CenterX6; region.CenterX7 = source.CenterX7;
            region.CenterYLo = source.CenterYLo; region.CenterY2 = source.CenterY2; region.CenterY3 = source.CenterY3;
            region.CenterY4 = source.CenterY4; region.CenterY5 = source.CenterY5; region.CenterY6 = source.CenterY6; region.CenterY7 = source.CenterY7;
        }
        if (exact is { } ex) region.SetCentreExact(ex);
        double pastDouble = BatchRenderer.PastDouble(zoomLog10);
        if (!double.IsNaN(pastDouble)) region.ZoomLog10 = pastDouble;
        // The lighting only where it is not the default: the server starts from the same default.
        var light = LightingFxPresetData.FromFx(fp.Lighting);
        if (JsonSerializer.Serialize(light) != JsonSerializer.Serialize(LightingFxPresetData.FromFx(new FractalParameters().Lighting)))
            region.LightingOverride = light;

        var req = new RenderRequestDto
        {
            Mode = video ? "video" : "image",
            FractalType = type.ToString(),
            RegionJson = HostColorThemeService.SerializeRegionJson(region),
            // The view on the request too: the server's log and its cluster planner read it there.
            CenterX = region.CenterX, CenterXLo = region.CenterXLo, CenterX2 = region.CenterX2, CenterX3 = region.CenterX3,
            CenterX4 = region.CenterX4, CenterX5 = region.CenterX5, CenterX6 = region.CenterX6, CenterX7 = region.CenterX7,
            CenterY = region.CenterY, CenterYLo = region.CenterYLo, CenterY2 = region.CenterY2, CenterY3 = region.CenterY3,
            CenterY4 = region.CenterY4, CenterY5 = region.CenterY5, CenterY6 = region.CenterY6, CenterY7 = region.CenterY7,
            Zoom = zoom,
            Iterations = iter,
            QualityName = quality.Name,
            Width = opts.Width,
            Height = opts.Height,
            OutputName = string.IsNullOrWhiteSpace(opts.OutputName) ? null : opts.OutputName,
            ReturnMode = "inline",   // the batch writes --out itself
            RequestedMaxMinutes = opts.RemoteMaxMinutes,
        };
        if (exact is { } e) req.SetCentreExact(e);
        if (!double.IsNaN(pastDouble)) req.SetZoomLog10(pastDouble);
        try { RegionPayloadValidator.Validate(req.RegionJson); }   // the server's own check, before the password is asked for
        catch (ServerProtocolException refused) { throw new InvalidOperationException($"a server would refuse this view: {refused.Message}"); }

        SetTheme(req, opts.ThemeName, said);
        if (video) SetVideo(req, opts);
        else SetStill(req, opts, said);
        return req;
    }

    private static void SetLimbs(FractalRegion r, FracturingFog.FFMath.DeepComplex c)
    {
        (r.CenterX, r.CenterXLo, r.CenterX2, r.CenterX3) = (c.Re.X0, c.Re.X1, c.Re.X2, c.Re.X3);
        (r.CenterX4, r.CenterX5, r.CenterX6, r.CenterX7) = (c.Re.X4, c.Re.X5, c.Re.X6, c.Re.X7);
        (r.CenterY, r.CenterYLo, r.CenterY2, r.CenterY3) = (c.Im.X0, c.Im.X1, c.Im.X2, c.Im.X3);
        (r.CenterY4, r.CenterY5, r.CenterY6, r.CenterY7) = (c.Im.X4, c.Im.X5, c.Im.X6, c.Im.X7);
    }

    /// <summary>The theme by name, with its data where it has a data form: the server looks the name up first.</summary>
    private static void SetTheme(RenderRequestDto req, string name, List<string> said)
    {
        string? known = ColorPalette.GetPaletteNames().FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        req.ThemeName = name;   // as typed, in the watermark too; the lookup ignores case
        if (known != null) req.ThemeJson = HostColorThemeService.ThemeJsonByName(known);
        if (known == null) said.Add($"theme '{name}' is not on this computer; the server has to know it");
        else if (req.ThemeJson == null) said.Add($"theme '{known}' is code, not data: it is sent by name, and the server has to know it");
    }

    private static void SetVideo(RenderRequestDto req, BatchOptions opts)
    {
        req.VideoSeconds = opts.VideoSeconds;
        req.VideoFps = opts.VideoFps;
        req.VideoStartZoom = opts.VideoStartZoom;
        req.VideoReverse = opts.VideoReverse;
        req.Lossless = opts.Lossless switch
        {
            BatchLossless.LosslessH264Mp4 => "h264",
            BatchLossless.Ffv1Mkv => "ffv1",
            BatchLossless.HighQualityH264Mp4 => "h264hq",
            _ => "none",
        };
        req.KeepFrames = false;   // they would stay on the server
    }

    private static void SetStill(RenderRequestDto req, BatchOptions opts, List<string> said)
    {
        // Poster mode: the server's size is ceil(inches x dpi). A quarter pixel short of the whole number
        // gives that number back whatever the division rounds to.
        if (opts.Dpi != null || opts.Rotate)
        {
            int dpi = opts.Dpi ?? DefaultDpi;
            if (opts.Dpi == null) said.Add($"a server turns a picture only with a print density: it is stamped {dpi} dpi ({BatchFlags.Dpi} sets another)");
            var (w, h) = Imaging.PosterFraming.RenderSize(opts.Width, opts.Height, opts.Rotate);
            (req.PosterInchesW, req.PosterInchesH, req.PosterDpi) = ((w - 0.25) / dpi, (h - 0.25) / dpi, dpi);
            (req.Width, req.Height) = (w, h);
            req.PosterPortrait = opts.Rotate;
        }
        if (opts.WatermarkName != null)
        {
            var mark = UserWatermarkStore.Instance.GetByName(opts.WatermarkName)
                ?? throw new InvalidOperationException($"no saved watermark named '{opts.WatermarkName}' (Watermark Editor); saved: "
                    + string.Join(", ", UserWatermarkStore.Instance.EnumerateNames()));
            req.ClientWatermarkJson = UserWatermarkStore.SerializeOne(mark);
            req.UseClientWatermark = true;
            said.Add($"watermark '{opts.WatermarkName}' is drawn only by a server set to take the client's watermark");
        }
    }

    /// <summary>The file --out names. A folder, or a name with no extension, gets a file name of its own, as on
    /// this computer; an extension the server does not write is refused.</summary>
    internal static string OutputPath(BatchOptions opts, RenderRequestDto req)
    {
        bool video = req.Mode == "video";
        string wanted = !video ? ".png" : req.Lossless == "ffv1" ? ".mkv" : ".mp4";
        string path = opts.OutputPath, ext = Path.GetExtension(path);
        bool folder = path.EndsWith('/') || path.EndsWith('\\') || Directory.Exists(path)
                      || (video ? ext.Length == 0 : !BatchOutputPath.HasImageExtension(path));
        if (folder)
        {
            string name = !string.IsNullOrWhiteSpace(opts.OutputName)
                ? Path.GetFileNameWithoutExtension(opts.OutputName!)
                : BatchRenderer.BuildBaseName(opts.RegionName, Enum.Parse<FractalType>(req.FractalType),
                    req.CenterX ?? 0, req.CenterY ?? 0, req.Zoom ?? 1, req.ThemeName, req.ZoomLog10 ?? double.NaN);
            return Path.Combine(path, name + wanted);
        }
        if (!string.Equals(ext, wanted, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"a server sends back a {wanted} file here, not {ext}: change {BatchFlags.Out}.");
        return path;
    }
}
