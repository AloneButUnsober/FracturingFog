// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2310 — the Physics Lab crashed with a stack overflow (0xc00000fd in coreclr) a few seconds after a
// system was picked, on an RTX 5080 (seen three times; switching between the restricted three-body
// example and others). The console trace showed one cycle, 300 levels deep, started by a click in the
// system picker:
//   Picked (written by the ComboBox binding) → RequestOpen → ShellViewModel.OpenUserSystem →
//   JumpToRegion → RegionApplied → SyncFromParams → ReloadFromParams → PropertyChanged(IsStart) →
//   PhysicsLabView.RebuildLayout (re-parents the header that holds the picker) → the picker's inherited
//   DataContext is re-applied → SelectingItemsControl.EndUpdating writes SelectedItem back to Picked → …
// UserSysPickItem is a record, and RefreshSystems rebuilds the list on every open. RaiseAndSetIfChanged
// compares values, so it never replaces an equal item: Picked keeps the instance first clicked, while
// the ComboBox writes back the rebuilt list's instance. Picked's guard compared references, so that
// write passed; nothing was stored; and the open ran anyway, every round.
//
// Independent checks, on the view model with the shell's open emulated (apply the system, then
// SyncFromParams twice, as RegionApplied and the Lab's OpenSystemRequested handler do). The view's step
// (a ComboBox re-parented inside its own selection commit) needs a windowing platform, so the tests
// replay what it did: write the rebuilt list's (equal) item back to Picked.
//   • the cycle as traced: that echo after each list rebuild, over every example
//     alternating with the three-body system, opens each pick exactly once, never nested (without the
//     fix: the depth limit trips on the first pick);
//   • an equal item that is another instance opens nothing; a different item written during an open opens
//     nothing and leaves Picked on the system the render shows;
//   • an open that keeps a User System type does not raise IsStart (the view rebuilds its layout on it);
//     a change to a Start-view type still does.
// Not vacuous: every pick changes the live system text, and the echo really fires.

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(S2255Collection.Name)]
public sealed class S2310PhysicsLabPickerTests
{
    private const int DepthLimit = 8;

    private sealed class Harness
    {
        public readonly FractalParameters P = new();
        public readonly PhysicsLabViewModel Lab;
        public FractalType Type = FractalType.UserSystemBasins;
        public int Opens, Depth, MaxDepth;
        public readonly List<string> Opened = new();

        public Harness()
        {
            LibraryTestHost.EnsureRx();
            UserSystemExamples.Register();
            Lab = new PhysicsLabViewModel(P, () => Type);
            Lab.OpenSystemRequested += name =>
            {
                Opens++; Depth++; MaxDepth = Math.Max(MaxDepth, Depth);
                try
                {
                    // Stop a runaway cycle here rather than overflow the test host's stack.
                    if (Depth > DepthLimit) throw new InvalidOperationException($"the picker re-opened {name} {Depth} levels deep");
                    Opened.Add(name);
                    var e = UserSystemStore.Instance.Get(name)!;
                    if (e.RegionName is { Length: > 0 } rn) FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == rn).ApplyFamilyParams(P);
                    else e.ApplyTo(P);
                    Lab.SyncFromParams();   // ShellViewModel.OpenUserSystem → RegionApplied
                    Lab.SyncFromParams();   // the Lab's OpenSystemRequested handler
                }
                finally { Depth--; }
            };
            Lab.SyncFromParams();
            Lab.RefreshSystems();
        }

        public UserSysPickItem Item(string name) => Lab.Systems.Single(s => s.Name == name);
    }

    private static List<string> UserSequence(Harness h)
    {
        var names = h.Lab.Systems.Select(s => s.Name).ToList();
        string threeBody = names.Single(n => n.Contains("three-body", StringComparison.OrdinalIgnoreCase));
        var seq = new List<string>();
        foreach (var other in names.Where(n => n != threeBody)) { seq.Add(threeBody); seq.Add(other); }
        return seq;
    }

    [Fact]
    public void The_Traced_Cycle_Opens_Each_Pick_Once()
    {
        var h = new Harness();
        // The picker: after each list rebuild (RefreshSystems raises Examples once the list is refilled)
        // it writes its selection back as the rebuilt list's instance, as the re-parented ComboBox did.
        string? held = null;
        int echoes = 0;
        h.Lab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(PhysicsLabViewModel.Examples) || held == null) return;
            echoes++;
            h.Lab.Picked = h.Item(held);
        };

        var sequence = UserSequence(h);
        foreach (var name in sequence)
        {
            int before = h.Opens, echoesBefore = echoes;
            string textBefore = h.P.UserSysText ?? "";
            var clicked = h.Item(name);   // the user's click: this list's instance
            held = name;
            h.Lab.Picked = clicked;
            Assert.Equal(1, h.Opens - before);
            Assert.Equal(1, h.MaxDepth);
            Assert.Equal(name, h.Lab.Picked?.Name);
            Assert.NotEqual(textBefore, h.P.UserSysText);   // the pick changed the live system
            Assert.True(echoes > echoesBefore, "precondition: the picker wrote its item back after the list was rebuilt");
            Assert.False(ReferenceEquals(clicked, h.Item(name)), "precondition: the list was rebuilt (the echo is another instance)");
            h.MaxDepth = 0;
        }
        Assert.Equal(sequence, h.Opened);
    }

    [Fact]
    public void An_Equal_Item_That_Is_Another_Instance_Opens_Nothing()
    {
        var h = new Harness();
        var target = h.Lab.Systems.First(s => s.Name != h.Lab.Picked?.Name);
        h.Lab.Picked = target;
        Assert.Equal(1, h.Opens);
        var other = target with { };   // equal, not the same instance
        Assert.False(ReferenceEquals(other, h.Lab.Picked));
        h.Lab.Picked = other;
        Assert.Equal(1, h.Opens);
        Assert.Equal(target.Name, h.Lab.Picked?.Name);
    }

    [Fact]
    public void A_Different_Item_Written_During_An_Open_Opens_Nothing()
    {
        var h = new Harness();
        var names = h.Lab.Systems.Select(s => s.Name).Where(n => n != h.Lab.Picked?.Name).ToList();
        string first = names[0], echo = names[1];
        bool fired = false;
        void Echo(string _)
        {
            h.Lab.OpenSystemRequested -= Echo;
            fired = true;
            h.Lab.Picked = h.Item(echo);   // a write while the open runs
        }
        h.Lab.OpenSystemRequested += Echo;
        h.Lab.Picked = h.Item(first);
        Assert.True(fired, "precondition: the echo was written during the open");
        Assert.Equal(new[] { first }, h.Opened);
        Assert.Equal(1, h.MaxDepth);
        // Picked follows the system the render shows, not the echo.
        Assert.Equal(first, h.Lab.Picked?.Name);
    }

    [Fact]
    public void IsStart_Is_Raised_Only_When_It_Changes()
    {
        var h = new Harness();
        int raised = 0;
        h.Lab.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PhysicsLabViewModel.IsStart)) raised++; };
        foreach (var name in UserSequence(h).Take(6)) h.Lab.Picked = h.Item(name);
        Assert.Equal(6, h.Opens);
        Assert.Equal(0, raised);   // still a User System type: the layout stays

        h.Type = FractalType.Mandelbrot;
        h.Lab.TypeChanged();
        Assert.True(h.Lab.IsStart);
        Assert.Equal(1, raised);   // to the Start view: the layout rebuilds
        h.Lab.TypeChanged();
        Assert.Equal(1, raised);
        h.Type = FractalType.UserSystemBasins;
        h.Lab.TypeChanged();
        Assert.False(h.Lab.IsStart);
        Assert.Equal(2, raised);
    }
}
