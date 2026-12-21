// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1671 (epic #1667, S4) — safe mode for risky FF_* switches.
//
// A switch the catalog marks EnvVarRisk.Danger can hang or reset the GPU driver. When a launch
// applies one, FF writes a "launch in progress" marker and clears it once the first frame has
// finished. If the marker is still there at the next launch (FF crashed or hung before its first
// frame), or the last session recorded a GPU device reset, FF skips the risky switches from then
// on and says why; the Environment panel's banner turns them back on. Holding Shift while FF
// starts skips every saved switch for that launch. Headless runs (--batch, --server, probes)
// never apply saved switches, so none of this touches them.
//
// The decision (Plan) is pure; the file side (Decide / FirstFrameDone / RecordGpuReset / Clear)
// keeps three small files next to environment.json.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using FracturingFog.Abstractions;

namespace FracturingFog.Cli
{
    /// <summary>Risky switches skipped until the user turns them back on, and why.</summary>
    public sealed record EnvSafeModeState(List<string> Skipped, string Reason, DateTime SinceUtc);

    /// <summary>What one launch applies.</summary>
    /// <param name="ToApply">The saved switches to apply.</param>
    /// <param name="Skipped">Saved switches not applied this launch.</param>
    /// <param name="Safe">The safe-mode state in force (null = none).</param>
    /// <param name="ShiftSkipped">Shift was held: every saved switch skipped.</param>
    /// <param name="RiskyApplied">Risky switches applied: the launch marker guards them.</param>
    public sealed record EnvLaunchPlan(
        IReadOnlyList<EnvSetting> ToApply,
        IReadOnlyList<string> Skipped,
        EnvSafeModeState? Safe,
        bool ShiftSkipped,
        IReadOnlyList<string> RiskyApplied)
    {
        /// <summary>One line for the status bar, or null when the launch is a normal one.</summary>
        public string? Notice => ShiftSkipped
            ? "Shift held at startup: the saved environment switches were skipped for this launch."
            : Safe != null && Skipped.Count > 0
                ? $"Safe mode: {string.Join(", ", Skipped)} skipped because {Safe.Reason}. Control Center → Environment turns them back on."
                : null;
    }

    public static class EnvSafeMode
    {
        public const string MarkerFileName = "env-launch-in-progress.json";
        public const string SafeFileName = "env-safe-mode.json";
        public const string GpuResetFileName = "env-gpu-reset.json";

        public const string MarkerReason = "the last launch that used them did not reach its first frame (a crash or hang)";

        private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

        /// <summary>A switch that can hang or reset the GPU driver, or weakens a safety policy.</summary>
        public static bool IsRisky(string name) => EnvVarCatalog.Find(name)?.Risk == EnvVarRisk.Danger;

        /// <summary>Decides what a launch applies.</summary>
        /// <param name="saved">The saved switches.</param>
        /// <param name="shiftHeld">Shift was held at startup.</param>
        /// <param name="markerLeft">The previous launch's marker is still there.</param>
        /// <param name="gpuReset">The previous session's GPU reset note, or null.</param>
        /// <param name="persisted">Safe mode already in force, or null.</param>
        /// <param name="nowUtc">The time a new safe mode starts.</param>
        public static EnvLaunchPlan Plan(IReadOnlyList<EnvSetting> saved, bool shiftHeld, bool markerLeft,
            string? gpuReset, EnvSafeModeState? persisted, DateTime nowUtc)
        {
            if (shiftHeld)
                return new([], saved.Select(s => s.Name).ToList(), persisted, true, []);

            var risky = saved.Where(s => IsRisky(s.Name)).Select(s => s.Name).ToList();
            var safe = persisted;
            if (safe == null && risky.Count > 0 && (markerLeft || gpuReset != null))
                safe = new EnvSafeModeState(risky,
                    markerLeft ? MarkerReason : $"the GPU reset during the last session ({gpuReset})", nowUtc);

            // While safe mode is in force every risky switch waits, also one saved since.
            var skip = safe != null ? new HashSet<string>(risky, StringComparer.Ordinal) : new HashSet<string>();
            var apply = saved.Where(s => !skip.Contains(s.Name)).ToList();
            var riskyApplied = apply.Where(s => IsRisky(s.Name)).Select(s => s.Name).ToList();
            return new(apply, skip.OrderBy(n => n, StringComparer.Ordinal).ToList(), safe, false, riskyApplied);
        }

        // ── Files ───────────────────────────────────────────────────────────────

        /// <summary>The folder of the three files (the settings file's folder).</summary>
        public static string DefaultFolder => Path.GetDirectoryName(EnvironmentSettings.DefaultPath) ?? ".";

        /// <summary>The plan this process made (null until <see cref="Decide"/> ran).</summary>
        public static EnvLaunchPlan? Current { get; private set; }

        private static string? s_markerPath;   // the marker this process wrote

        /// <summary>Reads the files, plans the launch, writes the new state: a new safe mode is
        /// saved, the previous marker and GPU-reset note are used up, and a launch that applies
        /// risky switches writes its own marker. Never throws (a file failure plans a normal
        /// launch with every saved switch).</summary>
        /// <param name="folder">The files' folder (default <see cref="DefaultFolder"/>).</param>
        public static EnvLaunchPlan Decide(IReadOnlyList<EnvSetting> saved, bool shiftHeld, string? folder = null)
        {
            folder ??= DefaultFolder;
            string PathOf(string name) => Path.Combine(folder, name);
            EnvLaunchPlan plan;
            try
            {
                bool markerLeft = File.Exists(PathOf(MarkerFileName));
                string? gpuReset = File.Exists(PathOf(GpuResetFileName))
                    ? (File.ReadAllText(PathOf(GpuResetFileName)).Trim() is { Length: > 0 } t ? t : "device reset")
                    : null;
                var persisted = ReadSafe(folder);
                plan = Plan(saved, shiftHeld, markerLeft, gpuReset, persisted, DateTime.UtcNow);
                if (!shiftHeld)
                {
                    // Used up: the evidence has become safe mode, or no risky switch was saved.
                    TryDelete(PathOf(MarkerFileName));
                    TryDelete(PathOf(GpuResetFileName));
                    if (plan.Safe != null && persisted == null) WriteSafe(plan.Safe, folder);
                    if (plan.RiskyApplied.Count > 0)
                    {
                        Directory.CreateDirectory(folder);
                        AtomicFile.WriteAllText(PathOf(MarkerFileName),
                            JsonSerializer.Serialize(new { Switches = plan.RiskyApplied, StartedUtc = DateTime.UtcNow }, s_json));
                        s_markerPath = PathOf(MarkerFileName);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[env] safe-mode files not read: {ex.Message}");
                plan = new(saved.ToList(), [], null, false, []);
            }
            Current = plan;
            return plan;
        }

        /// <summary>The first frame finished: the risky switches did not stop this launch.</summary>
        public static void FirstFrameDone()
        {
            if (s_markerPath is not { } marker) return;
            s_markerPath = null;
            TryDelete(marker);
        }

        /// <summary>A GPU device was reset in this session (TDR, driver crash). Only matters
        /// when risky switches are saved: the next launch then skips them.</summary>
        public static void RecordGpuReset(string note, string? folder = null)
        {
            folder ??= DefaultFolder;
            try
            {
                Directory.CreateDirectory(folder);
                AtomicFile.WriteAllText(Path.Combine(folder, GpuResetFileName), note);
            }
            catch { /* best effort: the record is advice */ }
        }

        /// <summary>Turns the skipped switches back on, from the next launch.</summary>
        public static void Clear(string? folder = null) => TryDelete(Path.Combine(folder ?? DefaultFolder, SafeFileName));

        /// <summary>Safe mode in force on disk (what the next launch would see), or null.</summary>
        public static EnvSafeModeState? ReadSafe(string? folder = null)
        {
            try
            {
                string p = Path.Combine(folder ?? DefaultFolder, SafeFileName);
                if (!File.Exists(p)) return null;
                var s = JsonSerializer.Deserialize<EnvSafeModeState>(File.ReadAllText(p), s_json);
                return s is { Skipped: not null, Reason: not null } ? s : null;
            }
            catch { return null; }   // a corrupt file reads as none
        }

        private static void WriteSafe(EnvSafeModeState s, string folder)
        {
            Directory.CreateDirectory(folder);
            AtomicFile.WriteAllText(Path.Combine(folder, SafeFileName), JsonSerializer.Serialize(s, s_json));
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
