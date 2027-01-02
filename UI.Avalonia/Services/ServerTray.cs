// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Services/ServerTray.cs
// #2510 — an optional icon in the system tray (the menu bar on macOS) for the render server of this
// computer: its state, and start, restart and stop. It belongs to this program and goes with it; the
// server itself goes on. Off unless the user switches it on.

using System;
using System.ComponentModel;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

using FracturingFog.Abstractions;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Services;

public sealed class ServerTray : IDisposable
{
    private readonly ServerAdminViewModel _server;
    private readonly Action _open;
    private readonly NativeMenuItem _state = new() { IsEnabled = false };
    private readonly NativeMenuItem _start = new("Start the server");
    private readonly NativeMenuItem _restart = new("Restart the server");
    private readonly NativeMenuItem _stop = new("Stop the server");
    private readonly Action<string>? _tip;
    private IDisposable? _icon;

    /// <summary>Puts an icon with this menu in the tray; returns what sets its tooltip and what takes it away.
    /// Replaced by tests: they run without a tray.</summary>
    public static Func<NativeMenu, Action, (Action<string> Tip, IDisposable Icon)> Show { get; set; } = ShowIcon;

    public NativeMenu Menu { get; } = new();

    /// <param name="open">Brings the program to the front with the server's page.</param>
    public ServerTray(ServerAdminViewModel server, Action open)
    {
        (_server, _open) = (server, open);
        var page = new NativeMenuItem("Open the server's page…");
        page.Click += (_, _) => _open();
        _start.Click += (_, _) => _server.StartCommand.Execute().Subscribe();
        _restart.Click += async (_, _) => { if (!await _server.RestartOrAskAsync()) _open(); };
        _stop.Click += async (_, _) => { if (!await _server.StopOrAskAsync()) _open(); };
        foreach (var i in new NativeMenuItemBase[] { _state, new NativeMenuItemSeparator(), page, _start, _restart, _stop }) Menu.Items.Add(i);

        (_tip, _icon) = Show(Menu, _open);
        _server.PropertyChanged += OnServerChanged;
        _server.TrayWatches = true;
        Update();
    }

    private void OnServerChanged(object? sender, PropertyChangedEventArgs e) => Update();

    private void Update()
    {
        if (_icon == null) return;
        string text = "Server: " + (_server.StateText is { Length: > 0 } s ? char.ToLowerInvariant(s[0]) + s[1..] : "…") + (_server.IsPaused ? " (refreshing is paused)" : "");
        if (_state.Header != text) { _state.Header = text; _tip?.Invoke("Fracturing Fog. " + text); }
        _start.IsEnabled = _server.CanStart;
        // A server that was started elsewhere is stopped there.
        _restart.IsEnabled = _stop.IsEnabled = _server.CanRestart;
    }

    public void Dispose()
    {
        if (_icon == null) return;
        _server.PropertyChanged -= OnServerChanged;
        _server.TrayWatches = false;
        _icon.Dispose();
        _icon = null;
    }

    private static (Action<string>, IDisposable) ShowIcon(NativeMenu menu, Action open)
    {
        using var asset = AssetLoader.Open(new Uri("avares://FracturingFog.UI.Avalonia/Assets/FracturingFog.ico"));
        var icon = new TrayIcon { Icon = new WindowIcon(asset), Menu = menu, IsVisible = true };
        icon.Clicked += (_, _) => open();
        // Held by the application, it is taken away when the program ends.
        if (Application.Current is { } app) TrayIcon.SetIcons(app, new TrayIcons { icon });
        return (tip => icon.ToolTipText = tip, new Gone(icon));
    }

    private sealed class Gone(TrayIcon icon) : IDisposable
    {
        public void Dispose()
        {
            icon.IsVisible = false;
            if (Application.Current is { } app) TrayIcon.SetIcons(app, new TrayIcons());
            icon.Dispose();
        }
    }

    // ── The choice ────────────────────────────────────────────────────────

    private static string ChoiceFile => AppDataPaths.Combine("server-tray.txt");

    /// <summary>The user wants the icon. Off by default.</summary>
    public static bool Wanted
    {
        get { try { return File.Exists(ChoiceFile) && File.ReadAllText(ChoiceFile).Trim() == "on"; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; } }
        set { try { AtomicFile.WriteAllText(ChoiceFile, value ? "on" : "off"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>What to expect on this system.</summary>
    public static string SystemNote =>
        OperatingSystem.IsWindows() ? "The icon may be behind the arrow beside the clock."
        : OperatingSystem.IsMacOS() ? "The icon is in the menu bar."
        : "Some desktops have no place for such icons (GNOME needs an extension). If none appears, this one has none.";
}
