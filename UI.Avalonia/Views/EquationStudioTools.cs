// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Media;

using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2494 — the Examples picker and the Equation Morph window of an Equation Studio.</summary>
public sealed class EquationStudioTools
{
    private readonly UserEquationViewModel _editor;
    private readonly PickerViewModel _examples;
    private readonly Action<EquationMorphViewModel> _wireMorph;
    private Action<PickerEntry> _use;
    private Control? _anchor;
    private Window? _studio, _morphWindow;
    private EquationMorphViewModel? _morph;

    /// <param name="draw">Draws an example at its own view.</param>
    /// <param name="look">Names the colours of the render.</param>
    /// <param name="wireMorph">Gives a new Morph panel what only the host can do. Show is wired here.</param>
    public EquationStudioTools(UserEquationViewModel editor, Func<EquationShot, int, int, CancellationToken, Task<IImage?>>? draw,
        Func<string>? look, Action<EquationMorphViewModel> wireMorph)
    {
        (_editor, _wireMorph, _use) = (editor, wireMorph, UseInEditor);
        _examples = ExamplesPicker.Create(draw, look);
        _examples.Chosen += e => _use(e);
        _examples.DetailActionRequested += (id, e) => Put(OpenMorph(), id == ExamplesPicker.MorphA, e);
        editor.BlendEnded += () => _morph?.ShownNoMore();
        editor.MorphRequested += () => OpenMorph();
    }

    /// <summary>Why a blend cannot be shown on the live render now, or null.</summary>
    public Func<string?>? CannotShow { get; set; }

    /// <summary>The open Morph panel, or null.</summary>
    public EquationMorphViewModel? Morph => _morph;

    public void Attach(Window studio, UserEquationView view)
    {
        _studio = studio;
        _editor.CookbookRequested += () => Pick(view.ExamplesButton, UseInEditor);
    }

    private void UseInEditor(PickerEntry e)
    {
        if (e.Payload is CookbookEntry c) _editor.ApplyCookbookEntry(c);
        else if (e.Payload is UserEquationEntry u) _editor.SelectedSavedName = u.Name;
    }

    private void Pick(Control? anchor, Action<PickerEntry> use)
    {
        if (PickerPanels.Current?.Examples(() => _examples) is not { } panel) return;
        _use = use;
        // Pinned for one button and wanted at another: it moves there.
        if (panel.IsOpen && !ReferenceEquals(_anchor, anchor)) panel.Close();
        _anchor = anchor;
        if (!panel.IsOpen) ExamplesPicker.Reload(_examples);
        panel.Toggle(anchor);
    }

    private static void Put(EquationMorphViewModel morph, bool a, PickerEntry e)
        => (a ? morph.A : morph.B).Text = ExamplesPicker.SourceOf(e);

    private EquationMorphViewModel OpenMorph()
    {
        if (_morph is { } open) { _morphWindow?.Activate(); return open; }
        var vm = _morph = new EquationMorphViewModel(() => _editor.Source)
        {
            Show = blend =>
            {
                if (blend != null && CannotShow?.Invoke() is { } why) return why;
                _editor.ShowBlend(blend);
                return null;
            },
        };
        _wireMorph(vm);
        var view = new EquationMorphView();
        view.ExamplesRequested += (button, a) => Pick(button, e => Put(vm, a, e));
        var win = _morphWindow = new PanelHostWindow(view, new PanelHostOptions(
            "Equation Morph", Width: 780, Height: 660, MinWidth: 340, MinHeight: 380,
            SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true,
            StartupLocation: WindowStartupLocation.CenterOwner, Background: new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1C))))
        {
            DataContext = vm,
        };
        win.Closed += (_, _) =>
        {
            _morph = null;
            _morphWindow = null;
            vm.Closed();
        };
        if (_studio is { IsVisible: true }) win.Show(_studio); else WindowService.ShowTool(win);
        vm.RefreshStrip();
        return vm;
    }
}
