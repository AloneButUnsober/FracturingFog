// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1688 — a batch slideshow ignored --audio: the legs' region audio bindings held
// their saved values and the music was not muxed. Batch now builds one
// BatchAudioDrive per leg (the region's bindings, --audio-preset and --audio-bind
// over them) and feeds it the show's frame index, so the music runs across legs
// instead of restarting at each. These tests hold the parts Server.Tests can reach
// (BatchRenderer itself is WinExe-only; the exe smoke on two presets showed the
// bound setting moving every frame and an AAC stream in the output):
//   • the audio flags parse in slideshow mode and the catalog says so;
//   • a leg's drive, created when the leg starts and fed the show's frame, reads the
//     music at the show's time (f / fps), not at the leg's — checked against the
//     closed form min + (max − min)·signal(t) of a linear Position binding.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Audio;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1688SlideshowAudioTests
{
    private sealed class TimedSource : IAudioModulationSource
    {
        private readonly Func<double, float> _bass;
        public TimedSource(Func<double, float> bass) => _bass = bass;
        public bool IsActive => true;
        public long BeatCount => 0;
        public long DownbeatCount => 0;
        public List<double> Reads { get; } = new();
        public AudioModulationFrame Sample() => throw new InvalidOperationException("batch must seek, not read live");
        public AudioModulationFrame SampleAt(double seconds)
        {
            Reads.Add(seconds);
            return new(_bass(seconds), 0, 0, 0, 0, 0, 0, 0, 0, 0, false, 120, true);
        }
    }

    private static AudioParamBinding Bind(string spec)
    {
        Assert.True(AudioBindSpec.TryParse(spec, out var b, out var err), err);
        return b;
    }

    [Fact]
    public void Audio_Flags_Parse_In_Slideshow_Mode()
    {
        Assert.True(BatchOptions.TryParse(new[] { "--mode", "slideshow", "--slideshow", "Show", "--out", "o.mp4",
            "--audio", "m.wav", "--audio-bind", "A=Bass,max=2", "--audio-preset", "Spin with the music" }, 0, out var o, out var err), err);
        Assert.Equal("m.wav", o.AudioPath);
        Assert.Equal(new[] { "A" }, o.AudioBinds.Select(b => b.ParamName));
        foreach (var flag in new[] { BatchFlags.Audio, BatchFlags.AudioBind, BatchFlags.AudioPreset })
        {
            var spec = BatchFlagCatalog.All.Single(s => s.Name == flag);
            Assert.True(spec.Modes.HasFlag(BatchModes.Slideshow), $"{flag} should be offered in slideshow mode");
            Assert.True(spec.Modes.HasFlag(BatchModes.Video), $"{flag} should stay offered in video mode");
        }
    }

    [Fact]
    public void A_Later_Legs_Drive_Reads_The_Music_At_The_Show_Time()
    {
        const double fps = 25;
        static float Bass(double t) => (float)(0.5 + 0.5 * Math.Sin(3.0 * t));
        var src = new TimedSource(Bass);
        // Leg 1 covers frames 0..39, leg 2 starts at frame 40 with its own drive (its
        // own region and params), as BatchRenderer builds them.
        var leg1 = new FractalParameters();
        var d1 = BatchAudioDrive.Create(leg1, FractalType.SlitCascade, src, new[] { Bind("SlitCascadeWavelength=Bass,min=0.4,max=1.4") }, fps);
        for (int f = 0; f < 40; f++) d1.ApplyFrame(f);
        var leg2 = new FractalParameters();
        var d2 = BatchAudioDrive.Create(leg2, FractalType.SlitCascade, src, new[] { Bind("SlitCascadeWavelength=Bass,min=0.4,max=1.4") }, fps);
        for (int f = 40; f < 80; f++)
        {
            d2.ApplyFrame(f);
            double t = f / fps;
            Assert.Equal(t, src.Reads[^1], 12);
            Assert.Equal(0.4 + 1.0 * Bass(t), leg2.SlitCascadeWavelength, 9);
        }
        // Restarting the music per leg would have read t = 0 for leg 2's first frame.
        Assert.NotEqual(0.4 + 1.0 * Bass(0), 0.4 + 1.0 * Bass(40 / fps), 3);
    }
}
