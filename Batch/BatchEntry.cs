// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Batch/BatchEntry.cs
// Entry point for headless --batch processing.
//
// Renders either a single still image or a zoom video to disk without
// showing any UI. Attaches to the parent process's console so the progress
// meter is visible from cmd / PowerShell.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog.Batch
{
    public static class BatchEntry
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();
        private const int ATTACH_PARENT_PROCESS = -1;

        // #1684 — the theme already resolves (built-in or saved colour theme; the
        // same case-insensitive match BatchRenderer.ResolveTheme makes).
        private static bool ThemeKnown(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            foreach (var n in ColorPalette.GetPaletteNames())
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static int Run(string[] args)
        {
            BatchTiming.Start();   // #1640
            // Phase X.3 / Slice 3.2: gate Win32 console-attach so the call is
            // unreachable on non-Win hosts once this file follows the entry
            // point into FracturingFog.App (net10.0). On Linux/macOS
            // stdout/stderr are already wired to the launching terminal.
            // #999 — when both streams are already redirected (the Command panel's
            // Run, a CI log, `> out.txt 2>&1`) write to them; attaching / allocating
            // a console would pop up a window and bypass the pipes.
            if (OperatingSystem.IsWindows() && !(Console.IsOutputRedirected && Console.IsErrorRedirected))
                AttachOrAllocConsole();

            if (args.Length == 1 || (args.Length > 1 && (args[1] == "--help" || args[1] == "-?")))
            {
                PrintUsage();
                return 0;
            }

            if (!BatchOptions.TryParse(args, startIndex: 1, out var opts, out string? err))
            {
                if (err == "__help__") { PrintUsage(); return 0; }
                Console.Error.WriteLine($"batch: {err}");
                Console.Error.WriteLine("Try --batch --help");
                return 2;
            }

            // #2018 — Program applied the recipe before anything read a switch; here the
            // name is checked and the log records what applied.
            if (!string.IsNullOrWhiteSpace(opts.EnvRecipeName))
            {
                if (FracturingFog.Cli.EnvRecipeLibrary.Applied == null)
                {
                    Console.Error.WriteLine($"batch: --env-recipe: no environment recipe named '{opts.EnvRecipeName}'. Known: "
                        + string.Join(", ", System.Linq.Enumerable.Select(FracturingFog.Cli.EnvRecipeLibrary.All(), r => r.Name)));
                    return 2;
                }
                Console.WriteLine("batch: " + FracturingFog.Cli.EnvRecipeLibrary.LogLine);
            }

            // #1615 — a --kfr location fills the view (read here, after the parse).
            if (!BatchOptions.ResolveKfr(opts, out string? kfrError))
            {
                Console.Error.WriteLine($"batch: {kfrError}");
                return 2;
            }
            if (opts.KfrSummary != null) Console.WriteLine($"batch: {opts.KfrPath}: {opts.KfrSummary}");   // #1649

            // #2230 — read a --frag-import script, and say what it sets and what it cannot.
            if (!BatchOptions.ResolveFrag(opts, out var frag, out string? fragError))
            {
                Console.Error.WriteLine($"batch: {fragError}");
                return 2;
            }
            if (frag != null)
            {
                Console.WriteLine($"batch: {opts.FragImportPath}" + (frag.PresetName.Length > 0 ? $", preset {frag.PresetName}" : "") + $": {frag.Summary}");
                foreach (var item in frag.Items) Console.WriteLine($"  frag    : {item}");
                foreach (string note in frag.Notes) Console.WriteLine($"  frag    : {note}");
            }

            // #997 — reject an unknown --param key / bad value before any render
            // starts (the keys are region-snapshot names, resolved Engine-side).
            if (opts.Params.Count > 0
                && RegionFractalParams.FromKeyValues(opts.Params, opts.FractalType, out string? paramError) == null)
            {
                Console.Error.WriteLine($"batch: {paramError}");
                return 2;
            }

            // Load user-defined themes + regions so --region and --theme can
            // resolve names the user authored interactively in earlier runs.
            // Themes always: a user theme can override a built-in of the same name.
            try { FracturingFog.Models.ColorPalette.LoadUserThemes(); } catch { }
            // #1684 — saved ColorGen themes (colorgen.json) too, so --theme resolves
            // them. A still image skips the parse unless its theme is not found yet.
            if (opts.Mode != BatchMode.Image || !ThemeKnown(opts.ThemeName))
            {
                try
                {
                    foreach (var (name, error) in FracturingFog.Models.ColorGenThemeLoader.RegisterSaved())
                        if (string.Equals(name, opts.ThemeName, StringComparison.OrdinalIgnoreCase))
                            Console.Error.WriteLine($"batch: ColorGen theme '{name}' does not parse: {error}");
                }
                catch (Exception ex) { Console.Error.WriteLine($"batch: could not load ColorGen themes: {ex.Message}"); }
            }
            // #1640 — a still image reads the region library only for --region, and
            // the user-code stores only for --region / --equation; skipping them
            // otherwise saves ~0.2 s a run. Every other mode loads them all.
            bool still = opts.Mode == BatchMode.Image;
            bool hasRegion = !string.IsNullOrWhiteSpace(opts.RegionName);
            if (!still || hasRegion)
                try { FractalRegionLibrary.Instance.Load(); } catch { }
            // #947 — user-code regions (UserEquation / Sandbox / UserBulb) name their
            // equation in these stores; without loading them every lookup misses
            // and the frame renders blank. Read-only here: the interactive
            // startup's DSL migrations (which write) are deliberately not run.
            if (!still || hasRegion || opts.EquationName != null)
            {
                try { UserEquationStore.Instance.Load(); } catch { }
                try { SandboxEquationStore.Instance.Load(); } catch { }
                FracturingFog.Models.BulbLanguageMigration.Register();   // #1100 — before the first bulb load
                try { UserBulbStore.Instance.Load(); } catch { }
            }
            // Scene mode also needs the scene + animation libraries so --scene
            // names and shot-attached animations resolve.
            if (opts.Mode == BatchMode.Scene)
            {
                try { FracturingFog.Models.AnimationLibrary.Instance.Load(); } catch { }
                try { FracturingFog.Models.SceneLibrary.Instance.Load(); } catch { }
            }
            // #1311 — slideshow legs play the library's animations (Animation presets,
            // Enable animations).
            if (opts.Mode == BatchMode.Slideshow)
            {
                try { FracturingFog.Models.AnimationLibrary.Instance.Load(); } catch { }
            }

            BatchTiming.Mark("stores");   // #1640

            // #998 — named Lighting & FX preset / animation: resolve before any
            // render starts so a typo fails fast (exit 2) instead of mid-run.
            if (!string.IsNullOrWhiteSpace(opts.LightingPresetName)
                && LightingFxPresetLibrary.Get(LightingFxPresetLibrary.Load(), opts.LightingPresetName!) == null)
            {
                Console.Error.WriteLine($"batch: Lighting & FX preset '{opts.LightingPresetName}' not found in lighting-fx-presets.json.");
                return 2;
            }
            if (!string.IsNullOrWhiteSpace(opts.AnimationName))
            {
                try { FracturingFog.Models.AnimationLibrary.Instance.Load(); } catch { }
                if (FracturingFog.Models.AnimationLibrary.Instance.GetByName(opts.AnimationName) == null)
                {
                    Console.Error.WriteLine($"batch: animation '{opts.AnimationName}' not found in animations.json.");
                    return 2;
                }
                if (opts.Mode != BatchMode.Video)
                    Console.WriteLine("  note     : --animation plays only in --mode video; ignored.");
            }

            // #1611 — compute on the GPU as the live view does (--gpu). Remote
            // renders compute on the server.
            if (!opts.Remote && opts.Mode is not (BatchMode.Regrade or BatchMode.Relight)
                && !BatchGpuSetup.Apply(opts.Gpu, out string? gpuError))
            {
                Console.Error.WriteLine($"batch: {gpuError}");
                return 2;
            }
            // #1788 — --gpu-deep / --deep-route-calibration (after the GPU: a forced pass
            // measures on a device of its own).
            if (!opts.Remote && opts.Mode is not (BatchMode.Regrade or BatchMode.Relight)
                && !BatchDeepRouteSetup.Apply(opts, out string? deepError))
            {
                Console.Error.WriteLine($"batch: {deepError}");
                return 2;
            }
            BatchTiming.Mark("gpu setup");   // #1640

            try
            {
                if (opts.Remote)
                    return RemoteBatchRunner.Run(opts);
                FracturingFog.Models.PaletteWarp.Set(opts.Warp);   // #523
                return opts.Mode switch
                {
                    BatchMode.Image => BatchRenderer.RenderImage(opts),
                    BatchMode.Video => BatchRenderer.RenderVideo(opts),
                    BatchMode.Slideshow => BatchRenderer.RenderSlideshow(opts),
                    BatchMode.Scene => BatchRenderer.RenderScene(opts),
                    BatchMode.Regrade => BatchRenderer.RenderRegrade(opts),
                    BatchMode.Relight => BatchRenderer.RenderRelight(opts),
                    _ => 2,
                };
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine();
                Console.Error.WriteLine($"batch failed: {ex.GetType().Name}: {ex.Message}");
                if (opts.Verbose) Console.Error.WriteLine(ex.StackTrace);
                return 1;
            }
            finally { FracturingFog.Models.PaletteWarp.Set(0); }   // #523
        }

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static void AttachOrAllocConsole()
        {
            if (!AttachConsole(ATTACH_PARENT_PROCESS))
                AllocConsole();

            // Rebind stdout/stderr to the now-attached console — WinExe stubs
            // them out at startup.
            var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            var stderr = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }

        private static void PrintUsage()
        {
            Console.WriteLine("Fracturing Fog — batch processing");
            Console.WriteLine();
            Console.WriteLine("Usage:");
            Console.WriteLine("  FracturingFog --batch [options]");
            Console.WriteLine();
            // #1576 — the .com twin is the console-subsystem launcher (same program).
            Console.WriteLine("From cmd or PowerShell, run FracturingFog.com (or just FracturingFog, which");
            Console.WriteLine("picks the .com): the shell then waits for the render, shows its output in");
            Console.WriteLine("order and gets the exit code. FracturingFog.exe returns to the prompt at once.");
            Console.WriteLine("A --param text value can come from a file: --param KEY=@path (UTF-8).");
            Console.WriteLine();
            Console.WriteLine("A render needs --out plus a view source: --region NAME, or all of");
            Console.WriteLine("--x --y --zoom. --slideshow / --scene / --regrade-exr / --relight-from");
            Console.WriteLine("bring their own source. --remote sends the same options to a server.");
            Console.WriteLine();
            // #993 — the flag reference is generated from BatchFlagCatalog so it
            // can never drift from the parser (guard-tested).
            Console.Write(BatchFlagCatalog.FormatUsage());
            Console.WriteLine("Examples:");
            Console.WriteLine("  FracturingFog --batch --region \"Seahorse Valley\" --theme Fire \\");
            Console.WriteLine("                --width 3840 --height 2160 --out C:\\out\\seahorse.png");
            Console.WriteLine();
            Console.WriteLine("  FracturingFog --batch --mode video --region \"Mini Mandelbrot\" \\");
            Console.WriteLine("                --theme Plasma --seconds 30 --fps 30 --out C:\\out\\zoom.mp4");
            Console.WriteLine();
            Console.WriteLine("  FracturingFog --batch --mode video --region \"Mini Mandelbrot\" \\");
            Console.WriteLine("                --theme Plasma --lossless ffv1 --seconds 30 --out C:\\out\\");
            Console.WriteLine();
            Console.WriteLine("  FracturingFog --batch --slideshow \"Default\" --seconds 90 \\");
            Console.WriteLine("                --width 1920 --height 1080 --fps 30 --encode h264hq \\");
            Console.WriteLine("                --out C:\\out\\slideshow.mp4");
            Console.WriteLine();
            Console.WriteLine("  On another computer (a connection saved in Control Center > Remote):");
            Console.WriteLine("  FracturingFog --batch --remote --connection render-box \\");
            Console.WriteLine("                --region \"Seahorse Valley\" --theme Fire \\");
            Console.WriteLine("                --width 3840 --height 2160 --out C:\\out\\seahorse.png");
            Console.WriteLine();
            Console.WriteLine("  The same from a saved render preset:");
            Console.WriteLine("  FracturingFog --batch --remote --connection render-box \\");
            Console.WriteLine("                --render seahorse_30s --out C:\\out\\zoom.mp4");
        }
    }
}
