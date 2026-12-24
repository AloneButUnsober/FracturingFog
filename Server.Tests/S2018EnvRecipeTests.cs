// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2018 (epic #1667, S6) — environment recipes: built-ins guarded against the catalog, user
// recipes round trip (save / rename / delete, built-in names protected), --env-recipe parse
// round trip and Command builder emission, the batch log line, restart dropping the flag,
// and the Environment panel's apply / preview / save.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2018EnvRecipeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ff-s2018-" + Guid.NewGuid().ToString("N"));

    public S2018EnvRecipeTests()
    {
        Directory.CreateDirectory(_dir);
        EnvRecipeLibrary.PathOverride = Path.Combine(_dir, EnvRecipeLibrary.FileName);
    }

    public void Dispose()
    {
        EnvRecipeLibrary.PathOverride = null;
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void Built_In_Recipes_Validate_Against_The_Catalog()
    {
        var names = new[] { "CPU only (deep)", "GPU deep: double", "GPU deep: fp32x2 (two floats)", "GPU deep: fp32 (float-exp)", "LA off", "LA forced on",
                            "GPU LA (opt-in kernels)", "Diagnostics: GPU route log" };
        Assert.Equal(names, EnvRecipeLibrary.BuiltIns.Select(r => r.Name));
        foreach (var r in EnvRecipeLibrary.BuiltIns)
        {
            Assert.Empty(EnvRecipeLibrary.Validate(r));
            Assert.NotEmpty(r.Switches);
            Assert.False(string.IsNullOrWhiteSpace(r.Description));
        }
        Assert.Equal("fp32", EnvRecipeLibrary.Find("gpu deep: FP32 (float-exp)")!.Switches.Single(s => s.Name == "FF_GPU_PERTURB_PRECISION").Value);
    }

    [Theory]
    [InlineData("FF_GPU_PERTURB", "1", null)]
    [InlineData("FF_GPU_PERTURB", "yes", "takes 0 or 1")]
    [InlineData("FF_LA", "2", "takes one of")]
    [InlineData("FF_GPU_PERTURB_PRECISION", "fp32", null)]
    [InlineData("FF_" + "NOPE", "1", "not a known switch")]
    [InlineData("FF_GPU_LA", "", "has no value")]
    public void CheckValue_Follows_Each_Switch_Kind(string name, string value, string? error)
    {
        var got = EnvRecipeLibrary.CheckValue(name, value);
        if (error == null) Assert.Null(got); else Assert.Contains(error, got);
    }

    [Fact]
    public void A_Number_Outside_Its_Range_Is_Refused()
    {
        var n = EnvVarCatalog.All.First(e => e.Kind == EnvVarKind.Number && e.Min is not null);
        Assert.Contains("must be", EnvRecipeLibrary.CheckValue(n.Name, (n.Min!.Value - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Contains("number", EnvRecipeLibrary.CheckValue(n.Name, "abc"));
    }

    [Fact]
    public void User_Recipes_Round_Trip_And_Built_In_Names_Are_Protected()
    {
        var mine = new EnvRecipe { Name = "Bench A", Description = "for rith", Switches = [new("FF_GPU_PERTURB", "1"), new("FF_LA", "0")] };
        Assert.True(EnvRecipeLibrary.TrySaveUser(mine, out var e1), e1);
        var back = EnvRecipeLibrary.Find("bench a")!;
        Assert.Equal("Bench A", back.Name);
        Assert.Equal("for rith", back.Description);
        Assert.Equal(mine.Switches, back.Switches);
        Assert.Equal(EnvRecipeLibrary.BuiltIns.Count + 1, EnvRecipeLibrary.All().Count);

        Assert.False(EnvRecipeLibrary.TrySaveUser(new EnvRecipe { Name = "LA off", Switches = [] }, out var e2));
        Assert.Contains("built-in", e2);
        Assert.False(EnvRecipeLibrary.TrySaveUser(new EnvRecipe { Name = "Bad", Switches = [new("FF_LA", "maybe")] }, out var e3));
        Assert.Contains("FF_LA", e3);

        Assert.True(EnvRecipeLibrary.TryRenameUser("Bench A", "Bench B", out var e4), e4);
        Assert.Null(EnvRecipeLibrary.Find("Bench A"));
        Assert.NotNull(EnvRecipeLibrary.Find("Bench B"));
        Assert.False(EnvRecipeLibrary.TryRenameUser("LA off", "Mine", out _));
        Assert.False(EnvRecipeLibrary.TryRenameUser("Bench B", "LA forced on", out _));

        Assert.False(EnvRecipeLibrary.DeleteUser("CPU only (deep)"));
        Assert.True(EnvRecipeLibrary.DeleteUser("Bench B"));
        Assert.Equal(EnvRecipeLibrary.BuiltIns.Count, EnvRecipeLibrary.All().Count);
    }

    [Fact]
    public void A_Stored_Entry_That_Does_Not_Validate_Is_Left_Out()
    {
        File.WriteAllText(EnvRecipeLibrary.PathOverride!,
            "[{\"Name\":\"Good\",\"Description\":\"\",\"Switches\":[{\"Name\":\"FF_LA\",\"Value\":\"1\"}]}," +
            "{\"Name\":\"Stale\",\"Description\":\"\",\"Switches\":[{\"Name\":\"FF_LA\",\"Value\":\"x\"}]}," +
            "{\"Name\":\"LA off\",\"Switches\":[]}, 42]");
        Assert.Equal(["Good"], EnvRecipeLibrary.LoadUser().Select(r => r.Name));
    }

    [Fact]
    public void Diff_Lists_Every_Change_Including_Switches_Reset_To_Default()
    {
        var recipe = EnvRecipeLibrary.Find("GPU deep: double")!;
        var diff = EnvRecipeLibrary.Diff([new("FF_LA", "0"), new("FF_GPU_PERTURB", "1")], recipe);
        Assert.Equal(["FF_GPU_PERTURB_PRECISION: default → double", "FF_LA: 0 → default"], diff);
        Assert.Empty(EnvRecipeLibrary.Diff(recipe.Switches, recipe));
    }

    [Fact]
    public void Log_Line_Names_The_Recipe_And_A_Shell_Value_That_Won()
    {
        var recipe = EnvRecipeLibrary.Find("GPU deep: double")!;
        var states = EnvironmentSettings.Apply(recipe.Switches,
            n => n switch { "FF_GPU_PERTURB" => "0", "FF_LA" => "1", _ => null }, (_, _) => { });
        string line = EnvRecipeLibrary.Describe(recipe, states);
        Assert.Equal("env recipe 'GPU deep: double': FF_GPU_PERTURB=0 (set in the shell; recipe 1), FF_GPU_PERTURB_PRECISION=double; also set in the shell: FF_LA=1", line);
    }

    [Fact]
    public void Flag_Parses_Is_In_The_Catalog_And_The_Builder_Emits_It()
    {
        Assert.Equal("LA off", EnvRecipeLibrary.NameFrom(["--batch", "--env-recipe", "LA off", "--mode", "poster"]));
        Assert.Null(EnvRecipeLibrary.NameFrom(["--batch", "--env-recipe"]));
        Assert.True(BatchOptions.TryParse(["--batch", "--env-recipe", "LA off", "--region", "Seahorse", "--out", "a.png"], 1, out var opts, out var err), err);
        Assert.Equal("LA off", opts!.EnvRecipeName);
        var spec = BatchFlagCatalog.All.Single(s => s.Name == BatchFlags.EnvRecipe);
        Assert.Equal(BatchFlagSource.EnvRecipe, spec.Source);

        var report = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { EnvRecipeName = "LA off", ThemeName = "Ember" });
        int at = report.Args.ToList().IndexOf(BatchFlags.EnvRecipe);
        Assert.True(at >= 0);
        Assert.Equal("LA off", report.Args[at + 1]);
        Assert.True(BatchOptions.TryParse(new[] { "--batch" }.Concat(report.Args).ToArray(), 1, out var back, out var err2), err2);
        Assert.Equal("LA off", back!.EnvRecipeName);
        Assert.DoesNotContain(BatchFlags.EnvRecipe, BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { ThemeName = "Ember" }).Args);
    }

    [Fact]
    public void Restart_Drops_A_Launch_Recipe()
    {
        var (_, args) = EnvRestart.RelaunchCommand(@"C:\FF\FracturingFog.exe",
            [@"C:\FF\FracturingFog.exe", "--env-recipe", "LA off", "--renderer", "vulkan"], null);
        Assert.Equal(["--renderer", "vulkan"], args);
    }

    [Fact]
    public void Panel_Applies_Previews_Saves_Renames_And_Deletes_Recipes()
    {
        LibraryTestHost.EnsureRx();
        var vm = new EnvironmentPanelViewModel(Path.Combine(_dir, EnvironmentSettings.FileName), launchSaved: [],
            current: _ => new(null, EnvVarSource.Default), launchPlan: null, clearSafeMode: () => { });
        Assert.Equal(EnvRecipeLibrary.BuiltIns.Select(r => r.Name), vm.RecipeNames);
        vm.AllRows.First(r => r.Name == "FF_LA").SelectedChoice = "0";   // a leftover from the last run

        vm.SelectedRecipe = "GPU deep: fp32 (float-exp)";
        Assert.False(vm.CanEditRecipe);
        Assert.Contains("FF_GPU_PERTURB_PRECISION=fp32", vm.RecipeDescription);
        Assert.Contains("FF_LA: 0 → default", vm.RecipePreview);

        Assert.True(vm.ApplyRecipe());
        Assert.Equal([new EnvSetting("FF_GPU_PERTURB", "1"), new EnvSetting("FF_GPU_PERTURB_PRECISION", "fp32")],
            vm.Pending().OrderBy(s => s.Name, StringComparer.Ordinal).ToList());
        Assert.True(vm.HasUnsavedChanges);   // filled, not saved
        Assert.Contains("changes nothing", vm.RecipePreview);

        vm.RecipeName = "My fp32";
        Assert.True(vm.SaveRecipe());
        Assert.Equal("My fp32", vm.SelectedRecipe);
        Assert.True(vm.CanEditRecipe);
        vm.RecipeName = "LA off";
        Assert.False(vm.SaveRecipe());   // built-in name
        Assert.Contains("built-in", vm.Status);

        vm.RecipeName = "My fp32 v2";
        Assert.True(vm.RenameRecipe());
        Assert.Contains("My fp32 v2", vm.RecipeNames);
        Assert.True(vm.DeleteRecipe());
        Assert.DoesNotContain("My fp32 v2", vm.RecipeNames);
        vm.SelectedRecipe = "LA off";
        Assert.False(vm.DeleteRecipe());
    }
}
