// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/OutputProfileStore.cs
//
// #2081 — persists the named Output profiles and which one is active to
// AppDataPaths.Root\output-profiles.json. Every video path reads
// OutputProfileStore.Current, so switching the profile in any of the four
// profile lines (Slideshow, Video Zoom, Scene export, Quick Record) switches it
// for all of them. First run seeds "Default" from the #946 live-recording.json
// prefs. Best-effort like LiveRecordingPrefsStore — never throws.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

using FracturingFog.Abstractions;

namespace FracturingFog.Models
{
    /// <summary>On-disk shape of <c>output-profiles.json</c>.</summary>
    public sealed class OutputProfileFile
    {
        public string ActiveName { get; set; } = OutputProfileStore.DefaultName;
        public List<OutputProfile> Profiles { get; set; } = new();
    }

    /// <summary>Loads / saves the Output profiles (#2081).</summary>
    public static class OutputProfileStore
    {
        public const string DefaultName = "Default";

        private static OutputProfileFile? _file;
        private static readonly object s_lock = new();

        private static string SettingsFile => Path.Combine(AppDataPaths.Root, "output-profiles.json");

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter() },
        };

        private static OutputProfileFile File_
        {
            get { lock (s_lock) return _file ??= Load(); }
        }

        /// <summary>The active profile. Mutate then call <see cref="Save()"/>.</summary>
        public static OutputProfile Current
        {
            get
            {
                var f = File_;
                lock (s_lock) return Find(f, f.ActiveName) ?? f.Profiles[0];
            }
        }

        /// <summary>Profile names in display order.</summary>
        public static IReadOnlyList<string> Names
        {
            get { var f = File_; lock (s_lock) return f.Profiles.Select(p => p.Name).ToList(); }
        }

        /// <summary>A copy of the named profile, or null.</summary>
        public static OutputProfile? Get(string? name)
        {
            var f = File_;
            lock (s_lock) return Find(f, name)?.Clone();
        }

        /// <summary>Raised after any save / switch so open profile lines refresh.
        /// Raised on the calling thread.</summary>
        public static event Action? Changed;

        /// <summary>Make <paramref name="name"/> the active profile (no-op when unknown).</summary>
        public static void Select(string? name)
        {
            var f = File_;
            lock (s_lock)
            {
                var p = Find(f, name);
                if (p == null || string.Equals(f.ActiveName, p.Name, StringComparison.Ordinal)) return;
                f.ActiveName = p.Name;
            }
            Save();
        }

        /// <summary>Add or replace a profile by name; optionally make it active.</summary>
        public static void Put(OutputProfile profile, bool select = true)
        {
            var copy = profile.Clone().Normalized();
            var f = File_;
            lock (s_lock)
            {
                int i = f.Profiles.FindIndex(p => string.Equals(p.Name, copy.Name, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) f.Profiles[i] = copy; else f.Profiles.Add(copy);
                if (select) f.ActiveName = copy.Name;
            }
            Save();
        }

        /// <summary>Replace every profile at once (the editor's OK) and activate
        /// <paramref name="activeName"/>. Empty / duplicate names are repaired.</summary>
        public static void ReplaceAll(IEnumerable<OutputProfile> profiles, string? activeName)
        {
            var f = File_;
            lock (s_lock)
            {
                var repaired = Repair(new OutputProfileFile
                {
                    ActiveName = activeName ?? "",
                    Profiles = profiles.Select(p => p.Clone()).ToList(),
                });
                f.Profiles = repaired.Profiles;
                f.ActiveName = repaired.ActiveName;
            }
            Save();
        }

        /// <summary>Rename a profile. False when the new name is empty or taken.</summary>
        public static bool Rename(string oldName, string newName)
        {
            newName = (newName ?? "").Trim();
            if (newName.Length == 0) return false;
            var f = File_;
            lock (s_lock)
            {
                var p = Find(f, oldName);
                if (p == null) return false;
                var other = Find(f, newName);
                if (other != null && !ReferenceEquals(other, p)) return false;
                bool wasActive = string.Equals(f.ActiveName, p.Name, StringComparison.OrdinalIgnoreCase);
                p.Name = newName;
                if (wasActive) f.ActiveName = newName;
            }
            Save();
            return true;
        }

        /// <summary>Delete a profile. The last profile can't be deleted; deleting
        /// the active one activates the first remaining.</summary>
        public static bool Delete(string name)
        {
            var f = File_;
            lock (s_lock)
            {
                if (f.Profiles.Count <= 1) return false;
                var p = Find(f, name);
                if (p == null) return false;
                f.Profiles.Remove(p);
                if (Find(f, f.ActiveName) == null) f.ActiveName = f.Profiles[0].Name;
            }
            Save();
            return true;
        }

        /// <summary>A name not yet used, based on <paramref name="stem"/> ("Stem", "Stem 2", …).</summary>
        public static string UniqueName(string stem)
        {
            stem = string.IsNullOrWhiteSpace(stem) ? "Profile" : stem.Trim();
            var f = File_;
            lock (s_lock)
            {
                if (Find(f, stem) == null) return stem;
                for (int n = 2; ; n++)
                {
                    string c = $"{stem} {n}";
                    if (Find(f, c) == null) return c;
                }
            }
        }

        /// <summary>Persist. Silently no-ops on I/O failure; always raises <see cref="Changed"/>.</summary>
        public static void Save()
        {
            try
            {
                var f = File_;
                string json;
                lock (s_lock)
                {
                    foreach (var p in f.Profiles) p.Normalized();
                    json = JsonSerializer.Serialize(f, JsonOpts);
                }
                Directory.CreateDirectory(AppDataPaths.Root);
                AtomicFile.WriteAllText(SettingsFile, json);
            }
            catch { }
            Changed?.Invoke();
        }

        /// <summary>Read the file, or seed "Default" from the #946 Quick Record prefs.</summary>
        public static OutputProfileFile Load()
        {
            try
            {
                if (File.Exists(SettingsFile))
                {
                    var f = JsonSerializer.Deserialize<OutputProfileFile>(File.ReadAllText(SettingsFile), JsonOpts);
                    if (f != null) return Repair(f);
                }
            }
            catch { }

            // First run (or an unreadable file): carry the Quick Record prefs over.
            var seed = OutputProfile.FromLiveRecordingPrefs(LiveRecordingPrefsStore.Load(), DefaultName);
            return new OutputProfileFile { ActiveName = DefaultName, Profiles = { seed } };
        }

        private static OutputProfileFile Repair(OutputProfileFile f)
        {
            f.Profiles = (f.Profiles ?? new()).Where(p => p != null).Select(p => p.Normalized()).ToList();
            // Drop duplicate names (first wins).
            f.Profiles = f.Profiles.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            if (f.Profiles.Count == 0) f.Profiles.Add(new OutputProfile());
            if (Find(f, f.ActiveName) == null) f.ActiveName = f.Profiles[0].Name;
            return f;
        }

        private static OutputProfile? Find(OutputProfileFile f, string? name) =>
            string.IsNullOrWhiteSpace(name)
                ? null
                : f.Profiles.FirstOrDefault(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>Test seam: drop the cached file so the next read re-loads
        /// from the (redirected) data root.</summary>
        public static void ResetForTests() { lock (s_lock) _file = null; }
    }
}
