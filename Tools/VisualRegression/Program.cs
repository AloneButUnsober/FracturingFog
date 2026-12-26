// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Tools/VisualRegression/Program.cs
//
// Visual-regression harness for Fracturing Fog. Drives the main app's
// `--batch --mode image` path against a fixed set of fractal/region/theme
// cases, SHA256s each output PNG's decoded pixels, and either writes a baseline
// manifest (`record`) or asserts against it (`verify`).
//
// #1780 — the hash covers the pixels, not the file (PngPixelHash, linked from
// Engine/Imaging): width, height and straight RGBA. It used to hash the file
// bytes, so PR #1645's encoder change (#1640: Skia → ParallelPngWriter, opaque
// frames RGB instead of RGBA) failed every case with no pixel changed, and the
// harness caught nothing until it was re-recorded. Two cases render with a
// translucent interior (--interior-alpha) so straight-alpha output stays covered.
//
// Roadmap reference: Performance-Roadmap "Visual regression harness" and
// Lighting-FX "Bit-identity smoke test" cross-cutting items. Gating
// future GPU/SIMD/perturbation rewrites against silent pixel drift.
//
// Tool is intentionally engine-free — it shells out via `dotnet run` so
// it works regardless of which calculators are wired in the current
// FracturingFog.App configuration.
//
// The baseline is host-specific (#1292). Flame and the Buddhabrot family
// split their sampling by Environment.ProcessorCount, and Buddhabrot can run
// on the GPU, so their hashes can differ on another machine. On a new host,
// run `verify` on a known-good main first and `record` if only those differ.
// Cases render with --no-watermark, because the watermark prints the app
// version.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FracturingFog.Tools.VisualRegression;

internal static class Program
{
    private const string BaselineFile = "Tools/VisualRegression/baseline.json";
    private const int DefaultWidth   = 256;
    private const int DefaultHeight  = 256;

    // Shells the WinExe today — only assembly that wires the BatchEntry CLI. The
    // cross-platform FracturingFog.App stub doesn't yet handle --batch (filed
    // separately). Flip this once App grows its own batch dispatch.
    private const string BatchProject = "FracturingFogCLD.csproj";

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 2;
        }

        // #1210 — where the pictures and report.txt go (default out/visual-regression).
        // --no-build checks the Release build that is there: a running program cannot be rebuilt.
        string? outDir = null;
        bool build = true;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--no-build") build = false;
            else if (args[i] == "--out" && i + 1 < args.Length) outDir = Path.GetFullPath(args[++i]);
            else { PrintUsage(); return 2; }
        }

        string verb = args[0].ToLowerInvariant();
        return verb switch
        {
            "record" => Run(record: true, outDir, build),
            "verify" => Run(record: false, outDir, build),
            "list"   => PrintCases(),
            _        => HelpExit(verb),
        };
    }

    private static int HelpExit(string verb)
    {
        Console.Error.WriteLine($"Unknown verb '{verb}'.");
        PrintUsage();
        return 2;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  dotnet run --project Tools/VisualRegression -- record [--out FOLDER] [--no-build]");
        Console.WriteLine("  dotnet run --project Tools/VisualRegression -- verify [--out FOLDER] [--no-build]");
        Console.WriteLine("  dotnet run --project Tools/VisualRegression -- list");
        Console.WriteLine();
        Console.WriteLine("Baseline file: " + BaselineFile);
    }

    private static int PrintCases()
    {
        foreach (var c in DefaultCases())
            Console.WriteLine($"{c.Name,-32} {string.Join(' ', c.Args)}");
        return 0;
    }

    private static int Run(bool record, string? outDir, bool build)
    {
        // The same lines on the console and in report.txt beside the pictures.
        var report = new List<string>();
        void Say(string line) { report.Add(line); Console.WriteLine(line); }
        void Fail(string line) { report.Add(line); Console.Error.WriteLine(line); }

        string repoRoot = ResolveRepoRoot();
        string baselinePath = Path.Combine(repoRoot, BaselineFile);
        string workDir = outDir ?? Path.Combine(repoRoot, "out", "visual-regression");
        Directory.CreateDirectory(workDir);

        var cases = DefaultCases();

        // Build once, then run every case with --no-build (#1292). A per-case
        // `dotnet run` re-checks the build each time.
        int buildRc = build ? BuildApp(repoRoot) : 0;
        if (buildRc != 0)
        {
            Console.Error.WriteLine($"Build of {BatchProject} failed (exit {buildRc}).");
            return 1;
        }

        var baseline = record
            ? new Baseline { Cases = new() }
            : LoadBaseline(baselinePath);

        int failed = 0;
        var results = new List<CaseRecord>(cases.Count);

        foreach (var c in cases)
        {
            string pngPath = Path.Combine(workDir, c.Name + ".png");
            File.Delete(pngPath);

            int rc = RunBatch(repoRoot, c.Args, pngPath);
            if (rc != 0 || !File.Exists(pngPath))
            {
                Fail($"FAIL  {c.Name}  batch exit={rc}, png missing");
                failed++;
                continue;
            }

            string sha = FracturingFog.Imaging.PngPixelHash.OfFile(pngPath);   // #1780: pixels, not bytes
            results.Add(new CaseRecord { Name = c.Name, Sha256 = sha, Args = c.Args });

            if (record)
            {
                Say($"REC   {c.Name}  {sha}");
                continue;
            }

            string? expected = baseline.Cases.Find(r => r.Name == c.Name)?.Sha256;
            if (expected == null)
            {
                Fail($"MISS  {c.Name}  no baseline entry");
                failed++;
            }
            else if (!string.Equals(expected, sha, StringComparison.OrdinalIgnoreCase))
            {
                Fail($"DIFF  {c.Name}  expected={expected[..12]}..  got={sha[..12]}..");
                failed++;
            }
            else
            {
                Say($"OK    {c.Name}");
            }
        }

        if (record)
        {
            // #1292 — a case that fails to render must not be dropped from the
            // baseline silently; that left 18 of 40 cases unrecorded for months.
            if (failed > 0)
            {
                Console.Error.WriteLine($"{failed} case(s) failed to render; baseline NOT written.");
                return 1;
            }
            baseline.Cases = results;
            File.WriteAllText(baselinePath, JsonSerializer.Serialize(baseline, JsonOpts));
            Console.WriteLine($"Wrote {results.Count} baseline entries to {baselinePath}");
            return 0;
        }

        Console.WriteLine();
        Say($"{cases.Count - failed}/{cases.Count} passed.");
        File.WriteAllLines(Path.Combine(workDir, "report.txt"), report);
        return failed == 0 ? 0 : 1;
    }

    // ── Cases ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Default case matrix. One entry per fractal family at default-knob
    /// values, 256×256, HSV theme. Designed to be cheap (sub-second per case)
    /// so the full pass runs in CI inside a minute.
    /// </summary>
    private static List<Case> DefaultCases()
    {
        // FractalType enum names from Abstractions/Models/Enums.cs. BatchOptions
        // matches with ignoreCase=true so "BuddhaBrot"/"buddhabrot" both resolve.
        // Magnet1/Magnet2 — note enum literal uses digit, not English suffix.
        // Adding a new entry here requires a fresh `record` pass — any
        // missing baseline.json entry surfaces as MISS on the next verify.
        string[] fractals =
        {
            // 2D escape-time families
            "Mandelbrot",
            "Julia",
            "BurningShip",
            "Tricorn",
            "Multibrot",
            "Phoenix",
            "Newton",
            "Nova",
            "TearDrop",
            "Magnet1",
            "Magnet2",
            "Halley",
            "Secant",
            "Glynn",
            "Spider",
            // Histogram / orbit-replay families
            "BuddhaBrot",
            "Nebulabrot",
            "AntiBuddhabrot",
            "AntiNebulabrot",
            "Logistic",
            // Procedural / stochastic
            "IFS",
            "LSystem",
            "StrangeAttractor",
            "Plasma",
            "Apollonian",
            "Dla",
            "Flame",
            // 3D raymarchers
            "Mandelbulb",
            "Mandelbox",
            "AmazingOctahedron",   // #2229
            "Kifs",
            "QuaternionJulia",
            "QuaternionMandelbrot",
            "BicomplexMandelbrot",
            "Kleinian",
            // CalcGen-generated demo family
            "GeneratedMandelbrotZ2",
            "GeneratedMandelbrotZ3",
            "GeneratedMandelbrotZ4",
            "GeneratedMandelbrotZ5",
            "GeneratedTricorn",
            "GeneratedBurningShip",
        };

        var cases = new List<Case>();
        foreach (var f in fractals)
        {
            // BatchOptions validator requires --region OR (--x --y --zoom). The
            // procedural / non-escape-time families (Plasma/IFS/LSystem/Flame/
            // DLA/Apollonian/StrangeAttractor) ignore centre+zoom internally —
            // pass canonical (0,0,0.5) for the 14 escape-time families and let
            // the others use it as a dummy. Result is a stable fingerprint per
            // family at default parameters.
            cases.Add(new Case
            {
                Name = $"{f.ToLowerInvariant()}-default",
                Args = new[]
                {
                    "--fractal", f,
                    "--theme", "HSV",
                    "--x", "0",
                    "--y", "0",
                    "--zoom", "0.5",
                    "--width", DefaultWidth.ToString(),
                    "--height", DefaultHeight.ToString(),
                    "--quality", "Standard",
                    // The watermark prints the app version, which would change
                    // every hash on each version bump (#1292).
                    "--no-watermark",
                },
            });
        }
        // #1780 — straight-alpha output: the Mandelbrot with a half-transparent and a
        // fully transparent interior (RGBA files; every other case is opaque, RGB).
        foreach (int alpha in new[] { 128, 0 })
        {
            cases.Add(new Case
            {
                Name = $"mandelbrot-interior-alpha-{alpha}",
                Args = new[]
                {
                    "--fractal", "Mandelbrot",
                    "--theme", "HSV",
                    "--x", "0",
                    "--y", "0",
                    "--zoom", "0.5",
                    "--width", DefaultWidth.ToString(),
                    "--height", DefaultHeight.ToString(),
                    "--quality", "Standard",
                    "--interior-alpha", alpha.ToString(),
                    "--no-watermark",
                },
            });
        }
        // #1864 (epic #1428, C11) — past 1e100: the Unbounded tier's arbitrary-precision path.
        //   • 1e150 on the dense Misiurewicz point: past OD's dense separation floor (~1e134,
        //     --qdfloorsweep), so the exact centre carries the view; AP reference orbit.
        //   • 1e320 there: past double (log zoom) and floatexp pixels.
        //   • 1e498 on the period-415 antenna minibrot next to c = -2 (S1864): a whole copy
        //     of the set, framed through the atom-size map like the home view.
        // 128×128 with a fixed --iter keeps them a few seconds each.
        foreach (var (name, x, y, zoom, iter) in new[]
        {
            ("mandelbrot-deep-1e150-exact", MisiurewiczX, MisiurewiczY, "1e150", "3000"),
            ("mandelbrot-deep-1e320-floatexp", MisiurewiczX, MisiurewiczY, "1e320", "5000"),
            ("mandelbrot-deep-1e498-minibrot", AntennaX, "0", "8.656489497115256e497", "41500"),
        })
        {
            cases.Add(new Case
            {
                Name = name,
                Args = new[]
                {
                    "--fractal", "Mandelbrot",
                    "--theme", "HSV",
                    "--x", x,
                    "--y", y,
                    "--zoom", zoom,
                    "--iter", iter,
                    "--width", "128",
                    "--height", "128",
                    "--quality", "Unbounded",
                    "--no-watermark",
                },
            });
        }
        return cases;
    }

    // #1864 — the Misiurewicz point near -0.1011 + 0.9563i (preperiod 4, Newton-refined) to
    // 340 digits, and the period-415 antenna minibrot's view centre (nucleus + Size·(-0.5)).
    private const string MisiurewiczX = "-0.1010963638456221610257854457386225654638054428262534838769311776607808407404705842748212198105167790334045319085567411939715461442609118823557039076803016157584181434354544823068106664029419378267411891607819526448995396995334466823393126699009817557150425206538866991861344333961600610562775385144259609560703568221643279956133036926714760";
    private const string MisiurewiczY = "0.9562865108091415007710960577299774358098333365105291700343143215005246590657167325269784107873398072043444724926469284366752406567465722656200815719741551313831228054884443810571677870203738395055477279309548311953190385170024877917670113105649462054553485859930615004427397447762045980085973915977603864276670744042253335354323566859404712";
    private const string AntennaX = "-1.99999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999999793226631245706117772959322209938072785024259123114596275346071507971233254118134864020948224706163650145917528945013557159770451246161747700143805730921028107309240320585968148920040602467950515650236660564095520733516396784332166560536798188959505408304556814392339467106004147449";

    // ── Batch shell-out ──────────────────────────────────────────────────────

    private static int BuildApp(string repoRoot)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
        };
        foreach (var a in new[] { "build", "-c", "Release", "-v", "q", "-nologo", BatchProject })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        return p.ExitCode;
    }

    private static int RunBatch(string repoRoot, IReadOnlyList<string> caseArgs, string outPng)
    {
        // dotnet run -c Release --no-build --project FracturingFogCLD.csproj -- --batch --mode image
        //     --out <pngPath> <case args ...>
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("Release");
        psi.ArgumentList.Add("--no-build");
        psi.ArgumentList.Add("--project");
        psi.ArgumentList.Add(BatchProject);
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add("--batch");
        psi.ArgumentList.Add("--mode");
        psi.ArgumentList.Add("image");
        psi.ArgumentList.Add("--out");
        psi.ArgumentList.Add(outPng);
        // #1611 — --batch computes on the GPU by default now; the baselines are
        // CPU renders, so pin the CPU (a GPU would make them device-specific too).
        psi.ArgumentList.Add("--gpu");
        psi.ArgumentList.Add("off");
        foreach (var a in caseArgs) psi.ArgumentList.Add(a);

        using var p = Process.Start(psi)!;
        // Drain stdout/stderr so the child never blocks writing into a full
        // pipe buffer. Flame's progress chatter alone is big enough to wedge
        // the child mid-render if we don't read. BeginOutputReadLine without
        // a handler still drains the pipe — the bytes are discarded.
        p.OutputDataReceived += static (_, _) => { };
        p.ErrorDataReceived  += static (_, _) => { };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        // BuildApp ran once up front; each case renders in about a second at
        // 256² Standard.
        p.WaitForExit(600_000);
        return p.HasExited ? p.ExitCode : -1;
    }

    // ── Hash ─────────────────────────────────────────────────────────────────

    // #1780 — PngPixelHash.OfFile (Engine/Imaging/PngPixelHash.cs, linked in the
    // csproj): SHA-256 of the decoded pixels, so an encoder change alone can't fail
    // a case.

    // ── Repo root + baseline I/O ─────────────────────────────────────────────

    /// <summary>
    /// Walk up from the running exe until a directory containing
    /// `FracturingFogCLD.sln` (the solution root) is found.
    /// </summary>
    private static string ResolveRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln")))
            dir = dir.Parent;
        if (dir == null)
            throw new InvalidOperationException("Cannot locate repo root (FracturingFogCLD.sln not found above " + AppContext.BaseDirectory + ").");
        return dir.FullName;
    }

    private static Baseline LoadBaseline(string path)
    {
        if (!File.Exists(path))
            return new Baseline { Cases = new() };
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<Baseline>(json, JsonOpts) ?? new Baseline { Cases = new() };
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // ── Models ───────────────────────────────────────────────────────────────

    private sealed class Case
    {
        public string Name { get; set; } = "";
        public string[] Args { get; set; } = Array.Empty<string>();
    }

    private sealed class Baseline
    {
        public List<CaseRecord> Cases { get; set; } = new();
    }

    private sealed class CaseRecord
    {
        public string Name { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public string[] Args { get; set; } = Array.Empty<string>();
    }
}
