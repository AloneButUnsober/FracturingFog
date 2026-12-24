// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/UserSystemStore.cs (#2255, Physics Lab P5a — P5 #2164, epic #2159)
//
// Saved user systems: a name, the system text, a group, and the settings a User System render
// needs to come back the same (the param slots, the integrator settings, the volume settings, the
// fractal type and the view). Stored as JSON in usersystems.json under the data root, read entry by
// entry (TolerantJsonList, #964) so one bad entry does not lose the rest; imports go through the
// Library's bundle import, which reads files with ImportedJson (#1212).
//
// The built-in examples are the shipped User System preset regions, listed read-only. Engine fills
// them (UserSystemExamples.Register; this assembly cannot see the region library). A built-in is
// never edited in place: saving it under its own name is refused, and Duplicate / Save as make
// "… (copy)".

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

using FracturingFog.Abstractions;
using FracturingFog.Abstractions.Assets;

namespace FracturingFog.Models
{
    /// <summary>#2255 — the groups systems are listed in (board 45), in display order.</summary>
    public static class UserSystemGroups
    {
        public const string Pendulums = "Pendulums";
        public const string Oscillators = "Oscillators";
        public const string Flows = "Flows";
        public const string Maps = "Maps";
        public const string Celestial = "Celestial";
        public const string Mine = "My systems";

        public static readonly string[] Order = { Pendulums, Oscillators, Flows, Maps, Celestial, Mine };

        /// <summary>Sort rank of a group (unknown groups after the known ones, before nothing).</summary>
        public static int Rank(string? group)
        {
            int i = Array.FindIndex(Order, g => g.Equals(group ?? "", StringComparison.OrdinalIgnoreCase));
            return i < 0 ? Order.Length : i;
        }
    }

    /// <summary>#2255 — one saved (or built-in) system.</summary>
    public sealed class UserSystemEntry
    {
        public string Name { get; set; } = string.Empty;
        /// <summary>The system text (the language of <c>Equations/RealSystem.cs</c>).</summary>
        public string Source { get; set; } = string.Empty;
        public string Group { get; set; } = UserSystemGroups.Mine;
        /// <summary>A toy or procedural model rather than a simulated physical system (board 43's
        /// "Illustrative"); set by example authors.</summary>
        public bool Illustrative { get; set; }
        /// <summary>One line on what to look at.</summary>
        public string? Note { get; set; }
        /// <summary>The built-in this was copied from, if any.</summary>
        public string? CopiedFrom { get; set; }
        /// <summary>The fractal type it opens as (UserSystemBasins or UserSystemVolume).</summary>
        public string Type { get; set; } = nameof(FractalType.UserSystemBasins);
        /// <summary>The view it was saved in; null = keep the current view.</summary>
        public double? CenterX { get; set; }
        public double? CenterY { get; set; }
        public double? Zoom { get; set; }
        /// <summary>Every <c>UserSys*</c> setting except the text, by <see cref="FractalParameters"/>
        /// property name (invariant strings). Keys this build does not know are ignored on apply.</summary>
        public Dictionary<string, string>? Settings { get; set; }

        /// <summary>The preset region a built-in example comes from (not saved: a copy is the user's own).</summary>
        [JsonIgnore]
        public string? RegionName { get; set; }

        [JsonIgnore]
        public FractalType FractalType =>
            Enum.TryParse<FractalType>(Type, out var t) && t is FractalType.UserSystemBasins or FractalType.UserSystemVolume
                ? t : FractalType.UserSystemBasins;

        /// <summary>The <see cref="FractalParameters"/> properties a system carries: every public
        /// read/write <c>UserSys*</c> property of a simple type, except the text (the entry's
        /// <see cref="Source"/>). Found by name so a setting added later (P5c's fate colours) is
        /// saved without touching this file. Plus the shared physics settings a user system reads
        /// (the colouring of #2262 and #2234, the solid blocks of #2049).</summary>
        public static IReadOnlyList<PropertyInfo> SettingProperties => s_props ??= typeof(FractalParameters)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(pi => (pi.Name.StartsWith("UserSys", StringComparison.Ordinal)
                          || pi.Name is nameof(FractalParameters.PhysicsShadeFates) or nameof(FractalParameters.PhysicsAngleState)   // #2262
                          or nameof(FractalParameters.PhysicsLyapunovIndex)   // #2234
                          or nameof(FractalParameters.PhysicsLagrangianWindow) or nameof(FractalParameters.PhysicsLagrangianNorm)   // #2263
                          or nameof(FractalParameters.PhysicsLagrangianPower)
                          or nameof(FractalParameters.PhysicsSolidBlocks))   // #2049
                         && pi.Name != nameof(FractalParameters.UserSysText)
                         && pi.CanRead && pi.CanWrite && pi.GetIndexParameters().Length == 0 && IsSimple(pi.PropertyType))
            .OrderBy(pi => pi.Name, StringComparer.Ordinal)
            .ToArray();
        private static PropertyInfo[]? s_props;

        private static bool IsSimple(Type t) => t == typeof(double) || t == typeof(int) || t == typeof(bool) || t == typeof(string) || t.IsEnum;

        /// <summary>An entry holding <paramref name="p"/>'s system: its text and every setting, the
        /// type and (when given) the view.</summary>
        public static UserSystemEntry Capture(string name, FractalType type, FractalParameters p,
                                              double? centerX = null, double? centerY = null, double? zoom = null)
        {
            var settings = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pi in SettingProperties)
            {
                var v = pi.GetValue(p);
                if (v != null) settings[pi.Name] = Format(v);
            }
            return new UserSystemEntry
            {
                Name = name ?? string.Empty,
                Source = p.UserSysText ?? string.Empty,
                Type = (type is FractalType.UserSystemVolume ? FractalType.UserSystemVolume : FractalType.UserSystemBasins).ToString(),
                CenterX = centerX, CenterY = centerY, Zoom = zoom,
                Settings = settings,
            };
        }

        /// <summary>Write this system onto <paramref name="p"/>: the text, the param slots reset to the
        /// declared values, then every saved setting (an entry without settings keeps the declared
        /// values and leaves the integrator settings alone).</summary>
        public void ApplyTo(FractalParameters p)
        {
            p.UserSysText = Source ?? string.Empty;
            p.ResetUserSysSlots();
            if (Settings == null) return;
            foreach (var pi in SettingProperties)
                if (Settings.TryGetValue(pi.Name, out var s) && TryParse(pi.PropertyType, s, out var v))
                    pi.SetValue(p, v);
        }

        /// <summary>A copy under another name (Settings copied, not shared).</summary>
        public UserSystemEntry CopyAs(string name) => new()
        {
            Name = name, Source = Source, Group = Group, Illustrative = Illustrative, Note = Note,
            CopiedFrom = CopiedFrom, Type = Type, CenterX = CenterX, CenterY = CenterY, Zoom = Zoom,
            Settings = Settings == null ? null : new Dictionary<string, string>(Settings, StringComparer.Ordinal),
        };

        private static string Format(object v) => v switch
        {
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            int i => i.ToString(CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            Enum e => e.ToString(),
            _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
        };

        private static bool TryParse(Type t, string s, out object? value)
        {
            value = null;
            if (t == typeof(string)) { value = s; return true; }
            if (t == typeof(double))
            {
                if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || !double.IsFinite(d)) return false;
                value = d; return true;
            }
            if (t == typeof(int))
            {
                if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return false;
                value = i; return true;
            }
            if (t == typeof(bool))
            {
                if (!bool.TryParse(s, out var b)) return false;
                value = b; return true;
            }
            if (t.IsEnum)
            {
                if (!Enum.TryParse(t, s, ignoreCase: true, out var e) || !Enum.IsDefined(t, e!)) return false;
                value = e; return true;
            }
            return false;
        }

        /// <summary>The text as compared by <see cref="UserSystemStore.FindBySource"/>: line ends
        /// unified, trailing blanks dropped.</summary>
        public static string Normalise(string? text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
    }

    /// <summary>#2255 — the saved systems (and the built-in examples, read-only).</summary>
    public sealed class UserSystemStore
    {
        private static UserSystemStore? _instance;
        public static UserSystemStore Instance => _instance ??= new UserSystemStore();

        private UserSystemStore() { }

        /// <summary>The user's systems.</summary>
        public List<UserSystemEntry> Systems { get; } = new();

        private static IReadOnlyList<UserSystemEntry> s_builtIns = Array.Empty<UserSystemEntry>();

        /// <summary>The built-in examples (filled by Engine's <c>UserSystemExamples.Register</c>).</summary>
        public static IReadOnlyList<UserSystemEntry> BuiltIns => s_builtIns;

        /// <summary>Set the built-in examples (Engine). Replaces any earlier list.</summary>
        public static void RegisterBuiltIns(IReadOnlyList<UserSystemEntry> builtIns) => s_builtIns = builtIns ?? Array.Empty<UserSystemEntry>();

        /// <summary>Built-ins first (in their groups), then the user's systems.</summary>
        public IEnumerable<UserSystemEntry> All => BuiltIns.Concat(Systems);

        private static string FilePath => Path.Combine(AppDataPaths.Root, "usersystems.json");

        private static JsonSerializerOptions BuildJsonOptions() => new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        // #964 — entries this build cannot read stay in the file across Load / Save.
        private readonly TolerantJsonList<UserSystemEntry> _persisted = new();

        /// <summary>Entries in the file this build could not read (kept on disk).</summary>
        public int UnreadableCount => _persisted.UnreadableCount;

        public void Load()
        {
            Systems.Clear();
            foreach (var e in _persisted.LoadFile(FilePath, BuildJsonOptions()))
                if (!string.IsNullOrWhiteSpace(e.Name) && !IsBuiltInName(e.Name)) Systems.Add(Sanitised(e));
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppDataPaths.Root);
                AssetStamps.Observe(AssetKind.UserSystem, Systems, x => x.Name);   // #2070
                AtomicFile.WriteAllText(FilePath, _persisted.Serialize(Systems, BuildJsonOptions(), x => x.Name));
            }
            catch
            {
                // Non-fatal, as the other stores.
            }
        }

        public static bool IsBuiltInName(string? name) =>
            !string.IsNullOrWhiteSpace(name) && BuiltIns.Any(b => b.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

        public UserSystemEntry? GetSaved(string? name) =>
            string.IsNullOrWhiteSpace(name) ? null : Systems.FirstOrDefault(e => e.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

        public static UserSystemEntry? GetBuiltIn(string? name) =>
            string.IsNullOrWhiteSpace(name) ? null : BuiltIns.FirstOrDefault(e => e.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>A saved system or a built-in by name.</summary>
        public UserSystemEntry? Get(string? name) => GetSaved(name) ?? GetBuiltIn(name);

        /// <summary>The system whose text is <paramref name="text"/> (line ends and trailing blanks
        /// ignored): a saved one first, then a built-in; null when none matches.</summary>
        public UserSystemEntry? FindBySource(string? text)
        {
            string t = UserSystemEntry.Normalise(text);
            if (t.Length == 0) return null;
            return Systems.FirstOrDefault(e => UserSystemEntry.Normalise(e.Source) == t)
                ?? BuiltIns.FirstOrDefault(e => UserSystemEntry.Normalise(e.Source) == t);
        }

        /// <summary>Why <paramref name="name"/> cannot be saved, or null when it can.</summary>
        public static string? NameProblem(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Give the system a name.";
            if (IsBuiltInName(name)) return $"“{name.Trim()}” is a built-in example (read-only): save under another name, e.g. “{name.Trim()} (copy)”.";
            return null;
        }

        /// <summary>Insert or replace a saved system by name (case-insensitive). Returns the stored
        /// entry, or null when the name is blank or a built-in's.</summary>
        public UserSystemEntry? SaveSystem(UserSystemEntry entry)
        {
            if (entry == null || NameProblem(entry.Name) != null) return null;
            var e = Sanitised(entry);
            e.Name = e.Name.Trim();
            int i = Systems.FindIndex(x => x.Name.Equals(e.Name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) Systems[i] = e; else Systems.Add(e);
            Save();
            return e;
        }

        public bool Remove(string? name)
        {
            int i = string.IsNullOrWhiteSpace(name) ? -1 : Systems.FindIndex(x => x.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (i < 0) return false;
            Systems.RemoveAt(i);
            Save();
            return true;
        }

        /// <summary>The user's systems are listed under "My systems" (a copy of a built-in too; its
        /// <see cref="UserSystemEntry.CopiedFrom"/> says which).</summary>
        private static UserSystemEntry Sanitised(UserSystemEntry e)
        {
            e.Group = UserSystemGroups.Mine;
            e.Source ??= string.Empty;
            e.RegionName = null;
            return e;
        }
    }
}
