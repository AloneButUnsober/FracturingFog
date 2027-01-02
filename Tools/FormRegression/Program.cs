// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Tools/FormRegression (#2459): draws the forms of the app off screen and compares them with a
// baseline, so a layout change is seen. The counterpart for rendered fractals is Tools/VisualRegression.
//
//   dotnet run -c Release --project Tools/FormRegression -- verify [--out FOLDER] [--only TEXT]
//   dotnet run -c Release --project Tools/FormRegression -- record [--out FOLDER]
//   dotnet run -c Release --project Tools/FormRegression -- list
//   dotnet run -c Release --project Tools/FormRegression -- names   (buttons and help targets without a name, #2516)
//
// Two baselines:
//   layout.txt (in the repository): place and size of every control. Fails `verify` on a change.
//   FOLDER/baseline/*.png (not in the repository): pictures from the last `record` on this machine.
//     Text is drawn a little differently from machine to machine, so they stay where they were made.
//     Without them, or when layout.txt has changed since, only the layout is compared.
//
// A changed form gets before, after and difference pictures in FOLDER/changed.
// Exit code: 0 the same, 1 something changed or a form failed to open, 2 wrong use.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using FracturingFog.Abstractions;
using ReactiveUI.Avalonia;
using SkiaSharp;
using System.Globalization;

namespace FracturingFog.Tools.FormRegression;

internal static class Program
{
    private const string LayoutFile = "Tools/FormRegression/layout.txt";

    [STAThread]
    private static int Main(string[] args)
    {
        string verb = args.Length > 0 ? args[0] : "";
        string? outDir = null, only = null;
        bool bad = verb is not ("record" or "verify" or "list" or "names");
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length) outDir = Path.GetFullPath(args[++i]);
            else if (args[i] == "--only" && i + 1 < args.Length && verb == "verify") only = args[++i];
            else bad = true;
        }
        if (bad)
        {
            Console.WriteLine("Usage: FormRegression record [--out FOLDER] | verify [--out FOLDER] [--only TEXT] | list | names");
            return 2;
        }

        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string root = RepoRoot(), layoutPath = Path.Combine(root, LayoutFile);
        outDir ??= Path.Combine(root, "out", "form-regression");
        // Nothing of the machine's own: its FF_ switches (the Environment panel shows them) and its number format.
        foreach (string name in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(k => k.StartsWith("FF_", StringComparison.OrdinalIgnoreCase)).ToList())
            Environment.SetEnvironmentVariable(name, null);
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("en-US");
        // The user's own settings are neither read nor written.
        string data = Path.Combine(Path.GetTempPath(), "ff-forms-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        AppDataPaths.SetProcessRootOverride(data);
        int code;
        try
        {
            AppBuilder.Configure<FracturingFog.UI.Avalonia.App>().UseSkia().WithInterFont().UseReactiveUI(_ => { })
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .With(new Win32PlatformOptions { OverlayPopups = true }).SetupWithoutStarting();
            code = Run(verb, outDir, only, layoutPath, data);
        }
        finally
        {
            // A delayed save of a view model can put a file back: look again after a moment.
            for (int i = 0; i < 5 && Directory.Exists(data); i++)
            {
                try { Directory.Delete(data, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                Thread.Sleep(200);
            }
        }
        Environment.Exit(code);   // view models leave timers behind
        return code;
    }

    private static int Run(string verb, string outDir, string? only, string layoutPath, string data)
    {
        string pictures = Path.Combine(outDir, verb == "record" ? "baseline" : "now");
        Directory.CreateDirectory(pictures);
        var shot = new FormShots(pictures, [(data, "(data)"), (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "(user)")], only);
        shot.DrawAll();
        foreach (string f in shot.Failures) Console.WriteLine("FAIL  " + f);
        Console.WriteLine($"{shot.Forms.Count} forms, {shot.Forms.Values.Sum(b => b.Count)} controls, {shot.Failures.Count} failed to open.");

        if (verb == "names")
        {
            foreach (string u in shot.Unnamed) Console.WriteLine(u);
            Console.WriteLine($"{shot.Unnamed.Count} buttons and help targets without a name.");
            return shot.Unnamed.Count + shot.Failures.Count == 0 ? 0 : 1;
        }
        if (verb == "list")
        {
            foreach (var (name, boxes) in shot.Forms) Console.WriteLine($"{name,-34} {boxes.Count} controls");
            Console.WriteLine("Views that no form shows:");
            foreach (string v in shot.ViewsNotDrawn()) Console.WriteLine("  " + v);
            return shot.Failures.Count == 0 ? 0 : 1;
        }
        if (verb == "record")
        {
            if (shot.Failures.Count > 0) { Console.WriteLine("Baseline NOT written."); return 1; }
            string text = FormLayout.Write(shot.Forms);
            File.WriteAllText(layoutPath, text);
            File.WriteAllText(Path.Combine(pictures, "layout.txt"), text);
            Console.WriteLine("Wrote " + layoutPath);
            return 0;
        }
        return Verify(shot, outDir, only, layoutPath) && shot.Failures.Count == 0 ? 0 : 1;
    }

    private static bool Verify(FormShots shot, string outDir, string? only, string layoutPath)
    {
        string layoutText = File.ReadAllText(layoutPath).Replace("\r\n", "\n");
        var old = FormLayout.Read(layoutText);
        string basePictures = Path.Combine(outDir, "baseline"), changed = Path.Combine(outDir, "changed"), mark = Path.Combine(basePictures, "layout.txt");
        bool comparePictures = File.Exists(mark) && File.ReadAllText(mark) == layoutText;
        if (!comparePictures) Console.WriteLine("Layout only: no pictures of this baseline on this machine (`record` makes them).");
        if (Directory.Exists(changed)) foreach (string f in Directory.GetFiles(changed, "*.png")) File.Delete(f);

        int differ = 0;
        foreach (string gone in old.Keys.Where(k => !shot.Forms.ContainsKey(k) && (only == null || k.Contains(only, StringComparison.OrdinalIgnoreCase))))
        { Console.WriteLine($"GONE  {gone}"); differ++; }
        foreach (var (name, boxes) in shot.Forms)
        {
            if (!old.TryGetValue(name, out var before)) { Console.WriteLine($"NEW   {name}: not in the baseline"); differ++; continue; }
            var lines = FormLayout.Compare(before, boxes);
            string a = Path.Combine(basePictures, name + ".png"), b = Path.Combine(outDir, "now", name + ".png");
            int pixels = comparePictures && File.Exists(a) ? PictureDiff(a, b, lines.Count > 0, Path.Combine(changed, name)) : 0;
            if (pixels > 0) lines.Add($"picture: {pixels} pixels differ");
            if (lines.Count == 0) continue;
            differ++;
            Console.WriteLine($"DIFF  {name}");
            foreach (string l in lines) Console.WriteLine("      " + l);
        }
        Console.WriteLine(differ == 0 ? "All forms are as in the baseline." : $"{differ} form(s) differ. Pictures: {changed}");
        return differ == 0;
    }

    /// <summary>Counts differing pixels and, when there are any, writes before, after and a picture
    /// with the differences in yellow over the darkened form.</summary>
    private static int PictureDiff(string before, string after, bool always, string target)
    {
        if (!always && File.ReadAllBytes(before).AsSpan().SequenceEqual(File.ReadAllBytes(after))) return 0;
        using var a = SKBitmap.Decode(before);
        using var b = SKBitmap.Decode(after);
        SKColor[] p = a.Pixels, q = b.Pixels;
        var d = new SKColor[q.Length];
        int n = a.Width == b.Width && a.Height == b.Height ? 0 : Math.Abs(p.Length - q.Length);
        for (int y = 0, i = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++, i++)
            {
                SKColor c = q[i];
                bool same = x < a.Width && y < a.Height && p[y * a.Width + x] == c;
                if (!same) n++;
                d[i] = same ? new SKColor((byte)(c.Red / 3), (byte)(c.Green / 3), (byte)(c.Blue / 3)) : new SKColor(0xFF, 0xCC, 0x00);
            }
        if (n > 0 || always)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(before, target + "-1-before.png", true);
            File.Copy(after, target + "-2-after.png", true);
            using var marked = new SKBitmap(b.Width, b.Height) { Pixels = d };
            using var png = marked.Encode(SKEncodedImageFormat.Png, 100);
            using var f = File.Create(target + "-3-difference.png");
            png.SaveTo(f);
        }
        return n;
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "FracturingFogCLD.sln"))) return d.FullName;
        throw new InvalidOperationException("Run this from a checkout of the repository.");
    }
}
