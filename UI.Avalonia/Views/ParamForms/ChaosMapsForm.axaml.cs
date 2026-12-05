// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views.ParamForms;

/// <summary>#2073 - Chaos maps template form (Logistic, Lyapunov): Map /
/// Sequence / Speed pages, with the Lyapunov A/B sequence as letter chips.</summary>
public sealed partial class ChaosMapsForm : UserControl
{
    /// <summary>True for a B chip (drawn yellow, so A and B differ by more than the letter).</summary>
    public static readonly IValueConverter IsB = new FuncValueConverter<string?, bool>(s => s == "B");

    public ChaosMapsForm() => AvaloniaXamlLoader.Load(this);

    private FractalParamsViewModel? Vm => DataContext as FractalParamsViewModel;

    private void OnAddA(object? sender, RoutedEventArgs e) => Vm?.AppendLyapunovLetter('A');
    private void OnAddB(object? sender, RoutedEventArgs e) => Vm?.AppendLyapunovLetter('B');
    private void OnRemoveLast(object? sender, RoutedEventArgs e) => Vm?.RemoveLyapunovLetter();
}
