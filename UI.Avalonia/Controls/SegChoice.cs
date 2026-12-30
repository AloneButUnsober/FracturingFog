// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2068: a segmented choice (board 12 / 13: Space, Curve, Transfer, 2D
// background mode) for any list of options. Generates one RadioButton.seg per
// item and keeps SelectedItem in step both ways, so it binds to the same
// ItemsSource / SelectedItem pairs the editor's combo boxes used. When the
// labels do not fit the width (a narrow panel, board 13 compact) the segments
// go on in a further row (#2460; before that a combo box took their place).

using System.Collections;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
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

    /// <summary>#2069: fixed options as "A|B|C" (XAML has no inline string arrays).</summary>
    public static readonly StyledProperty<string?> ItemsTextProperty =
        AvaloniaProperty.Register<SegChoice, string?>(nameof(ItemsText));

    public string? ItemsText { get => GetValue(ItemsTextProperty); set => SetValue(ItemsTextProperty, value); }

    /// <summary>#2069: the selected position (for view models that store an index).</summary>
    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<SegChoice, int>(nameof(SelectedIndex), -1, defaultBindingMode: BindingMode.TwoWay);

    public int SelectedIndex { get => GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }

    private readonly FlexPanel _row = new() { Wrap = FlexWrap.Wrap, RowSpacing = 2 };
    private readonly List<(RadioButton Button, object Item)> _buttons = new();
    private readonly string _group = "seg" + System.Guid.NewGuid().ToString("N");
    private bool _sync;

    public SegChoice()
    {
        // Its own .ffr scope: the seg styles are ".ffr RadioButton.seg", and the
        // editor re-parents this control between layouts (#2068).
        Classes.Add("ffr");
        Content = new Border { Classes = { "segbar" }, Child = _row };
        HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    // The bar's padding and border, both sides, and a pixel for rounding.
    private const double Edge = 9;

    // Every segment starts at the width of the longest label and takes its share of the rest,
    // so a row that fits looks evenly divided. Where only the labels' own widths fit, those are used
    // (#2508): uneven, but still one row.
    protected override Size MeasureOverride(Size availableSize)
    {
        double widest = 0, all = 0;
        foreach (var (b, _) in _buttons)
        {
            b.Measure(Size.Infinity);
            widest = System.Math.Max(widest, b.DesiredSize.Width);
            all += b.DesiredSize.Width;
        }
        double room = availableSize.Width - Edge;
        bool own = widest * _buttons.Count > room && all <= room;
        foreach (var (b, _) in _buttons) Flex.SetBasis(b, new FlexBasis(own ? b.DesiredSize.Width : widest));
        return base.MeasureOverride(availableSize);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsTextProperty) ItemsSource = ItemsText?.Split('|');
        else if (change.Property == ItemsSourceProperty) Rebuild();
        else if (change.Property == SelectedItemProperty)
        {
            SyncChecks();
            int i = _buttons.FindIndex(b => Equals(b.Item, SelectedItem));
            if (i >= 0 && SelectedIndex != i) SelectedIndex = i;
        }
        else if (change.Property == SelectedIndexProperty)
        {
            int i = SelectedIndex;
            if (i >= 0 && i < _buttons.Count && !Equals(_buttons[i].Item, SelectedItem)) SelectedItem = _buttons[i].Item;
        }
    }

    private void Rebuild()
    {
        _row.Children.Clear();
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
            Flex.SetGrow(rb, 1);
            _buttons.Add((rb, item));
            _row.Children.Add(rb);
        }
        if (SelectedItem == null && SelectedIndex >= 0 && SelectedIndex < _buttons.Count) SelectedItem = _buttons[SelectedIndex].Item;
        SyncChecks();
    }

    private void SyncChecks()
    {
        _sync = true;
        try
        {
            foreach (var (b, item) in _buttons) b.IsChecked = Equals(item, SelectedItem);
        }
        finally { _sync = false; }
    }
}
