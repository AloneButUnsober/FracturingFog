// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/UserBulbStore.cs
//
// Singleton persistence for user-defined 3D bulb equations.  Each entry has a
// human-readable Name and the raw C# source body that UserBulbCalculator
// compiles.  Stored as JSON in %APPDATA%\FracturingFog\userbulbs.json.
//
// Mirrors UserEquationStore in spirit: lazy singleton, indented JSON,
// failures during load/save are non-fatal.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using FracturingFog.Abstractions;
using FracturingFog.Abstractions.Assets;

namespace FracturingFog.Models
{
    public sealed class UserBulbEntry : IJsonOnDeserialized
    {
        /// <summary>#1100 — the bulb language this entry is written in. 1 =
        /// before #1100 (-x^y meant (-x)^y); 2 = current. Entries made in code are
        /// current; a JSON entry WITHOUT the field is version 1, and the store
        /// upgrades it (BulbLanguageMigration, injected from Engine).</summary>
        [JsonIgnore]
        public int LanguageVersion { get; set; } = CurrentBulbLanguageVersion;

        /// <summary>Mirror of BulbLanguageMigration.CurrentLanguageVersion (the
        /// store can't reference Engine).</summary>
        public const int CurrentBulbLanguageVersion = 2;

        private bool _languageVersionRead;

        [JsonPropertyName("LanguageVersion")]
        public int? LanguageVersionJson
        {
            get => LanguageVersion;
            set { _languageVersionRead = true; LanguageVersion = value ?? 1; }
        }

        void IJsonOnDeserialized.OnDeserialized()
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

        /// <summary>
        /// #535 — when true, this (single-source) entry is offered in the User
        /// Bulb chain "+ Primitive" menu alongside the built-in folds/powers, so
        /// the user can drop their own equation into a chain. Only meaningful for
        /// a chain-free entry (a primitive is one step); the editor validates
        /// suitability before setting it. Defaults false; missing in legacy JSON
        /// deserialises to false.
        /// </summary>
        public bool ChainPrimitive { get; set; }

        /// <summary>
        /// Optional multi-step chain. When non-empty, the runtime uses the
        /// chain in preference to <see cref="Source"/> — see
        /// <c>FractalParameters.UserBulbChain</c>. Null/empty on legacy
        /// single-source entries.
        /// </summary>
        public List<UserBulbChainStep>? Chain { get; set; }

        /// <summary>
        /// Render/view/animation settings captured when the equation was saved
        /// (axis mode, Julia, camera, lights, colour driver, render budget,
        /// FOV, Time, named params). Applied on load so switching between saved
        /// equations restores each one's own settings — not just its source.
        /// Null on legacy entries saved before this field existed (load then
        /// leaves the current settings untouched, matching old behaviour). A
        /// field the snapshot omits goes back to its default on load (#2316). The
        /// nested snapshot's own <see cref="UserBulbSnapshot.Entry"/> is unused
        /// here and left empty to avoid self-reference.
        /// </summary>
        public UserBulbSnapshot? Settings { get; set; }

        /// <summary>#2316 — load this saved bulb onto <paramref name="p"/>: source, name, chain
        /// and its saved settings, a setting it does not carry going back to its default (see
        /// <see cref="UserBulbSnapshot.ApplyRenderFieldsTo"/>). One path for the User Bulb editor
        /// and the headless <c>--equation</c>, which before applied the source alone. A legacy
        /// entry with no Settings leaves the current settings, as before.</summary>
        public void ApplyTo(FractalParameters p)
        {
            p.UserBulbSource = Source;
            p.UserBulbName = Name;
            p.UserCodeOrigin = FracturingFog.Security.UserCodeOrigin.Interactive;   // the user's own library
            p.UserBulbChain.Clear();
            if (Chain != null)
                foreach (var s in Chain) p.UserBulbChain.Add(s.Clone());
            if (Settings != null)
            {
                Settings.ApplyRenderFieldsTo(p, resetMissing: true);
                // #281 — force the DE body (null clears a stale one: nulls are elided in the
                // snapshot, so absent and "explicitly none" look the same).
                p.UserBulbDeBody = Settings.DeBody;
                p.UserBulbDistanceBody = Settings.DistanceBody;   // #2228
            }
        }
    }

    public sealed class UserBulbStore
    {
        private static UserBulbStore? _instance;
        public static UserBulbStore Instance => _instance ??= new UserBulbStore();

        private UserBulbStore() { }

        public List<UserBulbEntry> Equations { get; } = new();

        /// <summary>#1100 — bulb-language upgrader (version 1 → current): returns
        /// the rewritten text, or null when unchanged. Set by Engine
        /// (BulbLanguageMigration.Register); while unset, legacy entries are left
        /// unstamped so a later load still upgrades them.</summary>
        public static Func<string?, string?>? LanguageUpgrader { get; set; }

        /// <summary>#1100 — upgrade entries (source and chain steps) saved under
        /// bulb-language version 1 so they render the same under the current
        /// rules. With <paramref name="persist"/>, snapshots the file first
        /// (UserDataBackup) and saves. Returns the number of texts rewritten;
        /// entries are stamped current either way, so a second run is a no-op.</summary>
        public int UpgradeLegacyEntries(bool persist)
        {
            var upgrade = LanguageUpgrader;
            if (upgrade == null) return 0;
            var legacy = Equations.FindAll(x => x.LanguageVersion < UserBulbEntry.CurrentBulbLanguageVersion);
            if (legacy.Count == 0) return 0;
            if (persist) UserDataBackup.SnapshotBeforeMigration(EquationsFile, "bulb-language-v2");
            int changed = 0;
            foreach (var e in legacy)
            {
                if (upgrade(e.Source) is { } src) { e.Source = src; changed++; }
                if (e.Chain != null)
                    foreach (var st in e.Chain)
                        if (upgrade(st.Source) is { } s2) { st.Source = s2; changed++; }
                e.LanguageVersion = UserBulbEntry.CurrentBulbLanguageVersion;
            }
            if (persist) Save();
            return changed;
        }

        private static string SettingsDir => AppDataPaths.Root;

        private static string EquationsFile =>
            Path.Combine(SettingsDir, "userbulbs.json");

        private static JsonSerializerOptions BuildJsonOptions() => new()
        {
            WriteIndented = true,
        };

        /// <summary>
        /// Options for the .fbulb snapshot envelope. Nullable knobs are
        /// elided on write so a snapshot only persists what the producer
        /// actually set, keeping files small + forward-compatible.
        /// </summary>
        private static JsonSerializerOptions BuildSnapshotOptions() => new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        // #966 — preserves entries this build could not read across Load/Save.
        private readonly TolerantJsonList<UserBulbEntry> _persisted = new();

        /// <summary>Entries in userbulbs.json this build could not read (kept on disk).</summary>
        public int UnreadableCount => _persisted.UnreadableCount;

        public void Load()
        {
            try
            {
                Equations.Clear();
                if (!File.Exists(EquationsFile))
                {
                    SeedDefaults();
                    Save();
                    return;
                }

                // #966 — per-entry load; entries this build can't read are kept in
                // _persisted and written back by every Save below (an unparseable
                // file is snapshotted first).
                foreach (var e in _persisted.LoadFile(EquationsFile, BuildJsonOptions()))
                    if (!string.IsNullOrWhiteSpace(e.Name)) Equations.Add(e);

                if (Equations.Count == 0)
                {
                    SeedDefaults();
                    Save();
                }
                else
                {
                    UpgradeLegacyEntries(persist: true);   // #1100
                    // Pre-existing userbulbs.json may be missing newly-shipped
                    // built-ins (Phase B.3 hybrids) and/or still hold the
                    // pre-Phase-2b raw-C# built-in bodies. Merge/repair, then
                    // upgrade untouched built-ins to the safe DSL; persist if
                    // anything changed so the user sees it on next load too.
                    bool changed = TopUpBuiltins();
                    changed |= MigrateBuiltinsToDsl();
                    changed |= PinMandelboxSettings();   // #2316
                    if (changed)
                    {
                        // #27 Phase 5a — the DSL migration rewrites stored
                        // built-in bodies in place; snapshot the original file
                        // first so it is recoverable independent of the rolling
                        // AtomicFile .bak.
                        UserDataBackup.SnapshotBeforeMigration(EquationsFile, "dslmigration");
                        Save();
                    }
                }
            }
            catch
            {
                Equations.Clear();
                SeedDefaults();
            }
        }

        // #27 Phase 2b — built-in preset bodies migrated from raw C# to the
        // safe DSL (SandboxBulbExpression). new Vec3 -> vec, Vec3.Fn/Math.Fn ->
        // lowercase builtins, member .X -> .x, `var`/`if` -> let/ternary. Each
        // built-in pins Compiler = Sandbox so it runs on the interpreter
        // regardless of the global default. Parity with the old C# math is
        // proven by SandboxBulbDslAuditTests. See [[project_usercode_surface_reduction]].
        internal const string DslSquare = "vec(z.x*z.x - z.y*z.y - z.z*z.z, 2*z.x*z.y, 2*z.x*z.z) + c";

        /// <summary>#1405 — the source the User Bulb editor starts from when the
        /// parameters hold none: the built-in square triplex, in the Sandbox DSL the
        /// calculator compiles (the editor's old C# default no longer compiled).</summary>
        public const string DefaultSource = DslSquare;
        internal const string DslBulb8 = "z^8 + c";
        internal const string DslBulb4 = "z^4 + c";
        internal const string DslSin = "sin(z)*1.5 + c";
        internal const string DslAbs8 = "abs(z)^8 + c";
        internal const string DslMandelbox = "spherefold(boxfold(z, 1.0), 0.5, 1.0)*2.0 + c";
        internal const string DslCoshSin = "sin(z)*cosh(z) + c";
        internal const string DslBreathing = "z^(4 + 2*sin(t)) + c";
        internal const string DslFoldedAbsY = "absy(z)^8 + c";
        internal const string DslReflected =
            "let w = vec(abs(z.x), abs(z.y), z.z) in " +
            "vec(w.x*w.x - w.y*w.y - w.z*w.z, 2*w.x*w.y, 2*w.x*w.z) + c";
        internal const string DslHybridMbox = "(spherefold(boxfold(z, 1.0), 0.5, 1.0)*2.0 + c)^8.0 + c";
        internal const string DslHybridMenger = "z^8.0 + c";
        internal const string DslKifsSinglePass =
            "// Single-pass fallback — chain form below carries fold/rot/scale.\n" +
            "// Needs DE Mode = Scalar KIFS (scale 3): the per-iteration rotation\n" +
            "// defeats the numerical-Jacobian DE.\n" +
            "let v0 = abs(z) in\n" +
            "let v1 = (v0.x - v0.y < 0 ? vec(v0.y, v0.x, v0.z) : v0) in\n" +
            "let v2 = (v1.x - v1.z < 0 ? vec(v1.z, v1.y, v1.x) : v1) in\n" +
            "let v3 = (v2.y - v2.z < 0 ? vec(v2.x, v2.z, v2.y) : v2) in\n" +
            "rot(v3, vec(0, 1, 0), 0.3) * 3.0 - vec(2, 2, 0)";
        internal const string DslQuatJulia =
            "// Switch Axis Mode -> Quat + Julia Mode on in the editor.\n" +
            "// Triplex squared map; c held constant by Julia mode.\n" +
            "vec(z.x*z.x - z.y*z.y - z.z*z.z, 2*z.x*z.y, 2*z.x*z.z) + c";

        // #282 — Amoser complex-sine, a non-escaping (pseudo-Kleinian) map. The
        // trajectory never leaves a bounded slab, so the escape-time estimators
        // do not apply; it renders only under the NonEscaping DE (#279/#280) with
        // the author's analytic dr recurrence (#281). Step + dr body + params +
        // NonEscaping knobs are shipped together so the preset is one-click.
        public const string DslAmoserStep =
            "vec(sin(z.x)*cosh(z.y), cos(z.x)*cos(z.z)*sinh(z.y), sin(z.z)*cosh(z.y)) + c";
        // Analytic dr: the runner owns de = min(1/dr) + DEMultiplier; the body
        // returns only the next dr. The dominant stretch is the cosh growth along
        // the sinh/cosh axis; StretchMax floors it, StretchScale trims it.
        public const string DslAmoserDeBody =
            "let ez = exp(z.z) in " +
            "let s = max(StretchMax, StretchScale*sqrt(0.5*(ez*ez + 1/(ez*ez)))) in " +
            "drScale*s*dr + drOffset";

        /// <summary>Snapshot for the Amoser preset: NonEscaping DE mode + dr body
        /// + the four params the body reads, pinned to the Sandbox compiler.
        /// worldUp is hard-coded +Y in the UserBulb camera, so the forum's
        /// Up=(0,0,1) framing is not literally reproducible; distance is set for
        /// a sensible default view.</summary>
        private static UserBulbSnapshot AmoserSettings() => SandboxPin(new UserBulbSnapshot
        {
            AxisMode = UserBulbAxisModeKind.Vec3,
            DEMode = UserBulbDEModeKind.NonEscaping,
            DeBody = DslAmoserDeBody,
            NonEscDEMultiplier = 0.5,
            NonEscStabilityAxis = 1,      // clamp on y (the cosh/sinh axis)
            NonEscStabilityLimit = 8.0,
            Iterations = 8,
            CameraDistance = 12.0,
            Params = new List<UserBulbParam>
            {
                new() { Name = "StretchScale", Value = 0.81, Min = 0.1, Max = 2.0 },
                new() { Name = "StretchMax",   Value = 1.04, Min = 1.0, Max = 4.0 },
                new() { Name = "drScale",      Value = 1.0,  Min = 0.1, Max = 2.0 },
                new() { Name = "drOffset",     Value = 1.0,  Min = 0.0, Max = 4.0 },
            },
        });

        public const string AmoserName = "Amoser complex-sine (non-escaping DE)";

        // #2228 — Pupukuusikko's Amazing Octahedron (fractalforums.org, topic 5705, 2026-12-09): a
        // variant of Tom Lowe's Amazing Box (Mandelbox, 2010) with a pure sphere inversion BEFORE
        // the box fold, drawn as a running minimum of the distance to a sphere shell. Formula and
        // values as passed on by the project owner (Docs/Resources-Bibliography.md).
        public const string DslOctahedronStep =
            "// Sphere inversion, then box fold, scale and + c (Pupukuusikko's Amazing Octahedron)\n" +
            "let k = MaxR*MaxR/max(dot(z, z), MinR*MinR) in\n" +
            "boxfold(z*k, Fold)*Scale + c";
        public const string DslOctahedronDeBody =
            "let k = MaxR*MaxR/max(dot(z, z), MinR*MinR) in\n" +
            "abs(Scale)*k*dr + offset";
        /// <summary>#2228 — the "Shell" distance body: how far the iterate is from the sphere of
        /// radius <see cref="ShellRadiusParam"/>, seen through the running derivative.</summary>
        public const string DslShellDistanceBody = "abs(length(z) - ShellRadius) / dr";
        public const string ShellRadiusParam = "ShellRadius";
        public const double ShellRadiusDefault = 0.32;

        private static UserBulbSnapshot OctahedronSettings() => SandboxPin(new UserBulbSnapshot
        {
            AxisMode = UserBulbAxisModeKind.Vec3,
            DEMode = UserBulbDEModeKind.NonEscaping,
            DeBody = DslOctahedronDeBody,
            DistanceBody = DslShellDistanceBody,
            NonEscDEMultiplier = 0.5,
            NonEscStabilityLimit = 0,     // no axis clamp: the inversion brings far points back
            Iterations = 30,
            MaxSteps = 256,
            Epsilon = 0.001,
            CameraDistance = 2.0,
            ColorDriver = BulbColorDriver.FinalMagnitude,   // shows the form; step depth is noise here
            Params = new List<UserBulbParam>
            {
                new() { Name = "Scale", Value = 1.0,   Min = -5,  Max = 5 },
                new() { Name = "Fold",  Value = 0.56,  Min = 0,   Max = 2 },
                new() { Name = "MinR",  Value = 1e-10, Min = 0,   Max = 1 },
                new() { Name = "MaxR",  Value = 1.0,   Min = 0.1, Max = 3 },
                new() { Name = ShellRadiusParam, Value = ShellRadiusDefault, Min = 0, Max = 2 },
            },
        });

        public const string OctahedronName = "Amazing Octahedron (running shell DE)";

        /// <summary>#2228 — a fresh copy of the Amazing Octahedron built-in.</summary>
        public static UserBulbEntry OctahedronEntry() => new()
            { Name = OctahedronName, Source = DslOctahedronStep, Settings = OctahedronSettings() };

        /// <summary>Fresh snapshot that pins the safe DSL compiler. Merges onto
        /// an existing snapshot when a built-in already carries settings.</summary>
        private static UserBulbSnapshot SandboxPin(UserBulbSnapshot? existing = null)
        {
            var s = existing ?? new UserBulbSnapshot();
            s.Compiler = UserBulbCompilerKind.Sandbox;
            return s;
        }

        /// <summary>#2316 — the Mandelbox built-in's own settings. At the bulb defaults (8
        /// iterations, bailout 16, cull r 2.5) most of the cull sphere never escapes in 8 steps,
        /// so the march stopped on the sphere: a ball with the box showing on it. The scale-2 box
        /// reaches about 7.7 from the centre (its body diagonal), so cull r 8.5 and the camera at
        /// 18; 16 iterations and bailout 100 let outside points escape; KIFS scale 2 is the
        /// scalar running-derivative estimator the guide recommends for Mandelbox (same
        /// silhouette as the numerical one, about 8x faster).</summary>
        public static UserBulbSnapshot MandelboxSettings() => new()
        {
            Iterations = 16,
            Bailout = 100,
            CullRadius = 8.5,
            CameraDistance = 18,
            KifsScale = 2.0,
        };

        /// <summary>#2316 — give an existing store's untouched Mandelbox built-in its settings
        /// (seeded before them with none). Untouched = the shipped DSL body and no render
        /// settings of its own; a user's edit or save over it is left alone.</summary>
        private bool PinMandelboxSettings()
        {
            var e = GetByName("Mandelbox");
            if (e == null || !SourcesEqual(e.Source, DslMandelbox)) return false;
            var s = e.Settings;
            if (s != null && (s.Iterations != null || s.CullRadius != null || s.KifsScale != null
                              || s.Bailout != null || s.CameraDistance != null)) return false;
            var pinned = MandelboxSettings();
            pinned.Compiler = s?.Compiler ?? UserBulbCompilerKind.Sandbox;
            e.Settings = pinned;
            return true;
        }

        private void SeedDefaults()
        {
            Equations.Add(new UserBulbEntry { Name = "Square triplex (z*z + c)",
                Source = DslSquare, Settings = SandboxPin() });
            Equations.Add(new UserBulbEntry { Name = "Mandelbulb p=8",
                Source = DslBulb8, Settings = SandboxPin() });
            Equations.Add(new UserBulbEntry { Name = "Mandelbulb p=4",
                Source = DslBulb4, Settings = SandboxPin() });
            Equations.Add(new UserBulbEntry { Name = "Sin-bulb",
                Source = DslSin, Settings = SandboxPin() });
            Equations.Add(new UserBulbEntry { Name = "Abs-bulb p=8",
                Source = DslAbs8, Settings = SandboxPin() });
            Equations.Add(new UserBulbEntry { Name = "Mandelbox",
                Source = DslMandelbox, Settings = SandboxPin(MandelboxSettings()) });
            Equations.Add(new UserBulbEntry { Name = "Cosh × Sin bulb",
                Source = DslCoshSin, Settings = SandboxPin() });
            Equations.Add(new UserBulbEntry { Name = "Animated breathing bulb (uses t)",
                Source = DslBreathing, Settings = SandboxPin() });
            Equations.Add(new UserBulbEntry { Name = "Folded abs-Y bulb",
                Source = DslFoldedAbsY, Settings = SandboxPin() });
            Equations.Add(new UserBulbEntry { Name = "Reflected triplex",
                Source = DslReflected, Settings = SandboxPin() });

            // Phase B.3 hybrid chains. Source kept as a single-pass fallback
            // for legacy loaders; Chain is the canonical form and overrides
            // Source at runtime.
            Equations.Add(new UserBulbEntry
            {
                Name = "Hybrid: Mandelbox + Mandelbulb",
                Source = DslHybridMbox,
                Chain = UserBulbChainPrimitives.MandelboxBulbHybrid(),
                Settings = SandboxPin(),
            });
            Equations.Add(new UserBulbEntry
            {
                Name = "Hybrid: Menger + Mandelbulb",
                Source = DslHybridMenger,
                Chain = UserBulbChainPrimitives.MengerBulbHybrid(),
                Settings = SandboxPin(),
            });

            // Wave 4.11 — pure KIFS folds + Quat-Julia preset.
            Equations.Add(new UserBulbEntry
            {
                Name = "Menger sponge step",
                Source = UserBulbChainPrimitives.GetById(UserBulbChainPrimitives.IdMenger)!.Source,
                Settings = SandboxPin(),
            });
            Equations.Add(new UserBulbEntry
            {
                Name = "Sierpinski tetrahedron",
                Source = UserBulbChainPrimitives.GetById(UserBulbChainPrimitives.IdSierpinski)!.Source,
                Settings = SandboxPin(),
            });
            Equations.Add(new UserBulbEntry
            {
                Name = "Kaleidoscopic IFS (fold + rot + scale)",
                Source = DslKifsSinglePass,
                Chain = UserBulbChainPrimitives.KaleidoscopicIfsChain(),
                Settings = SandboxPin(new UserBulbSnapshot
                {
                    KifsScale = UserBulbChainPrimitives.KaleidoscopicIfsScale,
                    CameraDistance = 3.0,
                    Iterations = 12,
                }),
            });
            Equations.Add(new UserBulbEntry
            {
                Name = "Quaternion Julia (Quat mode, set Julia c)",
                Source = DslQuatJulia,
                Settings = SandboxPin(),
            });

            // #282 — Amoser complex-sine non-escaping preset.
            Equations.Add(new UserBulbEntry
            {
                Name = AmoserName,
                Source = DslAmoserStep,
                Settings = AmoserSettings(),
            });
            Equations.Add(OctahedronEntry());   // #2228
        }

        /// <summary>
        /// Appends any built-in entry not already present by name. Used to
        /// merge new built-ins (e.g. Phase B.3 hybrids) into a userbulbs.json
        /// that predates them. Also repairs hybrid chains shipped in earlier
        /// builds whose later steps read original pixel `z` instead of the
        /// prior fold output (rendered identical to a plain Mandelbulb).
        /// Returns true when at least one entry was added or repaired.
        /// </summary>
        private bool TopUpBuiltins()
        {
            bool changed = false;
            void Ensure(string name, Func<UserBulbEntry> factory)
            {
                if (GetByName(name) is not null) return;
                Equations.Add(factory());
                changed = true;
            }
            void Repair(string name, string priorOutputName, Func<List<UserBulbChainStep>> rebuild)
            {
                var entry = GetByName(name);
                if (entry?.Chain == null || entry.Chain.Count < 2) return;
                // Buggy first cut: step 1 produced <priorOutputName>, step 2
                // used `z` directly. Detect by absence of the prior name in
                // step 2's source.
                if (entry.Chain[1].Source.Contains(priorOutputName)) return;
                entry.Chain = rebuild();
                changed = true;
            }

            Ensure("Hybrid: Mandelbox + Mandelbulb", () => new UserBulbEntry
            {
                Name = "Hybrid: Mandelbox + Mandelbulb",
                Source = DslHybridMbox,
                Chain = UserBulbChainPrimitives.MandelboxBulbHybrid(),
                Settings = SandboxPin(),
            });
            Ensure("Hybrid: Menger + Mandelbulb", () => new UserBulbEntry
            {
                Name = "Hybrid: Menger + Mandelbulb",
                Source = DslHybridMenger,
                Chain = UserBulbChainPrimitives.MengerBulbHybrid(),
                Settings = SandboxPin(),
            });
            Ensure("Menger sponge step", () => new UserBulbEntry
            {
                Name = "Menger sponge step",
                Source = UserBulbChainPrimitives.GetById(UserBulbChainPrimitives.IdMenger)!.Source,
                Settings = SandboxPin(),
            });
            Ensure("Sierpinski tetrahedron", () => new UserBulbEntry
            {
                Name = "Sierpinski tetrahedron",
                Source = UserBulbChainPrimitives.GetById(UserBulbChainPrimitives.IdSierpinski)!.Source,
                Settings = SandboxPin(),
            });
            Ensure("Kaleidoscopic IFS (fold + rot + scale)", () => new UserBulbEntry
            {
                Name = "Kaleidoscopic IFS (fold + rot + scale)",
                Source = DslKifsSinglePass,
                Chain = UserBulbChainPrimitives.KaleidoscopicIfsChain(),
                Settings = SandboxPin(new UserBulbSnapshot
                {
                    KifsScale = UserBulbChainPrimitives.KaleidoscopicIfsScale,
                    CameraDistance = 3.0,
                    Iterations = 12,
                }),
            });
            Ensure("Quaternion Julia (Quat mode, set Julia c)", () => new UserBulbEntry
            {
                Name = "Quaternion Julia (Quat mode, set Julia c)",
                Source = DslQuatJulia,
                Settings = SandboxPin(),
            });
            Ensure(AmoserName, () => new UserBulbEntry
            {
                Name = AmoserName,
                Source = DslAmoserStep,
                Settings = AmoserSettings(),
            });
            Ensure(OctahedronName, OctahedronEntry);   // #2228
            Repair("Hybrid: Mandelbox + Mandelbulb",
                   UserBulbChainPrimitives.IdMandelbox,
                   UserBulbChainPrimitives.MandelboxBulbHybrid);
            Repair("Hybrid: Menger + Mandelbulb",
                   UserBulbChainPrimitives.IdMenger,
                   UserBulbChainPrimitives.MengerBulbHybrid);

            // Second repair pass: Menger hybrid shipped in an earlier build
            // composed bulb-pow without contracting the scale-3 fold output,
            // which escaped past bailout on iter 0 → solid-colour render.
            // Detect by absence of the contraction factor `* 0.3` in step 2
            // and re-seed from the current factory.
            {
                var entry = GetByName("Hybrid: Menger + Mandelbulb");
                if (entry?.Chain != null && entry.Chain.Count >= 2
                    && !entry.Chain[1].Source.Contains("* 0.3"))
                {
                    entry.Chain = UserBulbChainPrimitives.MengerBulbHybrid();
                    changed = true;
                }
            }

            // Kaleidoscopic-IFS repair: earlier builds shipped a Sierpinski-fold
            // chain with per-iteration rotation, which is invisible under the
            // numerical DE and carries no KIFS-scale setting → renders as a
            // sparse speck. Re-seed to the Menger-fold chain and attach the
            // Scalar-KIFS settings. Detect by a chain lacking the KIFS-scale
            // setting or still using the old rotation-of-Sierpinski step.
            {
                var entry = GetByName("Kaleidoscopic IFS (fold + rot + scale)");
                bool needsFix = entry?.Chain is { Count: > 0 }
                    && (entry.Settings?.KifsScale is not > 0.0
                        || (entry.Chain.Count > 1 && entry.Chain[1].Source.Contains(UserBulbChainPrimitives.IdSierpinski)));
                if (needsFix)
                {
                    entry!.Chain = UserBulbChainPrimitives.KaleidoscopicIfsChain();
                    entry.Settings = new UserBulbSnapshot
                    {
                        KifsScale = UserBulbChainPrimitives.KaleidoscopicIfsScale,
                        CameraDistance = 3.0,
                        Iterations = 12,
                    };
                    changed = true;
                }
            }

            // Un-corruption pass: a prior build overwrote this built-in with a
            // Hamilton `z*z + c` square plus a forced Julia-c / Quat Settings
            // snapshot that raymarched to a solid ball, and persisted it into
            // userbulbs.json — so the damage survived rebuilds. Restore the
            // original Vec3-triplex source with no forced Settings (the user
            // drives Axis Mode = Quat + Julia c in the editor, as before).
            // Self-limiting: after the reset the source no longer matches and
            // Settings is null, so it never fires again. Scoped to the built-in
            // name only, so user-authored equations are never touched.
            {
                var q = GetByName("Quaternion Julia (Quat mode, set Julia c)");
                // Detect the past corruption by its Hamilton `z*z + c` square
                // (the correct triplex uses z.x*z.x…). #27 Phase 2b: the reset
                // target is now the DSL triplex with the Sandbox compiler pin —
                // the old `Settings != null` clause was dropped because a
                // legitimate entry now always carries a pin snapshot.
                if (q != null && q.Source.Contains("z*z + c"))
                {
                    q.Source = DslQuatJulia;
                    q.Chain = null;
                    q.Settings = SandboxPin();
                    changed = true;
                }
            }
            return changed;
        }

        // #27 Phase 2b — single-source built-ins whose stored body may still be
        // the pre-migration raw C#. Keyed by the exact shipped C# so a user's
        // own edit (any other text) is preserved, honouring the read-only
        // built-in contract [[feedback_no_save_over_examples]]. Chain-bearing
        // built-ins re-seed to DSL on a fresh install; a stored raw-C# body a
        // user never edited that predates DSL no longer runs (Phase 3 removed
        // the Roslyn path) — the user re-picks the DSL built-in.
        private static readonly (string Name, string OldCs, string NewDsl)[] _dslMigrations =
        {
            ("Square triplex (z*z + c)",
             "return new Vec3(\n    z.X*z.X - z.Y*z.Y - z.Z*z.Z,\n    2*z.X*z.Y,\n    2*z.X*z.Z) + c;", DslSquare),
            ("Mandelbulb p=8", "return Vec3.Pow(z, 8) + c;", DslBulb8),
            ("Mandelbulb p=4", "return Vec3.Pow(z, 4) + c;", DslBulb4),
            ("Sin-bulb", "return Vec3.Sin(z) * 1.5 + c;", DslSin),
            ("Abs-bulb p=8", "return Vec3.Pow(Vec3.Abs(z), 8) + c;", DslAbs8),
            ("Mandelbox",
             "var v = Vec3.SphereFold(Vec3.BoxFold(z, 1.0), 0.5, 1.0);\nreturn v * 2.0 + c;", DslMandelbox),
            ("Cosh × Sin bulb", "return Vec3.Sin(z) * Vec3.Cosh(z) + c;", DslCoshSin),
            ("Animated breathing bulb (uses t)", "return Vec3.Pow(z, 4 + 2*Math.Sin(t)) + c;", DslBreathing),
            ("Folded abs-Y bulb", "return Vec3.Pow(Vec3.AbsY(z), 8) + c;", DslFoldedAbsY),
            ("Reflected triplex",
             "var w = new Vec3(Math.Abs(z.X), Math.Abs(z.Y), z.Z);\nreturn new Vec3(w.X*w.X - w.Y*w.Y - w.Z*w.Z, 2*w.X*w.Y, 2*w.X*w.Z) + c;", DslReflected),
        };

        /// <summary>Upgrade untouched built-in bodies from raw C# to the safe
        /// DSL and pin the Sandbox compiler. Only rewrites an entry whose stored
        /// source still exactly matches the shipped C# (or the new DSL awaiting
        /// a pin) — a user edit differs and is left alone. Idempotent: skips
        /// entries already pinned to Sandbox. Returns true if anything changed.</summary>
        private bool MigrateBuiltinsToDsl()
        {
            bool changed = false;
            foreach (var (name, oldCs, newDsl) in _dslMigrations)
            {
                var e = GetByName(name);
                if (e == null) continue;
                if (e.Settings?.Compiler == UserBulbCompilerKind.Sandbox) continue;
                if (!SourcesEqual(e.Source, oldCs) && !SourcesEqual(e.Source, newDsl)) continue;
                e.Source = newDsl;
                e.Settings = SandboxPin(e.Settings);
                changed = true;
            }
            return changed;
        }

        private static bool SourcesEqual(string? a, string? b)
            => string.Equals(
                (a ?? string.Empty).Replace("\r\n", "\n").Trim(),
                (b ?? string.Empty).Replace("\r\n", "\n").Trim(),
                StringComparison.Ordinal);

        /// <summary>
        /// #27 / #211 — one-time upgrade of saved <b>user-authored</b> raw-C# bulbs
        /// to the safe DSL, the bulb analogue of
        /// <see cref="UserEquationStore.MigrateUserEquationsToDsl"/>. Skips entries
        /// already pinned to <see cref="UserBulbCompilerKind.Sandbox"/> (idempotent).
        /// For a chain-bearing entry the chain is authoritative: it must translate
        /// in full (<paramref name="translateChain"/> returns the rewritten steps or
        /// null) or the entry is left editable; its single-pass fallback
        /// <see cref="UserBulbEntry.Source"/> is upgraded best-effort. A chain-free
        /// entry migrates only when its Source translates. The translators are
        /// injected because the DSL lives in Engine, which this UI-free layer does
        /// not reference; each is expected to translate <i>and validate</i> (parse)
        /// so a body the grammar still rejects returns null and is left alone.
        /// Backup-guarded (one snapshot before the first rewrite). Returns the
        /// number of entries changed.
        /// </summary>
        public int MigrateUserBulbsToDsl(
            Func<string, string?> translateBody,
            Func<List<UserBulbChainStep>, List<UserBulbChainStep>?> translateChain)
        {
            if (translateBody == null || translateChain == null) return 0;

            var pending = new List<(UserBulbEntry Entry, string? Source, List<UserBulbChainStep>? Chain)>();
            foreach (var e in Equations)
            {
                if (e.Settings?.Compiler == UserBulbCompilerKind.Sandbox) continue; // idempotent

                if (e.Chain is { Count: > 0 })
                {
                    var newChain = translateChain(e.Chain);
                    if (newChain == null) continue;                 // authoritative chain must translate
                    string? newSrc = string.IsNullOrWhiteSpace(e.Source) ? null : translateBody(e.Source);
                    pending.Add((e, newSrc, newChain));             // fallback Source upgraded best-effort
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(e.Source)) continue;
                    string? newSrc = translateBody(e.Source);
                    if (string.IsNullOrWhiteSpace(newSrc)) continue; // no DSL form — leave editable
                    pending.Add((e, newSrc, null));
                }
            }

            if (pending.Count == 0) return 0;

            UserDataBackup.SnapshotBeforeMigration(EquationsFile, "userbulbdsl");
            foreach (var (entry, source, chain) in pending)
            {
                if (source != null) entry.Source = source;
                if (chain != null) entry.Chain = chain;
                entry.Settings = SandboxPin(entry.Settings);
            }
            Save();
            return pending.Count;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                FracturingFog.Abstractions.Assets.AssetStamps.Observe(FracturingFog.Abstractions.Assets.AssetKind.UserBulb, Equations, x => x.Name);   // #2070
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
        /// stored entry, or null if name is blank. Chain is cloned per-step
        /// so the caller can keep mutating its own list afterwards; null/empty
        /// chain clears any prior chain on a replaced entry.
        /// </summary>
        public UserBulbEntry? SaveEquation(string name, string source, IReadOnlyList<UserBulbChainStep>? chain = null, UserBulbSnapshot? settings = null)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;

            List<UserBulbChainStep>? chainCopy = null;
            if (chain != null && chain.Count > 0)
            {
                chainCopy = new List<UserBulbChainStep>(chain.Count);
                foreach (var s in chain) chainCopy.Add(s.Clone());
            }

            for (int i = 0; i < Equations.Count; i++)
            {
                if (Equations[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    Equations[i].Source = source ?? string.Empty;
                    Equations[i].Chain = chainCopy;
                    Equations[i].Settings = settings;
                    Equations[i].LanguageVersion = UserBulbEntry.CurrentBulbLanguageVersion;   // #1100
                    Save();
                    return Equations[i];
                }
            }

            var entry = new UserBulbEntry { Name = name, Source = source ?? string.Empty, Chain = chainCopy, Settings = settings };
            Equations.Add(entry);
            Save();
            return entry;
        }

        /// <summary>
        /// Sets the <see cref="UserBulbEntry.Promoted"/> flag on the named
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

        /// <summary>
        /// #535 — sets the <see cref="UserBulbEntry.ChainPrimitive"/> flag on the
        /// named entry and persists. Returns true when the entry exists and the
        /// state changed; false when no such entry or already in target state.
        /// Suitability (single-source, parses as a Vec3 step) is the caller's job.
        /// </summary>
        public bool SetChainPrimitive(string name, bool chainPrimitive)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            foreach (var e in Equations)
            {
                if (!e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                if (e.ChainPrimitive == chainPrimitive) return false;
                e.ChainPrimitive = chainPrimitive;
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

        public UserBulbEntry? GetByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            foreach (var e in Equations)
                if (e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return e;
            return null;
        }

        /// <summary>Export one entry to a .fbulb JSON file (bare entry only —
        /// no runtime knobs). Retained for legacy callers; new code should
        /// build a <see cref="UserBulbSnapshot"/> and call
        /// <see cref="ExportSnapshot"/> to also capture axis mode / Julia /
        /// camera / lights / colour / view.</summary>
        public bool ExportEntry(string name, string filePath)
        {
            var entry = GetByName(name);
            if (entry == null) return false;
            try
            {
                File.WriteAllText(filePath, JsonSerializer.Serialize(entry, BuildJsonOptions()));
                return true;
            }
            catch { return false; }
        }

        /// <summary>Import a bare .fbulb entry JSON file. Renames on collision
        /// (suffix N). Snapshot-aware import lives in
        /// <see cref="ImportSnapshot"/>.</summary>
        public UserBulbEntry? ImportEntry(string filePath)
        {
            try
            {
                string json = FracturingFog.Abstractions.ImportedJson.ReadFile(filePath);
                var entry = JsonSerializer.Deserialize<UserBulbEntry>(json, BuildJsonOptions());
                if (entry == null || string.IsNullOrWhiteSpace(entry.Name)) return null;
                MergeImportedEntry(entry);
                return entry;
            }
            catch { return null; }
        }

        /// <summary>
        /// Write a full snapshot (entry + runtime knobs) as .fbulb JSON.
        /// Returns false on I/O error or null snapshot. Caller owns building
        /// the snapshot from the live FractalParameters; the store keeps no
        /// hidden state.
        /// </summary>
        public bool ExportSnapshot(UserBulbSnapshot snapshot, string filePath)
        {
            if (snapshot is null) return false;
            try
            {
                File.WriteAllText(filePath,
                    JsonSerializer.Serialize(snapshot, BuildSnapshotOptions()));
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Read a .fbulb file and import its first entry. Convenience wrapper
        /// over <see cref="ImportSnapshots"/> for callers that only care about
        /// one entry; note a multi-entry file still imports in full. Returns
        /// null on parse failure or when no element carried an entry name.
        /// </summary>
        public UserBulbSnapshot? ImportSnapshot(string filePath)
        {
            var all = ImportSnapshots(filePath);
            return all.Count > 0 ? all[0] : null;
        }

        /// <summary>
        /// Read a .fbulb file and import every entry it holds. Recognises the
        /// Wave 4.13 snapshot envelope (Version + Entry + nullable knobs),
        /// pre-4.13 bare-entry JSON (legacy format produced by
        /// <see cref="ExportEntry"/>) — the latter yields a snapshot with only
        /// Entry populated — and a JSON array of either form. Each entry is
        /// renamed on name collision before being added, and entries merge in
        /// file order. Returns the imported snapshots, empty on parse failure
        /// or when no element carried an entry name.
        /// </summary>
        public IReadOnlyList<UserBulbSnapshot> ImportSnapshots(string filePath)
        {
            try
            {
                string json = FracturingFog.Abstractions.ImportedJson.ReadFile(filePath);
                var imported = new List<UserBulbSnapshot>();
                foreach (var element in AssetJsonFile.SplitEntries(json))
                {
                    var snapshot = TryParseSnapshot(element);
                    if (snapshot?.Entry is null || string.IsNullOrWhiteSpace(snapshot.Entry.Name))
                        continue;
                    MergeImportedEntry(snapshot.Entry);
                    imported.Add(snapshot);
                }
                return imported;
            }
            catch { return Array.Empty<UserBulbSnapshot>(); }
        }

        private static UserBulbSnapshot? TryParseSnapshot(string json)
        {
            // Peek root shape: snapshot envelopes carry a "Version" property;
            // bare entries do not. Cheaper than two failed full deserialises.
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            if (root.TryGetProperty("Version", out _) && root.TryGetProperty("Entry", out _))
                return JsonSerializer.Deserialize<UserBulbSnapshot>(json, BuildSnapshotOptions());

            // Legacy: bare UserBulbEntry JSON. Wrap in a snapshot so callers
            // get one return shape.
            var entry = JsonSerializer.Deserialize<UserBulbEntry>(json, BuildJsonOptions());
            if (entry is null) return null;
            return new UserBulbSnapshot
            {
                Version = 0, // 0 = legacy, distinguishable from 1 = envelope.
                Entry = entry,
            };
        }

        private void MergeImportedEntry(UserBulbEntry entry)
        {
            string baseName = entry.Name;
            int suffix = 1;
            while (GetByName(entry.Name) != null)
            {
                entry.Name = $"{baseName} ({suffix++})";
            }
            Equations.Add(entry);
            Save();
        }
    }
}
