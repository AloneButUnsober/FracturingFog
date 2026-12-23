// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Hosting/LiveClusterRequest.cs
//
// #2200 (U4 of #2195) — the live view as a cluster request: the view captured as an
// inline region (geometry, cap, quality, family parameters, Relief 3D and Lighting & FX:
// HostColorThemeService.CaptureLiveRegion, as the restart hand-off captures it) plus the
// theme on screen (by name, with its data inline when it has a data form). The master
// and every worker resolve it exactly as a single-server render of that region, and
// this machine renders its own tiles from the same request (EngineLiveTileRenderer).

using System;
using FracturingFog.Render;
using FracturingFog.Server.Protocol;

namespace FracturingFog.Hosting
{
    internal static class LiveClusterRequest
    {
        public static RenderRequestDto? Build(HostColorThemeService themes, in LiveClusterQuery q, out string? why)
        {
            why = null;
            Models.FractalRegion region;
            try { region = themes.CaptureLiveRegion(q.State); }
            catch (Exception ex)
            {
                why = $"the view could not be captured ({ex.Message})";
                return null;
            }
            region.Name = "(live cluster)";
            string themeName = themes.GetActiveThemeName() ?? "HSV";
            string? themeJson = null;
            try { themeJson = themes.SerializeThemeJsonByName(themeName); } catch { }
            return new RenderRequestDto
            {
                Mode = "image",
                FractalType = q.State.FractalType.ToString(),
                RegionJson = HostColorThemeService.SerializeRegionJson(region),
                ThemeName = themeName,
                ThemeJson = themeJson,
                Width = q.Width,
                Height = q.Height,
                ReturnMode = "inline",
                SuppressDecorations = true,
            };
        }
    }
}
