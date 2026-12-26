// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Imaging/WatermarkFields.cs
//
// #1546 — data fields in a custom watermark's top line: "{region} at {zoom}" becomes
// "Seahorse Valley at 1500" on the picture it is drawn on. The saved text keeps the
// fields; WatermarkResolver fills them in for every surface that draws a watermark.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using FracturingFog.Models;
using FracturingFog.ViewState;

namespace FracturingFog.Imaging
{
    /// <summary>#1546 — the values of one picture's watermark fields, as text.</summary>
    public sealed record WatermarkFields
    {
        public string Type { get; init; } = "";
        public string Region { get; init; } = "";
        public string Theme { get; init; } = "";
        public string X { get; init; } = "";
        public string Y { get; init; } = "";
        public string Zoom { get; init; } = "";
        public string Iterations { get; init; } = "";
        public string Quality { get; init; } = "";
        public string Size { get; init; } = "";
        public string Date { get; init; } = "";

        /// <summary>The field names as typed between braces, in the order the editor offers them.</summary>
        public static readonly IReadOnlyList<string> Names = new[]
        {
            "type", "region", "theme", "x", "y", "zoom", "iterations", "quality", "size", "date",
        };

        private static readonly Regex Token = new(@"\{([A-Za-z]+)\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private string? Value(string name) => name.ToLowerInvariant() switch
        {
            "type" => Type,
            "region" => Region,
            "theme" => Theme,
            "x" => X,
            "y" => Y,
            "zoom" => Zoom,
            "iterations" => Iterations,
            "quality" => Quality,
            "size" => Size,
            "date" => Date,
            _ => null,
        };

        /// <summary><paramref name="text"/> with its fields filled in. A name that is not a
        /// field stays as typed, and so does everything when <paramref name="fields"/> is null.
        /// The values are asked for only when the text holds a brace.</summary>
        public static string Expand(string text, Func<WatermarkFields>? fields)
        {
            if (fields == null || text.IndexOf('{') < 0) return text;
            WatermarkFields? f = null;
            return Token.Replace(text, m => (f ??= fields()).Value(m.Groups[1].Value) ?? m.Value);
        }

        /// <summary>The fields of a picture of <paramref name="s"/>, drawn at
        /// <paramref name="width"/> x <paramref name="height"/>.</summary>
        public static WatermarkFields Of(FractalViewState s, string? region, string? theme, int iterations, int width, int height)
            => Of(s.FractalType, region, theme,
                CoordNotation.FormatSingle(s.CenterX, s.CenterXLo, s.CenterX2, s.CenterX3, s.CenterX4, s.CenterX5, s.CenterX6, s.CenterX7),
                CoordNotation.FormatSingle(s.CenterY, s.CenterYLo, s.CenterY2, s.CenterY3, s.CenterY4, s.CenterY5, s.CenterY6, s.CenterY7),
                ZoomLog.Format(s.Zoom, s.ZoomLog10), iterations, s.Quality?.Name, width, height);

        /// <summary>The fields from their parts; the date is today's.</summary>
        public static WatermarkFields Of(FractalType type, string? region, string? theme, string x, string y, string zoom,
            int iterations, string? quality, int width, int height)
            => new()
            {
                Type = FractalTypeCatalog.LabelOf(type),
                Region = region ?? "",
                Theme = theme ?? "",
                X = x,
                Y = y,
                Zoom = zoom,
                Iterations = iterations > 0 ? iterations.ToString(CultureInfo.InvariantCulture) : "",
                Quality = quality ?? "",
                Size = string.Create(CultureInfo.InvariantCulture, $"{width} x {height}"),
                Date = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            };
    }
}
