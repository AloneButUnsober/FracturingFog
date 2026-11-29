// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2068: a segmented choice (board 12 / 13: Space, Curve, Transfer, 2D
// background mode) for any list of options. Generates one RadioButton.seg per
// item and keeps SelectedItem in step both ways, so it binds to the same
// ItemsSource / SelectedItem pairs the editor's combo boxes used. When the
// labels do not fit the width (a narrow panel, board 13 compact) it shows a
// combo box with the same items instead.

using System.Collections;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Segmented single choice (#2068).</summary>
public sealed class SegChoice : UserControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<SegChoice, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<object?> SelectedItemProperty =
        AvaloniaProperty.Register<SegChoice, object?>(nameof(SelectedItem), defaultBindingMode: BindingMode.TwoWay);

    public IEnumerable? ItemsSource { get => GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }

    public object? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }

    private readonly UniformGrid _grid = new() { Rows = 1 };
    private readonly Border _bar;
    private readonly ComboBox _combo = new() { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
    private readonly List<(RadioButton Button, object Item)> _buttons = new();
    private readonly string _group = "seg" + System.Guid.NewGuid().ToString("N");
    private bool _sync;

    public SegChoice()
    {
        // Its own .ffr scope: the seg styles are ".ffr RadioButton.seg", and the
        // editor re-parents this control between layouts (#2068).
        Classes.Add("ffr");
        _bar = new Border { Classes = { "segbar" }, Child = _grid };
        Content = new Panel { Children = { _bar, _combo } };
        HorizontalAlignment = HorizontalAlignment.Stretch;
        _combo.SelectionChanged += (_, _) =>
        {
            if (_sync || _combo.SelectedItem == null) return;
            SelectedItem = _combo.SelectedItem;
        };
        SizeChanged += (_, e) => Fit(e.NewSize.Width);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty) Rebuild();
        else if (change.Property == SelectedItemProperty) SyncChecks();
    }

    private void Rebuild()
    {
        _grid.Children.Clear();
        _buttons.Clear();
        if (ItemsSource == null) return;
        foreach (var item in ItemsSource)
        {
            if (item == null) continue;
            var rb = new RadioButton
            {
                Content = item.ToString(), GroupName = _group, Classes = { "seg" },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var captured = item;
            rb.IsCheckedChanged += (_, _) =>
            {
                if (_sync || rb.IsChecked != true) return;
                SelectedItem = captured;
            };
            _buttons.Add((rb, item));
            _grid.Children.Add(rb);
        }
        _grid.Columns = System.Math.Max(1, _buttons.Count);
        var items = new List<object>();
        foreach (var (_, item) in _buttons) items.Add(item);
        _combo.ItemsSource = items;
        SyncChecks();
        Fit(Bounds.Width);
    }

    // Segments when every label fits (about 7 px a character + padding), else a combo.
    private void Fit(double width)
    {
        if (width <= 0) return;
        int longest = 0;
        foreach (var (_, item) in _buttons) longest = System.Math.Max(longest, item.ToString()?.Length ?? 0);
        bool fits = _buttons.Count == 0 || width / _buttons.Count >= longest * 7.2 + 18;
        _bar.IsVisible = fits;
        _combo.IsVisible = !fits;
    }

    private void SyncChecks()
    {
        _sync = true;
        try
        {
            foreach (var (b, item) in _buttons) b.IsChecked = Equals(item, SelectedItem);
            _combo.SelectedItem = SelectedItem;
        }
        finally { _sync = false; }
    }
}
