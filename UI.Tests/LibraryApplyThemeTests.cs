// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using FracturingFog.Abstractions.Assets;
using FracturingFog.Assets;
using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2503: the Library's Apply to view shows the theme, not only its name.</summary>
public class LibraryApplyThemeTests
{
    private const string Mine = "Library apply test";

    internal static (ShellViewModel Shell, FractalRenderHost Host) Make()
    {
        var vs = new FractalViewState { FractalType = FractalType.Mandelbrot, CenterX = -0.5, Zoom = 1 };
        var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), vs, 64, 36, ColorPalette.BuiltIns[0]);
        var shell = new ShellViewModel(host, new FractalInputController(vs), new HostColorThemeService(host),
            new HostHelpContentProvider(), null, AssetSourceRegistry.All());
        return (shell, host);
    }

    private static void Apply(ShellViewModel shell, string theme)
    {
        // The panel's Library: the one in the Control Center is wired by the same method.
        var lib = shell.CreateLibraryPanel(AssetKind.ColorTheme);
        lib.Primary(lib.Items.First(i => i.Name == theme));
    }

    private static void Shows(ShellViewModel shell, FractalRenderHost host, string theme)
    {
        Assert.Equal(theme, ColorPalette.GetStaticName(host.ColorMap));
        Assert.Equal(theme, shell.Main.SelectedTheme);
        Assert.Equal(theme, shell.FloatingMenu.SelectedTheme);
        Assert.Equal(theme, shell.ThemeGallery.CurrentName);
    }

    [Fact]
    public void A_Built_In_Theme_Changes_The_Picture_And_Every_Name() => Ui.Run(() =>
    {
        var (shell, host) = Make();
        string before = ColorPalette.GetStaticName(host.ColorMap);
        string other = ColorPalette.BuiltIns.Select(ColorPalette.GetStaticName).First(n => n != before);
        Apply(shell, other);
        Shows(shell, host, other);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Saved_Theme_Brings_Its_Lighting_Unless_Locked(bool locked) => Ui.Run(() =>
    {
        var fx = LightingFxData.CreateDefault();
        fx.AmbientStrength = 0.77;
        var data = new ColorThemeData
        {
            Name = Mine,
            Stops = [new() { Position = 0f, R = 0, G = 0, B = 0 }, new() { Position = 1f, R = 0, G = 255, B = 255 }],
            LightingPreset = LightingFxPresetData.FromFx(fx),
        };
        Assert.True(UserColorThemeLibrary.Instance.Add(data));
        try
        {
            var (shell, host) = Make();
            shell.Main.LightingLocked = locked;
            double before = shell.Main.ViewState.FractalParameters.Lighting.AmbientStrength;
            Apply(shell, Mine);
            Shows(shell, host, Mine);
            Assert.Equal(locked ? before : 0.77, shell.Main.ViewState.FractalParameters.Lighting.AmbientStrength, 6);
        }
        finally { UserColorThemeLibrary.Instance.Remove(Mine); }
    });

    [Fact]
    public void A_Pick_In_The_Theme_Editor_Is_Named_Everywhere() => Ui.Run(() =>
    {
        var (shell, host) = Make();
        string other = ColorPalette.BuiltIns.Select(ColorPalette.GetStaticName).First(n => n != ColorPalette.GetStaticName(host.ColorMap));
        shell.FloatingMenu.EditThemeCommand.Execute().Subscribe();
        shell.ColorThemeEditor!.SelectedTheme = other;
        Ui.Pump();
        Assert.Equal(other, shell.Main.SelectedTheme);
        Assert.Equal(other, shell.ThemeGallery.CurrentName);
    });
}
