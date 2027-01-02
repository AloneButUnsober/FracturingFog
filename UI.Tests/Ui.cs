// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.ExceptionServices;

using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;

using ReactiveUI.Avalonia;

[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace FracturingFog.UI.Tests;

/// <summary>The one UI thread of the test process, with the app's own styles and no screen.</summary>
internal static class Ui
{
    private static readonly BlockingCollection<Action> Work = new();

    static Ui()
    {
        // Tool windows with their own title bar on every system (#2471).
        Environment.SetEnvironmentVariable("FF_TOOL_TITLE_BAR", "own");
        // The user's settings are neither read nor written.
        string data = Path.Combine(Path.GetTempPath(), "ff-ui-tests-" + Environment.ProcessId);
        Directory.CreateDirectory(data);
        FracturingFog.Abstractions.AppDataPaths.SetProcessRootOverride(data);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(data, true); } catch (IOException) { } };
        var t = new Thread(() =>
        {
            try { Start(); }
            catch (Exception ex) { s_failed = ex; }
            foreach (var a in Work.GetConsumingEnumerable()) a();
        }) { IsBackground = true, Name = "UI" };
        if (OperatingSystem.IsWindows()) t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private static Exception? s_failed;

    private static void Start()
        => AppBuilder.Configure<FracturingFog.UI.Avalonia.App>().UseSkia().WithInterFont().UseReactiveUI(_ => { })
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();

    /// <summary>Runs <paramref name="test"/> on the UI thread in the given culture.</summary>
    public static void Run(Action test, string culture = "", int seconds = 30)
    {
        ExceptionDispatchInfo? error = null;
        using var done = new ManualResetEventSlim();
        Work.Add(() =>
        {
            if (s_failed != null) { error = ExceptionDispatchInfo.Capture(s_failed); done.Set(); return; }
            var before = CultureInfo.CurrentCulture;
            try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture); test(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally { CultureInfo.CurrentCulture = before; done.Set(); }
        });
        if (!done.Wait(TimeSpan.FromSeconds(seconds))) throw new TimeoutException($"The UI thread did not answer for {seconds} seconds.");
        error?.Throw();
    }

    /// <summary>Lets layout, bindings and events that are waiting run.</summary>
    public static void Pump()
    {
        for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }
}
