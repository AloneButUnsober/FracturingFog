// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using FracturingFog.Abstractions;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>#2484 (design board 73): a drawer with tabs under a code box, for what is read and not edited. Its height is
/// a share of the space, set by dragging the line above it; hidden, only the row of tabs is left. Height, tab and
/// hidden or not are kept for each window that has one, in drawers.json under the data folder.</summary>
public sealed class BottomDrawer : UserControl
{
    private const string FileName = "drawers.json";

    public sealed record Saved
    {
        public bool Open { get; init; } = true;
        public string? Tab { get; init; }
        /// <summary>Part of the height, 0 to 1.</summary>
        public double Share { get; init; } = 0.35;
    }

    private static Dictionary<string, Saved>? s_saved;

    private static Dictionary<string, Saved> All
    {
        get
        {
            if (s_saved != null) return s_saved;
            try
            {
                string path = AppDataPaths.Combine(FileName);
                if (File.Exists(path)) s_saved = JsonSerializer.Deserialize<Dictionary<string, Saved>>(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
            return s_saved ??= new();
        }
    }

    /// <summary>Tests: read the file again.</summary>
    internal static void Reload() => s_saved = null;

    private sealed record Tab(string Key, ToggleButton Button, TextBlock Count, Control Content);

    private static readonly IBrush Line = new SolidColorBrush(Color.Parse("#2A2A2A"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    private static readonly IBrush Yellow = new SolidColorBrush(Color.Parse("#FFCC00"));

    private readonly string _key;
    private readonly RowDefinition _main = new() { MinHeight = 80 }, _content = new();
    private readonly Thumb _line = new()
    {
        Height = 5, Cursor = new Cursor(StandardCursorType.SizeNorthSouth), Focusable = true,
        Template = new FuncControlTemplate<Thumb>((_, _) => new Border { Background = Line }),
    };
    private readonly StackPanel _tabRow = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly ContentControl _noticeOpen = new(), _noticeHidden = new();
    private Control? _notice;
    private readonly ContentControl _body = new();
    private readonly Button _hide = new() { Classes = { "pill" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Tab> _tabs = new();
    private Saved _state;

    /// <param name="main">What the drawer is under.</param>
    /// <param name="key">The window, in the saved file. Never rename.</param>
    public BottomDrawer(Control main, string key)
    {
        _key = key;
        _state = All.GetValueOrDefault(key) ?? new();
        if (!(_state.Share is > 0 and < 1)) _state = _state with { Share = new Saved().Share };

        var strip = new DockPanel { LastChildFill = true, Margin = new Thickness(6, 2) };
        DockPanel.SetDock(_hide, Dock.Right);
        strip.Children.Add(_hide);
        // Too narrow for all the tabs: they scroll, "hide" stays.
        strip.Children.Add(new ScrollViewer
        {
            Content = _tabRow, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        _hide.Click += (_, _) => IsOpen = !IsOpen;
        ToolTip.SetTip(_line, "Drag to change the height");
        AutomationProperties.SetName(_line, "Height of the drawer");
        _line.DragDelta += (_, e) => Resize(-e.Vector.Y);
        _line.DragCompleted += (_, _) => Set(_state with { Share = _share });
        _line.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down)) return;
            e.Handled = true;
            Resize(e.Key == Key.Up ? 20 : -20);
            Set(_state with { Share = _share });
        };

        // The tabs and the notice have rows of their own that are always Auto. In one row with the content, which
        // changes between a share and nothing, they kept their old size when a text changed at the same time
        // (Avalonia 12.2.2: a grid row that changes between * and Auto).
        var tabs = new Border { Child = strip, BorderBrush = Line, BorderThickness = new Thickness(0, 1), Background = new SolidColorBrush(Color.Parse("#1B1B1B")) };
        var grid = new Grid { RowDefinitions = { _main, new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), _content } };
        // The notice is under the tabs and, while the drawer is open, takes its room from the content: the tabs stay
        // where they are when it comes and goes, and a second click does not land on something else.
        DockPanel.SetDock(_noticeOpen, Dock.Top);
        var content = new DockPanel { LastChildFill = true, Children = { _noticeOpen, _body } };
        foreach (var c in new Control[] { main, _line, tabs, _noticeHidden, content })
        {
            Grid.SetRow(c, grid.Children.Count);
            grid.Children.Add(c);
        }
        Content = grid;
        Arrange();
    }

    /// <summary>A line under the tabs, also while the drawer is hidden, such as the first problem while its tab does not show.</summary>
    public Control? Notice
    {
        get => _notice;
        set { _notice = value; PlaceNotice(); }
    }

    public bool IsOpen
    {
        get => _state.Open;
        set { if (value != _state.Open) Set(_state with { Open = value }); }
    }

    /// <summary>Key of the tab in front, also while the drawer is hidden.</summary>
    public string? Selected => (_tabs.FirstOrDefault(t => t.Key == _state.Tab) ?? _tabs.FirstOrDefault())?.Key;

    /// <summary>The tab can be read: it is in front and the drawer is open.</summary>
    public bool Shows(string tab) => IsOpen && Selected == tab;

    /// <summary>Another tab, or hidden or shown.</summary>
    public event Action? Changed;

    /// <summary>The first tab added is in front until the user picks one.</summary>
    public void Add(string key, string title, Control content, string tip)
    {
        var count = new TextBlock { Foreground = Yellow, FontWeight = FontWeight.SemiBold, IsVisible = false };
        var b = new ToggleButton
        {
            Classes = { "drawertab" },
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = title }, count } },
        };
        AutomationProperties.SetName(b, title);
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => Show(key);
        _tabs.Add(new Tab(key, b, count, content));
        _tabRow.Children.Add(b);
        Arrange();
    }

    /// <summary>The number beside a tab's name; 0 shows none.</summary>
    public void SetCount(string tab, int n)
    {
        var t = _tabs.First(x => x.Key == tab);
        t.Count.Text = n.ToString();
        t.Count.IsVisible = n > 0;
    }

    /// <summary>Opens the drawer at this tab.</summary>
    public void Show(string tab) => Set(_state with { Open = true, Tab = tab });

    private void PlaceNotice()
    {
        var (to, from) = _state.Open ? (_noticeOpen, _noticeHidden) : (_noticeHidden, _noticeOpen);
        from.Content = null;
        to.Content = _notice;
    }

    private double _share;

    private void Resize(double by)
    {
        double all = _main.ActualHeight + _content.ActualHeight;
        if (all <= _main.MinHeight + _content.MinHeight) return;
        _share = Math.Clamp(_content.ActualHeight + by, _content.MinHeight, all - _main.MinHeight) / all;
        _main.Height = new GridLength(1 - _share, GridUnitType.Star);
        _content.Height = new GridLength(_share, GridUnitType.Star);
    }

    private void Set(Saved s)
    {
        bool same = s == _state;
        _state = s;
        Arrange();   // also when nothing changed: a click on the tab in front has switched its button off
        if (same) return;
        All[_key] = s;
        try { File.WriteAllText(AppDataPaths.Combine(FileName), JsonSerializer.Serialize(All)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Changed?.Invoke();
    }

    private void Arrange()
    {
        bool open = _state.Open;
        _share = _state.Share;
        _main.Height = new GridLength(open ? 1 - _share : 1, GridUnitType.Star);
        _content.Height = open ? new GridLength(_share, GridUnitType.Star) : new GridLength(0);
        _content.MinHeight = open ? 60 : 0;
        _line.IsVisible = open;
        PlaceNotice();
        foreach (var t in _tabs) t.Button.IsChecked = open && t.Key == Selected;
        // What does not show is not in the window, so that it neither measures nor listens.
        _body.Content = open ? _tabs.FirstOrDefault(t => t.Key == Selected)?.Content : null;
        _hide.Content = open ? "▾ Hide" : "▴ Show";
        ToolTip.SetTip(_hide, open ? "Hide the drawer; its tabs stay" : "Show the drawer");
    }
}
