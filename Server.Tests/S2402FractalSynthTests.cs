// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2402 — the Fractal synth source was silent: nothing had attached the synth since the
// WinForms shell went (#116). These check the whole chain without a sound card: the synth's
// beats are the beats the analyzer reports, the driver attaches it, the muted synth runs at
// real speed, and the form says so when its boxes leave the slideshow without beats.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using FracturingFog.Audio;
using FracturingFog.UI.Avalonia.ViewModels;
using NAudio.Wave;
using Xunit;

namespace FracturingFog.Server.Tests;

public class S2402FractalSynthTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ff-synth-" + Guid.NewGuid().ToString("N"));
    public S2402FractalSynthTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static (int Beats, double Bpm) Listen(FractalSynth s, int seconds)
    {
        var an = new BeatAnalyzer(44100, 2);
        int beats = 0;
        an.Beat += (_, _) => beats++;
        var buf = new float[2048];
        for (int i = 0; i < 44100 * seconds / 1024; i++) { s.Read(buf, 0, buf.Length); an.ProcessSamples(buf); }
        return (beats, an.EstimatedBpm);
    }

    // Four notes a beat: without the drum the detector counted most of them (230 to 300 a
    // minute at 120 BPM). Views: the whole set, a busy edge, the needle, past double, all outside.
    [Theory]
    [InlineData(-0.5, 0.0, 1.0)]
    [InlineData(-0.745, 0.11, 60.0)]
    [InlineData(-1.75, 0.0, 400.0)]
    [InlineData(0.3, 0.0, 1e14)]
    [InlineData(3.0, 3.0, 5.0)]
    public void Detected_beats_are_the_synth_bpm(double x, double y, double zoom)
    {
        foreach (double bpm in new[] { 60.0, 90.0, 120.0, 150.0 })
        {
            var s = FractalSynth.ForMandelbrot();
            s.ViewSource = () => (x, y, zoom);
            s.SetBpm(bpm);
            var (beats, est) = Listen(s, 30);
            Assert.InRange(beats * 2, bpm * 0.92, bpm * 1.02);
            Assert.InRange(est, bpm * 0.96, bpm * 1.04);
        }
    }

    [Fact]
    public void Notes_follow_the_view()
    {
        static float[] Play(double x, double zoom)
        {
            var s = FractalSynth.ForMandelbrot();
            s.ViewSource = () => (x, 0.1, zoom);
            var b = new float[44100 * 2];
            s.Read(b, 0, b.Length);
            return b;
        }
        Assert.Equal(Play(-0.74, 50), Play(-0.74, 50));
        Assert.NotEqual(Play(-0.74, 50), Play(-1.3, 50));
        Assert.All(Play(-0.74, 50), v => Assert.InRange(v, -1f, 1f));
    }

    [Fact]
    public void A_view_that_fails_or_is_not_a_number_keeps_the_last_one()
    {
        var s = FractalSynth.ForMandelbrot();
        s.ViewSource = () => throw new InvalidOperationException();
        Assert.True(Listen(s, 10).Beats > 10);
        s.ViewSource = () => (double.NaN, 0, double.PositiveInfinity);
        Assert.True(Listen(s, 10).Beats > 10);
    }

    private sealed class FakeBackend : IAudioCaptureBackend, IFractalSynthPlayer
    {
        public ISampleProvider? Attached;
        public bool PlayOutput;
        public int AttachedBeforeStart;
        public AudioBackendCapabilities Capabilities => AudioBackendCapabilities.SynthPlayback | AudioBackendCapabilities.FilePlayback;
        public bool IsRunning { get; private set; }
        public event Action<ReadOnlyMemory<float>, AudioFormat>? DataAvailable;
#pragma warning disable CS0067
        public event Action<Exception>? Failed;
        public event Action? EndOfStream;
#pragma warning restore CS0067
        public void AttachSynthSource(ISampleProvider source, bool playOutput) { Attached = source; PlayOutput = playOutput; }
        public void Start(AudioSourceKind source, AudioFormat preferredFormat, string? filePath)
        {
            if (source == AudioSourceKind.FractalSynth && Attached != null) AttachedBeforeStart++;
            IsRunning = true;
        }
        public void Stop() => IsRunning = false;
        public void Dispose() { }
        public void Pull(int seconds)
        {
            var buf = new float[2048];
            for (int i = 0; i < 44100 * seconds / 1024; i++)
            {
                Attached!.Read(buf, 0, buf.Length);
                DataAvailable?.Invoke(buf.AsMemory(), new AudioFormat(44100, 2, 32));
            }
        }
    }

    private static AudioSettings Synth(double bpm = 120) => new() { Source = AudioSourceKind.FractalSynth, SynthBpm = bpm };

    [Fact]
    public void Driver_attaches_the_synth_and_the_default_settings_give_beats()
    {
        Assert.True(new AudioSettings().RouteSynthThroughAnalyzer);
        var b = new FakeBackend();
        using var d = new AudioCaptureDriver(b, Synth(100)) { Synth = FractalSynth.ForMandelbrot() };
        d.Start();
        Assert.Same(d.Synth, b.Attached);
        Assert.Equal(1, b.AttachedBeforeStart);
        Assert.True(b.PlayOutput);
        b.Pull(20);
        Assert.InRange(d.BeatSource.EstimatedBpm, 95, 105);

        var muted = Synth(150);
        muted.PlaySynthOutput = false;
        d.Reconfigure(muted);                                      // a new tempo, no speakers
        Assert.False(b.PlayOutput);
        Assert.Equal(2, b.AttachedBeforeStart);
        int beats = 0;
        d.BeatSource.Beat += (_, _) => beats++;
        b.Pull(20);
        Assert.InRange(beats, 44, 52);
    }

    [Fact]
    public void Switching_to_the_synth_from_another_source_attaches_it()
    {
        var b = new FakeBackend();
        using var d = new AudioCaptureDriver(b, new AudioSettings { Source = AudioSourceKind.File }) { Synth = FractalSynth.ForMandelbrot() };
        d.Start();
        Assert.Null(b.Attached);
        d.Reconfigure(Synth());
        Assert.Same(d.Synth, b.Attached);
    }

    [Fact]
    public void Unrouted_synth_gives_no_beats_but_is_still_recorded()
    {
        var b = new FakeBackend();
        var set = Synth();
        set.RouteSynthThroughAnalyzer = false;
        using var d = new AudioCaptureDriver(b, set) { Synth = FractalSynth.ForMandelbrot() };
        int beats = 0;
        d.BeatSource.Beat += (_, _) => beats++;
        d.Start();
        string wav = Path.Combine(_dir, "s.wav");
        d.StartRecording(wav);
        b.Pull(5);
        d.StopRecording();
        Assert.Equal(0, beats);
        Assert.Equal(0f, d.BeatSource.CurrentEnergy.Rms);
        Assert.True(WavPcm.TryRead(wav, out var samples, out _, out _, out string? error), error);
        Assert.True(samples.Max() > 0.2f);
    }

    // The muted synth (and a file on Linux) used to wait a fixed 23 ms a chunk, which the
    // system timer rounds up: 120 BPM came out near 90.
    [Fact]
    public void Muted_synth_runs_at_real_speed()
    {
        using var b = new NoopAudioBackend();
        b.AttachSynthSource(FractalSynth.ForMandelbrot(), playOutput: false);
        long frames = 0;
        b.DataAvailable += (m, f) => Interlocked.Add(ref frames, m.Length / f.Channels);
        var sw = Stopwatch.StartNew();
        b.Start(AudioSourceKind.FractalSynth, AudioFormat.Default, null);
        Thread.Sleep(2000);
        double heard = Interlocked.Read(ref frames) / 44100.0, real = sw.Elapsed.TotalSeconds;
        b.Stop();
        Assert.InRange(heard, real * 0.85, real * 1.1);
    }

    [Fact]
    public void Form_warns_when_the_synth_gives_no_beats_and_listens_to_its_changes()
    {
        var asked = new List<AudioSettings>();
        var vm = new AudioSettingsViewModel(Synth(), null);
        vm.CapturePreviewRequested += (_, s) => asked.Add(s);
        Assert.True(vm.CanPlaySynth);
        Assert.False(vm.HasSynthHint);

        vm.RouteSynth = false;
        Assert.Contains("no beats", vm.SynthHint);
        Assert.False(asked[^1].RouteSynthThroughAnalyzer);
        vm.RouteSynth = true;
        vm.PlaySynth = false;
        Assert.Contains("still gives beats", vm.SynthHint);
        Assert.False(asked[^1].PlaySynthOutput);
        vm.SynthBpm = 97;
        Assert.Equal(97, asked[^1].SynthBpm);
        int n = asked.Count;
        vm.Source = AudioSourceKind.Microphone;
        vm.SynthBpm = 98;                                          // not the synth: nothing to restart
        Assert.Equal(n + 1, asked.Count);

        var linux = new AudioSettingsViewModel(Synth(), null,
            capabilities: AudioBackendCapabilities.FilePlayback | AudioBackendCapabilities.SynthPlayback);
        Assert.False(linux.CanPlaySynth);
        Assert.Contains("cannot be heard", linux.SynthHint);
    }

    // The bug itself: the host has to hand the driver a synth.
    [Fact]
    public void The_host_gives_the_driver_a_synth_on_the_live_view()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "FracturingFogCLD.sln"))) dir = Path.GetDirectoryName(dir)!;
        string host = File.ReadAllText(Path.Combine(dir!, "Hosting", "AvaloniaShellBootstrap.cs"));
        Assert.Contains("s_audioDriver.Synth = synth;", host);
        Assert.Contains("synth.ViewSource = () => s_renderHost?.ViewState", host);
    }
}
