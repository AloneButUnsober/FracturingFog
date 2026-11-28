// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Pickers/PickerStateStore.cs
//
// #2056 / #2057 — favourites and recents for each picker (Type, Theme,
// Region, Quick Switch…), persisted in one small JSON file under the data
// root with the AtomicFile / AppDataPaths store pattern. A corrupt or
// missing file loads as empty; nothing here throws into the UI.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using FracturingFog.Abstractions;

namespace FracturingFog.Pickers
{
    /// <summary>Favourites + recents per picker id.</summary>
    public sealed class PickerStateStore
    {
        /// <summary>File name under <see cref="AppDataPaths.Root"/>.</summary>
        public const string FileName = "picker-state.json";

        /// <summary>Most-recent-first entries kept per picker.</summary>
        public const int MaxRecents = 8;

        private sealed class PickerData
        {
            public List<string> Favourites { get; set; } = new();
            public List<string> Recents { get; set; } = new();
        }

        private readonly string _path;
        private readonly Dictionary<string, PickerData> _data;

        private static PickerStateStore? s_shared;

        /// <summary>Process-wide store at the current data root (re-opened when
        /// the data root moves).</summary>
        public static PickerStateStore Shared
        {
            get
            {
                string path = AppDataPaths.Combine(FileName);
                var s = s_shared;
                if (s == null || !string.Equals(s._path, path, StringComparison.OrdinalIgnoreCase))
                    s_shared = s = new PickerStateStore(path);
                return s;
            }
        }

        /// <summary>Drops the shared instance (tests that move the data root).</summary>
        public static void ResetShared() => s_shared = null;

        /// <summary>Opens (or starts empty at) <paramref name="path"/>.</summary>
        public PickerStateStore(string path)
        {
            _path = path;
            _data = Load(path);
        }

        private static Dictionary<string, PickerData> Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return new();
                var d = JsonSerializer.Deserialize<Dictionary<string, PickerData>>(File.ReadAllText(path));
                if (d == null) return new();
                foreach (var v in d.Values)
                {
                    v.Favourites ??= new();
                    v.Recents ??= new();
                }
                return new Dictionary<string, PickerData>(d, StringComparer.Ordinal);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[PickerState] Ignoring unreadable {path}: {ex.Message}");
                return new();
            }
        }

        private PickerData For(string picker)
        {
            if (!_data.TryGetValue(picker, out var d)) _data[picker] = d = new PickerData();
            return d;
        }

        /// <summary>Favourite keys for a picker.</summary>
        public IReadOnlySet<string> Favourites(string picker)
            => new HashSet<string>(_data.TryGetValue(picker, out var d) ? d.Favourites : Enumerable.Empty<string>(), StringComparer.Ordinal);

        /// <summary>Recent keys, most recent first.</summary>
        public IReadOnlyList<string> Recents(string picker)
            => _data.TryGetValue(picker, out var d) ? d.Recents.ToList() : new List<string>();

        /// <summary>True when <paramref name="key"/> is a favourite.</summary>
        public bool IsFavourite(string picker, string key)
            => _data.TryGetValue(picker, out var d) && d.Favourites.Contains(key);

        /// <summary>Flips a favourite and saves. Returns the new state.</summary>
        public bool ToggleFavourite(string picker, string key)
        {
            var d = For(picker);
            bool now;
            if (d.Favourites.Remove(key)) now = false;
            else { d.Favourites.Add(key); now = true; }
            Save();
            return now;
        }

        /// <summary>Moves <paramref name="key"/> to the front of the recents and saves.</summary>
        public void AddRecent(string picker, string key)
        {
            var d = For(picker);
            d.Recents.Remove(key);
            d.Recents.Insert(0, key);
            if (d.Recents.Count > MaxRecents) d.Recents.RemoveRange(MaxRecents, d.Recents.Count - MaxRecents);
            Save();
        }

        private void Save()
        {
            try
            {
                AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[PickerState] Save failed: {ex.Message}");
            }
        }
    }
}
