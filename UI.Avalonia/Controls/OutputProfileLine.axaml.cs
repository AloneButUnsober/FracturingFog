// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Controls/OutputProfileLine.axaml.cs
//
// #2081 — the compact Output profile line used by Slideshow, Video Zoom, the
// Scene editor's export block and Control Center ▸ Capture ▸ Quick Record.
// Self-contained: it reads / writes OutputProfileStore and opens the editor
// itself, so a host only drops it in (the code-built Video Zoom dialog too).

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.Controls;

public sealed partial class OutputProfileLine : UserControl
{
    /// <summary>Show "Record this run" (Video Zoom, slideshows). Quick Record and
    /// Scene export always write a file, so they leave it off.</summary>
    public static readonly StyledProperty<bool> ShowRecordProperty =
        AvaloniaProperty.Register<OutputProfileLine, bool>(nameof(ShowRecord));

    /// <summary>The host encodes offline (image slideshow recording, Scene
    /// export): show a yellow note when the profile's format falls back to H.264.</summary>
    public static readonly StyledProperty<bool> OfflineEncodeProperty =
        AvaloniaProperty.Register<OutputProfileLine, bool>(nameof(OfflineEncode));

    public bool ShowRecord
    {
        get => GetValue(ShowRecordProperty);
        set => SetValue(ShowRecordProperty, value);
    }

    public bool OfflineEncode
    {
        get => GetValue(OfflineEncodeProperty);
        set => SetValue(OfflineEncodeProperty, value);
    }

    private readonly OutputProfileLineModel _model = new();

    public OutputProfileLine()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<StackPanel>("Root")!.DataContext = _model;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowRecordProperty) _model.ShowRecord = ShowRecord;
        else if (change.Property == OfflineEncodeProperty) _model.OfflineEncode = OfflineEncode;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        OutputProfileStore.Changed += OnStoreChanged;
        _model.Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        OutputProfileStore.Changed -= OnStoreChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnStoreChanged()
    {
        if (Dispatcher.UIThread.CheckAccess()) _model.Refresh();
        else Dispatcher.UIThread.Post(_model.Refresh);
    }

    private async void OnEditClick(object? sender, RoutedEventArgs e)
    {
        try { await OpenEditorAsync(TopLevel.GetTopLevel(this) as Window); }
        catch (Exception ex) { Console.Error.WriteLine($"[OutputProfileLine] editor failed: {ex.Message}"); }
    }

    /// <summary>Open the Output profile editor as a modal over <paramref name="owner"/>.</summary>
    public static System.Threading.Tasks.Task OpenEditorAsync(Window? owner)
        => WindowService.ShowPanelDialogAsync(
            new OutputProfileEditorView { DataContext = new OutputProfileEditorViewModel() },
            new PanelHostOptions(
                "Output Profile",
                Width: 560, MinWidth: 460,
                StartupLocation: WindowStartupLocation.CenterOwner,
                Background: new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1C))),
            owner ?? WindowService.ActiveMainWindow);
}

/// <summary>Model behind <see cref="OutputProfileLine"/>: the active profile's
/// name, summary and Record switch, read from <see cref="OutputProfileStore"/>.</summary>
public sealed class OutputProfileLineModel : ViewModelBase
{
    private bool _showRecord;
    private bool _offlineEncode;

    /// <summary>Filled before the first binding and kept in place afterwards:
    /// a ComboBox bound to an empty (or replaced) ItemsSource drops its
    /// SelectedItem and showed a blank profile name.</summary>
    public ObservableCollection<string> Names { get; } = new(OutputProfileStore.Names);

    /// <summary>The active profile; setting it switches the shared profile.</summary>
    public string? SelectedName
    {
        get => OutputProfileStore.Current.Name;
        set
        {
            if (string.IsNullOrEmpty(value)) return;   // ItemsSource refresh
            OutputProfileStore.Select(value);           // raises Changed → Refresh
        }
    }

    public string Summary => OutputProfileStore.Current.Summary;

    public bool Record
    {
        get => OutputProfileStore.Current.Record;
        set
        {
            var p = OutputProfileStore.Current;
            if (p.Record == value) return;
            p.Record = value;
            OutputProfileStore.Save();
        }
    }

    public bool ShowRecord
    {
        get => _showRecord;
        set => this.RaiseAndSetIfChanged(ref _showRecord, value);
    }

    public bool OfflineEncode
    {
        get => _offlineEncode;
        set
        {
            this.RaiseAndSetIfChanged(ref _offlineEncode, value);
            this.RaisePropertyChanged(nameof(FallbackNote));
            this.RaisePropertyChanged(nameof(HasFallbackNote));
        }
    }

    public bool HasFallbackNote => _offlineEncode && !OutputProfileStore.Current.IsOfflineEncodeExact;

    public string FallbackNote => HasFallbackNote
        ? $"{OutputProfile.FormatLabel(OutputProfileStore.Current.Format)} can't be written here: this saves high-quality H.264 MP4 instead."
        : "";

    /// <summary>Re-read the store (after any save / switch).</summary>
    public void Refresh()
    {
        SyncNames(OutputProfileStore.Names);
        foreach (var n in new[]
        {
            nameof(SelectedName), nameof(Summary), nameof(Record), nameof(FallbackNote), nameof(HasFallbackNote),
        })
            this.RaisePropertyChanged(n);
    }

    private void SyncNames(IReadOnlyList<string> names)
    {
        if (Names.SequenceEqual(names)) return;
        for (int i = Names.Count - 1; i >= 0; i--)
            if (!names.Contains(Names[i])) Names.RemoveAt(i);
        for (int i = 0; i < names.Count; i++)
        {
            int at = Names.IndexOf(names[i]);
            if (at < 0) Names.Insert(i, names[i]);
            else if (at != i) Names.Move(at, i);
        }
    }
}
