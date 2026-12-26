// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Input;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

// #1528 — undo / redo, snap grid and typed positions of the billiard layout editor. The layout
// rules are checked here from the disks' own distances, not through CanPlace.
public class S1528LayoutEditorTests
{
    private readonly FractalParameters _p = new() { BilliardGeometry = BilliardGeometry.ThreeDisk };
    private readonly BilliardSnapGrid _snap = new();

    // An editor wired as the bootstrap wires the Ray Paths window.
    private BilliardRayInsetViewModel Editor(FractalParameters? of = null)
    {
        var p = of ?? _p;
        var vm = new BilliardRayInsetViewModel(_snap)
        {
            GetScene = () => BilliardRayInspector.Scene(p, null),
            ApplyLayout = (d, _) => { p.BilliardCustomDisks = BilliardLayout.FormatCustomDisks(d); p.BilliardGeometry = BilliardGeometry.Custom; },
            NewDiskRadius = () => 0.2,
            GetLayout = () => BilliardLayoutState.Of(p),
            SetLayout = s => { p.BilliardCustomDisks = s.Disks; p.BilliardGeometry = s.Geometry; },
            History = () => BilliardLayoutHistory.For(p),
        };
        vm.Refresh();
        return vm;
    }

    private static void AssertRules(IReadOnlyList<BilliardDisk> d)
    {
        for (int i = 0; i < d.Count; i++)
        {
            Assert.InRange(d[i].R, 0.05, 1.5);
            Assert.True(Math.Sqrt(d[i].X * d[i].X + d[i].Y * d[i].Y) + d[i].R <= 10);
            for (int j = i + 1; j < d.Count; j++)
                Assert.True(Math.Sqrt(Math.Pow(d[i].X - d[j].X, 2) + Math.Pow(d[i].Y - d[j].Y, 2)) >= (d[i].R + d[j].R) * 1.05 - 1e-12);
        }
    }

    [Fact]
    public void Undo_Walks_Back_Through_Every_Kind_Of_Edit_And_Redo_Forward()
    {
        var vm = Editor();
        Assert.False(vm.CanUndo);
        var states = new List<BilliardLayoutState> { BilliardLayoutState.Of(_p) };
        void Did(bool ok) { Assert.True(ok); states.Add(BilliardLayoutState.Of(_p)); Assert.NotEqual(states[^2], states[^1]); }

        var d = vm.Scene!.Disks[0];
        Assert.True(vm.BeginDrag(d.X, d.Y));
        for (int i = 1; i <= 5; i++) vm.DragTo(d.X + 0.05 * i, d.Y + 0.013 * i);   // one step, not five
        Assert.False(vm.CanUndo);                                                 // not in the middle of a drag
        vm.EndDrag();
        Did(true);
        Did(vm.AddAt(-3.1, 2.7));
        var last = vm.LayoutDisks[^1];
        Assert.True(vm.ResizeAt(last.X, last.Y, 1));
        Did(vm.ResizeAt(last.X, last.Y, 1));                                      // two notches: one step
        Did(vm.RemoveAt(last.X, last.Y));
        Did(vm.ReplaceDisk(0, new BilliardDisk(2, 1.0 / 3.0, 0.3)) == null);
        Assert.False(vm.CanRedo);

        for (int k = states.Count - 2; k >= 0; k--) { Assert.True(vm.Undo()); Assert.Equal(states[k], BilliardLayoutState.Of(_p)); }
        Assert.Equal((BilliardGeometry.ThreeDisk, ""), (_p.BilliardGeometry, _p.BilliardCustomDisks ?? ""));
        Assert.False(vm.CanUndo);
        Assert.False(vm.Undo());
        for (int k = 1; k < states.Count; k++) { Assert.True(vm.Redo()); Assert.Equal(states[k], BilliardLayoutState.Of(_p)); }
        Assert.False(vm.Redo());

        // A new edit after an undo drops the undone steps.
        Assert.True(vm.Undo());
        Did(vm.AddAt(-3.1, -2.7));
        Assert.False(vm.CanRedo);
    }

    [Fact]
    public void Editors_Share_The_History_And_A_Change_From_Outside_Is_Never_Overwritten()
    {
        var a = Editor();
        var b = Editor();
        Assert.True(a.AddAt(-3, 0));
        b.Refresh();
        Assert.True(b.CanUndo);
        Assert.False(Editor(new FractalParameters()).CanUndo);   // another parameter set: its own history

        _p.BilliardGeometry = BilliardGeometry.Ring;             // picked in the panel
        Assert.False(b.CanUndo);
        Assert.False(b.Undo());
        Assert.Equal(BilliardGeometry.Ring, _p.BilliardGeometry);
        Assert.True(a.AddAt(0, 4));                              // starts over from the ring
        Assert.True(a.Undo());
        Assert.Equal(BilliardGeometry.Ring, _p.BilliardGeometry);
        Assert.False(a.Undo());
    }

    [Theory]
    [InlineData(Key.Z, KeyModifiers.Control, true, 0)]
    [InlineData(Key.Y, KeyModifiers.Control, true, 2)]
    [InlineData(Key.Z, KeyModifiers.Control | KeyModifiers.Shift, true, 2)]
    [InlineData(Key.Z, KeyModifiers.None, false, 1)]
    [InlineData(Key.A, KeyModifiers.Control, false, 1)]
    public void Keys(Key key, KeyModifiers mods, bool handled, int expectedEdits)
    {
        var vm = Editor();
        vm.AddAt(-3, 0); vm.AddAt(-3, 3);
        vm.Undo();   // one edit in place, one to redo
        Assert.Equal(handled, BilliardRayInsetControl.HandleUndoKey(vm, key, mods));
        Assert.Equal(3 + expectedEdits, vm.Scene!.Disks.Count);
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.25)]
    [InlineData(0.07)]
    public void Snapped_Disks_Sit_On_The_Grid_And_Keep_The_Rules(double step)
    {
        var vm = Editor();
        vm.SnapToGrid = true; vm.GridStep = step;
        var rng = new Random(11);
        bool OnGrid(double v) => Math.Abs(v / step - Math.Round(v / step)) < 1e-9;
        int moved = 0;
        for (int k = 0; k < 60; k++)
        {
            var before = vm.LayoutDisks.ToList();   // the stored order, which a move keeps
            int i = rng.Next(before.Count);
            Assert.True(vm.BeginDrag(before[i].X + 0.03, before[i].Y - 0.02));
            for (int m = 0; m < 4; m++) vm.DragTo(rng.NextDouble() * 8 - 4, rng.NextDouble() * 8 - 4);
            vm.EndDrag();
            var after = vm.LayoutDisks;
            Assert.Equal(after, BilliardLayout.ParseCustomDisks(_p.BilliardCustomDisks));
            AssertRules(after);
            for (int j = 0; j < after.Count; j++) if (j != i) Assert.Equal(before[j], after[j]);
            if (after[i] == before[i]) continue;
            moved++;
            Assert.True(OnGrid(after[i].X) && OnGrid(after[i].Y), $"{after[i]}");
            Assert.True(after[i].X.ToString("R").Length <= 6, $"{after[i].X:R} is not a plain multiple");
        }
        Assert.True(moved > 20, $"{moved} moves");
        vm.SnapToGrid = false;
        var d = vm.LayoutDisks[0];
        vm.BeginDrag(d.X, d.Y); vm.DragTo(d.X + 0.0123, d.Y); vm.EndDrag();
        Assert.False(OnGrid(vm.LayoutDisks[0].X));
    }

    [Fact]
    public void Typed_Positions_Are_Exact_And_Refused_When_They_Break_A_Rule()
    {
        FractalParamsViewModel.BilliardSceneProvider ??= q => BilliardRayInspector.Scene(q, null);
        var vm = new FractalParamsViewModel(FractalType.BilliardRays, _p);
        int fired = 0;
        vm.ParamChanged += () => fired++;
        Assert.Empty(vm.BilliardDiskRows);         // built only when shown
        vm.BilliardDisksShown = true;
        Assert.Equal(3, vm.BilliardDiskRows.Count);
        var row = vm.BilliardDiskRows[0];
        row.X = "2.1234567890123456";
        Assert.False(row.HasMessage);
        Assert.Equal(BilliardGeometry.Custom, vm.BilliardGeometry);
        Assert.True(fired > 0);
        var disks = BilliardLayout.ParseCustomDisks(_p.BilliardCustomDisks);
        Assert.Equal(2.1234567890123456, disks[0].X);
        row.Y = "0,9";                             // a decimal comma is read too
        Assert.Equal(0.9, BilliardLayout.ParseCustomDisks(_p.BilliardCustomDisks)[0].Y);

        // Refused: the layout stays, the text and the reason stay in the row.
        string kept = _p.BilliardCustomDisks!;
        foreach (var bad in new[] { "abc", "", "0.01", "1.6", "NaN" })
        {
            row.R = bad;
            Assert.True(row.HasMessage, bad);
            Assert.Equal(bad, row.R);
            Assert.Equal(kept, _p.BilliardCustomDisks);
        }
        row.R = "0.4";
        Assert.False(row.HasMessage);
        kept = _p.BilliardCustomDisks!;
        // Onto disk 2 by x and y in turn, then on past it: applied once the whole row fits.
        var other = BilliardLayout.ParseCustomDisks(kept)[1];
        row.Y = other.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        row.X = other.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("disk 2", row.Message);
        row.Y = "4";
        Assert.False(row.HasMessage);
        var now = BilliardLayout.ParseCustomDisks(_p.BilliardCustomDisks);
        Assert.Equal(new BilliardDisk(other.X, 4, 0.4), now[0]);
        AssertRules(now);

        // Undo in the diagram brings the row back, and an added disk gets a row.
        Assert.True(vm.BilliardTable!.Undo());
        Assert.NotEqual("4", row.Y);
        Assert.True(vm.BilliardTable.AddAt(-4, -4));
        Assert.Equal(4, vm.BilliardDiskRows.Count);
        while (vm.BilliardTable.Undo()) { }
        Assert.Equal(BilliardGeometry.ThreeDisk, vm.BilliardGeometry);
        Assert.Equal(3, vm.BilliardDiskRows.Count);
    }
}
