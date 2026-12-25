// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using FracturingFog.Calculators;
using FracturingFog.Export;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#274 — loose pieces left out of a mesh. The answer is known: the mesh of two separate balls
/// without the small one is the mesh of the big ball alone, triangle for triangle.
/// #275 — the bulb's colours in the mesh. #2384 — a map without c exports.</summary>
[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S274MeshPiecesAndColourTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ff274").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static double Ball(double x, double y, double z, double cx, double r)
        => Math.Sqrt((x - cx) * (x - cx) + y * y + z * z) - r;
    private static double Big(double x, double y, double z) => Ball(x, y, z, -0.6, 1.0);
    private static double Three(double x, double y, double z)
        => Math.Min(Big(x, y, z), Math.Min(Ball(x, y, z, 1.3, 0.3), Ball(x, y, z, 1.85, 0.12)));

    private int Export(string name, SampleDistance de, bool dual, int min = 0, bool largest = false, double crease = 180,
                       SampleSurfaceColor? colour = null, Action<MeshReport>? report = null)
        => dual
            ? UserBulbMeshExporter.ExportDualContouring(Path.Combine(_dir, name), de, 0, 0, 0, 2.1, 42, isoScale: 0.1,
                sampleColor: colour, onReport: report, minPieceTriangles: min, largestPieceOnly: largest)
            : UserBulbMeshExporter.ExportMarchingCubes(Path.Combine(_dir, name), de, 0, 0, 0, 2.1, 42, isoScale: 0.1, creaseDegrees: crease,
                sampleColor: colour, onReport: report, minPieceTriangles: min, largestPieceOnly: largest);

    private string[] Lines(string name) => File.ReadAllLines(Path.Combine(_dir, name));

    [Theory]
    [InlineData(false, 180)]
    [InlineData(false, 5)]    // the crease pass cuts every edge of a ball's mesh: pieces must be found before it
    [InlineData(true, 180)]
    public void The_Largest_Piece_Is_The_Big_Ball_Alone(bool dual, double crease)
    {
        MeshReport? r = null;
        int alone = Export("a.obj", Big, dual, crease: crease);
        int all = Export("all.obj", Three, dual, crease: crease);
        int kept = Export("b.obj", Three, dual, largest: true, crease: crease, report: x => r = x);
        Assert.True(all > alone);   // precondition: the small balls are meshed
        Assert.Equal(alone, kept);
        Assert.Equal(Lines("a.obj"), Lines("b.obj"));
        Assert.Equal((2, all - alone), (r!.Value.DroppedPieces, r.Value.DroppedTriangles));
        Assert.Contains("2 loose piece", r.Value.PrintReadiness());
    }

    [Fact]
    public void The_Threshold_Keeps_Pieces_From_That_Size_Up_And_Never_Everything_Out()
    {
        int one = Export("1.obj", (x, y, z) => Ball(x, y, z, 1.3, 0.3), false);
        int tiny = Export("2.obj", (x, y, z) => Ball(x, y, z, 1.85, 0.12), false);
        int big = Export("3.obj", Big, false);
        Assert.True(tiny > 0 && tiny < one && one < big);   // precondition
        Assert.Equal(big + one + tiny, Export("m.obj", Three, false));
        Assert.Equal(big + one + tiny, Export("m.obj", Three, false, min: tiny));
        Assert.Equal(big + one, Export("m.obj", Three, false, min: tiny + 1));
        Assert.Equal(big + one, Export("m.obj", Three, false, min: one));
        Assert.Equal(big, Export("m.obj", Three, false, min: one + 1));
        Assert.Equal(big, Export("m.obj", Three, false, min: 1_000_000));
    }

    [Fact]
    public void Pieces_Touching_At_One_Vertex_Are_One_And_Unused_Vertices_Go()
    {
        var v = Enumerable.Range(0, 9).Select(i => ((double)i, 0.0, 0.0)).ToList();
        var t = new List<(int, int, int)> { (7, 6, 8), (0, 1, 2), (4, 3, 2) };   // 5 belongs to nothing
        var r = MeshPieces.Keep(v, v, t, 0, largestOnly: true);
        Assert.Equal(new[] { (0, 1, 2), (4, 3, 2) }, r.Tris);
        Assert.Equal(new[] { 0.0, 1, 2, 3, 4 }, r.Verts.Select(q => q.X));
        Assert.Equal((1, 1), (r.DroppedPieces, r.DroppedTriangles));
        Assert.Same(v, MeshPieces.Keep(v, v, t, 1, false).Verts);
    }

    // ── colour ────────────────────────────────────────────────────────────────

    /// <summary>Returns the value it is given, in 1/1000, so a colour can be read back as a number.</summary>
    private sealed class ReadBack : IColorMap
    {
        public ColorPaletteType Type => ColorPaletteType.Algorithmic;
        public int MaxIterations { get; set; }
        public (float A, float B) Normal;
        public int Map(float smooth, float distance, int iterations) => (int)Math.Round(smooth * 1000);
        public int Map(float smooth, float distance, int iterations, float nx, float ny)
        {
            Normal = (nx, ny);
            return (int)Math.Round(smooth * 1000);
        }
    }

    // The map z -> z leaves every point where it is, so the driver's value follows from the point alone.
    // The vertex is 0.03 outside the unit ball the field describes.
    [Theory]
    [InlineData(BulbColorDriver.IterComponent)]
    [InlineData(BulbColorDriver.FinalMagnitude)]
    [InlineData(BulbColorDriver.EscapeAngle)]
    [InlineData(BulbColorDriver.OrbitTrap)]
    [InlineData(BulbColorDriver.StepDepth)]
    [InlineData(BulbColorDriver.Normal)]
    public void The_Colour_Is_The_Drivers_At_The_Surface(BulbColorDriver driver)
    {
        foreach (var axes in new[] { UserBulbAxisModeKind.Vec3, UserBulbAxisModeKind.Quat })
        {
            var p = new FractalParameters
            {
                UserBulbSource = "z", UserBulbAxisMode = axes, UserBulbColorDriver = driver, UserBulbIterComponentAxis = 1,
                UserBulbOrbitTrapX = 0.5, UserBulbOrbitTrapY = -0.25, UserBulbOrbitTrapZ = 1.5, UserBulbEpsilon = 1e-6,
            };
            var map = new ReadBack();
            var calc = new UserBulbCalculator(8, 8) { FractalParameters = p, ColorMap = map };
            calc.Compile("z");
            Assert.True(calc.IsCompiled, calc.LastError);
            var colour = calc.MakeExportColor((x, y, z) => Math.Sqrt(x * x + y * y + z * z) - 1)!;
            p.UserBulbOrbitTrapX = 9; p.UserBulbIterComponentAxis = 0;   // an edit during the export changes nothing

            double nx = 0.48, ny = 0.6, nz = 0.64;   // unit
            double want = driver switch
            {
                BulbColorDriver.IterComponent => (ny + 2) * 64,
                BulbColorDriver.FinalMagnitude => 32,
                BulbColorDriver.EscapeAngle => (Math.Atan2(ny, nx) + Math.PI) * 128 / Math.PI,
                BulbColorDriver.Normal => (nx + 1) * 128,
                _ => 128 * Math.Sqrt((nx - 0.5) * (nx - 0.5) + (ny + 0.25) * (ny + 0.25) + (nz - 1.5) * (nz - 1.5)),
            };
            uint got = colour(1.03 * nx, 1.03 * ny, 1.03 * nz, nx, ny, nz);
            Assert.Equal(0xFFu, got >> 24);
            Assert.InRange((got & 0xFFFFFF) / 1000.0, want - 0.002, want + 0.002);
            Assert.Equal(driver == BulbColorDriver.Normal ? ((float)ny, (float)nz) : ((float)nx, (float)ny), map.Normal);
        }
    }

    // The map z -> c: the orbit is 0, then the point for good.
    [Theory]
    [InlineData(BulbColorDriver.StepDepth, 0, 1.0)]     // not the start, which is on the default trap point
    [InlineData(BulbColorDriver.StepDepth, 0.6, 0.4)]
    [InlineData(BulbColorDriver.OrbitTrap, 0, 0.0)]     // the view's own driver counts it
    [InlineData(BulbColorDriver.OrbitTrap, 0.6, 0.4)]
    public void The_Stand_In_For_Step_And_Depth_Leaves_Out_The_Start(BulbColorDriver driver, double trap, double want)
    {
        foreach (var axes in new[] { UserBulbAxisModeKind.Vec3, UserBulbAxisModeKind.Quat })
        {
            var p = new FractalParameters { UserBulbSource = "c", UserBulbAxisMode = axes, UserBulbColorDriver = driver, UserBulbOrbitTrapX = trap, UserBulbEpsilon = 1e-6 };
            var calc = new UserBulbCalculator(8, 8) { FractalParameters = p, ColorMap = new ReadBack() };
            calc.Compile("c");
            var colour = calc.MakeExportColor((x, y, z) => Math.Sqrt(x * x + y * y + z * z) - 1)!;
            Assert.InRange((colour(1.02, 0, 0, 1, 0, 0) & 0xFFFFFF) / 1000.0, want * 128 - 0.01, want * 128 + 0.01);
        }
    }

    [Fact]
    public void A_Vertex_With_No_Surface_Below_It_Keeps_Its_Own_Place()
    {
        var map = new ReadBack();
        var p = new FractalParameters { UserBulbSource = "z", UserBulbColorDriver = BulbColorDriver.FinalMagnitude };
        var calc = new UserBulbCalculator(8, 8) { FractalParameters = p, ColorMap = map };
        calc.Compile("z");
        var colour = calc.MakeExportColor((x, y, z) => 0.2)!;
        Assert.InRange((colour(1.5, 0, 0, 1, 0, 0) & 0xFFFFFF) / 1000.0, 47.99, 48.01);
    }

    [Fact]
    public void An_Obj_Carries_The_Colour_After_The_Position_And_Is_Unchanged_Without()
    {
        SampleSurfaceColor colour = (x, y, z, nx, ny, nz) => x > -0.6 ? 0xFFFF8000u : 0xFF000033u;
        int n = Export("plain.obj", Big, false);
        Assert.Equal(n, Export("colour.obj", Big, false, colour: colour));
        string[] a = Lines("plain.obj"), b = Lines("colour.obj");
        Assert.Equal(a.Length, b.Length);
        int seen = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (!a[i].StartsWith("v ")) { Assert.Equal(a[i], b[i]); continue; }
            Assert.Equal(4, a[i].Split(' ').Length);
            double x = double.Parse(a[i].Split(' ')[1], CultureInfo.InvariantCulture);
            if (Math.Abs(x + 0.6) > 1e-5) { Assert.Equal(a[i] + (x > -0.6 ? " 1 0.502 0" : " 0 0 0.2"), b[i]); seen++; }
        }
        Assert.True(seen > 100);

        // STL has no colour: the sampler is not called.
        Export("a.stl", Big, false, colour: (_, _, _, _, _, _) => throw new InvalidOperationException());
    }

    // ── #2384 ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Menger sponge step")]
    [InlineData("Sierpinski tetrahedron")]
    [InlineData("Mandelbulb p=8")]
    public void A_Built_In_Exports_A_Surface(string name)
    {
        UserBulbStore.Instance.Load();
        var p = new FractalParameters();
        UserBulbStore.Instance.GetByName(name)!.ApplyTo(p);
        var calc = new UserBulbCalculator(8, 8) { FractalParameters = p };
        calc.Compile(p.UserBulbSource!);
        var de = calc.MakeExportSampler(8, 1e-4)!;
        Assert.True(Export("m.obj", (x, y, z) => de(x, y, z), false) > 1000);
        Assert.NotEqual(calc.SampleDE(1.7, 0.2, 0.4), calc.SampleDE(0.3, 1.9, -0.4));   // it sees the point
    }

    // ── the editor ────────────────────────────────────────────────────────────

    [Fact]
    public void The_Editor_Passes_The_Knobs_And_Saves_Them()
    {
        LibraryTestHost.EnsureRx();
        var vm = new UserBulbViewModel(new FractalParameters());
        Assert.Equal((0, false, true), (vm.ExportMinPieceTriangles, vm.ExportLargestPieceOnly, vm.ExportColour));   // defaults
        MeshExportEventArgs? sent = null;
        string filter = "";
        vm.SaveFilePromptRequested += a => { a.Path = Path.Combine(_dir, "x.obj"); filter = a.Filter; return System.Threading.Tasks.Task.CompletedTask; };
        vm.ExportMeshRequested += (_, e) => { sent = e; vm.NotifyExportDone(); };
        vm.ExportMinPieceTriangles = 250; vm.ExportLargestPieceOnly = true; vm.ExportColour = false;
        vm.ExportMeshCommand.Execute().Subscribe(_ => { });
        Assert.Equal((250, true, false), (sent!.MinPieceTriangles, sent.LargestPieceOnly, sent.Colour));
        foreach (var ext in new[] { "*.obj", "*.stl", "*.glb", "*.ply", "*.3mf" }) Assert.Contains(ext, filter);

        string name = "zz274-" + Guid.NewGuid().ToString("N");
        vm.NamePromptRequested += a => { a.Result = name; return System.Threading.Tasks.Task.CompletedTask; };
        try
        {
            vm.SaveCommand.Execute().Subscribe(_ => { });
            var other = new UserBulbViewModel(new FractalParameters());
            other.LoadEquationByName(name);
            Assert.Equal((250, true, false), (other.ExportMinPieceTriangles, other.ExportLargestPieceOnly, other.ExportColour));
        }
        finally { UserBulbStore.Instance.Remove(name); }
    }
}
