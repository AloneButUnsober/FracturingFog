// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #773 — live audio (system loopback, microphone, synth) recorded to a WAV file,
// which then serves as the File source: the writer, the pause handling, the capture
// driver's recording life cycle and the Fractured Waves form's controls.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FracturingFog.Audio;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S773AudioRecordingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ff773-" + Guid.NewGuid().ToString("N"));

    public S773AudioRecordingTests()
    {
        Directory.CreateDirectory(_dir);
        try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
        catch (InvalidOperationException) { /* already initialised elsewhere */ }
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string At(string name) => Path.Combine(_dir, name);

    private static readonly AudioFormat Stereo48 = new(48000, 2, 32);

    private static float[] Tone(int frames, int channels, double hz, int rate, double amp = 0.5, int from = 0)
    {
        var s = new float[frames * channels];
        for (int i = 0; i < frames; i++)
            for (int c = 0; c < channels; c++)
                s[i * channels + c] = (float)(amp * Math.Sin(2 * Math.PI * hz * (i + from) / rate) * (c == 0 ? 1 : -0.5));
        return s;
    }

    private static float[] Read(string path, out int rate, out int channels)
    {
        Assert.True(WavPcm.TryRead(path, out var s, out rate, out channels, out var err), err);
        return s;
    }

    // ── The writer ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(44100, 1)]
    [InlineData(48000, 2)]
    [InlineData(96000, 6)]
    public void Writer_Round_Trips_Within_Half_A_Step(int rate, int channels)
    {
        var src = Tone(rate / 3, channels, 440, rate, amp: 0.9);
        using (var w = new WavWriter(At("a.wav"), rate, channels))
        {
            Assert.True(w.Write(src.AsSpan(0, 777 * channels)));
            Assert.True(w.Write(src.AsSpan(777 * channels)));
            Assert.Equal(rate / 3, w.Frames);
        }
        var back = Read(At("a.wav"), out int r, out int c);
        Assert.Equal((rate, channels, src.Length), (r, c, back.Length));
        for (int i = 0; i < src.Length; i++) Assert.True(Math.Abs(src[i] - back[i]) <= 0.5f / 32768 + 1e-7f);
    }

    [Fact]
    public void Writer_Header_Is_The_Documented_44_Bytes()
    {
        using (var w = new WavWriter(At("h.wav"), 48000, 2)) w.Write(new float[200]);
        byte[] b = File.ReadAllBytes(At("h.wav"));
        Assert.Equal(44 + 400, b.Length);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(b, 0, 4));
        Assert.Equal(b.Length - 8, BitConverter.ToInt32(b, 4));
        Assert.Equal("WAVEfmt ", Encoding.ASCII.GetString(b, 8, 8));
        Assert.Equal(16, BitConverter.ToInt32(b, 16));
        Assert.Equal(1, BitConverter.ToInt16(b, 20));          // PCM
        Assert.Equal(2, BitConverter.ToInt16(b, 22));
        Assert.Equal(48000, BitConverter.ToInt32(b, 24));
        Assert.Equal(192000, BitConverter.ToInt32(b, 28));     // bytes a second
        Assert.Equal(4, BitConverter.ToInt16(b, 32));
        Assert.Equal(16, BitConverter.ToInt16(b, 34));
        Assert.Equal("data", Encoding.ASCII.GetString(b, 36, 4));
        Assert.Equal(400, BitConverter.ToInt32(b, 40));
    }

    [Fact]
    public void Writer_Clips_And_Silences_Bad_Samples()
    {
        using (var w = new WavWriter(At("c.wav"), 8000, 1))
            w.Write(new[] { 2f, -3f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0.25f });
        Assert.Equal(new[] { 32767 / 32768f, -1f, 0f, 32767 / 32768f, -1f, 0.25f }, Read(At("c.wav"), out _, out _));
    }

    [Fact]
    public void Writer_Never_Replaces_A_File()
    {
        File.WriteAllText(At("keep.wav"), "mine");
        Assert.ThrowsAny<IOException>(() => new WavWriter(At("keep.wav"), 48000, 2));
        Assert.Equal("mine", File.ReadAllText(At("keep.wav")));
    }

    [Fact]
    public void Writer_Stops_At_The_Size_Limit_With_A_Whole_Readable_File()
    {
        using (var w = new WavWriter(At("full.wav"), 8000, 2, maxDataBytes: 1002))   // 250 whole frames
        {
            Assert.True(w.Write(new float[400]));
            Assert.False(w.Write(Enumerable.Repeat(0.5f, 400).ToArray()));
            Assert.False(w.WriteSilence(1));
            Assert.Equal(250, w.Frames);
        }
        var s = Read(At("full.wav"), out _, out _);
        Assert.Equal(500, s.Length);
        Assert.Equal(0.5f, s[^1]);
    }

    [Fact]
    public void A_File_Cut_Short_By_A_Crash_Still_Opens()
    {
        using var w = new WavWriter(At("live.wav"), 8000, 1);
        w.Write(Tone(8000 * 12, 1, 100, 8000));                // past the five-second refresh
        // Copied while the writer still has it open: what a crash would leave.
        using var src = new FileStream(At("live.wav"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var copy = new MemoryStream();
        src.CopyTo(copy);
        Assert.True(WavPcm.TryDecode(copy.ToArray(), out var s, out _, out _, out var err), err);
        Assert.True(s.Length >= 8000 * 5, $"{s.Length} samples");
    }

    // ── Pauses ─────────────────────────────────────────────────────────────────

    /// <summary>Loopback hands over nothing while nothing plays: the pause must be in the file.</summary>
    [Theory]
    [InlineData(true, 3.0)]
    [InlineData(false, 1.0)]     // microphone: a late block is only late
    public void A_Pause_In_Loopback_Becomes_Silence(bool fill, double seconds)
    {
        var now = TimeSpan.FromSeconds(10);
        var rec = new AudioRecorder(At("gap.wav"), fill, clock: () => now);
        void Block() { now += TimeSpan.FromSeconds(0.1); rec.Write(Tone(4800, 2, 440, 48000), Stereo48); }
        for (int i = 0; i < 5; i++) Block();
        now += TimeSpan.FromSeconds(2);
        for (int i = 0; i < 5; i++) Block();
        rec.Finish(AudioRecordingEnd.Stopped);

        var s = Read(At("gap.wav"), out _, out _);
        Assert.Equal(seconds, s.Length / 2 / 48000.0, 3);
        if (!fill) return;
        Assert.All(s.Skip(24000 * 2).Take(96000 * 2), v => Assert.Equal(0f, v));   // 0.5 s in, 2 s long
        Assert.Contains(s.Skip((24000 + 96000) * 2).Take(200), v => v != 0f);
    }

    /// <summary>Windows' loopback is polled: 10 ms packets come in bunches, up to 50 ms
    /// after they were heard. The error that makes at a pause must not add up.</summary>
    [Fact]
    public void Many_Pauses_Do_Not_Add_Up_To_A_Shift()
    {
        var now = TimeSpan.Zero;
        var fmt = new AudioFormat(8000, 1, 32);
        var rec = new AudioRecorder(At("many.wav"), fillGaps: true, clock: () => now);
        const int cycle = 87;                                  // packets: 0.40 s of tone, 0.47 s of nothing
        int waiting = 0;
        for (int packet = 0; packet < cycle * 60; packet++)
        {
            if (packet % cycle < 40) waiting++;
            if (packet % 5 != 4) continue;                     // the poll, every 50 ms
            now = TimeSpan.FromSeconds((packet + 1) * 0.01);
            for (; waiting > 0; waiting--) rec.Write(Enumerable.Repeat(0.5f, 80).ToArray(), fmt);
        }
        rec.Finish(AudioRecordingEnd.Stopped);
        var s = Read(At("many.wav"), out _, out _);
        int n = 0;
        for (int i = 0; i < s.Length; i++)
            if (s[i] > 0 && (i == 0 || s[i - 1] == 0))
                Assert.True(Math.Abs(i / 8000.0 - n++ * cycle * 0.01) <= 0.051, $"tone {n} at {i / 8000.0:F3} s");
        Assert.Equal(60, n);
    }

    [Fact]
    public void Block_Jitter_And_A_Slow_Device_Clock_Add_Nothing()
    {
        var now = TimeSpan.Zero;
        var rec = new AudioRecorder(At("steady.wav"), fillGaps: true, clock: () => now);
        // An hour of steady blocks from a device whose clock runs 200 ppm slow: 0.72 s
        // behind the wall clock at the end, and never a pause.
        for (int i = 0; i < 36000; i++) { now += TimeSpan.FromSeconds(0.1 * 1.0002); rec.Write(new float[80], new AudioFormat(400, 2, 32)); }
        Assert.Equal(3600, rec.Elapsed.TotalSeconds, 6);

        now += TimeSpan.FromSeconds(0.24); rec.Write(new float[80], new AudioFormat(400, 2, 32));
        Assert.Equal(3600.1, rec.Elapsed.TotalSeconds, 6);
        rec.Finish(AudioRecordingEnd.Stopped);
        Assert.False(rec.IsActive);
        rec.Write(new float[80], new AudioFormat(400, 2, 32));   // after the end: ignored
        Assert.Equal(3600.1, rec.Elapsed.TotalSeconds, 6);
    }

    // ── The driver ─────────────────────────────────────────────────────────────

    private sealed class FakeBackend : IAudioCaptureBackend
    {
        public AudioBackendCapabilities Capabilities => (AudioBackendCapabilities)15;
        public bool IsRunning { get; private set; }
        public int Starts;
        public void Start(AudioSourceKind source, AudioFormat preferredFormat, string? filePath) { IsRunning = true; Starts++; }
        public void Stop() => IsRunning = false;
        public event Action<ReadOnlyMemory<float>, AudioFormat>? DataAvailable;
        public event Action<Exception>? Failed;
        public event Action? EndOfStream;
        public void Send(float[] s, AudioFormat f) => DataAvailable?.Invoke(s, f);
        public void Fail(string why) => Failed?.Invoke(new InvalidOperationException(why));
        public void End() => EndOfStream?.Invoke();
        public void Dispose() { }
    }

    private static AudioSettings From(AudioSourceKind k, float sens = 0.5f) => new() { Source = k, Sensitivity = sens };

    private (AudioCaptureDriver D, FakeBackend B, List<AudioRecordingResult> Done) Driver(AudioSourceKind k)
    {
        var b = new FakeBackend();
        var d = new AudioCaptureDriver(b, From(k));
        var done = new List<AudioRecordingResult>();
        d.RecordingFinished += (_, r) => done.Add(r);
        return (d, b, done);
    }

    [Theory]
    [InlineData(AudioSourceKind.SystemLoopback)]
    [InlineData(AudioSourceKind.Microphone)]
    [InlineData(AudioSourceKind.FractalSynth)]
    public void Driver_Records_What_The_Backend_Delivers(AudioSourceKind kind)
    {
        var (d, b, done) = Driver(kind);
        d.Start();
        b.Send(Tone(4800, 2, 300, 48000), Stereo48);           // before recording: not in the file
        d.StartRecording(At("r.wav"));
        Assert.True(d.IsRecording);
        Assert.False(File.Exists(At("r.wav")));                // made with the first sound
        var a = Tone(4800, 2, 440, 48000);
        b.Send(a, Stereo48);
        b.Send(a, Stereo48);
        Assert.Equal(0.2, d.RecordedTime.TotalSeconds, 6);
        d.StopRecording();
        b.Send(a, Stereo48);                                   // after: not in the file

        Assert.False(d.IsRecording);
        Assert.True(d.IsRunning);                              // the capture itself goes on
        var r = Assert.Single(done);
        Assert.Equal((At("r.wav"), AudioRecordingEnd.Stopped), (r.Path, r.End));
        Assert.Same(r, d.LastRecording);
        var s = Read(At("r.wav"), out int rate, out int ch);
        Assert.Equal((48000, 2, 2 * a.Length), (rate, ch, s.Length));
        Assert.True(Math.Abs(s[777] - a[777]) < 1e-4);
        d.StopRecording();                                     // nothing running: nothing happens
        Assert.Single(done);
    }

    [Fact]
    public void Driver_Refuses_When_There_Is_Nothing_Live_To_Record()
    {
        var (d, _, done) = Driver(AudioSourceKind.SystemLoopback);
        Assert.Contains("not running", Assert.Throws<InvalidOperationException>(() => d.StartRecording(At("x.wav"))).Message);
        d.Start();
        d.StartRecording(At("x.wav"));
        Assert.Contains("already running", Assert.Throws<InvalidOperationException>(() => d.StartRecording(At("y.wav"))).Message);
        d.Stop();

        var (f, _, _) = Driver(AudioSourceKind.File);
        f.Start();
        Assert.Contains("already a file", Assert.Throws<InvalidOperationException>(() => f.StartRecording(At("z.wav"))).Message);

        Assert.Null(Assert.Single(done).Path);                 // stopped with no sound: no file
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("stop", AudioRecordingEnd.Stopped)]
    [InlineData("dispose", AudioRecordingEnd.Stopped)]
    [InlineData("eos", AudioRecordingEnd.Stopped)]
    [InlineData("fail", AudioRecordingEnd.Failed)]
    [InlineData("source", AudioRecordingEnd.SourceChanged)]
    [InlineData("format", AudioRecordingEnd.SourceChanged)]
    public void Whatever_Ends_The_Capture_Leaves_A_Whole_File(string how, AudioRecordingEnd end)
    {
        var (d, b, done) = Driver(AudioSourceKind.SystemLoopback);
        d.Start();
        d.StartRecording(At("e.wav"));
        b.Send(Tone(4800, 2, 440, 48000), Stereo48);
        switch (how)
        {
            case "stop": d.Stop(); break;
            case "dispose": d.Dispose(); break;
            case "eos": b.End(); break;
            case "fail": b.Fail("unplugged"); break;
            case "source": d.Reconfigure(From(AudioSourceKind.Microphone)); break;
            case "format": b.Send(new float[441], new AudioFormat(44100, 1, 16)); break;
        }
        var r = Assert.Single(done);
        Assert.Equal(end, r.End);
        Assert.Equal(how == "fail" ? "unplugged" : null, r.Error);
        Assert.False(d.IsRecording);
        Assert.Equal(9600, Read(At("e.wav"), out _, out _).Length);
        File.Delete(At("e.wav"));                              // closed: nothing holds it
    }

    [Fact]
    public void A_Sensitivity_Change_Keeps_The_Recording()
    {
        var (d, b, done) = Driver(AudioSourceKind.Microphone);
        d.Start();
        d.StartRecording(At("k.wav"));
        b.Send(Tone(4800, 2, 440, 48000), Stereo48);
        d.Reconfigure(From(AudioSourceKind.Microphone, 0.9f));
        Assert.Equal(2, b.Starts);
        Assert.True(d.IsRecording);
        b.Send(Tone(4800, 2, 440, 48000), Stereo48);
        d.StopRecording();
        Assert.Equal(0.2, Assert.Single(done).Duration.TotalSeconds, 6);
    }

    [Fact]
    public void A_Disk_Error_Ends_The_Recording_Not_The_Capture()
    {
        var (d, b, done) = Driver(AudioSourceKind.SystemLoopback);
        d.Start();
        File.WriteAllText(At("notafolder"), "");
        d.StartRecording(Path.Combine(At("notafolder"), "a.wav"));
        b.Send(Tone(480, 2, 440, 48000), Stereo48);            // must not throw into the capture thread
        var r = Assert.Single(done);
        Assert.Equal(AudioRecordingEnd.Failed, r.End);
        Assert.False(string.IsNullOrEmpty(r.Error));
        Assert.True(d.IsRunning);
    }

    /// <summary>Stop holds the driver's lock while a backend waits for its capture
    /// thread; a recorder that took that lock would hang both.</summary>
    [Fact]
    public async Task Stopping_While_Blocks_Arrive_Does_Not_Hang_Or_Lose_The_File()
    {
        for (int round = 0; round < 20; round++)
        {
            var (d, b, done) = Driver(AudioSourceKind.SystemLoopback);
            d.Start();
            string path = At($"t{round}.wav");
            d.StartRecording(path);
            var block = Tone(480, 2, 440, 48000);
            b.Send(block, Stereo48);
            using var cts = new CancellationTokenSource();
            var pump = Task.Run(() => { while (!cts.IsCancellationRequested) b.Send(block, Stereo48); });
            await Task.Delay(2);
            await Task.Run(d.Stop).WaitAsync(TimeSpan.FromSeconds(20));
            cts.Cancel();
            await pump.WaitAsync(TimeSpan.FromSeconds(20));
            var r = Assert.Single(done);
            Assert.Equal((long)Math.Round(r.Duration.TotalSeconds * 48000) * 2, Read(path, out _, out _).Length);
        }
    }

    // ── The round trip: a recording drives an offline render like the original ──

    [Fact]
    public void A_Recording_Analyses_Like_The_Live_Samples()
    {
        // Two seconds a beat apart: short bursts, in 10 ms blocks as a device sends them.
        const int rate = 48000;
        var live = new float[rate * 8 * 2];
        for (int beat = 0; beat < 16; beat++)
            Tone(2400, 2, 90, rate, 0.8).CopyTo(live, beat * rate / 2 * 2);
        var now = TimeSpan.Zero;
        var rec = new AudioRecorder(At("beats.wav"), fillGaps: true, clock: () => now);
        for (int at = 0; at < live.Length; at += 960)
        {
            now += TimeSpan.FromSeconds(0.01);
            rec.Write(live.AsSpan(at, 960), Stereo48);
        }
        rec.Finish(AudioRecordingEnd.Stopped);

        var a = OfflineAudioAnalysis.AnalyzePcm(live, rate, 2);
        var b = OfflineAudioAnalysis.AnalyzeWav(At("beats.wav"), out var err);
        Assert.True(b != null, err);
        int beats = 0;
        for (double t = 0; t < 8; t += 1 / 60.0)
        {
            var (fa, fb) = (a.SampleAt(t), b!.SampleAt(t));
            Assert.Equal(fa.Bass, fb.Bass, 2);
            Assert.Equal(fa.BeatPulse, fb.BeatPulse, 2);
            if (fa.BeatPulse > 0.5) beats++;
        }
        Assert.True(beats > 10, $"{beats} beat frames");       // the comparison saw beats at all
    }

    // ── The form ───────────────────────────────────────────────────────────────

    private (AudioSettingsViewModel Vm, AudioCaptureDriver D, FakeBackend B) Form(AudioSourceKind kind = AudioSourceKind.SystemLoopback)
    {
        var (d, b, _) = Driver(kind);
        var control = new AudioRecordingControl(() => d, () => At("music"), () => new DateTime(2026, 12, 26, 15, 30, 12));
        var vm = new AudioSettingsViewModel(From(kind), null, isCapturing: () => d.IsRunning, recording: control);
        return (vm, d, b);
    }

    [Fact]
    public void Form_Records_And_Hands_The_File_Back_As_The_Source()
    {
        var (vm, d, b) = Form();
        var asked = new List<AudioSettings>();
        vm.CapturePreviewRequested += (_, s) => asked.Add(s);
        Assert.True(vm.ShowRecorder);
        Assert.False(vm.CanRecord);                            // capture not running yet
        d.Start();
        vm.Tick();
        Assert.True(vm.CanRecord);
        Assert.Equal("● Record", vm.RecordButtonText);
        Assert.False(vm.HasRecording);

        vm.RecordCommand.Execute().Subscribe();
        Assert.True(vm.IsRecording);
        Assert.Equal("■ Stop recording", vm.RecordButtonText);
        Assert.StartsWith("Waiting for the first sound", vm.RecordText);
        for (int i = 0; i < 15; i++) b.Send(Tone(4800, 2, 440, 48000), Stereo48);
        vm.Tick();
        Assert.StartsWith("Recording, 0:01", vm.RecordText);

        vm.RecordCommand.Execute().Subscribe();
        string path = Path.Combine(At("music"), "Audio-20261226-153012.wav");
        Assert.True(File.Exists(path));
        Assert.Equal($"Saved 0:01 to {path}", vm.RecordText);
        Assert.True(vm.HasRecording);
        Assert.False(vm.AddToExports);
        Assert.Empty(asked);

        vm.UseRecordingCommand.Execute().Subscribe();
        Assert.Equal((AudioSourceKind.File, path), (vm.Source, vm.FilePath));
        Assert.True(vm.AddToExports);
        Assert.False(vm.ShowRecorder);
        var p = Assert.Single(asked);                          // opened once, with the file
        Assert.Equal((AudioSourceKind.File, path), (p.Source, p.FilePath));

        vm.OkCommand.Execute().Subscribe();
        Assert.Equal((true, AudioSourceKind.File, path), (vm.Result.Enabled, vm.Result.Source, vm.Result.FilePath));
    }

    [Fact]
    public void Form_Says_Why_A_Recording_Could_Not_Start_Or_Ended()
    {
        var (vm, d, b) = Form();
        vm.RecordCommand.Execute().Subscribe();
        Assert.Contains("not running", vm.RecordText);
        d.Start();
        vm.RecordCommand.Execute().Subscribe();
        b.Send(Tone(4800, 2, 440, 48000), Stereo48);
        d.Reconfigure(From(AudioSourceKind.Microphone));
        vm.Tick();
        Assert.False(vm.IsRecording);
        Assert.StartsWith("The audio source changed", vm.RecordText);

        Assert.Equal("Nothing was heard, so no file was made.",
            AudioSettingsViewModel.DescribeRecording(new(null, TimeSpan.Zero, AudioRecordingEnd.Stopped)));
        Assert.Equal("The recording failed (disk full). Saved 1:02:03 to a.wav",
            AudioSettingsViewModel.DescribeRecording(new("a.wav", new TimeSpan(1, 2, 3), AudioRecordingEnd.Failed, "disk full")));
    }

    [Fact]
    public void Form_Without_A_Recorder_Or_On_A_File_Shows_No_Record_Button()
    {
        Assert.False(new AudioSettingsViewModel(From(AudioSourceKind.SystemLoopback), null).ShowRecorder);
        var (vm, _, _) = Form(AudioSourceKind.File);
        Assert.False(vm.ShowRecorder);
        vm.Source = AudioSourceKind.Microphone;
        Assert.True(vm.ShowRecorder);
    }

    /// <summary>The file's sound went into exports only when a setting was on that no
    /// control could turn on.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Form_Edits_Whether_Exports_Carry_The_File(bool on)
    {
        var vm = new AudioSettingsViewModel(new AudioSettings { Enabled = !on }, null);
        Assert.Equal(!on, vm.AddToExports);
        vm.AddToExports = on;
        vm.OkCommand.Execute().Subscribe();
        Assert.Equal(on, vm.Result.Enabled);
    }

    [Fact]
    public void Two_Recordings_In_One_Second_Get_Two_Files()
    {
        var t = new DateTime(2026, 1, 2, 3, 4, 5);
        string a = AudioRecordingControl.NewPath(_dir, t);
        File.WriteAllText(a, "");
        string b = AudioRecordingControl.NewPath(_dir, t);
        Assert.Equal("Audio-20260102-030405.wav", Path.GetFileName(a));
        Assert.Equal("Audio-20260102-030405-2.wav", Path.GetFileName(b));
    }

    [Fact]
    public void The_Host_Keeps_Listening_While_It_Records()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "FracturingFogCLD.sln"))) dir = Path.GetDirectoryName(dir);
        string boot = File.ReadAllText(Path.Combine(dir!, "Hosting", "AvaloniaShellBootstrap.cs"));
        Assert.Contains("|| s_audioDriver is { IsRecording: true }", boot);
        Assert.Contains("recording: s_audioRecording", boot);
        Assert.Contains("s_audioDriver.RecordingFinished +=", boot);
    }
}
