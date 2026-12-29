// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2256 — Physics Lab P5b: the Lab window's view model, its Symbols (expanded equations and the
// Jacobian), the "system" grammar of the shared code editor and the entry-point wiring.
//
// Independent checks (issue done-when):
//  - text typed in the Lab renders the same pixels as the same text given as --param UserSysText
//    (through the Command builder and the batch parser, not the Lab);
//  - a text that does not parse never reaches the render: the parameters keep the last good text;
//  - every Jacobian cell equals a central finite difference of the rate at a test state;
//  - the printed equations parse back to the same values at sampled states;
//  - Save from the Lab round-trips through the store and the Command builder.

using System;
using System.IO;
using System.Linq;

using FracturingFog;
using FracturingFog.Abstractions;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(S2255Collection.Name)]
public sealed class S2256PhysicsLabTests
{
    private const int W = 36, H = 22;

    private static PhysicsLabViewModel Lab(FractalParameters p, FractalType type = FractalType.UserSystemBasins)
    {
        LibraryTestHost.EnsureRx();
        UserSystemExamples.Register();
        return new PhysicsLabViewModel(p, () => type);
    }

    private static FractalParameters Preset(string name, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == name);
        var p = new FractalParameters();
        region.ApplyFamilyParams(p);
        return p;
    }

    private static uint[] Render(FractalParameters p, FractalRegion r)
    {
        var c = new UserSystemCalculator(W, H) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = r.CenterX, CenterY = r.CenterY, Zoom = r.Zoom };
        c.Calculate(TestContext.Current.CancellationToken);
        return c.ColorBuffer.ToArray();
    }

    // ── Apply and the last good system ──

    [Fact]
    public void Text_Applied_In_The_Lab_Renders_The_Same_As_The_Command_Line()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        p.UserSysMaxTime = 30;
        var lab = Lab(p);
        lab.Text = "state x v\nparam damp = 0.25 [0, 1]\nx' = v\nv' = x - x^3 - damp*v\nattractor left at -1 0 radius 0.1\nattractor right at 1 0 radius 0.1";
        Assert.True(lab.Apply());
        Assert.Equal(lab.Text, p.UserSysText);
        Assert.False(lab.IsDirty);

        // The command line, through the builder and the batch parser (not the Lab).
        var snap = RegionFractalParams.Snapshot(FractalType.UserSystemBasins, p)!;
        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.UserSystemBasins, Parameters = p, FamilyParams = snap.ToKeyValues(),
        });
        Assert.DoesNotContain(report.Gaps, g => g.Contains("UserSys", StringComparison.OrdinalIgnoreCase));
        Assert.True(BatchOptions.TryParse(report.Args.ToArray(), 0, out var opts, out var err), err);
        var q = new FractalParameters();
        RegionFractalParams.FromKeyValues(opts.Params, FractalType.UserSystemBasins, out var perr)!.ApplyTo(q);
        Assert.Null(perr);
        Assert.Equal(p.UserSysText, q.UserSysText);
        Assert.Equal(Render(p, region), Render(q, region));
    }

    [Fact]
    public void A_Parse_Error_Never_Replaces_The_Last_Good_System()
    {
        var p = Preset("User System - Duffing Wells", out var region);
        string good = p.UserSysText;
        var before = Render(p, region);
        var lab = Lab(p);
        var applied = 0;
        lab.Applied += () => applied++;

        lab.Text = good + "\nv' = x +";   // broken
        lab.Validate();
        Assert.False(lab.IsValid);
        Assert.True(lab.HasProblems);
        Assert.False(lab.Apply());
        Assert.Equal(0, applied);
        Assert.Equal(good, p.UserSysText);
        Assert.Equal(before, Render(p, region));
        Assert.True(lab.BannerIsWarning);
        Assert.StartsWith("⚠ Showing the last good system", lab.LastGoodBanner);
        Assert.Contains("problem", lab.StatusLine);

        // Auto-apply skips broken texts too, and applies the next good one.
        lab.AutoApply = true;
        lab.Validate();
        Assert.Equal(good, p.UserSysText);
        lab.Text = good.Replace("0.15", "0.3");
        lab.Validate();
        Assert.Equal(1, applied);
        Assert.Equal(lab.Text, p.UserSysText);
        Assert.False(lab.HasBanner);
    }

    [Fact]
    public void Problems_Carry_Line_Column_And_The_Did_You_Mean_Fix()
    {
        var p = new FractalParameters();
        var lab = Lab(p);
        lab.Text = "state x v\nx' = v\nv' = -sinn(x)";
        lab.Validate();
        var pr = Assert.Single(lab.Problems);
        Assert.Equal(3, pr.Line);
        Assert.True(pr.Column > 0);
        Assert.Equal("sin", pr.Suggestion);
        Assert.Equal("sinn", lab.Text.Substring(pr.Start, pr.Length));
        Assert.True(lab.ApplyFix());
        Assert.Equal("state x v\nx' = v\nv' = -sin(x)", lab.Text);
        Assert.True(lab.IsValid);
        Assert.Empty(lab.Problems);
    }

    [Fact]
    public void Revert_And_Param_Slots_Follow_The_Params_Form_Rules()
    {
        var p = new FractalParameters();
        p.UserSysText = "state x v\nparam k = 1 [0, 4]\nx' = v\nv' = -k*x";
        p.UserSysP0 = 2.5;
        var lab = Lab(p);
        lab.Text = "state x v\nparam k = 1 [0, 4]\nparam c = 0.2 [0, 1]\nx' = v\nv' = -k*x - c*v";
        Assert.True(lab.Apply());
        Assert.Equal(2.5, p.UserSysP0);   // same name in slot 0: the value stays
        Assert.Equal(0.2, p.UserSysP1, 12);   // a new slot starts at the declared value
        lab.Text = "state x";
        lab.Revert();
        Assert.Equal(p.UserSysText, lab.Text);
        Assert.False(lab.IsDirty);
    }

    [Fact]
    public void The_Lab_Follows_The_Params_Form_Unless_It_Holds_Edits()
    {
        var p = new FractalParameters();
        p.UserSysText = "state x\nx' = -x";
        var lab = Lab(p);
        p.UserSysText = "state x\nx' = -2*x";
        lab.SyncFromParams();
        Assert.Equal(p.UserSysText, lab.Text);

        lab.Text = "state x\nx' = -3*x";   // unapplied edit
        lab.Validate();
        p.UserSysText = "state x\nx' = -4*x";
        lab.SyncFromParams();
        Assert.Equal("state x\nx' = -3*x", lab.Text);   // the edit survives
        Assert.Equal(p.UserSysText, lab.AppliedText);
        Assert.True(lab.IsDirty);
    }

    [Fact]
    public void Start_View_Shows_Off_User_System_And_Write_Your_Own_Uses_The_Template()
    {
        var p = new FractalParameters();
        var type = FractalType.Mandelbrot;
        LibraryTestHost.EnsureRx();
        var lab = new PhysicsLabViewModel(p, () => type);
        Assert.True(lab.IsStart);
        Assert.False(lab.CanConvert);
        bool switched = false;
        lab.UseUserSystemRequested += () => { switched = true; type = FractalType.UserSystemBasins; };
        lab.WriteOwnCommand.Execute().Subscribe();
        Assert.True(switched);
        Assert.Equal(PhysicsLabViewModel.Template, p.UserSysText);
        Assert.True(RealSystem.TryParse(PhysicsLabViewModel.Template, out _, out var err), err);
        Assert.Equal(6, PhysicsLabViewModel.Template.Split('\n').Length);   // board 46: six lines
        lab.TypeChanged();
        Assert.False(lab.IsStart);
        type = FractalType.UserPotentialBasins;
        lab.TypeChanged();
        Assert.True(lab.CanConvert);
    }

    // ── Save, load, Command builder ──

    [Fact]
    public void Save_From_The_Lab_Round_Trips_Through_The_Store_And_The_Command_Line()
    {
        UserSystemExamples.Register();
        var store = UserSystemStore.Instance;
        store.Systems.Clear();
        try { File.Delete(Path.Combine(AppDataPaths.Root, "usersystems.json")); } catch { }
        store.Load();
        try
        {
            var p = Preset("User System - Duffing Wells", out var region);
            var lab = Lab(p);
            lab.ViewProvider = () => (region.CenterX, region.CenterY, region.Zoom);
            Assert.NotNull(lab.Picked);   // the example is recognised
            Assert.True(lab.Picked!.IsBuiltIn);
            Assert.NotEqual(lab.Picked.Name, lab.SaveName);   // an example's name is not offered

            lab.Text = p.UserSysText.Replace("0.15", "0.35");
            lab.SaveName = "Lab wells";
            var saved = lab.Save();
            Assert.NotNull(saved);
            Assert.Equal(lab.Text, p.UserSysText);   // Save applies first
            Assert.Equal("Lab wells", lab.Picked!.Name);
            Assert.False(lab.Picked.IsBuiltIn);

            store.Systems.Clear();
            store.Load();
            var back = store.GetSaved("Lab wells")!;
            Assert.Equal(p.UserSysText, back.Source);
            Assert.Equal(region.Zoom, back.Zoom);
            var q = new FractalParameters();
            back.ApplyTo(q);
            var snapP = RegionFractalParams.Snapshot(FractalType.UserSystemBasins, p)!.ToKeyValues();
            var snapQ = RegionFractalParams.Snapshot(FractalType.UserSystemBasins, q)!.ToKeyValues();
            Assert.Equal(snapP.Where(kv => kv.Key.StartsWith("UserSys", StringComparison.Ordinal)),
                         snapQ.Where(kv => kv.Key.StartsWith("UserSys", StringComparison.Ordinal)));

            // Save again: over the saved one, not a new entry.
            lab.Text = lab.Text.Replace("0.35", "0.4");
            Assert.NotNull(lab.Save());
            Assert.Single(store.Systems, s => s.Name == "Lab wells");
            Assert.StartsWith("Saved over", lab.Status);

            // An example's name is refused.
            lab.SaveName = UserSystemStore.BuiltIns[0].Name;
            Assert.Null(lab.SaveAs());
        }
        finally
        {
            store.Systems.Clear();
            try { File.Delete(Path.Combine(AppDataPaths.Root, "usersystems.json")); } catch { }
            store.Load();
        }
    }

    // ── Symbols: the expanded equations and the Jacobian ──

    [Fact]
    public void Every_Jacobian_Cell_Matches_A_Finite_Difference()
    {
        UserSystemExamples.Register();
        var rng = new Random(2256);
        foreach (var e in UserSystemStore.BuiltIns)
        {
            Assert.True(RealSystem.TryParse(e.Source, out var sys, out var err), err);
            var sym = new RealSystemSymbols(sys!);
            int n = sys!.State.Count, nv = sys.Variables.Count;
            var cells = sym.Jacobian();
            Assert.Equal(n * n, cells.Count);
            for (int trial = 0; trial < 3; trial++)
            {
                var v = new double[nv];
                for (int k = 0; k < nv; k++) v[k] = rng.NextDouble() * 1.2 - 0.6;
                for (int k = 0; k < sys.Params.Count; k++) v[sys.ParamIndex(k)] = sys.Params[k].Value;
                foreach (var c in cells)
                {
                    double h = 1e-6 * Math.Max(1, Math.Abs(v[c.Column]));
                    var vp = (double[])v.Clone(); vp[c.Column] += h;
                    var vm = (double[])v.Clone(); vm[c.Column] -= h;
                    double fd = (sys.Rates[c.Row].Eval(vp) - sys.Rates[c.Row].Eval(vm)) / (2 * h);
                    double an = c.Expression.Eval(v);
                    if (!double.IsFinite(fd) || !double.IsFinite(an)) continue;
                    Assert.True(Math.Abs(fd - an) <= 1e-5 * Math.Max(1, Math.Abs(fd)),
                        $"{e.Name}: d{sys.State[c.Row]}/d{sys.State[c.Column]} = {c.Text}: {an} vs finite difference {fd}");
                    Assert.Equal(c.IsZero, c.Text == "0");
                }
            }
        }
    }

    [Fact]
    public void The_Jacobian_Of_A_Hand_Written_System_Is_The_Hand_Written_Matrix()
    {
        Assert.True(RealSystem.TryParse("state x v\nparam k = 2\nx' = v\nv' = -k*x - 0.1*v", out var sys, out var err), err);
        var cells = new RealSystemSymbols(sys!).Jacobian();
        double At(int i, int j) => cells.Single(c => c.Row == i && c.Column == j).Expression.Eval(new[] { 0.3, -0.2, 0.0, 2.0 });   // x v t k
        Assert.Equal(0.0, At(0, 0));
        Assert.Equal(1.0, At(0, 1));
        Assert.Equal(-2.0, At(1, 0));
        Assert.Equal(-0.1, At(1, 1), 12);
        Assert.True(cells.Single(c => c.Row == 0 && c.Column == 0).IsZero);
    }

    [Fact]
    public void Printed_Equations_Parse_Back_To_The_Same_Values()
    {
        UserSystemExamples.Register();
        var rng = new Random(7);
        foreach (var e in UserSystemStore.BuiltIns)
        {
            Assert.True(RealSystem.TryParse(e.Source, out var sys, out _));
            foreach (var rate in sys!.Rates.Concat(sys.Energy is { } en ? new[] { en } : Array.Empty<RealExpression>()))
            {
                string text = RealExpressionText.Format(rate);
                Assert.True(RealExpression.TryParse(text, rate.Variables, out var back, out var err), $"{e.Name}: '{text}': {err}");
                for (int t = 0; t < 4; t++)
                {
                    var v = Enumerable.Range(0, rate.Variables.Count).Select(_ => rng.NextDouble() * 1.4 - 0.7).ToArray();
                    double a = rate.Eval(v), b = back!.Eval(v);
                    if (double.IsNaN(a)) { Assert.True(double.IsNaN(b)); continue; }
                    Assert.True(Math.Abs(a - b) <= 1e-12 * Math.Max(1, Math.Abs(a)), $"{e.Name}: '{text}' {a} vs {b}");
                }
            }
        }
    }

    [Fact]
    public void Shorthand_Is_Expanded_In_What_FF_Will_Integrate()
    {
        Assert.True(RealSystem.TryParse("state x y vx vy\npotential V = (x^2 + y^2)/2 + x^2*y - y^3/3\nexit if x^2 + y^2 > 4",
            out var sys, out var err), err);
        var sym = new RealSystemSymbols(sys!);
        var eqs = sym.Equations;
        Assert.Equal(new[] { "x'", "y'", "vx'", "vy'" }, eqs.Select(q => q.Lhs));
        Assert.Equal("vx", eqs[0].Rhs);
        Assert.Contains("x", eqs[2].Rhs);   // -dV/dx written out, no 'V'
        Assert.DoesNotContain("V", eqs[2].Rhs);
        Assert.Contains("from a potential", sym.KindLine);
        Assert.Contains("energy", sym.MonitorsLine);
    }

    [Fact]
    public void The_Printer_Keeps_Brackets_Where_Precedence_Needs_Them()
    {
        string[] vars = { "a", "b", "c" };
        foreach (var src in new[] { "a - (b - c)", "(a - b) - c", "a/(b*c)", "(a^b)^c", "a^(b^c)", "-(a + b)", "(-a)^2", "-a^2", "a < b ? c : -c", "(a + b)*c", "min(a, b + c)" })
        {
            Assert.True(RealExpression.TryParse(src, vars, out var e, out var err), err);
            string text = RealExpressionText.Format(e!);
            Assert.True(RealExpression.TryParse(text, vars, out var back, out _), text);
            foreach (var v in new[] { new[] { 1.5, 0.7, 2.0 }, new[] { -0.4, 1.3, 0.6 } })
            {
                double x = e!.Eval(v), y = back!.Eval(v);
                Assert.True(double.IsNaN(x) ? double.IsNaN(y) : Math.Abs(x - y) < 1e-12, $"{src} → {text}");
            }
        }
    }

    // ── The "system" grammar of the code editor ──

    [Fact]
    public void The_System_Dialect_Highlights_Statements_Functions_And_Primes()
    {
        string text = "state x v\nparam k = 1 [0, 4]\nx' = v\nv' = -k*sin(x)\nexit if t > 10";
        var toks = DslTokenizer.Tokenize(text, DslDialect.System);
        string Word(DslToken t) => text.Substring(t.Start, t.Length);
        Assert.Equal(DslTokenKind.Keyword, toks.First(t => Word(t) == "state").Kind);
        Assert.Equal(DslTokenKind.Keyword, toks.First(t => Word(t) == "param").Kind);
        Assert.Equal(DslTokenKind.Keyword, toks.First(t => Word(t) == "exit").Kind);
        Assert.Equal(DslTokenKind.Function, toks.First(t => Word(t) == "sin").Kind);
        Assert.Equal(DslTokenKind.Variable, toks.First(t => Word(t) == "t").Kind);
        Assert.Equal(DslTokenKind.Identifier, toks.First(t => Word(t) == "k").Kind);
        Assert.Contains(toks, t => Word(t) == "'" && t.Kind == DslTokenKind.Operator);

        var items = DslCompletion.Items("state x\nattr", "state x\nattr".Length, DslDialect.System);
        Assert.Contains(items, i => i.Text == "attractor" && i.Kind == DslCompletionKind.Keyword);
        // Complex-only functions are not offered in the real language.
        Assert.DoesNotContain(DslSignatures.For(DslDialect.System).Keys, k => k is "conj" or "re" or "im");
        Assert.Contains("sin", DslSignatures.For(DslDialect.System).Keys);
    }

    // ── Wiring (no headless Avalonia window in the suite) ──

    [Fact]
    public void The_Lab_Is_Wired_To_Its_Entry_Points()
    {
        Assert.Equal(39, (int)WindowRole.PhysicsLab);
        string root = ParamFormXaml.RepoRoot();
        string R(params string[] p) => File.ReadAllText(Path.Combine(new[] { root }.Concat(p).ToArray()));
        string main = R("UI.Avalonia", "Views", "MainWindow.axaml.cs");
        Assert.Contains("SyncPhysicsLab", main);
        Assert.Contains("ReturnToPhysicsLab", main);   // Alt+←
        Assert.Contains("WindowRole.PhysicsLab", R("Hosting", "AvaloniaShellBootstrap.cs"));
        Assert.Contains("PhysicsLabRequested", R("Hosting", "AvaloniaShellBootstrap.cs"));
        Assert.Contains("IsPhysicsLabVisible", R("UI.Avalonia", "Services", "WorkspaceService.cs"));
        Assert.Contains("OpenPhysicsLabCommand", R("UI.Avalonia", "Views", "ParamForms", "PhysicsBasinsForm.axaml"));
        Assert.Contains("ShowPhysicsLabCommand", R("UI.Avalonia", "Views", "ControlCenterSections", "HomeSectionView.axaml"));
        string qs = R("UI.Avalonia", "ViewModels", "ShellViewModel.QuickSwitch.cs");
        Assert.Contains("SystemPick", qs);
        Assert.Contains("Actions.Where(a => a.InQuickSwitch)", R("UI.Avalonia", "ViewModels", "ShellViewModel.Actions.cs"));   // #2480: its commands
        Assert.Matches("A\\(\"physics-lab\".*ShowPhysicsLabCommand", R("UI.Avalonia", "ViewModels", "ShellViewModel.Actions.cs"));
        string studio = R("UI.Avalonia", "Views", "MathStudioView.cs");
        Assert.Contains("BackToLabChip", studio);
        Assert.Contains("RequestReturn", studio);
        string view = R("UI.Avalonia", "Views", "PhysicsLabView.cs") + R("UI.Avalonia", "Controls", "CodeEditorShell.cs");
        foreach (var s in new[] { "DslLanguage.System", "form.physics-lab", "IDockedRenderClient", "Key.Enter, KeyModifiers.Control", "Key.OemPeriod", "MathImageRenderer", "✎ Edit…" })
            Assert.Contains(s, view);
        Assert.Equal("Open in Physics Lab", FracturingFog.UI.Avalonia.ViewModels.LibraryViewModel.PrimaryLabelFor(FracturingFog.Abstractions.Assets.AssetKind.UserSystem));
    }

    [Fact]
    public void Math_Plane_Offers_The_Way_Back_Only_After_A_System_Sent_A_Path()
    {
        LibraryTestHost.EnsureRx();
        var vm = new MathPlaneSectionViewModel(new FracturingFog.ViewState.FractalViewState(), () => { }, () => { });
        Assert.False(vm.HasReturn);
        Assert.False(vm.RequestReturn());
        int asked = 0;
        vm.ReturnRequested += () => asked++;
        vm.ReturnLabel = "← Back to Physics Lab";
        Assert.True(vm.HasReturn);
        Assert.True(vm.RequestReturn());
        Assert.Equal(1, asked);
    }
}
