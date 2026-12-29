// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Services/WindowSizeMemory.cs
//
// #2060 / #2061 — tool windows that remember their size between opens (and
// sessions): window-sizes.json under the data root, AtomicFile writes. A
// missing / unreadable file just means "use the default size".

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using Avalonia.Controls;

using FracturingFog.Abstractions;

namespace FracturingFog.UI.Avalonia.Services;

public static class WindowSizeMemory
{
    private const string FileName = "window-sizes.json";

    private sealed record Size(double Width, double Height);

    private static Dictionary<string, Size>? s_sizes;

    private static Dictionary<string, Size> Sizes
    {
        get
        {
            if (s_sizes != null) return s_sizes;
            try
            {
                string path = AppDataPaths.Combine(FileName);
                s_sizes = File.Exists(path)
                    ? JsonSerializer.Deserialize<Dictionary<string, Size>>(File.ReadAllText(path)) ?? new()
                    : new();
            }
            catch { s_sizes = new(); }
            return s_sizes;
        }
    }

    /// <summary>Applies the remembered size for <paramref name="key"/> (if any)
    /// and saves the size when the window closes.</summary>
    public static void Attach(Window win, string key)
    {
        if (Sizes.TryGetValue(key, out var s) && s.Width > 200 && s.Height > 150)
        {
            win.Width = Math.Max(s.Width, double.IsNaN(win.MinWidth) ? 0 : win.MinWidth);
            win.Height = Math.Max(s.Height + WindowService.TitleBarHeightOf(win), double.IsNaN(win.MinHeight) ? 0 : win.MinHeight);
        }
        win.Closing += (_, _) =>
        {
            if (win.Bounds.Width < 200 || win.Bounds.Height < 150) return;
            Sizes[key] = new Size(Math.Round(win.Bounds.Width), Math.Round(win.Bounds.Height - WindowService.TitleBarHeightOf(win)));
            try { AtomicFile.WriteAllText(AppDataPaths.Combine(FileName), JsonSerializer.Serialize(Sizes)); }
            catch (Exception ex) { Console.Error.WriteLine($"[WindowSize] Save failed: {ex.Message}"); }
        };
    }
}
