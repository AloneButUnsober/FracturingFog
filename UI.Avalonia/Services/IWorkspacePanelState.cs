// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

namespace FracturingFog.UI.Avalonia.Services;

/// <summary>
/// #2066 — a panel whose place inside it (current section, scroll position)
/// a workspace saves, so a recalled workspace opens each panel where you left
/// it. <see cref="WorkspaceService"/> looks for the first control in a tool
/// window that implements this.
/// </summary>
public interface IWorkspacePanelState
{
    /// <summary>Key of the section showing, or null.</summary>
    string? PanelSection { get; }

    /// <summary>Vertical scroll offset of the panel's content.</summary>
    double PanelScroll { get; }

    /// <summary>Open <paramref name="section"/> (when known) and scroll to <paramref name="scroll"/>.</summary>
    void RestorePanel(string? section, double scroll);
}
