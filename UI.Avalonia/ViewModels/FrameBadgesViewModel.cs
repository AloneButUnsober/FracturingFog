// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// FrameBadgesViewModel.cs (#2272) — the live side of FrameBadges: the badges of the last finished frame, and
// which of them the user wants in the status bar (saved in status-badges.json).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;

using FracturingFog.Models;
using FracturingFog.Render;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class FrameBadgesViewModel : ViewModelBase, IDisposable
{
    private readonly CompositeDisposable _subs = new();
    private readonly StatusBadgePrefs _prefs = StatusBadgePrefsStore.Load();
    private readonly UserSystemBadgesViewModel? _physics;
    private RenderFrameInfo? _frame;
    private IReadOnlyList<FrameBadge> _badges = Array.Empty<FrameBadge>();

    /// <param name="host">The live host, or null (tests: call <see cref="Update"/>).</param>
    /// <param name="physics">The live User System's badges (#2258).</param>
    public FrameBadgesViewModel(IFractalRenderHost? host, UserSystemBadgesViewModel? physics = null)
    {
        _physics = physics;
        if (physics != null)
        {
            physics.PropertyChanged += OnPhysics;
            _subs.Add(Disposable.Create(() => physics.PropertyChanged -= OnPhysics));
        }
        if (host == null) return;
        _subs.Add(Observable.FromEventPattern<RenderFrameInfo>(h => host.FrameCompleted += h, h => host.FrameCompleted -= h)
            .Sample(TimeSpan.FromMilliseconds(100))
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(e => Update(e.EventArgs)));
    }

    // Its Raise() goes through every property; one is enough.
    private void OnPhysics(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UserSystemBadgesViewModel.HasBudget) && _frame is { } f && IsSystem(f.FractalType)) Update(f);
    }

    private static bool IsSystem(FractalType t) => t is FractalType.UserSystemBasins or FractalType.UserSystemVolume;

    /// <summary>The last frame's badges, in order, shown or not.</summary>
    public IReadOnlyList<FrameBadge> Badges
    {
        get => _badges;
        private set
        {
            if (_badges.SequenceEqual(value)) return;
            this.RaiseAndSetIfChanged(ref _badges, value);
        }
    }

    public void Update(RenderFrameInfo f)
    {
        _frame = f;
        Badges = FrameBadges.Of(f, _physics);
    }

    public bool InBar(FrameBadge b) => FrameBadges.InBar(b, _prefs);

    /// <summary>The choice for a kind of badge (its default until the user changes it).</summary>
    public bool IsShown(FrameBadgeKind k) => _prefs.Shown.TryGetValue(k.Id, out bool on) ? on : k.ShownByDefault;

    public void SetShown(FrameBadgeKind k, bool on)
    {
        if (IsShown(k) == on) return;
        _prefs.Shown[k.Id] = on;
        StatusBadgePrefsStore.Save(_prefs);
        this.RaisePropertyChanged(nameof(Badges));
    }

    /// <summary>#2472: the status line and the badges also lie on the render window's picture.</summary>
    public bool OnPicture
    {
        get => _prefs.OnPicture;
        set
        {
            if (_prefs.OnPicture == value) return;
            _prefs.OnPicture = value;
            StatusBadgePrefsStore.Save(_prefs);
            this.RaisePropertyChanged();
        }
    }

    public void Dispose() => _subs.Dispose();
}
