// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// TrustOverlayViewModel.cs (#2265): the trust overlay's settings (Control Center, Windows) and what it marked on
// the shown frame. The settings live on the render host and start off in every session.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reactive.Linq;

using Avalonia.Media;

using FracturingFog.Render;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class TrustOverlayViewModel : ReactiveObject
{
    private readonly IFractalRenderHost _host;
    private string _driftText = "";
    private string? _driftError;

    public TrustOverlayViewModel(IFractalRenderHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        // Every repaint can change the counts, also one that only changed these settings.
        Observable.FromEventPattern(h => host.FrameBufferChanged += h, h => host.FrameBufferChanged -= h)
            .Sample(TimeSpan.FromMilliseconds(150))
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => this.RaisePropertyChanged(nameof(Summary)));
    }

    private TrustOverlaySettings Settings
    {
        get => _host.TrustOverlay;
        set
        {
            if (value == _host.TrustOverlay) return;
            _host.TrustOverlay = value;
            this.RaisePropertyChanged(string.Empty);
        }
    }

    public IReadOnlyList<string> Styles { get; } = new[] { "Off", "Desaturate", "Hatch", "Marker colour" };

    /// <summary>In <see cref="TrustOverlayStyle"/>'s order.</summary>
    public int StyleIndex
    {
        get => (int)Settings.Style;
        set { if (value >= 0 && value < Styles.Count) Settings = Settings with { Style = (TrustOverlayStyle)value }; }
    }

    public bool IsOn => Settings.Style != TrustOverlayStyle.Off;
    public bool UsesColour => Settings.Style is TrustOverlayStyle.Hatch or TrustOverlayStyle.Marker;

    public bool Undecided { get => Has(TrustDoubt.Undecided); set => Set(TrustDoubt.Undecided, value); }
    public bool Stopped { get => Has(TrustDoubt.Stopped); set => Set(TrustDoubt.Stopped, value); }
    public bool Drift { get => Has(TrustDoubt.Drift); set => Set(TrustDoubt.Drift, value); }
    public bool AtCap { get => Has(TrustDoubt.AtCap); set => Set(TrustDoubt.AtCap, value); }
    public bool Frame { get => Has(TrustDoubt.Frame); set => Set(TrustDoubt.Frame, value); }

    private bool Has(TrustDoubt d) => (Settings.Doubts & d) != 0;
    private void Set(TrustDoubt d, bool on) => Settings = Settings with { Doubts = on ? Settings.Doubts | d : Settings.Doubts & ~d };

    /// <summary>The drift limit as typed; empty = automatic.</summary>
    public string DriftLimitText
    {
        get => _driftText;
        set
        {
            _driftText = value ?? "";
            string t = _driftText.Trim();
            double limit = 0;
            bool ok = t.Length == 0 || (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out limit) && limit > 0 && double.IsFinite(limit));
            _driftError = ok ? null : "A drift limit is a number above 0, such as 1e-6. Leave it empty for automatic.";
            if (ok) Settings = Settings with { DriftLimit = limit };
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(DriftError));
        }
    }

    public string? DriftError => _driftError;

    public Color Colour
    {
        get => Color.FromUInt32(0xFF000000u | Settings.Rgb);
        set => Settings = Settings with { Rgb = value.ToUInt32() & 0xFFFFFF };
    }

    /// <summary>Saved pictures, posters, window recordings and the Command panel's command carry the marks too.</summary>
    public bool InExports { get => Settings.InExports; set => Settings = Settings with { InExports = value }; }

    public string Summary => !IsOn ? "" : _host.LastTrustOverlay?.Summary() ?? "";
}
