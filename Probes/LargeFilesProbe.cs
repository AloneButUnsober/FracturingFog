// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #70: --largefilesprobe [frames|video|lost|remote|limits|jpegcrash]...
// How FF writes and sends big and many files: video frames through PNG files against raw frames through a pipe,
// what a failed frame does to a video, a finished file from server to client, and the largest pictures each format takes.
// Report: Docs/Technical/Large-Files-Spike.md.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Client;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Server;
using FracturingFog.Server.Protocol;
using FracturingFog.Server.Tls;
using FracturingFog.Server.Wire;
using SkiaSharp;

namespace FracturingFog
{
    internal static class LargeFilesProbe
    {
        private static int _bad;
        private static string _dir = "";
        private static void Line(string s) => Console.WriteLine(s);
        private static string N(double v, string f = "F1") => v.ToString(f, CultureInfo.InvariantCulture);
        private static void Note(bool good, string what) { Line($"  {(good ? "ok  " : "BAD ")} {what}"); if (!good) _bad++; }

        // A zoom into Seahorse Valley, so neighbouring frames differ as in a real video.
        private static uint[][] Frames(int w, int h, int count)
        {
            var calc = new MandelbrotCalculator(w, h) { CenterX = -0.743643887037151, CenterY = 0.131825904205330, MaxIterations = 1500, ColorMap = ColorPalette.GetPaletteByName("HSV"), Quality = QualityPreset.Standard };
            var all = new uint[count][];
            for (int i = 0; i < count; i++) { calc.Zoom = 500 * Math.Pow(1.02, i); calc.Calculate(CancellationToken.None); all[i] = calc.ColorBuffer.AsSpan(0, w * h).ToArray(); }
            return all;
        }

        // ── Frames ────────────────────────────────────────────────────────────

        private static void PngCost()
        {
            Line("One 4K frame as PNG: the writer the videos use (Skia) and the one the stills use");
            const int w = 3840, h = 2160; var f = Frames(w, h, 3);
            string skia = Path.Combine(_dir, "seq");
            for (int round = 0; round < 2; round++)   // the first round warms the code
            {
                var sw = Stopwatch.StartNew();
                using (var one = new PngSequenceWriter(skia, w, h, 1)) foreach (var x in f) one.WriteFrame(x);
                double a = sw.Elapsed.TotalMilliseconds / f.Length;
                string p = Path.Combine(_dir, "p.png"); sw.Restart();
                foreach (var x in f) ParallelPngWriter.Write(p, x, w, h);
                double b = sw.Elapsed.TotalMilliseconds / f.Length;
                if (round == 1) Line($"  Skia {N(a, "F0")} ms on one core, {N(new FileInfo(Path.Combine(skia, "frame_000003.png")).Length / 1e6)} MB; ParallelPngWriter {N(b, "F0")} ms on all cores, {N(new FileInfo(p).Length / 1e6)} MB; raw {N(w * h * 4 / 1e6)} MB");
            }
        }

        private static string Codec(FfmpegEncoder.Preset p) => p switch   // the same as FfmpegEncoder.BuildArgs
        {
            FfmpegEncoder.Preset.LosslessH264Mp4 => "-c:v libx264 -preset veryslow -qp 0 -pix_fmt yuv444p -movflags +faststart",
            FfmpegEncoder.Preset.Ffv1Mkv => "-c:v ffv1 -level 3 -coder 1 -context 1 -g 1 -slices 24 -slicecrc 1",
            _ => "-c:v libx264 -preset slow -crf 18 -pix_fmt yuv420p -movflags +faststart",
        };

        // Raw frames straight into ffmpeg, no files between.
        private static void Pipe(uint[][] frames, int w, int h, int fps, FfmpegEncoder.Preset preset, string outPath)
        {
            using var p = Process.Start(new ProcessStartInfo(FfmpegEncoder.FindFfmpeg()!, $"-y -loglevel error -f rawvideo -pix_fmt bgra -video_size {w}x{h} -framerate {fps} -i - {Codec(preset)} \"{outPath}\"")
            { RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
            var err = p.StandardError.ReadToEndAsync();
            using (var pipe = p.StandardInput.BaseStream) foreach (var f in frames) pipe.Write(MemoryMarshal.AsBytes(f.AsSpan(0, w * h)));
            p.WaitForExit();
            if (p.ExitCode != 0) throw new InvalidOperationException(err.Result);
        }

        private static string Ffmpeg(string args)
        {
            using var p = Process.Start(new ProcessStartInfo(FfmpegEncoder.FindFfmpeg()!, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
            var err = p.StandardError.ReadToEndAsync(); string s = p.StandardOutput.ReadToEnd(); p.WaitForExit(); _ = err.Result; return s;
        }

        // One checksum per decoded frame.
        private static string[] Decoded(string file) => [.. Ffmpeg($"-loglevel error -i \"{file}\" -pix_fmt rgb24 -f framemd5 -").Split('\n').Where(l => l.Length > 0 && l[0] != '#').Select(l => l[(l.LastIndexOf(',') + 1)..].Trim())];

        private static void Video()
        {
            if (!FfmpegEncoder.IsAvailable()) { Line("ffmpeg not found, video skipped"); return; }
            Line("A video from finished frames: PNG files, then ffmpeg (today) against raw frames piped into ffmpeg");
            foreach (var (w, h, n) in new[] { (1920, 1080, 60), (3840, 2160, 16) })
            {
                var frames = Frames(w, h, n);
                foreach (var preset in new[] { FfmpegEncoder.Preset.HighQualityH264Mp4, FfmpegEncoder.Preset.Ffv1Mkv, FfmpegEncoder.Preset.LosslessH264Mp4 })
                {
                    string ext = FfmpegEncoder.DefaultExtensionFor(preset), a = Path.Combine(_dir, "a." + ext), b = Path.Combine(_dir, "b." + ext), seq = Path.Combine(_dir, "v");
                    var sw = Stopwatch.StartNew();
                    using (var png = new PngSequenceWriter(seq, w, h)) foreach (var f in frames) png.WriteFrame(f);
                    double write = sw.Elapsed.TotalSeconds; long temp = new DirectoryInfo(seq).GetFiles().Sum(x => x.Length);
                    var (ok, log) = FfmpegEncoder.EncodeAsync(seq, a, preset, 30).GetAwaiter().GetResult();
                    double today = sw.Elapsed.TotalSeconds; if (!ok) throw new InvalidOperationException(log);
                    Directory.Delete(seq, true);
                    sw.Restart(); Pipe(frames, w, h, 30, preset, b); double pipe = sw.Elapsed.TotalSeconds;
                    long size = new FileInfo(a).Length; bool same = Decoded(a).SequenceEqual(Decoded(b));
                    Line($"  {w}x{h} {n} frames {preset,-18} today {N(today)} s (PNG files {N(write)} s, {N(temp / 1e6, "F0")} MB), pipe {N(pipe)} s = {N(today / pipe, "F2")}x; video {N(size / 1e6)} MB, {N(size / 1e6 / n, "F2")} MB a frame");
                    Note(same, "every decoded frame is the same");
                }
            }
        }

        // ── A frame that cannot be written ────────────────────────────────────

        private static void Lost()
        {
            Line("Frame 10 of 30 cannot be written (its name is taken by a folder, as a full disk or a virus scanner would fail it)");
            string seq = Path.Combine(_dir, "lost"), outp = Path.Combine(_dir, "lost.mp4"); Directory.CreateDirectory(Path.Combine(seq, "frame_000010.png"));
            var frames = Frames(320, 180, 30); string said = "no error";
            try { using var png = new PngSequenceWriter(seq, 320, 180); foreach (var f in frames) png.WriteFrame(f); }
            catch (Exception ex) { said = ex.GetType().Name; }
            if (!FfmpegEncoder.IsAvailable()) { Note(said != "no error", $"writer reports: {said}"); return; }
            var (ok, _) = FfmpegEncoder.EncodeAsync(seq, outp, FfmpegEncoder.Preset.HighQualityH264Mp4, 30).GetAwaiter().GetResult();
            int got = ok ? Decoded(outp).Length : 0;
            Note(said != "no error" || !ok, $"writer reports: {said}; ffmpeg reports: {(ok ? "success" : "failure")}; the video has {got} of 30 frames");
        }

        // ── From server to client ─────────────────────────────────────────────

        private sealed class FileEngine(string file) : IFractalRenderEngine
        {
            public Task<RenderArtifact> RenderAsync(RenderRequestDto request, string workDir, ISessionLog log, CancellationToken ct)
            {
                string p = Path.Combine(workDir, "v.mkv"); File.Copy(file, p);
                return Task.FromResult(new RenderArtifact { FilePath = p, Width = 16, Height = 16, FramesWritten = 1 });
            }
        }

        private static long PeakDuring(Func<Task> work, out string? error)
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            using var me = Process.GetCurrentProcess(); long start = me.PrivateMemorySize64, peak = start; bool stop = false; error = null;
            var watch = new Thread(() => { while (!Volatile.Read(ref stop)) { me.Refresh(); peak = Math.Max(peak, me.PrivateMemorySize64); Thread.Sleep(10); } }); watch.Start();
            try { work().GetAwaiter().GetResult(); } catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message.Split('\n')[0]; }
            Volatile.Write(ref stop, true); watch.Join(); return peak - start;
        }

        private static string RandomFile(int megabytes)
        {
            string p = Path.Combine(_dir, "big.bin"); var rng = new Random(70); var b = new byte[1 << 20];
            using var fs = File.Create(p); for (int i = 0; i < megabytes; i++) { rng.NextBytes(b); fs.Write(b); }
            return p;
        }

        private static void Remote()
        {
            Line("A finished video from server to client on this machine (mutual TLS, as shipped), server and client in one process");
            var bundle = CertSelfSignedHelper.EnsureBundle(Path.Combine(_dir, "certs"));
            foreach (int mb in new[] { 100, 400, 820 })
            {
                string file = RandomFile(mb); int port = FreePort();
                var cfg = new ServerConfig { Port = port, WorkDir = Path.Combine(_dir, "work"), LogDir = Path.Combine(_dir, "log") };
                var server = new FFServer(cfg, new FileEngine(file), ServerCertLoader.Load(bundle.ServerPath, bundle.CaPath));
                using var stop = new CancellationTokenSource(); var run = Task.Run(() => server.RunAsync(stop.Token)); Thread.Sleep(500);
                var sw = Stopwatch.StartNew(); long got = 0;
                long peak = PeakDuring(async () =>
                {
                    await using var c = await FFClientConnection.ConnectAsync(new() { Host = "127.0.0.1", Port = port, ClientCertPath = bundle.ClientPath, ServerCaCertPath = bundle.CaPath, ExpectedServerHostName = "localhost" }, default);
                    var resp = await c.RenderVideoAsync(new RenderRequestDto { ReturnMode = "inline", Width = 64, Height = 64, VideoSeconds = 1, VideoFps = 1, Lossless = "ffv1" }, default);
                    byte[] bytes = Convert.FromBase64String(resp.Mp4BytesBase64!); got = bytes.Length;   // as FFClientViewModel and RemoteBatchRunner do
                    await File.WriteAllBytesAsync(Path.Combine(_dir, "got.bin"), bytes);
                }, out var error);
                double s = sw.Elapsed.TotalSeconds; stop.Cancel(); try { run.Wait(3000); } catch { }
                string result = error ?? (got == (long)mb << 20 ? "arrived" : "wrong size");
                Line($"  today   {mb,4} MB: {N(s)} s, memory up by {N(peak / 1048576.0 / mb, "F1")} times the file; {result}");
                if (error != null) _bad++;
                GC.Collect();
                Direct(bundle, file, mb);
            }
        }

        private static int FreePort() { using var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return ((IPEndPoint)l.LocalEndpoint).Port; }

        // The same chunks and checks, with the bytes in the envelope's binary trailer (it exists for tiles, D-3) and written to disk as they come.
        private static void Direct(CertSelfSignedHelper.GeneratedBundle bundle, string file, int mb)
        {
            string into = Path.Combine(_dir, "direct.bin"); using var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); bool same = false;
            var trust = ServerCertLoader.Load(bundle.ServerPath, bundle.CaPath); var sw = Stopwatch.StartNew();
            long peak = PeakDuring(async () =>
            {
                var send = Task.Run(async () =>
                {
                    using var tcp = await l.AcceptTcpClientAsync(); using var ssl = new SslStream(tcp.GetStream());
                    await ssl.AuthenticateAsServerAsync(X509CertificateLoader.LoadPkcs12FromFile(bundle.ServerPath, null, X509KeyStorageFlags.Exportable));
                    using var fs = File.OpenRead(file); int seq = 0;
                    for (; ; )
                    {
                        var buf = new byte[FFServer.ChunkBytes]; int n = await fs.ReadAsync(buf); if (n == 0) break; if (n < buf.Length) Array.Resize(ref buf, n);
                        var dto = new ChunkDto { Seq = seq++, Sha256 = Convert.ToBase64String(SHA256.HashData(buf)) };
                        await JsonRpcFraming.WriteAsync(ssl, new MessageEnvelope { Kind = "chunk", Result = JsonSerializer.SerializeToElement(dto, JsonRpcFraming.JsonOpts), Binary = buf });
                    }
                });
                using var c = new TcpClient(); await c.ConnectAsync((IPEndPoint)l.LocalEndpoint);
                using var cs = new SslStream(c.GetStream(), false, (_, _, _, _) => true); await cs.AuthenticateAsClientAsync("localhost");
                using var whole = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); long left = new FileInfo(file).Length;
                using (var o = File.Create(into)) while (left > 0)
                {
                    var env = (await JsonRpcFraming.ReadAsync(cs))!; var dto = env.Result!.Value.Deserialize<ChunkDto>(JsonRpcFraming.JsonOpts)!;
                    if (Convert.ToBase64String(SHA256.HashData(env.Binary!)) != dto.Sha256) throw new InvalidDataException("chunk hash");
                    whole.AppendData(env.Binary!); await o.WriteAsync(env.Binary); left -= env.Binary!.Length;
                }
                await send; using var again = File.OpenRead(file); same = whole.GetHashAndReset().AsSpan().SequenceEqual(SHA256.HashData(again));
            }, out var error);
            Line($"  direct  {mb,4} MB: {N(sw.Elapsed.TotalSeconds)} s, memory up by {N(peak / 1048576.0, "F0")} MB; {error ?? (same ? "arrived" : "damaged")}");
        }

        // ── Largest pictures ──────────────────────────────────────────────────

        private static void Limits()
        {
            Line("The largest pictures");
            foreach (var (w, h) in new[] { (23000, 23000), (24000, 24000) })   // below and above 2 GiB of pixels
            {
                using var s = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
                Note(s != null, $"watermark on {w} x {h} ({N(4.0 * w * h / (1L << 30), "F2")} GiB of pixels): Skia {(s == null ? "gives no surface, the save fails" : "gives a surface")}");
            }
            foreach (var (name, w, h) in new[] { ("webp", 16383, 16), ("webp", 16384, 16), ("jpg", 65500, 16) }) Save(name, w, h);
            Line("  (a wider JPEG ends the whole process: word jpegcrash)");
        }

        private static void Save(string name, int w, int h)
        {
            {
                string p = Path.Combine(_dir, $"{w}.{name}"), said = "saved";
                try { ImageExport.SavePixelsToFile(Enumerable.Repeat(0xFF203040u, w * h).ToArray(), w, h, p, ImageFileFormat.Auto, null); } catch (Exception ex) { said = ex.GetType().Name; }
                var head = File.Exists(p) ? File.ReadAllBytes(p) : []; string kind = head.Length < 12 ? "nothing" : head[0] == 0x89 ? "PNG" : head[0] == 0xFF ? "JPEG" : head[0] == (byte)'R' ? "WebP" : "?";
                Note(kind.StartsWith(name[..1], StringComparison.OrdinalIgnoreCase) || kind == "WebP", $"{w} pixels wide as .{name}: {said}, the file holds {kind}");
            }
        }

        public static int Run(string[] args)
        {
            var parts = new (string Name, Action Go)[] { ("frames", PngCost), ("video", Video), ("lost", Lost), ("remote", Remote), ("limits", Limits), ("jpegcrash", () => Save("jpg", 65536, 16)) };
            var words = args.Skip(1).ToArray();
            if (words.Any(x => parts.All(p => p.Name != x))) { Line("words: " + string.Join(" ", parts.Select(p => p.Name))); return 2; }
            _dir = Directory.CreateTempSubdirectory("fflarge").FullName;
            try
            {
                foreach (var (name, go) in parts)
                {
                    if (words.Length > 0 ? !words.Contains(name) : name == "jpegcrash") continue;
                    var sw = Stopwatch.StartNew(); go(); Line($"  ({name}: {N(sw.Elapsed.TotalSeconds)} s)\n");
                }
            }
            finally { try { Directory.Delete(_dir, true); } catch { } }
            Line(_bad == 0 ? "nothing wrong found" : $"{_bad} thing(s) wrong (see BAD)");
            return 0;
        }
    }
}
