// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.Pickers;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#2494 — an equation to draw small: its parameters and the view it is shown at.</summary>
public sealed record EquationShot(string Key, FractalParameters Parameters, double CenterX, double CenterY, double Zoom);

/// <summary>#2494 (board 65) — the Examples picker: the cookbook and the saved equations, with a picture of the selected
/// one. The payload of an entry is a <see cref="CookbookEntry"/> or a <see cref="UserEquationEntry"/>.</summary>
public static class ExamplesPicker
{
    public const string MorphA = "morph-a", MorphB = "morph-b";
    public const string Saved = "Your saved equations";
    public const int PictureWidth = 368, PictureHeight = 220;

    private static readonly string[] Colours = ["#C8C864", "#7FB2E5", "#E0A060", "#B79AE0", "#9B9B9B"];

    /// <param name="draw">Draws a shot at a size; null when it cannot.</param>
    /// <param name="look">Names the colours of the render: a picture is drawn again for others.</param>
    public static PickerViewModel Create(Func<EquationShot, int, int, CancellationToken, Task<IImage?>>? draw, Func<string>? look = null, PickerStateStore? store = null)
    {
        string[] groups = [.. EquationCookbook.Entries.Select(e => e.Group).Distinct(), Saved];
        var pictures = new Dictionary<string, IImage>();
        var picker = new PickerViewModel("equation-examples",
            [new PickerChip(PickerQuery.AllChip, "All"), new PickerChip(PickerQuery.FavouritesChip, "★ Favourites")], groups, store: store)
        {
            Placeholder = "Search name, equation or notes",
            FooterKeys = "↑ ↓ or click select    Enter or double click use    Ctrl+F favourite    Esc close",
            GroupColor = g => Colours[Math.Max(0, Array.IndexOf(groups, g)) % Colours.Length],
            ShowsAtOnce = false,
            SubtitleIsCode = true,
            DetailWidth = PictureWidth + 32,
            ChooseVerb = "Use",
            DetailMeta = e => Shot(e) is { } s ? e.Payload is CookbookEntry
                ? string.Create(CultureInfo.InvariantCulture, $"Centre {s.CenterX:G6}, {s.CenterY:G6} · zoom {s.Zoom:G6}")
                : "Shown around 0; opening it keeps your view" : "",
            DetailNote = e => e.Payload is CookbookEntry c ? c.Description : "",
            DetailActions = [new PickerDetailAction(MorphA, "Open as Morph A"), new PickerDetailAction(MorphB, "Open as Morph B")],
            Picture = draw == null ? null : async (e, ct) =>
            {
                if (Shot(e) is not { } shot) return null;
                string key = shot.Key + "\n" + shot.Parameters.UserEquationSource + "\n" + look?.Invoke();
                if (pictures.TryGetValue(key, out var known)) return known;
                var made = await draw(shot, PictureWidth, PictureHeight, ct);
                if (made == null) return null;
                if (pictures.Count >= 40) pictures.Clear();
                return pictures[key] = made;
            },
        };
        Reload(picker);
        return picker;
    }

    /// <summary>Reads the saved equations again.</summary>
    public static void Reload(PickerViewModel picker)
    {
        var entries = EquationCookbook.Entries.Select(e => new PickerEntry("example:" + e.Name, e.Name, e.DslSource, e.Group,
            $"{e.Name} {e.DslSource} {e.Description} {e.Group}".ToLowerInvariant(), [], e)).ToList();
        entries.AddRange(UserEquationStore.Instance.Equations.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Select(e =>
            new PickerEntry("saved:" + e.Name, e.Name, e.Source, Saved, $"{e.Name} {e.Source}".ToLowerInvariant(), [], e)));
        picker.SetEntries(entries);
    }

    public static string SourceOf(PickerEntry e) => e.Payload switch
    {
        CookbookEntry c => c.DslSource,
        UserEquationEntry u => u.Source,
        _ => "",
    };

    private static EquationShot? Shot(PickerEntry e)
    {
        var p = new FractalParameters();
        switch (e.Payload)
        {
            case CookbookEntry c:
                p.UserEquationSource = c.DslSource;
                p.UserEquationSeed = c.Seed;
                p.EscapeRadius = c.EscapeRadius;
                p.UserEquationBailoutCondition = c.BailoutCondition;
                p.UserEquationBailoutReplacesModulus = c.BailoutReplacesModulus;
                return new(e.Key, p, c.CenterX, c.CenterY, c.Zoom);
            case UserEquationEntry u:
                u.ApplyTo(p);
                u.ApplyRenderSettingsTo(p);
                return new(e.Key, p, 0, 0, 0.8);
            default: return null;
        }
    }
}
