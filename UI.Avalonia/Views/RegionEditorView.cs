// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;
using FfHelp = FracturingFog.UI.Avalonia.Controls.Help;
using Vm = FracturingFog.UI.Avalonia.ViewModels.RegionEditorViewModel;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2496 (board 66) — the Region Editor: the stored view beside the current one, what the region carries, and its
/// themes. Three columns where there is room; else one, with the themes as chips. DataContext: <see cref="Vm"/>.</summary>
public sealed class RegionEditorView : UserControl
{
    /// <summary>One column below this.</summary>
    public const double NarrowBelow = 900;

    private static readonly IBrush Dim = Brush.Parse("#9B9B9B"), Plain = Brush.Parse("#DCDCDC"), Line = Brush.Parse("#2E2E2E"), Warn = Brush.Parse("#FFCC00"), Good = Brush.Parse("#80E080"), Accent = Brush.Parse("#C8C864"), Ink = Brush.Parse("#161616");
    private static readonly FontFamily Mono = new("Consolas, monospace");

    private readonly Control _stored, _look, _list, _chips;
    private readonly Border _body = new();
    private readonly Image _picture = new() { Stretch = Stretch.Uniform };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool? _narrow;

    /// <summary>"+ Add…" of the narrow layout: opens the theme gallery beside the button.</summary>
    public event Action<Control>? AddThemesRequested;

    public RegionEditorView()
    {
        RedesignTheme.Apply(this);
        FfHelp.SetTopic(this, "form.regions");

        _stored = BuildStored();
        _look = BuildLook();
        _list = BuildList();
        _chips = BuildChips(add: true);

        var head = BuildHeader();
        var foot = BuildFoot();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        Content = new DockPanel { Children = { head, foot, _body } };

        _watch.Tick += (_, _) => { if (IsEffectivelyVisible) (DataContext as Vm)?.RefreshCurrent(); };
        AttachedToVisualTree += (_, _) => _watch.Start();
        DetachedFromVisualTree += (_, _) => _watch.Stop();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Arrange(availableSize.Width < NarrowBelow);
        return base.MeasureOverride(availableSize);
    }

    private void Arrange(bool narrow)
    {
        if (_narrow == narrow) return;
        _narrow = narrow;
        foreach (var part in new[] { _stored, _look, _list, _chips })
            if (part.Parent is Panel p) p.Children.Remove(part);
            else if (part.Parent is ContentControl c) c.Content = null;
        _picture.MaxHeight = narrow ? 170 : 260;

        if (narrow)
        {
            _body.Child = Scroll(new StackPanel { Spacing = 14, Children = { _stored, _look, _chips } });
            return;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("9*,10*,9*") };
        var columns = new Control[] { Scroll(_stored), Scroll(_look), _list };
        for (int i = 0; i < columns.Length; i++)
        {
            Control column = i == 0 ? columns[i] : new Border { BorderBrush = Line, BorderThickness = new Thickness(1, 0, 0, 0), Child = columns[i] };
            Grid.SetColumn(column, i);
            grid.Children.Add(column);
        }
        _body.Child = grid;
    }

    private static ScrollViewer Scroll(Control c)
    {
        c.Margin = new Thickness(14, 12);
        return new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = c };
    }

    // ── header and footer ─────────────────────────────────────────────────

    private Control BuildHeader()
    {
        var h = new EditorHeader();
        h.Names(nameof(Vm.Names), nameof(Vm.SelectedRegion), "Region", "The region to edit. It asks first when there are changes.");
        h.Button("Save", nameof(Vm.SaveCommand), "Save the region. Another name renames it. A built-in region is saved as a copy.", go: true);
        var copy = h.Button("Save as…", "", "Save a copy under another name; this region stays as it is");
        copy.Click += (_, _) => AskCopyName(copy);
        Bind(h.Button("Revert", nameof(Vm.RevertCommand), "Back to the region as it is saved, the captured view too"), IsEnabledProperty, nameof(Vm.HasChanges));
        h.Button("Go to region", nameof(Vm.GoToCommand), "Open the saved region in the render");
        h.More("Favourite, export, delete", () =>
        {
            var menu = new MenuFlyout();
            if (DataContext is not Vm vm) return menu;
            void Item(string text, Action does, string tip, bool on = true)
            {
                var m = new MenuItem { Header = text, IsEnabled = on };
                m.Click += (_, _) => does();
                ToolTip.SetTip(m, tip);
                menu.Items.Add(m);
            }
            bool star = vm.IsFavourite;
            Item(star ? "Remove from favourites" : "Add to favourites", () => vm.IsFavourite = !star, "The star of the region galleries and Quick Switch");
            Item("Export…", vm.Export, "Write this region to a file");
            Item("Delete…", vm.Delete, vm.IsMine ? "Delete this region; it asks first" : "A built-in region cannot be deleted", vm.IsMine);
            return menu;
        });
        return h;
    }

    // The name is asked beside the button, not in a window of its own.
    private void AskCopyName(Control anchor)
    {
        if (DataContext is not Vm vm) return;
        var name = new TextBox { Text = vm.SuggestedCopyName, MinWidth = 220 };
        AutomationProperties.SetName(name, "Name of the copy");
        var why = new TextBlock { Foreground = Warn, FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 240, IsVisible = false };
        var ok = new Button { Classes = { "action", "go" }, Content = "Save copy", HorizontalAlignment = HorizontalAlignment.Right };
        var flyout = new Flyout { Content = new StackPanel { Classes = { "ffr" }, Spacing = 8, Children = { new TextBlock { Text = "Name of the copy" }, name, why, ok } } };
        void Save()
        {
            if (vm.Save(name.Text ?? "")) { flyout.Hide(); return; }
            (why.Text, why.IsVisible) = (vm.Status, true);
        }
        ok.Click += (_, _) => Save();
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Save(); } };
        flyout.Opened += (_, _) => { name.Focus(); name.SelectAll(); };
        flyout.ShowAt(anchor);
    }

    private static Control BuildFoot()
    {
        var changed = Text(nameof(Vm.ChangeText), Warn);
        Shown(changed, nameof(Vm.ChangeText));
        var status = Text(nameof(Vm.Status), Good);
        Bind(status, TextBlock.ForegroundProperty, nameof(Vm.StatusIsWarning), new FuncValueConverter<bool, IBrush>(w => w ? Warn : Good));
        Shown(status, nameof(Vm.Status));
        var command = Text(nameof(Vm.CommandText), Dim);
        command.FontFamily = Mono;
        ToolTip.SetTip(command, "Batch commands take the region by its name");
        var copy = new Button { Classes = { "action", "neutral" }, Content = "Copy", VerticalAlignment = VerticalAlignment.Center };
        Bind(copy, Button.CommandProperty, nameof(Vm.CopyCommand));
        ToolTip.SetTip(copy, "Copy it for a batch command");
        Grid.SetColumn(copy, 1);
        return new Border
        {
            BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 6),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10,
                Children = { new WrapPanel { ItemSpacing = 12, LineSpacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { changed, status, command } }, copy },
            },
        };
    }

    // ── the stored view ───────────────────────────────────────────────────

    private Control BuildStored()
    {
        Bind(_picture, Image.SourceProperty, nameof(Vm.Picture));
        AutomationProperties.SetName(_picture, "Picture of the stored view");
        var note = Text(nameof(Vm.PictureNote), Dim);
        note.HorizontalAlignment = HorizontalAlignment.Center;
        note.VerticalAlignment = VerticalAlignment.Center;
        var picture = new Border { Background = Brush.Parse("#101010"), MinHeight = 120, CornerRadius = new CornerRadius(4), ClipToBounds = true, Child = new Panel { Children = { _picture, note } } };

        var title = Text(nameof(Vm.StoredTitle), Plain);
        title.FontWeight = FontWeight.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;
        Bind(title, TextBlock.ForegroundProperty, nameof(Vm.GeometryWillRecapture), new FuncValueConverter<bool, IBrush>(w => w ? Warn : Plain));
        var capture = new Button { Classes = { "action", "neutral" }, Content = "Capture current view" };
        Bind(capture, Button.CommandProperty, nameof(Vm.CaptureCurrentViewCommand));
        Bind(capture, IsVisibleProperty, nameof(Vm.CanCaptureView));
        ToolTip.SetTip(capture, "Replace the stored view with the one on the render, when you save. Revert undoes it.");

        var rows = new ItemsControl { ItemTemplate = new FuncDataTemplate<RegionViewRow>((r, _) => r == null ? null : ViewRow(r.Label, r.Stored, r.Current, r.Differs)) };
        Bind(rows, ItemsControl.ItemsSourceProperty, nameof(Vm.View));

        return new StackPanel
        {
            Spacing = 8,
            Children =
            {
                picture,
                new WrapPanel { ItemSpacing = 12, LineSpacing = 6, Children = { title, capture } },
                new StackPanel { Children = { ViewRow("", "stored", "current", false, header: true), rows } },
                Small("The view is read-only here. ● = the current view differs."),
            },
        };
    }

    private static Control ViewRow(string label, string stored, string current, bool differs, bool header = false)
    {
        TextBlock Cell(string text, IBrush colour, int column, bool mono)
        {
            var t = new TextBlock { Text = text, Foreground = colour, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 8, 2) };
            if (mono) t.FontFamily = Mono;
            Grid.SetColumn(t, column);
            return t;
        }
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("72,*,*"),
            Children = { Cell(label, Dim, 0, false), Cell(stored, header ? Dim : Plain, 1, !header), Cell(differs ? "● " + current : current, header ? Dim : differs ? Warn : Plain, 2, !header) },
        };
    }

    // ── identity and look ─────────────────────────────────────────────────

    private Control BuildLook()
    {
        var copyNote = Small("A built-in region: saving makes a copy, and the built-in stays as it is.");
        copyNote.Foreground = Accent;
        Bind(copyNote, IsVisibleProperty, nameof(Vm.IsBuiltIn));

        var animation = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(animation, "Animation");
        Bind(animation, ItemsControl.ItemsSourceProperty, nameof(Vm.AnimationNames));
        Bind(animation, SelectingItemsControl.SelectedItemProperty, nameof(Vm.SelectedAnimation), twoWay: true);
        var starts = Check("Starts by itself", nameof(Vm.AutoStart), "On: opening the region starts its animation and palette rotation. Off: they wait until you press F8. Scenes, slideshows and videos always play.");
        Bind(starts, IsEnabledProperty, nameof(Vm.Moves));
        var cycle = Check("Cycle (palette rotation)", nameof(Vm.CycleEnabled), "Of this region: it wins over the Cycle button of the toolbar when the region is opened");
        Bind(cycle, IsVisibleProperty, nameof(Vm.ShowCycleToggle));

        var use = new SegChoice { ItemsText = Vm.AnyTheme + "|" + Vm.OnlyChosen };
        AutomationProperties.SetName(use, "Themes");
        Bind(use, SegChoice.SelectedItemProperty, nameof(Vm.ThemeUse), twoWay: true);

        var lighting = new SegChoice();
        AutomationProperties.SetName(lighting, "Lighting");
        Bind(lighting, SegChoice.ItemsSourceProperty, nameof(Vm.LightingChoices));
        Bind(lighting, SegChoice.SelectedItemProperty, nameof(Vm.Lighting), twoWay: true);

        var keep = Check("Keep the watermark saved in it", nameof(Vm.KeepEmbeddedWatermark), "Off: saving removes it from the region");
        Bind(keep, IsVisibleProperty, nameof(Vm.HasEmbeddedWatermark));
        var none = Small("none in this region");
        none.VerticalAlignment = VerticalAlignment.Center;
        Bind(none, IsVisibleProperty, "!" + nameof(Vm.HasEmbeddedWatermark));
        var edit = new Button { Classes = { "action", "neutral" }, Content = "Edit…" };
        Bind(edit, Button.CommandProperty, nameof(Vm.EditWatermarkCommand));
        ToolTip.SetTip(edit, "Open the Watermark Editor");

        return new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Heading("IDENTITY", ""),
                Row("Name", Box(nameof(Vm.Name), "Name")),
                copyNote,
                Row("Description", Box(nameof(Vm.Description), "Description", wrap: true)),
                Heading("LOOK", "what opening the region sets"),
                Row("Animation", animation, starts, cycle),
                Row("Themes", use, Note(nameof(Vm.ThemeNote))),
                Row("Lighting", lighting, Note(nameof(Vm.LightingNote))),
                Row("Watermark", new WrapPanel { ItemSpacing = 10, LineSpacing = 4, Children = { keep, none, edit } }),
            },
        };
    }

    private static Control Row(string label, params Control[] fields)
    {
        var stack = new StackPanel { Spacing = 4 };
        foreach (var f in fields) stack.Children.Add(f);
        Grid.SetColumn(stack, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("86,*"), Children = { new TextBlock { Text = label, Margin = new Thickness(0, 6, 8, 0), Foreground = Plain }, stack } };
    }

    // ── themes ────────────────────────────────────────────────────────────

    private Control BuildChips(bool add)
    {
        var chips = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { ItemSpacing = 6, LineSpacing = 6 }),
            ItemTemplate = new FuncDataTemplate<RegionThemeChip>((c, _) => c == null ? null : Chip(c)),
        };
        Bind(chips, ItemsControl.ItemsSourceProperty, nameof(Vm.Chosen));
        var count = Text(nameof(Vm.ChosenText), Dim);
        count.FontSize = 11;
        count.VerticalAlignment = VerticalAlignment.Center;
        if (!add) return new StackPanel { Spacing = 6, Children = { chips, count } };

        var more = new Button { Classes = { "pill" }, Content = "+ Add…", HorizontalAlignment = HorizontalAlignment.Left };
        ToolTip.SetTip(more, "Choose a theme in the gallery");
        more.Click += (_, _) => AddThemesRequested?.Invoke(more);
        return new StackPanel { Spacing = 6, Children = { new WrapPanel { ItemSpacing = 10, Children = { Heading("THEMES", ""), count } }, chips, more } };
    }

    private Control Chip(RegionThemeChip c)
    {
        var name = new Button { Background = Brushes.Transparent, BorderThickness = default, Padding = new Thickness(10, 3, 4, 3), FontSize = 12, Foreground = c.IsFirst ? Ink : Plain, Content = new TextBlock { Text = c.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 } };
        name.Click += (_, _) => (DataContext as Vm)?.MakeFirstCommand.Execute(c.Name).Subscribe();
        ToolTip.SetTip(name, c.Name + (c.IsFirst ? "\nThe first one: the theme that opening the region sets" : "\nClick to make it the first one"));
        var off = new Button { Background = Brushes.Transparent, BorderThickness = default, Padding = new Thickness(4, 3, 10, 3), FontSize = 12, Foreground = name.Foreground, Content = "×" };
        off.Click += (_, _) => (DataContext as Vm)?.RemoveThemeCommand.Execute(c.Name).Subscribe();
        AutomationProperties.SetName(off, "Remove " + c.Name);
        ToolTip.SetTip(off, "Remove");
        return new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), BorderBrush = Accent, Background = c.IsFirst ? Accent : Brushes.Transparent,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { name, off } },
        };
    }

    private Control BuildList()
    {
        var filter = new TextBox { PlaceholderText = "Filter themes…" };
        AutomationProperties.SetName(filter, "Filter themes");
        Bind(filter, TextBox.TextProperty, nameof(Vm.ThemeFilter), twoWay: true);

        // A ListBox makes only the rows on the screen (there are hundreds of themes).
        var list = new ListBox
        {
            Background = Brushes.Transparent, BorderThickness = default, Padding = default,
            ItemTemplate = new FuncDataTemplate<RegionThemeRow>((r, _) => r == null ? null : r.IsHeader ? GroupRow(r) : ThemeRow(r)),
        };
        AutomationProperties.SetName(list, "Themes");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        Bind(list, ItemsControl.ItemsSourceProperty, nameof(Vm.Themes));
        list.ContainerPrepared += (_, e) => { if (e.Container is ListBoxItem i) { i.Padding = new Thickness(4, 0); i.MinHeight = 0; i.Focusable = false; } };
        list.SelectionChanged += (_, _) => list.SelectedItem = null;

        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 6), Children = { Heading("THEMES OF THIS REGION", ""), new ScrollViewer { MaxHeight = 130, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = BuildChips(add: false) }, filter } };
        DockPanel.SetDock(top, Dock.Top);
        return new DockPanel { Margin = new Thickness(14, 12, 6, 6), Children = { top, list } };
    }

    private Control GroupRow(RegionThemeRow r)
    {
        var mark = new TextBlock { Width = 14, Foreground = Dim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, DataContext = r };
        Bind(mark, TextBlock.TextProperty, nameof(RegionThemeRow.IsOpen), new FuncValueConverter<bool, string>(o => o ? "▾" : "▸"));
        var name = new TextBlock { Text = r.Group.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Dim, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var count = new TextBlock { FontSize = 11, Foreground = Dim, Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center, DataContext = r };
        Bind(count, TextBlock.TextProperty, nameof(RegionThemeRow.Count));
        Grid.SetColumn(name, 1);
        Grid.SetColumn(count, 2);
        var b = new Button
        {
            Background = Brushes.Transparent, BorderThickness = default, Padding = new Thickness(0, 6), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { mark, name, count } },
        };
        AutomationProperties.SetName(b, r.Group);
        b.Click += (_, _) => (DataContext as Vm)?.ToggleGroupCommand.Execute(r).Subscribe();
        return b;
    }

    private Control ThemeRow(RegionThemeRow r)
    {
        var check = new CheckBox
        {
            DataContext = r, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 0, Padding = new Thickness(6, 3),
            Content = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("76,*"),
                Children = { new Border { Height = 12, Width = 68, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Background = r.Swatch }, InColumn(new TextBlock { Text = r.Text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis }, 1) },
            },
        };
        Bind(check, ToggleButton.IsCheckedProperty, nameof(RegionThemeRow.IsChosen), oneWay: true);
        check.Click += (_, _) => (DataContext as Vm)?.Choose(r.Text, check.IsChecked == true);
        ToolTip.SetTip(check, string.IsNullOrWhiteSpace(r.Theme?.Description) ? r.Text : r.Text + "\n" + r.Theme!.Description);
        return check;
    }

    // ── small parts ───────────────────────────────────────────────────────

    private static Control InColumn(Control c, int column) { Grid.SetColumn(c, column); return c; }

    private static Control Heading(string title, string note)
    {
        var t = new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Dim, LetterSpacing = 1 };
        if (note.Length == 0) return t;
        return new WrapPanel { ItemSpacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { t, Small(note) } };
    }

    private static TextBlock Small(string text) => new() { Text = text, Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap };

    private static TextBlock Note(string path)
    {
        var t = Text(path, Dim);
        t.FontSize = 11;
        return t;
    }

    private static TextBlock Text(string path, IBrush brush)
    {
        var t = new TextBlock { Foreground = brush, TextWrapping = TextWrapping.Wrap };
        Bind(t, TextBlock.TextProperty, path);
        return t;
    }

    private static TextBox Box(string path, string name, bool wrap = false)
    {
        var b = new TextBox { TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        AutomationProperties.SetName(b, name);
        Bind(b, TextBox.TextProperty, path, twoWay: true);
        return b;
    }

    private static CheckBox Check(string text, string path, string tip)
    {
        var c = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } };
        AutomationProperties.SetName(c, text);
        Bind(c, ToggleButton.IsCheckedProperty, path, twoWay: true);
        ToolTip.SetTip(c, tip);
        return c;
    }

    private static void Shown(Control c, string path) => Bind(c, IsVisibleProperty, path, new FuncValueConverter<string?, bool>(s => !string.IsNullOrEmpty(s)));

    private static void Bind(Control c, AvaloniaProperty property, string path, IValueConverter? converter = null, bool twoWay = false, bool oneWay = false)
        => c.Bind(property, new AvBinding(path) { Converter = converter, Mode = twoWay ? AvBindingMode.TwoWay : oneWay ? AvBindingMode.OneWay : AvBindingMode.Default });
}
