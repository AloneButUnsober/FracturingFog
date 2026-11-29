// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Models/SceneLibrary.cs
//
// Scene Engine Roadmap — Phase S4: singleton library of Scene assets, persisted
// to JSON at %APPDATA%\FracturingFog\scenes.json.
//
// Mirrors AnimationLibrary / FractalRegionLibrary / UserColorThemeLibrary:
//   * Singleton, lazy-initialised on first access.
//   * System.Text.Json, indented, enums-as-string — human-editable files.
//   * Load/Save failures are non-fatal — user loses custom scenes rather than
//     crashing the app.
//   * Built-in demo scenes ship in-source via BuiltInScenes() and are merged
//     into the library on first load.
//
// The Asset Manager node type and the S5 editor are the consumers.

using FracturingFog.Abstractions;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Render;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FracturingFog.Models
{
    /// <summary>Singleton library of saved <see cref="SceneData"/> entries.
    /// Scene Engine Roadmap Phase S4 deliverable.</summary>
    public sealed class SceneLibrary
    {
        // ── Singleton ─────────────────────────────────────────────────────────

        private static SceneLibrary? _instance;

        public static SceneLibrary Instance
            => _instance ??= new SceneLibrary();

        private SceneLibrary() { }

        // ── Storage paths ─────────────────────────────────────────────────────

        private static string SettingsDir => AppDataPaths.Root;

        private static string ScenesFile =>
            Path.Combine(SettingsDir, "scenes.json");

        // ── In-memory contents ────────────────────────────────────────────────

        /// <summary>Mutable list of scenes. Don't add/remove directly — use
        /// <see cref="Add"/> / <see cref="Remove"/> / <see cref="ReplaceOrAdd"/>
        /// so writes are persisted.</summary>
        public List<SceneData> Scenes { get; } = new();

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

        /// <summary>Loads scenes from disk. Safe to call when the file is
        /// missing or corrupt — the in-memory list ends up empty (plus any
        /// built-in demo scenes merged on first run).</summary>
        public void Load()
        {
            // #966 — per-entry load; unreadable scenes are preserved for Save.
            Scenes.Clear();
            Scenes.AddRange(_persisted.LoadFile(ScenesFile, BuildJsonOptions()));
            MergeBuiltIns();
        }

        // #966 — preserves entries this build could not read across Load/Save.
        private readonly TolerantJsonList<SceneData> _persisted = new();

        /// <summary>Scenes in scenes.json this build could not read (kept on disk).</summary>
        public int UnreadableCount => _persisted.UnreadableCount;

        /// <summary>Persists the current <see cref="Scenes"/> list to disk.</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                FracturingFog.Abstractions.Assets.AssetStamps.Observe(FracturingFog.Abstractions.Assets.AssetKind.Scene, Scenes, x => x.Name);   // #2070
                string json = _persisted.Serialize(Scenes, BuildJsonOptions(), s => s.Name);
                AtomicFile.WriteAllText(ScenesFile, json);
            }
            catch
            {
                // Non-fatal — user loses any unsaved custom scenes.
            }
        }

        // ── Mutators ──────────────────────────────────────────────────────────

        /// <summary>Adds a new scene and persists. Returns false if a scene with
        /// the same Name already exists (case-insensitive) or if
        /// <paramref name="data"/> is invalid.</summary>
        public bool Add(SceneData? data)
        {
            if (data == null || string.IsNullOrWhiteSpace(data.Name)) return false;

            foreach (var s in Scenes)
                if (s.Name.Equals(data.Name, StringComparison.OrdinalIgnoreCase))
                    return false;

            Scenes.Add(data);
            Save();
            return true;
        }

        /// <summary>Inserts a new scene, or replaces an existing entry with the
        /// same Name (case-insensitive). Returns false only if
        /// <paramref name="data"/> is invalid.</summary>
        public bool ReplaceOrAdd(SceneData? data)
        {
            if (data == null || string.IsNullOrWhiteSpace(data.Name)) return false;

            for (int i = 0; i < Scenes.Count; i++)
            {
                if (Scenes[i].Name.Equals(data.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Scenes[i] = data;
                    Save();
                    return true;
                }
            }

            Scenes.Add(data);
            Save();
            return true;
        }

        /// <summary>Removes a scene by name and persists. Returns false if no
        /// scene with that name exists.</summary>
        public bool Remove(string name)
        {
            for (int i = 0; i < Scenes.Count; i++)
            {
                if (Scenes[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    Scenes.RemoveAt(i);
                    Save();
                    return true;
                }
            }
            return false;
        }

        /// <summary>Find a scene by name (case-insensitive). Null if not in the
        /// library.</summary>
        public SceneData? GetByName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            foreach (var s in Scenes)
                if (s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return s;
            return null;
        }

        // ── Built-in defaults ─────────────────────────────────────────────────

        private void MergeBuiltIns()
        {
            foreach (var seed in BuiltInScenes())
            {
                bool exists = false;
                foreach (var existing in Scenes)
                {
                    if (existing.Name.Equals(seed.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists) Scenes.Add(seed);
            }
        }

        /// <summary>Demo scenes that ship with the app. Deliberately
        /// self-contained: they render a fractal type directly (empty
        /// <see cref="SceneShot.RegionName"/>) so they need no region-library
        /// lookup and can never break from a renamed region. They exist to show
        /// the S3 camera track working end-to-end the moment playback lands
        /// (S6). The S5 editor lets users build richer, region-backed scenes.</summary>
        private static IEnumerable<SceneData> BuiltInScenes()
        {
            // A slow full orbit of the Mandelbulb — the headline S3 payoff.
            yield return new SceneData
            {
                Name = "Mandelbulb Orbit",
                Category = "Built-in",
                Description = "The camera flies one calm 360° circle around a still " +
                              "Mandelbulb (the bulb does not spin), rising up over the top " +
                              "and pushing in at the far side so the move reads as a real " +
                              "fly-around — the built-in demonstration of the keyframed " +
                              "scene camera.",
                Tags = new List<string> { "demo", "3D", "calm" },
                Shots = new List<SceneShot>
                {
                    new SceneShot
                    {
                        Name = "Orbit",
                        FractalType = FracturingFog.FractalType.Mandelbulb,
                        DurationSeconds = 20.0,
                        Transition = SceneTransitionKind.Cut,
                        Camera = OrbitTrack(distance: 2.6, turns: 1, seconds: 20.0, phi: 0.35),
                    },
                },
            };

            // Two shots, a cross-fade between two 3D types — shows shot
            // sequencing + transitions, still region-free.
            yield return new SceneData
            {
                Name = "Bulb -> Box",
                Category = "Built-in",
                Description = "The camera orbits a Mandelbulb, then a Mandelbox — the " +
                              "built-in demonstration of multi-shot scene sequencing. The " +
                              "authored 2 s cross-fade renders in an exported video; realtime " +
                              "playback hard-cuts between the shots (two live 3D raymarchers " +
                              "at once would breach the resource cap).",
                Tags = new List<string> { "demo", "3D" },
                Shots = new List<SceneShot>
                {
                    new SceneShot
                    {
                        Name = "Bulb",
                        FractalType = FracturingFog.FractalType.Mandelbulb,
                        DurationSeconds = 12.0,
                        Transition = SceneTransitionKind.Cut,
                        Camera = OrbitTrack(distance: 2.6, turns: 1, seconds: 12.0, phi: 0.3),
                    },
                    new SceneShot
                    {
                        Name = "Box",
                        FractalType = FracturingFog.FractalType.Mandelbox,
                        DurationSeconds = 12.0,
                        Transition = SceneTransitionKind.Crossfade,
                        TransitionSeconds = 2.0,
                        Camera = OrbitTrack(distance: 8.0, turns: 1, seconds: 12.0, phi: 0.25),
                    },
                },
            };

            // A Mandelbulb orbit that fades up out of near-black and settles to a
            // neutral exposure — the built-in demonstration of an S8 scene-wide
            // global track (exposure) riding over the shot's own look.
            yield return new SceneData
            {
                Name = "Exposure Ramp",
                Category = "Built-in",
                Description = "The same camera orbit as \"Mandelbulb Orbit\", but a scene-wide " +
                              "exposure track breathes the whole clip: it rises out of " +
                              "near-black, over-exposes to a bright bloom, then falls back " +
                              "toward black — the built-in demonstration of a global " +
                              "(scene-wide) post track riding over a shot's own look.",
                Tags = new List<string> { "demo", "3D", "global-track" },
                Shots = new List<SceneShot>
                {
                    new SceneShot
                    {
                        Name = "Rise",
                        FractalType = FracturingFog.FractalType.Mandelbulb,
                        DurationSeconds = 16.0,
                        Transition = SceneTransitionKind.Cut,
                        Camera = OrbitTrack(distance: 2.6, turns: 1, seconds: 16.0, phi: 0.32),
                    },
                },
                GlobalTracks = new List<SceneGlobalTrack>
                {
                    new SceneGlobalTrack
                    {
                        Target = SceneGlobalTarget.Exposure,
                        Interpolation = CameraInterpolation.Linear,
                        Keys =
                        {
                            new SceneGlobalKey(0.0, 0.12, CameraEase.EaseInOut),
                            new SceneGlobalKey(5.0, 1.6, CameraEase.EaseInOut),
                            new SceneGlobalKey(11.0, 1.6, CameraEase.EaseInOut),
                            new SceneGlobalKey(16.0, 0.12, CameraEase.EaseInOut),
                        },
                    },
                },
            };

            // A Mandelbulb orbit whose exposure pumps on the kick and whose bloom
            // swells with loudness — the built-in demonstration of an audio-reactive
            // scene track (#265). Silent / headless: the tracks are inert and it
            // renders exactly like a plain orbit.
            yield return new SceneData
            {
                Name = "Audio Pulse",
                Category = "Built-in",
                Description = "The same camera orbit as \"Mandelbulb Orbit\", but the whole " +
                              "clip breathes with the music: exposure pumps on the kick and " +
                              "the bloom swells with loudness — the built-in demonstration of " +
                              "an audio-reactive scene track. Play spins up audio capture; with " +
                              "no audio the tracks are inert and it renders as a plain orbit.",
                Tags = new List<string> { "demo", "3D", "audio-reactive" },
                Shots = new List<SceneShot>
                {
                    new SceneShot
                    {
                        Name = "Pulse",
                        FractalType = FracturingFog.FractalType.Mandelbulb,
                        DurationSeconds = 20.0,
                        Transition = SceneTransitionKind.Cut,
                        Camera = OrbitTrack(distance: 2.6, turns: 1, seconds: 20.0, phi: 0.34),
                    },
                },
                AudioTracks = new List<SceneAudioTrack>
                {
                    new SceneAudioTrack
                    {
                        Target = SceneGlobalTarget.Exposure,
                        Binding = new FracturingFog.Audio.AudioModulationBinding
                        {
                            Source = FracturingFog.Audio.AudioSignalKind.Bass,
                            Curve = FracturingFog.Audio.AudioResponseCurve.Smoothstep,
                            OutMin = 0.9,
                            OutMax = 1.6,
                        },
                    },
                    new SceneAudioTrack
                    {
                        Target = SceneGlobalTarget.BloomStrength,
                        Binding = new FracturingFog.Audio.AudioModulationBinding
                        {
                            Source = FracturingFog.Audio.AudioSignalKind.Rms,
                            Curve = FracturingFog.Audio.AudioResponseCurve.Linear,
                            OutMin = 0.15,
                            OutMax = 0.75,
                        },
                    },
                },
            };
        }

        /// <summary>A closed fly-around orbit: azimuth (theta) sweeps
        /// <paramref name="turns"/> full turns over <paramref name="seconds"/>,
        /// while the camera also rides UP over the top and back down (elevation)
        /// and pushes in slightly (dolly) once per turn.
        /// <para>Why not a bare azimuth sweep at fixed elevation? A pure azimuth
        /// orbit of a centred, roughly-symmetric fractal — camera always aimed at
        /// the origin — is visually indistinguishable from the object spinning in
        /// place: there is no other geometry in frame and no vertical/depth cue,
        /// so the eye reads it as an in-place tumble, not a camera move. Layering
        /// an elevation swing (see the top, then the side) and a gentle dolly (the
        /// bulb looms) adds the parallax that reads unmistakably as flying the
        /// camera around a solid object. <paramref name="phi"/> is the elevation
        /// the orbit starts + ends at; the swing only ever increases it, so it
        /// stays a valid polar angle (never crosses the pole).</para>
        /// Keys every eighth of the orbit so the spline follows the layered
        /// motion cleanly.</summary>
        private static CameraTrack OrbitTrack(double distance, int turns, double seconds, double phi)
        {
            const double twoPi = 2.0 * global::System.Math.PI;
            var track = new CameraTrack { Interpolation = CameraInterpolation.CatmullRom };

            // Elevation swing (radians) and dolly depth (fraction of distance)
            // layered on the azimuth sweep. Both ride a 1-cos curve: 0 at the
            // ends (so the loop is seamless) and maximal at the half-orbit.
            const double elevSwing = 0.7; // ~40° up-and-over
            const double dolly = 0.18;    // push in ~18% at the far side
            const int steps = 8;
            for (int i = 0; i <= steps; i++)
            {
                double frac = (double)i / steps;
                double ride = 0.5 * (1.0 - global::System.Math.Cos(frac * twoPi)); // 0→1→0
                double theta = frac * turns * twoPi;
                double phiI = phi + elevSwing * ride;
                double distI = distance * (1.0 - dolly * ride);
                track.Add(new CameraKey(frac * seconds, new CameraState(distI, theta, phiI)));
            }
            return track;
        }
    }
}
