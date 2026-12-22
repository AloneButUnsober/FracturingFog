// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1761 (interactivity epic #1756, S5) — UI-thread churn per pointer move and per frame.
// The live traces (2026-12-22, RTX 5080 and GT 710) show the UI thread idle during drags (move
// handler p95 under 0.1 ms, posted work waits p95 about 1 ms), so this is not a frame-rate fix. It
// trims work that scales with open UI: each property change re-reads its getter for every bound
// control while the Control Center or Math Studio is open. Counted here, as the measure:
//   - a Math Plane 3D orbit move raised the whole map block (15 properties plus the preset sync)
//     for a camera that changed two of them;
//   - each finished frame refreshed both Math Plane sections, even the inactive one, and each
//     refresh re-raised IsActive / IsInactive and every map and script property.
// Checked: the counts per move and per frame, and that bindings still read the final values.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using FracturingFog;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1761UiChurnTests
{
    private readonly ITestOutputHelper _out;
    public S1761UiChurnTests(ITestOutputHelper output) => _out = output;

    private const int W = 640, H = 400;

    private static (FractalViewState View, MathPlane3DSectionViewModel Vm3D, MathPlaneSectionViewModel Vm2D, FractalInputController Input) Rig(FractalType type)
    {
        var view = new FractalViewState { FractalType = type, Zoom = 1 };
        view.FractalParameters.MathPlane3DScene = "v1";   // no objects: a left-drag orbits
        view.FractalParameters.MathPlane3DCameraDistance = 8;
        view.FractalParameters.MathPlane3DCameraTheta = 0.7;
        view.FractalParameters.MathPlane3DCameraPhi = 1.0;
        var input = new FractalInputController(view);
        var vm3 = new MathPlane3DSectionViewModel(view, () => { }, () => view.FractalType = FractalType.MathPlane3D);
        var vm2 = new MathPlaneSectionViewModel(view, () => { }, () => view.FractalType = FractalType.MathPlane);
        input.EditHandler = new PointerEditHandlerChain(vm2, vm3);   // as the shell wires it
        return (view, vm3, vm2, input);
    }

    private static List<string> Record(INotifyPropertyChanged vm, Action act)
    {
        var names = new List<string>();
        PropertyChangedEventHandler h = (_, e) => names.Add(e.PropertyName ?? "");
        vm.PropertyChanged += h;
        try { act(); } finally { vm.PropertyChanged -= h; }
        return names;
    }

    private static PointerInput At(int x, int y, PointerButton b = PointerButton.Left) => new(x, y, W, H, b, InputModifiers.None);

    [Fact]
    public void An_orbit_move_raises_the_camera_only()
    {
        var (view, vm, _, input) = Rig(FractalType.MathPlane3D);
        input.OnPointerDown(At(300, 200));
        const int Moves = 50;
        var names = Record(vm, () =>
        {
            for (int i = 1; i <= Moves; i++) input.OnPointerMove(At(300 + 2 * i, 200 + i));
        });
        input.OnPointerUp(At(300 + 2 * Moves, 200 + Moves, PointerButton.None));
        _out.WriteLine($"orbit: {names.Count} notifications for {Moves} moves ({(double)names.Count / Moves:0.0} a move): {string.Join(",", new HashSet<string>(names))}");

        var p = view.FractalParameters;
        Assert.NotEqual(0.7, p.MathPlane3DCameraTheta);   // the drag orbited
        Assert.Contains(nameof(MathPlane3DSectionViewModel.CameraReadout), names);
        Assert.Contains(nameof(MathPlane3DSectionViewModel.CameraAngles), names);
        Assert.True(names.Count <= 2 * Moves, $"{names.Count} notifications for {Moves} orbit moves");
        // What a binding reads after the drag is the final camera.
        Assert.Equal((p.MathPlane3DCameraTheta, p.MathPlane3DCameraPhi), vm.CameraAngles);
        Assert.Contains("θ", vm.CameraReadout);

        // A recall that puts the camera back where the last frame refresh saw it must still reach
        // the bindings: the orbit told them about the moved camera since.
        vm.RefreshForFrame();
        input.OnPointerDown(At(300, 200));
        input.OnPointerMove(At(340, 220));
        input.OnPointerUp(At(340, 220, PointerButton.None));
        (p.MathPlane3DCameraTheta, p.MathPlane3DCameraPhi) = (0.7, 1.0);
        vm.RefreshForFrame();   // the frame of the moved camera: nothing new
        var orbitTheta = p.MathPlane3DCameraTheta;
        input.OnPointerDown(At(300, 200));
        input.OnPointerMove(At(360, 230));
        input.OnPointerUp(At(360, 230, PointerButton.None));
        Assert.NotEqual(orbitTheta, p.MathPlane3DCameraTheta);
        (p.MathPlane3DCameraTheta, p.MathPlane3DCameraPhi) = (0.7, 1.0);   // back to what the last refresh saw
        Assert.Contains(nameof(MathPlane3DSectionViewModel.CameraReadout), Record(vm, vm.RefreshForFrame));
    }

    [Fact]
    public void A_finished_frame_refreshes_the_active_section_only()
    {
        var (view, vm3, vm2, _) = Rig(FractalType.MathPlane3D);
        vm3.RefreshForFrame(); vm2.RefreshForFrame();   // settle the first read
        var n2 = Record(vm2, vm2.RefreshForFrame);
        var n3 = Record(vm3, vm3.RefreshForFrame);
        _out.WriteLine($"per frame: inactive 2D section {n2.Count}, active 3D section {n3.Count} notifications");
        Assert.Empty(n2);
        Assert.Empty(n3);   // nothing changed since the last refresh: nothing re-raised

        // An inactive section's params are not pushed per frame; the type switch's full refresh
        // (the shell calls Refresh on SelectedFractalType) catches its bindings up.
        view.FractalParameters.MathPlaneM11 = 3.5;
        Assert.Empty(Record(vm2, vm2.RefreshForFrame));

        // A param changed elsewhere (a region recall, an animation) still reaches the bindings.
        view.FractalParameters.MathPlane3DCameraTheta = 1.234;
        var after = Record(vm3, vm3.RefreshForFrame);
        Assert.Contains(nameof(MathPlane3DSectionViewModel.CameraReadout), after);
        Assert.Equal(1.234, vm3.CameraAngles.Theta);

        // A type switch re-raises IsActive on both through the frame refresh as well.
        view.FractalType = FractalType.MathPlane;
        var switched = Record(vm2, vm2.Refresh);
        Assert.Contains(nameof(MathPlaneSectionViewModel.IsActive), switched);
        Assert.Contains(nameof(MathPlaneSectionViewModel.M11), switched);
        Assert.Equal(3.5, vm2.M11);
        view.FractalType = FractalType.MathPlane3D;
        vm2.RefreshForFrame(); vm3.RefreshForFrame();
        view.FractalType = FractalType.MathPlane;
        Assert.Contains(nameof(MathPlaneSectionViewModel.IsActive), Record(vm2, vm2.RefreshForFrame));
        Assert.Contains(nameof(MathPlane3DSectionViewModel.IsActive), Record(vm3, vm3.RefreshForFrame));
        Assert.True(vm2.IsActive);
        Assert.False(vm3.IsActive);
    }
}
