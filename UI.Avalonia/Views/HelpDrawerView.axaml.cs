// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>#2093: the help drawer's content (see HelpDrawerViewModel).</summary>
public partial class HelpDrawerView : UserControl
{
    public HelpDrawerView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
