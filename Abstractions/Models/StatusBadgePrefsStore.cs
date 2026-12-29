// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using FracturingFog.Abstractions;

namespace FracturingFog.Models
{
    /// <summary>#2272 — which status-bar badges the user chose to show or fold away. A badge that is not
    /// listed keeps its default.</summary>
    public sealed class StatusBadgePrefs
    {
        /// <summary>Badge id to shown (true) or behind the "more" button (false).</summary>
        public Dictionary<string, bool> Shown { get; set; } = new(StringComparer.Ordinal);

        /// <summary>#2472: the status line and its badges also lie on the picture.</summary>
        public bool OnPicture { get; set; }
    }

    /// <summary>#2272 — loads / saves <see cref="StatusBadgePrefs"/> in
    /// <see cref="AppDataPaths.Root"/>\status-badges.json. Best-effort; never throws.</summary>
    public static class StatusBadgePrefsStore
    {
        private static string SettingsFile => Path.Combine(AppDataPaths.Root, "status-badges.json");

        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        public static StatusBadgePrefs Load()
        {
            try
            {
                if (!File.Exists(SettingsFile)) return new StatusBadgePrefs();
                var prefs = JsonSerializer.Deserialize<StatusBadgePrefs>(File.ReadAllText(SettingsFile), JsonOpts) ?? new StatusBadgePrefs();
                prefs.Shown = new Dictionary<string, bool>(prefs.Shown ?? new(), StringComparer.Ordinal);
                return prefs;
            }
            catch
            {
                return new StatusBadgePrefs();
            }
        }

        public static void Save(StatusBadgePrefs prefs)
        {
            try
            {
                Directory.CreateDirectory(AppDataPaths.Root);
                AtomicFile.WriteAllText(SettingsFile, JsonSerializer.Serialize(prefs, JsonOpts));
            }
            catch { }
        }
    }
}
