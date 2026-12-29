// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>A problem in a text of a code editor.</summary>
/// <param name="Line">From 1; 0 when the problem has no place in the text.</param>
/// <param name="Suggestion">What *Apply fix* puts in place of the span.</param>
/// <param name="Start">The span in the text; a length of 0 underlines nothing.</param>
/// <param name="IsHint">The text works, and could be better.</param>
public sealed record CodeProblem(int Line, int Column, string Message, string? Suggestion, int Start, int Length, bool IsHint = false)
{
    public string Where => Line > 0 ? $"{Line}:{Column}" : "";
    public bool HasFix => Suggestion != null;

    /// <summary>A problem with a span of the text; the line and column come from it.</summary>
    public static CodeProblem At(string text, int start, int length, string message, string? suggestion, bool isHint = false)
    {
        if (length <= 0) return new(0, 0, message, suggestion, 0, 0, isHint);
        start = Math.Clamp(start, 0, text.Length);
        int lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        return new(text.AsSpan(0, start).Count('\n') + 1, start - lineStart + 1, message, suggestion, start, length, isHint);
    }
}

public enum CodeStatus { Good, Busy, Warning }

/// <summary>#2491 (design boards 40, 41, 63 and 68): the layout that the windows with a code box share. Under the host's
/// header it has the code with a banner above, a drawer (Problems, and what the host adds) and a status line below; the
/// host's inspector; and the render, by the width of the window:
/// <list type="bullet">
/// <item>Docked: code | render | inspector.</item>
/// <item>Floating: a line about the render's own window, then code | inspector.</item>
/// <item>Compact: the inspector, with a button to the code and back.</item>
/// </list>
/// Ctrl+Enter applies the text, Ctrl+. applies the fix of the first problem that has one. The host passes the calls of
/// <see cref="IDockedRenderClient"/> on to it.</summary>
public sealed class CodeEditorShell : UserControl, IDockedRenderClient
{
    /// <summary>The code column beside the docked render.</summary>
    public const double CodeWidth = 560;
    /// <summary>The inspector column.</summary>
    public const double InspectorWidth = 400;
    /// <summary>Key of the tab that every host has.</summary>
    public const string ProblemsTab = "problems";

    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9B9B9B"));
    private static readonly IBrush Rule = new SolidColorBrush(Color.Parse("#2E2E2E"));
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FFCC00"));   // yellow, not red (colour-blind safe)
    private static readonly IBrush Good = new SolidColorBrush(Color.Parse("#85F2BB"));
    private static readonly FontFamily Mono = new("Consolas, Cascadia Mono, monospace");

    private readonly string _window;
    private readonly ContentControl _host = new();
    private readonly Control _header, _inspector, _codePane;
    private readonly TextBlock _noProblems = new() { Text = "No problems.", Foreground = Dim, Margin = new Thickness(12, 10) };
    private readonly ItemsControl _problemRows;
    private readonly TextBlock _banner = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Border _bannerBox;
    private readonly TextBlock _status = new() { FontSize = 11, Foreground = Dim, TextTrimming = TextTrimming.CharacterEllipsis };
    private ObservableCollection<CodeProblem>? _problems;
    private Control? _start;
    private DockedRenderFrame? _frame;
    private DockedRenderMode _mode = (DockedRenderMode)(-1);
    private bool _compactShowsCode;

    /// <param name="key">The window, in the saved files of the code box and the drawer. Never rename.</param>
    /// <param name="window">Its name in tooltips, such as "the Physics Lab".</param>
    /// <param name="header">Which saved text, what to do with it, and Apply.</param>
    /// <param name="inspector">What is edited beside the text.</param>
    public CodeEditorShell(string key, string window, DslLanguage language, Control header, Control inspector)
    {
        _window = window;
        _header = header;
        _inspector = inspector;
        Editor = new DslCodeEditor
        {
            Language = language, PrefsKey = key, AcceptsReturn = true,
            FontFamily = Mono, Background = new SolidColorBrush(Color.Parse("#151515")), Foreground = Brushes.White,
        };
        _bannerBox = new Border { Child = _banner, IsVisible = false, Padding = new Thickness(10, 6), Background = new SolidColorBrush(Color.Parse("#2A2410")) };
        _problemRows = new ItemsControl { ItemTemplate = new FuncDataTemplate<CodeProblem>((p, _) => ProblemRow(p), true), Margin = new Thickness(10, 4) };
        ProblemsPane = new ScrollViewer
        {
            Content = new StackPanel { Children = { _noProblems, _problemRows } }, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Drawer = new BottomDrawer(Editor, key);
        Drawer.Add(ProblemsTab, "Problems", ProblemsPane, "What is wrong with the text, with line and column");
        Drawer.Changed += SyncNotice;

        var code = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_bannerBox, Dock.Top);
        code.Children.Add(_bannerBox);
        var footer = new Border { Child = _status, Padding = new Thickness(10, 4), Background = new SolidColorBrush(Color.Parse("#161616")) };
        DockPanel.SetDock(footer, Dock.Bottom);
        code.Children.Add(footer);
        code.Children.Add(Drawer);
        _codePane = code;
        Content = _host;

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Enter, KeyModifiers.Control), Command = new Run(() => Apply?.Invoke()) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.OemPeriod, KeyModifiers.Control), Command = new Run(() => ApplyFix?.Invoke()) });
        Loaded += (_, _) =>
        {
            if (_mode == (DockedRenderMode)(-1)) ApplyRenderMode(DockedRenderLayout.ModeFor(Bounds.Width, DockPreference.Auto));
        };
    }

    public DslCodeEditor Editor { get; }

    /// <summary>The host adds its tabs after Problems.</summary>
    public BottomDrawer Drawer { get; }

    /// <summary>For its help topic, which the line under the drawer's tabs has too.</summary>
    public Control ProblemsPane { get; }

    /// <summary>In a narrow window the code is in front at first, and not the inspector.</summary>
    public bool CodeFirst { init => _compactShowsCode = value; }

    /// <summary>What the code column holds, in the tooltip of the button that opens it in a narrow window.</summary>
    public string CodeColumnHolds { get; init; } = "the text and its problems";

    /// <summary>#2498 — above the render: between the columns when it is docked, else below the header.</summary>
    public Control? RenderTop { get; init; }

    public Action? Apply { get; set; }
    public Action? ApplyFix { get; set; }

    /// <summary>The first one is underlined in the code.</summary>
    public ObservableCollection<CodeProblem>? Problems
    {
        get => _problems;
        set
        {
            if (_problems != null) _problems.CollectionChanged -= OnProblemsChanged;
            _problems = value;
            _problemRows.ItemsSource = value;
            if (value != null) value.CollectionChanged += OnProblemsChanged;
            OnProblemsChanged(null, null);
        }
    }

    /// <summary>Shown in place of everything else, the header too.</summary>
    public Control? Start
    {
        get => _start;
        set
        {
            if (ReferenceEquals(value, _start)) return;
            _start = value;
            Rebuild();
        }
    }

    /// <summary>A line above the code; empty hides it.</summary>
    public void SetBanner(string? text, bool warning)
    {
        _banner.Text = text;
        _banner.Foreground = warning ? Warn : Dim;
        _bannerBox.IsVisible = !string.IsNullOrEmpty(text);
    }

    /// <summary>The line below the drawer.</summary>
    public void SetStatus(string? text, CodeStatus status)
    {
        _status.Text = text;
        _status.Foreground = status switch { CodeStatus.Good => Good, CodeStatus.Busy => Dim, _ => Warn };
    }

    // ── Problems ──

    private void OnProblemsChanged(object? sender, NotifyCollectionChangedEventArgs? e)
    {
        var first = _problems?.FirstOrDefault();
        if (first is { Length: > 0 }) Editor.ShowError(first.Start, first.Length, first.Message, !first.IsHint);
        else Editor.ClearError();
        int n = _problems?.Count ?? 0;
        Drawer.SetCount(ProblemsTab, n);
        _noProblems.IsVisible = n == 0;
        SyncNotice();
    }

    // #2484 — a problem and its fix are in view also while the Problems tab is not.
    private void SyncNotice()
    {
        if (_problems is not { Count: > 0 } problems || Drawer.Shows(ProblemsTab)) { Drawer.Notice = null; return; }
        var line = new DockPanel { LastChildFill = true };
        if (problems.Count > 1)
        {
            var more = new Button { Classes = { "pill" }, Content = $"+{problems.Count - 1} more", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            ToolTip.SetTip(more, "Show all the problems");
            more.Click += (_, _) => Drawer.Show(ProblemsTab);
            DockPanel.SetDock(more, Dock.Right);
            line.Children.Add(more);
        }
        line.Children.Add(ProblemRow(problems[0]));
        var notice = new Border { Child = line, Padding = new Thickness(10, 4), BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0) };
        if (Help.GetTopic(ProblemsPane) is { } topic) Help.SetTopic(notice, topic);
        Drawer.Notice = notice;
    }

    private Control ProblemRow(CodeProblem? p)
    {
        var row = new DockPanel { LastChildFill = true };
        if (p == null) return row;
        var colour = p.IsHint ? Dim : Warn;
        var where = new TextBlock { Text = p.Where, Foreground = colour, FontFamily = Mono, Width = 54, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(where, Dock.Left);
        row.Children.Add(where);
        if (p.HasFix)
        {
            bool isLong = p.Suggestion!.Length > 40 || p.Suggestion.Contains('\n');   // C#-style text is converted as a whole
            var fix = new Button { Classes = { "action", "neutral" }, Content = isLong ? "Apply fix" : $"Apply fix: {p.Suggestion}", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            ToolTip.SetTip(fix, isLong ? $"Put this in place of the underlined text (Ctrl+.):\n{p.Suggestion}" : "Put the suggestion in place of the name (Ctrl+.)");
            fix.Click += (_, _) => ApplyFix?.Invoke();
            DockPanel.SetDock(fix, Dock.Right);
            row.Children.Add(fix);
        }
        row.Children.Add(new SelectableTextBlock { Text = p.Message, TextWrapping = TextWrapping.Wrap, Foreground = colour });
        return row;
    }

    // ── Layout ──

    public void AttachFrame(DockedRenderFrame frame) => _frame = frame;

    public void ApplyRenderMode(DockedRenderMode mode)
    {
        if (mode == _mode) return;
        _mode = mode;
        Rebuild();
    }

    private void Rebuild()
    {
        if (_mode == (DockedRenderMode)(-1)) return;
        foreach (var c in new[] { _header, _codePane, _inspector }) Detach(c);
        if (_frame != null) Detach(_frame.Mirror);
        if (RenderTop != null) Detach(RenderTop);
        if (_start != null) { _host.Content = _start; return; }

        var root = new DockPanel { LastChildFill = true };
        if (_mode != DockedRenderMode.Docked)
        {
            var strip = RenderStrip();
            DockPanel.SetDock(strip, Dock.Top);
            root.Children.Add(strip);
        }
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);
        if (RenderTop != null && _mode != DockedRenderMode.Docked)
        {
            DockPanel.SetDock(RenderTop, Dock.Top);
            root.Children.Add(RenderTop);
        }
        root.Children.Add(_mode switch
        {
            DockedRenderMode.Docked => BuildDocked(),
            DockedRenderMode.Compact => BuildCompact(),
            _ => BuildFloating(),
        });
        _host.Content = root;
    }

    private static void Detach(Control c)
    {
        switch (c.Parent)
        {
            case Panel p: p.Children.Remove(c); break;
            case ContentControl cc when ReferenceEquals(cc.Content, c): cc.Content = null; break;
            case Decorator d when ReferenceEquals(d.Child, c): d.Child = null; break;
            case global::Avalonia.Controls.Presenters.ContentPresenter cp when ReferenceEquals(cp.Content, c): cp.Content = null; break;
        }
    }

    private Control BuildDocked()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{CodeWidth},*,{InspectorWidth}") };
        grid.Children.Add(new Border { Child = _codePane, BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 1, 0) });
        var middle = new DockPanel { LastChildFill = true };
        Grid.SetColumn(middle, 1);
        grid.Children.Add(middle);
        if (RenderTop != null)
        {
            DockPanel.SetDock(RenderTop, Dock.Top);
            middle.Children.Add(RenderTop);
        }
        if (_frame != null)
        {
            _frame.Mirror.IsVisible = true;
            middle.Children.Add(_frame.Mirror);
        }
        grid.Children.Add(RightColumn(2));
        return grid;
    }

    private Control BuildFloating()
        => new Grid { ColumnDefinitions = new ColumnDefinitions($"*,{InspectorWidth - 20}"), Children = { _codePane, RightColumn(1) } };

    private Border RightColumn(int column)
    {
        var right = new Border { Child = _inspector, BorderBrush = Rule, BorderThickness = new Thickness(1, 0, 0, 0) };
        Grid.SetColumn(right, column);
        return right;
    }

    private Control BuildCompact()
    {
        var root = new DockPanel { LastChildFill = true };
        var link = new Button
        {
            Classes = { "action", "neutral" }, Margin = new Thickness(12, 4),
            Content = _compactShowsCode ? "‹ Inspector" : "✎ Edit…",
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        ToolTip.SetTip(link, _compactShowsCode ? "Back to the inspector" : $"Show {CodeColumnHolds} (widen the window to see both)");
        link.Click += (_, _) => { _compactShowsCode = !_compactShowsCode; Rebuild(); };
        DockPanel.SetDock(link, Dock.Top);
        root.Children.Add(link);
        root.Children.Add(_compactShowsCode ? _codePane : _inspector);
        return root;
    }

    private Control RenderStrip()
    {
        var strip = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(12, 8, 12, 0) };
        strip.Children.Add(new TextBlock { Text = "Render: own window", VerticalAlignment = VerticalAlignment.Center, Foreground = Dim });
        var snap = new Button { Classes = { "action", "neutral" }, Content = "Snap beside me" };
        ToolTip.SetTip(snap, $"Move the render window next to {_window}, the same height, without overlapping it");
        snap.Click += (_, _) => _frame?.SnapBeside();
        var dock = new Button { Classes = { "action", "neutral" }, Content = "Dock here" };
        ToolTip.SetTip(dock, $"Show the render inside {_window} (widens the window when the screen allows)");
        dock.Click += (_, _) => _frame?.Dock();
        strip.Children.Add(snap);
        strip.Children.Add(dock);
        return strip;
    }

    private sealed class Run(Action run) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => run();
    }
}
