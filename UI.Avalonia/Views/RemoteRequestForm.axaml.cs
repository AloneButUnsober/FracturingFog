// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Views/RemoteRequestForm.axaml.cs
// The render request of the former client window (#2505): what to render on the chosen connection's
// server. It goes when the Command panel can make the same requests (#2506).

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace FracturingFog.UI.Avalonia.Views;

public partial class RemoteRequestForm : UserControl
{
    public RemoteRequestForm() => AvaloniaXamlLoader.Load(this);
}
