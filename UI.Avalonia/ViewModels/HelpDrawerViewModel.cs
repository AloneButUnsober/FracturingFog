// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/HelpDrawerViewModel.cs
//
// #2093 (help uplift H4) — the help drawer beside a form: the Help Centre's
// page view in compact form. It loads the whole guide and scrolls to the
// section (so the guide's links work), with a facts block for the control
// (name, range / default, batch flag, shortcut), Open full guide / Open in
// Help Centre, ‹ › through what it has shown, and Pin: while pinned it
// follows focus as you tab through the form's controls.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Linq;

using FracturingFog.Help;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One thing the drawer showed.</summary>
public sealed record HelpDrawerEntry(HelpTarget Target, string Label, IReadOnlyList<HelpFact> Facts);

public sealed class HelpDrawerViewModel : ViewModelBase
{
    private readonly List<HelpDrawerEntry> _history = new();
    private int _at = -1;

    public HelpDrawerViewModel(HelpDrawerEntry first)
    {
        Content = new HelpViewerViewModel(first.Target.DocId, first.Target.Anchor, first.Label, HelpCentreViewModel.CorpusText);
        var canBack = this.WhenAnyValue(x => x.CanGoBack);
        var canForward = this.WhenAnyValue(x => x.CanGoForward);
        BackCommand = ReactiveCommand.Create(() => Step(-1), canBack);
        ForwardCommand = ReactiveCommand.Create(() => Step(+1), canForward);
        PinCommand = ReactiveCommand.Create(() => { IsPinned = !IsPinned; });
        OpenFullGuideCommand = ReactiveCommand.Create(() => OpenInCentreRequested?.Invoke(Current.Target.DocId, null));
        OpenInCentreCommand = ReactiveCommand.Create(() => OpenInCentreRequested?.Invoke(Current.Target.DocId, Current.Target.Anchor));
        CloseCommand = ReactiveCommand.Create(() => CloseRequested?.Invoke());
        Show(first);
    }

    public HelpViewerViewModel Content { get; }

    public HelpDrawerEntry Current => _history[_at];

    /// <summary>Shows an entry as a new step (drops any forward steps). The
    /// same place twice in a row is one step.</summary>
    public void Show(HelpDrawerEntry entry)
    {
        if (_at >= 0 && Same(_history[_at], entry))
        {
            _history[_at] = entry;
            Apply();
            return;
        }
        if (_at < _history.Count - 1) _history.RemoveRange(_at + 1, _history.Count - _at - 1);
        _history.Add(entry);
        _at = _history.Count - 1;
        Apply();
    }

    private static bool Same(HelpDrawerEntry a, HelpDrawerEntry b)
        => string.Equals(a.Target.DocId, b.Target.DocId, StringComparison.OrdinalIgnoreCase)
           && string.Equals(a.Target.Anchor, b.Target.Anchor, StringComparison.OrdinalIgnoreCase)
           && a.Label == b.Label;

    private void Step(int d)
    {
        int to = Math.Clamp(_at + d, 0, _history.Count - 1);
        if (to == _at) return;
        _at = to;
        Apply();
    }

    private void Apply()
    {
        var e = Current;
        Title = e.Label;
        Breadcrumb = e.Target.SectionTitle != null && e.Target.SectionTitle != e.Label
            ? e.Target.DocTitle + " › " + e.Target.SectionTitle
            : e.Target.DocTitle;
        Facts.Clear();
        foreach (var f in e.Facts) Facts.Add(f);
        this.RaisePropertyChanged(nameof(HasFacts));
        CanGoBack = _at > 0;
        CanGoForward = _at < _history.Count - 1;
        Content.Navigate(e.Target.DocId, e.Target.Anchor, e.Label);
    }

    private string _title = string.Empty;
    public string Title { get => _title; private set => this.RaiseAndSetIfChanged(ref _title, value); }

    private string _breadcrumb = string.Empty;
    public string Breadcrumb { get => _breadcrumb; private set => this.RaiseAndSetIfChanged(ref _breadcrumb, value); }

    public ObservableCollection<HelpFact> Facts { get; } = new();
    public bool HasFacts => Facts.Count > 0;

    private bool _canGoBack;
    public bool CanGoBack { get => _canGoBack; private set => this.RaiseAndSetIfChanged(ref _canGoBack, value); }

    private bool _canGoForward;
    public bool CanGoForward { get => _canGoForward; private set => this.RaiseAndSetIfChanged(ref _canGoForward, value); }

    private bool _isPinned;
    /// <summary>While pinned the drawer follows focus in its form.</summary>
    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            this.RaiseAndSetIfChanged(ref _isPinned, value);
            this.RaisePropertyChanged(nameof(PinLabel));
        }
    }

    public string PinLabel => IsPinned ? "Pinned" : "Pin";

    public ReactiveCommand<Unit, Unit> BackCommand { get; }
    public ReactiveCommand<Unit, Unit> ForwardCommand { get; }
    public ReactiveCommand<Unit, Unit> PinCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenFullGuideCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenInCentreCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }

    /// <summary>(docId, anchor) to open in the Help Centre.</summary>
    public event Action<string, string?>? OpenInCentreRequested;
    public event Action? CloseRequested;
}
