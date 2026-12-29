// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using FracturingFog.Abstractions;

namespace FracturingFog.UI.Avalonia.Services;

/// <summary>#2479: where the user left a picker. Sizes and places on the picture are at 100 % UI scale; the
/// place of its own window is in screen pixels.</summary>
internal sealed record PickerPlace
{
    /// <summary>0 until the user sizes it.</summary>
    public double Width { get; init; }
    public double Height { get; init; }

    /// <summary>On the picture; null until the user moves it.</summary>
    public double? X { get; init; }
    public double? Y { get; init; }

    /// <summary>Dragged out of the main window.</summary>
    public bool Own { get; init; }
    public int ScreenX { get; init; }
    public int ScreenY { get; init; }

    public bool Pinned { get; init; }
}

/// <summary>picker-places.json under the data folder. A missing or unreadable file means the first places.</summary>
internal static class PickerPlaces
{
    private const string FileName = "picker-places.json";

    private static Dictionary<string, PickerPlace>? s_places;

    private static Dictionary<string, PickerPlace> Places
    {
        get
        {
            if (s_places != null) return s_places;
            try
            {
                string path = AppDataPaths.Combine(FileName);
                if (File.Exists(path)) s_places = JsonSerializer.Deserialize<Dictionary<string, PickerPlace>>(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
            return s_places ??= new();
        }
    }

    /// <param name="pinned">Before the user has chosen.</param>
    public static PickerPlace Get(string key, bool pinned = false)
    {
        var p = Places.GetValueOrDefault(key) ?? new() { Pinned = pinned };
        bool sized = p.Width is >= 100 and <= 20000 && p.Height is >= 100 and <= 20000;
        bool placed = p.X is { } x && p.Y is { } y && double.IsFinite(x) && double.IsFinite(y);
        return p with { Width = sized ? p.Width : 0, Height = sized ? p.Height : 0, X = placed ? p.X : null, Y = placed ? p.Y : null };
    }

    public static void Set(string key, PickerPlace place)
    {
        if (Places.GetValueOrDefault(key) == place) return;
        Places[key] = place;
        try { AtomicFile.WriteAllText(AppDataPaths.Combine(FileName), JsonSerializer.Serialize(Places)); }
        catch (Exception ex) { Console.Error.WriteLine($"[PickerPlaces] Save failed: {ex.Message}"); }
    }

    /// <summary>Reads the file again.</summary>
    internal static void Reload() => s_places = null;
}
