// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using FracturingFog.Abstractions.Assets;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2513: the Library's list is a table that shares its order and its selection with the other layouts.</summary>
public class LibraryListTests
{
    private sealed class Source(AssetKind kind, params AssetDescriptor[] items) : IAssetSource
    {
        public AssetKind Kind => kind;
        public string DisplayName => kind.ToString();
        public IEnumerable<AssetDescriptor> Enumerate() => items;
        public bool Delete(string name) => false;
        public string? ExportJson(string name) => null;
        public AssetImportResult ImportJson(string json, bool overwrite) => AssetImportResult.Fail;
    }

    private static AssetDescriptor Item(AssetKind k, string name, int day, long size, bool builtIn = false, string? group = null)
        => new(name, k, null, size, null, ReadOnly: builtIn, UpdatedAt: day == 0 ? null : new DateTime(2026, 5, day, 12, 0, 0, DateTimeKind.Utc), Group: group);

    private static (Window, LibraryViewModel, ListTable) Open(double width = 1300)
    {
        var sources = new IAssetSource[]
        {
            new Source(AssetKind.Scene, Item(AssetKind.Scene, "Delta", 3, 400), Item(AssetKind.Scene, "alpha", 9, 20), Item(AssetKind.Scene, "Charlie", 0, 3000), Item(AssetKind.Scene, "Bravo", 1, 100)),
            new Source(AssetKind.UserSystem, Item(AssetKind.UserSystem, "Zeta", 0, 5, true, "Pendulums"), Item(AssetKind.UserSystem, "Alpha wave", 2, 5, false, "My systems")),
        };
        var vm = new LibraryViewModel(new AssetManagerViewModel(sources), sources) { Layout = LibraryLayout.List };
        var w = new Window { Width = width, Height = 600, Content = new LibraryView { DataContext = vm } };
        w.Show(); Ui.Pump();
        return (w, vm, w.GetVisualDescendants().OfType<ListTable>().Single());
    }

    private static string Names(IEnumerable<object> rows) => string.Join(" ", rows.Cast<LibraryItem>().Select(i => i.Name));
    private static ListColumn Column(ListTable t, string title) => t.Columns.Single(c => c.Title == title);
    private static Button Title(ListTable t, string title) => t.GetVisualDescendants().OfType<Button>().Single(b => b.Content is string s && s.StartsWith(title));
    private static void Press(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Ui.Pump(); }

    [Fact]
    public void The_titles_and_the_box_are_one_order() => Ui.Run(() =>
    {
        var (w, vm, t) = Open();
        try
        {
            var box = w.GetVisualDescendants().OfType<ComboBox>().First();
            void Is(string names, string sort, string title)
            {
                Assert.Equal(names, Names(vm.Items));
                Assert.Equal(names, Names(t.Shown));
                Assert.Equal((sort, sort), (vm.Sort, box.SelectedItem));
                Assert.Equal(title, Assert.Single(t.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("listTitle") && b.Classes.Contains("on")).Content);
            }
            Is("alpha Bravo Charlie Delta", "Name", "Name ▴");
            Press(Title(t, "Name"));
            Is("Delta Charlie Bravo alpha", "Name", "Name ▾");
            Press(Title(t, "Updated"));   // newest first, the one without a date last, both ways
            Is("alpha Delta Bravo Charlie", "Updated", "Updated ▾");
            Press(Title(t, "Updated"));
            Is("Bravo Delta alpha Charlie", "Updated", "Updated ▴");
            box.SelectedItem = "Size (approx.)"; Ui.Pump();
            Is("Charlie Delta Bravo alpha", "Size (approx.)", "Size ▾");
            vm.Layout = LibraryLayout.Grid; Ui.Pump();
            Assert.Equal("Charlie Delta Bravo alpha", Names(vm.Rows.SelectMany(r => r.Items)));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Kind_and_group_show_only_where_they_say_something() => Ui.Run(() =>
    {
        var (w, vm, t) = Open();
        try
        {
            (bool Kind, bool Group) Cols() => (Column(t, "Kind").IsVisible, Column(t, "Group").IsVisible);
            Assert.Equal((false, false), Cols());
            vm.SelectedKind = vm.Kinds.Single(k => k.Kind == AssetKind.UserSystem);
            vm.Layout = LibraryLayout.List; Ui.Pump();
            Assert.Equal((false, true), Cols());
            Assert.Equal(("Group", "Zeta Alpha wave"), (vm.Sort, Names(t.Shown)));   // the source's order of groups
            vm.Search = "alpha"; Ui.Pump();
            Assert.Equal((true, true), Cols());
            Assert.Equal(("Name", "alpha Alpha wave"), (vm.Sort, Names(t.Shown)));
            vm.Search = ""; Ui.Pump();
            vm.SortBy(LibraryViewModel.ByName, false); Ui.Pump();
            Assert.Equal(("Name", "Alpha wave Zeta"), (vm.Sort, Names(t.Shown)));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Several_rows_are_chosen_by_mouse_and_keys_and_stay_over_a_new_order_and_layout() => Ui.Run(() =>
    {
        var (w, vm, t) = Open();
        try
        {
            string Chosen() => Names(vm.Items.Where(i => i.IsSelected));
            void Click(string name, RawInputModifiers mods = RawInputModifiers.None, int times = 1)
            {
                var cell = t.GetVisualDescendants().OfType<TextBlock>().First(x => x.Text == name);
                var at = cell.TranslatePoint(new Point(5, 5), w)!.Value;
                for (int i = 0; i < times; i++) { w.MouseDown(at, MouseButton.Left, mods); w.MouseUp(at, MouseButton.Left, mods); }
                Ui.Pump();
            }
            Click("Bravo");
            Assert.Equal(("Bravo", "Bravo"), (Chosen(), vm.Selected?.Name));
            Assert.Equal("100 B (approximate)", vm.DetailSize);
            Click("Delta", RawInputModifiers.Shift);
            Assert.Equal(("Bravo Charlie Delta", 3), (Chosen(), vm.SelectionCount));
            Click("Charlie", RawInputModifiers.Control);
            Assert.Equal("Bravo Delta", Chosen());
            Assert.Contains(vm.Selected!.Name, new[] { "Bravo", "Delta" });
            Press(Title(t, "Name"));
            Assert.Equal("Delta Bravo", Chosen());
            Assert.Equal(2, t.Table.SelectedItems!.Count);
            vm.Layout = LibraryLayout.Grid; Ui.Pump();
            vm.Click(vm.Items.Single(i => i.Name == "alpha"), ctrl: true, shift: false);
            vm.Layout = LibraryLayout.List; Ui.Pump();
            Assert.Equal("Bravo Delta alpha", string.Join(" ", t.Table.SelectedItems!.Cast<LibraryItem>().Select(i => i.Name).Order(StringComparer.Ordinal)));
            vm.Layout = LibraryLayout.Grid;
            vm.Click(vm.Items.Single(i => i.Name == "Charlie"), false, false);
            vm.Layout = LibraryLayout.List; Ui.Pump();
            Click("Charlie");
            w.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None); Ui.Pump();
            Assert.Equal(("Bravo", "Bravo"), (Chosen(), vm.Selected?.Name));   // Delta Charlie Bravo alpha
            vm.Reload(); Ui.Pump();
            Assert.Equal("Bravo", Chosen());
            Assert.Equal("Bravo", Names(t.Table.SelectedItems!.Cast<object>()));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void A_double_click_and_enter_are_the_primary_action_but_not_on_the_star() => Ui.Run(() =>
    {
        var (w, vm, t) = Open();
        try
        {
            var opened = new List<string>();
            vm.PrimaryRequested += (_, e) => opened.Add(e.Name);
            void Twice(Visual v)
            {
                var at = v.TranslatePoint(new Point(6, 6), w)!.Value;
                for (int i = 0; i < 2; i++) { w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); }
                Ui.Pump();
            }
            var star = t.GetVisualDescendants().OfType<Button>().First(b => b.Tag is LibraryItem { Name: "Bravo" });
            Twice(star);
            Assert.Empty(opened);
            Twice(Title(t, "Name"));
            Assert.Empty(opened);
            Twice(t.GetVisualDescendants().OfType<TextBlock>().First(x => x.Text == "Bravo"));
            Assert.Equal(["Bravo"], opened);
            w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Ui.Pump();
            Assert.Equal(["Bravo", "Bravo"], opened);
        }
        finally { w.Close(); }
    });

    [Theory]
    [InlineData(1300)]
    [InlineData(900)]
    public void The_table_and_the_bars_fit_the_browser(double width) => Ui.Run(() =>
    {
        var (w, _, t) = Open(width);
        try
        {
            Assert.True(Column(t, "Name").IsVisible);
            Assert.Equal(width > 1000, Column(t, "Updated").IsVisible);
            foreach (var b in t.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
                Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), t)!.Value.X <= t.Bounds.Width + 0.5, $"{b.Content} is cut off");
            var browser = t.GetVisualAncestors().OfType<DockPanel>().First();
            foreach (var b in browser.GetVisualDescendants().OfType<Control>().Where(c => c is Button or ComboBox && c.IsEffectivelyVisible))
                Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), browser)!.Value.X <= browser.Bounds.Width + 0.5, $"{b.Name} {(b as Button)?.Content} is cut off");
        }
        finally { w.Close(); }
    });
}
