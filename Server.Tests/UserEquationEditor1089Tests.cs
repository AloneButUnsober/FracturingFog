// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1089 — the single User Equation editor: one source box plus a CalcGen
// toggle, replacing the two-tab notebook. These tests pin:
//   - the editor opens on the parameters' source and flag, and the toggle
//     routes Compile & Load / Compile + Save / Generate;
//   - Compile & Load runs asynchronously with a visible state (idle →
//     compiling → compiled / failed), and an edit makes it stale;
//   - save / select round-trips the single source and the flag, and a legacy
//     (pre-#1088 "Kind": 1) entry loads into the unified editor;
//   - C#-style text is accepted and the quick fix offers its converted form;
//     a typo gets a positioned span with its Did-you-mean;
//   - the CalcGen report says what CalcGen will and won't accelerate;
//   - Morph validates with the equation language;
//   - the old tab bindings are gone (no ActiveTabIndex / DslSource routing).
// Runs under the test data-root redirect (FractalRegionLibraryCollection).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Threading.Tasks;
using System.Windows.Input;
using FracturingFog.CalculatorGen;
using FracturingFog.Abstractions;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(FractalRegionLibraryCollection.Name)]
public sealed class UserEquationEditor1089Tests
{
    private static readonly object s_rxLock = new();
    private static bool s_rxReady;

    // The view-model uses WhenAnyValue; the app initialises ReactiveUI through
    // Avalonia, a test has to do it itself (once per process).
    private static UserEquationViewModel NewEditor(FractalParameters p)
    {
        lock (s_rxLock)
        {
            if (!s_rxReady)
            {
                try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
                catch (InvalidOperationException) { /* already initialised elsewhere */ }
                s_rxReady = true;
            }
        }
        return new UserEquationViewModel(p);
    }

    private static bool CanRun(ICommand c) => c.CanExecute(null);

    // #2127
    [Fact]
    public void Smoothing_Is_Set_From_The_List_And_Draws_Once()
    {
        var p = new FractalParameters { UserEquationSource = "sin(z) + c" };
        var vm = NewEditor(p);
        int renders = 0; vm.RenderRequested += () => renders++;
        Assert.Equal(Enum.GetValues<EquationSmoothing>().Length, vm.SmoothingChoices.Count);
        vm.SmoothingIndex = (int)EquationSmoothing.Measured;
        Assert.Equal((EquationSmoothing.Measured, 1), (p.UserEquationSmoothing, renders));
        vm.SmoothingIndex = -1;   // a combo box losing its items
        Assert.Equal((EquationSmoothing.Measured, 1), (p.UserEquationSmoothing, renders));
    }

    // #2129
    [Fact]
    public void Random_Numbers_Bring_Their_Settings()
    {
        var p = new FractalParameters { UserEquationSource = "z^2 + c" };
        Assert.False(NewEditor(p).DrawsNumbers);
        p.UserEquationSeed = "0.1*hash(c)";
        Assert.True(NewEditor(p).DrawsNumbers);
        p.UserEquationSeed = null;
        p.UserEquationSource = "rand(3)*z^2 + c";
        var vm = NewEditor(p);
        int renders = 0; vm.RenderRequested += () => renders++;
        var raised = new List<string?>(); vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.True(vm.DrawsNumbers && !vm.HasRuns);
        Assert.Equal(Enum.GetValues<EscapeStatistic>().Length, vm.RunColourChoices.Count);
        vm.Samples = 64;
        Assert.True(vm.HasRuns);
        Assert.Contains(nameof(vm.HasRuns), raised);
        vm.RunColourIndex = (int)EscapeStatistic.Spread;
        vm.RunColourIndex = -1;   // a combo box losing its items
        vm.RandomSeed = 8;
        Assert.Equal((64, EscapeStatistic.Spread, 8, 3), (p.UserEquationSamples, p.UserEquationRunColour, p.UserEquationRandomSeed, renders));
        vm.Samples = 0; vm.RandomSeed = -5;
        Assert.Equal((1, 0), (p.UserEquationSamples, p.UserEquationRandomSeed));
        p.UserEquationPotential = "x^2 + y^2";   // Newton basins replace the equation
        Assert.False(vm.DrawsNumbers);
    }

    [Fact]
    public void Opens_OnTheParametersSourceAndFlag()
    {
        var on = NewEditor(new FractalParameters { UserEquationSource = "z^3 + c", UserEquationUseCalcGen = true });
        Assert.True(on.UseCalcGen);
        Assert.Equal("z^3 + c", on.Source);

        var off = NewEditor(new FractalParameters { UserEquationSource = "z*z + c" });
        Assert.False(off.UseCalcGen);
        Assert.Equal("z*z + c", off.Source);

        var blank = NewEditor(new FractalParameters());
        Assert.Equal("z*z + c", blank.Source);
    }

    [Fact]
    public void Toggle_RoutesTheCalcGenActions_AndThePersistedFlag()
    {
        var p = new FractalParameters { UserEquationSource = "z*z + c" };
        var vm = NewEditor(p);
        Assert.False(CanRun(vm.HotLoadViaCalcGenCommand));
        Assert.False(CanRun(vm.HotLoadAndPersistCommand));
        Assert.False(CanRun(vm.GenerateViaCalcGenCommand));

        vm.UseCalcGen = true;
        Assert.True(p.UserEquationUseCalcGen);
        Assert.True(CanRun(vm.HotLoadViaCalcGenCommand));
        Assert.True(CanRun(vm.HotLoadAndPersistCommand));
        Assert.True(CanRun(vm.GenerateViaCalcGenCommand));

        // Off again returns the view to the live interpreter (host recompiles).
        int compiles = 0;
        vm.CompileRequested += () => compiles++;
        vm.UseCalcGen = false;
        Assert.False(p.UserEquationUseCalcGen);
        Assert.Equal(1, compiles);
    }

    [Fact]
    public async Task CompileAndLoad_ShowsCompiling_ThenCompiled_AndAnEditMakesItStale()
    {
        var vm = NewEditor(new FractalParameters { UserEquationSource = "z^3 + c", UserEquationUseCalcGen = true });
        var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? gotEquation = null;
        vm.HotLoadRequested += (eq, _, _) => { gotEquation = eq; return gate.Task; };

        Assert.Equal(UserEquationViewModel.CalcGenCompileState.Idle, vm.CompileState);
        var run = vm.HotLoadViaCalcGenCommand.Execute().ToTask();
        Assert.Equal(UserEquationViewModel.CalcGenCompileState.Compiling, vm.CompileState);
        Assert.True(vm.IsCompiling);
        Assert.False(CanRun(vm.HotLoadViaCalcGenCommand));   // one compile at a time
        Assert.Contains("Compiling", vm.CompileStateText);
        Assert.Equal("z^3 + c", gotEquation);

        gate.SetResult(null);
        await run;
        Assert.Equal(UserEquationViewModel.CalcGenCompileState.Compiled, vm.CompileState);
        Assert.False(vm.StatusIsError);

        vm.Source = "z^4 + c";   // the loaded calculator no longer matches the text
        Assert.Equal(UserEquationViewModel.CalcGenCompileState.Idle, vm.CompileState);
    }

    // ── 'Bail if' in a compiled calculator (#860) ──

    [Fact]
    public async Task CompileAndLoad_HandsOverBailIf_AndChangingItReturnsToTheInterpreter()
    {
        var p = new FractalParameters
        {
            UserEquationSource = "sin(z) + c", UserEquationUseCalcGen = true,
            UserEquationBailoutCondition = "abs(im(z)) > 50", UserEquationBailoutReplacesModulus = true,
        };
        var vm = NewEditor(p);
        Assert.Contains("'Bail if' is compiled in as the only escape test", vm.CalcGenReport);
        var got = new System.Collections.Generic.List<StopCondition>();
        vm.HotLoadRequested += (_, _, stop) => { got.Add(stop); return Task.FromResult<string?>(null); };
        vm.HotLoadAndPersistRequested += (_, _, stop) => { got.Add(stop); return Task.FromResult<(string?, string?)>((null, "x.cs")); };
        int live = 0, renders = 0;
        vm.CompileRequested += () => live++;
        vm.RenderRequested += () => renders++;

        await vm.HotLoadViaCalcGenCommand.Execute().ToTask();
        Assert.Equal(new StopCondition("abs(im(z)) > 50", true), Assert.Single(got));
        Assert.Equal(UserEquationViewModel.CalcGenCompileState.Compiled, vm.CompileState);

        vm.BailoutCondition = "abs(im(z)) > 40";   // the loaded calculator has the old one
        Assert.Equal(UserEquationViewModel.CalcGenCompileState.Idle, vm.CompileState);
        Assert.Equal((1, 0), (live, renders));

        await vm.HotLoadAndPersistCommand.Execute().ToTask();
        Assert.Equal(new StopCondition("abs(im(z)) > 40", true), got[1]);
        vm.BailoutReplacesModulus = false;
        Assert.Equal(UserEquationViewModel.CalcGenCompileState.Idle, vm.CompileState);
        Assert.Equal((2, 0), (live, renders));
        Assert.Contains("'Bail if' is compiled in beside the escape radius", vm.CalcGenReport);

        vm.BailoutReplacesModulus = true;          // nothing loaded: only a render
        Assert.Equal((2, 1), (live, renders));
        vm.BailoutCondition = null;
        Assert.DoesNotContain("Bail if", vm.CalcGenReport);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEditWhileItCompiles_DoesNotShowAsCompiled(bool persist)
    {
        foreach (bool condition in new[] { false, true })
        {
            var vm = NewEditor(new FractalParameters { UserEquationSource = "z^3 + c", UserEquationUseCalcGen = true });
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            vm.HotLoadRequested += async (_, _, _) => { await gate.Task; return null; };
            vm.HotLoadAndPersistRequested += async (_, _, _) => { await gate.Task; return (null, "x.cs"); };
            int live = 0;
            vm.CompileRequested += () => live++;
            var run = (persist ? vm.HotLoadAndPersistCommand : vm.HotLoadViaCalcGenCommand).Execute().ToTask();
            if (condition) vm.BailoutCondition = "n > 9"; else vm.Source = "z^4 + c";
            gate.SetResult();
            await run;
            Assert.Equal(UserEquationViewModel.CalcGenCompileState.Idle, vm.CompileState);
            Assert.Equal(1, live);   // the host drops the calculator it just installed
        }
    }

    [Fact]
    public void ABailIfCalcGenCantCompile_IsReportedBeforeCompiling()
    {
        var vm = NewEditor(new FractalParameters { UserEquationSource = "z^2 + c", UserEquationUseCalcGen = true });
        Assert.False(vm.StatusIsError);
        vm.BailoutCondition = "sqrt(re(c)) < 2";
        Assert.True(vm.StatusIsError);
        Assert.Contains("Bail if", vm.StatusText);
        Assert.Contains("can't compile", vm.CalcGenReport);
        // Generate takes the condition too: it stops here and writes no file.
        vm.GenerateViaCalcGenCommand.Execute().Subscribe();
        Assert.True(vm.StatusIsError);
        Assert.StartsWith("CalcGen: Bail if: ", vm.StatusText);
        vm.BailoutCondition = "abs(z - prev) < 1e-6";
        Assert.False(vm.StatusIsError);
        Assert.Equal("off", vm.PreviewPerturbText);
        vm.BailoutCondition = "";
        Assert.Equal("on", vm.PreviewPerturbText);
    }

    [Fact]
    public void ACookbookEntry_BringsItsBailIf_AndClearsTheLastOnes()
    {
        var p = new FractalParameters { UserEquationSource = "z^2 + c" };
        var vm = NewEditor(p);
        var sine = System.Linq.Enumerable.First(EquationCookbook.Entries, e => e.BailoutCondition != null);
        vm.ApplyCookbookEntry(sine);
        Assert.True(vm.UseCalcGen);
        Assert.Equal((sine.BailoutCondition, true), (p.UserEquationBailoutCondition, p.UserEquationBailoutReplacesModulus));
        vm.ApplyCookbookEntry(EquationCookbook.Entries[0]);
        Assert.Null(EquationCookbook.Entries[0].BailoutCondition);
        Assert.Equal((null, false), (p.UserEquationBailoutCondition, p.UserEquationBailoutReplacesModulus));
        Assert.True(vm.UseCalcGen);
        foreach (var e in EquationCookbook.Entries)
        {
            var g = CalculatorGenApi.Preview(e.DslSource, new StopCondition(e.BailoutCondition, e.BailoutReplacesModulus));
            Assert.True(g.Ok, $"{e.Name}: {g.Error}");
        }
    }

    [Fact]
    public async Task CompileAndLoad_Failure_IsShownAsFailed()
    {
        var vm = NewEditor(new FractalParameters { UserEquationSource = "z^3 + c", UserEquationUseCalcGen = true });
        vm.HotLoadRequested += (_, _, _) => Task.FromResult<string?>("Compile failed: CS0001 boom");
        await vm.HotLoadViaCalcGenCommand.Execute().ToTask();
        Assert.Equal(UserEquationViewModel.CalcGenCompileState.Failed, vm.CompileState);
        Assert.True(vm.CompileFailed);
        Assert.True(vm.StatusIsError);
        Assert.Contains("boom", vm.StatusText);
    }

    [Fact]
    public async Task CompileAndLoad_TranslatesCSharpStyleText()
    {
        var vm = NewEditor(new FractalParameters { UserEquationSource = "return Complex.Pow(z, 3) + c;", UserEquationUseCalcGen = true });
        string? gotEquation = null;
        vm.HotLoadRequested += (eq, _, _) => { gotEquation = eq; return Task.FromResult<string?>(null); };
        await vm.HotLoadViaCalcGenCommand.Execute().ToTask();
        Assert.NotNull(gotEquation);
        Assert.DoesNotContain("Complex", gotEquation);
        Assert.True(EquationLanguage.TryParse(gotEquation!, out _, out _));
    }

    [Fact]
    public async Task SaveAndSelect_RoundTripTheSourceAndFlag()
    {
        var store = UserEquationStore.Instance;
        const string a = "UE1089_On", b = "UE1089_Off";
        try
        {
            var p = new FractalParameters { UserEquationSource = "z^3 + c", UserEquationUseCalcGen = true };
            var vm = NewEditor(p);
            vm.NamePromptRequested += _ => Task.FromResult<string?>(a);
            await vm.SaveCommand.Execute().ToTask();
            Assert.True(store.GetByName(a)!.UseCalcGen);
            Assert.Equal("z^3 + c", store.GetByName(a)!.Source);

            store.SaveEquation(b, "z*z*z*z + c", useCalcGen: false);
            vm.SelectedSavedName = b;
            Assert.False(vm.UseCalcGen);
            Assert.Equal("z*z*z*z + c", vm.Source);
            Assert.Equal("z*z*z*z + c", p.UserEquationSource);
            Assert.False(p.UserEquationUseCalcGen);

            vm.SelectedSavedName = a;
            Assert.True(vm.UseCalcGen);
            Assert.Equal("z^3 + c", vm.Source);
            Assert.True(p.UserEquationUseCalcGen);
            Assert.Equal(a, p.UserEquationName);   // loading isn't an edit
        }
        finally { store.Remove(a); store.Remove(b); }
    }

    [Fact]
    public void LegacyDslTabEntry_LoadsIntoTheUnifiedEditor()
    {
        string file = AppDataPaths.Combine("userequations.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, """[ { "Name": "UE1089_Legacy", "Source": "z^3 + c", "Kind": 1 } ]""");
        var store = UserEquationStore.Instance;
        try
        {
            store.Load();
            var p = new FractalParameters();
            var vm = NewEditor(p);
            vm.SelectedSavedName = "UE1089_Legacy";
            Assert.True(vm.UseCalcGen);
            Assert.Equal("z^3 + c", vm.Source);
            Assert.True(p.UserEquationUseCalcGen);
        }
        finally { store.Remove("UE1089_Legacy"); }
    }

    [Fact]
    public void CSharpStyleText_IsAccepted_AndTheQuickFixConvertsIt()
    {
        const string cs = "return Complex.Pow(z, 2) + c;";
        var vm = NewEditor(new FractalParameters { UserEquationSource = cs });
        Assert.False(vm.StatusIsError);
        Assert.Contains("C#-style", vm.StatusText);
        Assert.True(vm.HasSuggestedFix);
        Assert.Equal(0, vm.ErrorSpanStart);
        Assert.Equal(cs.Length, vm.ErrorSpanLength);

        string converted = vm.SuggestedFix!;
        vm.ApplyFixCommand.Execute().Subscribe();
        Assert.Equal(converted, vm.Source);
        Assert.True(EquationLanguage.TryParse(vm.Source, out _, out _));
        Assert.False(vm.HasSuggestedFix);
        Assert.Equal("✓ Equation parses", vm.StatusText);
    }

    [Fact]
    public void Typo_GetsAPositionedSpan_WithItsDidYouMean()
    {
        var vm = NewEditor(new FractalParameters { UserEquationSource = "z*z + sni(z)" });
        Assert.True(vm.StatusIsError);
        Assert.Equal(6, vm.ErrorSpanStart);
        Assert.Equal(3, vm.ErrorSpanLength);
        Assert.Equal("sin", vm.SuggestedFix);

        vm.ApplyFixCommand.Execute().Subscribe();
        Assert.Equal("z*z + sin(z)", vm.Source);
        Assert.False(vm.StatusIsError);
    }

    [Fact]
    public void CalcGenReport_SaysWhatCalcGenWillAndWontAccelerate()
    {
        var p = new FractalParameters { UserEquationSource = "z*z + c", UserEquationUseCalcGen = true };
        var vm = NewEditor(p);
        Assert.Contains("compiles this", vm.CalcGenReport);
        Assert.Contains("Perturbation (deep zoom): on", vm.CalcGenReport);

        vm.SeedExpression = "c";
        Assert.Contains("z₀ seed is interpreter-only", vm.CalcGenReport);

        // A value-dependent kind: the interpreter takes it, CalcGen refuses.
        vm.Source = "log(re(c)) > 0 ? z*z + c : z";
        vm.TriggerCompile();
        Assert.Contains("can't compile", vm.CalcGenReport);
        Assert.True(vm.StatusIsError);           // with CalcGen on, Compile & Load would fail
        Assert.StartsWith("CalcGen:", vm.StatusText);

        vm.UseCalcGen = false;                    // off: only the interpreter matters
        Assert.False(vm.StatusIsError);
    }

    // #1980 — the chaos early-out's controls: a re-render when it matters, and the reason when it is not used.
    [Fact]
    public void ChaosEarlyOut_Renders_And_Says_Why_It_Is_Not_Used()
    {
        var p = new FractalParameters { UserEquationSource = "z*z + c" };
        var vm = NewEditor(p);
        int renders = 0; var raised = new System.Collections.Generic.List<string?>();
        vm.RenderRequested += () => renders++;
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.Equal("", vm.ChaosStatus);
        vm.ChaosEarlyOutLog10 = 150;                 // off: nothing to render
        Assert.Equal((0, 150.0), (renders, p.ChaosEarlyOutLog10));
        vm.ChaosEarlyOut = true;
        Assert.True(p.ChaosEarlyOut);
        Assert.Equal(1, renders);
        Assert.Contains("Bail if", vm.ChaosStatus);
        vm.BailoutCondition = "abs(z - prev) < 0.0001";
        Assert.Contains("infinity", vm.ChaosStatus);
        raised.Clear();
        vm.Source = "z - (z^3 - 1)/(3*z^2) + c";
        vm.TriggerCompile();
        Assert.Contains(nameof(vm.ChaosStatus), raised);
        Assert.Equal("", vm.ChaosStatus);
        vm.ChaosEarlyOutLog10 = 9000;                // clamped
        Assert.Equal(300, p.ChaosEarlyOutLog10);
        vm.RealNewtonPotential = "x^2 + y^2";
        Assert.Contains("Newton", vm.ChaosStatus);
    }

    // Morph validates with the equation language, as each frame's compile does
    // (let / && only exist there, not in CalcGen's older dialect).
    [Fact]
    public void Morph_ValidatesWithTheEquationLanguage()
    {
        Assert.Null(EquationMorph.Validate("let w = z*z in w + c", "re(z) > 0 && im(z) > 0 ? z*z*z + c : z*z + c"));
        Assert.NotNull(EquationMorph.Validate("z*z + sni(z)", "z*z + c"));
    }

    [Fact]
    public void TheTwoTabNotebook_IsGone()
    {
        var props = typeof(UserEquationViewModel).GetProperties().Select(x => x.Name).ToHashSet();
        Assert.DoesNotContain("ActiveTabIndex", props);
        Assert.DoesNotContain("DslSource", props);
        Assert.DoesNotContain("ValidateForCalcGen", props);
        Assert.Contains("UseCalcGen", props);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string view = File.ReadAllText(Path.Combine(dir!.FullName, "UI.Avalonia", "Views", "UserEquationView.cs"));
        Assert.DoesNotContain("TabControl", view);
        Assert.DoesNotContain("DslSource", view);
        Assert.Contains("nameof(UserEquationViewModel.UseCalcGen)", view);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(view, @"nameof\(UserEquationViewModel\.Source\)"));
    }

    // ── #2492 — the Equation Studio: apply, revert, save, problems ──

    [Fact]
    public async Task Without_AutoApply_An_Edit_Is_Checked_And_Renders_Only_With_Apply()
    {
        var p = new FractalParameters { UserEquationSource = "z*z + c" };
        var vm = NewEditor(p);
        int compiles = 0;
        vm.CompileRequested += () => compiles++;
        Assert.Equal("", vm.Banner);
        vm.AutoApply = false;
        vm.Source = "z^3 + sni(z)";
        Assert.StartsWith("Edited", vm.Banner);
        for (int i = 0; i < 100 && vm.Problems.Count == 0; i++) await Task.Delay(100);   // typing stopped
        var problem = Assert.Single(vm.Problems);
        Assert.Equal((1, 7, "sin", false), (problem.Line, problem.Column, problem.Suggestion, problem.IsHint));
        Assert.True(vm.BannerIsWarning);
        Assert.Equal((0, "z*z + c"), (compiles, p.UserEquationSource));

        vm.Source = "z^3 + c";
        await vm.ApplyAsync();
        Assert.Equal((1, "z^3 + c", ""), (compiles, p.UserEquationSource, vm.Banner));
        Assert.Empty(vm.Problems);

        vm.Source = "z^4 + c";
        vm.AutoApply = true;   // on again: what waited is rendered
        Assert.Equal((2, "z^4 + c"), (compiles, p.UserEquationSource));
    }

    [Fact]
    public async Task Apply_With_CalcGen_Compiles_What_Is_In_The_Box()
    {
        var p = new FractalParameters { UserEquationSource = "z*z + c", UserEquationUseCalcGen = true };
        var vm = NewEditor(p);
        vm.AutoApply = false;
        string? got = null, error = null;
        vm.HotLoadRequested += (eq, _, _) => { got = eq; return Task.FromResult(error); };
        vm.Source = "z^5 + c";
        await vm.ApplyAsync();
        Assert.Equal(("z^5 + c", "z^5 + c", ""), (got, p.UserEquationSource, vm.Banner));
        Assert.EndsWith("the CalcGen calculator is rendering", vm.StatusLine);
        error = "Compile failed: CS0001 boom";
        await vm.ApplyAsync();
        Assert.Contains("boom", Assert.Single(vm.Problems).Message);
        error = null;
        await vm.ApplyAsync();
        Assert.Empty(vm.Problems);
    }

    [Fact]
    public async Task Save_Writes_The_Selected_One_Revert_Goes_Back_And_An_Example_Is_Unsaved()
    {
        var store = UserEquationStore.Instance;
        const string a = "UE2492_A", b = "UE2492_B";
        try
        {
            store.SaveEquation(a, "z^3 + c", useCalcGen: false);
            var p = new FractalParameters();
            var vm = NewEditor(p);
            int asked = 0;
            vm.NamePromptRequested += _ => { asked++; return Task.FromResult<string?>(b); };
            p.UserEquationPotential = "x^2 + y^2"; p.UserEquationNewtonRoots = "0, 0";
            vm.SelectedSavedName = a;
            Assert.False(vm.IsRealNewton);   // it would hide the equation just opened
            Assert.Null(p.UserEquationNewtonRoots);
            Assert.False(vm.IsDirty);

            // Every setting that is saved with the equation counts, and goes back.
            vm.EscapeRadius = 7;
            Assert.True(vm.IsDirty);
            vm.EscapeRadius = 0;
            Assert.False(vm.IsDirty);
            vm.Source = "z^4 + c"; vm.BailoutCondition = "n > 3"; vm.SmoothingIndex = (int)EquationSmoothing.Measured;
            vm.RotationDegrees = 30;   // not saved with it: stays
            vm.Revert();
            Assert.Equal(("z^3 + c", null, EquationSmoothing.Auto, a, 30.0),
                (p.UserEquationSource, p.UserEquationBailoutCondition, p.UserEquationSmoothing, p.UserEquationName, p.UserEquationRotationDegrees));
            Assert.False(vm.IsDirty);

            vm.Source = "z^5 + c";
            vm.BailoutCondition = "n > 4";
            await vm.SaveSelectedCommand.Execute().ToTask();
            Assert.Equal((0, "z^5 + c", "n > 4"), (asked, store.GetByName(a)!.Source, store.GetByName(a)!.BailoutCondition));
            Assert.False(vm.IsDirty);
            Assert.Equal(a, p.UserEquationName);

            // Opened again on a changed copy: Revert is the saved one.
            var again = NewEditor(new FractalParameters { UserEquationName = a, UserEquationSource = "z^9 + c" });
            Assert.True(again.IsDirty);
            again.Revert();
            Assert.Equal("z^5 + c", again.Source);

            // An example is not the saved equation: Save asks, and the saved one stays.
            vm.ApplyCookbookEntry(EquationCookbook.Entries[0]);
            Assert.Null(vm.SelectedSavedName);
            await vm.SaveSelectedCommand.Execute().ToTask();
            Assert.Equal((1, "z^5 + c"), (asked, store.GetByName(a)!.Source));
            Assert.Equal(EquationCookbook.Entries[0].DslSource, store.GetByName(b)!.Source);
        }
        finally { store.Remove(a); store.Remove(b); }
    }
}
