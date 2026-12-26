// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.IO;
using System.Linq;
using System.Threading;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2027 — the live view's anti-aliasing samples choice: the preset, the saved
/// setting and the command.</summary>
public class S2027LiveAaSamplesTests
{
    [Fact]
    public void The_Choice_Changes_Only_The_Samples()
    {
        var high = QualityPreset.High;
        Assert.Same(high, high.WithAaChoice(null));
        Assert.Same(high, high.WithAaChoice(high.AaSamples));
        var nine = high.WithAaChoice(9);
        Assert.Equal((9, high.TaaMaxSamples, high.Name, high.Tier, high.IterMax), (nine.AaSamples, nine.TaaMaxSamples, nine.Name, nine.Tier, nine.IterMax));
        var one = high.WithAaChoice(1);
        Assert.Equal((1, 1), (one.AaSamples, one.TaaMaxSamples));
        Assert.Equal((4, 8), (high.AaSamples, high.TaaMaxSamples));   // the shared preset is untouched
        Assert.Same(QualityPreset.Standard, QualityPreset.Standard.WithAaChoice(1));
        Assert.All(QualityPreset.All, q => Assert.Equal((1, 1), (q.WithAaChoice(1).AaSamples, q.WithAaChoice(1).TaaMaxSamples)));
    }

    [Fact]
    public void The_Menu_Choice_Is_Saved_And_Read_Back()
    {
        int? before = AaSamplesPrefsStore.Load();
        try
        {
            AaSamplesPrefsStore.Save(null);
            var vm = new FloatingMenuViewModel();
            Assert.Equal(vm.AaSampleChoices[0], vm.SelectedAaSamples);
            int? sent = -1; int events = 0;
            vm.AaSamplesChanged += (_, n) => { sent = n; events++; };
            vm.SelectedAaSamples = "9";
            Assert.Equal((9, 1), (sent, events));
            Assert.Equal(9, new FloatingMenuViewModel().AaSamples);
            vm.SelectedAaSamples = null!;   // a combo clearing itself
            Assert.Equal(9, vm.AaSamples);
            vm.SelectedAaSamples = vm.AaSampleChoices[0];
            Assert.Null(sent);
            Assert.Null(AaSamplesPrefsStore.Load());
            AaSamplesPrefsStore.Save(7);
            Assert.Null(AaSamplesPrefsStore.Load());   // not a choice
        }
        finally { AaSamplesPrefsStore.Save(before); }
    }

    [Fact]
    public void The_Command_Carries_It()
    {
        Assert.DoesNotContain(BatchFlags.AaSamples, BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot()).Args);
        foreach (int n in AaSamplesPrefsStore.Choices)
        {
            var args = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { QualityName = "High", AaSamples = n }).Args.ToArray();
            Assert.True(BatchOptions.TryParse(args, 0, out var o, out var err), err);
            Assert.Equal((n, "High"), (o.AaSamples, o.QualityName));
        }
    }
}

/// <summary>#2027 — the live view renders at the chosen samples, and equals the batch still.</summary>
[Collection(MandelbrotGpuStaticsCollection.Name)]
public sealed class S2027LiveEqualsBatchTests
{
    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private const int W = 96, H = 64;

    [Theory]
    [InlineData(1, 1.0)]
    [InlineData(9, 1.0)]
    [InlineData(1, 1e15)]   // deep: perturbation
    [InlineData(9, 1e15)]
    public void The_Settled_Live_Frame_Equals_The_Batch_Still(int samples, double zoom)
    {
        var state = new FractalViewState
        {
            FractalType = FractalType.Mandelbrot, Zoom = zoom, Quality = QualityPreset.High, PreferredIterations = 800,
            CenterX = -1.1726999042772253, CenterXLo = 8.9529605787776783E-17, CenterY = -0.2968356710071185, CenterYLo = -2.3536240906562374E-18,
        };
        using var host = new FractalRenderHost(new NullRenderer(), state, W, H, ColorPalette.BuiltIns[0]) { AaSamplesOverride = samples };
        var done = new ManualResetEventSlim(false);   // not disposed: a late event may still Set it
        int refined = 0;
        host.RefineProgress += (_, e) => { Interlocked.Increment(ref refined); if (e.Done) done.Set(); };
        if (samples == 1) host.FrameCompleted += (_, _) => done.Set();
        host.Trigger(progressive: false);
        Assert.True(done.Wait(TimeSpan.FromSeconds(120)), "the frame never settled");
        Thread.Sleep(200);
        Assert.Equal(samples == 1, Volatile.Read(ref refined) == 0);
        var calc = host.Mandelbrot;
        Assert.Equal(samples, calc.Quality.AaSamples);
        Assert.Same(QualityPreset.High, state.Quality);   // the view keeps its tier
        var live = calc.ColorBuffer.Take(W * H).ToArray();

        // As BatchRenderer builds it from --quality High --aa-samples N.
        uint[] Still(int n) => PosterRenderer.RenderToPixels(new PosterRequest
        {
            FractalType = FractalType.Mandelbrot, Width = W, Height = H, Zoom = zoom,
            CenterX = state.CenterX, CenterXLo = state.CenterXLo, CenterY = state.CenterY, CenterYLo = state.CenterYLo,
            MaxIterations = calc.MaxIterations, Quality = QualityPreset.High.WithAaSamples(n), ColorMap = calc.ColorMap!,
            FractalParameters = new FractalParameters(), TemporalAa = n != 1, Path = string.Empty,
        }, CancellationToken.None, out _, out _).Take(W * H).ToArray();
        Assert.Equal(Still(samples), live);
        Assert.NotEqual(Still(4), live);   // precondition: the choice changes the frame

        var export = host.CreatePosterRequest(W, H, rotate: false, string.Empty, ImageFileFormat.Png);
        Assert.Equal(samples, export.Quality.AaSamples);
        Assert.Equal(samples == 1 ? 1 : QualityPreset.High.TaaMaxSamples, export.Quality.TaaMaxSamples);
    }
}
