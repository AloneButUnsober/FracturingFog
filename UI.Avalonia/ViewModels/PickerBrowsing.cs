// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2479: what a picker panel (Views/PickerPanelHost) needs from the state behind it. While the panel is
// pinned the picker browses: a click or the arrow keys show an entry at once and nothing closes. Enter, or
// closing the panel, keeps what is shown; Esc puts back what was there before the first entry was shown.

using System;

using FracturingFog.Pickers;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>State of a picker that a panel shows.</summary>
public interface IPickerModel
{
    /// <summary>Raised when a pick is done with the panel. Never while <see cref="Browsing"/>.</summary>
    event Action? CloseRequested;

    /// <summary>The panel is pinned.</summary>
    bool Browsing { get; set; }

    IBrowseUndo? Undo { get; set; }

    /// <summary>The panel opens: no search and no filter is left from the last time.</summary>
    void Opening();

    /// <summary>Keeps what browsing has shown.</summary>
    void Keep();

    /// <summary>Puts back what was there before browsing.</summary>
    void Revert();

    /// <summary>The panel has closed.</summary>
    void Closed();

    /// <summary>The pointer has left the panel.</summary>
    void PointerLeft();
}

/// <summary>Remembers the picture before an entry is only shown, not yet kept.</summary>
public interface IBrowseUndo
{
    /// <summary>Called before each entry is shown; the first call since the last <see cref="Forget"/> or
    /// <see cref="Restore"/> counts. <paramref name="entry"/> is null for a theme from the gallery, where
    /// <paramref name="theme"/> names the theme that is really set, whatever is previewed.</summary>
    void Before(PickerEntry? entry, string? theme = null);

    /// <summary>What is shown stays.</summary>
    void Forget();

    void Restore();
}
