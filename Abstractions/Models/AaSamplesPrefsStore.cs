// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.IO;
using System.Text.Json;

using FracturingFog.Abstractions;

namespace FracturingFog.Models
{
    /// <summary>#2027 — loads / saves the live view's anti-aliasing samples choice in
    /// <see cref="AppDataPaths.Root"/>\anti-aliasing.json: null = the quality tier's own.
    /// A setting of this machine, not of a view, so regions do not hold it.
    /// Best-effort; never throws.</summary>
    public static class AaSamplesPrefsStore
    {
        /// <summary>The counts a user can choose (<c>--aa-samples</c> takes the same).</summary>
        public static readonly int[] Choices = { 1, 4, 9, 16 };

        private sealed class Prefs { public int? Samples { get; set; } }

        private static string SettingsFile => Path.Combine(AppDataPaths.Root, "anti-aliasing.json");

        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        public static int? Load()
        {
            try
            {
                int? n = File.Exists(SettingsFile) ? JsonSerializer.Deserialize<Prefs>(File.ReadAllText(SettingsFile), JsonOpts)?.Samples : null;
                return n is int v && Array.IndexOf(Choices, v) >= 0 ? n : null;
            }
            catch { return null; }
        }

        public static void Save(int? samples)
        {
            try
            {
                Directory.CreateDirectory(AppDataPaths.Root);
                AtomicFile.WriteAllText(SettingsFile, JsonSerializer.Serialize(new Prefs { Samples = samples }, JsonOpts));
            }
            catch { }
        }
    }
}
