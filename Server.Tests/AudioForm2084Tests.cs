// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2084 — Fractured Waves form: live analyzer data, live tuning with revert,
// source cards, the one shared AudioBindingEditor (Params ▸ Audio, the form,
// Scene audio tracks) and recipe chips.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Audio;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class AudioForm2084Tests
{
    private const double Eps = 1e-9;

    // ReactiveUI must be built before any WhenAny / ReactiveCommand use: if this
    // class runs first, an uninitialised touch throws inside ReactiveUI's static
    // type initializer and poisons every later ReactiveUI test in the process.
    private static readonly object s_rxLock = new();
    private static bool s_rxReady;

    public AudioForm2084Tests()
    {
        lock (s_rxLock)
        {
            if (s_rxReady) return;
            try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
            catch (InvalidOperationException) { /* already initialised elsewhere */ }
            s_rxReady = true;
        }
    }

    private static AudioModulationManager Manager() =>
        new(() => null, () => { }, () => null, () => FractalType.AcidWarp, () => null);

    private static AnimatableParamDescriptor Flow() =>
        FractalAnimatableParamsMap.For(FractalType.AcidWarp).Single(d => d.ParamName == "AcidWarpFlow");

    private static AudioModulationFrame Frame(float bass, bool active = true) =>
        new(bass, 0f, 0f, 0f, 0f, 0.5f, 0f, 0f, 0f, 0f, false, 120.0, active);

    // ── Binding: DriveOf is the same pipeline as Drive ─────────────────────────

    [Theory]
    [InlineData(AudioResponseCurve.Linear, false, 1.0, 0.0)]
    [InlineData(AudioResponseCurve.Exp, true, 1.5, 0.1)]
    [InlineData(AudioResponseCurve.Log, false, 0.7, 0.2)]
    [InlineData(AudioResponseCurve.Smoothstep, true, 2.0, -0.3)]
    public void DriveOf_Matches_Drive(AudioResponseCurve curve, bool invert, double gain, double bias)
    {
        var b = new AudioModulationBinding { Source = AudioSignalKind.Bass, Curve = curve, Invert = invert, Gain = gain, Bias = bias };
        foreach (float x in new[] { 0f, 0.1f, 0.37f, 0.5f, 0.82f, 1f })
            Assert.Equal(b.Drive(Frame(x)), b.DriveOf(x), 12);
    }

    // ── Shared editor: live preview ────────────────────────────────────────────

    [Fact]
    public void Editor_Push_Records_The_Signal_And_Maps_The_Output()
    {
        var b = new AudioModulationBinding { Source = AudioSignalKind.Bass, OutMin = 2, OutMax = 4 };
        var ed = new AudioBindingEditorViewModel(b, "Knob");
        ed.Push(Frame(0.25f), 0.05);
        ed.Push(Frame(0.75f), 0.05);

        Assert.Equal(new[] { 0.25, 0.75 }, ed.SignalHistory);
        Assert.Equal(0.75, ed.CurrentSignal!.Value, 6);
        Assert.Equal(0.75, ed.CurrentDrive!.Value, 6);
        Assert.Equal(3.5, ed.CurrentOutput!.Value, 6);
        Assert.Equal("3.5", ed.ValueText);
    }

    [Fact]
    public void Editor_Push_Smooths_With_Attack_Like_The_Animator()
    {
        var b = new AudioModulationBinding { Source = AudioSignalKind.Bass, AttackSeconds = 0.5 };
        var ed = new AudioBindingEditorViewModel(b, "Knob");
        ed.Push(Frame(0f), 0.1);        // primes at 0
        ed.Push(Frame(1f), 0.1);        // one attack step toward 1
        double expected = 1.0 - Math.Exp(-0.1 / 0.5);
        Assert.Equal(expected, ed.CurrentDrive!.Value, 9);
    }

    [Fact]
    public void Editor_History_Is_Capped_And_A_Source_Change_Clears_It()
    {
        var b = new AudioModulationBinding { Source = AudioSignalKind.Bass };
        var ed = new AudioBindingEditorViewModel(b, "Knob");
        for (int i = 0; i < AudioBindingEditorViewModel.HistoryLength + 10; i++) ed.Push(Frame(i % 2), 0.05);
        Assert.Equal(AudioBindingEditorViewModel.HistoryLength, ed.SignalHistory.Count);

        ed.Source = AudioSignalKind.High;
        Assert.Empty(ed.SignalHistory);
        Assert.Equal(AudioSignalKind.High, b.Source);
    }

    [Fact]
    public void Editor_Inactive_Frame_Blanks_The_Readout()
    {
        var ed = new AudioBindingEditorViewModel(new AudioModulationBinding(), "Knob");
        ed.Push(Frame(0.5f), 0.05);
        ed.Push(AudioModulationFrame.Inactive);
        Assert.Null(ed.CurrentDrive);
        Assert.Null(ed.CurrentOutput);
        Assert.Equal("no live audio", ed.ValueText);
    }

    [Fact]
    public void Editor_Rate_Readout_Is_Per_Second()
    {
        var b = new AudioModulationBinding { Source = AudioSignalKind.Bass, Mode = AudioBindingMode.Rate, OutMin = 0, OutMax = 2 };
        var ed = new AudioBindingEditorViewModel(b, "Knob");
        ed.Push(Frame(0.5f), 0.05);
        Assert.Equal("1 /s", ed.ValueText);
        Assert.Equal("Min/s", ed.MinLabel);
        Assert.Contains("/s", ed.Summary);
    }

    [Fact]
    public void Editor_Edits_Write_Through_And_Notify_The_Owner()
    {
        int changed = 0;
        var b = new AudioModulationBinding();
        var ed = new AudioBindingEditorViewModel(b, "Exposure", () => changed++, supportsRate: false);
        ed.Gain = 2; ed.OutMin = 1; ed.OutMax = 1.4; ed.Curve = AudioResponseCurve.Smoothstep; ed.Invert = true;
        ed.Gain = 2;                                   // no change → no notification
        Assert.Equal(5, changed);
        Assert.Equal(2, b.Gain);
        Assert.Equal(AudioResponseCurve.Smoothstep, b.Curve);
        Assert.True(b.Invert);
        Assert.False(ed.SupportsRate);
        Assert.False(ed.HasToggle);
        Assert.True(ed.IsEditable);
    }

    // ── Params / form row forwards to the editor ───────────────────────────────

    [Fact]
    public void Row_Forwards_To_The_Shared_Editor_And_Toggles_The_Manager()
    {
        var mgr = Manager();
        var row = new AudioBindingRowViewModel(Flow(), mgr);
        Assert.True(row.Editor.HasToggle);
        Assert.False(row.Editor.IsEditable);
        Assert.Same(mgr.GetOrCreateBinding(Flow()), row.Editor.Binding);

        var seen = new List<string?>();
        row.PropertyChanged += (_, e) => seen.Add(e.PropertyName);
        row.Editor.Gain = 0.4;
        Assert.Equal(0.4, row.Gain, 9);
        Assert.Contains(nameof(AudioBindingRowViewModel.Gain), seen);

        row.Editor.Enabled = true;                    // the card's box
        Assert.True(row.Enabled);
        Assert.True(mgr.IsEnabled("AcidWarpFlow"));
        Assert.True(row.Editor.IsExpanded);           // turning on opens the editor
        Assert.True(row.Editor.IsEditable);

        row.Enabled = false;                          // and back from the row side
        Assert.False(row.Editor.Enabled);
        Assert.False(mgr.IsEnabled("AcidWarpFlow"));
    }

    [Fact]
    public void Row_Live_Preview_Is_Not_Forwarded()
    {
        var row = new AudioBindingRowViewModel(Flow(), Manager());
        var seen = new List<string?>();
        row.PropertyChanged += (_, e) => seen.Add(e.PropertyName);
        row.Editor.Push(Frame(0.5f), 0.05);
        Assert.Empty(seen);
    }

    [Fact]
    public void Scene_Track_Uses_The_Shared_Editor_Without_Rate()
    {
        int changed = 0;
        var track = new SceneAudioTrack { Target = SceneGlobalTarget.Exposure, Binding = new AudioModulationBinding() };
        var row = new SceneAudioTrackRowViewModel(track, () => changed++, _ => { });
        Assert.False(row.Editor.SupportsRate);
        Assert.Equal("Exposure", row.Editor.Title);

        row.Editor.OutMax = 1.6;
        Assert.Equal(1.6, row.OutMax, 9);
        Assert.Equal(1.6, row.ToTrack().Binding!.OutMax, 9);
        Assert.Equal(1, changed);

        row.Target = SceneGlobalTarget.Vignette;
        Assert.Equal("Vignette", row.Editor.Title);
    }

    // ── Analyzer: flux history probe ───────────────────────────────────────────

    private const int Rate = 44100;

    private static float[] ClickTrack(double seconds, double period)
    {
        var rng = new Random(1234);
        int n = (int)(seconds * Rate);
        var buf = new float[n];
        int clickLen = Rate / 50;
        for (int i = 0; i < n; i++) buf[i] = (float)((rng.NextDouble() * 2 - 1) * 0.002);
        for (double t = 0.5; t < seconds; t += period)
        {
            int start = (int)(t * Rate);
            for (int k = 0; k < clickLen && start + k < n; k++)
                buf[start + k] += (float)((rng.NextDouble() * 2 - 1) * 0.9 * Math.Exp(-k / (clickLen / 4.0)));
        }
        return buf;
    }

    private static BeatAnalyzer FedAnalyzer(out int beats)
    {
        var a = new BeatAnalyzer(Rate, channels: 1);
        int count = 0;
        a.Beat += (_, _) => count++;
        var mono = ClickTrack(8.0, 0.5);
        for (int pos = 0; pos < mono.Length; pos += 1024)
            a.ProcessSamples(mono.AsSpan(pos, Math.Min(1024, mono.Length - pos)));
        beats = count;
        return a;
    }

    [Fact]
    public void Analyzer_Flux_History_Holds_The_Beats_It_Fired()
    {
        var a = FedAnalyzer(out int beats);
        var flux = new float[256];
        var marks = new bool[256];
        int n = a.CopyFluxHistory(flux, marks, out float mean, out float std);

        Assert.Equal(256, n);                                     // 8 s fills the ~6 s window
        Assert.True(std > 0 && mean > 0);
        int marked = marks.Take(n).Count(m => m);
        Assert.InRange(marked, 5, beats);                         // the window's share of the beats
        float k = BeatThreshold.Multiplier(a.Sensitivity);
        for (int i = 0; i < n; i++)
            if (marks[i]) Assert.True(flux[i] > mean - 1e-3f);    // beats are flux peaks
        Assert.True(k is >= 1f and <= 2.5f);
    }

    [Fact]
    public void Analyzer_Copy_Respects_A_Short_Span()
    {
        var a = FedAnalyzer(out _);
        var all = new float[256]; var allB = new bool[256];
        a.CopyFluxHistory(all, allB, out _, out _);
        var tail = new float[10]; var tailB = new bool[10];
        Assert.Equal(10, a.CopyFluxHistory(tail, tailB, out _, out _));
        Assert.Equal(all.Skip(246), tail);                        // newest frames, oldest first
    }

    [Fact]
    public void Analyzer_Band_Weights_Round_Trip()
    {
        var a = new BeatAnalyzer(Rate, 1);
        a.SetBandWeights(new[] { 1.5f, 1f, 0.5f, 2f, 0f });
        Assert.Equal(new[] { 1.5f, 1f, 0.5f, 2f, 0f }, a.GetBandWeights());
    }

    [Theory]
    [InlineData(0f, 2.5f)]
    [InlineData(0.5f, 1.75f)]
    [InlineData(1f, 1f)]
    public void Threshold_Rule_And_Its_Inverse(float sensitivity, float k)
    {
        Assert.Equal(k, BeatThreshold.Multiplier(sensitivity), 5);
        Assert.Equal(sensitivity, BeatThreshold.SensitivityFor(k), 5);
    }

    // ── Drawn controls: pointer maths ──────────────────────────────────────────

    [Fact]
    public void FluxGraph_Drag_Maps_A_Flux_Value_To_Sensitivity()
    {
        Assert.Equal(1.0, FluxGraph.SensitivityAt(10 + 1.0 * 2, 10, 2), 5);    // mean + 1·std
        Assert.Equal(0.0, FluxGraph.SensitivityAt(10 + 2.5 * 2, 10, 2), 5);    // mean + 2.5·std
        Assert.Equal(0.0, FluxGraph.SensitivityAt(100, 10, 2), 5);             // clamped
        Assert.True(FluxGraph.Scale(new[] { 1.0, 50.0 }, 10, 2) > 50);
    }

    [Fact]
    public void BandWeightBars_Drag_Maps_Height_To_Weight()
    {
        Assert.Equal(2.0, BandWeightBars.WeightAt(y: 14, h: 100), 9);          // top
        Assert.Equal(1.0, BandWeightBars.WeightAt(y: 64, h: 100), 9);          // middle = 100 %
        Assert.Equal(0.0, BandWeightBars.WeightAt(y: 200, h: 100), 9);         // below, clamped
    }

    // ── The form: live analyzer, live tuning, source cards ─────────────────────

    private sealed class FakeTuned : IBeatSource, IBeatDetectorTuning
    {
        public bool IsActive { get; set; } = true;
        public double EstimatedBpm { get; set; } = 128.4;
        public BandEnergy CurrentEnergy { get; set; } = new(0.9f, 0.5f, 0.4f, 0.3f, 0.2f, 0.6f);
        public event EventHandler<BeatEventArgs>? Beat { add { } remove { } }
        public event EventHandler<BeatEventArgs>? Downbeat { add { } remove { } }
        public float Sensitivity { get; set; } = 0.3f;
        public float[] Weights = { 1f, 1f, 1f, 1f, 1f };
        public void SetBandWeights(ReadOnlySpan<float> w) => Weights = w.ToArray();
        public float[] GetBandWeights() => (float[])Weights.Clone();
        public int CopyFluxHistory(Span<float> flux, Span<bool> beats, out float mean, out float std)
        {
            mean = 2f; std = 1f;
            for (int i = 0; i < 4; i++) { flux[i] = i; beats[i] = i == 3; }
            return 4;
        }
    }

    private static AudioSettings Settings() => new()
    {
        Sensitivity = 0.5f,
        BandWeights = new[] { 1f, 1f, 1f, 1f, 1f },
        Source = AudioSourceKind.SystemLoopback,
    };

    [Fact]
    public void Form_Tick_Fills_The_Analyzer()
    {
        var src = new FakeTuned();
        var vm = new AudioSettingsViewModel(Settings(), src);
        vm.Tick();
        Assert.True(vm.IsLive);
        Assert.True(vm.HasFluxProbe);
        Assert.True(vm.ShowFluxGraph);
        Assert.Equal("128.4", vm.BpmValue);
        Assert.Equal(0.6, vm.Level!.Value, 5);
        Assert.Equal(0.9, vm.BandLevels[0], 5);
        Assert.Equal(new[] { 0.0, 1, 2, 3 }, vm.Flux);
        Assert.Equal(new[] { false, false, false, true }, vm.FluxBeats);
        Assert.Equal(2.0, vm.FluxMean);
        Assert.Equal(1.0, vm.FluxStd);

        src.IsActive = false;
        vm.Tick();
        Assert.False(vm.IsLive);
        Assert.False(vm.ShowFluxGraph);                            // threshold needs live statistics
        Assert.Equal("—", vm.BpmValue);
        Assert.Null(vm.Flux);
    }

    [Fact]
    public void Form_Opening_Does_Not_Touch_The_Analyzer_But_Edits_Apply_Live_And_Cancel_Reverts()
    {
        var src = new FakeTuned();
        var vm = new AudioSettingsViewModel(Settings(), src);
        Assert.Equal(0.3f, src.Sensitivity);                       // opening applies nothing
        Assert.Equal(50, vm.SensitivityPercent);                   // the form shows the saved value

        vm.Sensitivity = 0.8;                                      // flux-graph drag
        Assert.Equal(80, vm.SensitivityPercent);
        Assert.Equal(0.8f, src.Sensitivity, 5);

        vm.BandWeights = new[] { 1.5, 1.0, 1.0, 0.5, 1.0 };        // band handle drag
        Assert.Equal(150, vm.Band0Percent);
        Assert.Equal(50, vm.Band3Percent);
        Assert.Equal(new[] { 1.5f, 1f, 1f, 0.5f, 1f }, src.Weights);

        vm.RevertLiveTuning();
        Assert.Equal(0.3f, src.Sensitivity);
        Assert.Equal(new[] { 1f, 1f, 1f, 1f, 1f }, src.Weights);
    }

    [Fact]
    public void Form_Picks_Up_Capture_That_Starts_While_It_Is_Open()
    {
        FakeTuned? live = null;
        var vm = new AudioSettingsViewModel(Settings(), null, liveSourceProvider: () => live);
        vm.Tick();
        Assert.False(vm.HasFluxProbe);
        Assert.False(vm.IsLive);

        live = new FakeTuned();                                    // e.g. a recipe turned a binding on
        vm.Tick();
        Assert.True(vm.HasFluxProbe);
        Assert.True(vm.ShowFluxGraph);
        Assert.Equal("128.4", vm.BpmValue);

        vm.Sensitivity = 0.9;
        Assert.Equal(0.9f, live.Sensitivity, 5);
        vm.RevertLiveTuning();
        Assert.Equal(0.3f, live.Sensitivity);
    }

    [Fact]
    public void Form_Ok_Commits_The_Tuned_Values()
    {
        var vm = new AudioSettingsViewModel(Settings(), new FakeTuned());
        vm.Sensitivity = 0.7;
        vm.BandWeights = new[] { 2.0, 1, 1, 1, 0 };
        vm.OkCommand.Execute().Subscribe();
        Assert.Equal(0.7f, vm.Result.Sensitivity, 5);
        Assert.Equal(new[] { 2f, 1f, 1f, 1f, 0f }, vm.Result.BandWeights);
    }

    [Fact]
    public void Form_Without_A_Probe_Has_No_Flux_And_Still_Tunes_The_Saved_Values()
    {
        var vm = new AudioSettingsViewModel(Settings(), liveSource: null);
        Assert.False(vm.HasFluxProbe);
        vm.Sensitivity = 0.2;
        vm.RevertLiveTuning();                                     // no-op without a probe
        Assert.Equal(20, vm.SensitivityPercent);
    }

    [Fact]
    public void Form_Source_Cards_Select_The_Source_And_Show_Its_Settings()
    {
        var vm = new AudioSettingsViewModel(Settings(), null,
            capabilities: AudioBackendCapabilities.FilePlayback | AudioBackendCapabilities.SynthPlayback);
        Assert.Equal(4, vm.SourceCards.Count);
        Assert.True(vm.SourceCards[0].IsSelected);
        Assert.False(vm.SourceCards[0].IsAvailable);               // loopback unsupported here
        Assert.Equal(0.45, vm.SourceCards[0].Opacity, 9);

        vm.SourceCards[3].SelectCommand.Execute().Subscribe();
        Assert.Equal(AudioSourceKind.FractalSynth, vm.Source);
        Assert.True(vm.SourceCards[3].IsSelected);
        Assert.False(vm.SourceCards[0].IsSelected);
        Assert.True(vm.SynthControlsEnabled);
        Assert.False(vm.FileModeEnabled);
        Assert.Equal(3, vm.SourceIndex);

        vm.SourceCards[1].SelectCommand.Execute().Subscribe();
        Assert.True(vm.FileModeEnabled);
        Assert.False(vm.SynthControlsEnabled);
    }

    [Fact]
    public void Form_Asks_To_Listen_To_A_Picked_Source_But_Not_While_Opening()
    {
        var asked = new List<AudioSettings>();
        var vm = new AudioSettingsViewModel(Settings(), null);
        vm.CapturePreviewRequested += (_, s) => asked.Add(s);
        Assert.Empty(asked);                                       // opening alone asks nothing

        vm.SourceCards[2].SelectCommand.Execute().Subscribe();     // Microphone
        Assert.Single(asked);
        Assert.Equal(AudioSourceKind.Microphone, asked[0].Source);
        Assert.Equal(0.5f, asked[0].Sensitivity, 5);

        vm.SourceCards[1].SelectCommand.Execute().Subscribe();     // File, no path yet
        Assert.Equal(2, asked.Count);
        vm.FilePath = "C:/no/such/file.wav";                       // typed, not a file: no restart
        Assert.Equal(2, asked.Count);
        string wav = Path.Combine(Path.GetTempPath(), "ff2084-" + Guid.NewGuid().ToString("N") + ".wav");
        File.WriteAllBytes(wav, new byte[] { 0 });
        try
        {
            vm.FilePath = wav;                                     // a real file: listen to it
            Assert.Equal(3, asked.Count);
            Assert.Equal(wav, asked[2].FilePath);
        }
        finally { File.Delete(wav); }
    }

    [Fact]
    public void Form_Says_Whether_It_Is_Listening()
    {
        bool capturing = false;
        var vm = new AudioSettingsViewModel(Settings(), new FakeTuned(), isCapturing: () => capturing);
        vm.Tick();
        Assert.False(vm.IsLive);                                   // analyzer exists, capture stopped
        Assert.False(vm.ShowFluxGraph);
        Assert.Contains("stopped", vm.ListenText);

        capturing = true;
        vm.Tick();
        Assert.True(vm.IsLive);
        Assert.StartsWith("Listening to system audio", vm.ListenText);

        Assert.Contains("off", new AudioSettingsViewModel(Settings(), null).ListenText);
    }

    // ── Recipe chips ───────────────────────────────────────────────────────────

    [Fact]
    public void Recipe_Chip_Selects_And_Applies()
    {
        var mgr = Manager();
        var row = new AudioBindingRowViewModel(Flow(), mgr);
        var picker = new AudioRecipePickerViewModel(mgr, FractalType.AcidWarp, new[] { row }, _ => null);
        var recipe = AudioRecipeLibrary.Find("Acid Fog - Endless flow")!;
        picker.ApplyRecipeCommand.Execute(recipe).Subscribe();
        Assert.Same(recipe, picker.SelectedRecipe);
        Assert.True(row.Enabled);
        Assert.True(picker.CanUndo);
    }

    // ── Source guard: one editor everywhere ───────────────────────────────────

    private static string Repo(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "FracturingFogCLD.sln")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir! }.Concat(parts).ToArray()));
    }

    [Fact]
    public void All_Three_Hosts_Use_The_Shared_Binding_Editor()
    {
        string form = Repo("UI.Avalonia", "Views", "AudioSettingsView.axaml");
        string pars = Repo("UI.Avalonia", "Views", "FractalParamsView.axaml");
        string scene = Repo("UI.Avalonia", "Views", "SceneEditorView.axaml");
        Assert.Contains("<c:AudioBindingEditor DataContext=\"{Binding Editor}\"", form);
        Assert.Contains("<c:AudioBindingEditor DataContext=\"{Binding Editor}\"", pars);
        Assert.Contains("<controls:AudioBindingEditor DataContext=\"{Binding Editor}\"", scene);
        foreach (var v in new[] { form, pars, scene })
        {
            Assert.DoesNotContain("SelectedItem=\"{Binding Curve", v);   // no hand-built copies left
            Assert.DoesNotContain("Value=\"{Binding AttackSeconds", v);
        }
        Assert.Contains("<c:BandWeightBars", form);
        Assert.Contains("<c:FluxGraph", form);
        Assert.DoesNotContain("Beat-Detector EQ", form);
        Assert.Contains("vm.RevertLiveTuning()", Repo("Hosting", "AvaloniaDialogs.cs"));
        string boot = Repo("Hosting", "AvaloniaShellBootstrap.cs");
        Assert.Contains("AudioLiveFeed.Source", boot);
        Assert.Contains("|| s_audioFormDemand", boot);                 // the open form is an audio consumer
        Assert.Contains("previewCapture: PreviewAudioCapture", boot);
    }
}
