// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/AsciiFxPanelViewModel.cs
//
// View-model for the full ASCII FX panel (#229) — a reactive property per
// effect toggle plus its primary tunable(s). The rows of the panel, Find and "Only on" (#2499) are
// in AsciiFxPanelViewModel.Rows.cs, made from AsciiFxCatalog.
// Snapshot() materialises an Engine-consumable AsciiFxSettings; LoadFrom() pulls
// a preset back into the controls. Any edit raises SettingsChanged so the shell can
// repaint the live ASCII view and re-evaluate the animation timer.

using System;
using System.Reactive;

using ReactiveUI;

using FracturingFog.Imaging;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>Full per-effect control surface for the ASCII FX chain.</summary>
public sealed partial class AsciiFxPanelViewModel : ReactiveObject
{
    /// <summary>Raised whenever any effect value changes (toggle or slider).
    /// Named <c>SettingsChanged</c> (not <c>Changed</c>) so it does not hide
    /// <see cref="ReactiveObject"/>'s <c>Changed</c> observable.</summary>
    public event EventHandler? SettingsChanged;

    public AsciiFxPanelViewModel()
    {
        ClearCommand = ReactiveCommand.Create(Clear);
        BuildRows();
    }

    // ── Preview (#2514) ───────────────────────────────────────────────────

    /// <summary>Whose picture the preview shows.</summary>
    public Func<FracturingFog.Render.IFractalRenderHost?>? PreviewHost { get; set; }

    private bool _shownOnPicture, _wantsPreview = true;

    /// <summary>The picture itself is ASCII and has the effects: no preview then.</summary>
    public bool ShownOnPicture
    {
        get => _shownOnPicture;
        set { this.RaiseAndSetIfChanged(ref _shownOnPicture, value); this.RaisePropertyChanged(nameof(ShowPreview)); }
    }

    /// <summary>The Preview button.</summary>
    public bool WantsPreview
    {
        get => _wantsPreview;
        set { this.RaiseAndSetIfChanged(ref _wantsPreview, value); this.RaisePropertyChanged(nameof(ShowPreview)); }
    }

    public bool ShowPreview => _wantsPreview && !_shownOnPicture;

    /// <summary>Turn every effect off (the "All off" button).</summary>
    public ReactiveCommand<Unit, Unit> ClearCommand { get; }

    private bool _suppress; // set while LoadFrom bulk-applies, to fire Changed once

    // #2316 — [CallerMemberName] here, forwarded: without it RaiseAndSetIfChanged named this
    // helper ("Set"), so "All off" and LoadFrom never refreshed the panel's controls.
    private T Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        this.RaiseAndSetIfChanged(ref field, value, propertyName);
        if (!_suppress) OnSettings();
        return value;
    }

    // ── Glyph-space ───────────────────────────────────────────────────────
    private bool _breathe; public bool Breathe { get => _breathe; set => Set(ref _breathe, value); }
    private bool _rampScroll; public bool RampScroll { get => _rampScroll; set => Set(ref _rampScroll, value); }
    private double _rampScrollSpeed = 4; public double RampScrollSpeed { get => _rampScrollSpeed; set => Set(ref _rampScrollSpeed, value); }
    private bool _grain; public bool Grain { get => _grain; set => Set(ref _grain, value); }
    private double _grainAmount = 0.4; public double GrainAmount { get => _grainAmount; set => Set(ref _grainAmount, value); }
    private bool _charsetSwap; public bool CharsetSwap { get => _charsetSwap; set => Set(ref _charsetSwap, value); }
    private string _swapRamp = "░▒▓█"; public string SwapRamp { get => _swapRamp; set { Set(ref _swapRamp, value ?? " "); RaiseCharset(); } }

    /// <summary>Named glyph ramps (dark→light) for the charset picker, plus a
    /// "Custom…" sentinel that keeps whatever is in <see cref="SwapRamp"/>.</summary>
    public static readonly (string Name, string Ramp)[] CharsetPresets =
    {
        ("Blocks",   "░▒▓█"),
        ("Shades",   " .:-=+*#%@"),
        ("ASCII",    " .,:;irsXA253hMHGS#9B&@"),
        ("Dots",     " ·:•●"),
        ("Circles",  " ◌○◍◉●"),
        ("Stars",    " .*✦★"),
        ("Binary",   " 01"),
        ("Hearts",   " ♡♥"),
    };

    public System.Collections.Generic.IReadOnlyList<string> CharsetPresetNames { get; }
        = BuildCharsetNames();

    private static string[] BuildCharsetNames()
    {
        var n = new string[CharsetPresets.Length + 1];
        n[0] = Custom;
        for (int i = 0; i < CharsetPresets.Length; i++) n[i + 1] = CharsetPresets[i].Name;
        return n;
    }

    private const string Custom = "Custom…";
    private bool _customCharset;

    /// <summary>The set of glyphs in <see cref="SwapRamp"/>, or "Custom…" when it is none of the named ones or the user is
    /// to type their own.</summary>
    public string SelectedCharset
    {
        get => _customCharset ? Custom : Array.Find(CharsetPresets, p => p.Ramp == SwapRamp).Name ?? Custom;
        set
        {
            if (value == null || value == SelectedCharset) return;
            _customCharset = value == Custom;
            foreach (var (name, ramp) in CharsetPresets)
                if (name == value) SwapRamp = ramp;
            RaiseCharset();
        }
    }

    public bool IsCustomCharset => SelectedCharset == Custom;

    private void RaiseCharset()
    {
        this.RaisePropertyChanged(nameof(SelectedCharset));
        this.RaisePropertyChanged(nameof(IsCustomCharset));
    }

    // ── Colour-space ──────────────────────────────────────────────────────
    private bool _hueCycle; public bool HueCycle { get => _hueCycle; set => Set(ref _hueCycle, value); }
    private double _hueCycleDegPerSec = 40; public double HueCycleDegPerSec { get => _hueCycleDegPerSec; set => Set(ref _hueCycleDegPerSec, value); }
    private bool _saturate; public bool Saturate { get => _saturate; set => Set(ref _saturate, value); }
    private double _saturateMid = 1.0; public double SaturateMid { get => _saturateMid; set => Set(ref _saturateMid, value); }
    private bool _monochrome; public bool Monochrome { get => _monochrome; set => Set(ref _monochrome, value); }
    private bool _invert; public bool Invert { get => _invert; set => Set(ref _invert, value); }
    private bool _solarize; public bool Solarize { get => _solarize; set => Set(ref _solarize, value); }
    private bool _quantize; public bool Quantize { get => _quantize; set => Set(ref _quantize, value); }
    private double _quantizeLevels = 4; public double QuantizeLevels { get => _quantizeLevels; set => Set(ref _quantizeLevels, value); }
    private bool _quantizeTerminal16; public bool QuantizeTerminal16 { get => _quantizeTerminal16; set => Set(ref _quantizeTerminal16, value); }
    private bool _dither; public bool Dither { get => _dither; set => Set(ref _dither, value); }
    private bool _duotone; public bool Duotone { get => _duotone; set => Set(ref _duotone, value); }
    private bool _plasma; public bool Plasma { get => _plasma; set => Set(ref _plasma, value); }
    private double _plasmaStrength = 0.55; public double PlasmaStrength { get => _plasmaStrength; set => Set(ref _plasmaStrength, value); }

    // ── Spatial ───────────────────────────────────────────────────────────
    private bool _chromatic; public bool ChromaticAberration { get => _chromatic; set => Set(ref _chromatic, value); }
    private bool _wave; public bool Wave { get => _wave; set => Set(ref _wave, value); }
    private double _waveAmplitude = 2; public double WaveAmplitude { get => _waveAmplitude; set => Set(ref _waveAmplitude, value); }
    private bool _drift; public bool Drift { get => _drift; set => Set(ref _drift, value); }
    private bool _twist; public bool Twist { get => _twist; set => Set(ref _twist, value); }
    private double _twistStrength = 1.5; public double TwistStrength { get => _twistStrength; set => Set(ref _twistStrength, value); }
    private bool _glitch; public bool Glitch { get => _glitch; set => Set(ref _glitch, value); }
    private double _glitchIntensity = 0.3; public double GlitchIntensity { get => _glitchIntensity; set => Set(ref _glitchIntensity, value); }
    private bool _bloom; public bool Bloom { get => _bloom; set => Set(ref _bloom, value); }
    private double _bloomStrength = 0.6; public double BloomStrength { get => _bloomStrength; set => Set(ref _bloomStrength, value); }
    private bool _edge; public bool Edge { get => _edge; set => Set(ref _edge, value); }

    // ── Structural ────────────────────────────────────────────────────────
    private bool _matrixRain; public bool MatrixRain { get => _matrixRain; set => Set(ref _matrixRain, value); }
    private double _matrixRainDensity = 0.85; public double MatrixRainDensity { get => _matrixRainDensity; set => Set(ref _matrixRainDensity, value); }
    private bool _particles; public bool Particles { get => _particles; set => Set(ref _particles, value); }
    private double _particleCount = 60; public double ParticleCount { get => _particleCount; set => Set(ref _particleCount, value); }
    private bool _vignette; public bool Vignette { get => _vignette; set => Set(ref _vignette, value); }
    private double _vignetteStrength = 0.7; public double VignetteStrength { get => _vignetteStrength; set => Set(ref _vignetteStrength, value); }
    private bool _crtFull; public bool CrtFull { get => _crtFull; set => Set(ref _crtFull, value); }
    private bool _crt; public bool Crt { get => _crt; set => Set(ref _crt, value); }

    // ── Transitions ───────────────────────────────────────────────────────
    private bool _typewriter; public bool Typewriter { get => _typewriter; set => Set(ref _typewriter, value); }
    private bool _dissolve; public bool Dissolve { get => _dissolve; set => Set(ref _dissolve, value); }
    private bool _trails; public bool Trails { get => _trails; set => Set(ref _trails, value); }
    private double _trailDecay = 0.92; public double TrailDecay { get => _trailDecay; set => Set(ref _trailDecay, value); }
    private double _transitionSeconds = 2; public double TransitionSeconds { get => _transitionSeconds; set => Set(ref _transitionSeconds, value); }

    // #2499 — what the panel has no control for (the amber of "Amber Terminal", the speed of "Matrix") stays as the
    // preset set it. It fell back to the defaults before.
    private AsciiFxSettings _base = new();

    /// <summary>Materialise the current panel state as an Engine FX settings.
    /// <paramref name="timeSeconds"/> stamps the animation clock.</summary>
    public AsciiFxSettings Snapshot(double timeSeconds = 0.0)
    {
        var fx = _base.Clone();
        fx.TimeSeconds = timeSeconds;
        fx.Breathe = Breathe;
        fx.RampScroll = RampScroll; fx.RampScrollSpeed = RampScrollSpeed;
        fx.Grain = Grain; fx.GrainAmount = GrainAmount;
        fx.CharsetSwap = CharsetSwap; fx.SwapRamp = SwapRamp;
        fx.HueCycle = HueCycle; fx.HueCycleDegPerSec = HueCycleDegPerSec;
        fx.Saturate = Saturate; fx.SaturateMid = SaturateMid;
        fx.Monochrome = Monochrome; fx.Invert = Invert; fx.Solarize = Solarize;
        fx.Quantize = Quantize; fx.QuantizeLevels = (int)Math.Round(QuantizeLevels); fx.QuantizeTerminal16 = QuantizeTerminal16;
        fx.Dither = Dither; fx.Duotone = Duotone;
        fx.Plasma = Plasma; fx.PlasmaStrength = PlasmaStrength;
        fx.ChromaticAberration = ChromaticAberration;
        fx.Wave = Wave; fx.WaveAmplitude = WaveAmplitude;
        fx.Drift = Drift;
        fx.Twist = Twist; fx.TwistStrength = TwistStrength;
        fx.Glitch = Glitch; fx.GlitchIntensity = GlitchIntensity;
        fx.Bloom = Bloom; fx.BloomStrength = BloomStrength;
        fx.Edge = Edge;
        fx.MatrixRain = MatrixRain; fx.MatrixRainDensity = MatrixRainDensity;
        fx.Particles = Particles; fx.ParticleCount = (int)Math.Round(ParticleCount);
        fx.Vignette = Vignette; fx.VignetteStrength = VignetteStrength;
        fx.CrtFull = CrtFull; fx.Crt = Crt;
        fx.Typewriter = Typewriter; fx.Dissolve = Dissolve;
        fx.Trails = Trails; fx.TrailDecay = TrailDecay;
        fx.TransitionSeconds = TransitionSeconds;
        return fx;
    }

    /// <summary>Overwrite the panel from an FX settings (e.g. a chosen preset).
    /// Raises <see cref="SettingsChanged"/> once for the whole bulk apply.</summary>
    public void LoadFrom(AsciiFxSettings fx)
    {
        if (fx is null) return;
        _suppress = true;
        _base = fx.Clone();
        _customCharset = false;
        try
        {
            Breathe = fx.Breathe;
            RampScroll = fx.RampScroll; RampScrollSpeed = fx.RampScrollSpeed;
            Grain = fx.Grain; GrainAmount = fx.GrainAmount;
            CharsetSwap = fx.CharsetSwap; SwapRamp = fx.SwapRamp;
            HueCycle = fx.HueCycle; HueCycleDegPerSec = fx.HueCycleDegPerSec;
            Saturate = fx.Saturate; SaturateMid = fx.SaturateMid;
            Monochrome = fx.Monochrome; Invert = fx.Invert; Solarize = fx.Solarize;
            Quantize = fx.Quantize; QuantizeLevels = fx.QuantizeLevels; QuantizeTerminal16 = fx.QuantizeTerminal16;
            Dither = fx.Dither; Duotone = fx.Duotone;
            Plasma = fx.Plasma; PlasmaStrength = fx.PlasmaStrength;
            ChromaticAberration = fx.ChromaticAberration;
            Wave = fx.Wave; WaveAmplitude = fx.WaveAmplitude;
            Drift = fx.Drift;
            Twist = fx.Twist; TwistStrength = fx.TwistStrength;
            Glitch = fx.Glitch; GlitchIntensity = fx.GlitchIntensity;
            Bloom = fx.Bloom; BloomStrength = fx.BloomStrength;
            Edge = fx.Edge;
            MatrixRain = fx.MatrixRain; MatrixRainDensity = fx.MatrixRainDensity;
            Particles = fx.Particles; ParticleCount = fx.ParticleCount;
            Vignette = fx.Vignette; VignetteStrength = fx.VignetteStrength;
            CrtFull = fx.CrtFull; Crt = fx.Crt;
            Typewriter = fx.Typewriter; Dissolve = fx.Dissolve;
            Trails = fx.Trails; TrailDecay = fx.TrailDecay;
            TransitionSeconds = fx.TransitionSeconds;
        }
        finally { _suppress = false; }
        OnSettings();
    }

    /// <summary>Turn every effect off.</summary>
    public void Clear() => LoadFrom(new AsciiFxSettings());
}
