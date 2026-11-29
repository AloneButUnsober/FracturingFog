// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2070 — Created / Updated times for saved assets.
//
// The asset stores pack many entries into one JSON file each and their models
// carry no timestamps, so the stamps live in a sidecar index
// (<data root>/asset-stamps.json): kind + name → content hash, created,
// updated. Every store calls Observe from its Save: an entry whose name is new
// is stamped created + updated now, one whose content hash changed is stamped
// updated now, and entries no longer in the store are dropped. The first save
// of a kind after this shipped only records hashes (no dates), so assets that
// predate the stamps show none until they are saved again, as the issue asks.
// Failures never break a save.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FracturingFog.Abstractions.Assets
{
    /// <summary>Created / Updated stamps for one asset.</summary>
    public readonly record struct AssetStamp(DateTime? CreatedAt, DateTime? UpdatedAt);

    /// <summary>Sidecar timestamp index for saved assets (#2070).</summary>
    public static class AssetStamps
    {
        private sealed class Entry
        {
            public string Hash { get; set; } = "";
            public DateTime? Created { get; set; }
            public DateTime? Updated { get; set; }
        }

        private sealed class FileModel
        {
            public int Version { get; set; } = 1;
            public List<string> Kinds { get; set; } = new();
            public Dictionary<string, Entry> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        }

        private static readonly object Gate = new();
        private static FileModel? _model;
        private static string? _loadedFrom;

        /// <summary>Clock (tests replace it).</summary>
        public static Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

        private static string FilePath => Path.Combine(AppDataPaths.Root, "asset-stamps.json");

        private static string Key(AssetKind kind, string name) => $"{kind}/{name}";
        private static string Key(string scope, string name) => $"{scope}/{name}";

        private static FileModel Model()
        {
            string path = FilePath;
            if (_model != null && _loadedFrom == path) return _model;
            _loadedFrom = path;
            try
            {
                if (File.Exists(path))
                {
                    var m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path));
                    if (m != null)
                    {
                        m.Entries = new Dictionary<string, Entry>(m.Entries ?? new(), StringComparer.OrdinalIgnoreCase);
                        m.Kinds ??= new();
                        return _model = m;
                    }
                }
            }
            catch { /* unreadable index: start over */ }
            return _model = new FileModel();
        }

        private static void Persist(FileModel m)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(m, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { /* stamps are best effort */ }
        }

        /// <summary>Content hash of one entry (its default JSON serialisation).</summary>
        public static string HashOf<T>(T entry)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry));
                return Convert.ToHexString(SHA256.HashData(bytes));
            }
            catch { return ""; }
        }

        /// <summary>Called by a store's Save with all of its entries.</summary>
        public static void Observe<T>(AssetKind kind, IEnumerable<T>? entries, Func<T, string?> nameOf)
            => Observe(kind.ToString(), entries, nameOf);

        /// <summary>Observe under a free-form scope (the kind's name for stores; tests use their own).</summary>
        public static void Observe<T>(string scope, IEnumerable<T>? entries, Func<T, string?> nameOf)
        {
            if (entries == null) return;
            try
            {
                lock (Gate)
                {
                    var m = Model();
                    bool baseline = !m.Kinds.Contains(scope);
                    var now = Now();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    bool dirty = baseline;
                    foreach (var e in entries)
                    {
                        string? name = nameOf(e);
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        string key = Key(scope, name);
                        seen.Add(key);
                        string hash = HashOf(e);
                        if (!m.Entries.TryGetValue(key, out var st))
                        {
                            m.Entries[key] = new Entry { Hash = hash, Created = baseline ? null : now, Updated = baseline ? null : now };
                            dirty = true;
                        }
                        else if (st.Hash != hash)
                        {
                            st.Hash = hash;
                            if (!baseline) st.Updated = now;
                            dirty = true;
                        }
                    }
                    string prefix = scope + "/";
                    foreach (var gone in m.Entries.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !seen.Contains(k)).ToList())
                    {
                        m.Entries.Remove(gone);
                        dirty = true;
                    }
                    if (baseline) m.Kinds.Add(scope);
                    if (dirty) Persist(m);
                }
            }
            catch { /* never break a save */ }
        }

        /// <summary>Stamps for one asset (both null when unknown).</summary>
        public static AssetStamp Get(AssetKind kind, string name) => Get(kind.ToString(), name);

        /// <summary>Stamps under a free-form scope.</summary>
        public static AssetStamp Get(string scope, string name)
        {
            try
            {
                lock (Gate)
                {
                    return Model().Entries.TryGetValue(Key(scope, name), out var e) ? new AssetStamp(e.Created, e.Updated) : default;
                }
            }
            catch { return default; }
        }

        /// <summary>After a rename: the new name keeps the old Created; Updated is now.</summary>
        public static void Renamed(AssetKind kind, string oldName, string newName, AssetStamp before)
        {
            try
            {
                lock (Gate)
                {
                    var m = Model();
                    m.Entries.TryGetValue(Key(kind, newName), out var e);
                    e ??= new Entry();
                    e.Created = before.CreatedAt ?? e.Created;
                    e.Updated = Now();
                    if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) m.Entries.Remove(Key(kind, oldName));
                    m.Entries[Key(kind, newName)] = e;
                    Persist(m);
                }
            }
            catch { }
        }

        /// <summary>Forget the cached index (tests that switch the data root).</summary>
        public static void ResetCache()
        {
            lock (Gate) { _model = null; _loadedFrom = null; }
        }
    }
}
