// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Media;

using FracturingFog.CalculatorGen;
using FracturingFog.Models;
using FracturingFog.Render;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>An equation that Morph can start from or end at. <see cref="Source"/> is asked for when it is chosen.</summary>
public sealed record MorphChoice(string Name, Func<string> Source)
{
    public override string ToString() => Name;
}

/// <summary>Equation A or B of a morph.</summary>
public sealed class MorphSide : ViewModelBase
{
    private MorphChoice? _choice;
    private string _text = "", _chosen = "";

    public MorphSide(string label, IReadOnlyList<MorphChoice> choices, MorphChoice first)
    {
        (Label, Choices) = (label, choices);
        Choice = first;
    }

    public string Label { get; }
    public IReadOnlyList<MorphChoice> Choices { get; }

    /// <summary>Null when the text was typed.</summary>
    public MorphChoice? Choice
    {
        get => _choice;
        set
        {
            this.RaiseAndSetIfChanged(ref _choice, value);
            if (value != null) Text = _chosen = value.Source();
        }
    }

    public string Text
    {
        get => _text;
        set
        {
            this.RaiseAndSetIfChanged(ref _text, value ?? "");
            if (_choice != null && _text != _chosen && _chosen.Length > 0) Choice = null;
        }
    }

    /// <summary>The text in the equation language: an older C#-style equation is translated.</summary>
    public string Equation
    {
        get
        {
            string raw = _text.Trim();
            // In brackets, as the blend has it: "return z*z + c;" is only read when it is all there is.
            if (raw.Length == 0 || EquationLanguage.TryParse($"({raw})", out _, out _)) return raw;
            string turned = EquationPreprocessor.Preprocess(raw, out PreprocessDiagnostic? problem);
            return problem == null && EquationLanguage.TryParse(turned, out _, out _) ? turned : raw;
        }
    }
}

/// <summary>A frame of the preview strip.</summary>
public sealed class MorphFrame(double t) : ViewModelBase
{
    private IImage? _picture;
    public double T { get; } = t;
    public string Label { get; } = "t " + t.ToString("0.0", CultureInfo.InvariantCulture);
    public IImage? Picture { get => _picture; set => this.RaiseAndSetIfChanged(ref _picture, value); }
}

/// <summary>What the host has to export.</summary>
public sealed record MorphExport(string A, string B, int Frames, OutputProfile Profile, string Folder);

/// <summary>#2494 (board 65) — the Equation Morph panel. The host draws and writes; see the functions below.</summary>
public sealed class EquationMorphViewModel : ViewModelBase
{
    public const int StripFrames = 6;

    private CancellationTokenSource? _stripRun, _stop, _abandon;
    private bool _open = true;

    /// <param name="current">The equation in the editor.</param>
    public EquationMorphViewModel(Func<string>? current = null)
    {
        current ??= () => "z*z + c";
        var now = new MorphChoice("Current equation", current);
        var examples = EquationCookbook.Entries.Select(e => new MorphChoice(e.Name, () => e.DslSource)).ToList();
        IReadOnlyList<MorphChoice> all = [now, .. examples, .. UserEquationStore.Instance.Equations.Select(e => new MorphChoice("Saved: " + e.Name, () => e.Source))];
        A = new MorphSide("A", all, now);
        // The first example that is another equation than the current one.
        B = new MorphSide("B", all, examples.First(e => e.Source() != A.Text && e.Source() != "z*z + c"));

        Strip = Enumerable.Range(0, StripFrames).Select(i => new MorphFrame(EquationMorph.At(i, StripFrames))).ToArray();
        A.PropertyChanged += OnSide;
        B.PropertyChanged += OnSide;
        OutputProfileStore.Changed += OnProfile;

        StartCommand = ReactiveCommand.CreateFromTask(StartAsync, this.WhenAnyValue(x => x.Running, x => x.Problem, (busy, p) => !busy && p.Length == 0));
        StopCommand = ReactiveCommand.Create(() => { Status = "Stopping…"; _stop?.Cancel(); }, this.WhenAnyValue(x => x.Running));
        BrowseCommand = ReactiveCommand.CreateFromTask(async () => { if (Browse != null && await Browse() is { Length: > 0 } f) Folder = f; });
        CopyCommand = ReactiveCommand.CreateFromTask(CopyAsync, this.WhenAnyValue(x => x.Problem).Select(p => p.Length == 0));
        Check();
    }

    public MorphSide A { get; }
    public MorphSide B { get; }
    public IReadOnlyList<MorphFrame> Strip { get; }

    // ── the host ──────────────────────────────────────────────────────────

    /// <summary>Draws an equation small, at the live view.</summary>
    public Func<string, CancellationToken, Task<IImage?>>? Draw { get; set; }

    /// <summary>Puts a blend on the live render, or takes it off (null). Returns why it cannot.</summary>
    public Func<string?, string?>? Show { get; set; }

    /// <summary>Draws and writes the frames. The first token ends it with the frames drawn so far, the second at once.</summary>
    public Func<MorphExport, IProgress<(int Frame, double Encoded)>, CancellationToken, CancellationToken, Task<(bool Ok, string Says)>>? Export { get; set; }

    /// <summary>Copies the batch command of the picture (equation, t) and returns what it leaves out.</summary>
    public Func<string, double, Task<string>>? CopyCommandLine { get; set; }

    public Func<Task<string?>>? Browse { get; set; }

    /// <summary>The live render has drawn a frame.</summary>
    public Action? LiveViewMayHaveChanged { get; set; }

    public event Action? HasClosed;

    // ── preview ───────────────────────────────────────────────────────────

    private double _t;
    public double T
    {
        get => _t;
        set
        {
            double v = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
            if (_t == v) return;
            this.RaiseAndSetIfChanged(ref _t, v);
            ShowNow();
        }
    }

    private bool _onRender;
    /// <summary>The live render draws the blend at <see cref="T"/>.</summary>
    public bool ShowOnRender
    {
        get => _onRender;
        set
        {
            if (_onRender == value) return;
            this.RaiseAndSetIfChanged(ref _onRender, value);
            if (value) ShowNow(); else Show?.Invoke(null);
        }
    }

    /// <summary>The live render went back to the equation in the editor by itself.</summary>
    public void ShownNoMore()
    {
        _onRender = false;
        this.RaisePropertyChanged(nameof(ShowOnRender));
    }

    private void ShowNow()
    {
        if (!_onRender || Problem.Length > 0) return;
        if (Show?.Invoke(EquationMorph.Synthesize(A.Equation, B.Equation, _t)) is not { } why) return;
        ShownNoMore();
        Tell(why, warning: true);
    }

    private string _problem = "";
    /// <summary>Why there is no blend, or empty.</summary>
    public string Problem { get => _problem; private set => this.RaiseAndSetIfChanged(ref _problem, value); }

    private void OnSide(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MorphSide.Text)) Check();
    }

    private void Check()
    {
        Problem = EquationMorph.Validate(A.Equation, B.Equation) ?? "";
        RefreshStrip();
        ShowNow();
    }

    /// <summary>How long typing has to rest before the strip is drawn.</summary>
    internal static TimeSpan Rest { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Draws the strip again: another equation, or the live view has changed.</summary>
    public async void RefreshStrip()
    {
        _stripRun?.Cancel();
        if (Draw is not { } draw || Problem.Length > 0 || !_open) return;
        var run = _stripRun = new CancellationTokenSource();
        try
        {
            await Task.Delay(Rest, run.Token);
            string a = A.Equation, b = B.Equation;
            foreach (var f in Strip)
            {
                var picture = await draw(EquationMorph.Synthesize(a, b, f.T), run.Token);
                if (run.IsCancellationRequested) return;
                f.Picture = picture;
            }
        }
        catch (OperationCanceledException) { }
    }

    // ── output ────────────────────────────────────────────────────────────

    private int _frames = 60;
    public int FrameCount
    {
        get => _frames;
        set
        {
            this.RaiseAndSetIfChanged(ref _frames, Math.Clamp(value, 2, 100000));
            this.RaisePropertyChanged(nameof(Length));
        }
    }

    /// <summary>How long the video plays.</summary>
    public string Length
    {
        get
        {
            int fps = OutputProfileStore.Current.OutputFps;
            double s = (double)_frames / fps;
            return string.Create(CultureInfo.InvariantCulture, $"≈ {(int)(s / 60)}:{s % 60:00.0} at {fps} fps");
        }
    }

    private string? _folder;
    /// <summary>The folder of the Output profile until another one is chosen here.</summary>
    public string Folder
    {
        get => _folder ?? OutputProfileStore.Current.ResolveOutputFolder();
        set
        {
            if (value == Folder) return;
            _folder = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            this.RaisePropertyChanged();
        }
    }

    private void OnProfile() => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        this.RaisePropertyChanged(nameof(Length));
        this.RaisePropertyChanged(nameof(Folder));
    });

    public ReactiveCommand<Unit, Unit> StartCommand { get; }
    /// <summary>Ends the export; the frames drawn so far are written.</summary>
    public ReactiveCommand<Unit, Unit> StopCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseCommand { get; }
    public ReactiveCommand<Unit, Unit> CopyCommand { get; }

    private bool _running;
    public bool Running { get => _running; private set => this.RaiseAndSetIfChanged(ref _running, value); }

    private double _progress;
    /// <summary>0 to 1.</summary>
    public double Progress { get => _progress; private set => this.RaiseAndSetIfChanged(ref _progress, value); }

    private string _status = "";
    public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }

    private bool _warns;
    public bool StatusIsWarning { get => _warns; private set => this.RaiseAndSetIfChanged(ref _warns, value); }

    private void Tell(string text, bool warning = false) => (StatusIsWarning, Status) = (warning, text);

    private async Task StartAsync()
    {
        if (Export is not { } export) return;
        int frames = _frames;
        _stop = new CancellationTokenSource();
        _abandon = new CancellationTokenSource();
        Running = true;
        Progress = 0;
        Tell($"Drawing frame 1 of {frames}…");
        try
        {
            var progress = new Progress<(int Frame, double Encoded)>(p =>
            {
                if (!Running || _stop is { IsCancellationRequested: true }) return;
                // Encoding is quick beside the drawing.
                Progress = p.Encoded > 0 ? 0.95 + 0.05 * p.Encoded : 0.95 * p.Frame / frames;
                Status = p.Frame < frames ? $"Drawing frame {p.Frame + 1} of {frames}…" : "Writing the output…";
            });
            var (ok, says) = await export(new MorphExport(A.Equation, B.Equation, frames, OutputProfileStore.Current.Clone(), Folder), progress, _stop.Token, _abandon.Token);
            Progress = ok ? 1 : 0;
            Tell(says, warning: !ok);
        }
        catch (Exception ex) { Tell(ex.Message, warning: true); }
        finally
        {
            Running = false;
            _stop.Dispose();
            _abandon.Dispose();
            _stop = _abandon = null;
        }
    }

    private async Task CopyAsync()
    {
        if (CopyCommandLine is { } copy) Tell(await copy(EquationMorph.Synthesize(A.Equation, B.Equation, _t), _t), warning: true);
    }

    /// <summary>The panel has closed: the live render gets its equation back and an export ends.</summary>
    public void Closed()
    {
        if (!_open) return;
        _open = false;
        OutputProfileStore.Changed -= OnProfile;
        _stripRun?.Cancel();
        _abandon?.Cancel();
        ShowOnRender = false;
        HasClosed?.Invoke();
    }
}
