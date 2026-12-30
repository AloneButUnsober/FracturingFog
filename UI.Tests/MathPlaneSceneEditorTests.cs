// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2220: the Math Plane scene text, 2D and 3D, in the code editor.</summary>
public class MathPlaneSceneEditorTests
{
    private const string Script2D = "v1; point A 1 2 #E69F00; vector v 1 0 #56B4E9; curve f explicit \"sin(x) + 1\" #009E73; step 1 show A; with 0.5 move A 2 1; step 2 ease in draw f; step 1 caption \"The end\"";
    private const string Script3D = "v1; grid xy yz; vector v 1 0 0 #E69F00; surface S explicit \"x*y / 4\" #56B4E980 mesh 32; fractal F Mandelbulb BulbPower=8 hidden; step 1 show F; with move v 0 1 0";

    private sealed class Rig : IDisposable
    {
        public readonly FractalViewState View;
        public readonly MathPlaneSectionViewModel? Vm2;
        public readonly MathPlane3DSectionViewModel? Vm3;
        public readonly UserControl Panel;
        public readonly Window Window;
        public int Renders;

        public Rig(bool three, string scene, double width = 420)
        {
            DslEditorPrefsService.SetCodeView(MathPlaneSceneEditor.PrefsKey, true);
            DslEditorPrefsService.SetSize(MathPlaneSceneEditor.HeightKey, null);
            View = new FractalViewState { FractalType = three ? FractalType.MathPlane3D : FractalType.MathPlane };
            if (three) View.FractalParameters.MathPlane3DScene = scene; else View.FractalParameters.MathPlaneScene = scene;
            Panel = three ? new MathPlane3DPanel() : new MathPlanePanel();
            Panel.DataContext = three ? Vm3 = new MathPlane3DSectionViewModel(View, () => Renders++, () => { })
                                      : Vm2 = new MathPlaneSectionViewModel(View, () => Renders++, () => { });
            Vm2?.Refresh();
            Vm3?.Refresh();
            var other = new TextBox();
            DockPanel.SetDock(other, Dock.Bottom);
            Window = new Window { Width = width, Height = 900, WindowDecorations = WindowDecorations.None, Content = new DockPanel { Children = { other, new ScrollViewer { Content = Panel } } } };
            Other = other;
            Window.Show();
            Panel.FindControl<MenuItem>("MenuSceneText")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Ui.Pump();
            Box = Panel.FindControl<MathPlaneSceneEditor>("SceneEditor")!;
        }

        public TextBox Other { get; }
        public MathPlaneSceneEditor Box { get; }
        public TextEditor Code => Box.GetVisualDescendants().OfType<TextEditor>().Single();
        public string Stored => (Vm2 != null ? View.FractalParameters.MathPlaneScene : View.FractalParameters.MathPlane3DScene) ?? "";

        public void Focus() { Code.TextArea.Focus(); Ui.Pump(); }
        public void AtEnd() { Focus(); Code.CaretOffset = Code.Document.TextLength; }
        // A real key press comes before its text; the editor drops text that follows a Ctrl chord.
        public void Type(string text) { Window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.None); foreach (char c in text) Window.KeyTextInput(c.ToString()); Ui.Pump(); }
        public void Key(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { Window.KeyPressQwerty(k, m); Ui.Pump(); }
        public CompletionList? List => typeof(DslCodeEditor).GetField("_completion", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(Box.Editor) is CompletionWindow w ? w.CompletionList : null;

        public void Dispose() { Window.Close(); Ui.Pump(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Text_Shows_One_Statement_Per_Line_And_Stays_Stored_On_One(bool three) => Ui.Run(() =>
    {
        string scene = three ? Script3D : Script2D;
        using var r = new Rig(three, scene);
        Assert.True(r.Code.IsEffectivelyVisible);                  // starts in the code view
        Assert.Equal(scene.Split("; "), r.Code.Text.Split('\n'));
        r.Focus();
        r.Other.Focus();
        Ui.Pump();
        Assert.Equal(scene, r.Stored);                             // looking changes nothing
        Assert.Equal(0, r.Renders);

        r.AtEnd();
        r.Key(PhysicalKey.Enter);
        r.Type("with wait");
        Assert.True(r.Box.IsPending);
        Assert.Equal(scene, r.Stored);                             // not while typing
        r.Other.Focus();
        Ui.Pump();
        Assert.Equal(scene + "; with wait", r.Stored);             // on leaving the box
        Assert.False(r.Box.IsPending);
        Assert.Equal(1, r.Renders);
        Assert.Null(r.Box.Error);
    });

    [Fact]
    public void Ctrl_Enter_Applies_And_Keeps_The_Caret() => Ui.Run(() =>
    {
        using var r = new Rig(false, "v1; point A 1 2");
        r.AtEnd();
        r.Type("3");
        r.Key(PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.Equal("v1; point A 1 23", r.Stored);
        Assert.Equal("v1\npoint A 1 23", r.Code.Text);
        Assert.Equal(r.Code.Document.TextLength, r.Code.CaretOffset);
        // An edit made elsewhere shows up here.
        r.Vm2!.ShowGrid = false;
        Ui.Pump();
        Assert.Contains("grid off", r.Code.Text.Split('\n'));
    });

    [Theory]
    [InlineData(false, "v1; point A 1 2; vector v 1 0", "point A 9 9", "A", "Line 4, column 7: name 'A' is already used")]
    [InlineData(true, "v1; vector v 1 0 0", "step 1 draw q", "step 1 draw q", "Line 3, column 1: no object called 'q'")]
    public void An_Error_Is_Marked_Where_It_Is(bool three, string scene, string line, string marked, string message) => Ui.Run(() =>
    {
        using var r = new Rig(three, scene);
        r.AtEnd();
        r.Code.Document.Insert(r.Code.Document.TextLength, "\n" + line);
        Ui.Pump();
        Assert.Null(r.Box.Error);                                  // after 1200 ms, not at once
        r.Box.Check();
        Assert.Equal(message, r.Box.Error);
        var e = r.Box.Editor.CurrentError!.Value;
        Assert.Equal(marked, r.Code.Document.GetText(e.Start, e.Length));
        Assert.True(e.IsError);
        r.Box.Apply();
        Ui.Pump();
        Assert.True(r.Panel.FindControl<Border>("SceneTextPane")!.IsVisible);
        Save(r.Window, three ? "scene-3d-error" : "scene-2d-error");
        // The mark goes when the text is right again.
        r.Code.Text = "v1\npoint B 1 2" + (three ? " 3" : "");
        r.Box.Check();
        Assert.Null(r.Box.Error);
        Assert.Null(r.Box.Editor.CurrentError);
    });

    [Fact]
    public void Completion_Lists_What_Fits_And_Enter_After_A_Whole_Word_Is_A_New_Line() => Ui.Run(() =>
    {
        using var r = new Rig(false, Script2D);
        r.AtEnd();
        r.Key(PhysicalKey.Enter);
        r.Type("st");
        Assert.Contains("step", r.List!.CompletionData.Select(d => d.Text));
        r.Key(PhysicalKey.Enter);                                  // takes the word
        Assert.EndsWith("\nstep", r.Code.Text.Replace("\r", ""));
        r.Type(" 1 move ");
        r.Key(PhysicalKey.Space, RawInputModifiers.Control);
        Assert.Equal(new[] { "A", "v" }, r.List!.CompletionData.Select(d => d.Text));
        r.Type("A 1 1");
        r.Key(PhysicalKey.Enter);
        r.Type("with 1 show v");
        Assert.NotNull(r.List);
        int lines = r.Code.LineCount;
        r.Key(PhysicalKey.Enter);
        Assert.Null(r.List);
        Assert.Equal(lines + 1, r.Code.LineCount);
        r.Box.Apply();
        Assert.EndsWith("; step 1 move A 1 1; with 1 show v", r.Stored);
        Assert.Null(r.Box.Error);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Step_Picked_In_The_Strip_Moves_The_Caret(bool three) => Ui.Run(() =>
    {
        using var r = new Rig(three, three ? Script3D : Script2D);
        IMathPlaneScriptStrip strip = three ? r.Vm3! : r.Vm2!;
        strip.SelectedScriptRow = strip.ScriptRows[1];
        Ui.Pump();
        string line = r.Code.Document.GetText(r.Code.Document.GetLineByOffset(r.Code.CaretOffset));
        Assert.StartsWith("with ", line);
        Assert.Equal(r.Code.Document.GetLineByOffset(r.Code.CaretOffset).Offset, r.Code.CaretOffset);
        DslEditorPrefsService.SetCodeView(MathPlaneSceneEditor.PrefsKey, false);       // the plain box too
        strip.SelectedScriptRow = strip.ScriptRows[0];
        Ui.Pump();
        Assert.Equal((r.Box.Editor.Text ?? "").IndexOf("step ", StringComparison.Ordinal), r.Box.Editor.CaretOffset);
        DslEditorPrefsService.SetCodeView(MathPlaneSceneEditor.PrefsKey, true);
    });

    [Fact]
    public void Format_Splits_Statements_And_Brackets_Are_Left_Alone() => Ui.Run(() =>
    {
        using var r = new Rig(false, "v1");
        r.AtEnd();
        r.Code.Text = "v1; point A 1 2;point B 2 1";
        var buttons = r.Box.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
        Assert.DoesNotContain(buttons, b => b.Content as string == "( )");
        r.Key(PhysicalKey.F, RawInputModifiers.Shift | RawInputModifiers.Alt);
        Assert.Equal("v1\npoint A 1 2\npoint B 2 1", r.Code.Text);
    });

    [Theory]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    [InlineData(false, 300)]
    public void The_Box_Fits_And_Looks_Right(bool three, double width) => Ui.Run(() =>
    {
        using var r = new Rig(three, three ? Script3D : Script2D, width);
        Assert.InRange(r.Box.Bounds.Width, 150, width);
        Assert.InRange(r.Code.Bounds.Height, 138, 422);
        double before = r.Code.Bounds.Height;
        r.Code.Text += string.Concat(Enumerable.Repeat("\nstep 1 wait", 3));   // the box grows with the text
        Ui.Pump();
        Assert.True(r.Code.Bounds.Height > before);
        r.Code.Text += string.Concat(Enumerable.Repeat("\nstep 1 wait", 40));
        Ui.Pump();
        Assert.InRange(r.Code.Bounds.Height, before, 422);
        r.Window.Content = null;
    });

    // The user found the box small and could not size it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Grip_Sizes_The_Box_And_The_Height_Is_Kept(bool three) => Ui.Run(() =>
    {
        string scene = three ? Script3D : Script2D;
        Rect On(Rig r, Control c) => new Rect(c.Bounds.Size).TransformToAABB(c.TransformToVisual(r.Window)!.Value);
        void Drag(Rig r, double by)
        {
            var p = On(r, r.Box.Grip).Center;
            r.Window.MouseMove(p); r.Window.MouseDown(p, MouseButton.Left);
            for (int i = 1; i <= 5; i++) { r.Window.MouseMove(p + new Point(0, by * i / 5), RawInputModifiers.LeftMouseButton); Ui.Pump(); }
            r.Window.MouseUp(p + new Point(0, by), MouseButton.Left); Ui.Pump();
        }
        double auto, tall;
        using (var r = new Rig(three, scene))
        {
            r.Box.BringIntoView(); Ui.Pump();
            auto = r.Box.Editor.Bounds.Height;
            double low = On(r, r.Box.Editor).Bottom;
            Drag(r, -200);
            tall = r.Box.Editor.Bounds.Height;
            Assert.Equal(auto + 200, tall, 1.0);
            Assert.Equal(low, On(r, r.Box.Editor).Bottom, 1.0);   // it grows upwards, the panel scrolls along
            Assert.Equal(tall - 2, r.Code.Bounds.Height, 4.0);
            r.Code.Text += "\nstep 1 wait"; Ui.Pump();
            Assert.Equal(tall, r.Box.Editor.Bounds.Height, 1.0);
            Drag(r, -5000);
            Assert.InRange(On(r, r.Box.Grip).Top, 0, r.Window.Bounds.Height);   // the grip stays in reach
            Drag(r, 5000);
            Assert.Equal(60, r.Box.Editor.Bounds.Height, 1.0);
        }
        DslEditorPrefsService.SetSize(MathPlaneSceneEditor.HeightKey, tall);
        Assert.Equal(tall, DslEditorPrefsStore.Load().Sizes[MathPlaneSceneEditor.HeightKey]);
        var form = new MathPlaneSceneEditor { Text = scene, Is3D = three, GripBelow = true };
        var w = new Window { Width = 500, Height = 800, WindowDecorations = WindowDecorations.None, Content = new StackPanel { Children = { form } } };
        w.Show(); Ui.Pump();
        Assert.Equal(tall, form.Editor.Bounds.Height, 1.0);
        Assert.True(form.Grip.TranslatePoint(default, w)!.Value.Y > form.Editor.TranslatePoint(new Point(0, form.Editor.Bounds.Height), w)!.Value.Y);
        var g = form.Grip.TranslatePoint(new Point(20, 5), w)!.Value;
        w.MouseMove(g); w.MouseDown(g, MouseButton.Left); w.MouseUp(g, MouseButton.Left);
        w.MouseDown(g, MouseButton.Left); w.MouseUp(g, MouseButton.Left); Ui.Pump();
        Assert.Equal(auto, form.Editor.Bounds.Height, 1.0);   // a double click: as tall as the text
        Assert.Null(DslEditorPrefsService.GetSize(MathPlaneSceneEditor.HeightKey));
        w.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pictures(bool three) => Ui.Run(() =>
    {
        double width = 420;
        using var r = new Rig(three, three ? Script3D : Script2D, width);
        r.Box.BringIntoView();
        Assert.Null(ToolTip.GetTip(r.Box));   // it would cover the editor's own hover texts
        Assert.Contains(r.Code.TextArea.LeftMargins, m => m is SceneStepMargin && m.Bounds.Width > 0);
        Save(r.Window, $"scene-{(three ? "3d" : "2d")}-{width}");
    });

    /// <summary>With FF_LAB_PICTURE set to a folder, what a test looks at is saved there.</summary>
    private static void Save(Window w, string name)
    {
        if (Environment.GetEnvironmentVariable("FF_LAB_PICTURE") is not { Length: > 0 } folder) return;
        Ui.Pump();
        w.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"));
    }
}
