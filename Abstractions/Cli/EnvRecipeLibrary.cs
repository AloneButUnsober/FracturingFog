// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2018 (epic #1667, S6) — named environment recipes: a set of FF_* switch values with a
// name and a description, applied as a whole. Every switch a recipe doesn't mention is
// back at its default, so recipes never pile up. Built-ins are read-only; user recipes
// live in env-recipes.json under AppDataPaths (TolerantJsonList, #964). Applied by the
// Environment panel, and by --env-recipe NAME on --batch and on the interactive launch
// (in place of the saved switches; a value set in the shell still wins).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using FracturingFog.Abstractions;

namespace FracturingFog.Cli
{
    /// <summary>One environment recipe.</summary>
    public sealed class EnvRecipe
    {
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        /// <summary>Exactly the switches the recipe sets; all others are default.</summary>
        public List<EnvSetting> Switches { get; set; } = new();
    }

    public static class EnvRecipeLibrary
    {
        public const string FileName = "env-recipes.json";
        public const string Flag = "--env-recipe";

        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

        /// <summary>Tests: a file in place of the one under <see cref="AppDataPaths"/>.</summary>
        public static string? PathOverride { get; set; }
        private static string FilePath => PathOverride ?? AppDataPaths.Combine(FileName);

        private static EnvRecipe R(string name, string description, params (string N, string V)[] s)
            => new() { Name = name, Description = description, Switches = s.Select(x => new EnvSetting(x.N, x.V)).ToList() };

        /// <summary>Read-only recipes for route comparisons and benchmarks.</summary>
        public static IReadOnlyList<EnvRecipe> BuiltIns { get; } = new List<EnvRecipe>
        {
            R("CPU only (deep)", "Deep zoom on the CPU, even where the GPU measured faster.",
              ("FF_GPU_PERTURB", "0")),
            R("GPU deep: double", "GPU deep-zoom perturbation in double precision (fp64).",
              ("FF_GPU_PERTURB", "1"), ("FF_GPU_PERTURB_PRECISION", "double")),
            R("GPU deep: fp32x2 (two floats)", "GPU deep-zoom perturbation with two floats per number: no fp64, the double kernel's iteration counts (#2030).",
              ("FF_GPU_PERTURB", "1"), ("FF_GPU_PERTURB_PRECISION", "fp32x2")),
            R("GPU deep: fp32 (float-exp)", "GPU deep-zoom perturbation in scaled fp32 / float-exp: fastest, some pixels differ (#2017).",
              ("FF_GPU_PERTURB", "1"), ("FF_GPU_PERTURB_PRECISION", "fp32")),
            R("LA off", "Linear approximation off for every calculator.",
              ("FF_LA", "0")),
            R("LA forced on", "Linear approximation on for every calculator.",
              ("FF_LA", "1")),
            R("GPU LA (opt-in kernels)", "GPU deep frames that want LA run the LA stage kernels, also on the float-exp kernel.",
              ("FF_GPU_PERTURB", "1"), ("FF_GPU_LA", "1"), ("FF_GPU_LA_FX", "1")),
            R("Diagnostics: GPU route log", "Logs why each deep frame did or did not take the GPU path (%TEMP%/ff_gpu_perturb_86.log).",
              ("FF_GPU_PERTURB_DEBUG", "1")),
        };

        /// <summary>Why <paramref name="value"/> is not valid for <paramref name="name"/>, or null.</summary>
        public static string? CheckValue(string name, string? value)
        {
            if (EnvVarCatalog.Find(name) is not { } e) return $"{name} is not a known switch";
            if (string.IsNullOrWhiteSpace(value)) return $"{name} has no value";
            switch (e.Kind)
            {
                case EnvVarKind.Toggle:
                    return value is "0" or "1" ? null : $"{name} takes 0 or 1";
                case EnvVarKind.Choice:
                    return e.Choices!.Contains(value) ? null : $"{name} takes one of {string.Join(", ", e.Choices!)}";
                case EnvVarKind.Number:
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return $"{name} takes a number";
                    if (e.Min is { } lo && d < lo) return $"{name} must be ≥ {lo.ToString(CultureInfo.InvariantCulture)}";
                    if (e.Max is { } hi && d > hi) return $"{name} must be ≤ {hi.ToString(CultureInfo.InvariantCulture)}";
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>The problems with a recipe (empty when it can be applied).</summary>
        public static IReadOnlyList<string> Validate(EnvRecipe recipe)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(recipe.Name)) errors.Add("the recipe has no name");
            foreach (var s in recipe.Switches ?? new())
                if (CheckValue(s.Name, s.Value) is { } err) errors.Add(err);
            foreach (var dup in (recipe.Switches ?? new()).GroupBy(s => s.Name).Where(g => g.Count() > 1))
                errors.Add($"{dup.Key} is set twice");
            return errors;
        }

        // ── user recipes ─────────────────────────────────────────────────────

        private static readonly TolerantJsonList<EnvRecipe> s_persisted = new();
        private static readonly object s_lock = new();

        /// <summary>The saved user recipes (a stored built-in name or a recipe that does
        /// not validate is left out; unreadable entries stay on disk).</summary>
        public static List<EnvRecipe> LoadUser()
        {
            lock (s_lock)
            {
                var list = s_persisted.LoadFile(FilePath, JsonOpts);
                list.RemoveAll(r => r == null || string.IsNullOrWhiteSpace(r.Name) || IsBuiltInName(r.Name));
                foreach (var r in list) { r.Switches ??= new(); r.Description ??= ""; }
                list.RemoveAll(r => Validate(r).Count > 0);
                return list;
            }
        }

        private static void SaveUser(List<EnvRecipe> list)
        {
            lock (s_lock)
            {
                string? dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                AtomicFile.WriteAllText(FilePath, s_persisted.Serialize(list, JsonOpts, x => x.Name));
            }
        }

        /// <summary>Built-ins first, then the user's recipes.</summary>
        public static IReadOnlyList<EnvRecipe> All() => BuiltIns.Concat(LoadUser()).ToList();

        /// <summary>A recipe by name (case-insensitive), built-ins first.</summary>
        public static EnvRecipe? Find(string? name)
            => string.IsNullOrWhiteSpace(name) ? null
             : All().FirstOrDefault(r => string.Equals(r.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

        public static bool IsBuiltInName(string? name)
            => !string.IsNullOrWhiteSpace(name)
            && BuiltIns.Any(r => string.Equals(r.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>Save (or replace) a user recipe. Refuses a blank or built-in name and
        /// a switch value that does not validate.</summary>
        public static bool TrySaveUser(EnvRecipe recipe, out string? error)
        {
            error = null;
            if (recipe == null || string.IsNullOrWhiteSpace(recipe.Name)) { error = "Name the recipe first."; return false; }
            string name = recipe.Name.Trim();
            if (IsBuiltInName(name)) { error = $"'{name}' is a built-in recipe; choose another name."; return false; }
            var copy = new EnvRecipe
            {
                Name = name,
                Description = recipe.Description ?? "",
                Switches = (recipe.Switches ?? new()).Select(s => new EnvSetting(s.Name, s.Value.Trim())).ToList(),
            };
            var errors = Validate(copy);
            if (errors.Count > 0) { error = string.Join("; ", errors); return false; }
            var list = LoadUser();
            int i = list.FindIndex(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) list[i] = copy; else list.Add(copy);
            try { SaveUser(list); }
            catch (Exception ex) { error = ex.Message; return false; }
            return true;
        }

        /// <summary>Rename a user recipe. Refuses a built-in (either name) or a name in use.</summary>
        public static bool TryRenameUser(string? oldName, string? newName, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName)) { error = "Name the recipe first."; return false; }
            if (IsBuiltInName(oldName)) { error = "Built-in recipes can't be renamed."; return false; }
            if (IsBuiltInName(newName)) { error = $"'{newName.Trim()}' is a built-in recipe; choose another name."; return false; }
            var list = LoadUser();
            var r = list.FirstOrDefault(x => string.Equals(x.Name, oldName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (r == null) { error = $"No recipe '{oldName}'."; return false; }
            if (!string.Equals(oldName.Trim(), newName.Trim(), StringComparison.OrdinalIgnoreCase)
                && list.Any(x => string.Equals(x.Name, newName.Trim(), StringComparison.OrdinalIgnoreCase)))
            { error = $"A recipe is already called '{newName.Trim()}'."; return false; }
            r.Name = newName.Trim();
            try { SaveUser(list); }
            catch (Exception ex) { error = ex.Message; return false; }
            return true;
        }

        /// <summary>Delete a user recipe (built-ins are never in the user list).</summary>
        public static bool DeleteUser(string? name)
        {
            if (string.IsNullOrWhiteSpace(name) || IsBuiltInName(name)) return false;
            var list = LoadUser();
            if (list.RemoveAll(r => string.Equals(r.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) == 0) return false;
            try { SaveUser(list); } catch { return false; }
            return true;
        }

        // ── applying ─────────────────────────────────────────────────────────

        /// <summary>The recipe named after <see cref="Flag"/> in <paramref name="args"/>, or null.</summary>
        public static string? NameFrom(IReadOnlyList<string> args)
        {
            for (int i = 0; i + 1 < args.Count; i++)
                if (string.Equals(args[i], Flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        /// <summary>What applying <paramref name="recipe"/> over <paramref name="current"/>
        /// values changes, one line per switch ("FF_X: 1 → default").</summary>
        public static IReadOnlyList<string> Diff(IReadOnlyList<EnvSetting> current, EnvRecipe recipe)
        {
            var from = current.ToDictionary(s => s.Name, s => s.Value, StringComparer.Ordinal);
            var to = recipe.Switches.ToDictionary(s => s.Name, s => s.Value, StringComparer.Ordinal);
            var lines = new List<string>();
            foreach (var e in EnvVarCatalog.All)
            {
                from.TryGetValue(e.Name, out var a);
                to.TryGetValue(e.Name, out var b);
                if (a == b) continue;
                lines.Add($"{e.Name}: {a ?? "default"} → {b ?? "default"}");
            }
            return lines;
        }

        /// <summary>The recipe this batch / launch applied (null: none).</summary>
        public static EnvRecipe? Applied { get; private set; }

        /// <summary>The batch log line for the applied recipe, with what each switch ended
        /// up as in this process (empty with no recipe).</summary>
        public static string LogLine { get; private set; } = "";

        /// <summary>Apply the recipe named in <paramref name="args"/> to this process (a
        /// value set in the shell wins). Used by --batch; the interactive launch goes
        /// through <see cref="EnvironmentSettings.ApplyAtStartup"/>. An unknown name is
        /// left for the batch parser to report. Never throws.</summary>
        public static void ApplyFromArgs(IReadOnlyList<string> args)
        {
            try
            {
                if (Find(NameFrom(args)) is not { } recipe) return;
                var states = EnvironmentSettings.Apply(recipe.Switches, Environment.GetEnvironmentVariable,
                    (n, v) => Environment.SetEnvironmentVariable(n, v));
                Applied = recipe;
                LogLine = Describe(recipe, states);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[env] recipe not applied: {ex.Message}");
            }
        }

        /// <summary>The interactive launch applied <paramref name="recipe"/>
        /// (<see cref="EnvironmentSettings.ApplyAtStartup"/>).</summary>
        public static void MarkApplied(EnvRecipe recipe) => Applied = recipe;

        /// <summary>"env recipe 'X': FF_A=1, FF_B=0 (set in the shell: 1)".</summary>
        public static string Describe(EnvRecipe recipe, IReadOnlyDictionary<string, EnvVarState> states)
        {
            var parts = recipe.Switches.Select(s =>
                states.TryGetValue(s.Name, out var st) && st.Source == EnvVarSource.Shell && st.Value != s.Value
                    ? $"{s.Name}={st.Value} (set in the shell; recipe {s.Value})"
                    : $"{s.Name}={s.Value}");
            var others = states.Where(kv => kv.Value.Source == EnvVarSource.Shell && recipe.Switches.All(s => s.Name != kv.Key))
                .Select(kv => $"{kv.Key}={kv.Value.Value}").ToList();
            string line = $"env recipe '{recipe.Name}': " + string.Join(", ", parts);
            if (others.Count > 0) line += "; also set in the shell: " + string.Join(", ", others);
            return line;
        }
    }
}
