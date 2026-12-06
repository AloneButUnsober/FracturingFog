// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.IO;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.Themes;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

/// <summary>
/// The Slideshow form (#2082, board 26). A plain <see cref="UserControl"/>
/// hosted in a <see cref="Services.PanelHostWindow"/>; window chrome and
/// placement live on the host (<c>AvaloniaDialogs.ShowSlideshowSettingsAsync</c>).
/// Start and the Fractured Waves hand-off close it through
/// <see cref="CloseRequested"/>; the host reads the view model afterwards.
/// </summary>
public sealed partial class SlideshowSettingsView : UserControl, IClosableDialog
{
    public SlideshowSettingsView()
    {
        AvaloniaXamlLoader.Load(this);
        RedesignTheme.Apply(this);
        DataContextChanged += OnDataContextChanged;
    }

    /// <inheritdoc />
    public event EventHandler<bool>? CloseRequested;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not SlideshowSettingsViewModel vm) return;
        vm.StartRequestedRaised -= OnCloseForHost;
        vm.StartRequestedRaised += OnCloseForHost;
        vm.FracturedWavesRequested -= OnCloseForHost;
        vm.FracturedWavesRequested += OnCloseForHost;
        vm.NameFocusRequested -= OnNameFocusRequested;
        vm.NameFocusRequested += OnNameFocusRequested;

        // Up next thumbnails: the cached region PNG is read / rendered off the UI
        // thread, decoded here.
        vm.DecodeThumbnail = png => new Bitmap(new MemoryStream(png));
        vm.LoadInBackground = (work, done) =>
            Task.Run(work).ContinueWith(t =>
            {
                byte[]? png = t.IsCompletedSuccessfully ? t.Result : null;
                Dispatcher.UIThread.Post(() => done(png));
            }, TaskScheduler.Default);
        vm.LoadMissingThumbnails();
    }

    // Start (after any unsaved-changes prompt) and the Fractured Waves hand-off
    // both close the form; the host reads vm.Result / vm.Resume.
    private void OnCloseForHost(object? sender, EventArgs e) => CloseRequested?.Invoke(this, true);

    private void OnNameFocusRequested(object? sender, EventArgs e)
    {
        if (this.FindControl<TextBox>("NameCombo") is { } box)
        {
            box.Focus();
            box.SelectAll();
        }
    }

    private void OnHelpClick(object? sender, RoutedEventArgs e)
        => HelpViewerLauncher.Show(
            TopLevel.GetTopLevel(this) as Window,
            "User/Slideshow-AudioReactive-Guide.md",
            null,
            "Slideshow — Help");
}
