// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Server.Tests/RemoteRequestTests.cs
// #2506 - the ordinary batch flags as a remote request. The oracle is the server's own
// reading of the request (HostFractalRenderEngine.LoadRegion + RegionParameters) against
// what the same command renders on this computer (BatchRenderer.BuildFractalParameters):
// a flag the catalog calls remote has to arrive, and one it does not has to be refused.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Batch;
using FracturingFog.Client;
using FracturingFog.Models;
using FracturingFog.Server.Guard;
using FracturingFog.Server.Protocol;
using FracturingFog.Server.Tls;
using FracturingFog.ServerHost;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class RemoteRequestTests
{
    private static readonly string[] View = { "--x", "-0.75", "--y", "0.1", "--zoom", "3", "--out", "o.png" };
    private static readonly string[] Remote = { "--remote", "--connection", "box" };

    private static BatchOptions Parse(params string[] args)
    {
        Assert.True(BatchOptions.TryParse(args, 0, out var o, out var error), error);
        return o;
    }

    private static string? Error(params string[] args)
        => BatchOptions.TryParse(args, 0, out _, out var error) ? null : error;

    private static string Sample(BatchFlagSpec s, double at = 0.37)
    {
        if (s.Name == BatchFlags.Param) return "EscapeIterationScale=2.5";
        if (s.Example != null) return s.Example;
        switch (s.Kind)
        {
            case BatchFlagKind.Choice: return s.Choices.First(c => !string.Equals(c, s.Default, StringComparison.OrdinalIgnoreCase));
            case BatchFlagKind.Text or BatchFlagKind.Path: return "x";
            case BatchFlagKind.Color: return "#102030";
            case BatchFlagKind.Vector: return string.Join(",", Enumerable.Repeat("0.3", s.Arity));
        }
        double v = (s.Min, s.Max) switch
        {
            (double lo, double hi) => lo + (hi - lo) * at,
            (double lo, null) => lo + 3 * at,
            (null, double hi) => hi - 1,
            _ => 1 + 3 * at,
        };
        return s.Kind == BatchFlagKind.Int ? ((long)Math.Ceiling(v)).ToString(CultureInfo.InvariantCulture) : v.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>Every parameter as text, the lighting block field by field.</summary>
    private static Dictionary<string, string> Read(FractalParameters p)
    {
        var d = new Dictionary<string, string>();
        foreach (var pi in typeof(FractalParameters).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (pi.GetIndexParameters().Length > 0 || !pi.CanWrite) continue;
            object? v = pi.GetValue(p);
            d[pi.Name] = pi.Name == nameof(FractalParameters.Lighting)
                ? JsonSerializer.Serialize(LightingFxPresetData.FromFx(p.Lighting))
                : v is System.Numerics.Complex z ? FormattableString.Invariant($"{z.Real:R} {z.Imaginary:R}")
                : v is System.Collections.IEnumerable and not string ? JsonSerializer.Serialize(v) : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        }
        return d;
    }

    private static FractalParameters OnServer(RenderRequestDto req)
        => HostFractalRenderEngine.RegionParameters(HostFractalRenderEngine.LoadRegion(Wire(req)));

    /// <summary>The request as the server gets it.</summary>
    private static RenderRequestDto Wire(RenderRequestDto req)
        => JsonSerializer.Deserialize<RenderRequestDto>(JsonSerializer.Serialize(req))!;

    // The flags whose value becomes render parameters, with what they need beside them.
    private static string[] Companions(BatchFlagSpec s)
    {
        var a = new List<string>(View);
        if (s.Fractals.Length > 0) a.AddRange(new[] { "--fractal", s.Fractals[0].ToString() });
        else if (s.Name == BatchFlags.Param || s.Group == BatchFlagGroup.DomainWarp) a.AddRange(new[] { "--fractal", "Julia" });
        else if (s.Group is BatchFlagGroup.Relief or BatchFlagGroup.ReliefCamera or BatchFlagGroup.Froxel
                 or BatchFlagGroup.Denoise or BatchFlagGroup.Relight or BatchFlagGroup.Isolate)
            a.AddRange(s.Name == BatchFlags.Relief ? Array.Empty<string>() : new[] { "--relief" });
        return a.ToArray();
    }

    private static string[] With(string[] args, BatchFlagSpec s, double at = 0.37)
        => s.TakesValue ? args.Concat(new[] { s.Name, Sample(s, at) }).ToArray() : args.Append(s.Name).ToArray();

    [Fact]
    public void EveryFlag_ArrivesOnTheServer_OrIsRefusedByName()
    {
        var wrong = new List<string>();
        int arrived = 0;
        foreach (var s in BatchFlagCatalog.All.Where(s => (s.Modes & BatchModes.Image) != 0))
        {
            var args = With(Companions(s), s);
            bool remote = (s.Modes & BatchModes.Remote) != 0;
            string? error = Error(Remote.Concat(args).ToArray());
            if (remote && error != null) wrong.Add($"{s.Name}: called remote but refused ({error})");
            if (!remote && error?.Contains(s.Name) != true) { wrong.Add($"{s.Name}: not refused by name ({error ?? "accepted"})"); continue; }
            if (s.Kind == BatchFlagKind.Path || s.Name is BatchFlags.Region or BatchFlags.Equation or BatchFlags.EquationSource
                or BatchFlags.LightingPreset or BatchFlags.FragPreset or BatchFlags.WatermarkName) continue;   // need a file or a saved name

            Dictionary<string, string> before, here, there;
            try
            {
                before = Read(BatchRenderer.BuildFractalParameters(Parse(Companions(s))));
                here = Read(BatchRenderer.BuildFractalParameters(Parse(args)));
                if (s.TakesValue && here.All(kv => before[kv.Key] == kv.Value))   // the sample was the default
                    here = Read(BatchRenderer.BuildFractalParameters(Parse(args = With(Companions(s), s, 0.74))));
                there = Read(OnServer(RemoteRequestBuilder.Build(Parse(args), out _)));
            }
            catch (Exception ex) { wrong.Add($"{s.Name}: {ex.GetType().Name} {ex.Message}"); continue; }
            var changed = here.Where(kv => before[kv.Key] != kv.Value).Select(kv => kv.Key).ToList();
            if (changed.Count == 0) { if (remote && s_parameterGroups.Contains(s.Group)) wrong.Add($"{s.Name}: the sample {Sample(s)} changes nothing"); continue; }
            var lost = changed.Where(k => there[k] != here[k]).ToList();
            if (remote && lost.Count > 0) wrong.Add($"{s.Name}: called remote but lost {string.Join(", ", lost)}");
            if (!remote && lost.Count == 0) wrong.Add($"{s.Name}: refused although {string.Join(", ", changed)} would arrive");
            if (remote && lost.Count == 0) arrived++;
        }
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.True(arrived > 100, $"only {arrived} flags were followed to the server");
    }

    private static readonly HashSet<BatchFlagGroup> s_parameterGroups = new()
    {
        BatchFlagGroup.FractalParams, BatchFlagGroup.DomainWarp, BatchFlagGroup.Relief, BatchFlagGroup.ReliefCamera,
        BatchFlagGroup.Froxel, BatchFlagGroup.Glass, BatchFlagGroup.Denoise, BatchFlagGroup.Relight,
        BatchFlagGroup.Volumetric, BatchFlagGroup.Isolate, BatchFlagGroup.Lights, BatchFlagGroup.Stereo,
    };

    // ── The picture ──────────────────────────────────────────────────────────

    private sealed class Quiet : ISessionLog
    {
        public void Info(string line) { }
        public void Warn(string line) { }
        public void Err(string line) { }
    }

    private static string TempDir() => Directory.CreateTempSubdirectory("ff-remote-").FullName;

    private static (int W, int H, SkiaSharp.SKColor[] Px) Pixels(string path)
    {
        using var b = SkiaSharp.SKBitmap.Decode(path);
        Assert.NotNull(b);
        return (b.Width, b.Height, b.Pixels);
    }

    // The same command on this computer and through the server's engine gives the same picture, the watermark
    // line included. (--no-taa: a server's still has no temporal samples.)
    [Theory]
    [InlineData("--x -0.7436 --y 0.1318 --zoom 900 --iter 700 --theme Fire --quality High")]
    [InlineData("--fractal Julia --x 0 --y 0 --zoom 1 --param JuliaCRe=-0.4 --param JuliaCIm=0.6 --domain-warp --relief --relief-height 1.4 --light1-color #FFCC00 --iter 300")]
    [InlineData("--x -0.5 --y 0 --zoom 1 --iter 300 --relief-raymarch --relief-camera-elevation 60 --fog-density 0.2")]
    [InlineData("--fractal Newton --x 0 --y 0 --zoom 1 --param NewtonExponent=5 --iter 120")]
    [InlineData("--fractal Mandelbulb --x 0 --y 0 --zoom 1 --param Cam3DDistance=2.6 --light1-intensity 1.7")]
    [InlineData("--x -0.5 --y 0.2 --zoom 2 --iter 300 --rotate --dpi 150")]
    public async Task The_Remote_Picture_Is_The_Local_One(string look)
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = TempDir();
        try
        {
            var args = look.Split(' ').Concat(new[] { "--width", "160", "--height", "100" }).ToArray();
            string here = Path.Combine(dir, "here.png");
            Assert.Equal(0, BatchRenderer.RenderImage(Parse(args.Concat(new[] { "--no-taa", "--out", here }).ToArray())));

            var opts = Parse(Remote.Concat(args).Concat(new[] { "--out", "there.png" }).ToArray());
            var req = Wire(RemoteRequestBuilder.Build(opts, out _));
            RegionPayloadValidator.Validate(req.RegionJson!);
            if (req.PosterDpi is int dpi)   // FFServer's poster arithmetic
                (req.Width, req.Height) = ((int)Math.Ceiling(req.PosterInchesW!.Value * dpi), (int)Math.Ceiling(req.PosterInchesH!.Value * dpi));
            var art = await new HostFractalRenderEngine().RenderAsync(req, dir, new Quiet(), ct);

            var a = Pixels(here); var b = Pixels(art.FilePath);
            Assert.Equal((160, 100), (a.W, a.H));
            Assert.Equal((a.W, a.H), (b.W, b.H));
            Assert.True(a.Px.Distinct().Count() > 20, "the picture is flat");
            int differ = a.Px.Zip(b.Px).Count(p => p.First != p.Second);
            Assert.True(differ == 0, $"{differ} of {a.Px.Length} pixels differ");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void A_Saved_Region_Is_Sent_Whole()
    {
        var region = FractalRegionLibrary.Instance.All.First(r => r.FractalType == FractalType.Mandelbrot && r.CenterXLo != 0);
        var req = Wire(RemoteRequestBuilder.Build(Parse("--remote", "--connection", "box", "--region", region.Name, "--out", "o.png"), out _));
        var there = HostFractalRenderEngine.LoadRegion(req)!;
        Assert.Null(req.RegionName);   // a region of that name on the server would win over the one sent
        Assert.Equal(region.Name, there.Name);
        Assert.Equal((region.CenterX, region.CenterXLo, region.CenterX2, region.CenterY, region.CenterYLo, region.CenterY2),
                     (req.CenterX, req.CenterXLo, req.CenterX2, req.CenterY, req.CenterYLo, req.CenterY2));
        Assert.Equal((region.CenterXLo, region.CenterYLo), (there.CenterXLo, there.CenterYLo));
        Assert.Equal((region.Zoom, region.Zoom), (there.Zoom, req.Zoom));
    }

    [Fact]
    public void A_Centre_And_Zoom_Past_Double_Arrive_Exactly()
    {
        string x = "-1.7498" + string.Concat(Enumerable.Repeat("0123456789", 50)) + "7", y = "0." + new string('0', 480) + "31";
        var opts = Parse("--remote", "--connection", "box", "--x", x, "--y", y, "--zoom", "1e480", "--out", "o.png");
        var req = Wire(RemoteRequestBuilder.Build(opts, out _));
        Assert.Equal(480, req.ZoomLog10Value(), 9);
        Assert.Equal(opts.CliExactCentre()!.Value.ToStrings(), req.CentreExact()!.Value.ToStrings());
        Assert.Equal("Unbounded", req.QualityName);
    }

    [Fact]
    public void The_Poster_Size_Comes_Back_To_The_Pixel()
    {
        foreach (int dpi in new[] { 1, 72, 96, 150, 300, 301, 1200, 9600 })
            foreach (int w in new[] { 16, 17, 1080, 1920, 3839, 3840, 7681, 32767 })
            {
                var req = Wire(RemoteRequestBuilder.Build(Parse(Remote.Concat(View).Concat(new[]
                    { "--width", $"{w}", "--height", "1000", "--dpi", $"{dpi}" }).ToArray()), out _));
                Assert.Equal((w, 1000), ((int)Math.Ceiling(req.PosterInchesW!.Value * dpi), (int)Math.Ceiling(req.PosterInchesH!.Value * dpi)));
            }
    }

    // ── The command line ─────────────────────────────────────────────────────

    [Fact]
    public void What_A_Server_Cannot_Do_Stops_The_Command()
    {
        string[] R(params string[] more) => Remote.Concat(View).Concat(more).ToArray();
        Assert.Contains("--brightness, --qr-payload", Error(R("--brightness", "10", "--qr-payload", "x")));
        Assert.Contains("--stereo (in a video)", Error(R("--mode", "video", "--stereo", "true")));
        Assert.Null(Error(R("--stereo", "true")));
        Assert.Contains("slideshow", Error("--remote", "--connection", "box", "--mode", "slideshow", "--out", "o.mp4"));
        Assert.Contains("UserBulb", Error(R("--fractal", "UserBulb")));
        Assert.Contains("--connection", Error(View.Prepend("--remote").ToArray()));
        Assert.Contains("--max-minutes", Error(R("--max-minutes", "0")));
        Assert.Contains("--x --y --zoom", Error("--remote", "--connection", "box", "--out", "o.png"));   // checked as a local render
        Assert.Equal(45, RemoteRequestBuilder.Build(Parse(R("--max-minutes", "45")), out _).RequestedMaxMinutes);
    }

    [Fact]
    public void A_Render_Preset_Is_Still_The_Whole_Request()
    {
        var o = Parse("--remote", "--connection", "box", "--render", "old", "--mode", "video", "--brightness", "10", "--out", "o.png", "-v");
        Assert.Equal("old", o.RemotePreset);
        Assert.Equal(new[] { "--mode", "--brightness" }, o.RemoteUnread);
        Assert.Contains("--render", Error("--remote", "--connection", "box", "--render", " ", "--out", "o.png"));
    }

    [Fact]
    public void Out_Gets_The_File_The_Server_Sends()
    {
        string Out(string path, params string[] more)
        {
            var o = Parse(Remote.Concat(View.Take(6)).Concat(new[] { "--out", path }).Concat(more).ToArray());
            return RemoteRequestBuilder.OutputPath(o, RemoteRequestBuilder.Build(o, out _));
        }
        Assert.Equal("a.PNG", Out("a.PNG"));
        Assert.Equal(Path.Combine("pictures", "one.png"), Out("pictures", "--name", "one"));
        Assert.StartsWith(Path.Combine("films", "FF_Mandelbrot_manual_"), Out("films", "--mode", "video"));
        Assert.EndsWith(".mkv", Out("films", "--mode", "video", "--lossless", "ffv1"));
        Assert.Contains(".png", Assert.Throws<InvalidOperationException>(() => Out("a.jpg")).Message);
        Assert.Contains(".mkv", Assert.Throws<InvalidOperationException>(() => Out("a.mp4", "--mode", "video", "--lossless", "ffv1")).Message);
    }

    [Fact]
    public void The_Password_Is_The_First_Line_Of_Standard_Input()
    {
        static string Read(params byte[] b) => RemoteBatchRunner.ReadPasswordLine(new MemoryStream(b), Encoding.Latin1);
        Assert.Equal("h\u00e9 llo", Read(Encoding.UTF8.GetBytes("h\u00e9 llo\r\nrest\n")));
        Assert.Equal("pw", Read(Encoding.UTF8.GetPreamble().Concat("pw\n"u8.ToArray()).ToArray()));
        Assert.Equal("h\u00e9", Read((byte)'h', 0xE9));   // not UTF-8: the console's own encoding
        Assert.Equal("", Read());
    }

    // The whole way: mutual TLS, the server's checks, the file on disk. The connection is this test's own
    // and is never saved.
    [Fact]
    public async Task A_Command_Renders_On_A_Real_Server()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = TempDir();
        using var stop = new CancellationTokenSource();
        Task? run = null;
        try
        {
            var certs = CertSelfSignedHelper.EnsureBundle(Path.Combine(dir, "certs"));
            var free = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            free.Start(); int port = ((System.Net.IPEndPoint)free.LocalEndpoint).Port; free.Stop();
            var server = new FFServer(new ServerConfig { Port = port, WorkDir = Path.Combine(dir, "work"), LogDir = Path.Combine(dir, "log") },
                new HostFractalRenderEngine(), ServerCertLoader.Load(certs.ServerPath, certs.CaPath));
            run = Task.Run(() => server.RunAsync(stop.Token), ct);
            var mine = new ClientConnectionStore();
            mine.Entries.Add(new ClientConnectionEntry { Name = "box-2506", Host = "127.0.0.1", Port = port, ClientCertPath = certs.ClientPath, ServerCaCertPath = certs.CaPath });

            string[] look = "--x -0.7 --y 0.2 --zoom 3 --iter 300 --relief --width 160 --height 100".Split(' ');
            string here = Path.Combine(dir, "here.png"), there = Path.Combine(dir, "out", "there.png");
            Assert.Equal(0, BatchRenderer.RenderImage(Parse(look.Concat(new[] { "--no-taa", "--out", here }).ToArray())));
            var sent = Parse(new[] { "--remote", "--connection", "BOX-2506" }.Concat(look).Concat(new[] { "--out", there }).ToArray());
            int exit = 1;
            for (int i = 0; i < 20 && exit != 0; i++)   // the server needs a moment to listen
            {
                exit = await Task.Run(() => RemoteBatchRunner.Run(sent, mine), ct);
                if (exit != 0) await Task.Delay(200, ct);
            }
            Assert.Equal(0, exit);
            Assert.Equal(Pixels(here).Px, Pixels(there).Px);
        }
        finally
        {
            stop.Cancel();
            if (run != null) await Task.WhenAny(run, Task.Delay(5000, CancellationToken.None));
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
