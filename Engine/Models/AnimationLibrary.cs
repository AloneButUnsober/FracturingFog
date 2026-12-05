// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Models/AnimationLibrary.cs
//
// Singleton library of user-defined animation assets, persisted to JSON in
// %APPDATA%\FracturingFog\animations.json.
//
// Mirrors UserColorThemeLibrary / FractalRegionLibrary:
//   * Singleton, lazy-initialised on first access.
//   * System.Text.Json with indented output for human-editable files.
//   * Failures during load/save are non-fatal. #964: load is per-entry — an
//     entry this build can't read (e.g. a FractalType from a newer/other
//     build) is skipped but kept verbatim and written back on Save, and an
//     unparseable file is backed up before anything can overwrite it.
//
// Built-in defaults (e.g. the existing Julia C orbit, plus a few sensible
// procedural motion presets) ship in-source via the BuiltInAnimations() seed
// and are merged into the library on first load.

using FracturingFog.Abstractions;
using FracturingFog.Abstractions.Animation;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FracturingFog.Models
{
    /// <summary>Singleton library of saved <see cref="AnimationData"/>
    /// entries. Animation Roadmap Phase 2 deliverable.</summary>
    public sealed class AnimationLibrary
    {
        // ── Singleton ─────────────────────────────────────────────────────────

        private static AnimationLibrary? _instance;

        public static AnimationLibrary Instance
            => _instance ??= new AnimationLibrary();

        private AnimationLibrary() { }

        // ── Storage paths ─────────────────────────────────────────────────────

        private static string SettingsDir => AppDataPaths.Root;

        private static string AnimationsFile =>
            Path.Combine(SettingsDir, "animations.json");

        // ── In-memory contents ────────────────────────────────────────────────

        /// <summary>Mutable list of animations. Don't add/remove directly —
        /// use <see cref="Add"/> / <see cref="Remove"/> / <see cref="ReplaceOrAdd"/>
        /// so writes are persisted.</summary>
        public List<AnimationData> Animations { get; } = new();

        // #964/#966 — entries this build could not deserialize, kept verbatim so
        // Save round-trips them instead of silently deleting the user's data.
        private readonly TolerantJsonList<AnimationData> _persisted = new();

        /// <summary>Number of entries in the file this build could not read (kept
        /// on disk untouched, not shown). Non-zero after loading a file written by
        /// a newer or other-branch build.</summary>
        public int UnreadableCount => _persisted.UnreadableCount;

        // ── JSON options ──────────────────────────────────────────────────────

        public static JsonSerializerOptions BuildJsonOptions()
        {
            var opts = new JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            };
            opts.Converters.Add(new FractalTypeJsonConverter());   // #1154/#1155 renamed type names
            opts.Converters.Add(new JsonStringEnumConverter());
            return opts;
        }

        // ── Persistence ───────────────────────────────────────────────────────

        /// <summary>Loads animations from disk. Safe to call when the file
        /// is missing or corrupt — the in-memory list ends up empty (plus
        /// any built-in defaults merged on first run).</summary>
        public void Load()
        {
            Animations.Clear();
            foreach (var a in _persisted.LoadFile(AnimationsFile, BuildJsonOptions()))
                if (!string.IsNullOrWhiteSpace(a.Name)) Animations.Add(a);
            MergeBuiltIns();
        }

        /// <summary>Persists the current <see cref="Animations"/> list to disk.</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                FracturingFog.Abstractions.Assets.AssetStamps.Observe(FracturingFog.Abstractions.Assets.AssetKind.Animation, Animations, x => x.Name);   // #2070
                string json = _persisted.Serialize(Animations, BuildJsonOptions(), a => a.Name);
                AtomicFile.WriteAllText(AnimationsFile, json);
            }
            catch
            {
                // Non-fatal — user loses any unsaved custom animations.
            }
        }

        // ── Mutators ──────────────────────────────────────────────────────────

        /// <summary>Adds a new animation and persists. Returns false if an
        /// animation with the same Name already exists (case-insensitive) or
        /// if <paramref name="data"/> is invalid.</summary>
        public bool Add(AnimationData? data)
        {
            if (data == null || string.IsNullOrWhiteSpace(data.Name)) return false;

            foreach (var a in Animations)
                if (a.Name.Equals(data.Name, StringComparison.OrdinalIgnoreCase))
                    return false;

            Animations.Add(data);
            Save();
            return true;
        }

        /// <summary>Inserts a new animation, or replaces an existing entry
        /// with the same Name (case-insensitive). Returns false only if
        /// <paramref name="data"/> is invalid.</summary>
        public bool ReplaceOrAdd(AnimationData? data)
        {
            if (data == null || string.IsNullOrWhiteSpace(data.Name)) return false;

            for (int i = 0; i < Animations.Count; i++)
            {
                if (Animations[i].Name.Equals(data.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Animations[i] = data;
                    Save();
                    return true;
                }
            }

            Animations.Add(data);
            Save();
            return true;
        }

        /// <summary>Removes an animation by name and persists. Returns false
        /// if no animation with that name exists.</summary>
        public bool Remove(string name)
        {
            for (int i = 0; i < Animations.Count; i++)
            {
                if (Animations[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    Animations.RemoveAt(i);
                    Save();
                    return true;
                }
            }
            return false;
        }

        /// <summary>Find an animation by name (case-insensitive). Null if
        /// not in the library.</summary>
        public AnimationData? GetByName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            foreach (var a in Animations)
                if (a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return a;
            return null;
        }

        // ── Built-in defaults ─────────────────────────────────────────────────

        private void MergeBuiltIns()
        {
            foreach (var seed in BuiltInAnimations())
            {
                bool exists = false;
                foreach (var existing in Animations)
                {
                    if (existing.Name.Equals(seed.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists) Animations.Add(seed);
            }
        }

        /// <summary>The built-in presets, freshly built (no library / disk access) —
        /// for inspection and tests (#1125).</summary>
        public static IReadOnlyList<AnimationData> BuiltInPresets() => new List<AnimationData>(BuiltInAnimations());

        /// <summary>Seed animations that ship with the app. Currently a single
        /// preset that reproduces the legacy Julia C orbit so the bus has a
        /// shipping demonstration. Phase 3 editor lets users build more.</summary>
        private static IEnumerable<AnimationData> BuiltInAnimations()
        {
            yield return new AnimationData
            {
                Name = "Julia C orbit",
                Category = "Built-in",
                Description = "Polar orbit of the Julia c constant — the classic Julia speed animation.",
                TargetFractalTypes = new List<FracturingFog.FractalType>
                {
                    FracturingFog.FractalType.Julia,
                },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack
                    {
                        ParamName = "JuliaC",
                        Mode = AnimationMode.Lissajous,
                        Min = 0.5,
                        Max = 0.5,
                        FrequencyHz = 0.0318,
                        Enabled = true,
                    },
                },
                Tags = new List<string> { "calm", "2D" },
            };

            // #1573 — double-slit epic #1565: one bound animation per moving idea.
            yield return new AnimationData
            {
                Name = "Double slit: which-path collapse",
                Category = "Built-in",
                Description = "Ramps the which-path detector strength 0 → 1 → 0 on the path-interference "
                            + "field: the fringes fade to a flat field and return. Recolour only.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.JulibrotPair },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "DualOrbitWhichPath", Mode = AnimationMode.Triangle, Min = 0.0, Max = 1.0, FrequencyHz = 0.1, Enabled = true },
                },
                Tags = new List<string> { "2D", "double-slit" },
            };
            yield return new AnimationData
            {
                Name = "Double slit: angular momentum sweep",
                Category = "Built-in",
                Description = "Steps the orbital-angular-momentum twist ℓ from −4 to 4 and back: the spiral "
                            + "arms change count and handedness. Recolour only.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.JulibrotPair },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "DualOrbitAngularMomentum", Mode = AnimationMode.Triangle, Min = -4, Max = 4, FrequencyHz = 0.05, Enabled = true },
                },
                Tags = new List<string> { "2D", "double-slit" },
            };
            // #1602 — N-path interference: the fringes thin out as slits are added.
            yield return new AnimationData
            {
                Name = "Double slit: more slits",
                Category = "Built-in",
                Description = "Steps the number of interfering paths from 2 to 12 and back: the bright fringes "
                            + "stay in place and get thinner, like a grating with more slits. Re-runs the orbits "
                            + "only for the Ray and Segment layouts.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.JulibrotPair },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "DualOrbitInterferencePaths", Mode = AnimationMode.Triangle, Min = 2, Max = 12, FrequencyHz = 0.05, Enabled = true },
                },
                Tags = new List<string> { "2D", "double-slit" },
            };
            yield return new AnimationData
            {
                Name = "Slit cascade: wavelength breathing",
                Category = "Built-in",
                Description = "Swings the wavelength λ between 0.4 and 1.4: the fringes slide across the slits, "
                            + "children move on and off dark fringes, and the dimension changes with them.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.SlitCascade },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "SlitCascadeWavelength", Mode = AnimationMode.Sine, Min = 0.4, Max = 1.4, FrequencyHz = 0.05, Enabled = true },
                },
                Tags = new List<string> { "2D", "double-slit" },
            };
            // #1599 — detections accumulate into the fringes (Tonomura et al. 1989).
            yield return new AnimationData
            {
                Name = "Slit cascade: particle build-up",
                Category = "Built-in",
                Description = "Raises the detection count from 0 to 60,000 over 20 seconds on a Detections view: "
                            + "single random dots pile up into the diffraction fringes. More detections only add "
                            + "dots, so earlier ones stay put.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.SlitCascade },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "DetectionCount", Mode = AnimationMode.Linear, Min = 0, Max = 60000, FrequencyHz = 0.05, Enabled = true },
                },
                Tags = new List<string> { "2D", "double-slit" },
            };
            // #1601 — the transverse profile walks one Talbot distance (Berry & Klein 1996).
            yield return new AnimationData
            {
                Name = "Talbot carpet: profile walk",
                Category = "Built-in",
                Description = "Moves the profile overlay's distance from 0 to 1 Talbot distance over 20 seconds: "
                            + "the curve is the grating's own steps at 0, ½ and 1, a few shifted copies at simple "
                            + "fractions and a jagged fractal in between. Turn on Profile overlay (the Profile Walk "
                            + "preset does).",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.TalbotCarpet },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "TalbotSliceZeta", Mode = AnimationMode.Linear, Min = 0, Max = 1, FrequencyHz = 0.05, Enabled = true },
                },
                Tags = new List<string> { "2D", "double-slit" },
            };

            // #1928 — black hole shadows (epic #1922): one bound animation per preset that moves.
            // Every frame re-traces every ray.
            yield return new AnimationData
            {
                Name = "Black hole: closing pair",
                Category = "Built-in",
                Description = "Moves the two holes between 0.5 and 3 apart and back: the eyebrows grow as the "
                            + "holes close in and shrink as they part.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.BlackHoleShadow },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "BlackHoleSeparation", Mode = AnimationMode.Sine, Min = 0.5, Max = 3.0, FrequencyHz = 0.05, Enabled = true },
                },
                Tags = new List<string> { "2D", "black-hole" },
            };
            yield return new AnimationData
            {
                Name = "Black hole: camera swing",
                Category = "Built-in",
                Description = "Swings the camera between 20 and 160 degrees from the holes' axis: from nearly end-on "
                            + "(nested rings) through side on (the eyebrows) to the other end.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.BlackHoleShadow },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "BlackHoleInclination", Mode = AnimationMode.Sine, Min = 20.0, Max = 160.0, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "black-hole" },
            };
            yield return new AnimationData
            {
                Name = "Black hole: turning sky",
                Category = "Built-in",
                Description = "Turns the sky once round every 30 seconds: the lensed copies of each star stream "
                            + "round the shadows. Needs a sky (the Lensed Starfield preset sets one).",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.BlackHoleShadow },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "BlackHoleSkyRotation", Mode = AnimationMode.Linear, Min = 0.0, Max = 360.0, FrequencyHz = 1.0 / 30.0, Enabled = true },
                },
                Tags = new List<string> { "2D", "black-hole" },
            };

            // #1942 — Hénon-Heiles exit basins. Every frame re-traces every launch.
            yield return new AnimationData
            {
                Name = "Henon-Heiles: rising energy",
                Category = "Built-in",
                Description = "Sweeps the launch energy between 0.17 (just above escape) and 0.5 and back: the "
                            + "basins break into fine grain near escape and thin to ribbons as the channels widen.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.HenonHeilesBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "HenonHeilesEnergy", Mode = AnimationMode.Sine, Min = 0.17, Max = 0.5, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "henon-heiles" },
            };
            yield return new AnimationData
            {
                Name = "Henon-Heiles: turning launch",
                Category = "Built-in",
                Description = "Turns the fixed launch direction once round in 30 seconds (FixedAngle launch): "
                            + "the basins rotate and re-fold as the direction passes each channel.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.HenonHeilesBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "HenonHeilesLaunchAngle", Mode = AnimationMode.Linear, Min = 0.0, Max = 360.0, FrequencyHz = 1.0 / 30.0, Enabled = true },
                },
                Tags = new List<string> { "2D", "henon-heiles" },
            };

            // #1943 — restricted three-body basins. Every frame re-traces every pixel.
            yield return new AnimationData
            {
                Name = "Three-body: falling Jacobi",
                Category = "Built-in",
                Description = "Sweeps the Jacobi constant between 2.8 and 3.6 and back: the forbidden regions "
                            + "grow and close the escape necks, then open again.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.ThreeBodyBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "ThreeBodyJacobi", Mode = AnimationMode.Sine, Min = 2.8, Max = 3.6, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "three-body" },
            };
            yield return new AnimationData
            {
                Name = "Three-body: mass ratio sweep",
                Category = "Built-in",
                Description = "Moves the mass ratio between 0.05 and 0.5 and back: the Lagrange points slide "
                            + "towards the lighter primary and the basins reshape round them.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.ThreeBodyBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "ThreeBodyMassRatio", Mode = AnimationMode.Sine, Min = 0.05, Max = 0.5, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "three-body" },
            };

            // #1944 — magnetised black hole. Every frame re-traces every pixel.
            yield return new AnimationData
            {
                Name = "Magnetised black hole: field sweep",
                Category = "Built-in",
                Description = "Moves the interaction strength b between 0.1 and 0.6 and back: the bands where capture "
                            + "and the two escapes interleave shift and reshape with the field.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.MagnetisedBlackHole },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "MagBhField", Mode = AnimationMode.Sine, Min = 0.1, Max = 0.6, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "black-hole", "magnetic" },
            };
            yield return new AnimationData
            {
                Name = "Magnetised black hole: turning launch",
                Category = "Built-in",
                Description = "Turns the Meridional launch direction once round in 30 seconds.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.MagnetisedBlackHole },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "MagBhLaunchAngle", Mode = AnimationMode.Linear, Min = 0.0, Max = 360.0, FrequencyHz = 1.0 / 30.0, Enabled = true },
                },
                Tags = new List<string> { "2D", "black-hole", "magnetic" },
            };

            // #1945 — spinning binaries. Every frame re-integrates every binary (slow).
            yield return new AnimationData
            {
                Name = "Spinning binary: spin-up",
                Category = "Built-in",
                Description = "Moves the spin of body 1 between 0.2 and 1 and back.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.SpinningBinaryBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "SpinBinChi1", Mode = AnimationMode.Sine, Min = 0.2, Max = 1.0, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "binary", "post-newtonian" },
            };
            yield return new AnimationData
            {
                Name = "Spinning binary: speed sweep",
                Category = "Built-in",
                Description = "Moves the initial relative speed between 0.43 and 0.47 and back.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.SpinningBinaryBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "SpinBinVelocity", Mode = AnimationMode.Sine, Min = 0.43, Max = 0.47, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "binary", "post-newtonian" },
            };

            // #1946 — Mixmaster. Every frame re-integrates every universe.
            yield return new AnimationData
            {
                Name = "Mixmaster: exit threshold",
                Category = "Built-in",
                Description = "Moves the exit threshold u_exit between 4 and 16 and back: the basins coarsen and refine.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.MixmasterBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "MixUExit", Mode = AnimationMode.Sine, Min = 4.0, Max = 16.0, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "cosmology" },
            };
            yield return new AnimationData
            {
                Name = "Mixmaster: volume sweep",
                Category = "Built-in",
                Description = "Moves the starting volume variable of the anisotropy launch between -2 and -0.5 and back.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.MixmasterBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "MixOmega", Mode = AnimationMode.Sine, Min = -2.0, Max = -0.5, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "cosmology" },
            };

            // #1948 — microlensing. Every frame shoots its rays again.
            yield return new AnimationData
            {
                Name = "Microlensing: shear",
                Category = "Built-in",
                Description = "Swings the external shear between -0.3 and 0.3: the caustic network stretches one way, relaxes and stretches the other.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.MicrolensingMap },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "MicroShear", Mode = AnimationMode.Sine, Min = -0.3, Max = 0.3, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "lensing" },
            };

            // #1997 — User Hamiltonian.
            yield return new AnimationData
            {
                Name = "User Hamiltonian: energy",
                Category = "Built-in",
                Description = "Sweeps the constraint value h0 between 0.17 and 0.35 and back: the section's exits open and the basins spread.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.UserHamiltonianBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "UserHamEnergy", Mode = AnimationMode.Sine, Min = 0.17, Max = 0.35, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "scattering" },
            };

            // #2161 — User System: the default driven pendulum's forcing (slot 1 = F).
            yield return new AnimationData
            {
                Name = "User System: pendulum forcing",
                Category = "Built-in",
                Description = "Sweeps the driven pendulum's forcing F (its second param, slot UserSysP1) between 1.2 and 1.5 and back: the run-away basins reshape and break up where the motion turns chaotic.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.UserSystemBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "UserSysP1", Mode = AnimationMode.Sine, Min = 1.2, Max = 1.5, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "physics" },
            };

            // #1994 — User Potential.
            yield return new AnimationData
            {
                Name = "User potential: energy",
                Category = "Built-in",
                Description = "Sweeps the energy from just above the Henon-Heiles escape energy (1/6) to 0.35 and back: the exits open and the basins spread.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.UserPotentialBasins },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "UserPotentialEnergy", Mode = AnimationMode.Sine, Min = 0.17, Max = 0.35, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "scattering" },
            };

            // #1947 — black hole + ring. Every frame re-integrates every orbit.
            yield return new AnimationData
            {
                Name = "Black hole + ring: ring mass",
                Category = "Built-in",
                Description = "Grows the ring from nothing to the black hole's mass and back: closed curves break into islands and chaos.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.BlackHoleRingOrbits },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "BhRingMass", Mode = AnimationMode.Sine, Min = 0.0, Max = 1.0, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "black-hole" },
            };
            yield return new AnimationData
            {
                Name = "Black hole + ring: energy",
                Category = "Built-in",
                Description = "Sweeps the particles' energy between 0.94 and 0.98 and back.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.BlackHoleRingOrbits },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "BhRingEnergy", Mode = AnimationMode.Sine, Min = 0.94, Max = 0.98, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "2D", "black-hole" },
            };

            // #2022 — Cosmic Web: the Zel'dovich growth factor. Only re-displaces (the field is cached).
            yield return new AnimationData
            {
                Name = "Cosmic web: forming",
                Category = "Built-in",
                Description = "Runs the Zel'dovich growth factor from the uniform grid (D = 0) to well past shell crossing (D = 2) and back: sheets fold, then filaments and knots.",
                TargetFractalTypes = new List<FracturingFog.FractalType> { FracturingFog.FractalType.CosmicWeb },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack { ParamName = "CosmicWebGrowth", Mode = AnimationMode.Sine, Min = 0.0, Max = 2.0, FrequencyHz = 0.04, Enabled = true },
                },
                Tags = new List<string> { "3D", "cosmology" },
            };

            // #632 (Renderer C2) — precision-sweep convergence. Ramps the low
            // tier up the ladder Float→QuadDouble while a Hold track pins the
            // reference tier at QuadDouble, so the divergence field dims toward
            // black as the low tier catches up to the reference. One "frame per
            // tier step" falls out of the enum animator's rounding at this Min/
            // Max span; the per-pixel rate of convergence is the image. Slow
            // FrequencyHz — every tick re-iterates the fractal at both tiers.
            yield return new AnimationData
            {
                Name = "Precision convergence sweep",
                Category = "Built-in",
                Description = "Ramps the low precision tier Float→QuadDouble against a "
                            + "QuadDouble reference — the fragility field dims as each "
                            + "tier converges. Author on a deep-zoom PrecisionField view.",
                TargetFractalTypes = new List<FracturingFog.FractalType>
                {
                    FracturingFog.FractalType.PrecisionField,
                },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack
                    {
                        ParamName = "PrecisionLowTier",
                        Mode = AnimationMode.Linear,   // sawtooth ramp 0 → 3, wraps
                        Min = 0,
                        Max = 3,
                        FrequencyHz = 0.05,            // ~20 s per full ladder sweep
                        Enabled = true,
                    },
                    new AnimationTrack
                    {
                        ParamName = "PrecisionHighTier",
                        Mode = AnimationMode.Hold,     // pin the reference at QuadDouble
                        Min = 3,
                        Max = 3,
                        FrequencyHz = 0.0,
                        Enabled = true,
                    },
                },
                Tags = new List<string> { "experimental", "2D", "precision" },
            };

            // #1125 — Dual Buddhabrot c-sweep. Walk the c-seed round a small loop
            // (real part Triangle, imaginary part Sine, incommensurate rates) so
            // the CB / CE filaments re-texture while the classic Z body stays
            // fixed. The sampler seed is a constant param, so every frame draws
            // the SAME s samples — only c moves, and the sweep does not flicker.
            yield return new AnimationData
            {
                Name = "Dual Buddhabrot c-sweep",
                Category = "Built-in",
                Description = "Loops the second orbit's seed c round 0.5 ± 0.35 — the "
                            + "c-escaped filaments re-texture on a fixed Buddhabrot body. "
                            + "Fixed sampler seed = flicker-free. Raise Samples for video.",
                TargetFractalTypes = new List<FracturingFog.FractalType>
                {
                    FracturingFog.FractalType.DualBuddhabrot,
                },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack
                    {
                        ParamName = "DualBuddhaCSeedX",
                        Mode = AnimationMode.Triangle,
                        Min = 0.15,
                        Max = 0.85,
                        FrequencyHz = 0.025,
                        Enabled = true,
                    },
                    new AnimationTrack
                    {
                        ParamName = "DualBuddhaCSeedY",
                        Mode = AnimationMode.Sine,
                        Min = -0.35,
                        Max = 0.35,
                        FrequencyHz = 0.0317,
                        Enabled = true,
                    },
                },
                Tags = new List<string> { "experimental", "2D", "buddhabrot" },
            };

            // #895 — the Indra's Pearls marquee. Walk the Maskit parameter μ along
            // the slice (μ real triangle-sweep across cusp groups) while holding
            // the imaginary part just inside the boundary, so the two-generator
            // group is seen "degenerating into a limit curve" and reforming. Best
            // on a Maskit-family view in CurveTrace render mode.
            yield return new AnimationData
            {
                Name = "Maskit slice sweep",
                Category = "Built-in",
                Description = "Sweeps the Maskit parameter μ along the slice — the "
                            + "group degenerates through successive cusp limit curves "
                            + "and reforms. Author on an Indra's Pearls (Maskit family) "
                            + "view; CurveTrace render mode gives the crisp line look.",
                TargetFractalTypes = new List<FracturingFog.FractalType>
                {
                    FracturingFog.FractalType.IndrasPearls,
                },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack
                    {
                        ParamName = "IndrasMaskitMuRe",
                        Mode = AnimationMode.Triangle,  // walk μ real across the slice
                        Min = -1.0,
                        Max = 1.0,
                        FrequencyHz = 0.03,             // ~33 s per full there-and-back
                        Enabled = true,
                    },
                    new AnimationTrack
                    {
                        ParamName = "IndrasMaskitMuIm",
                        Mode = AnimationMode.Hold,      // just inside the boundary
                        Min = 1.9,
                        Max = 1.9,
                        FrequencyHz = 0.0,
                        Enabled = true,
                    },
                },
                Tags = new List<string> { "experimental", "2D", "indras", "kleinian" },
            };

            // #911 S1 — parabolic implosion (Tier A, naïve). Circle the Julia
            // parameter c around a parabolic c₀ (c = c₀ + εe^{iθ}) via the Complex
            // polar/Lissajous sweep centred on c₀; the Julia set discontinuously
            // reorganises — the explosion. Pair each with its "Parabolic c = …"
            // built-in region. NOT the faithful Lavaurs limit (Tier C) — a
            // sequence of ordinary perturbed Julia sets. See
            // Docs/Technical/Parabolic-Implosion-DesignPlan.md.
            foreach (var (name, cx, cy, tag) in new[]
            {
                ("Parabolic implosion (c=1/4)",     0.25,   0.0,    "c=1/4"),
                ("Parabolic implosion (c=-3/4)",   -0.75,   0.0,    "c=-3/4"),
                ("Parabolic implosion (1/3 bulb)", -0.125,  0.6495, "1/3-bulb"),
            })
            {
                yield return new AnimationData
                {
                    Name = name,
                    Category = "Built-in",
                    Description = "Naïve parabolic implosion: circles the Julia c around the "
                                + "parabolic parameter c₀ = (" + cx.ToString(System.Globalization.CultureInfo.InvariantCulture)
                                + ", " + cy.ToString(System.Globalization.CultureInfo.InvariantCulture) + ") at a small "
                                + "radius; the Julia set reorganises discontinuously (the explosion). "
                                + "Author on the matching 'Parabolic c = …' Julia region. Not the "
                                + "exact Lavaurs limit — a perturbed-Julia sequence (Tier A).",
                    TargetFractalTypes = new List<FracturingFog.FractalType>
                    {
                        FracturingFog.FractalType.Julia,
                    },
                    Tracks = new List<AnimationTrack>
                    {
                        new AnimationTrack
                        {
                            ParamName = "JuliaC",
                            Mode = AnimationMode.Lissajous,   // c = c₀ + ε·e^{iθ}
                            Min = 0.03, Max = 0.03,           // fixed radius ε
                            CenterX = cx, CenterY = cy,       // circle centred on c₀
                            FrequencyHz = 0.05,               // ~20 s per full loop
                            Enabled = true,
                        },
                    },
                    Tags = new List<string> { "experimental", "2D", "parabolic", "julia", tag },
                };
            }

            // #920 — parabolic implosion (FAITHFUL, Lavaurs limit) for each parabolic
            // root p/q. Sweeps the internal angle θ along the main cardioid boundary
            // toward the p/q root (c(θ) = e^{2πiθ}/2 − e^{4πiθ}/4, multiplier e^{2πiθ};
            // the p/q root IS the cardioid point c(p/q)); as θ → p/q the near-parabolic
            // Julia set blooms period-q satellite cascades — the faithful implosion
            // (J(f_{c(θ)}) → J(g_α), Lavaurs's theorem), the rigorous counterpart of the
            // naïve Lissajous circle above. A SECOND track ramps EscapeIterationScale in
            // lock-step (both Triangle, same FrequencyHz, no phase offset), so shallow
            // frames stay fast and the deep frames near the root get the iterations the
            // crawl needs. Author on the matching 'Parabolic implosion …'
            // region. See Docs/Technical/Parabolic-Implosion-DesignPlan.md.
            //   thetaFar = shallow start, thetaNear = deepest approach to the p/q root.
            foreach (var (name, thetaFar, thetaNear, tag) in new[]
            {
                ("Parabolic implosion (cardioid, c=1/4)",       0.140, 0.045, "c=1/4"),   // period-1 cusp
                ("Parabolic implosion (cardioid, c=-3/4)",      0.420, 0.460, "c=-3/4"),  // period-2, θ→1/2
                ("Parabolic implosion (cardioid, 1/3 bulb)",    0.290, 0.300, "1/3-bulb"),// period-3, θ→1/3
                ("Parabolic implosion (cardioid, 1/4 bulb)",    0.190, 0.225, "1/4-bulb"),// period-4, θ→1/4
                ("Parabolic implosion (cardioid, 2/5 bulb)",    0.350, 0.385, "2/5-bulb"),// period-5, θ→2/5
            })
            {
                yield return new AnimationData
                {
                    Name = name,
                    Category = "Built-in",
                    Description = "Parabolic implosion (Lavaurs limit): sweeps the Julia "
                                + "c along the cardioid boundary toward the parabolic root (internal "
                                + "angle θ → " + tag + "); the near-parabolic Julia set blooms satellite "
                                + "spirals — the implosion cascade. The rigorous counterpart of the naïve "
                                + "'Parabolic implosion (" + tag + ")'. A synced iteration ramp keeps the "
                                + "deep frames crisp. Author on the matching high-iteration 'Parabolic "
                                + "implosion …' region.",
                    TargetFractalTypes = new List<FracturingFog.FractalType>
                    {
                        FracturingFog.FractalType.Julia,
                    },
                    Tracks = new List<AnimationTrack>
                    {
                        new AnimationTrack
                        {
                            ParamName = "JuliaC",
                            Mode = AnimationMode.CardioidApproach,   // c(θ) on the cardioid, θ → root
                            Min = thetaFar,                          // shallow near-parabolic (Phase→0)
                            Max = thetaNear,                         // deepest approach to the root (Phase→π)
                            FrequencyHz = 0.04,                      // ~25 s per there-and-back
                            Enabled = true,
                        },
                        new AnimationTrack
                        {
                            ParamName = "EscapeIterationScale",
                            Mode = AnimationMode.Triangle,           // in lock-step with the θ sweep
                            Min = 1.0,                               // shallow → base iterations
                            Max = 6.0,                               // deep → 6× iterations
                            FrequencyHz = 0.04,                      // MUST match the JuliaC track
                            Enabled = true,
                        },
                    },
                    Tags = new List<string> { "experimental", "2D", "parabolic", "julia", "cardioid", tag },
                };
            }

            // #920 user-picked p/q — a single GENERAL faithful-implosion animation that
            // works for ANY parabolic root the user selects. It animates the approach depth
            // (FaithfulImplosionApproach → 0) while the Julia c is driven from the chosen
            // p/q root by FaithfulImplosion mode (EffectiveJuliaC). Iterations auto-ramp
            // from the approach depth in the render host, so no separate iteration track is
            // needed. Author on the 'Parabolic implosion — pick p/q' region and
            // set p/q in the Julia panel.
            yield return new AnimationData
            {
                Name = "Parabolic implosion (cardioid, pick p/q)",
                Category = "Built-in",
                Description = "Parabolic implosion at a USER-chosen parabolic root: set p/q in the "
                            + "Julia panel (FaithfulImplosion mode), then this sweeps the approach "
                            + "depth toward the root (θ → p/q) so the near-parabolic Julia set blooms "
                            + "its period-q cascade. Iterations auto-ramp as the approach deepens. "
                            + "Works for any p/q — the general form of the per-root presets.",
                TargetFractalTypes = new List<FracturingFog.FractalType>
                {
                    FracturingFog.FractalType.Julia,
                },
                Tracks = new List<AnimationTrack>
                {
                    new AnimationTrack
                    {
                        ParamName = "FaithfulImplosionApproach",
                        Mode = AnimationMode.Triangle,   // sweep the θ-gap in and out
                        Min = 0.03,                      // deepest approach to the root
                        Max = 0.14,                      // shallow near-parabolic
                        FrequencyHz = 0.04,              // ~25 s per there-and-back
                        Enabled = true,
                    },
                },
                Tags = new List<string> { "experimental", "2D", "parabolic", "julia", "cardioid", "user-pq" },
            };
        }
    }
}
