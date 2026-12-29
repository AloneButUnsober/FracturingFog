// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using FracturingFog.Abstractions;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#2480: whether the toolbox shows, where, and the user's shortcuts. The same in every workspace;
/// saved in toolbox.json under the data folder.</summary>
public sealed class ToolboxViewModel : ViewModelBase
{
    private const string FileName = "toolbox.json";

    /// <summary>Its place is told from the nearer edges, so that it stays there in a window of another size.</summary>
    public sealed record Saved
    {
        public bool Visible { get; init; }
        public bool Folded { get; init; }
        public bool Right { get; init; }
        public bool Bottom { get; init; }
        public double X { get; init; } = 12;
        public double Y { get; init; } = 12;
        public IReadOnlyList<string> Shortcuts { get; init; } = [];
    }

    private readonly ShellViewModel _shell;
    private Saved _saved = new();

    public ToolboxViewModel(ShellViewModel shell)
    {
        _shell = shell;
        try
        {
            string path = AppDataPaths.Combine(FileName);
            if (File.Exists(path)) _saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        if (!double.IsFinite(_saved.X) || !double.IsFinite(_saved.Y)) _saved = _saved with { X = 12, Y = 12 };
        _saved = _saved with { Shortcuts = (_saved.Shortcuts ?? []).Where(k => k != null).Distinct().ToArray() };
    }

    public Saved Place => _saved;

    /// <summary>The user wants it. It is not there in the modes that show the picture alone.</summary>
    public bool IsVisible
    {
        get => _saved.Visible;
        set { if (value != _saved.Visible) Set(_saved with { Visible = value }, nameof(IsVisible)); }
    }

    /// <summary>One icon only.</summary>
    public bool IsFolded
    {
        get => _saved.Folded;
        set { if (value != _saved.Folded) Set(_saved with { Folded = value }, nameof(IsFolded)); }
    }

    public void MoveTo(bool right, bool bottom, double x, double y) => Set(_saved with { Right = right, Bottom = bottom, X = x, Y = y }, nameof(Place));

    /// <summary>Those this version knows. An unknown one stays in the file for the version that wrote it.</summary>
    public IReadOnlyList<ShellAction> Shortcuts => _saved.Shortcuts.Select(_shell.ActionOf).OfType<ShellAction>().ToList();

    public bool IsShortcut(ShellAction a) => _saved.Shortcuts.Contains(a.Key);

    public void AddShortcut(ShellAction a)
    {
        if (!IsShortcut(a)) Set(_saved with { Shortcuts = [.. _saved.Shortcuts, a.Key] }, nameof(Shortcuts));
    }

    public void RemoveShortcut(ShellAction a)
    {
        if (IsShortcut(a)) Set(_saved with { Shortcuts = _saved.Shortcuts.Where(k => k != a.Key).ToArray() }, nameof(Shortcuts));
    }

    /// <summary>"Zoom to minibrot" is ZM: the first letters of the first word and the last, without small words.</summary>
    public static string Initials(string title)
    {
        var words = title.Split([' ', '/', '&', '…', '.', '-'], StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).ToList();
        if (words.Count > 1) words.RemoveAll(w => w is "to" or "the" or "a" or "as" or "this" or "from" or "all");
        return words.Count switch
        {
            0 => "?",
            1 => char.ToUpperInvariant(words[0][0]) + (words[0].Length > 1 ? words[0][1].ToString().ToLowerInvariant() : ""),
            _ => string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[^1][0])),
        };
    }

    private void Set(Saved saved, string property)
    {
        _saved = saved;
        this.RaisePropertyChanged(property);
        try { AtomicFile.WriteAllText(AppDataPaths.Combine(FileName), JsonSerializer.Serialize(saved)); }
        catch (Exception ex) { Console.Error.WriteLine($"[Toolbox] Save failed: {ex.Message}"); }
    }
}
