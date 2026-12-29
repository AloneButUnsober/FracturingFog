// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

using AvBinding = Avalonia.Data.Binding;
using AvBindingMode = Avalonia.Data.BindingMode;
using FfHelp = FracturingFog.UI.Avalonia.Controls.Help;
using Vm = FracturingFog.UI.Avalonia.ViewModels.WatermarkEditorViewModel;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2497 (board 67) — the Watermark Editor: the saved watermarks, a picture with the edited one on it, and its
/// fields. Three columns where there is room; else one, without the list. DataContext: <see cref="Vm"/>.</summary>
public sealed class WatermarkEditorView : UserControl
{
    /// <summary>One column below this.</summary>
    public const double NarrowBelow = 860;

    private static readonly IBrush Dim = Brush.Parse("#9B9B9B"), Plain = Brush.Parse("#DCDCDC"), Line = Brush.Parse("#2E2E2E"), Warn = Brush.Parse("#FFCC00"), Good = Brush.Parse("#80E080");

    private readonly Control _list, _preview, _fields;
    private readonly Border _body = new();
    private readonly Image _picture = new() { Stretch = Stretch.Uniform };
    private TextBox _top = null!;
    private bool? _narrow;

    public WatermarkEditorView()
    {
        RedesignTheme.Apply(this);
        FfHelp.SetTopic(this, "form.watermark");
        _list = BuildList();
        _preview = BuildPreview();
        _fields = BuildFields();
        var head = BuildHeader();
        var foot = BuildFoot();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        Content = new DockPanel { Children = { head, foot, _body } };

        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        watch.Tick += (_, _) => { if (IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { IsVisible: true }) (DataContext as Vm)?.WatchFrame(); };
        AttachedToVisualTree += (_, _) => watch.Start();
        DetachedFromVisualTree += (_, _) => watch.Stop();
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
        foreach (var part in new[] { _list, _preview, _fields })
            if (part.Parent is Panel p) p.Children.Remove(part);
            else if (part.Parent is ContentControl c) c.Content = null;
            else if (part.Parent is Decorator d) d.Child = null;
        _picture.MaxHeight = narrow ? 220 : double.PositiveInfinity;

        if (narrow)
        {
            _body.Child = Scroll(new StackPanel { Spacing = 14, Children = { _preview, _fields } });
            return;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("200,*,330") };
        var columns = new[] { _list, new Border { Padding = new Thickness(14, 12), Child = _preview }, Scroll(_fields) };
        for (int i = 0; i < columns.Length; i++)
        {
            Control column = i == 0 ? columns[i] : new Border { BorderBrush = Line, BorderThickness = new Thickness(1, 0, 0, 0), Child = columns[i] };
            Grid.SetColumn(column, i);
            grid.Children.Add(column);
        }
        _body.Child = grid;
    }

    private static ScrollViewer Scroll(Control c) => new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new Border { Padding = new Thickness(14, 12), Child = c } };

    // ── header and footer ─────────────────────────────────────────────────

    private Control BuildHeader()
    {
        var h = new EditorHeader();
        h.Names(nameof(Vm.WatermarkNames), nameof(Vm.SelectedWatermark), "New watermark", "The watermark to edit. It asks first when there are changes.");
        h.Button("Save", nameof(Vm.SaveCommand), "Save it in the library. Another name renames it.", go: true);
        var copy = h.Button("Save as…", "", "Save a copy under another name; this one stays as it is");
        copy.Click += (_, _) => { if (DataContext is Vm vm) EditorHeader.AskCopyName(copy, vm.SuggestedCopyName, name => vm.Save(name) ? null : vm.Status); };
        Bind(h.Button("Revert", nameof(Vm.RevertCommand), "Back to the watermark as it is saved"), IsEnabledProperty, nameof(Vm.HasChanges));
        h.More("New, import, delete", () =>
        {
            var menu = new MenuFlyout();
            if (DataContext is not Vm vm) return menu;
            EditorHeader.Item(menu, "New", vm.NewBlankCommand, "Start a new watermark");
            EditorHeader.Item(menu, "Import…", vm.ImportCommand, "Import watermarks from a JSON file, one or many");
            EditorHeader.Item(menu, "Delete…", vm.DeleteCommand, "Delete this watermark; it asks first");
            ((MenuItem)menu.Items[2]!).IsEnabled = vm.IsSaved;
            return menu;
        });
        return h;
    }

    private static Control BuildFoot()
    {
        var changed = Text(nameof(Vm.ChangeText), Warn);
        Shown(changed, nameof(Vm.ChangeText));
        var status = Text(nameof(Vm.Status), Good);
        Bind(status, TextBlock.ForegroundProperty, nameof(Vm.StatusIsWarning), new FuncValueConverter<bool, IBrush>(w => w ? Warn : Good));
        Shown(status, nameof(Vm.Status));
        var command = Text(nameof(Vm.CommandText), Dim);
        command.FontFamily = new FontFamily("Consolas, monospace");
        ToolTip.SetTip(command, "Batch commands take the watermark by its name");
        var copy = new Button { Classes = { "action", "neutral" }, Content = "Copy", VerticalAlignment = VerticalAlignment.Center };
        Bind(copy, Button.CommandProperty, nameof(Vm.CopyCommand));
        Bind(copy, IsEnabledProperty, nameof(Vm.IsSaved));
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

    // ── the library ───────────────────────────────────────────────────────

    private static Control BuildList()
    {
        var search = new TextBox { PlaceholderText = "Search watermarks", Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetName(search, "Search watermarks");
        Bind(search, TextBox.TextProperty, nameof(Vm.Search), twoWay: true);

        var rows = new ListBox
        {
            Background = Brushes.Transparent, BorderThickness = default, Padding = default,
            ItemTemplate = new FuncDataTemplate<WatermarkRow>((r, _) => r == null ? null : new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = r.Name, Foreground = Plain, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = r.Text, Foreground = Dim, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis },
                },
            }),
        };
        AutomationProperties.SetName(rows, "Saved watermarks");
        ScrollViewer.SetHorizontalScrollBarVisibility(rows, ScrollBarVisibility.Disabled);
        Bind(rows, ItemsControl.ItemsSourceProperty, nameof(Vm.Rows));
        Bind(rows, SelectingItemsControl.SelectedItemProperty, nameof(Vm.SelectedRow), twoWay: true);
        rows.ContainerPrepared += (_, e) => { if (e.Container is ListBoxItem i) { i.Padding = new Thickness(8, 5); AutomationProperties.SetName(i, (e.Container.DataContext as WatermarkRow)?.Name ?? ""); } };

        var note = Text(nameof(Vm.ListNote), Dim);
        Shown(note, nameof(Vm.ListNote));
        note.Margin = new Thickness(4);

        Button Act(string text, string command, string tip)
        {
            var b = new Button { Classes = { "action", "neutral" }, Content = text };
            Bind(b, Button.CommandProperty, command);
            ToolTip.SetTip(b, tip);
            return b;
        }
        var foot = new WrapPanel { ItemSpacing = 8, LineSpacing = 4, Margin = new Thickness(0, 8, 0, 0), Children = { Act("+ New", nameof(Vm.NewBlankCommand), "Start a new watermark"), Act("Import…", nameof(Vm.ImportCommand), "Import watermarks from a JSON file, one or many") } };
        DockPanel.SetDock(search, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        DockPanel.SetDock(note, Dock.Top);
        return new DockPanel { Margin = new Thickness(10, 12), Children = { search, foot, note, rows } };
    }

    // ── the picture ───────────────────────────────────────────────────────

    private Control BuildPreview()
    {
        Bind(_picture, Image.SourceProperty, nameof(Vm.Picture));
        AutomationProperties.SetName(_picture, "The watermark on a picture");
        RenderOptions.SetBitmapInterpolationMode(_picture, global::Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        var on = new SegChoice();
        AutomationProperties.SetName(on, "Show it on");
        Bind(on, SegChoice.ItemsSourceProperty, nameof(Vm.PreviewChoices));
        Bind(on, SegChoice.SelectedItemProperty, nameof(Vm.PreviewOn), twoWay: true);
        var note = Text(nameof(Vm.PictureNote), Dim);
        note.FontSize = 11;
        var live = Check("Also show on the live render", nameof(Vm.LivePreview), "The render shows what you edit until this editor closes. It turns the watermark on for that time.");
        var below = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 0, 0), Children = { on, note, live } };
        // The choices follow the picture, however tall it is.
        Grid.SetRow(below, 1);
        return new Grid { RowDefinitions = new RowDefinitions("*,Auto"), VerticalAlignment = VerticalAlignment.Top, Children = { new Border { MinHeight = 90, Child = _picture }, below } };
    }

    // ── the fields ────────────────────────────────────────────────────────

    private Control BuildFields()
    {
        _top = Box(nameof(Vm.Text), "Top text");
        var data = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { ItemSpacing = 4, LineSpacing = 4 }),
            ItemTemplate = new FuncDataTemplate<string>((f, _) =>
            {
                if (f == null) return null;
                var b = new Button { Classes = { "pill" }, Content = f };
                AutomationProperties.SetName(b, "Insert " + f);
                ToolTip.SetTip(b, "Puts this field in the top text at the cursor. Each picture shows its own value.");
                b.Click += (_, _) => Insert(f);
                return b;
            }),
        };
        Bind(data, ItemsControl.ItemsSourceProperty, nameof(Vm.DataFields));

        var text = new ColorField("Text colour", alpha: false);
        text.Bind(ColorField.ColorProperty, new AvBinding(nameof(Vm.TextColor)) { Mode = AvBindingMode.TwoWay });

        var justifyLabel = "Justify";
        var justify = new SegChoice();
        AutomationProperties.SetName(justify, justifyLabel);
        Bind(justify, SegChoice.ItemsSourceProperty, nameof(Vm.JustifyChoices));
        Bind(justify, SegChoice.SelectedItemProperty, nameof(Vm.JustifyChoice), twoWay: true);

        return new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Heading("IDENTITY"),
                Row("Name", Box(nameof(Vm.Name), "Name")),
                Row("Top text", _top, Small("Insert picture data:"), data),
                Small("The program and version line under it is always drawn. Only the top line and the look are yours."),
                Heading("COLOURS"),
                Row("Text", text),
                Row("Highlight", Optional("Highlight", nameof(Vm.UseHighlight), nameof(Vm.HighlightColor), "The shadow behind the letters. Off: dark or light, whichever can be read.")),
                Row("Background", Optional("Background", nameof(Vm.UseBackground), nameof(Vm.BackgroundColor), "A filled box behind the text")),
                Heading("PLACEMENT"),
                Row("Edge", new EdgeChoice { [!EdgeChoice.EdgeProperty] = new AvBinding(nameof(Vm.Placement)) { Mode = AvBindingMode.TwoWay }, [!EdgeChoice.JustifyProperty] = new AvBinding(nameof(Vm.Justify)) }),
                Row(justifyLabel, justify),
            },
        };
    }

    private static Control Optional(string name, string use, string color, string tip)
    {
        var on = new CheckBox { MinWidth = 0, Margin = new Thickness(0, 0, 4, 0) };
        AutomationProperties.SetName(on, name);
        ToolTip.SetTip(on, tip);
        Bind(on, ToggleButton.IsCheckedProperty, use, twoWay: true);
        var field = new ColorField(name + " colour", alpha: true);
        field.Bind(ColorField.ColorProperty, new AvBinding(color) { Mode = AvBindingMode.TwoWay });
        Bind(field, IsEnabledProperty, use);
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { on, field } };
    }

    // #1546: put the clicked data field into the top text at its cursor.
    private void Insert(string field)
    {
        if (DataContext is not Vm vm) return;
        int caret = vm.InsertField(field, _top.CaretIndex);
        _top.CaretIndex = caret;
        _top.Focus();
    }

    // ── small parts ───────────────────────────────────────────────────────

    private static Control Row(string label, params Control[] fields)
    {
        var stack = new StackPanel { Spacing = 4 };
        foreach (var f in fields) stack.Children.Add(f);
        Grid.SetColumn(stack, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("94,*"), Children = { new TextBlock { Text = label, Margin = new Thickness(0, 6, 8, 0), Foreground = Plain }, stack } };
    }

    private static Control Heading(string title) => new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Dim, LetterSpacing = 1, Margin = new Thickness(0, 4, 0, 0) };

    private static TextBlock Small(string text) => new() { Text = text, Foreground = Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap };

    private static TextBlock Text(string path, IBrush brush)
    {
        var t = new TextBlock { Foreground = brush, TextWrapping = TextWrapping.Wrap };
        Bind(t, TextBlock.TextProperty, path);
        return t;
    }

    private static TextBox Box(string path, string name)
    {
        var b = new TextBox();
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

    private static void Bind(Control c, AvaloniaProperty property, string path, IValueConverter? converter = null, bool twoWay = false)
        => c.Bind(property, new AvBinding(path) { Converter = converter, Mode = twoWay ? AvBindingMode.TwoWay : AvBindingMode.Default });
}

/// <summary>#2497 — a small picture with its four edges as buttons, and the mark where the watermark lies.</summary>
public sealed class EdgeChoice : UserControl
{
    public static readonly StyledProperty<WatermarkPlacement> EdgeProperty =
        AvaloniaProperty.Register<EdgeChoice, WatermarkPlacement>(nameof(Edge), WatermarkPlacement.Bottom, defaultBindingMode: AvBindingMode.TwoWay);

    public static readonly StyledProperty<WatermarkJustify> JustifyProperty =
        AvaloniaProperty.Register<EdgeChoice, WatermarkJustify>(nameof(Justify), WatermarkJustify.Right);

    public WatermarkPlacement Edge { get => GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }
    public WatermarkJustify Justify { get => GetValue(JustifyProperty); set => SetValue(JustifyProperty, value); }

    private readonly RadioButton[] _edges = new RadioButton[4];
    private readonly Border _mark = new() { Width = 26, Height = 8, CornerRadius = new CornerRadius(1), Background = Brush.Parse("#C8C864"), Margin = new Thickness(3) };
    private readonly string _group = "edge" + Guid.NewGuid().ToString("N");

    public EdgeChoice()
    {
        Classes.Add("ffr");
        HorizontalAlignment = HorizontalAlignment.Left;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,84,Auto"), RowDefinitions = new RowDefinitions("Auto,54,Auto"), RowSpacing = 3, ColumnSpacing = 3 };
        void Add(WatermarkPlacement edge, int row, int column)
        {
            var b = new RadioButton { Classes = { "seg" }, Content = edge.ToString(), GroupName = _group };
            var box = new Border { Classes = { "segbar" }, Child = b, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, edge + " edge");
            b.IsCheckedChanged += (_, _) => { if (b.IsChecked == true) Edge = edge; };
            Grid.SetRow(box, row);
            Grid.SetColumn(box, column);
            _edges[(int)edge] = b;
            grid.Children.Add(box);
        }
        Add(WatermarkPlacement.Top, 0, 1);
        Add(WatermarkPlacement.Left, 1, 0);
        Add(WatermarkPlacement.Right, 1, 2);
        Add(WatermarkPlacement.Bottom, 2, 1);
        var picture = new Border { BorderBrush = Brush.Parse("#5A5A5A"), BorderThickness = new Thickness(1), Background = Brush.Parse("#101010"), Child = _mark };
        Grid.SetRow(picture, 1);
        Grid.SetColumn(picture, 1);
        grid.Children.Add(picture);
        Content = grid;
        Show();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EdgeProperty || change.Property == JustifyProperty) Show();
    }

    private void Show()
    {
        if (_edges[(int)Edge] is not { } on) return;
        on.IsChecked = true;
        bool side = Edge is WatermarkPlacement.Left or WatermarkPlacement.Right;
        _mark.HorizontalAlignment = Edge == WatermarkPlacement.Left ? HorizontalAlignment.Left : Edge == WatermarkPlacement.Right ? HorizontalAlignment.Right
            : Justify switch { WatermarkJustify.Left => HorizontalAlignment.Left, WatermarkJustify.Center => HorizontalAlignment.Center, _ => HorizontalAlignment.Right };
        _mark.VerticalAlignment = !side ? (Edge == WatermarkPlacement.Top ? VerticalAlignment.Top : VerticalAlignment.Bottom)
            : Justify switch { WatermarkJustify.Left => VerticalAlignment.Top, WatermarkJustify.Center => VerticalAlignment.Center, _ => VerticalAlignment.Bottom };
    }
}
