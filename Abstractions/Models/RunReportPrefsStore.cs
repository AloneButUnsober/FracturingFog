// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.IO;
using System.Text.Json;

using FracturingFog.Abstractions;

namespace FracturingFog.Models
{
    /// <summary>#2235 — whether saved pictures of trajectory types get a run report (NAME.report.json) beside them.</summary>
    public sealed class RunReportPrefs
    {
        public bool SaveBesidePictures { get; set; } = true;
    }

    /// <summary>#2235 — loads / saves <see cref="RunReportPrefs"/> in <see cref="AppDataPaths.Root"/>\run-reports.json.
    /// Best-effort; never throws.</summary>
    public static class RunReportPrefsStore
    {
        private static string SettingsFile => Path.Combine(AppDataPaths.Root, "run-reports.json");

        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        public static RunReportPrefs Load()
        {
            try
            {
                return File.Exists(SettingsFile) ? JsonSerializer.Deserialize<RunReportPrefs>(File.ReadAllText(SettingsFile), JsonOpts) ?? new RunReportPrefs() : new RunReportPrefs();
            }
            catch
            {
                return new RunReportPrefs();
            }
        }

        public static void Save(RunReportPrefs prefs)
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
