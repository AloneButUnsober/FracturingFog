// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Services/ControlCenterCards.cs
//
// #2111 — detach one Control Center card instead of its whole section. A card is
// a Border.group with a Help.Label (its title); its key is "Section/Title",
// which a saved workspace stores. The card's window holds a fresh section view
// with everything but that card hidden, so the card keeps its section's styles,
// bindings and code-behind.

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

namespace FracturingFog.UI.Avalonia.Services;

/// <summary>Finds, detaches and reopens single Control Center cards.</summary>
public static class ControlCenterCards
{
    /// <summary>The card key a workspace stores.</summary>
    public static string KeyFor(ControlCenterSection section, string title)
        => ControlCenterViewModel.Canonical(section) + "/" + title;

    /// <summary>Splits a card key; false when it names no section.</summary>
    public static bool TryParse(string? key, out ControlCenterSection section, out string title)
    {
        section = default;
        title = "";
        int cut = key?.IndexOf('/') ?? -1;
        if (cut <= 0 || !Enum.TryParse(key![..cut], out section) || !Enum.IsDefined(section)) return false;
        title = key[(cut + 1)..];
        if (s_moved.TryGetValue(key, out var now)) (section, title) = now;
        section = ControlCenterViewModel.Canonical(section);
        return title.Length > 0;
    }

    // Cards that moved to another section or were renamed; saved workspaces still name the old place.
    private static readonly Dictionary<string, (ControlCenterSection, string)> s_moved = new()
    {
        ["Advanced/Remote Rendering"] = (ControlCenterSection.Remote, "Connections"),   // #2504, #2505
        ["Advanced/GPU / Performance"] = (ControlCenterSection.Performance, "GPU"),
        ["Advanced/System"] = (ControlCenterSection.System, "System"),
        ["Advanced/Diagnostics: deep zoom"] = (ControlCenterSection.Performance, "Diagnostics"),
    };

    /// <summary>The cards of a section view that can be detached, with their titles.</summary>
    public static IReadOnlyList<(string Title, Border Card)> CardsIn(Control view)
        => view.GetLogicalDescendants().OfType<Border>()
            .Where(b => b.Classes.Contains("group") && !string.IsNullOrEmpty(Controls.Help.GetLabel(b)))
            .Select(b => (Controls.Help.GetLabel(b)!, b)).ToList();

    /// <summary>Puts a small ⧉ in the corner of every card of a docked section view.</summary>
    public static void AddDetachButtons(Control view, ControlCenterSection section)
    {
        foreach (var (title, card) in CardsIn(view))
        {
            if (card.Child is not { } body) continue;
            var button = new Button
            {
                Content = "⧉",
                FontSize = 11,
                Padding = new Thickness(3, 0),
                MinHeight = 0, MinWidth = 0,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Color.Parse("#8A8A8A")),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -13, -15, 0),
            };
            ToolTip.SetTip(button, $"Open {title} in its own window. It stays in sync with this one, and a saved workspace remembers it.");
            global::Avalonia.Automation.AutomationProperties.SetName(button, "Detach " + title);
            button.Click += (_, _) =>
            {
                if (view.DataContext is ControlCenterViewModel vm) Open(KeyFor(section, title), vm);
            };
            card.Child = null;
            var host = new Panel();
            host.Children.Add(body);
            host.Children.Add(button);
            card.Child = host;
        }
    }

    /// <summary>A section view showing only the named card; null when the section has no such card (it was
    /// renamed since the workspace was saved).</summary>
    public static Control? NewCardView(ControlCenterSection section, string title)
    {
        var view = ControlCenterDetachService.NewSectionView(section);
        var card = CardsIn(view).FirstOrDefault(c => c.Title == title).Card;
        if (card == null) return null;
        card.IsVisible = true;
        for (Control c = card; !ReferenceEquals(c, view) && c.Parent is Control parent; c = parent)
        {
            Show(c, true);   // a part of the section that is not on show (#2508)
            if (parent is Panel p)
                foreach (var other in p.Children)
                    if (!ReferenceEquals(other, c)) Show(other, false);
        }
        return view;

        // Above a binding, which would set it back as soon as the view gets its data.
        static void Show(Control c, bool on) => c.SetValue(Visual.IsVisibleProperty, on, BindingPriority.Animation);
    }

    /// <summary>Open the card in its own window, or bring the open one forward. False when the key names no card.</summary>
    public static bool Open(string key, ControlCenterViewModel vm)
    {
        if (WindowService.FindCard(key) is { } open)
        {
            try { open.Activate(); } catch { }
            return true;
        }
        if (!TryParse(key, out var section, out var title) || NewCardView(section, title) is not { } content) return false;

        content.DataContext = vm;
        content.Margin = new Thickness(12);
        var scroller = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new SolidColorBrush(Color.Parse("#141414")),
        };
        RedesignTheme.Apply(scroller);
        content.Loaded += (_, _) => RedesignTheme.CapsSectionHeaders(content);

        var host = new PanelHostWindow(
            scroller,
            new PanelHostOptions(
                title + " — " + ControlCenterViewModel.LabelFor(section),
                Width: 520, MinWidth: 300, MinHeight: 120,
                SizeToContentHeight: true, CanResize: true, ShowInTaskbar: true,
                StartupLocation: WindowStartupLocation.CenterOwner,
                Background: new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E))));

        WindowService.RegisterCard(key, host);
        WindowService.ShowTool(host);
        return true;
    }
}
