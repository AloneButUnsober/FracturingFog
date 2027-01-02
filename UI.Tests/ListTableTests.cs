// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Collections.ObjectModel;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2508 — the read-only table and the part that watches only while it can be seen.</summary>
public class ListTableTests
{
    private sealed class Row(string name, double? load) : ReactiveObject, IListRow
    {
        private double? _load = load;
        public string Name => name;
        public double? Load { get => _load; set => this.RaiseAndSetIfChanged(ref _load, value); }
        public IComparable? SortValue(string column) => column == "name" ? Name : Load;
        public override string ToString() => name;
    }

    private static (Window, ListTable, ObservableCollection<Row>) Open(double width = 500, params Row[] rows)
    {
        var data = new ObservableCollection<Row>(rows);
        var t = new ListTable { Rows = data, EmptyText = "Nothing here." };
        t.Columns.Add(new ListColumn { Title = "Name", Sort = "name", Width = new GridLength(1, GridUnitType.Star), MinWidth = 60 });
        t.Columns.Add(new ListColumn { Title = "Load", Sort = "load", HighFirst = true, Width = new GridLength(80) });
        t.Columns.Add(new ListColumn { Title = "Note", Width = new GridLength(80), HideBelow = 300 });
        var w = new Window { Width = width, Height = 300, Content = new StackPanel { Classes = { "ffr" }, Children = { t } } };
        w.Show();
        Ui.Pump();
        return (w, t, data);
    }

    private static string Order(ListTable t) => string.Join(" ", t.Shown);
    private static Button Title(ListTable t, string name) => t.GetVisualDescendants().OfType<Button>().Single(b => b.Content is string s && s.StartsWith(name));
    private static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Ui.Pump(); }

    [Fact]
    public void A_title_sorts_turns_round_and_goes_back_to_the_rows_own_order() => Ui.Run(() =>
    {
        var (w, t, _) = Open(500, new("beta", 10), new("Alpha", null), new("gamma", 90));
        try
        {
            Assert.Equal("beta Alpha gamma", Order(t));
            Click(Title(t, "Name"));
            Assert.Equal("Alpha beta gamma", Order(t));
            Assert.Equal("Name ▴", Title(t, "Name").Content);
            Click(Title(t, "Name"));
            Assert.Equal("gamma beta Alpha", Order(t));
            Click(Title(t, "Name"));
            Assert.Equal("beta Alpha gamma", Order(t));
            // An amount starts with the largest; a row without one stays last both ways.
            Click(Title(t, "Load"));
            Assert.Equal("gamma beta Alpha", Order(t));
            Click(Title(t, "Load"));
            Assert.Equal("beta gamma Alpha", Order(t));
            // A column with nothing to sort by has no button.
            Assert.DoesNotContain(t.GetVisualDescendants().OfType<Button>(), b => b.Content is "Note");
        }
        finally { w.Close(); }
    });

    [Fact]
    public void A_refresh_keeps_the_order_and_the_chosen_row() => Ui.Run(() =>
    {
        var (w, t, data) = Open(500, new("a", 10), new("b", 20), new("c", 30));
        try
        {
            Click(Title(t, "Load"));
            t.Chosen = data[0];
            Ui.Pump();
            data[0].Load = 99;
            data.RemoveAt(1);
            data.Add(new("d", 50));
            Ui.Pump();
            Assert.Equal("a d c", Order(t));
            Assert.Same(data[0], t.Chosen);
            Assert.Same(data[0], t.Table.SelectedItem);
            t.Table.SelectedItem = data[2];
            Assert.Same(data[2], t.Chosen);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void An_empty_table_says_so_and_a_narrow_one_drops_columns() => Ui.Run(() =>
    {
        var (w, t, data) = Open(260);
        try
        {
            var empty = t.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "Nothing here.");
            Assert.True(empty.IsEffectivelyVisible);
            Assert.False(t.Columns[2].IsVisible);
            data.Add(new("a", 1));
            w.Width = 500;
            Ui.Pump();
            Assert.False(empty.IsVisible);
            Assert.True(t.Columns[2].IsVisible);
        }
        finally { w.Close(); }
    });

    private sealed class Source : ILiveSource
    {
        public int Watchers;
        public void Watch() => Watchers++;
        public void Unwatch() => Watchers--;
    }

    [Fact]
    public void Only_a_part_that_can_be_seen_is_watched() => Ui.Run(() =>
    {
        var s = new Source();
        var part = new Border();
        Live.SetSource(part, s);
        var tab = new Panel { IsVisible = false, Children = { part } };
        var w = new Window { Content = new Panel { Children = { tab } } };
        Assert.Equal(0, s.Watchers);
        w.Show(); Ui.Pump();
        Assert.Equal(0, s.Watchers);
        tab.IsVisible = true;
        Assert.Equal(1, s.Watchers);
        tab.IsVisible = false;
        Assert.Equal(0, s.Watchers);
        tab.IsVisible = true;
        w.Close(); Ui.Pump();
        Assert.Equal(0, s.Watchers);
    });
}
