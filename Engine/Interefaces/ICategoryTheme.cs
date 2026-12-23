// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ICategoryTheme.cs (#2267)
//
// A colour theme that sorts pixels into categories of its own: prime bands (by the escape count's class)
// and Cycle Period (by the interior's period). A region can override the category colours
// (PrimeBandColors / PeriodColors); whoever hands a theme to a calculator pushes them first.

using System.Runtime.CompilerServices;

using FracturingFog.Models;

namespace FracturingFog.Interefaces;

public interface ICategoryTheme : IColorMap
{
    /// <summary>A copy of the theme with the region's overrides, or the theme itself when they change
    /// nothing. Themes are shared between frames (thumbnails, the live view), so none is changed in place.</summary>
    ICategoryTheme WithCategoryColours(in ThemeCategoryColours colours);

    /// <summary>The parameter that overrides this theme's colours.</summary>
    string CategoryKey { get; }

    /// <summary>The category of an escape count (prime bands) or a period (Cycle Period); −1 = none.</summary>
    int CategoryOf(int value);

    string CategoryName(int category);

    /// <summary>The category's colour, unshaded.</summary>
    uint CategoryColour(int category);

    bool IsCustom(int category);
}

public static class CategoryThemes
{
    private sealed class Variant { public ThemeCategoryColours Colours; public required ICategoryTheme Theme; }

    // The last recoloured copy of each theme, and each copy's original: the same settings give the same
    // instance, so a frame loop makes one copy and GPU shaders keyed on the theme stay cached.
    private static readonly ConditionalWeakTable<IColorMap, Variant> s_variants = new();
    private static readonly ConditionalWeakTable<IColorMap, IColorMap> s_originals = new();

    /// <summary>The theme <paramref name="map"/> with the region's category colours: itself for other
    /// themes or when nothing is overridden. A theme already recoloured starts again from its original.
    /// Call it wherever a theme meets the parameters of the frame it will colour.</summary>
    public static IColorMap With(IColorMap map, FractalParameters? p)
    {
        if (map is not ICategoryTheme) return map;
        if (s_originals.TryGetValue(map, out var original)) map = original;
        var theme = (ICategoryTheme)map;
        var c = ThemeCategoryColours.From(p);
        if (s_variants.TryGetValue(map, out var v) && v.Colours == c) return v.Theme;
        var own = theme.WithCategoryColours(c);
        if (ReferenceEquals(own, map)) return map;
        s_originals.AddOrUpdate(own, map);
        s_variants.AddOrUpdate(map, new Variant { Colours = c, Theme = own });
        return own;
    }
}
