// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/UserEquationStore.cs
//
// Singleton persistence for user-defined fractal equations.  Each entry has a
// human-readable Name and the raw C# source body that UserEquationCalculator
// compiles.  Stored as JSON in %APPDATA%\FracturingFog\userequations.json.
//
// Mirrors UserColorThemeLibrary in spirit: lazy singleton, indented JSON,
// failures during load/save are non-fatal.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using FracturingFog.Abstractions;

namespace FracturingFog.Models
{
    public sealed class UserEquationEntry : System.Text.Json.Serialization.IJsonOnDeserialized
    {

        // #1088 — equation-language version of this entry's text. Entries made in
        // code are the current version; a JSON entry WITHOUT the field was saved
        // before #1088 and is version 1 (the store upgrades it on Load / import).
        private bool _languageVersionRead;

        [System.Text.Json.Serialization.JsonIgnore]
        public int LanguageVersion { get; set; } = EquationMigration.CurrentLanguageVersion;

        [System.Text.Json.Serialization.JsonPropertyName("LanguageVersion")]
        public int? LanguageVersionJson
        {
            get => LanguageVersion;
            set { _languageVersionRead = true; LanguageVersion = value ?? 1; }
        }

        void System.Text.Json.Serialization.IJsonOnDeserialized.OnDeserialized()
        {
            if (!_languageVersionRead) LanguageVersion = 1;
        }

        public string Name { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;

        /// <summary>
        /// When true, this entry is surfaced as a first-class fractal type in
        /// the main fractal dropdown via <see cref="RegisteredFractalCatalog"/>.
        /// Defaults false; missing field in legacy JSON deserialises to false.
        /// </summary>
        public bool Promoted { get; set; }

        /// <summary>#1088 — the equation is meant for CalcGen (Compile &amp; Load
        /// / Generate) rather than only the live interpreter. One source, one
        /// language either way; this only routes the editor. Both engines render
        /// the same text (headless always interprets it).</summary>
        public bool UseCalcGen { get; set; }

        /// <summary>#1088 — reads the pre-#1088 <c>Kind</c> field (0 = User
        /// Equation tab, 1 = DSL tab) into <see cref="UseCalcGen"/>. Never
        /// written: new files carry <c>UseCalcGen</c> only.</summary>
        [System.Text.Json.Serialization.JsonPropertyName("Kind")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public int? LegacyKindJson
        {
            get => null;
            set { if (value == 1) UseCalcGen = true; }
        }

        /// <summary>#1088 — copy this entry's equation onto <paramref name="p"/>
        /// (source, name, CalcGen flag). The one place a recalled region or a
        /// video slide loads a saved equation.</summary>
        public void ApplyTo(FractalParameters p)
        {
            p.UserEquationSource = Source;
            p.UserEquationName = Name;
            p.UserEquationUseCalcGen = UseCalcGen;
        }

        // ── Per-equation render settings (persisted with the equation so a Save
        // captures them and a Load/selection restores — and resets — them). All
        // default to the FractalParameters defaults, so legacy JSON without these
        // fields loads as "auto / blank / off" (a selection resets them). ──

        /// <summary>#541 — escape radius override. 0 = auto.</summary>
        public double EscapeRadius { get; set; }

        /// <summary>#542 — z0 seed expression. Null/blank = z0 = 0 (Mandelbrot).</summary>
        public string? Seed { get; set; }

        /// <summary>#544 — convergence bailout condition. Null/blank = escape-radius only.</summary>
        public string? BailoutCondition { get; set; }

        /// <summary>#859 — when true (and a bailout condition is set) the
        /// condition replaces the modulus escape (non-modulus / transcendental
        /// maps). Default false.</summary>
        public bool BailoutReplacesModulus { get; set; }

        /// <summary>#583 — colour in-set pixels from the accumulated orbit.</summary>
        public bool ColorInterior { get; set; }

        /// <summary>#2127 — how the smooth count is worked out. Auto (the default) is not written.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public EquationSmoothing Smoothing { get; set; }

        /// <summary>#2129 — runs per pixel of a random equation (at least 1), what colours them, and the random
        /// seed. The defaults (one run) are not written.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int Samples { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public EscapeStatistic RunColour { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int RandomSeed { get; set; }

        /// <summary>Copy this entry's per-equation render settings onto
        /// <paramref name="p"/> — a blank / default field RESETS it, as selecting
        /// the entry in the editor does. Shared by the editor and the headless
        /// <c>--equation NAME</c> (#1249).</summary>
        public void ApplyRenderSettingsTo(FractalParameters p)
        {
            p.EscapeRadius = EscapeRadius;
            p.UserEquationSeed = string.IsNullOrWhiteSpace(Seed) ? null : Seed;
            p.UserEquationBailoutCondition = string.IsNullOrWhiteSpace(BailoutCondition) ? null : BailoutCondition;
            p.UserEquationColorInterior = ColorInterior;
            p.UserEquationBailoutReplacesModulus = BailoutReplacesModulus;
            p.UserEquationSmoothing = Smoothing;
            p.UserEquationSamples = Math.Max(1, Samples);   // #2129
            p.UserEquationRunColour = RunColour;
            p.UserEquationRandomSeed = RandomSeed;
        }

        /// <summary>True when <paramref name="p"/> holds exactly this entry's
        /// render settings (so <c>--equation NAME</c> reproduces them).</summary>
        public bool RenderSettingsMatch(FractalParameters p)
            => p.EscapeRadius == EscapeRadius
               && Blank(p.UserEquationSeed) == Blank(Seed)
               && Blank(p.UserEquationBailoutCondition) == Blank(BailoutCondition)
               && p.UserEquationColorInterior == ColorInterior
               && p.UserEquationBailoutReplacesModulus == BailoutReplacesModulus
               && p.UserEquationSmoothing == Smoothing
               && Math.Max(1, p.UserEquationSamples) == Math.Max(1, Samples)
               && p.UserEquationRunColour == RunColour
               && p.UserEquationRandomSeed == RandomSeed;

        private static string Blank(string? s) => string.IsNullOrWhiteSpace(s) ? "" : s.Trim();
    }

    public sealed class UserEquationStore
    {
        private static UserEquationStore? _instance;
        public static UserEquationStore Instance => _instance ??= new UserEquationStore();

        private UserEquationStore() { }

        public List<UserEquationEntry> Equations { get; } = new();

        private static string SettingsDir => AppDataPaths.Root;

        private static string EquationsFile =>
            Path.Combine(SettingsDir, "userequations.json");

        private static JsonSerializerOptions BuildJsonOptions() => new()
        {
            WriteIndented = true,
        };

        public void Load()
        {
            // #966 — per-entry load; entries this build can't read are preserved for Save.
            Equations.Clear();
            foreach (var e in _persisted.LoadFile(EquationsFile, BuildJsonOptions()))
                if (!string.IsNullOrWhiteSpace(e.Name)) Equations.Add(e);
            UpgradeLegacyEntries(persist: true);   // #1088
        }

        /// <summary>#1088 — upgrade entries saved under equation-language version 1
        /// so they render the same under the current rules (EquationMigration).
        /// With <paramref name="persist"/>, snapshots the file first
        /// (UserDataBackup) and saves. Returns the number of texts rewritten;
        /// entries are stamped current either way, so a second run is a no-op.</summary>
        public int UpgradeLegacyEntries(bool persist)
        {
            var legacy = Equations.FindAll(x => x.LanguageVersion < EquationMigration.CurrentLanguageVersion);
            if (legacy.Count == 0) return 0;
            if (persist) UserDataBackup.SnapshotBeforeMigration(EquationsFile, "equation-language-v2");
            int changed = 0;
            foreach (var e in legacy)
            {
                var r0 = EquationMigration.UpgradeFromVersion1(e.Source);
                if (r0.Changed) { e.Source = r0.Source; changed++; }
                var r1 = EquationMigration.UpgradeFromVersion1(e.Seed);
                if (r1.Changed) { e.Seed = r1.Source; changed++; }
                var r2 = EquationMigration.UpgradeFromVersion1(e.BailoutCondition);
                if (r2.Changed) { e.BailoutCondition = r2.Source; changed++; }
                e.LanguageVersion = EquationMigration.CurrentLanguageVersion;
            }
            if (persist) Save();
            return changed;
        }

        // #966 — preserves entries this build could not read across Load/Save.
        private readonly TolerantJsonList<UserEquationEntry> _persisted = new();

        /// <summary>Entries in the file this build could not read (kept on disk).</summary>
        public int UnreadableCount => _persisted.UnreadableCount;

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                FracturingFog.Abstractions.Assets.AssetStamps.Observe(FracturingFog.Abstractions.Assets.AssetKind.UserEquation, Equations, x => x.Name);   // #2070
                string json = _persisted.Serialize(Equations, BuildJsonOptions(), x => x.Name);
                AtomicFile.WriteAllText(EquationsFile, json);
            }
            catch
            {
                // Non-fatal.
            }
        }

        /// <summary>
        /// Inserts or replaces an entry by Name (case-insensitive). Returns the
        /// stored entry, or null if name is blank.
        /// </summary>
        public UserEquationEntry? SaveEquation(string name, string source, bool useCalcGen = false,
            double escapeRadius = 0.0, string? seed = null, string? bailoutCondition = null, bool colorInterior = false,
            bool bailoutReplacesModulus = false, EquationSmoothing smoothing = EquationSmoothing.Auto,
            int samples = 1, EscapeStatistic runColour = EscapeStatistic.Fraction, int randomSeed = 0)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;

            for (int i = 0; i < Equations.Count; i++)
            {
                if (Equations[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    Equations[i].Source = source ?? string.Empty;
                    Equations[i].UseCalcGen = useCalcGen;
                    Equations[i].EscapeRadius = escapeRadius;
                    Equations[i].Seed = seed;
                    Equations[i].BailoutCondition = bailoutCondition;
                    Equations[i].ColorInterior = colorInterior;
                    Equations[i].BailoutReplacesModulus = bailoutReplacesModulus;
                    Equations[i].Smoothing = smoothing;
                    (Equations[i].Samples, Equations[i].RunColour, Equations[i].RandomSeed) = (samples > 1 ? samples : 0, runColour, randomSeed);   // #2129
                    Equations[i].LanguageVersion = EquationMigration.CurrentLanguageVersion;   // #1088
                    Save();
                    return Equations[i];
                }
            }

            var entry = new UserEquationEntry
            {
                Name = name, Source = source ?? string.Empty, UseCalcGen = useCalcGen,
                EscapeRadius = escapeRadius, Seed = seed,
                BailoutCondition = bailoutCondition, ColorInterior = colorInterior,
                BailoutReplacesModulus = bailoutReplacesModulus, Smoothing = smoothing,
                Samples = samples > 1 ? samples : 0, RunColour = runColour, RandomSeed = randomSeed,   // #2129
            };
            Equations.Add(entry);
            Save();
            return entry;
        }

        /// <summary>
        /// Sets the <see cref="UserEquationEntry.Promoted"/> flag on the named
        /// entry and persists. Returns true when the entry exists and state
        /// changed; false when no such entry or already in target state.
        /// </summary>
        public bool SetPromoted(string name, bool promoted)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            foreach (var e in Equations)
            {
                if (!e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                if (e.Promoted == promoted) return false;
                e.Promoted = promoted;
                Save();
                return true;
            }
            return false;
        }

        public bool Remove(string name)
        {
            for (int i = 0; i < Equations.Count; i++)
            {
                if (Equations[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    Equations.RemoveAt(i);
                    Save();
                    return true;
                }
            }
            return false;
        }

        public UserEquationEntry? GetByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            foreach (var e in Equations)
                if (e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return e;
            return null;
        }

        /// <summary>
        /// #27 Phase 5a — normalise saved equations onto the safe DSL while
        /// keeping them on the live-rendering path (<see cref="UserEquationEntry.UseCalcGen"/> off). The store is UI-free, so the translation (EquationPreprocessor →
        /// SandboxExpression, which live in higher layers) is injected:
        /// <paramref name="translate"/> returns the DSL text when a C# source
        /// translates and validates, or null to leave it as-is (no DSL form — it
        /// stays editable and the live path shows the DSL error).
        ///
        /// Two operations:
        /// <list type="bullet">
        /// <item>Rewrite a live (non-CalcGen) entry's C# source to its DSL form
        ///   (flag kept). Idempotent — an entry already stored as its own DSL is
        ///   skipped (the translation equals the source).</item>
        /// <item>When <paramref name="flipDslEntriesToUserEquation"/> is set (a
        ///   one-time corrective), turn <see cref="UserEquationEntry.UseCalcGen"/>
        ///   off on every entry (pre-#1088: move <c>Kind=Dsl</c> back to the
        ///   User Equation tab). A prior migration wrongly flipped entries to
        ///   <c>Dsl</c>, which routed them to an editor tab that does not render
        ///   live (only the CalcGen "Compile &amp; Load" codegen path) — the
        ///   safe interpreter renders the same DSL directly on the UserEquation
        ///   tab, so this restores default rendering. The DSL source is kept.</item>
        /// </list>
        ///
        /// Before the first change the current <c>userequations.json</c> is
        /// snapshotted via <see cref="UserDataBackup"/> so a user's original
        /// authored text is recoverable ([[feedback_no_save_over_examples]]).
        /// Returns the number of entries changed.
        /// </summary>
        public int MigrateUserEquationsToDsl(Func<string, string?> translate, bool flipDslEntriesToUserEquation)
        {
            if (translate == null) return 0;

            var flips = new List<UserEquationEntry>();
            var rewrites = new List<(UserEquationEntry Entry, string Dsl)>();

            foreach (var e in Equations)
            {
                if (flipDslEntriesToUserEquation && e.UseCalcGen)
                {
                    // Source is already DSL; just move it back to the live tab.
                    flips.Add(e);
                    continue;
                }
                if (e.UseCalcGen) continue;
                if (string.IsNullOrWhiteSpace(e.Source)) continue;
                string? dsl = translate(e.Source);
                if (string.IsNullOrWhiteSpace(dsl)) continue;   // no DSL form — leave it
                if (SourcesEqual(dsl!, e.Source)) continue;      // already DSL text — idempotent
                rewrites.Add((e, dsl!));
            }

            if (flips.Count == 0 && rewrites.Count == 0) return 0;

            // Snapshot the original file before the destructive change.
            UserDataBackup.SnapshotBeforeMigration(EquationsFile, "dslmigration");

            foreach (var e in flips) e.UseCalcGen = false;
            foreach (var (entry, dsl) in rewrites) entry.Source = dsl; // flag stays off
            Save();
            return flips.Count + rewrites.Count;
        }

        private static bool SourcesEqual(string? a, string? b)
            => string.Equals(
                (a ?? string.Empty).Replace("\r\n", "\n").Trim(),
                (b ?? string.Empty).Replace("\r\n", "\n").Trim(),
                StringComparison.Ordinal);
    }
}
