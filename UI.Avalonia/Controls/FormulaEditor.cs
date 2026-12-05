// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2074: a one-formula editor for the physics Params forms (V(x, y), H(q, p),
// U(x, y, z)). Wraps the shared DslCodeEditor (#1362) so the formula gets the
// code view, colouring and error underlines, but commits to its bound Formula only
// when the editor loses focus or on Ctrl+Enter, as the TextBoxes it replaces did
// (a physics basin re-render per keystroke would be wasteful). The view model's
// error text ("V: ... at line 1, col 7") is turned into an underline at that spot.

using System;
using System.Text.RegularExpressions;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Formula box with error underline, committing on focus loss (#2074).</summary>
public sealed class FormulaEditor : UserControl
{
    public static readonly StyledProperty<string?> FormulaProperty =
        AvaloniaProperty.Register<FormulaEditor, string?>(nameof(Formula), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<string?> ErrorProperty =
        AvaloniaProperty.Register<FormulaEditor, string?>(nameof(Error));
    public static readonly StyledProperty<string?> ErrorPrefixProperty =
        AvaloniaProperty.Register<FormulaEditor, string?>(nameof(ErrorPrefix));
    public static readonly StyledProperty<string?> PlaceholderProperty =
        AvaloniaProperty.Register<FormulaEditor, string?>(nameof(Placeholder));

    /// <summary>The committed formula (two-way).</summary>
    public string? Formula { get => GetValue(FormulaProperty); set => SetValue(FormulaProperty, value); }

    /// <summary>The view model's error text for this form; underlined when it starts with
    /// <see cref="ErrorPrefix"/> (the same text can report other boxes' errors).</summary>
    public string? Error { get => GetValue(ErrorProperty); set => SetValue(ErrorProperty, value); }

    public string? ErrorPrefix { get => GetValue(ErrorPrefixProperty); set => SetValue(ErrorPrefixProperty, value); }
    public string? Placeholder { get => GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }

    private readonly DslCodeEditor _editor;
    private bool _pushing;

    public FormulaEditor()
    {
        _editor = new DslCodeEditor
        {
            Language = DslLanguage.Equation,
            PrefsKey = "PhysicsFormula",
            MinHeight = 30,
            MaxHeight = 220,
        };
        Content = _editor;
        AddHandler(LostFocusEvent, (_, _) => Commit(), RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Commit();
            e.Handled = true;
        }
    }

    /// <summary>Push the editor's text to <see cref="Formula"/> if it changed.</summary>
    public void Commit()
    {
        string text = _editor.Text ?? "";
        if (text == (Formula ?? "")) return;
        _pushing = true;
        try { SetCurrentValue(FormulaProperty, text); }
        finally { _pushing = false; }
        ApplyError();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FormulaProperty && !_pushing)
            _editor.Text = Formula;
        else if (change.Property == PlaceholderProperty)
            _editor.PlaceholderText = Placeholder;
        if (change.Property == ErrorProperty || change.Property == ErrorPrefixProperty || change.Property == FormulaProperty)
            ApplyError();
    }

    private void ApplyError()
    {
        var span = ErrorSpan(Formula, Error, ErrorPrefix);
        if (span is { } s) _editor.ShowError(s.Start, s.Length, Error);
        else _editor.ClearError();
    }

    private static readonly Regex s_at = new(@"line (\d+), col (\d+)", RegexOptions.Compiled);

    /// <summary>Where to underline <paramref name="error"/> in <paramref name="source"/>: the
    /// token at its "line L, col C", or the whole text when the message has no position.
    /// Null when there is no error for this box (empty, or another box's prefix).</summary>
    public static (int Start, int Length)? ErrorSpan(string? source, string? error, string? prefix)
    {
        if (string.IsNullOrEmpty(error)) return null;
        if (!string.IsNullOrEmpty(prefix) && !error.StartsWith(prefix, StringComparison.Ordinal)) return null;
        source ??= "";
        if (source.Length == 0) return (0, 0);
        var m = s_at.Match(error);
        if (!m.Success) return (0, source.Length);
        int line = int.Parse(m.Groups[1].Value), col = int.Parse(m.Groups[2].Value);
        int pos = 0;
        for (int l = 1; l < line && pos < source.Length; pos++)
            if (source[pos] == '\n') l++;
        pos = Math.Clamp(pos + col - 1, 0, source.Length - 1);
        int end = pos;
        while (end < source.Length && (char.IsLetterOrDigit(source[end]) || source[end] == '_' || source[end] == '.')) end++;
        return (pos, Math.Max(1, end - pos));
    }
}
