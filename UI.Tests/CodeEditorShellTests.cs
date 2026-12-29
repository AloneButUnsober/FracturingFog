// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Collections.ObjectModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using FracturingFog.Hosting;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2491: the code-editor shell, with a host of its own and not the Physics Lab.</summary>
public class CodeEditorShellTests
{
    /// <summary>The smallest editor on the shell.</summary>
    private sealed class Editor : UserControl, IDockedRenderClient
    {
        public readonly CodeEditorShell Shell;
        public readonly TextBlock Header = new() { Text = "the header" }, Inspector = new() { Text = "the inspector" }, Start = new() { Text = "the start page" };
        public readonly ObservableCollection<CodeProblem> Problems = new();
        public int Applied, Fixed;

        public Editor()
        {
            RedesignTheme.Apply(this);
            Shell = new CodeEditorShell("ShellTest", "the test", DslLanguage.Equation, Header, Inspector)
            {
                CodeColumnHolds = "the formula", Apply = () => Applied++, ApplyFix = () => Fixed++, Problems = Problems,
            };
            Shell.Editor.Text = "z*z + cc";
            Shell.Drawer.Add("more", "More", new TextBlock { Text = "the host's tab" }, "More");
            Content = Shell;
        }

        public void AttachFrame(DockedRenderFrame frame) => Shell.AttachFrame(frame);
        public void ApplyRenderMode(DockedRenderMode mode) => Shell.ApplyRenderMode(mode);
    }

    private static readonly CodeProblem Unknown = new(1, 7, "Unknown name cc", "c", 6, 2);

    private static Window Show(Control content, double width)
    {
        File.Delete(Path.Combine(FracturingFog.Abstractions.AppDataPaths.Root, "drawers.json"));
        BottomDrawer.Reload();
        var w = new Window { Width = width, Height = 700, WindowDecorations = WindowDecorations.None, Content = content };
        w.Show();
        Ui.Pump();
        return w;
    }

    private static string[] Texts(Visual v)
        => v.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Height > 0).Select(t => t.Text ?? "").ToArray();

    private static Button[] Buttons(Visual v, string text)
        => v.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content is string s && s.StartsWith(text)).ToArray();

    private static void Click(Window w, Visual v)
    {
        var p = v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), w)!.Value;
        w.MouseMove(p); w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left);
        Ui.Pump();
    }

    private static double X(Control c, Window w) => c.TranslatePoint(default, w)!.Value.X;

    [Fact]
    public void Each_Width_Has_Its_Layout() => Ui.Run(() =>
    {
        using var host = new FractalRenderHost(new PanelWidthTests.NullRenderer(), new FractalViewState { FractalType = FractalType.Mandelbrot, Zoom = 1 }, 64, 36, ColorPalette.BuiltIns[0]);
        var ed = new Editor();
        var frame = new DockedRenderFrame(ed, Guid.NewGuid().ToString("N"), host, null, () => null);
        var w = Show(frame, 1700);
        try
        {
            // Forth and back: the parts move between the layouts, none is left behind in the old one.
            foreach (double width in new[] { 1700.0, 1000, 420, 1000, 1700, 420, 1700 })
            {
                w.Width = width;
                Ui.Pump();
                Assert.Contains("the header", Texts(w));
                Assert.Contains("the inspector", Texts(w));
                bool code = ed.Shell.Editor.IsAttachedToVisualTree() && ed.Shell.Editor.IsEffectivelyVisible;
                Assert.Equal(width > 500, code);
                Assert.Equal(width < 1700, Buttons(w, "Dock here").Length == 1);
                Assert.Equal(width < 500, Buttons(w, "✎ Edit…").Length == 1);
                if (width < 1700) continue;
                Assert.Equal(DockedRenderMode.Docked, frame.Mode);
                Assert.Equal(CodeEditorShell.CodeWidth, X(frame.Mirror, w), 1.0);
                Assert.Equal(w.Bounds.Width - CodeEditorShell.InspectorWidth, X(frame.Mirror, w) + frame.Mirror.Bounds.Width, 1.0);
                Assert.True(frame.Mirror.Bounds.Height > 500);
            }
            // Narrow: the code and the inspector take turns, and the code keeps its text.
            w.Width = 420;
            Ui.Pump();
            var edit = Buttons(w, "✎ Edit…").Single();
            Assert.StartsWith("Show the formula ", ToolTip.GetTip(edit) as string);
            Click(w, edit);
            Assert.True(ed.Shell.Editor.IsAttachedToVisualTree());
            Assert.Equal("z*z + cc", ed.Shell.Editor.Text);
            Assert.DoesNotContain("the inspector", Texts(w));
            Click(w, Buttons(w, "‹ Inspector").Single());
            Assert.Contains("the inspector", Texts(w));
        }
        finally
        {
            w.Content = null;
            frame.Content = null;
            w.Close();
        }
    });

    [Fact]
    public void Problems_Are_Listed_Underlined_And_In_View_With_Another_Tab() => Ui.Run(() =>
    {
        var ed = new Editor();
        var w = Show(ed, 1000);
        Assert.Contains("No problems.", Texts(ed.Shell.Drawer));
        Assert.Null(ed.Shell.Editor.CurrentError);

        ed.Problems.Add(Unknown);
        ed.Problems.Add(new CodeProblem(0, 0, "Too long", null, 0, 0));
        Ui.Pump();
        Assert.Equal((6, 2, "Unknown name cc", true), ed.Shell.Editor.CurrentError);
        var texts = Texts(ed.Shell.Drawer);
        Assert.DoesNotContain("No problems.", texts);
        Assert.Contains("2", texts);
        Assert.Contains("1:7", texts);
        Assert.Contains("Too long", texts);
        Assert.Null(ed.Shell.Drawer.Notice);
        Assert.Single(Buttons(w, "Apply fix"));   // only the one that has a fix
        Click(w, Buttons(w, "Apply fix").Single());
        Assert.Equal(1, ed.Fixed);

        // Another tab, or none: the first problem stays in view, and "+1 more" leads to the list.
        ed.Shell.Drawer.Show("more");
        Ui.Pump();
        texts = Texts(ed.Shell.Drawer);
        Assert.Contains("the host's tab", texts);
        Assert.Contains("Unknown name cc", texts);
        Assert.DoesNotContain("Too long", texts);
        ed.Shell.Drawer.IsOpen = false;
        Ui.Pump();
        Assert.Contains("Unknown name cc", Texts(ed.Shell.Drawer));
        Click(w, Buttons(w, "+1 more").Single());
        Assert.Contains("Too long", Texts(ed.Shell.Drawer));

        // A hint is not an error; no problem, nothing.
        ed.Problems.Clear();
        ed.Problems.Add(Unknown with { IsHint = true });
        Assert.Equal((6, 2, "Unknown name cc", false), ed.Shell.Editor.CurrentError);
        ed.Problems.Clear();
        Ui.Pump();
        Assert.Null(ed.Shell.Editor.CurrentError);
        Assert.Contains("No problems.", Texts(ed.Shell.Drawer));

        // Another list: the old one says nothing any more.
        ed.Shell.Problems = new() { Unknown };
        ed.Problems.Add(new CodeProblem(0, 0, "from the old list", null, 0, 0));
        ed.Problems.Clear();
        Ui.Pump();
        Assert.Contains("Unknown name cc", Texts(ed.Shell.Drawer));
        Assert.NotNull(ed.Shell.Editor.CurrentError);
        w.Close();
    });

    [Fact]
    public void Keys_Banner_Status_And_Start_Page() => Ui.Run(() =>
    {
        var ed = new Editor();
        var w = Show(ed, 1000);
        Click(w, ed.Shell.Editor);
        Assert.True(ed.Shell.Editor.IsKeyboardFocusWithin);
        w.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
        Assert.Equal((1, 0), (ed.Applied, ed.Fixed));
        w.KeyPress(Key.OemPeriod, RawInputModifiers.Control, PhysicalKey.Period, null);
        Assert.Equal((1, 1), (ed.Applied, ed.Fixed));
        Assert.Equal("z*z + cc", ed.Shell.Editor.Text);

        ed.Shell.SetBanner("Edited: Apply to render it.", false);
        ed.Shell.SetStatus("Compiled", CodeStatus.Good);
        Ui.Pump();
        Assert.Contains("Edited: Apply to render it.", Texts(w));
        Assert.Contains("Compiled", Texts(w));
        ed.Shell.SetBanner("", false);
        Ui.Pump();
        Assert.DoesNotContain("Edited: Apply to render it.", Texts(w));

        // The start page takes the whole window; the parts are there again after it, also when the width changed meanwhile.
        ed.Shell.Start = ed.Start;
        Ui.Pump();
        Assert.Equal(["the start page"], Texts(w));
        ed.Shell.ApplyRenderMode(DockedRenderMode.Compact);
        ed.Shell.Start = null;
        Ui.Pump();
        Assert.Contains("the header", Texts(w));
        Assert.Contains("the inspector", Texts(w));
        Assert.DoesNotContain("the start page", Texts(w));
        w.Close();
    });
}
