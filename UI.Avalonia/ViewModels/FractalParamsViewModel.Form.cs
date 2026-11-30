// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2072: the shared frame every Params form sits in. Header (type name, family
// colour, Preset ▾, reset, ⋯ copy / paste / open as panel), the Rendering and
// Audio tabs, and the footer: how many family settings differ from their
// defaults and the matching `--param Key=Value` line. The footer only reads the
// region snapshot (RegionFractalParams) the batch CLI already accepts, through
// host-supplied delegates, because the snapshot lives in Engine.

using System;
using System.Collections.Generic;
using System.Linq;

using global::Avalonia.Media;
using global::Avalonia.Threading;

using FracturingFog;
using FracturingFog.Cli;
using FracturingFog.Models;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class FractalParamsViewModel
{
    /// <summary>The live family settings as <c>Key=Value</c> pairs (the region
    /// snapshot). Set by the host; null leaves the footer empty.</summary>
    public static Func<FractalType, FractalParameters, IReadOnlyList<KeyValuePair<string, string>>>? FamilyParamsSerializer { get; set; }

    /// <summary>Apply <c>Key=Value</c> pairs to the parameters; returns an error
    /// message or null. Set by the host.</summary>
    public static Func<FractalType, FractalParameters, IReadOnlyList<KeyValuePair<string, string>>, string?>? FamilyParamsApplier { get; set; }

    /// <summary>Reset the family's settings to their defaults. Set by the host.</summary>
    public static Action<FractalType, FractalParameters>? FamilyParamsResetter { get; set; }

    public ParamsTemplate Template => ParamsFormRegistry.TemplateFor(FractalType);
    public string TypeLabel => FractalTypeCatalog.LabelOf(FractalType);
    public string FamilyLabel => ParamsFormRegistry.LabelOf(Template);
    public IBrush FamilyBrush => new SolidColorBrush(Color.Parse(ParamsFormRegistry.ColourOf(Template)));

    /// <summary>The window title: "Params — Julia".</summary>
    public string FormTitle => "Params — " + TypeLabel;

    /// <summary>The Rendering tab holds rows several templates share (adaptive
    /// AA, interior alpha, march relaxation, mesh export).</summary>
    public bool HasRenderingTab => IsAdaptiveAa2D || IsInteriorAlphaApplicable
        || UsesMarchRelaxation || IsRaymarch3DAdaptiveAa || CanExportMesh;

    // ── Preset ▾ ──────────────────────────────────────────────────────────

    /// <summary>The named presets of this type (IFS, L-System, attractor, flame,
    /// Indra's Pearls, Kleinian); empty for types without presets.</summary>
    public IReadOnlyList<string> HeaderPresets => FractalType switch
    {
        FractalType.IFS => IfsPresets,
        FractalType.LSystem => LSystemPresets,
        FractalType.StrangeAttractor => AttractorPresets,
        FractalType.Flame => FlamePresets,
        FractalType.IndrasPearls => IndrasPresets,
        FractalType.Kleinian => KleinianPresets.Cast<object>().Select(o => o.ToString()!).ToList(),
        _ => Array.Empty<string>(),
    };

    public bool HasHeaderPresets => HeaderPresets.Count > 0;

    /// <summary>Pick a header preset; routes to the type's own preset property,
    /// so the form's preset row and the header stay one setting.</summary>
    public void ApplyHeaderPreset(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        switch (FractalType)
        {
            case FractalType.IFS: IfsPresetName = name; break;
            case FractalType.LSystem: LSystemPresetName = name; break;
            case FractalType.StrangeAttractor: AttractorPresetName = name; break;
            case FractalType.Flame: FlamePresetName = name; break;
            case FractalType.IndrasPearls: SelectedIndrasPreset = name; break;
            case FractalType.Kleinian:
                if (Enum.TryParse<KleinianPreset>(name, out var k)) KleinianPreset = k;
                break;
        }
    }

    // ── Reset (two clicks) ─────────────────────────────────────────────────

    private bool _formResetArmed;
    private DispatcherTimer? _formResetDisarm;

    public bool FormResetArmed
    {
        get => _formResetArmed;
        private set
        {
            this.RaiseAndSetIfChanged(ref _formResetArmed, value);
            this.RaisePropertyChanged(nameof(FormResetTip));
        }
    }

    public string FormResetTip => _formResetArmed
        ? "Click again to reset every " + TypeLabel + " setting to its default"
        : "Reset this fractal's settings to their defaults (asks once)";

    /// <summary>First call arms, second resets. Returns true when it reset.</summary>
    public bool ResetForm()
    {
        if (!_formResetArmed)
        {
            FormResetArmed = true;
            try
            {
                _formResetDisarm?.Stop();
                _formResetDisarm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                _formResetDisarm.Tick += (_, _) => { _formResetDisarm?.Stop(); FormResetArmed = false; };
                _formResetDisarm.Start();
            }
            catch (InvalidOperationException) { /* no dispatcher (tests) */ }
            return false;
        }
        _formResetDisarm?.Stop();
        FormResetArmed = false;
        if (FamilyParamsResetter == null) return false;
        FamilyParamsResetter(FractalType, _p);
        AfterExternalEdit();
        return true;
    }

    // ── Copy / paste settings ──────────────────────────────────────────────

    /// <summary>All of this type's settings, one <c>Key=Value</c> per line.</summary>
    public string CopySettingsText()
        => string.Join(Environment.NewLine, Snapshot(_p).Select(kv => kv.Key + "=" + kv.Value));

    /// <summary>Apply settings text: <c>Key=Value</c> lines, or a pasted
    /// <c>--param Key=Value …</c> line. Returns an error message, or null.</summary>
    public string? PasteSettings(string? text)
    {
        var pairs = ParseSettings(text);
        if (pairs.Count == 0) return "Nothing to paste: expected Key=Value lines or --param Key=Value.";
        if (FamilyParamsApplier == null) return "Paste is not available here.";
        string? err = FamilyParamsApplier(FractalType, _p, pairs);
        if (err != null) return err;
        AfterExternalEdit();
        return null;
    }

    /// <summary>Parse <c>Key=Value</c> lines or <c>--param</c> tokens (quoted
    /// with ' or ") into pairs.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ParseSettings(string? text)
    {
        var list = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        IEnumerable<string> items = text.Contains("--param", StringComparison.Ordinal)
            ? AfterParamFlags(Tokenise(text).ToList())
            : text.Split('\n').Select(l => l.Trim());
        foreach (var raw in items)
        {
            int eq = raw.IndexOf('=');
            if (eq <= 0) continue;
            string key = raw[..eq].Trim();
            if (key.Length == 0 || key.Any(char.IsWhiteSpace)) continue;
            list.Add(new KeyValuePair<string, string>(key, raw[(eq + 1)..].TrimEnd('\r')));
        }
        return list;
    }

    private static IEnumerable<string> AfterParamFlags(List<string> tokens)
    {
        for (int i = 0; i + 1 < tokens.Count; i++)
            if (tokens[i] == "--param") yield return tokens[++i];
    }

    // Shell-ish split: whitespace separates, '…' and "…" group (no escapes
    // except a doubled quote inside single quotes, as PowerShell writes it).
    private static IEnumerable<string> Tokenise(string s)
    {
        var cur = new System.Text.StringBuilder();
        bool any = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\'' || c == '"')
            {
                any = true;
                int j = i + 1;
                while (j < s.Length)
                {
                    if (s[j] == c)
                    {
                        if (c == '\'' && j + 1 < s.Length && s[j + 1] == '\'') { cur.Append('\''); j += 2; continue; }
                        break;
                    }
                    cur.Append(s[j++]);
                }
                i = j;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (any) { yield return cur.ToString(); cur.Clear(); any = false; }
            }
            else { cur.Append(c); any = true; }
        }
        if (any) yield return cur.ToString();
    }

    /// <summary>Raised by ⋯ ▸ Open as panel: the host opens this type's form in
    /// its own window that stays when the toolbar type changes.</summary>
    public event EventHandler? OpenAsPanelRequested;

    public void RequestOpenAsPanel() => OpenAsPanelRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>True for a form opened with ⋯ ▸ Open as panel.</summary>
    public bool IsPinnedPanel { get; set; }

    private void AfterExternalEdit()
    {
        Refresh();
        RefreshFooter();
        ParamChanged?.Invoke();
    }

    // ── Footer ─────────────────────────────────────────────────────────────

    private IReadOnlyList<KeyValuePair<string, string>> _changed = Array.Empty<KeyValuePair<string, string>>();
    private IReadOnlyList<KeyValuePair<string, string>>? _defaults;
    private DispatcherTimer? _footerTimer;

    /// <summary>The family settings that differ from a fresh default, as the
    /// <c>--param</c> pairs that reproduce them.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> ChangedParams => _changed;

    public int ChangedCount => _changed.Count;
    public string ChangedText => _changed.Count switch
    {
        0 => "No changes",
        1 => "1 changed",
        int n => n + " changed",
    };

    /// <summary>The <c>--param Key=Value</c> line for the changed keys, quoted
    /// for PowerShell (the Command builder's default shell).</summary>
    public string ParamLine => string.Join(" ",
        _changed.Select(kv => "--param " + ShellQuoting.Quote(kv.Key + "=" + kv.Value, CommandShell.PowerShell)));

    public bool HasParamLine => _changed.Count > 0 && FamilyParamsSerializer != null;

    /// <summary>Recompute the changed keys now (the view calls this on open; edits
    /// schedule it a moment after the last change).</summary>
    public void RefreshFooter()
    {
        _defaults ??= Snapshot(new FractalParameters());
        _changed = Diff(Snapshot(_p), _defaults);
        this.RaisePropertyChanged(nameof(ChangedParams));
        this.RaisePropertyChanged(nameof(ChangedCount));
        this.RaisePropertyChanged(nameof(ChangedText));
        this.RaisePropertyChanged(nameof(ParamLine));
        this.RaisePropertyChanged(nameof(HasParamLine));
    }

    /// <summary>The pairs of <paramref name="live"/> whose key is missing from, or
    /// has another value in, <paramref name="defaults"/>.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Diff(
        IReadOnlyList<KeyValuePair<string, string>> live, IReadOnlyList<KeyValuePair<string, string>> defaults)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in defaults) d[kv.Key] = kv.Value;
        return live.Where(kv => !d.TryGetValue(kv.Key, out var v) || !string.Equals(v, kv.Value, StringComparison.Ordinal)).ToList();
    }

    private IReadOnlyList<KeyValuePair<string, string>> Snapshot(FractalParameters p)
    {
        try { return FamilyParamsSerializer?.Invoke(FractalType, p) ?? Array.Empty<KeyValuePair<string, string>>(); }
        catch { return Array.Empty<KeyValuePair<string, string>>(); }
    }

    /// <summary>Set by the view while a form is shown, so only the visible
    /// Params window pays for the footer.</summary>
    public bool FooterWanted { get; set; }

    // Called from Fire(): coalesce a burst of edits (a slider drag) into one
    // footer refresh 300 ms after the last one.
    private void ScheduleFooter()
    {
        if (!FooterWanted) return;
        try
        {
            _footerTimer ??= NewFooterTimer();
            _footerTimer.Stop();
            _footerTimer.Start();
        }
        catch (InvalidOperationException) { RefreshFooter(); }
    }

    private DispatcherTimer NewFooterTimer()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        t.Tick += (_, _) => { t.Stop(); RefreshFooter(); };
        return t;
    }
}
