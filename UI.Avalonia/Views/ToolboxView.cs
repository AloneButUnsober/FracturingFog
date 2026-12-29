// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2480: the toolbox (board 55): the Control Center's sections as a column of icons, a menu per icon, and the
// user's shortcuts below a line. Its buttons do not take the keyboard; that stays with the picture.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

internal sealed class ToolboxView : Panel
{
    private const double Cell = 36;
    private static readonly IBrush Text = Brush.Parse("#DCDCDC"), Dim = Brush.Parse("#9B9B9B"), Yellow = Brush.Parse("#C8C864"), Dark = Brush.Parse("#161616"), Line = Brush.Parse("#3A3A3A");

    private readonly ShellViewModel _shell;
    private readonly PickerPanels _panels;
    private readonly ToolboxViewModel _box;
    private readonly WrapPanel _icons = new() { Orientation = Orientation.Vertical };
    private readonly Border _back = new();
    private readonly List<(Button Button, ControlCenterSection Section)> _sections = [];
    private readonly List<(Button Button, ShellAction Action)> _shortcuts = [];
    private readonly Button _fold;
    private readonly List<MenuFlyout> _open = [];
    private ControlCenterSection? _menuOf;

    internal IReadOnlyList<MenuFlyout> OpenMenus => _open;

    public Border Grip { get; }

    /// <summary>A menu has closed, or a shortcut has run.</summary>
    public event Action? Done;

    public ToolboxView(ShellViewModel shell, PickerPanels panels)
    {
        _shell = shell;
        _panels = panels;
        _box = shell.Toolbox;
        Controls.Help.SetTopic(this, "toolbox");
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Grip = new Border
        {
            Name = "ToolboxGrip",
            Height = 18,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = new Path
            {
                Data = Geometry.Parse("M0,0h2v2h-2z M4,0h2v2h-2z M8,0h2v2h-2z M12,0h2v2h-2z M0,4h2v2h-2z M4,4h2v2h-2z M8,4h2v2h-2z M12,4h2v2h-2z"),
                Fill = Dim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        ToolTip.SetTip(Grip, "Drag to move the toolbox");
        _fold = Plain("ToolboxFold", 20);
        _fold.Click += (_, _) => _box.IsFolded = !_box.IsFolded;
        DockPanel.SetDock(Grip, Dock.Top);
        DockPanel.SetDock(_fold, Dock.Bottom);
        Children.Add(_back);
        Children.Add(new DockPanel { Margin = new Thickness(5, 3), Children = { Grip, _fold, _icons } });
        LieOnPicture(true);
        Fill();
        PointerEntered += (_, _) => Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _box.PropertyChanged += OnBox;
        _shell.Main.PropertyChanged += OnMain;
        _panels.SectionsChanged += Refresh;
        Fill();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _box.PropertyChanged -= OnBox;
        _shell.Main.PropertyChanged -= OnMain;
        _panels.SectionsChanged -= Refresh;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnBox(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ToolboxViewModel.Shortcuts) or nameof(ToolboxViewModel.IsFolded)) Fill();
        else if (e.PropertyName == nameof(ToolboxViewModel.Place)) Refresh();
    }

    private void OnMain(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedFractalType)) Refresh();
    }

    /// <summary>Glass on the picture; nothing to see through to in a window of its own.</summary>
    public void LieOnPicture(bool on)
    {
        _back.Child = on ? new Glass { Padding = default } : null;
        (_back.Background, _back.BorderBrush, _back.BorderThickness) = on ? (null, null, default) : (Brush.Parse("#1C1C1C"), Line, new Thickness(1));
    }

    private void Fill()
    {
        _icons.Children.Clear();
        _sections.Clear();
        _shortcuts.Clear();
        if (!_box.IsFolded)
        {
            foreach (var item in ControlCenterViewModel.AllSections)
            {
                var b = Plain("Toolbox" + item.Section, Cell);
                b.Content = new TextBlock { Text = item.Glyph, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center };
                Named(b, item.Label);
                Controls.Help.SetTopic(b, TopicOf(item.Section));
                b.Click += (_, _) => OpenMenu(b, item);
                _sections.Add((b, item.Section));
                _icons.Children.Add(b);
            }
            _icons.Children.Add(new Border { Height = 1, Width = 24, Margin = new Thickness(0, 4), Background = Line });
            foreach (var a in _box.Shortcuts)
            {
                var b = Plain("Shortcut-" + a.Key, Cell);
                var name = new TextBlock { Text = ToolboxViewModel.Initials(a.Title), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                b.Padding = default;
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.VerticalContentAlignment = VerticalAlignment.Stretch;
                b.Content = new Panel { Children = { new Rectangle { Stroke = Yellow, StrokeThickness = 1, StrokeDashArray = [3, 2], RadiusX = 5, RadiusY = 5, Margin = new Thickness(1) }, name } };
                Named(b, $"{ControlCenterViewModel.LabelFor(a.Section)} ▸ {a.Title}", "Right-click to remove it");
                Controls.Help.SetTopic(b, TopicOf(a.Section));
                b.Click += (_, _) => Run(a);
                var remove = new MenuItem { Header = "Remove from the toolbox" };
                remove.Click += (_, _) => _box.RemoveShortcut(a);
                b.ContextFlyout = Closing(new MenuFlyout { Items = { remove } });
                _shortcuts.Add((b, a));
                _icons.Children.Add(b);
            }
            var add = Plain("ToolboxAdd", 26);
            add.Content = new TextBlock { Text = "+", FontSize = 14, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center };
            Named(add, "Add a shortcut");
            add.Click += (_, _) => Show(AddMenu(), add);
            _icons.Children.Add(add);
        }
        Refresh();
    }

    /// <summary>What is open, on, or not for this fractal type.</summary>
    public void Refresh()
    {
        Named(_fold, _box.IsFolded ? "Unfold the toolbox" : "Fold the toolbox");
        _fold.Content = new TextBlock { Text = _box.IsFolded != _box.Place.Right ? "›" : "‹", FontSize = 14, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var (b, s) in _sections) Light(b, _menuOf == s || _panels.IsSectionOpen(s));
        foreach (var (b, a) in _shortcuts)
        {
            Light(b, a.IsOn?.Invoke() == true);
            b.Opacity = a.CanRun ? 1 : 0.4;
        }
    }

    private static void Light(Button b, bool on)
    {
        b.Background = on ? Yellow : Brushes.Transparent;
        b.Foreground = on ? Dark : Text;
    }

    private static Button Plain(string name, double height) => new()
    {
        Name = name, Width = Cell, Height = height, MinHeight = 0, Padding = default, Focusable = false,
        Background = Brushes.Transparent, Foreground = Text, BorderThickness = default, CornerRadius = new CornerRadius(5),
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
    };

    private static void Named(Button b, string name, string? more = null)
    {
        AutomationProperties.SetName(b, name);
        ToolTip.SetTip(b, more == null ? name : name + "\n" + more);
    }

    internal static string TopicOf(ControlCenterSection s) => s switch
    {
        ControlCenterSection.ThisFractal => "type.current",
        ControlCenterSection.Command => "form.command",
        _ => "cc." + s.ToString().ToLowerInvariant(),
    };

    // ── menus ─────────────────────────────────────────────────────────────

    private void OpenMenu(Button icon, ControlCenterNavItem section)
    {
        _menuOf = section.Section;
        Refresh();
        Show(SectionMenu(section), icon);
    }

    private void Show(MenuFlyout menu, Control at)
    {
        menu.Placement = _box.Place.Right ? PlacementMode.LeftEdgeAlignedTop : PlacementMode.RightEdgeAlignedTop;
        Closing(menu).ShowAt(at);
    }

    private MenuFlyout Closing(MenuFlyout menu)
    {
        menu.Opened += (_, _) => _open.Add(menu);
        menu.Closed += (_, _) => { _open.Remove(menu); _menuOf = null; Refresh(); Done?.Invoke(); };
        return menu;
    }

    private void Run(ShellAction a)
    {
        if (a.CanRun) a.Command.Run();
        Refresh();
        Done?.Invoke();
    }

    internal MenuFlyout SectionMenu(ControlCenterNavItem section)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuItem { Header = new TextBlock { Text = section.Label.ToUpperInvariant(), FontWeight = FontWeight.Bold, FontSize = 11, Foreground = Dim }, IsHitTestVisible = false, Focusable = false });
        Nest(menu.Items, _shell.Actions.Where(a => a.Section == section.Section), a =>
        {
            var item = new MenuItem { Header = a.Title, IsEnabled = a.CanRun, IsChecked = a.IsOn?.Invoke() == true, ToggleType = a.IsOn != null ? MenuItemToggleType.CheckBox : MenuItemToggleType.None };
            item.Click += (_, _) => Run(a);
            ToolTip.SetTip(item, _box.IsShortcut(a) ? "In the toolbox" : "Right-click: add to the toolbox");
            item.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (!e.GetCurrentPoint(item).Properties.IsRightButtonPressed) return;
                e.Handled = true;
                menu.Hide();
                _box.AddShortcut(a);
            }, RoutingStrategies.Tunnel);
            return item;
        });
        if (menu.Items.Count > 1) menu.Items.Add(new Separator());
        var open = new MenuItem { Header = $"Open {section.Label} panel" };
        open.Click += (_, _) => _panels.Section(section.Section).Open(this);
        var pop = new MenuItem { Header = "Pop out as window" };
        pop.Click += (_, _) => { _panels.Section(section.Section).Close(); ControlCenterDetachService.Open(section.Section, _shell.EnsureControlCenter()); };
        menu.Items.Add(open);
        menu.Items.Add(pop);
        return menu;
    }

    internal MenuFlyout AddMenu()
    {
        var menu = new MenuFlyout();
        foreach (var s in ControlCenterViewModel.AllSections)
        {
            var actions = _shell.Actions.Where(a => a.Section == s.Section && !_box.IsShortcut(a)).ToList();
            if (actions.Count == 0) continue;
            var sub = new MenuItem { Header = s.Label };
            Nest(sub.Items, actions, a =>
            {
                var item = new MenuItem { Header = a.Title };
                item.Click += (_, _) => _box.AddShortcut(a);
                return item;
            });
            menu.Items.Add(sub);
        }
        return menu;
    }

    private static void Nest(ItemCollection into, IEnumerable<ShellAction> actions, Func<ShellAction, MenuItem> make)
    {
        var groups = new Dictionary<string, MenuItem>();
        foreach (var a in actions)
        {
            if (a.Group == null) { into.Add(make(a)); continue; }
            if (!groups.TryGetValue(a.Group, out var g)) into.Add(groups[a.Group] = g = new MenuItem { Header = a.Group });
            g.Items.Add(make(a));
        }
    }
}
