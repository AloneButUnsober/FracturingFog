// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2068: lets a ColorPicker edit a colour the view model keeps as hex text
// (Prime Bands colours "RRGGBB", 2D background "AARRGGBB"), so the editor
// shows a swatch + picker instead of a typed hex box. The parameter is the
// colour shown while the text is empty (the built-in default), e.g. "FFCC00".
// Back: "RRGGBB" ("" when it is the default), or "AARRGGBB" with WithAlpha.

using System;
using System.Globalization;

using Avalonia.Data.Converters;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Converters;

/// <summary>Hex text ⇄ <see cref="Color"/> (#2068).</summary>
public sealed class HexColorConverter : IValueConverter
{
    /// <summary>Writes "AARRGGBB" (2D background) instead of "RRGGBB".</summary>
    public bool WithAlpha { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => TryParse(value as string, out var c) ? c
         : TryParse(parameter as string, out var d) ? d
         : Colors.Black;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not Color c) return null;
        // RRGGBB fields use "" for "the built-in default": picking (or a picker
        // writing back on attach) the default colour keeps it "", so opening a
        // theme does not mark it edited.
        if (!WithAlpha && TryParse(parameter as string, out var d) && d.R == c.R && d.G == c.G && d.B == c.B) return "";
        return WithAlpha ? $"{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}" : $"{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    /// <summary>Parse "RRGGBB" / "AARRGGBB" (optional leading #).</summary>
    public static bool TryParse(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var h = hex.Trim().TrimStart('#');
        if (!uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return false;
        if (h.Length == 6) { color = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); return true; }
        if (h.Length == 8) { color = Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v); return true; }
        return false;
    }
}
