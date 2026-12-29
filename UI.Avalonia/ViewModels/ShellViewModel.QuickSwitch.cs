// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ShellViewModel.QuickSwitch.cs
//
// #2059 — Quick Switch (Ctrl+K / toolbar "Find"): one search box over fractal
// types (FractalTypeCatalog + promoted equations), colour themes, regions
// (labelled with their fractal type) and shell commands. Uses the shared
// picker (PickerViewModel / PickerQuery). Every pick goes through the same
// path as its own control: types through MainViewModel.SelectFromPicker,
// themes / regions through the FloatingMenu selection the toolbar uses, and
// commands through the button's ReactiveCommand (or the toggle's property).

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Models;
using FracturingFog.Pickers;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A Quick Switch command row's action.</summary>
public sealed record QuickCommand(Action Run, Func<bool>? CanRun = null);

public sealed partial class ShellViewModel
{
    private PickerViewModel? _quickSwitch;

    internal const string QsTypes = "Types", QsThemes = "Themes", QsRegions = "Regions", QsSystems = "Systems", QsCommands = "Commands";

    /// <summary>Quick Switch picker (#2059). Entries are rebuilt on every open
    /// (<see cref="RefreshQuickSwitch"/>) so new themes / regions show up.</summary>
    public PickerViewModel QuickSwitch => _quickSwitch ??= CreateQuickSwitch();

    private PickerViewModel CreateQuickSwitch()
    {
        var qs = new PickerViewModel("quick",
            new[]
            {
                new PickerChip(PickerQuery.AllChip, "All"),
                new PickerChip("type", "Types"),
                new PickerChip("theme", "Themes"),
                new PickerChip("region", "Regions"),
                new PickerChip("system", "Systems"),   // #2256
                new PickerChip("command", "Commands"),
            },
            new[] { QsTypes, QsThemes, QsRegions, QsSystems, QsCommands },
            g => g == QsTypes ? "Fractal types" : g,
            PickerStateStore.Shared)
        {
            ChooseVerb = "Go",
            MaxPerGroupUnscoped = 8,
            CanBrowse = e => e.Payload is not (QuickCommand or SystemPick),   // #2479: these open or start something
            // #2112 board 4: one compact list, kind tag per row, key hints.
            Compact = true,
            Placeholder = "Find a fractal type, theme, region or command",
            ChipHint = "prefix t: th: r: >",
            FooterKeys = "↑ ↓ move    Enter go    Tab switch scope",
            FooterNote = "Try: basin, julia, plasma, record, spiral",
            GroupColor = g => g switch
            {
                QsTypes => "#6FA8FF",
                QsThemes => "#C8C864",
                QsRegions => "#9EE0A0",
                QsSystems => "#E0A86F",
                _ => "#B4B4B4",
            },
            Badge = e => e.Group switch
            {
                QsTypes => "type",
                QsThemes => "theme",
                QsRegions => "region",
                QsSystems => "system",
                _ => "command",
            },
            Prefixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["t:"] = "type", ["th:"] = "theme", ["r:"] = "region", ["sy:"] = "system", [">"] = "command",
            },
        };
        qs.Undo = NewBrowseUndo();
        qs.Chosen += RunQuickSwitch;
        return qs;
    }

    /// <summary>Rebuilds the Quick Switch rows from the live libraries.</summary>
    public void RefreshQuickSwitch()
    {
        var qs = QuickSwitch;
        var entries = new List<PickerEntry>();

        foreach (var e in MainViewModel.BuildTypePickerEntries(RegisteredFractalCatalog.Snapshot()))
            entries.Add(e with
            {
                Key = "qs:" + e.Key,
                Group = QsTypes,
                Subtitle = (e.Payload is FractalTypeInfo info ? FractalTypeCatalog.CategoryLabel(info.Category) + " · " : "") + e.Subtitle,
                Tags = e.Tags.Append("type").ToList(),
            });

        IReadOnlyList<ThemeInfo> themes;
        try { themes = _themeService.EnumerateThemeInfos(null); }
        catch { themes = Array.Empty<ThemeInfo>(); }
        foreach (var t in themes)
            entries.Add(new PickerEntry("qs:theme:" + t.Kind + ":" + t.Name, t.Name,
                $"Theme · {t.Category} · {ThemeFamilies.KindLabel(t.Kind)}", QsThemes,
                (t.Name + " " + t.Category + " " + t.Kind + " theme").ToLowerInvariant(),
                new[] { "theme" }, new ThemePick(t.Name)));

        IReadOnlyList<string> regions;
        try { regions = _themeService.EnumerateRegionNames(); }
        catch { regions = Array.Empty<string>(); }
        foreach (var r in regions)
        {
            if (string.IsNullOrEmpty(r) || ComboSort.IsHeader(r)) continue;
            string typeName = "";
            try { typeName = _themeService.GetRegionFractalTypeName(r); } catch { }
            string typeLabel = Enum.TryParse<FractalType>(typeName, out var ft) ? FractalTypeCatalog.LabelOf(ft) : typeName;
            entries.Add(new PickerEntry("qs:region:" + r, r, $"Region · {typeLabel}", QsRegions,
                (r + " region " + typeLabel + " " + typeName).ToLowerInvariant(),
                new[] { "region" }, new RegionPick(r)));
        }

        // #2256 — physics systems (examples and saved) open in the Physics Lab.
        foreach (var sys in UserSystemStore.Instance.All)
            entries.Add(new PickerEntry("qs:system:" + sys.Name, sys.Name,
                $"System · {sys.Group}" + (UserSystemStore.IsBuiltInName(sys.Name) ? " · example" : ""), QsSystems,
                (sys.Name + " " + sys.Group + " system physics lab").ToLowerInvariant(),
                new[] { "system" }, new SystemPick(sys.Name)));

        foreach (var (key, title, hint, cmd) in QuickCommands())
            entries.Add(new PickerEntry("qs:cmd:" + key, title, hint, QsCommands,
                (title + " " + hint + " command").ToLowerInvariant(), new[] { "command" }, cmd));

        qs.SetEntries(entries);
    }

    private sealed record ThemePick(string Name);
    private sealed record RegionPick(string Name);
    private sealed record SystemPick(string Name);

    private void RunQuickSwitch(PickerEntry pick)
    {
        switch (pick.Payload)
        {
            case FractalTypeInfo or RegisteredFractal:
                Main.SelectFromPicker(pick);
                break;
            case ThemePick t:
                FloatingMenu.SelectedTheme = t.Name;
                break;
            case RegionPick r:
                FloatingMenu.SelectedRegion = r.Name;
                break;
            case SystemPick s:
                OpenUserSystemInLab(s.Name);
                break;
            case QuickCommand c:
                if (c.CanRun == null || c.CanRun()) c.Run();
                break;
        }
    }

    /// <summary>Raised when Quick Switch should open (Ctrl+K, toolbar Find); the
    /// window shows it centred.</summary>
    public event EventHandler? QuickSwitchRequested;

    /// <summary>Opens Quick Switch.</summary>
    public void RequestQuickSwitch() => RequestQuickSwitch(null);

    /// <summary>Opens Quick Switch with <paramref name="query"/> already typed
    /// (e.g. "t: " from a Control Center Change… button, #2063).</summary>
    public void RequestQuickSwitch(string? query)
    {
        RefreshQuickSwitch();
        QuickSwitch.PendingSearch = string.IsNullOrEmpty(query) ? null : query;
        QuickSwitchRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The colour-theme service (Control Center Home / recent places).</summary>
    internal FracturingFog.Models.IColorThemeService ThemeService => _themeService;
}
