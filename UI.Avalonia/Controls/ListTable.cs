// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Controls/ListTable.cs
// #2508 (F-U) — the read-only table of the app: Avalonia's TableView with one look and one set of rules.
// A click on a column's title sorts by it, a second click turns the order round, a third goes back to the
// order the rows came in. Columns that matter least give way on a narrow panel (HideBelow); what they say
// has to be readable elsewhere, in the details of the chosen row. An empty table says why it is empty.
// Editing does not belong here: it stays in rows and forms.
//
// Rows may be replaced, moved and changed while the table is open (a list that refreshes itself): the
// chosen row and the scroll position stay.
//
// Two options (#2513): with OrderAsked the owner of the rows puts them in order, and the titles only show that
// order (ShowOrder); with Several more than one row can be chosen, which the rows keep themselves (ISelectRow).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Metadata;
using Avalonia.Threading;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>A row of a <see cref="ListTable"/> that can be sorted.</summary>
public interface IListRow
{
    /// <summary>What the column named <paramref name="column"/> sorts by. Null goes last.</summary>
    IComparable? SortValue(string column);
}

/// <summary>A row that knows whether it is chosen, for a table with <see cref="ListTable.Several"/>.</summary>
public interface ISelectRow
{
    bool IsSelected { get; set; }
}

/// <summary>A column of a <see cref="ListTable"/>.</summary>
public sealed class ListColumn : TableViewColumn
{
    /// <summary>The words above the column.</summary>
    public string Title { get; set; } = "";

    /// <summary>The name given to <see cref="IListRow.SortValue"/>; without one the column does not sort.</summary>
    public string? Sort { get; set; }

    /// <summary>The first click sorts from high to low (times, sizes).</summary>
    public bool HighFirst { get; set; }

    /// <summary>The table's width below which the column is left out. 0 = always shown.</summary>
    public double HideBelow { get; set; }

    /// <summary>False for a column that says nothing about the rows there are now (<see cref="ListTable.Use"/>).</summary>
    internal bool Used { get; set; } = true;
}

public sealed class ListTable : Panel
{
    public static readonly StyledProperty<IEnumerable?> RowsProperty = AvaloniaProperty.Register<ListTable, IEnumerable?>(nameof(Rows));
    public static readonly StyledProperty<object?> ChosenProperty = AvaloniaProperty.Register<ListTable, object?>(nameof(Chosen), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<string?> EmptyTextProperty = AvaloniaProperty.Register<ListTable, string?>(nameof(EmptyText));

    public IEnumerable? Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public object? Chosen { get => GetValue(ChosenProperty); set => SetValue(ChosenProperty, value); }

    /// <summary>What an empty table says.</summary>
    public string? EmptyText { get => GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }

    [Content]
    public AvaloniaList<ListColumn> Columns { get; } = new();

    /// <summary>The column sorted by; null for the order the rows came in.</summary>
    public ListColumn? SortedBy { get; private set; }
    public bool Descending { get; private set; }

    /// <summary>Set by an owner that puts <see cref="Rows"/> in order itself: called with the column a click asks
    /// for and the direction. The table then shows the rows as they come.</summary>
    public Action<string, bool>? OrderAsked { get; set; }

    /// <summary>More than one row can be chosen (Ctrl, Shift, Ctrl+A). The rows are <see cref="ISelectRow"/>.</summary>
    public bool Several
    {
        get => Table.SelectionMode.HasFlag(SelectionMode.Multiple);
        set => Table.SelectionMode = value ? SelectionMode.Multiple : SelectionMode.Single;
    }

    internal TableView Table { get; } = new() { Classes = { "list" }, CanUserResizeColumns = false };
    internal ObservableCollection<object> Shown { get; } = new();

    private readonly TextBlock _empty = new() { Classes = { "listEmpty" }, IsVisible = false };
    private readonly List<INotifyPropertyChanged> _watched = new();
    private INotifyCollectionChanged? _source;
    private bool _attached, _busy, _posted;

    public ListTable()
    {
        VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top;
        Table.ItemsSource = Shown;
        Children.Add(Table);
        Children.Add(_empty);
        Columns.CollectionChanged += (_, _) => BuildColumns();
        Table.PropertyChanged += (_, e) => { if (e.Property == ListBox.SelectedItemProperty && !_busy && !Several) Chosen = Table.SelectedItem; };
        Table.SelectionChanged += (_, e) => { if (Several && !_busy) TakeSeveral(e); };
        SizeChanged += (_, _) => FitColumns();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        AutomationProperties.SetName(Table, AutomationProperties.GetName(this));
        Hook();
    }

    // The rows outlive the view: let go of them when it closes.
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Unhook();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RowsProperty) { if (_attached) { Unhook(); Hook(); } }
        else if (change.Property == ChosenProperty) ShowChosen();
        else if (change.Property == EmptyTextProperty) _empty.Text = EmptyText;
    }

    private void Hook()
    {
        _source = Rows as INotifyCollectionChanged;
        if (_source != null) _source.CollectionChanged += OnRowsChanged;
        Refresh();
    }

    private void Unhook()
    {
        if (_source != null) _source.CollectionChanged -= OnRowsChanged;
        _source = null;
        foreach (var r in _watched) r.PropertyChanged -= OnRowChanged;
        _watched.Clear();
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Later();
    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_busy) return;
        if (SortedBy != null && OrderAsked == null || Several && e.PropertyName == nameof(ISelectRow.IsSelected)) Later();
    }

    // A refresh changes many rows at once: put them in order once, afterwards.
    private void Later()
    {
        if (_posted) return;
        _posted = true;
        Dispatcher.UIThread.Post(() => { _posted = false; if (_attached) Refresh(); }, DispatcherPriority.Normal);
    }

    /// <summary>Puts the rows in the chosen order.</summary>
    internal void Refresh()
    {
        var rows = Rows?.Cast<object>().ToList() ?? new List<object>();
        foreach (var r in _watched) r.PropertyChanged -= OnRowChanged;
        _watched.Clear();
        foreach (var r in rows.OfType<INotifyPropertyChanged>()) { r.PropertyChanged += OnRowChanged; _watched.Add(r); }

        if (OrderAsked == null && SortedBy?.Sort is { } by)
        {
            // Rows with nothing to sort by stay at the end either way round.
            var keyed = rows.Select(r => (Row: r, Key: (r as IListRow)?.SortValue(by))).ToList();
            var known = keyed.Where(k => k.Key != null);
            known = Descending ? known.OrderByDescending(k => k.Key, Order) : known.OrderBy(k => k.Key, Order);
            rows = known.Concat(keyed.Where(k => k.Key == null)).Select(k => k.Row).ToList();
        }

        _busy = true;
        try
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (i < Shown.Count && ReferenceEquals(Shown[i], rows[i])) continue;
                int at = Shown.IndexOf(rows[i]);
                if (at >= 0) Shown.RemoveAt(at);
                Shown.Insert(Math.Min(i, Shown.Count), rows[i]);
            }
            while (Shown.Count > rows.Count) Shown.RemoveAt(Shown.Count - 1);
        }
        finally { _busy = false; }
        ShowChosen();
        _empty.IsVisible = Shown.Count == 0 && !string.IsNullOrEmpty(EmptyText);
    }

    private static readonly IComparer<IComparable?> Order = Comparer<IComparable?>.Create((a, b) =>
        a is string x && b is string y ? StringComparer.CurrentCultureIgnoreCase.Compare(x, y) : Comparer<IComparable?>.Default.Compare(a, b));

    private void ShowChosen()
    {
        if (_busy) return;
        _busy = true;
        if (Several)
        {
            try
            {
                var on = Shown.Where(r => r is ISelectRow { IsSelected: true }).ToList();
                if (on.Count == Table.SelectedItems!.Count && on.All(Table.SelectedItems.Contains)) return;
                Table.SelectedItems.Clear();
                foreach (var r in on) Table.SelectedItems.Add(r);
            }
            finally { _busy = false; }
            return;
        }
        try { Table.SelectedItem = Chosen != null && Shown.Contains(Chosen) ? Chosen : null; }
        finally { _busy = false; }
    }

    // The rows first, then Chosen: its listeners count the chosen rows.
    private void TakeSeveral(SelectionChangedEventArgs e)
    {
        _busy = true;
        try
        {
            var on = Table.SelectedItems!.Cast<object>().ToHashSet();
            foreach (var r in Shown.OfType<ISelectRow>()) r.IsSelected = on.Contains(r);
            Chosen = e.AddedItems.Count > 0 ? e.AddedItems[^1] : Chosen != null && on.Contains(Chosen) ? Chosen : Shown.FirstOrDefault(on.Contains);
        }
        finally { _busy = false; }
    }

    private void BuildColumns()
    {
        Table.Columns.Clear();
        foreach (var c in Columns)
        {
            if (c.Sort == null) c.Header = new TextBlock { Classes = { "listTitle" }, Text = c.Title };
            else
            {
                var b = new Button { Classes = { "listTitle" }, Content = c.Title };
                b.Click += (_, _) => SortBy(c);
                c.Header = b;
            }
            Table.Columns.Add(c);
        }
        Titles();
        FitColumns();
    }

    /// <summary>What a click on a column's title does.</summary>
    internal void SortBy(ListColumn c)
    {
        if (OrderAsked != null) { OrderAsked(c.Sort!, SortedBy == c ? !Descending : c.HighFirst); return; }
        if (SortedBy != c) { SortedBy = c; Descending = c.HighFirst; }
        else if (Descending == c.HighFirst) Descending = !Descending;
        else { SortedBy = null; Descending = false; }
        Titles();
        Refresh();
    }

    /// <summary>Marks the title of the order the owner has put the rows in.</summary>
    public void ShowOrder(string? sort, bool descending)
    {
        SortedBy = Columns.FirstOrDefault(c => c.Sort != null && c.Sort == sort);
        Descending = descending;
        Titles();
    }

    /// <summary>Leaves the column named <paramref name="sort"/> out, or takes it back.</summary>
    public void Use(string sort, bool on)
    {
        foreach (var c in Columns) if (c.Sort == sort) c.Used = on;
        FitColumns();
    }

    private void Titles()
    {
        foreach (var c in Columns)
        {
            if (c.Header is not Button b) continue;
            bool on = c == SortedBy;
            b.Content = on ? c.Title + (Descending ? " ▾" : " ▴") : c.Title;
            b.Classes.Set("on", on);
            AutomationProperties.SetName(b, on ? $"{c.Title}, sorted {(Descending ? "high to low" : "low to high")}" : $"Sort by {c.Title}");
        }
    }

    private void FitColumns()
    {
        foreach (var c in Columns) c.IsVisible = c.Used && (Bounds.Width <= 0 || Bounds.Width >= c.HideBelow);
    }
}
