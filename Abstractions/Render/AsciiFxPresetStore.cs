// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2499 — the user's own ASCII FX presets, beside the built-in AsciiFxPresets. In Abstractions, so that the terminal FX
// panel (#72, board 61) has the same ones. File: <data root>\asciifxpresets.json; per-entry tolerant load (#966).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using FracturingFog.Abstractions;

namespace FracturingFog.Imaging
{
    /// <summary>A saved preset: every setting, also those the panel has no control for.</summary>
    public sealed class AsciiFxPresetEntry
    {
        public string Name { get; set; } = "";
        public AsciiFxSettings Settings { get; set; } = new();
    }

    public sealed class AsciiFxPresetStore
    {
        public const string FileName = "asciifxpresets.json";

        private static AsciiFxPresetStore? s_instance;
        public static AsciiFxPresetStore Instance => s_instance ??= new AsciiFxPresetStore();

        private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true, IgnoreReadOnlyProperties = true };

        private readonly TolerantJsonList<AsciiFxPresetEntry> _persisted = new();
        private readonly List<AsciiFxPresetEntry> _own = new();

        private AsciiFxPresetStore() => Load();

        private static string FilePath => Path.Combine(AppDataPaths.Root, FileName);

        public IReadOnlyList<AsciiFxPresetEntry> Own => _own;

        /// <summary>"None", the built-in ones, the user's own.</summary>
        public IEnumerable<string> Names => AsciiFxPresets.Names.Concat(_own.Select(p => p.Name));

        public void Load()
        {
            _own.Clear();
            foreach (var p in _persisted.LoadFile(FilePath, s_json))
            {
                if (string.IsNullOrWhiteSpace(p.Name) || p.Settings == null) continue;
                AsciiFxCatalog.Clamp(p.Settings);
                _own.Add(p);
            }
        }

        /// <summary>A copy of the settings of a preset; null when there is none of that name.</summary>
        public AsciiFxSettings? Find(string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (IsBuiltIn(name))
            {
                var fx = new AsciiFxSettings();
                AsciiFxPresets.ApplyByName(AsciiFxPresets.Names.First(n => Same(n, name)), fx);
                return fx;
            }
            return _own.Find(p => Same(p.Name, name))?.Settings.Clone();
        }

        public static bool IsBuiltIn(string name) => AsciiFxPresets.Names.Any(n => Same(n, name));

        public bool IsOwn(string? name) => name != null && _own.Any(p => Same(p.Name, name));

        /// <summary>Saves under a name; an own preset of that name is replaced. Gives back why it did not, or null.</summary>
        public string? Save(string name, AsciiFxSettings fx)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "The preset needs a name.";
            if (IsBuiltIn(name)) return $"\"{name}\" is a built-in preset. Choose another name.";
            var copy = fx.Clone();
            copy.TimeSeconds = copy.TransitionTimeSeconds = 0;
            int i = _own.FindIndex(p => Same(p.Name, name));
            var before = _own.ToArray();
            var entry = new AsciiFxPresetEntry { Name = i < 0 ? name : _own[i].Name, Settings = copy };
            if (i < 0) _own.Add(entry); else _own[i] = entry;
            return Write(before);
        }

        /// <summary>Gives back why it did not, or null.</summary>
        public string? Remove(string name)
        {
            var before = _own.ToArray();
            return _own.RemoveAll(p => Same(p.Name, name)) == 0 ? $"There is no preset named \"{name}\"." : Write(before);
        }

        // What is not in the file is not in the list.
        private string? Write(AsciiFxPresetEntry[] before)
        {
            try
            {
                Directory.CreateDirectory(AppDataPaths.Root);
                AtomicFile.WriteAllText(FilePath, _persisted.Serialize(_own, s_json, p => p.Name));
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _own.Clear();
                _own.AddRange(before);
                return "The presets could not be saved: " + ex.Message;
            }
        }

        private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }
}
