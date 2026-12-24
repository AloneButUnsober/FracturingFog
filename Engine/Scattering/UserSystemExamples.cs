// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemExamples.cs (#2255, Physics Lab P5a — P5 #2164, epic #2159)
//
// The built-in example systems: the shipped User System preset regions, listed read-only in the
// Library's Systems kind and the Params form's system picker, in the groups of board 45. Each entry
// is captured from its region (text, param slots, integrator and volume settings, type, view), so
// opening it gives the preset's picture. The systems and their credits are the presets' own (see
// Engine/Models/FractalRegion.cs and Docs/Resources-Bibliography.md); this file only names and
// groups them. "Illustrative" marks a model that is not a simulated physical system (the Hénon map).

using System.Collections.Generic;
using System.Linq;

using FracturingFog.Models;

namespace FracturingFog.Scattering;

public static class UserSystemExamples
{
    /// <summary>Preset region → example name, group, illustrative, one line on what to look at.</summary>
    public static readonly (string Region, string Name, string Group, bool Illustrative, string Note)[] Table =
    {
        ("User System - Driven Pendulum", "Driven pendulum", UserSystemGroups.Pendulums, false,
            "Which way a driven, damped pendulum runs away; the drive F is animatable."),
        ("User System - Damped Pendulum Wells", "Damped pendulum wells", UserSystemGroups.Pendulums, false,
            "Which rest position a damped pendulum settles in: spiral basins."),
        ("User System - Duffing Wells", "Duffing wells", UserSystemGroups.Oscillators, false,
            "Which well a damped double-well oscillator settles in."),
        ("User System - Driven Duffing Sections", "Driven Duffing sections", UserSystemGroups.Oscillators, false,
            "Four periodic motions of the driven oscillator, sampled once per drive period: fractal boundaries."),
        ("User System - Duffing Tangle", "Duffing tangle (path length)", UserSystemGroups.Oscillators, false,
            "No damping, no fates: the length of each orbit shows the curves that cross into a tangle at the saddle."),
        ("User System Volume - Duffing over Damping", "Duffing over damping (volume)", UserSystemGroups.Oscillators, false,
            "Duffing wells stacked over the damping: the basin boundaries as surfaces in 3D."),
        ("User System - Henon Map", "Henon map", UserSystemGroups.Maps, true,
            "Which starting points escape the Henon map; the rest is the attractor's basin."),
        ("User System - Henon-Heiles Twin", "Henon-Heiles", UserSystemGroups.Celestial, false,
            "Which of three exits a star takes in the Henon-Heiles potential (twin of the built-in family)."),
        ("User System - Three-Body Twin", "Restricted three-body", UserSystemGroups.Celestial, false,
            "Crash into either mass or escape, in the rotating frame (twin of the built-in family)."),
    };

    private static readonly object s_gate = new();
    private static bool s_done;

    /// <summary>Fill <see cref="UserSystemStore.BuiltIns"/> from the preset regions (once).</summary>
    public static void Register()
    {
        lock (s_gate)
        {
            if (s_done && UserSystemStore.BuiltIns.Count > 0) return;
            UserSystemStore.RegisterBuiltIns(Build());
            s_done = true;
        }
    }

    /// <summary>The examples, captured from the preset regions (a missing region is skipped).</summary>
    public static IReadOnlyList<UserSystemEntry> Build()
    {
        var regions = FractalRegionLibrary.Instance.BuiltIns;
        var list = new List<UserSystemEntry>();
        foreach (var (regionName, name, group, illustrative, note) in Table)
        {
            var r = regions.FirstOrDefault(x => x.Name == regionName);
            if (r == null) continue;
            var p = new FractalParameters();
            r.ApplyFamilyParams(p);
            var e = UserSystemEntry.Capture(name, r.FractalType, p, r.CenterX, r.CenterY, r.Zoom);
            e.Group = group;
            e.Illustrative = illustrative;
            e.Note = note;
            e.RegionName = regionName;
            list.Add(e);
        }
        return list.OrderBy(e => UserSystemGroups.Rank(e.Group)).ToList();
    }
}
