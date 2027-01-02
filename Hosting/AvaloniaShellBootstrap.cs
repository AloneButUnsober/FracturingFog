// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Hosting/AvaloniaShellBootstrap.cs
//
// Replaces the proof-of-life AvaloniaBootstrap from Phase 2.1. Wires the
// full Phase 2.3 stack:
//
//   GpuSurface → RendererFactory → FractalRenderHost
//                                    + FractalInputController
//                                    + HostColorThemeService
//                                    + HostHelpContentProvider
//                                    + (optional) IPaletteExtractionService
//
//   ShellViewModel(renderHost, input, theme, help)  →  MainWindow.DataContext
//
// Host-handled events (file dialogs, palette extraction, system browser)
// are wired here so the Avalonia VM tree stays free of System.Drawing /
// System.Diagnostics.Process / Windows-only APIs.
//
// Lives in the main FracturingFog WinExe so RendererFactory + the
// IColorMap + UserColorThemeLibrary stack are reachable without dragging
// them into UI.Avalonia.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.Services;

using FracturingFog.Abstractions;
using FracturingFog.Audio;
using FracturingFog.Help;
using FracturingFog.Imaging;
using FracturingFog.Input;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Silk;
using FracturingFog.Rendering.Vulkan;   // V3-GUI (#57): VulkanComputeKernel
using FracturingFog.Rendering.Silk.Platform;
using FracturingFog.Export;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;
using FracturingFog.ViewState;

namespace FracturingFog.Hosting
{
    /// <summary>
    /// Static entry point passed to AvaloniaShell.Run as the
    /// <c>onSurfaceReady</c> callback. The Avalonia MainWindow invokes
    /// <see cref="OnSurfaceReady"/> the first time its native GPU surface
    /// is available; everything else flows from there.
    /// </summary>
    // S-X1 (2026-06-23) — IBootstrapHooks.NativeInputBridge + IBootstrapHooks.ColorSampleBridge contracts
    // live in Hosting/BootstrapHookContracts.cs so FracturingFog.Win can
    // implement them against a Hosting ProjectReference.

    public static class AvaloniaShellBootstrap
    {
        // Win-only service hooks live on BootstrapHooks (Hosting.dll) so
        // FracturingFog.Win can write them through a Hosting ProjectReference.

        // Read-only accessors for the Win-only installer + diagnostics.
        public static IGpuSurface? CurrentSurface => s_surface;
        public static ShellViewModel? CurrentShell => s_shell;

        private static IFractalRenderer? s_renderer;
        private static FractalRenderHost? s_renderHost;
        private static FractalInputController? s_input;
        private static ShellViewModel? s_shell;
        // #189 feature 4 — the in-flight poster/high-res render's cancellation
        // source, or null when no poster is rendering. Clicking Poster again while
        // this is non-null cancels the render instead of starting a new one.
        private static CancellationTokenSource? s_posterCts;
        private static IGpuSurface? s_surface;
        private static HostColorThemeService? s_themeService;

        // ── #1670 — restart with view hand-off ─────────────────────────────────

        /// <summary>Applies the hand-off view this process was started with (if any) before
        /// the first render; the file is deleted once read.</summary>
        private static void RestoreHandoffView(FractalViewState viewState)
        {
            string? path = FracturingFog.Cli.EnvRestart.TakePendingRestorePath();
            if (path == null || s_themeService == null) return;
            var region = ViewHandoff.TakeFrom(path);
            if (region == null) return;
            try
            {
                s_themeService.ApplyRegion(region, viewState);
                if (region.LightingOverride != null && viewState.FractalParameters is { } fp)
                    fp.Lighting = region.LightingOverride.ToFx();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[restart] view hand-off not applied: {ex.Message}");
            }
        }

        private static bool s_restartRequested;

        /// <summary>Unsaved work a restart or Close Program would lose (editors with their own dirty state).</summary>
        private static List<string> UnsavedWork()
        {
            var list = new List<string>();
            if (s_shell?.ColorThemeEditor?.IsDirty == true) list.Add("Color Theme Editor");
            if (s_shell?.SceneEditor?.IsDirty == true) list.Add("Scene Editor");
            if (s_colorGenWin?.DataContext is ColorGenEditorViewModel { IsDirty: true }) list.Add("ColorGen Editor");
            if (s_userEqWin?.DataContext is UserEquationViewModel { IsDirty: true }) list.Add("Equation Studio");
            if (s_sandboxWin?.DataContext is SandboxViewModel { IsDirty: true }) list.Add("Sandbox");
            return list;
        }

        /// <summary>The Environment panel's Restart: asks about unsaved work, captures the
        /// view, closes the main window through its normal path, and once the app exits writes
        /// the hand-off file and starts this program again with --restore-view.</summary>
        private static async Task<bool> RequestRestartAsync()
        {
            if (s_restartRequested) return false;
            if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop
                || desktop.MainWindow == null || s_renderHost == null || s_themeService == null)
                return false;
            string? processPath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(processPath)) return false;

            var unsaved = UnsavedWork();
            if (unsaved.Count > 0
                && !await AvaloniaDialogs.ConfirmAsync("Restart Fracturing Fog",
                    "Unsaved changes in: " + string.Join(", ", unsaved)
                    + ".\n\nRestart now and lose them? (No keeps Fracturing Fog open.)"))
                return false;

            FractalRegion region;
            try { region = s_themeService.CaptureLiveRegion(s_renderHost.ViewState); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[restart] view not captured: {ex.Message}");
                return false;
            }
            string[] cmdArgs = Environment.GetCommandLineArgs();
            s_restartRequested = true;
            desktop.Exit += (_, _) =>
            {
                string handoff = FracturingFog.Cli.EnvRestart.NewHandoffPath();
                string? handoffUsed = null;
                try { ViewHandoff.Write(region, handoff); handoffUsed = handoff; }
                catch (Exception ex) { Console.Error.WriteLine($"[restart] view hand-off not written: {ex.Message}"); }
                var (file, args) = FracturingFog.Cli.EnvRestart.RelaunchCommand(processPath, cmdArgs, handoffUsed);
                var psi = new ProcessStartInfo(file) { UseShellExecute = false };
                foreach (var a in args) psi.ArgumentList.Add(a);
                // The child reads the saved file itself: values this process applied from
                // it must not reach the child as if set outside FF.
                foreach (var n in FracturingFog.Cli.EnvRestart.NamesAppliedFromSaved(
                             FracturingFog.Cli.EnvironmentSettings.StartupStates))
                    psi.Environment.Remove(n);
                try { Process.Start(psi); }
                catch (Exception ex) { Console.Error.WriteLine($"[restart] relaunch failed: {ex.Message}"); }
            };
            s_shell?.Main.SetStatus("Restarting Fracturing Fog…");
            // Shut the app down once the main window has closed, so a window that is not
            // owned by it (an editor, a detached panel) cannot keep the process alive
            // and hold the relaunch back (it runs on Exit).
            desktop.MainWindow.Closed += (_, _) => Dispatcher.UIThread.Post(() => desktop.Shutdown());
            if (desktop.MainWindow is MainWindow mw) mw.CloseForShutdown();
            else desktop.MainWindow.Close();
            return true;
        }
        // Hybrid-shell: the feature views are UserControls wrapped in a generic
        // PanelHostWindow (chrome + close). These modeless editors are
        // close-and-destroy (Closed => field null; reopen builds fresh), unlike
        // the hide-on-close MainWindow Sync* windows.
        private static PanelHostWindow? s_paramsWin;

        // S2 — the standalone Volumetric Lighting & FX window is owned by
        // WindowService (single app-wide instance, always owned by the main
        // window so no calling panel can cascade it shut). The menu toggles it;
        // the Params / Relief 3D panels open-or-refocus it.

        // #147 — standalone Relief 3D panel. Its own
        // FractalParamsViewModel over the shared ViewState, independent of the
        // Fractal Params window so closing Params leaves Relief 3D open, and
        // launchable straight from the Control Center. Re-focus if already open.
        private static PanelHostWindow? s_relief3DWin;

        // Standalone Big Buttons kid dialog (Color / Place / Show). Large,
        // resizable, host-owned — bound to a BigButtonsViewModel over the shell.
        // Re-focus if already open. Nulled on close.
        private static PanelHostWindow? s_bigButtonsWin;

        // Dedicated source-compiled editors (one window each, modeless).
        private static PanelHostWindow? s_userEqWin;
        private static PanelHostWindow? s_sandboxWin;
        private static PanelHostWindow? s_userBulbWin;
        private static PanelHostWindow? s_colorGenWin;
        private static DispatcherTimer? s_userBulbAnimTimer;

        // Audio-reactive backend — lazily created on first audio-reactive
        // slideshow start, reused across toggles. Stopped (not disposed) when
        // the slideshow ends so the meter timer in any open Audio Settings
        // dialog still shows live BPM until the user explicitly closes it.
        // Phase X.B / Slice B.4: swapped from AudioEngine to the
        // IAudioCaptureBackend + AudioCaptureDriver split. The Win-only
        // WindowsNAudioBackend keeps WASAPI loopback + WaveOutEvent in play
        // here; future cross-platform App bootstrap will pick NoopAudioBackend
        // (analyzer-only) on Linux/macOS.
        private static IAudioCaptureBackend? s_audioBackend;
        private static AudioCaptureDriver? s_audioDriver;
        // #773 — records the driver's live audio (Fractured Waves form ▸ Record).
        private static readonly AudioRecordingControl s_audioRecording = new(() => s_audioDriver);
        // #277 — audio-reactive slideshow demand flag, one input to the capture
        // reconcile predicate (the toggle consumers are read live off the VMs).
        private static bool s_slideshowAudioDemand;
        // #2084 — the Fractured Waves form listens while it is open (its live analyzer).
        private static bool s_audioFormDemand;
        // #2082 — the Slideshow form wants live audio (Music pacing analyzer).
        private static bool s_slideshowFormDemand;

        private static readonly object s_gate = new();

        // Cached latest RenderFrameInfo — populated from FractalRenderHost
        // FrameCompleted. Used to build the suggested save-file name with
        // current CX/CY/Zoom/Iter/W/H without reaching back into the host.
        private static RenderFrameInfo? s_lastFrame;

        // ── Span-mode (borderless multi-monitor fullscreen) saved state ──────
        private static bool s_spanning;
        private static WindowState s_preSpanState;
        private static WindowDecorations s_preSpanDecorations;
        private static PixelPoint s_preSpanPosition;
        private static double s_preSpanWidth;
        private static double s_preSpanHeight;
        private static bool s_preSpanTopmost;

        /// <summary>Palette-extraction service. Defaulted to the
        /// System.Drawing-backed <see cref="HostPaletteExtractionService"/>;
        /// callers may swap before <see cref="OnSurfaceReady"/> for tests.</summary>
        public static IPaletteExtractionService? PaletteService { get; set; }
            = new HostPaletteExtractionService();

        /// <summary>Palette view-parameter service (roadmap S10-LW.1, #690) — exposes the
        /// live render's active view parameter to the palette tool. Set once the render
        /// host exists (see <see cref="OnSurfaceReady"/>); null until then / on headless.</summary>
        public static IPaletteViewParamService? PaletteViewParamService { get; set; }

        /// <summary>Palette look-apply service (roadmap S10-LW.4b, #695) — writes a look's
        /// material + light tints into the live render. Set once the render host exists;
        /// null until then / on headless.</summary>
        public static IPaletteLookApplyService? PaletteLookApplyService { get; set; }

        /// <summary>Palette theme-source service (feature #709) — exposes the live render's
        /// active gradient theme so the viewer can load it for refinement. Set once the
        /// render host exists; null until then / on headless.</summary>
        public static IPaletteThemeSourceService? PaletteThemeSourceService { get; set; }

        /// <summary>#2200 — renders a live cluster tile on this machine exactly as a worker does.
        /// Set by the Windows exe before the shell starts (it owns the worker's render engine);
        /// null: no live cluster mode (the Remote section says so).</summary>
        public static FracturingFog.Client.LiveCluster.LiveLocalTileRenderer? LiveClusterLocalTiles { get; set; }

        /// <summary>#2200 — why a request cannot be split into exact sub-rect tiles (null: it can):
        /// the master's own policy (HostFractalRenderEngine.SubRectRefusal). Set with
        /// <see cref="LiveClusterLocalTiles"/>.</summary>
        public static Func<FracturingFog.Server.Protocol.RenderRequestDto, string?>? LiveClusterSubRectRefusal { get; set; }

        // Phase 2.4 cross-platform: registers the Silk.NET OpenGL backend as
        // RendererFactory.NonWin32Backend so X11 / CAMetalLayer / Wayland
        // surfaces can be served when the DX path is unavailable. Kept in a
        // static ctor (rather than at first OnSurfaceReady call) because the
        // factory hook must be live before any IGpuSurface arrives — Avalonia
        // can raise the SurfaceReady event on a worker thread.
        static AvaloniaShellBootstrap()
        {
            RendererFactory.NonWin32Backend = TryCreateSilkRenderer;

            // S-X7.2 (2026-06-23) — Linux native input bridge. Avalonia's
            // NativeControlHost child X11 subwindow swallows pointer events
            // before the XAML InputSponge can see them (same cause as the
            // Win+DX swap-chain HWND case). X11InputBridge XSelectInputs on
            // the foreign XID and forwards to IFractalInputController.
            // Windows installs its own NativeMouseForwarder via
            // FracturingFog.Win.WindowsBootstrap; on Linux we wire the X11
            // bridge here so the bootstrap installs whichever is present.
            if (OperatingSystem.IsLinux() && BootstrapHooks.NativeInputBridge == null)
                BootstrapHooks.NativeInputBridge = new X11InputBridge();

            // S-X8 (2026-06-27) / S-X11 (2026-07-28, #123) — Linux desktop pixel
            // sampler. Was unwired (BootstrapHooks.ColorSampleBridge null on
            // Linux) so the Color Theme Editor's per-stop Sample button silently
            // no-op'd. Windows hosts install WindowsColorSampleBridge ahead of
            // this in WindowsBootstrap.Install.
            //
            // Selector, gated on session type (the two bridges are mutually
            // exclusive — never run together):
            //   * Wayland (incl. XWayland-hosted FF) → PortalColorSampleBridge:
            //     org.freedesktop.portal.Screenshot.PickColor, the only sanctioned
            //     desktop-wide read there. Raw XGrabPointer + XGetImage cannot work
            //     under Wayland by design, so routing a Wayland session to X11 (the
            //     pre-#123 behaviour when WAYLAND_DISPLAY was set) just fails.
            //   * Xorg → X11ColorSampleBridge: XGrabPointer root with a crosshair
            //     cursor, sample the next button-press via XGetImage.
            if (OperatingSystem.IsLinux() && BootstrapHooks.ColorSampleBridge == null)
            {
                // One-time notice, shared by both bridges: the first out-of-FF
                // sample that fails for a reason other than the user cancelling
                // (X11 grab rejected; or a portal-less compositor like wlroots/sway
                // with no PickColor) tells the user once that desktop sampling
                // won't work this session. Each bridge raises its event at most
                // once per process; do not message again.
                Action showUnavailableNotice = () =>
                    _ = AvaloniaDialogs.ShowMessageAsync(
                        "Colour sampler",
                        "Screen colour sampling outside Fracturing Fog isn't available in "
                        + "this session (a Wayland/portal limitation). Colour sampling will "
                        + "only work within the Fracturing Fog window for the rest of this "
                        + "session.\n\nThis notice won't appear again.",
                        expectsConfirmation: false);
                X11ColorSampleBridge.ExternalSampleUnavailable += showUnavailableNotice;
                PortalColorSampleBridge.ExternalSampleUnavailable += showUnavailableNotice;

                bool wayland =
                    string.Equals(
                        Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
                        "wayland", StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrEmpty(
                        Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

                BootstrapHooks.ColorSampleBridge = wayland
                    ? new PortalColorSampleBridge()
                    : new X11ColorSampleBridge();
            }

            // Phase X.5 / Slice 5.2 — register Help → Hardware tab probes.
            // The callables read live state each time the user opens the
            // help window so they reflect the audio backend / ILGPU device
            // list at that moment, not at boot.
            HostHelpContentProvider.IlgpuDeviceProbe = ProbeIlgpuDevices;
            HostHelpContentProvider.VulkanComputeProbe = ProbeVulkanCompute;   // #1455
            HostHelpContentProvider.AudioBackendProbe = ProbeAudioBackend;

            // Phase 16b / EXR — wire the UI-layer HDRI probe to the Engine's
            // HdriRegistry. Lets the Avalonia file picker eagerly pre-warm a
            // pick and surface load failures (unsupported EXR compression,
            // missing file, etc.) without UI taking a project reference on
            // the Engine. The TryLoadFromFile out-param is discarded — we
            // only need the success bool for status reporting; the registry
            // caches the image internally.
            FracturingFog.Rendering.Lighting.HdriProbe.TryLoad =
                path => FracturingFog.Rendering.Lighting.HdriRegistry.TryLoadFromFile(path, out _);
        }

        /// <summary>True when an env var is set to an affirmative value
        /// (1/true/yes/on, case-insensitive). Used for opt-in feature gates
        /// like FF_GPU_PERTURB (V6 #82 D3D deep-zoom perturbation).</summary>
        private static bool IsTruthyEnv(string name)
        {
            string? v = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(v)) return false;
            v = v.Trim();
            return v.Equals("1", StringComparison.Ordinal)
                || v.Equals("true", StringComparison.OrdinalIgnoreCase)
                || v.Equals("yes", StringComparison.OrdinalIgnoreCase)
                || v.Equals("on", StringComparison.OrdinalIgnoreCase);
        }

        private static string? ProbeIlgpuDevices()
        {
            try
            {
                using var ctx = ILGPU.Context.Create(b => b.Default());
                var devices = FracturingFog.Calculators.Gpu.GpuAcceleratorHost.DescribeDevices(ctx);
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"  Devices ({devices.Count}):");
                foreach (var d in devices)
                    sb.AppendLine($"    {d.Kind,-12}  {d.Name}{(d.Float64 ? "" : "  (no fp64)")}");
                // #2203 — the device the 3-D kernels actually use (ranked, FF_GPU_ADAPTER), not ILGPU's first.
                var chosen = FracturingFog.Calculators.Gpu.GpuAcceleratorHost.ChooseGpuDevice(ctx, requireFloat64: true, out string why);
                sb.Append(chosen != null
                    ? $"  3-D fractals use: {chosen.AcceleratorType}  {chosen.Name} ({why})"
                    : $"  3-D fractals use: the CPU pipeline ({why})");
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return $"  (ILGPU probe failed: {ex.Message})";
            }
        }

        // #1455 — the startup decision (set once the render host is wired) plus a
        // live device / DXC listing for Help → Hardware.
        private static GpuComputeDecision? s_gpuCompute;

        private static string? ProbeVulkanCompute()
        {
            if (OperatingSystem.IsWindows() && BootstrapHooks.GpuKernelFactoryHook != null
                && RendererFactory.PreferredBackend != RendererBackend.Vulkan) return null;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"  {s_gpuCompute?.Status ?? "GPU compute: not decided"}");
            var devices = GpuComputeSelection.ProbeDevices();
            if (devices == null) sb.AppendLine("  Devices: (Vulkan loader / instance unavailable)");
            else
            {
                sb.AppendLine($"  Devices ({devices.Count}):");
                foreach (var d in devices)
                    sb.AppendLine($"    {d.Type,-14}  {d.Name}{(d.HasCompute ? "" : "  (no compute queue)")}");
            }
            bool dxcOk = DxcCompiler.Probe(out string dxc);
            sb.Append($"  DXC: {(dxcOk ? dxc : "not available — " + dxc)}");
            return sb.ToString();
        }

        private static string? ProbeAudioBackend()
        {
            var be = s_audioBackend;
            if (be == null) return null;
            return $"  Backend: {be.GetType().Name}\n  Capabilities: {be.Capabilities}";
        }

        private static IFractalRenderer? TryCreateSilkRenderer(IGpuSurface surface)
        {
            try
            {
                switch (surface.Kind)
                {
                    case GpuSurfaceKind.X11Window:
                    {
                        var ctx = SilkGLXContextAdapter.CreateFor(surface);
                        return SilkRendererFactory.Create(
                            ctx.Gl, surface, ctx.MakeCurrent, ctx.SwapBuffers, ctx.ReleaseCurrent);
                    }
                    case GpuSurfaceKind.Win32Hwnd:
                    {
                        // Only reached when the DX path declined the surface
                        // (force-fallback path for parity testing). Normal
                        // Windows runs short-circuit before this hook fires.
                        var ctx = SilkWin32ContextAdapter.CreateFor(surface);
                        return SilkRendererFactory.Create(
                            ctx.Gl, surface, ctx.MakeCurrent, ctx.SwapBuffers, ctx.ReleaseCurrent);
                    }
                    case GpuSurfaceKind.CoreAnimationMetalLayer:
                    {
                        // Avalonia hands NSView* on macOS via NativeControlHost
                        // even when the enum label says CoreAnimationMetalLayer.
                        // SilkCglContextAdapter binds NSOpenGLContext.setView:
                        // to that NSView and produces a 3.2 core context that
                        // SilkGLRenderer's 3.3 GLSL shaders compile against.
                        var ctx = SilkCglContextAdapter.CreateFor(surface);
                        return SilkRendererFactory.Create(
                            ctx.Gl, surface, ctx.MakeCurrent, ctx.SwapBuffers, ctx.ReleaseCurrent);
                    }
                    case GpuSurfaceKind.WaylandSurface:
                    {
                        // Wayland native: EGL bound to GL (not GLES), 3.3 core
                        // forward-compatible. The adapter opens its own
                        // wl_display_connect so it does not require Avalonia
                        // to surface its internal display pointer.
                        var ctx = SilkEglContextAdapter.CreateFor(surface);
                        return SilkRendererFactory.Create(
                            ctx.Gl, surface, ctx.MakeCurrent, ctx.SwapBuffers, ctx.ReleaseCurrent);
                    }
                    default:
                        Console.Error.WriteLine(
                            $"[AvaloniaShellBootstrap] No Silk adapter for surface kind {surface.Kind}.");
                        return null;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"[AvaloniaShellBootstrap] Silk renderer init failed for {surface.Kind}: {ex.Message}");
                return null;
            }
        }

        public static void OnSurfaceReady(IGpuSurface surface)
        {
            try
            {
                s_surface = surface ?? throw new ArgumentNullException(nameof(surface));
                // #2439 — Avalonia draws the pictures itself where that has been tried and measured:
                // Windows with the Direct3D 11 presenter. A presenter somebody asked for stays theirs.
                if (surface is IPictureSurface pictures)
                    pictures.Use(new RenderSurfacePolicy(
                        RenderSurfacePolicy.Parse(Environment.GetEnvironmentVariable("FF_RENDER_SURFACE")),
                        offered: OperatingSystem.IsWindows()
                            && RendererFactory.PreferredBackend is RendererBackend.Auto or RendererBackend.Dx
                            && (RendererFactory.ForceD3D11 || !RendererFactory.PreferD3D12)));
                s_renderer = RendererFactory.Create(surface);
                global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.RendererCreated);   // #1773
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[AvaloniaShellBootstrap] Renderer init failed: {ex}");
                return;
            }

            int w = Math.Max(1, surface.PixelWidth);
            int h = Math.Max(1, surface.PixelHeight);

            // Wave 2.3 — warm-load any user-persisted calculators
            // (%LOCALAPPDATA%/FracturingFog/UserCalculators/*.cs) before the
            // first UserEquation editor open so Compile & Load is a cache
            // hit on the equations the user previously saved.
            // #1773 — on a background thread. It Roslyn-compiles each saved calculator, and on the
            // UI thread it held startup up 12.6 s for three of them (the first compile also warms
            // Roslyn); nothing at startup needs the result, which only primes the Compile & Load
            // cache. A Compile & Load during the warm-load may compile the same equation twice —
            // wasted work, never corrupt state (the cache is locked, #1259).
            var warmLoad = new System.Threading.Thread(() =>
            {
                try
                {
                    FracturingFog.CalculatorGen.CalculatorGenHotLoad.PersistDir = FileLocations.Current.Folder(FileKind.Calculators);   // #71
                    var persisted = FracturingFog.CalculatorGen.CalculatorGenHotLoad.LoadAllPersisted();
                    foreach (var entry in persisted)
                    {
                        if (entry.CalculatorType != null)
                            Console.WriteLine($"[Persist] warm-loaded {entry.ClassName} ← {entry.SourcePath}");
                        else
                            Console.Error.WriteLine($"[Persist] skip {entry.ClassName}: {entry.Error}");
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[Persist] scan failed: {ex.Message}");
                }
                global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.PersistedCalculatorsLoaded);   // #1773
            })
            { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "FF saved-calculator warm-load" };
            warmLoad.Start();

            // ── Engines ──────────────────────────────────────────────────
            var viewState = new FractalViewState();
            var initialMap = ColorPalette.GetPaletteByName("HSV");
            s_renderHost = new FractalRenderHost(s_renderer, viewState, w, h, initialMap) { DisplayScale = surface.DpiScale };
            global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.RenderHostCreated);   // #1773
            // Roadmap S10-LW.1 (#690): expose the live render's view parameter to the
            // palette tool now that the render host exists.
            PaletteViewParamService = new HostPaletteViewParamService(s_renderHost);
            // Roadmap S10-LW.4b (#695): let the palette tool apply a look's material +
            // light tints to the live render.
            PaletteLookApplyService = new HostPaletteLookApplyService(s_renderHost);
            // Feature #709: let the palette viewer load the current theme for refinement.
            PaletteThemeSourceService = new HostPaletteThemeSourceService(s_renderHost);
            // Phase X.0 / Slice 0.1c: install the D3D11-backed IGpuKernel
            // factory. Engine cannot construct the kernel itself because
            // MandelbrotGpuKernel lives in Rendering.D3D and owns Vortice
            // handles; the host knows the live renderer and can downcast.
            // Non-D3D11 renderers (Silk GL, Skia CPU) return null so
            // UseGpuCompute stays off silently.
            //
            // S-X1 carve: WindowsBootstrap.Install populates BootstrapHooks.GpuKernelFactoryHook
            // with the DirectXRenderer downcast + MandelbrotGpuKernel construct.
            // On Linux/macOS the hook is null so UseGpuCompute stays off.
            if (BootstrapHooks.GpuKernelFactoryHook != null)
            {
                s_renderHost.GpuKernelFactory = BootstrapHooks.GpuKernelFactoryHook;
                // GPU compute ON by default on the D3D11 backend. The setter
                // lazily constructs + attaches the kernel via the factory; if
                // construction fails (or the renderer isn't D3D11) it stays off
                // silently and the CPU SIMD path takes over. The shallow FP32
                // path is zoom-gated (≤ MaxGpuZoom) and every frame falls back to
                // CPU on any kernel error, so the downside is bounded — and the
                // user can toggle it live with Ctrl+G. (Known caveat: enabling at
                // startup dispatches GPU on the first shallow frames; if that ever
                // races an in-flight window resize, Ctrl+G off is the workaround.)
                s_renderHost.UseGpuCompute = true;
            }

            // #162 (Slice 3d): install the D3D11 relief-raymarch kernel factory the
            // same way — WindowsBootstrap populates the hook with the DirectXRenderer
            // downcast + ReliefRaymarchGpuKernel construct. Null on Linux/macOS, where
            // the Vulkan branch below wires its own relief factory. The GPU relief
            // path stays opt-in (FractalParameters.Relief2DGpuRaymarch); the CPU
            // raymarch runs whenever no kernel is attached or the flag is off.
            if (BootstrapHooks.ReliefKernelFactoryHook != null)
                s_renderHost.ReliefKernelFactory = BootstrapHooks.ReliefKernelFactoryHook;

            // S6 (#408): install the D3D11 froxel-volume kernel factory the same way.
            // Null off Windows (no Vulkan froxel kernel yet — that is the documented
            // follow-up); the CPU froxel post-pass runs whenever no kernel is attached.
            if (BootstrapHooks.FroxelKernelFactoryHook != null)
                s_renderHost.FroxelKernelFactory = BootstrapHooks.FroxelKernelFactoryHook;

            // #1972: the black hole trace's Vulkan backend (own context, created on first use: after
            // ILGPU and D3D11 in auto, or forced by FF_GPU_BLACK_HOLE_BACKEND=vulkan).
            FracturingFog.Calculators.Gpu.BlackHoleTraceBackends.VulkanFactory ??= () => BlackHoleVulkanKernel.TryCreateWithOwnContext();
            // #2024: the Cosmic Web volume raymarch's Vulkan backend (after D3D11 in auto).
            FracturingFog.Calculators.Gpu.CosmicWebVolumeBackends.VulkanFactory ??= () => CosmicWebVolumeVulkanKernel.TryCreateWithOwnContext();
            // #2049: the ODE families' Vulkan backend (after D3D11 in auto).
            FracturingFog.Calculators.Gpu.OdeTraceBackends.VulkanFactory ??= () => OdeVulkanKernel.TryCreateWithOwnContext();
            // #2253: the User System Volume's fate raymarch Vulkan backend (after D3D11 in auto).
            FracturingFog.Calculators.Gpu.UserSystemVolumeBackends.VulkanFactory ??= () => UserSystemVolumeVulkanKernel.TryCreateWithOwnContext();

            // V3-GUI (#57): --renderer vulkan attaches the cross-platform Vulkan
            // compute kernel. It is independent of the present renderer (the Silk
            // GL blit) — the kernel owns its own VulkanContext — so we install it
            // here rather than downcasting the renderer like the D3D hook does.
            // Only when Vulkan is explicitly selected AND a device exists; with no
            // device we log and leave the factory unset, so UseGpuCompute stays
            // off and the CPU path handles compute while GL still presents.
            // #1455 — and by default on Linux (Auto), where there is no D3D hook and
            // the CPU used to do all the compute. GpuComputeSelection.Decide wants a
            // real (non-CPU) Vulkan GPU and a dxc that runs; its status goes to the
            // window title, stderr and Help → Hardware.
            bool d3dHooked = s_renderHost.GpuKernelFactory != null;
            var gpuDecision = GpuComputeSelection.Decide(
                OperatingSystem.IsLinux(), RendererFactory.PreferredBackend,
                d3dHooked,
                GpuComputeSelection.ProbeDevices,   // #1773 — called only when Vulkan compute is wanted
                () => (DxcCompiler.Probe(out string d), d),
                GpuComputeSelection.AllowCpuFromEnvironment());
            s_gpuCompute = gpuDecision;
            if (gpuDecision.Status != null) Console.Error.WriteLine($"[Vulkan] {gpuDecision.Status}");
            // #1457 — Windows' D3D11 kernel attached above (UseGpuCompute = true built
            // it): name its adapter in the window title the way Linux names its
            // Vulkan device.
            if (d3dHooked)
            {
                s_gpuCompute = GpuComputeSelection.FromAttachedKernel(s_renderHost.Mandelbrot.GpuKernel);
                Console.Error.WriteLine($"[GPU] {s_gpuCompute.Value.Status}");
            }
            if (gpuDecision.UseGpu)
            {
                string? vkDev = VulkanComputeKernel.ProbeDeviceName();
                if (vkDev != null)
                {
                    s_renderHost.GpuKernelFactory = (_, _) => VulkanComputeKernel.TryCreateWithOwnContext();
                    // #162 (Slice 3d): the relief raymarch kernel also owns its own
                    // VulkanContext, so wire it independently of the present renderer
                    // just like the compute kernel above. Opt-in per frame.
                    s_renderHost.ReliefKernelFactory = (_, _) => ReliefRaymarchVulkanKernel.TryCreateWithOwnContext();
                    // S6 (#408): the froxel volume kernel likewise owns its own
                    // VulkanContext, wired independently of the present renderer. Opt-in
                    // per frame (GPU relief + froxel both on); the CPU froxel post-pass
                    // runs whenever construction returns null or the flags are off.
                    s_renderHost.FroxelKernelFactory = (_, _) => FroxelVolumeVulkanKernel.TryCreateWithOwnContext();
                    if (RendererFactory.PreferredBackend == RendererBackend.Vulkan)
                        RendererFactory.VulkanProbeBackend = () => $"Vulkan compute ({vkDev}) + OpenGL (present)";
                    // Default GPU compute ON for a Vulkan session (explicit, or
                    // Linux's default, #1455) — the setter constructs the kernel now
                    // via the factory. If construction returns null the host leaves
                    // it off silently and the CPU path takes over.
                    s_renderHost.UseGpuCompute = true;
                    Console.Error.WriteLine($"[Vulkan] compute backend selected: {vkDev}");

                    // V6 (#82) — deep-zoom GPU perturbation. Enable only when the
                    // device advertises shaderFloat64 (the double δ kernel needs
                    // it); otherwise deep zoom stays on the CPU. The per-frame
                    // gate in MandelbrotCalculator also checks the live kernel's
                    // SupportsPerturbation, so this is belt-and-braces. Off by
                    // default everywhere else — only an explicit Vulkan session
                    // opts in.
                    // #1331 — without shaderFloat64 the fp32 kernels (scaled fp32 /
                    // float-exp) still run deep zoom on the GPU, unless
                    // FF_GPU_PERTURB_PRECISION=double rules them out.
                    // #1455 — Linux's default (Auto) Vulkan session matches Windows'
                    // default D3D one: shallow frames on the GPU, deep-zoom
                    // perturbation opt-in (FF_GPU_PERTURB=1, or --renderer vulkan).
                    if (RendererFactory.PreferredBackend == RendererBackend.Vulkan || IsTruthyEnv("FF_GPU_PERTURB"))
                    {
                        bool fp64 = VulkanComputeKernel.ProbeSupportsFloat64();
                        bool fp32 = FracturingFog.MandelbrotCalculator.GpuDeepPrecisionMode != FracturingFog.GpuDeepPrecision.Double;
                        FracturingFog.MandelbrotCalculator.UseGpuPerturbation = fp64 || fp32;
                        // #1786 — the Vulkan session's default (not FF_GPU_PERTURB=1): a
                        // measured "GPU slower" on this device turns it off.
                        FracturingFog.MandelbrotCalculator.UseGpuPerturbationIsDefault = !IsTruthyEnv("FF_GPU_PERTURB");
                        Console.Error.WriteLine(fp64
                            ? "[Vulkan] deep-zoom GPU perturbation ENABLED (shaderFloat64 present)."
                            : fp32
                                ? "[Vulkan] deep-zoom GPU perturbation ENABLED in two-float fp32 (no shaderFloat64; FF_GPU_PERTURB_PRECISION=double turns it off)."
                                : "[Vulkan] deep-zoom GPU perturbation disabled (no shaderFloat64, fp32 ruled out); deep zoom stays CPU.");
                    }
                    else
                        Console.Error.WriteLine("[Vulkan] deep-zoom GPU perturbation off by default (FF_GPU_PERTURB=1 turns it on).");
                }
                else
                {
                    s_gpuCompute = gpuDecision with { UseGpu = false, Device = null,
                        Status = "GPU compute off: the Vulkan device could not be opened" };
                    Console.Error.WriteLine(
                        "[Vulkan] no Vulkan compute device could be opened; " +
                        "falling back to CPU compute (OpenGL present unaffected).");
                }
            }
            // V6 (#82) — deep-zoom GPU perturbation on the D3D (default Windows)
            // backend. Held behind an explicit opt-in (env FF_GPU_PERTURB=1) —
            // NOT default-on — because it changes user-facing deep-zoom
            // rendering and wants on-device parity sign-off, the same posture as
            // the Vulkan enable (which is gated behind explicit --renderer
            // vulkan). When opted in AND a D3D kernel factory is present, force
            // GPU compute on so the kernel attaches now, then flip the master
            // perturbation toggle; the per-frame gate still checks the live
            // kernel's SupportsPerturbation, so a device without
            // DoublePrecisionFloatShaderOps self-disables and deep zoom stays
            // CPU. Left off entirely when the env is unset.
            else if (BootstrapHooks.GpuKernelFactoryHook != null
                     && IsTruthyEnv("FF_GPU_PERTURB"))
            {
                // Deep-zoom GPU perturbation opt-in. The shallow GPU path is now
                // default-on (above) so the D3D kernel is already attached; here we
                // only flip the master perturbation toggle. The per-frame gate
                // still checks UseGpuPerturbation + GpuKernel + SupportsPerturbation
                // (device FP64), so a non-FP64 D3D device self-disables and deep
                // zoom stays CPU.
                FracturingFog.MandelbrotCalculator.UseGpuPerturbation = true;
                Console.Error.WriteLine(
                    "[D3D] FF_GPU_PERTURB set — deep-zoom GPU perturbation opted in. " +
                    "The per-frame gate checks DoublePrecisionFloatShaderOps, so deep " +
                    "zoom stays CPU if the device lacks FP64 shader ops.");
            }
            // #1786 — the deep-zoom route calibration (#1665): a background pass on a
            // device's first deep frame with no stored result. It measures on a kernel of
            // its own on the live backend (never the live frames' kernel). --batch does not
            // run it (its renders must not change under it).
            FracturingFog.DeepRouteCalibration.AutoCalibrate = true;
            FracturingFog.DeepRouteCalibration.GpuKernelFactory = gpuDecision.UseGpu
                ? () => VulkanComputeKernel.TryCreateWithOwnContext()
                : d3dHooked && BootstrapHooks.HeadlessGpuKernelFactoryHook is { } headlessD3d ? () => headlessD3d() : null;
            // Phase X.2 / Slice 2.6 — per-OS video-writer selection.
            //   * Windows: WindowsBootstrap supplies a Media Foundation Mp4Writer
            //     via BootstrapHooks.NativeVideoWriterFactoryHook. Returns null when MF init
            //     fails (driver edge case, locked-down Server SKU).
            //   * Linux/macOS: hook is null. Falls through to ffmpeg.
            //   * Either path: ffmpeg fallback when the native writer rejects.
            // null return propagates to the UI which surfaces "ffmpeg required"
            // via the existing IsEnabledForUser gating + FfmpegSetupDialog rescan
            // flow (Slice 2.5).
            s_renderHost.VideoWriterFactory = (path, w, h) =>
            {
                var native = BootstrapHooks.NativeVideoWriterFactoryHook?.Invoke(path, w, h);
                if (native != null) return native;
                if (FracturingFog.FfmpegEncoder.IsAvailable())
                {
                    try
                    {
                        return new FracturingFog.Imaging.FfmpegVideoWriter(
                            path, w, h,
                            fps: 30,
                            preset: FracturingFog.FfmpegEncoder.Preset.HighQualityH264Mp4);
                    }
                    catch { return null; }
                }
                return null;
            };
            s_renderHost.FrameCompleted += (_, info) => s_lastFrame = info;
            FracturingFog.Models.CategoryFrame.Refresh = s_renderHost.RefreshCategoryLegend;   // #2267
            FracturingFog.Models.BasinStats.Refresh = s_renderHost.RefreshBasinStats;   // #2285
            FracturingFog.Models.LyapunovReport.AtViewCentre = s_renderHost.MeasureLyapunov;   // #2234
            var runHost = s_renderHost;
            FracturingFog.Render.RunDiagnostics.Current = () => runHost.LastRunReport;   // #2235
            FracturingFog.Render.RunDiagnostics.Check = runHost.CheckConvergence;
            s_input = new FractalInputController(viewState);

            // While the native window shows the picture (#2439) it lies on top of all
            // Avalonia content, so the XAML InputSponge never receives a pointer event.
            // The native bridge (Windows: subclass via NativeMouseForwarder) forwards
            // its mouse messages into the controller. While Avalonia draws, that window
            // is hidden, gets no messages, and the InputSponge feeds the controller.
            // (Runs on the UI thread — OnSurfaceReady fires from the native
            // control's CreateNativeControlCore.)
            //
            // S-X1 carve: on Linux/macOS BootstrapHooks.NativeInputBridge is null. Avalonia
            // PointerPressed events already bubble through MainWindow's
            // InputSponge because the GL/Skia render path doesn't composite a
            // separate native HWND on top of the XAML tree.
            if (BootstrapHooks.NativeInputBridge != null)
            {
                var bridge = BootstrapHooks.NativeInputBridge;
                bridge.Attach(surface.Handle, s_input);
                // Bridge native right-click release to the Avalonia shell so
                // MainWindow can open its context menu (Avalonia's own
                // ContextRequested never fires — WM_RBUTTONUP is swallowed by
                // the subclass so Windows never raises WM_CONTEXTMENU).
                bridge.ContextMenuRequested = wasDrag =>
                {
                    try { FracturingFog.UI.Avalonia.AvaloniaShell.ContextMenuRequested?.Invoke(wasDrag); }
                    catch { /* swallow — must not crash the native subclass */ }
                };
                // Bridge "mouse-down on render surface" to the shell so it can
                // pull keyboard focus back onto the InputSponge.
                bridge.FocusRequested = () =>
                {
                    try
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            try { FracturingFog.UI.Avalonia.AvaloniaShell.RenderSurfaceFocusRequested?.Invoke(); }
                            catch { /* swallow */ }
                        });
                    }
                    catch { /* swallow */ }
                };
                // Bridge "left-button down on render surface" to the Toy-Mode
                // window-drag hook.
                bridge.LeftDragWindowHook = () =>
                {
                    try { return FracturingFog.UI.Avalonia.AvaloniaShell.LeftDragWindowHook?.Invoke() ?? false; }
                    catch { return false; }
                };
            }

            global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.GpuSetupDone);   // #1773

            // ── Services ─────────────────────────────────────────────────
            // Theme service holds a reference to the render host so its
            // ApplyTheme(name) path can push a freshly-built IColorMap
            // directly onto the renderer without UI.Avalonia having to see
            // the main-project IColorMap type. Stored statically so
            // WireShellHostEvents can reach it for the SaveRegion / Delete
            // / ReloadThemes flows.
            s_themeService = new HostColorThemeService(s_renderHost);
            // #2200 — live cluster mode: the Remote section turns it on and picks the master.
            if (LiveClusterLocalTiles is { } liveTiles && LiveClusterSubRectRefusal is { } liveRefusal)
            {
                var themesForLive = s_themeService;
                var live = new FracturingFog.Client.LiveCluster.LiveClusterService(
                    (in LiveClusterQuery q, out string? why) => LiveClusterRequest.Build(themesForLive, in q, out why),
                    liveRefusal, liveTiles);
                FracturingFog.Client.LiveCluster.LiveClusterService.Current = live;
                s_renderHost.LiveCluster = live;
            }
            // #2070: region thumbnails for the Library, rendered off-screen with one
            // fixed built-in theme (regions carry no theme) so they stay stable.
            if (ColorPalette.GetPaletteByName(FracturingFog.Assets.RegionThumbnails.ThemeName) == null)
                FracturingFog.Assets.RegionThumbnails.ThemeName = ColorPalette.GetStaticName(ColorPalette.BuiltIns[0]);
            FracturingFog.Assets.RegionAssetSource.ThumbnailRenderer = (r, w, h) =>
            {
                var svc = s_themeService;
                if (svc == null) return null;
                string theme = FracturingFog.Assets.RegionThumbnails.ThemeName;
                using var limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));   // #2111
                return svc.RenderRegionThumbnail(r.Name, theme, null, w, h, limit.Token);
            };
            var themeService = s_themeService;
            // Phase X.0 / Slice 0.3b — Hardware tab probe. Windows installs
            // WindowsD3D11BootstrapHooks.HardwareInfoProvider via the bootstrap hook so the
            // tab enumerates DXGI adapters + reports the D3D11 feature level.
            // Linux/macOS leave BootstrapHooks.HardwareInfoProvider null; the help content
            // provider falls back to platform-neutral text.
            var helpProvider = new HostHelpContentProvider(BootstrapHooks.HardwareInfoProvider);

            // Animation Roadmap Phase 6 — feed the real discrete-GPU signal into
            // the animated-param ceiling. Windows installs the DXGI-backed probe;
            // elsewhere the hook stays null and Detect() assumes an iGPU.
            if (BootstrapHooks.HardwareInfoProvider is { } hwInfo)
                FracturingFog.Abstractions.Animation.HardwareProfile.DiscreteGpuProbe
                    = hwInfo.HasDiscreteGpu;

            // Stamp program name + version onto the render host so the watermark
            // overlay (FractalOverlayCompositor) renders "Fracturing Fog v0.6.1
            // 2026" instead of "Fracturing Fog v? 2026". Source: assembly
            // version via HostHelpContentProvider — same value the Help Centre shows.
            s_renderHost.ProgramName = helpProvider.ProgramName;
            s_renderHost.ProgramVersion = helpProvider.ProgramVersion;

            // Hand the render host its theme service so the video slideshow
            // engine can cycle regions/themes per leg (legacy VideoZoom parity).
            s_renderHost.AttachThemeService(themeService);

            global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.ServicesDone);   // #1773

            // ── Persisted libraries ──────────────────────────────────────
            // Mirror MainForm startup (MainForm.cs ~873): load user regions +
            // equation stores from disk. Without this the region combos only
            // surface built-ins (UserRegions stays empty), and saved
            // equations don't appear in their editors' Saved lists.
            try { FractalRegionLibrary.Instance.Load(); } catch { }
            try { UserEquationStore.Instance.Load(); }    catch { }
            // #27 Phase 5a — convert saved C# equations to the safe DSL once the
            // store is loaded (backup-guarded, idempotent). After Phase 3 the
            // live path is DSL-only, so translatable saved equations are
            // persisted as DSL; untranslatable ones are left editable.
            try { FracturingFog.UserEquationDslMigration.Run(UserEquationStore.Instance); } catch { }
            try { SandboxEquationStore.Instance.Load(); }  catch { }
            // #2255 — saved user systems, and the built-in examples (from the preset regions loaded above).
            try { global::FracturingFog.Scattering.UserSystemExamples.Register(); } catch { }
            try { global::FracturingFog.Models.UserSystemStore.Instance.Load(); } catch { }
            FracturingFog.Models.BulbLanguageMigration.Register();   // #1100 — before the first bulb load
            try { UserBulbStore.Instance.Load(); }         catch { }
            // #27 / #211 — convert saved C# Vec3/Quat bulbs to the safe DSL once
            // the store is loaded (backup-guarded, idempotent). Mirrors the
            // equation migration above: after Phase 3 the live bulb path is
            // DSL-only, so translatable saved bulbs are persisted as DSL;
            // untranslatable ones are left editable.
            try { FracturingFog.UserBulbDslMigration.Run(UserBulbStore.Instance); } catch { }
            try { UserWatermarkStore.Instance.Load(); }    catch { }
            // Animation Roadmap P2/P4 — without this the library stays empty at
            // runtime, so the editor's Load dropdown, the Save-Region animation
            // combo, and the Animation slideshow's picker all see zero
            // animations (built-in seed included).
            try { AnimationLibrary.Instance.Load(); }      catch { }
            // Scene Engine Roadmap S5 — warm the scene library so the Asset
            // Manager's Scenes node and the Scene Editor's Load combo see the
            // built-in demos + any saved scenes on first open.
            try { SceneLibrary.Instance.Load(); }          catch { }

            global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.LibrariesLoaded);   // #1773

            // ── View model tree ──────────────────────────────────────────
            s_shell = new ShellViewModel(s_renderHost, s_input, themeService, helpProvider, PaletteService,
                assetSources: FracturingFog.Assets.AssetSourceRegistry.All());
            s_shell.RestartAppAsync = RequestRestartAsync;   // #1670

            // Audio-reactive lifecycle. ShellViewModel calls these when a
            // slideshow with AudioReactive=true starts / stops. The host owns
            // the AudioEngine instance because UI.Avalonia only references the
            // IBeatSource abstraction (the NAudio capture stack lives in the
            // main WinExe). EnsureAudioEngineStarted is reconfig-safe so the
            // user can edit AudioSettings mid-session.
            s_shell.StartAudioReactive = () =>
            {
                s_slideshowAudioDemand = true;
                ReconcileAudioCapture();
                return s_audioDriver?.BeatSource;
            };
            // #277 — the slideshow no longer hard-stops shared capture; it drops
            // its demand and reconciles, so a still-active toggle (Pulse, Beat FX)
            // keeps audio alive, and nothing else keeps a File source playing.
            s_shell.StopAudioReactive = () =>
            {
                s_slideshowAudioDemand = false;
                ReconcileAudioCapture();
            };
            s_shell.GetAudioBeatCadence = () =>
            {
                var s = AudioSettingsStore.Load();
                return (Math.Max(1, s.BeatsPerTheme), Math.Max(1, s.BeatsPerRegion), Math.Clamp(s.FadeBeatFraction, 0.05, 8.0));
            };
            // #259 audio-reactive expansion — pure getter for the modulation
            // source (no side effects) plus an ensure-started hook the shell
            // fires when an audio-reactive consumer (ASCII FX, params) turns on
            // outside a slideshow. Left warm on toggle-off; slideshow stop still
            // owns the eventual capture stop.
            s_shell.GetAudioModulationSource = () => s_audioDriver?.ModulationSource;
            // #2078 — the Scene Editor's Audio lane: the same offline analysis the
            // scene export bakes (WAVE in-process, anything else through ffmpeg),
            // sampled into a small envelope for drawing.
            s_shell.SceneAudioEnvelopeLoader = (path, ct) => System.Threading.Tasks.Task.Run(() =>
            {
                var baked = FracturingFog.Audio.OfflineAudioAnalysis.AnalyzeWav(path, out _);
                if (baked == null && !ct.IsCancellationRequested
                    && FracturingFog.FfmpegEncoder.FindFfmpeg() is { } ff)
                    baked = FracturingFog.Audio.OfflineAudioAnalysis.AnalyzeFile(path, ff, ct: ct);
                if (baked == null || ct.IsCancellationRequested) return (FracturingFog.Abstractions.Animation.SceneAudioEnvelope?)null;
                return FracturingFog.Abstractions.Animation.SceneAudioEnvelope.Sample(baked.SampleAt, baked.DurationSeconds);
            }, ct);
            // #2084 — live frames for the binding editors' sparklines / readouts.
            FracturingFog.UI.Avalonia.Services.AudioLiveFeed.Source = () => s_audioDriver?.ModulationSource;
            s_shell.EnsureAudioModulationStarted = EnsureAudioCaptureStarted;
            // #277 — reconcile hook: consumers call this on toggle on AND off so a
            // File source stops when the last consumer turns off (was left warm).
            s_shell.ReconcileAudioCapture = ReconcileAudioCapture;
            // #262 — Acid Fog beat-lock lives on MainViewModel's ambient loop.
            s_shell.Main.GetAudioModulationSource = () => s_audioDriver?.ModulationSource;
            s_shell.Main.EnsureAudioModulationStarted = EnsureAudioCaptureStarted;
            s_shell.Main.ReconcileAudioCapture = ReconcileAudioCapture;
            // #263 — audio→param modulation matrix manager (app-scoped), driving
            // fractal params through the shared render-gated animation bus.
            s_shell.AudioModulation = new FracturingFog.UI.Avalonia.ViewModels.Animation.AudioModulationManager(
                () => s_audioDriver?.ModulationSource,
                ReconcileAudioCapture,
                () => s_shell.Main.ViewState.FractalParameters,
                () => s_shell.Main.ViewState.FractalType,
                () => FracturingFog.UI.Avalonia.ViewModels.Animation.AnimationBusHost.Bus);

            // Window title: "{ProgramName} v{Version}  —  {renderer description}"
            // (legacy MainForm parity, MainForm.cs:917). RebuildWindowTitle()
            // fires after each setter assignment.
            s_shell.ProgramName = helpProvider.ProgramName;
            s_shell.ProgramVersion = helpProvider.ProgramVersion;
            DescribeRenderer();

            // Dimensions combo: feed the resolution table + handle resize.
            // Lives here (not in ShellViewModel) because the main-project
            // ResolutionDimensions table isn't referenced from UI.Avalonia.
            s_shell.FloatingMenu.SetResolutions(
                System.Linq.Enumerable.Select(
                    System.Linq.Enumerable.Where(
                        FracturingFog.Models.ResolutionDimensions.Resolutions,
                        r => !string.IsNullOrEmpty(r.Name)),
                    r => r.Name!));
            // Watermark library combo — seeded from the user store loaded above.
            s_shell.FloatingMenu.SetWatermarks(UserWatermarkStore.Instance.EnumerateNames());
            s_shell.FloatingMenu.ResolutionChanged += (_, name) =>
            {
                var res = System.Linq.Enumerable.FirstOrDefault(
                    FracturingFog.Models.ResolutionDimensions.Resolutions,
                    r => string.Equals(r.Name, name, StringComparison.Ordinal));
                if (res == null || res.Width <= 0 || res.Height <= 0) return;
                Dispatcher.UIThread.Post(() =>
                {
                    var win = AvaloniaDialogs.ActiveMainWindow;
                    if (win == null) return;
                    win.Width = res.Width;
                    win.Height = res.Height;
                });
            };

            // #1242 — Explore ▸ Find ▸ Critical points ▸ Use as z0.
            s_shell.SetUserEquationSeed = seed =>
            {
                if (s_userEqWin?.DataContext is UserEquationViewModel ueVm) { ueVm.SeedExpression = seed; return; }
                var host = s_renderHost;
                if (host == null) return;
                host.ViewState.FractalParameters.UserEquationSeed = seed;
                host.Trigger();
            };

            // #1952 — Explore ▸ Find on a User Equation past zoom 1e13.
            s_shell.CreateDeepEquationMap = p => (FracturingFog.Explore.DeepEquationMap.TryCreate(p, out string? why), why);

            // Auto-explore probe (#1190): snapshot the live family / params /
            // theme as a poster request (UI thread) and render square probes of
            // it through the poster calculators (worker thread).
            s_shell.CreateExploreProbe = size =>
            {
                var host = s_renderHost;
                if (host == null) return null;
                var template = host.CreatePosterRequest(size, size, rotate: false, path: string.Empty,
                    FracturingFog.Imaging.ImageFileFormat.Png) with { TemporalAa = false };   // #1380: many probes
                return FracturingFog.Explore.ExploreProbe.For(template, size);
            };

            // J_c preview for a snapped Misiurewicz point (#1235): the Julia set at
            // c in the live theme. The theme is snapshotted on the calling thread
            // through CreatePosterRequest's colour map.
            s_shell.RenderJuliaPreview = (cre, cim, w, h) =>
            {
                var host = s_renderHost;
                if (host == null) return null;
                var template = host.CreatePosterRequest(w, h, rotate: false, path: string.Empty,
                    FracturingFog.Imaging.ImageFileFormat.Png);
                var req = template with
                {
                    FractalType = FracturingFog.FractalType.Julia,
                    CenterX = 0, CenterXLo = 0, CenterX2 = 0, CenterX3 = 0, CenterX4 = 0, CenterX5 = 0, CenterX6 = 0, CenterX7 = 0,
                    CenterY = 0, CenterYLo = 0, CenterY2 = 0, CenterY3 = 0, CenterY4 = 0, CenterY5 = 0, CenterY6 = 0, CenterY7 = 0,
                    Zoom = 1.0,
                    MaxIterations = 1000,
                    Quality = FracturingFog.Models.QualityPreset.Standard,
                    FractalParameters = new FracturingFog.Models.FractalParameters { JuliaC = new System.Numerics.Complex(cre, cim) },
                    ReliefField = null, ReliefFieldW = 0, ReliefFieldH = 0,
                };
                return FracturingFog.Imaging.PosterRenderer.RenderToPixels(req, System.Threading.CancellationToken.None, out _, out _);
            };

            // #1447 — chaotic-billiard ray-path inset: trace through the render's own
            // plane mapping and scene, coloured by the active theme's gate colours.
            {
                var inset = s_shell.BilliardRayInset;
                var vs = viewState;
                FracturingFog.Interefaces.IColorMap? InsetMap()
                    => s_renderHost?.ActiveAltCalculator?.ColorMap ?? s_renderHost?.ColorMap;
                // #1506 — Billiard Rays shares the scene, so the inset shows it and edits
                // its layout; only ChaoticBilliard pixels are launches, so only it traces
                // the pointer (hover / pins).
                bool IsBilliard() => vs.FractalType is FracturingFog.FractalType.ChaoticBilliard
                                                     or FracturingFog.FractalType.BilliardRays;
                bool IsLaunchMap() => vs.FractalType == FracturingFog.FractalType.ChaoticBilliard;
                inset.GetScene = () => IsBilliard()
                    ? FracturingFog.BilliardRayInspector.Scene(vs.FractalParameters, InsetMap())
                    : null;
                inset.TraceAtPlane = (px, py) => IsLaunchMap()
                    ? FracturingFog.BilliardRayInspector.Trace(vs.FractalParameters, InsetMap(), px, py)
                    : null;
                inset.TraceAtPointer = (x, y, w, h) => IsLaunchMap()
                    ? FracturingFog.BilliardRayInspector.TraceAt(vs.FractalParameters, InsetMap(),
                        x, y, w, h, vs.CenterX, vs.CenterY, vs.Zoom)
                    : null;
                inset.CanTracePointer = IsLaunchMap;
                // #1523 — a Billiard Rays pixel is a square of real space: find the drawn rays
                // through it. The view and a copy of the parameters are taken here, on the UI
                // thread; the search then runs on its own.
                inset.PrepareRays = (x, y, w, h) =>
                {
                    if (vs.FractalType != FracturingFog.FractalType.BilliardRays || vs.FractalParameters.Relief2DEnabled) return null;
                    var calc = s_renderHost?.ActiveAltCalculator as FracturingFog.BilliardRaysCalculator;
                    int fw = calc?.Width ?? (int)w, fh = calc?.Height ?? (int)h;
                    if (fw < 1 || fh < 1) return null;
                    var fp = vs.FractalParameters.Clone();
                    var map = InsetMap();
                    double cx = vs.CenterX, cy = vs.CenterY, zoom = vs.Zoom;
                    var (px, py) = FracturingFog.BilliardRayPicker.FramePixel(x, y, w, h, fw, fh, FracturingFog.ViewState.ViewTurn.Degrees(vs));
                    return () => FracturingFog.BilliardRayPicker.Find(fp, map, px, py, fw, fh, cx, cy, zoom);
                };
                inset.RetraceRays = set => vs.FractalType == FracturingFog.FractalType.BilliardRays
                    ? FracturingFog.BilliardRayPicker.Retrace(vs.FractalParameters, InsetMap(), set)
                    : null;
                // #1504 — layout editing writes the Custom geometry. A drag in progress
                // only updates the parameters (the inset re-traces itself); the commit
                // re-renders and refreshes an open params panel.
                inset.ApplyLayout = (disks, commit) =>
                {
                    if (!IsBilliard()) return;
                    var fp = vs.FractalParameters;
                    fp.BilliardCustomDisks = FracturingFog.Models.BilliardLayout.FormatCustomDisks(disks);
                    fp.BilliardGeometry = FracturingFog.BilliardGeometry.Custom;
                    if (!commit) return;
                    RefreshOpenParamEditor(s_paramsWin);
                    s_renderHost?.Trigger();
                };
                inset.NewDiskRadius = () => vs.FractalParameters.BilliardDiskRadius;
                // #1528 — undo / redo; the Params form's diagram shares this history.
                inset.GetLayout = () => FracturingFog.Models.BilliardLayoutState.Of(vs.FractalParameters);
                inset.History = () => FracturingFog.Models.BilliardLayoutHistory.For(vs.FractalParameters);
                inset.SetLayout = s =>
                {
                    if (!IsBilliard()) return;
                    vs.FractalParameters.BilliardCustomDisks = s.Disks;
                    vs.FractalParameters.BilliardGeometry = s.Geometry;
                    RefreshOpenParamEditor(s_paramsWin);
                    s_renderHost?.Trigger();
                };
            }

            // Palette samplers for MiniDepth (#11 — theme-styled gradient).
            // Uses the host's MandelbrotCalculator.ColorMap so the strip
            // colours stay in lock-step with whatever theme is active.
            s_shell.SamplePaletteColor = smoothIter =>
            {
                var map = s_renderHost?.Mandelbrot.ColorMap;
                if (map == null) return 0xFF808080u;
                int maxIter = Math.Max(1, s_renderHost?.Mandelbrot.MaxIterations ?? 256);
                try
                {
                    int packed = map.Map((float)smoothIter, 0f, maxIter);
                    return unchecked((uint)packed) | 0xFF000000u;
                }
                catch
                {
                    return 0xFF808080u;
                }
            };
            s_shell.GetCurrentSwatchArgb = () =>
            {
                var map = s_renderHost?.Mandelbrot.ColorMap;
                if (map == null) return 0xFF808080u;
                try
                {
                    int packed = map.SwatchSample;
                    return unchecked((uint)packed) | 0xFF000000u;
                }
                catch
                {
                    return 0xFF808080u;
                }
            };

            // MiniMap thumbnail render (UI-gap #10). Each time the user
            // toggles MiniMap on, regenerate the thumbnail for the active
            // fractal type / theme. Indicator state is driven separately by
            // FrameCompleted in ShellViewModel — no re-render needed for
            // pan/zoom.
            s_shell.MiniMapVisibilityChanged += (_, _) => RenderMiniMapAsync(s_shell);

            // Theme change → regenerate thumbnail with the new ColorMap.
            // Hook the render host's ColorMapChanged (not MainViewModel's
            // SelectedTheme PropertyChanged) so the render fires AFTER the
            // new IColorMap has been pushed across every calculator. The
            // SelectedTheme PropertyChanged is raised by RaiseAndSetIfChanged
            // before the ShellViewModel.ColorThemeChanged handler calls
            // _themeService.ApplyTheme(...), so reading ColorMap at that
            // point yielded the previous theme — the thumbnail rendered
            // with stale colours across every fractal type. ColorMapChanged
            // fires once the new map is propagated.
            s_renderHost.ColorMapChanged += (_, _) =>
            {
                if (s_shell == null) return;
                if (s_shell.IsMiniMapVisible) RenderMiniMapAsync(s_shell);
            };

            // Also regenerate when the user picks a new fractal type — that
            // path doesn't change the ColorMap so ColorMapChanged won't fire.
            s_shell.Main.PropertyChanged += (_, e) =>
            {
                if (s_shell == null) return;
                if (e.PropertyName == nameof(MainViewModel.SelectedFractalType)
                 || e.PropertyName == nameof(MainViewModel.SelectedFractalEntry))
                {
                    if (s_shell.IsMiniMapVisible) RenderMiniMapAsync(s_shell);

                    // Re-route any open params editor to the new fractal type's
                    // editor so the modal tracks the toolbar selection instead
                    // of stranding the user on the old type's knobs. Close the
                    // generic FractalParamsView and the source-compiled
                    // editors (UserEquation / Sandbox / UserBulb), then
                    // re-fire the request so the bootstrap picks the right
                    // window for the active type.
                    if (e.PropertyName == nameof(MainViewModel.SelectedFractalType)
                     || e.PropertyName == nameof(MainViewModel.SelectedFractalEntry))
                    {
                        // #2072 — the generic Params window swaps its form in place
                        // when the new type also uses it (posted, like the reopen
                        // below, so the ViewState already holds the new type).
                        if (s_paramsWin != null)
                        {
                            Dispatcher.UIThread.Post(() =>
                            {
                                var nt = s_renderHost?.ViewState;
                                if (s_paramsWin == null || nt == null) return;
                                if (nt.FractalType is global::FracturingFog.FractalType.UserEquation
                                    or global::FracturingFog.FractalType.Sandbox
                                    or global::FracturingFog.FractalType.UserBulb)
                                {
                                    try { s_paramsWin.Close(); } catch { /* ignore */ }
                                    s_paramsWin = null;
                                    s_shell?.ShowFractalParamsCommand.Execute().Subscribe();
                                }
                                else if ((s_paramsWin.DataContext as FractalParamsViewModel)?.FractalType != nt.FractalType)
                                    SwapParamsForm(s_paramsWin, nt);
                            });
                            return;
                        }
                        bool wasOpen = s_paramsWin != null || s_userEqWin != null
                                    || s_sandboxWin != null || s_userBulbWin != null;
                        if (wasOpen)
                        {
                            try { s_paramsWin?.Close(); }   catch { /* ignore */ } s_paramsWin = null;
                            try { s_userEqWin?.Close(); }   catch { /* ignore */ } s_userEqWin = null;
                            try { s_sandboxWin?.Close(); }  catch { /* ignore */ } s_sandboxWin = null;
                            try { s_userBulbWin?.Close(); } catch { /* ignore */ } s_userBulbWin = null;
                            Dispatcher.UIThread.Post(() =>
                                s_shell?.ShowFractalParamsCommand.Execute().Subscribe());
                        }
                    }
                }
            };

            WireShellHostEvents(s_shell);

            // FFmpeg install / update launcher in the FloatingMenu. UI.Avalonia
            // can't see FfmpegSetupDialog (it lives in the WinExe alongside
            // FfmpegInstaller / FfmpegEncoder), so the routing happens here.
            s_shell.FloatingMenu.FfmpegSetupClick += (_, _) =>
                Dispatcher.UIThread.Post(() =>
                    _ = FfmpegSetupDialog.ShowAsync(FracturingFog.UI.Avalonia.Services.WindowService.OwnerWindow));
            // #1338 — the Intel Open Image Denoise installer (OidnInstaller in Engine).
            s_shell.FloatingMenu.OidnSetupClick += (_, _) =>
                Dispatcher.UIThread.Post(() =>
                    _ = OidnSetupDialog.ShowAsync(FracturingFog.UI.Avalonia.Services.WindowService.OwnerWindow));

            // User-data location picker. Lets the user move every FracturingFog
            // settings file (presets, themes, equations, etc.) to a folder of
            // their choice. Honoured via AppDataPaths; effective on next launch
            // since the singletons cache their paths at first access.
            s_shell.FloatingMenu.AppDataLocationClick += (_, _) =>
                Dispatcher.UIThread.Post(async () => await ShowAppDataLocationDialogAsync());

            // Phase 3: start the 5-second probe that drives the status-bar
            // "● Server: running / off" indicator. Uses the default server
            // port (47823) unless a server-config.json under %APPDATA% overrides.
            s_shell.StartServerPing(FracturingFog.Server.ServerConfig.LoadOrDefault().Port);

            // First-run FFmpeg setup prompt. Spec: show the install offer if
            // ffmpeg.exe is missing AND the user has not previously elected
            // Manual or Skip (FfmpegPreferences.SuppressStartupPrompt). Posted
            // through the dispatcher so it appears after the main window is
            // shown rather than blocking surface init.
            Dispatcher.UIThread.Post(MaybeShowFfmpegStartupPrompt,
                DispatcherPriority.Background);

            global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.ViewModelsBuilt);   // #1773

            // ── Surface lifetime ─────────────────────────────────────────
            surface.Resized += OnSurfaceResized;
            if (surface is IPictureSurface shown)   // #2439
            {
                shown.DrawsPicturesChanged += OnPictureSurfaceChanged;
                shown.PictureWanted += (_, _) => s_renderHost?.ShowLastPictureAgain();
            }
            surface.HandleLost += (_, _) => Shutdown();

            // ── Assign DataContext on the UI thread ──────────────────────
            Dispatcher.UIThread.Post(() =>
            {
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
                    && desktop.MainWindow is MainWindow mw)
                {
                    mw.DataContext = s_shell;
                }
                global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.DataContextAssigned);   // #1773

                // #1670 — a restart from the Environment panel handed the view over.
                RestoreHandoffView(viewState);
                // #71 — a chosen folder that cannot be used is said in the status line.
                FileLocations.Notice = text => Dispatcher.UIThread.Post(() => SetStatus(text));
                _ = Task.Run(() => { foreach (string text in FileLocations.Current.Problems()) FileLocations.Notice(text); });   // a far drive may answer slowly
                FileLocations.Changed += kind =>
                {
                    if (kind == FileKind.Calculators)
                        FracturingFog.CalculatorGen.CalculatorGenHotLoad.PersistDir = FileLocations.Current.Folder(kind);
                };
                // #2510 — the server's icon in the tray.
                if (s_shell != null)
                {
                    s_shell.ToFrontRequested = () =>
                    {
                        if (AvaloniaDialogs.ActiveMainWindow is not { } main) return;
                        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
                        main.Activate();
                    };
                    s_shell.RestoreTray();
                }
                // #1671 — say why saved switches were skipped (Shift held, safe mode).
                if (FracturingFog.Cli.EnvSafeMode.Current?.Notice is { } envNotice && s_shell != null)
                    s_shell.Main.SetStatus(envNotice);

                // Kick the first calculation now that the VM tree is bound.
                s_renderHost?.Trigger();
                global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.FirstTrigger);   // #1773
            });
            global::FracturingFog.Render.InteractionTrace.Startup(global::FracturingFog.Render.StartupPhase.SurfaceReadyDone);   // #1773

            // No present loop. FractalRenderHost auto-presents after every
            // texture upload and after every resize, all under its own D3D
            // lock — so the swap chain never sees concurrent access. The
            // previous ~60 Hz background timer raced the UI-thread Resize
            // path on the D3D11 immediate context and locked the driver.
        }

        private static void WireShellHostEvents(ShellViewModel shell)
        {
            // Color theme preview: editor produced a fresh ColorThemeDef. Build
            // an IColorMap from it and push onto the render host so the user
            // sees the change without saving to the library first.
            shell.ColorThemePreviewRequested += (_, def) =>
            {
                var map = HostColorThemeService.BuildColorMap(def);
                if (map != null && s_renderHost != null)
                {
                    // ApplyColorMap recolours the current frame in place
                    // (Mandelbrot) or recomputes (alt calculators). The old
                    // "ColorMap = map; RepaintWithPostFx()" path re-uploaded the
                    // stale, old-map buffer, so editor edits only showed after
                    // the next pan/zoom.
                    s_renderHost.ApplyColorMap(map);
                }
            };

            // File save (theme JSON or generated C#). The editor awaits
            // args.Completion before reading args.Saved / args.ErrorMessage,
            // so we run the picker truly async without blocking the UI
            // thread — the prior `.GetAwaiter().GetResult()` pattern
            // deadlocked the dispatcher when raised from a UI-thread button.
            shell.SaveFileRequested += async (_, args) =>
            {
                try
                {
                    string? path = await AvaloniaDialogs.SaveFileAsync(
                        args.Title, args.SuggestedName, args.Filter, args.Content ?? "");
                    args.Saved = !string.IsNullOrEmpty(path);
                    if (!args.Saved) args.ErrorMessage = null;
                }
                catch (Exception ex)
                {
                    args.Saved = false;
                    args.ErrorMessage = ex.Message;
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Save failed: {ex.Message}");
                }
                finally
                {
                    args.Completion.TrySetResult(true);
                }
            };

            // ── Export Scene… (Scene Engine S8 polish) ───────────────────
            //
            // The Scene Editor can't touch the Engine's SceneVideoRenderer
            // (UI.Avalonia stays Engine-free), so it hands the built SceneData +
            // export knobs here. Pick an output path, run the frame-locked
            // offline render on a background thread (one calculator live at a
            // time -> inside the ~90% cap), then report the outcome. ffmpeg
            // missing -> the render keeps a recoverable PNG sequence.
            // Phase 7 (#266) — Scene Editor "Browse…" for the export audio file.
            shell.SceneAudioFileBrowseRequested += async e =>
                e.Path = await AvaloniaDialogs.PickOpenFileAsync(e.Title, e.Filter);

            // #1257 — "Preview first frame": render frame 1 exactly as the export
            // will (export size, same SceneVideoRenderer frame path, relief collapse
            // check) and show it before the user commits to a long render.
            shell.SceneExportPreviewRequested += async (_, args) =>
            {
                try
                {
                    var s = args.Settings;
                    var opts = new FracturingFog.Export.SceneVideoOptions
                    {
                        Width = s.Width,
                        Height = s.Height,
                        DebugOverlay = s.BurnDebugOverlay,
                        PreviewFirstFrame = true,
                        Settings = new FracturingFog.Abstractions.Animation.SceneRenderSettings
                        {
                            Fps = s.Fps,
                            MotionBlurSubframes = s.MotionBlurSubframes,
                            ShutterFraction = s.ShutterFraction,
                        },
                    };
                    using var cts = new CancellationTokenSource();
                    var busy = shell.BeginRenderBusy("Rendering first frame…", () => { try { cts.Cancel(); } catch { } });
                    FracturingFog.Export.SceneVideoResult result;
                    try
                    {
                        result = await Task.Run(() =>
                            FracturingFog.Export.SceneVideoRenderer.Render(args.Scene, opts, null, cts.Token));
                    }
                    finally { busy.Dispose(); }

                    if (result.PreviewPixels is not { } px)
                    {
                        await AvaloniaDialogs.ShowMessageAsync("Preview First Frame",
                            result.Message ?? "The first frame could not be rendered.", false);
                        return;
                    }
                    await AvaloniaDialogs.ShowImageAsync("Preview First Frame",
                        BgraToBitmap(px, result.PreviewWidth, result.PreviewHeight),
                        $"First frame of '{args.Scene.Name}' at {result.PreviewWidth}×{result.PreviewHeight}, as the export will render it.",
                        result.Message);
                }
                catch (OperationCanceledException) { /* cancelled from the busy chip */ }
                catch (Exception ex)
                {
                    try { await AvaloniaDialogs.ShowMessageAsync("Preview First Frame", "Preview failed: " + ex.Message, false); }
                    catch { /* dialog itself failed */ }
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Scene preview failed: {ex.Message}");
                }
                finally
                {
                    args.Completion.TrySetResult(true);
                }
            };

            shell.ExportSceneRequested += async (_, args) =>
            {
                try
                {
                    var s = args.Settings;
                    var preset = s.Encode switch
                    {
                        SceneExportEncode.LosslessH264 => FracturingFog.FfmpegEncoder.Preset.LosslessH264Mp4,
                        SceneExportEncode.Ffv1         => FracturingFog.FfmpegEncoder.Preset.Ffv1Mkv,
                        _                              => FracturingFog.FfmpegEncoder.Preset.HighQualityH264Mp4,
                    };
                    bool gif = s.Encode == SceneExportEncode.Gif; // #1053
                    string ext = gif ? "gif" : FracturingFog.FfmpegEncoder.DefaultExtensionFor(preset);
                    string filter = ext switch
                    {
                        "mkv" => "Matroska Video (*.mkv)|*.mkv",
                        "gif" => "GIF Animation (*.gif)|*.gif",
                        _     => "MP4 Video (*.mp4)|*.mp4",
                    };
                    string suggested = SanitizeFileStem(args.Scene.Name) + "." + ext;

                    // #2081 — the Output profile's "Ask where to save": off writes
                    // straight to its folder (a time stamp keeps names unique).
                    var outProfile = FracturingFog.Models.OutputProfileStore.Current;
                    string? path;
                    if (outProfile.AskOnStop)
                    {
                        path = await AvaloniaDialogs.PickSaveFileAsync("Export Scene", suggested, filter);
                        if (string.IsNullOrEmpty(path)) return; // cancelled
                    }
                    else
                    {
                        string folder = outProfile.ResolveOutputFolder();
                        try { System.IO.Directory.CreateDirectory(folder); } catch { }
                        path = System.IO.Path.Combine(folder,
                            $"{SanitizeFileStem(args.Scene.Name)}_{DateTime.Now:yyyyMMdd_HHmmss}.{ext}");
                    }

                    if (gif && s.Fps > FracturingFog.Imaging.GifFolderEncoder.MaxFaithfulFps)
                        await AvaloniaDialogs.ShowMessageAsync("Export Scene",
                            $"GIF frames can't be shorter than 1/{FracturingFog.Imaging.GifFolderEncoder.MaxFaithfulFps} s, " +
                            $"so {s.Fps} fps will play back slower. Use {FracturingFog.Imaging.GifFolderEncoder.MaxFaithfulFps} fps or less for real-time playback.", false);
                    if (!gif && !FracturingFog.FfmpegEncoder.IsAvailable())
                        await AvaloniaDialogs.ShowMessageAsync("Export Scene",
                            "ffmpeg was not found, so the video can't be encoded. The rendered PNG frame " +
                            "sequence will be kept instead — you can encode it later.", false);

                    var opts = new FracturingFog.Export.SceneVideoOptions
                    {
                        Width = s.Width,
                        Height = s.Height,
                        Encode = preset,
                        EncodeGif = gif,
                        OutputPath = path,
                        DebugOverlay = s.BurnDebugOverlay,   // #1065
                        // #1256 — a collapsed relief trace on a shot's first frame asks
                        // before the rest of the (possibly hours-long) render. Called on
                        // the render thread; the dialog marshals to the UI thread.
                        ReliefCollapseConfirm = warn => AvaloniaDialogs.ShowMessageAsync("Export Scene",
                                "Warning: " + warn + "\n\nKeep rendering?", true)
                            .GetAwaiter().GetResult() == AvaloniaDialogs.MessageResult.Yes,
                        Settings = new FracturingFog.Abstractions.Animation.SceneRenderSettings
                        {
                            Fps = s.Fps,
                            MotionBlurSubframes = s.MotionBlurSubframes,
                            ShutterFraction = s.ShutterFraction,
                        },
                    };

                    // Status-bar "Rendering…" chip (with Cancel) while the job runs.
                    using var sceneCts = new CancellationTokenSource();
                    var busy = shell.BeginRenderBusy("Rendering scene…", () => { try { sceneCts.Cancel(); } catch { } });
                    FracturingFog.Export.SceneVideoResult result;
                    try
                    {
                        result = await Task.Run(() =>
                    {
                        // Phase 7 (#266) — deterministic audio-reactive export: bake
                        // the scene's audio file into a seekable modulation source
                        // and mux it into the encoded video. No file / no ffmpeg =
                        // audio-silent, exactly as before.
                        var scene = args.Scene;
                        // GIF carries no audio and has no mux step, but the tracks still
                        // modulate the look, so analysis still runs for GIF.
                        if (scene.AudioTracks is { Count: > 0 }
                            && !string.IsNullOrWhiteSpace(scene.AudioFilePath))
                        {
                            shell.UpdateRenderBusy("Analysing audio…");
                            string? ff = FracturingFog.FfmpegEncoder.FindFfmpeg();
                            if (ff != null)
                            {
                                var aset = s_audioDriver?.Settings;
                                var baked = FracturingFog.Audio.OfflineAudioAnalysis.AnalyzeFile(
                                    scene.AudioFilePath, ff,
                                    aset?.Sensitivity ?? 0.5f, aset?.BandWeights);
                                if (baked != null)
                                {
                                    opts.AudioSource = baked;
                                    opts.AudioMuxPath = scene.AudioFilePath;
                                }
                            }
                        }
                        return FracturingFog.Export.SceneVideoRenderer.Render(scene, opts,
                            (frac, line) => shell.UpdateRenderBusy($"Rendering scene… {frac * 100:0}%"),
                            sceneCts.Token);
                        });
                    }
                    finally { busy.Dispose(); }

                    string msg = result.Ok
                        ? (!string.IsNullOrEmpty(result.VideoPath)
                            ? $"Scene exported ({result.FramesWritten} frames):\n{result.VideoPath}"
                            : $"Frames rendered ({result.FramesWritten}):\n{result.FrameFolder}")
                        : (result.Message ?? "Scene export failed.");
                    await AvaloniaDialogs.ShowMessageAsync("Export Scene", msg, false);
                }
                catch (OperationCanceledException)
                {
                    try { await AvaloniaDialogs.ShowMessageAsync("Export Scene", "Scene export cancelled.", false); }
                    catch { /* dialog itself failed */ }
                }
                catch (Exception ex)
                {
                    try { await AvaloniaDialogs.ShowMessageAsync("Export Scene", "Export failed: " + ex.Message, false); }
                    catch { /* dialog itself failed — logged below */ }
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Scene export failed: {ex.Message}");
                }
                finally
                {
                    args.Completion.TrySetResult(true);
                }
            };

            // ── Palette import / export / eyedropper ─────────────────────
            //
            // Editor sends ThemeImportPaletteEventArgs. Host pops an
            // OpenFilePicker filtered for PaletteBuilder JSON, GIMP .gpl,
            // CSS, hex/.txt. PaletteFileIO parses the file (kept in the
            // WinExe so UI.Avalonia stays free of palette-format code), then
            // a 3-button Add/Replace/Cancel dialog seals the operation.
            shell.ImportPaletteRequested += async (_, args) =>
            {
                try
                {
                    string? path = await AvaloniaDialogs.PickOpenFileAsync(
                        "Import Palette",
                        FracturingFog.Views.Editors.PaletteFileIO.ImportFilter);
                    if (string.IsNullOrEmpty(path)) return;

                    List<FracturingFog.Views.Editors.PaletteFileIO.Rgb> parsed;
                    try { parsed = FracturingFog.Views.Editors.PaletteFileIO.Load(path); }
                    catch (Exception ex)
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Import Palette",
                            "Failed to read palette file:\n" + ex.Message,
                            expectsConfirmation: false);
                        return;
                    }

                    if (parsed.Count == 0)
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Import Palette",
                            "No colors found in the file. Verify it is a PaletteBuilder JSON, GIMP .gpl, CSS, or hex list.",
                            expectsConfirmation: false);
                        return;
                    }

                    var choice = await AvaloniaDialogs.ShowAddOrReplaceAsync(
                        parsed.Count, args.CurrentCount, System.IO.Path.GetFileName(path));
                    if (choice == AvaloniaDialogs.AddOrReplaceResult.Cancel) return;

                    args.Colors = new List<(byte R, byte G, byte B)>(parsed.Count);
                    foreach (var c in parsed) args.Colors.Add((c.R, c.G, c.B));
                    args.Result = choice switch
                    {
                        AvaloniaDialogs.AddOrReplaceResult.Add     => ThemeImportPaletteEventArgs.Choice.Add,
                        AvaloniaDialogs.AddOrReplaceResult.Replace => ThemeImportPaletteEventArgs.Choice.Replace,
                        _                                          => ThemeImportPaletteEventArgs.Choice.Cancel,
                    };
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] ImportPalette failed: {ex.Message}");
                }
                finally
                {
                    args.Completion.TrySetResult(true);
                }
            };

            shell.ExportPaletteRequested += async (_, args) =>
            {
                try
                {
                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Export Palette",
                        args.SuggestedName,
                        FracturingFog.Views.Editors.PaletteFileIO.ExportFilter);
                    if (string.IsNullOrEmpty(path)) return;

                    // PaletteFileIO eats ColorStopData (WinExe DTO); convert
                    // from the abstraction-layer ColorStopDef the VM holds.
                    var native = new List<FracturingFog.Models.ColorStopData>(args.Stops.Count);
                    foreach (var s in args.Stops)
                        native.Add(new FracturingFog.Models.ColorStopData
                        {
                            Position = s.Position, R = s.R, G = s.G, B = s.B,
                        });

                    FracturingFog.Views.Editors.PaletteFileIO.Save(path, native, args.PaletteName);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] ExportPalette failed: {ex.Message}");
                    await AvaloniaDialogs.ShowMessageAsync(
                        "Export Palette",
                        "Failed to write palette file:\n" + ex.Message,
                        expectsConfirmation: false);
                }
                finally
                {
                    args.Completion.TrySetResult(true);
                }
            };

            shell.SampleColorRequested += (_, args) =>
            {
                // S-X1 carve: desktop pixel sampler is Win-only (low-level
                // mouse hook + GDI+ CopyFromScreen). When the bridge is null
                // (Linux/macOS) the request completes immediately without
                // picking — UI shows the prior swatch unchanged.
                var bridge = BootstrapHooks.ColorSampleBridge;
                Console.Error.WriteLine($"[AvaloniaShellBootstrap] SampleColorRequested fired. bridge={(bridge?.GetType().Name ?? "null")} IsActive={(bridge?.IsActive.ToString() ?? "n/a")}");
                Console.Error.Flush();
                if (bridge == null || bridge.IsActive)
                {
                    Console.Error.WriteLine("[AvaloniaShellBootstrap] Sample short-circuit: bridge null or already active.");
                    Console.Error.Flush();
                    args.Completion.TrySetResult(true);
                    return;
                }
                try
                {
                    Console.Error.WriteLine("[AvaloniaShellBootstrap] Calling bridge.Begin().");
                    Console.Error.Flush();
                    bridge.Begin(
                        picked =>
                        {
                            Console.Error.WriteLine($"[AvaloniaShellBootstrap] bridge picked RGB=({picked.R},{picked.G},{picked.B})");
                            Console.Error.Flush();
                            args.PickedR = picked.R;
                            args.PickedG = picked.G;
                            args.PickedB = picked.B;
                            args.Completion.TrySetResult(true);
                        },
                        () =>
                        {
                            Console.Error.WriteLine("[AvaloniaShellBootstrap] bridge cancelled.");
                            Console.Error.Flush();
                            args.Completion.TrySetResult(true);
                        });
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Sample failed: {ex.Message}");
                    Console.Error.Flush();
                    args.Completion.TrySetResult(true);
                }
            };

            // Inspect hook: while the editor's Inspect checkbox is on every
            // left-click on the rendered fractal samples the pixel under the
            // cursor and routes the colour into the editor instead of
            // starting a pan. Hook stays installed for the program lifetime
            // and is a no-op when no editor is open or Inspect is unchecked.
            //
            // S-X1 carve: pixel sampling (Win32 ClientToScreen + screen GetPixel)
            // lives behind BootstrapHooks.NativeInputBridge.TrySampleClient. The shell-state
            // routing logic stays here.
            // #2439: the click comes from the native window or from Avalonia, whichever shows the
            // picture; when Avalonia does, the colour is read from the picture itself.
            {
                var bridge = BootstrapHooks.NativeInputBridge;
                bool Inspect(int clientX, int clientY)
                {
                    var editor = s_shell?.ColorThemeEditor;
                    if (editor == null || !editor.AnyInspectActive) return false;
                    if (s_surface == null) return false;
                    byte r, g, b;
                    if (s_surface is IPictureSurface { DrawsPictures: true } drawn)
                    {
                        if (!drawn.TryPixel(clientX, clientY, out r, out g, out b)) return false;
                    }
                    else if (bridge == null || !bridge.TrySampleClient(s_surface.Handle, clientX, clientY, out r, out g, out b))
                        return false;
                    return Take(r, g, b);
                }
                static bool Take(byte r, byte g, byte b)
                {
                    var editor = s_shell?.ColorThemeEditor;
                    if (editor == null || !editor.AnyInspectActive) return false;
                    bool routeTo3D = editor.Inspect3DActive;
                    bool routeToBand = editor.InspectBandActive;
                    global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        try
                        {
                            if (routeToBand) editor.HandleInspectBandColor(r, g, b);
                            else if (routeTo3D) editor.HandleInspect3DColor(r, g, b);
                            else editor.HandleInspectColor(r, g, b);
                        }
                        catch { }
                    });
                    return true;
                }
                if (bridge != null) bridge.InspectClickHook = Inspect;
                FracturingFog.UI.Avalonia.AvaloniaShell.InspectClickHook = Inspect;
                FracturingFog.UI.Avalonia.AvaloniaShell.InspectColourHook = Take;   // #2467: clicked in a docked view
            }

            // From-image flow: editor wants the host to extract a palette
            // from a chosen image. Opens ImagePaletteView modally on the UI
            // thread; the editor's command awaits args.Completion (signalled
            // in the finally block) before reading args.Stops.
            shell.FromImageRequested += async (_, args) =>
            {
                var service = PaletteService;
                if (service == null)
                {
                    args.Completion.TrySetResult(true);
                    return;
                }
                try
                {
                    var stops = await AvaloniaDialogs.ShowImagePalettePickerAsync(service);
                    if (stops != null && stops.Count >= 2)
                    {
                        var defs = new List<ColorStopDef>(stops.Count);
                        foreach (var s in stops)
                            defs.Add(new ColorStopDef { Position = s.Position, R = s.R, G = s.G, B = s.B });
                        args.Stops = defs;
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] FromImage failed: {ex.Message}");
                }
                finally
                {
                    args.Completion.TrySetResult(true);
                }
            };

            // Unsaved-changes prompt: the Color Theme Editor raises this
            // when dirty and the user switches theme / closes the window.
            // Host shows the three-button Save / Discard / Cancel modal and
            // writes the pick back into args.Result before signalling.
            shell.UnsavedChangesPromptRequested += async (_, args) =>
            {
                try
                {
                    var result = await AvaloniaDialogs.ShowSaveDiscardAsync(
                        "Unsaved Changes",
                        "You have unsaved changes to the current color theme.\n\n" +
                        "• Save — keep the editor open and focus the Name field so you can save manually.\n" +
                        "• Discard — drop your edits and continue.\n" +
                        "• Cancel — back out and stay on the current theme.");
                    args.Result = result switch
                    {
                        AvaloniaDialogs.MessageResult.Yes => UnsavedChangesChoice.Save,
                        AvaloniaDialogs.MessageResult.No  => UnsavedChangesChoice.Discard,
                        _                                 => UnsavedChangesChoice.Cancel,
                    };
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] UnsavedChanges prompt failed: {ex.Message}");
                    args.Result = UnsavedChangesChoice.Cancel;
                }
                finally
                {
                    args.Completion.TrySetResult(true);
                }
            };

            // MessageBox: editor awaits args.Completion before reading
            // args.Confirmed, so we never block the dispatcher.
            shell.MessageRequested += async (_, args) =>
            {
                try
                {
                    var result = await AvaloniaDialogs.ShowMessageAsync(
                        args.Title, args.Body, args.ExpectsConfirmation);
                    if (args.ExpectsConfirmation)
                        args.Confirmed = result == AvaloniaDialogs.MessageResult.Yes;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Message dialog failed: {ex.Message}");
                }
                finally
                {
                    args.Completion.TrySetResult(true);
                }
            };

            // ColorGen editor: shell raises this when the "ColorGen Editor"
            // menu/toolbar entry is invoked. Open the dialog (single instance).
            shell.OpenColorGenEditorRequested += (_, _) =>
            {
                Dispatcher.UIThread.Post(OpenColorGenEditor);
            };

            // ── New #53 wires ────────────────────────────────────────────

            // Close program — preferred path is the classic desktop lifetime
            // Shutdown(0); falls back to closing the main window for IDE-launch
            // scenarios where no lifetime exists yet. #2504: Ctrl+Q asks for it from any
            // window, so unsaved work is asked about, as for a restart.
            bool closeAsked = false;
            shell.CloseProgramRequested += (_, _) =>
            {
                Dispatcher.UIThread.Post(async () =>
                {
                    if (closeAsked) return;
                    var unsaved = UnsavedWork();
                    if (unsaved.Count > 0)
                    {
                        closeAsked = true;
                        try
                        {
                            if (!await AvaloniaDialogs.ConfirmAsync("Close Fracturing Fog",
                                    "Unsaved changes in: " + string.Join(", ", unsaved)
                                    + ".\n\nClose now and lose them? (No keeps Fracturing Fog open.)"))
                                return;
                        }
                        finally { closeAsked = false; }
                    }
                    if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desk)
                        desk.Shutdown(0);
                    else
                        AvaloniaDialogs.ActiveMainWindow?.Close();
                });
            };

            // Clipboard copy — TopLevel.Clipboard is the cross-platform
            // accessor. Fire-and-forget; failures are logged but never
            // surface a modal because the user-perceived flow is "click → done".
            shell.CopyToClipboardRequested += async (_, text) =>
            {
                try
                {
                    var top = AvaloniaDialogs.ActiveMainWindow != null
                        ? TopLevel.GetTopLevel(AvaloniaDialogs.ActiveMainWindow) : null;
                    if (top?.Clipboard != null && text != null)
                        await top.Clipboard.SetValueAsync(DataFormat.Text, text);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Clipboard copy failed: {ex.Message}");
                }
            };

            // Save current view as region — prompt for a name via the
            // existing message dialog (re-used because we don't have a
            // proper input-prompt control yet), then ask the theme service
            // to persist. The args.Completion TCS is still signalled so the
            // caller flow is consistent with the other host-handled events.
            shell.SaveRegionRequested += async (_, args) =>
            {
                try
                {
                    bool customWatermarkAvailable =
                        shell.Main.UseCustomWatermark
                        && shell.Main.ActiveCustomWatermark != null;

                    var animationNames = ((IColorThemeService)s_themeService!).EnumerateAnimationNames();
                    var prompt = await AvaloniaDialogs.PromptForSaveRegionAsync(
                        "Save Region", "Region name:", BuildRegionNameDefault(shell),
                        customWatermarkAvailable,
                        animationNames,
                        morphLayers: args.MorphPath is { Count: > 1 } mp ? mp.Count - 1 : 0,   // #1438
                        morphDefault: args.IncludeMorphPath);

                    if (prompt is { } picked && !string.IsNullOrWhiteSpace(picked.Name) && s_renderHost != null)
                    {
                        var embedded = (customWatermarkAvailable && picked.IncludeWatermark)
                            ? shell.Main.ActiveCustomWatermark
                            : null;
                        bool ok = ((IColorThemeService)s_themeService!)
                            .SaveCurrentAsRegion(picked.Name, s_renderHost.ViewState, embedded, picked.AnimationName,
                                shell.AudioModulation?.ExportBindings(),
                                picked.IncludeMorphPath ? args.MorphPath : null);
                        if (ok)
                        {
                            // RefreshRegions honours the menu's active sort +
                            // fractal-type filter (unlike SetRegions with the
                            // unfiltered enumeration), so the just-saved name
                            // lands in the same bucket the user is browsing.
                            shell.RefreshRegionListsFromService();
                            shell.FloatingMenu.SetRegionSilent(picked.Name);
                            shell.Main.SetRegionName(picked.Name);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] SaveRegion failed: {ex.Message}");
                }
                finally
                {
                    args.Completion.TrySetResult(true);
                }
            };

            // Delete region — confirm then ask the service.
            shell.DeleteRegionRequested += async (_, tuple) =>
            {
                var (confirm, name) = tuple;
                try
                {
                    var result = await AvaloniaDialogs.ShowMessageAsync(
                        confirm.Title, confirm.Body, expectsConfirmation: true);
                    if (result == AvaloniaDialogs.MessageResult.Yes)
                    {
                        // RefreshRegionListsFromService honours the menu's active
                        // sort (same as the save path) and refreshes the Scene
                        // Editor's shot pickers (#1057).
                        if (s_themeService!.DeleteRegion(name))
                            shell.RefreshRegionListsFromService();
                        else
                            await AvaloniaDialogs.ShowMessageAsync(
                                "Delete Region",
                                "That region is built-in and cannot be deleted.",
                                expectsConfirmation: false);
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] DeleteRegion failed: {ex.Message}");
                }
                finally
                {
                    confirm.Completion.TrySetResult(true);
                }
            };

            // Screenshot — encode the most-recent rendered frame and write it
            // through a SaveFilePicker. The chosen file extension selects the
            // encoder (ImageFileFormat.Auto): `.exr` routes through the
            // scene-linear OpenExrWriter (roadmap S7, HDR float, no watermark);
            // every other extension goes through the SkiaSharp PNG/JPEG/… path.
            shell.ScreenshotRequested += async (_, _) =>
            {
                try
                {
                    if (s_renderHost == null) return;
                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Save Screenshot",
                        suggestedName: BuildSuggestedFileName("png", isSpanning: s_spanning),
                        filter: "PNG image (*.png)|*.png"
                              + "|JPEG image (*.jpg;*.jpeg)|*.jpg;*.jpeg"
                              + "|GIF image (*.gif)|*.gif"
                              + "|Windows icon (*.ico)|*.ico"
                              + "|OpenEXR float image (*.exr)|*.exr");
                    if (string.IsNullOrEmpty(path)) return;
                    // Auto → infer encoder from the extension the user chose/typed.
                    s_renderHost.SaveLastFrame(path);
                    SaveRunReport(s_renderHost.LastRunReport, path);   // #2235
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Screenshot failed: {ex.Message}");
                }
            };

            // S1 (#398) — multi-layer AOV OpenEXR export. Renders beauty + the
            // compositor AOV set (normal / depth / AO / diffuse / specular / shadow /
            // stepcount) at the current render dimensions via the same PosterRequest
            // path a still export uses, and packs them into one .exr. Richest on the
            // Relief 3D raymarch (float geometry + lighting planes); a flat 2D view
            // yields beauty-equal planes.
            shell.AovExrRequested += async (_, _) =>
            {
                try
                {
                    if (s_renderHost == null) return;
                    var (rw, rh) = s_renderHost.LastPresentedSize;
                    if (rw <= 0 || rh <= 0) { rw = 1920; rh = 1080; }

                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Export AOV EXR",
                        suggestedName: BuildSuggestedFileName("exr", imageWidth: rw, imageHeight: rh),
                        filter: "OpenEXR multi-layer (*.exr)|*.exr");
                    if (string.IsNullOrEmpty(path)) return;
                    if (!path.EndsWith(".exr", StringComparison.OrdinalIgnoreCase)) path += ".exr";

                    var customWm = shell.Main.UseCustomWatermark
                        ? UserWatermarkStore.Instance.GetByName(shell.Main.SelectedCustomWatermarkName)
                        : null;
                    // AOV data must NOT be watermarked (a watermark would corrupt the
                    // data planes); CreatePosterRequest composes the text but the AOV
                    // orchestrator captures RenderToPixels BEFORE any overlay/post pass,
                    // so the planes stay clean regardless.
                    var req = WithRunReport(s_renderHost.CreatePosterRequest(
                        rw, rh, rotate: false, path,
                        FracturingFog.Imaging.ImageFileFormat.Exr, customWm));

                    var busy = shell.BeginRenderBusy("Exporting AOV EXR…");
                    (int w, int h) dims;
                    try
                    {
                        dims = await Task.Run(() =>
                            FracturingFog.Imaging.AovExrRenderer.RenderToFile(req, path, CancellationToken.None));
                    }
                    finally { busy.Dispose(); }

                    int layers = FracturingFog.Imaging.AovExrRenderer.DefaultViews.Count + 1;
                    await AvaloniaDialogs.ShowMessageAsync(
                        "AOV EXR Saved",
                        $"Saved {dims.w}×{dims.h}, {layers} layers to:\n{path}" + SaveRunReport(req.RunCapture?.Report, path),
                        expectsConfirmation: false);
                }
                catch (Exception ex)
                {
                    await AvaloniaDialogs.ShowMessageAsync(
                        "AOV EXR", $"Export failed:\n{ex.Message}", expectsConfirmation: false);
                }
            };

            // S2 (#396) — EXR read-back / regrade. Pick a scene-linear input .exr +
            // an output image path, then tonemap the EXR with the CURRENT View
            // transform + Exposure via ExrRegrade — grade a rendered .exr without
            // re-rendering. No render host needed (pure file → file); uses the live
            // ViewState so the result matches what the on-screen transform would give.
            shell.RegradeExrRequested += async (_, _) =>
            {
                try
                {
                    string? inPath = await AvaloniaDialogs.PickOpenFileAsync(
                        "Regrade EXR — choose input",
                        filter: "OpenEXR (*.exr)|*.exr");
                    if (string.IsNullOrEmpty(inPath)) return;

                    string? outPath = await AvaloniaDialogs.PickSaveFileAsync(
                        "Regrade EXR — save tonemapped image",
                        suggestedName: System.IO.Path.GetFileNameWithoutExtension(inPath) + "_regrade.png",
                        filter: "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg|OpenEXR (*.exr)|*.exr");
                    if (string.IsNullOrEmpty(outPath)) return;

                    var vs = s_shell?.Main?.ViewState;
                    var vt = vs?.ViewTransform ?? FracturingFog.Imaging.ViewTransform.None;
                    float ev = (float)(vs?.ViewExposureEv ?? 0.0);

                    var busy = shell.BeginRenderBusy("Regrading EXR…");
                    bool ok;
                    try
                    {
                        ok = await Task.Run(() =>
                            FracturingFog.Imaging.ExrRegrade.RenderToFile(
                                inPath, outPath, vt, ev));
                    }
                    finally { busy.Dispose(); }

                    await AvaloniaDialogs.ShowMessageAsync(
                        ok ? "Regrade EXR Saved" : "Regrade EXR",
                        ok
                            ? $"Tonemapped (view={vt}, exposure={ev:0.###}) and saved to:\n{outPath}"
                            : $"Could not read a supported OpenEXR from:\n{inPath}\n" +
                              "(half/float, uncompressed or ZIP, single-part scanline.)",
                        expectsConfirmation: false);
                }
                catch (Exception ex)
                {
                    await AvaloniaDialogs.ShowMessageAsync(
                        "Regrade EXR", $"Regrade failed:\n{ex.Message}", expectsConfirmation: false);
                }
            };

            // ASCII / text-art export (#226) — save the current frame as
            // character art. The chosen file extension selects the format; the
            // exporter consumes the real IColorMap-coloured buffer + smooth field
            // off the render host.
            shell.AsciiArtRequested += async (_, _) =>
            {
                try
                {
                    if (s_renderHost == null) return;
                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Save Text Art",
                        suggestedName: BuildSuggestedFileName("html", isSpanning: s_spanning),
                        filter:
                            "HTML (coloured) (*.html)|*.html|" +
                            "SVG (vector, coloured) (*.svg)|*.svg|" +
                            "ANSI half-block (*.ans)|*.ans|" +
                            "ANSI per-character (*.ansi)|*.ansi|" +
                            "Plain text (*.txt)|*.txt|" +
                            "Braille dots (*.brl)|*.brl");
                    if (string.IsNullOrEmpty(path)) return;

                    var fmt = AsciiFormatFromExtension(path);
                    var opts = new FracturingFog.Imaging.AsciiArtOptions
                    {
                        Format = fmt,
                        Columns = 200,
                    };
                    // Monochrome-density formats read best on the fine ramp.
                    if (fmt == FracturingFog.Imaging.AsciiArtFormat.PlainText ||
                        fmt == FracturingFog.Imaging.AsciiArtFormat.Braille)
                        opts.WithFineRamp();

                    s_renderHost.SaveLastFrameAsAsciiArt(path, opts);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Text-art export failed: {ex.Message}");
                }
            };

            // Record the current view's ASCII FX animation (#230) — bakes the
            // active FX (preset / panel) over a short loop into a shareable file.
            shell.RecordAsciiRequested += async (_, _) =>
            {
                try
                {
                    if (s_renderHost == null) return;
                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Record ASCII Animation",
                        suggestedName: BuildSuggestedFileName("cast", isSpanning: s_spanning),
                        filter:
                            "asciinema cast (*.cast)|*.cast|" +
                            "Animated SVG (*.svg)|*.svg|" +
                            "ANSI frame sequence (*.ans)|*.ans|" +
                            "MP4 video (*.mp4)|*.mp4");
                    if (string.IsNullOrEmpty(path)) return;

                    string ext = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

                    // Bake the active FX (or a static clip if none) over a ~5s,
                    // 12fps loop at export resolution.
                    var fx = shell.BuildAsciiFxSettings(0.0) ?? new FracturingFog.Imaging.AsciiFxSettings();
                    const double fps = 12.0;
                    const int frames = 60; // ~5 seconds
                    const int cols = 160;

                    if (ext == "mp4")
                    {
                        await ExportAsciiMp4Async(path, fx, cols, frames, fps, shell.AsciiRampFromColor);
                    }
                    else
                    {
                        string format = ext switch { "svg" => "svg", "ans" => "ans", _ => "cast" };
                        string? text = s_renderHost.RecordAsciiAnimation(
                            columns: cols, cellAspect: 2.0, invert: false, fineRamp: false,
                            rampFromColor: shell.AsciiRampFromColor, fx: fx,
                            frames: frames, fps: fps, format: format);
                        if (string.IsNullOrEmpty(text)) return;
                        await System.IO.File.WriteAllTextAsync(path, text, new System.Text.UTF8Encoding(false));
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] ASCII animation record failed: {ex.Message}");
                }
            };

            // Live ASCII recording (#230) — capture whatever is animating (zoom
            // video / Scene / slideshow / interactive) as it plays. Start on true;
            // on false freeze the capture, then pop a save dialog + serialise/encode.
            shell.AsciiRecordingToggleRequested += async (_, recording) =>
            {
                try
                {
                    if (s_renderHost == null) return;
                    if (recording) { s_renderHost.BeginLiveAsciiRecording(); return; }

                    int count = s_renderHost.StopLiveAsciiRecording();
                    if (count == 0) { s_renderHost.ClearPendingRecording(); return; }

                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Save Recorded ASCII",
                        suggestedName: BuildSuggestedFileName("cast", isSpanning: s_spanning),
                        filter:
                            "asciinema cast (*.cast)|*.cast|" +
                            "Animated SVG (*.svg)|*.svg|" +
                            "ANSI frame sequence (*.ans)|*.ans|" +
                            "MP4 video (*.mp4)|*.mp4");
                    if (string.IsNullOrEmpty(path)) { s_renderHost.ClearPendingRecording(); return; }

                    string ext = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
                    if (ext == "mp4")
                    {
                        var grids = s_renderHost.PendingRecordingFrames();
                        if (grids != null) await ExportFramesToMp4Async(path, grids, 20.0);
                    }
                    else
                    {
                        string format = ext switch { "svg" => "svg", "ans" => "ans", _ => "cast" };
                        string? text = s_renderHost.SerializePendingRecording(format);
                        if (!string.IsNullOrEmpty(text))
                            await System.IO.File.WriteAllTextAsync(path, text, new System.Text.UTF8Encoding(false));
                    }
                    s_renderHost.ClearPendingRecording();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Live ASCII recording failed: {ex.Message}");
                    try { s_renderHost?.ClearPendingRecording(); } catch { }
                }
            };

            // Wallpaper screenshot — render an offscreen image sized to the
            // union of every connected monitor's pixel bounds, regardless of
            // the current window state. Sidesteps the GNOME/Wayland limitation
            // where Span mode (borderless Topmost) cannot overlay the shell's
            // top bar + dock across multiple monitors: by going through
            // PosterRenderer we never touch the window chrome at all and the
            // output matches what Span+Screenshot produces on Windows.
            shell.WallpaperScreenshotRequested += async (_, _) =>
            {
                try
                {
                    if (s_renderHost == null) return;

                    var win = AvaloniaDialogs.ActiveMainWindow;
                    var screens = win?.Screens;
                    if (screens == null || screens.All.Count == 0)
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Wallpaper",
                            "Could not enumerate monitors for the wallpaper render.",
                            expectsConfirmation: false);
                        return;
                    }

                    // Virtual-screen union (mirrors EnterSpanMode math). Screen
                    // bounds are in physical pixels — exactly what we want for
                    // the wallpaper render dimensions.
                    int minX = int.MaxValue, minY = int.MaxValue;
                    int maxX = int.MinValue, maxY = int.MinValue;
                    foreach (var s in screens.All)
                    {
                        var b = s.Bounds;
                        if (b.X < minX) minX = b.X;
                        if (b.Y < minY) minY = b.Y;
                        if (b.X + b.Width  > maxX) maxX = b.X + b.Width;
                        if (b.Y + b.Height > maxY) maxY = b.Y + b.Height;
                    }
                    int wpW = maxX - minX;
                    int wpH = maxY - minY;
                    if (wpW <= 0 || wpH <= 0)
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Wallpaper",
                            "Computed wallpaper dimensions are invalid.",
                            expectsConfirmation: false);
                        return;
                    }

                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Save Wallpaper Screenshot",
                        suggestedName: BuildSuggestedFileName(
                            "png", imageWidth: wpW, imageHeight: wpH, isSpanning: true),
                        filter: "PNG image (*.png)|*.png|TIFF image (*.tiff;*.tif)|*.tiff;*.tif|BMP image (*.bmp)|*.bmp");
                    if (string.IsNullOrEmpty(path)) return;

                    string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                    var format = ext switch
                    {
                        ".bmp" => FracturingFog.Imaging.ImageFileFormat.Bmp,
                        ".tif" or ".tiff" => FracturingFog.Imaging.ImageFileFormat.Tiff,
                        _ => FracturingFog.Imaging.ImageFileFormat.Png,
                    };

                    // Re-use the Poster watermark plumbing so wallpaper output
                    // honours the current region/theme watermark + the custom
                    // override toggle, matching what Poster does. The top-line
                    // and program/version sub-line are composed by
                    // CreatePosterRequest off the render host's own state — the
                    // shell does not get to spell them out.
                    var customWm = shell.Main.UseCustomWatermark
                        ? UserWatermarkStore.Instance.GetByName(shell.Main.SelectedCustomWatermarkName)
                        : null;

                    // #610 — wallpaper Maintain mode from the Capture-section combo
                    // (defaults to View). The virtual-screen union is almost always a
                    // different (ultrawide) aspect than the on-screen window, so Aspect
                    // would crop the top/bottom; View reveals more on the wide axis and
                    // Letterbox pads the surround.
                    var maintain = (shell.FloatingMenu?.WallpaperMaintainMode) switch
                    {
                        "Aspect"    => global::FracturingFog.PosterAspectMode.Aspect,
                        "Letterbox" => global::FracturingFog.PosterAspectMode.Letterbox,
                        _           => global::FracturingFog.PosterAspectMode.View,
                    };
                    var req = WithRunReport(s_renderHost.CreatePosterRequest(
                        wpW, wpH, rotate: false, path, format, customWm, maintain));

                    try
                    {
                        var busy = shell.BeginRenderBusy("Rendering wallpaper…");
                        FracturingFog.Imaging.PosterResult result;
                        try { result = await Task.Run(() => PosterRenderer.RenderToFile(req, CancellationToken.None)); }
                        finally { busy.Dispose(); }
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Wallpaper Saved",
                            $"Saved {result.SavedWidth}×{result.SavedHeight} px to:\n{path}\n({result.ElapsedMs} ms)" + SaveRunReport(req.RunCapture?.Report, path),
                            expectsConfirmation: false);
                    }
                    catch (Exception ex)
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Wallpaper", $"Render failed:\n{ex.Message}", expectsConfirmation: false);
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Wallpaper failed: {ex.Message}");
                }
            };

            // #511 (A) — 1:1 poster/wallpaper preview. Render the current view
            // through the EXACT export path (CreatePosterRequest → PosterRenderer)
            // at the export aspect, capped for speed, and show it in a dedicated
            // top-level window. Matches the saved file (same field via #508, same
            // pipeline) so the user can predict the export from the small window.
            shell.PosterPreviewRequested += async (_, _) =>
            {
                try
                {
                    if (s_renderHost == null) return;
                    ShowPosterForm(shell);   // #2085 — Poster Preview merged into the Poster form
                    await Task.CompletedTask;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Poster preview failed: {ex.Message}");
                }
            };

            // ── New #54 wires ────────────────────────────────────────────

            // Export user regions — pick a path, then serialize the bundle.
            shell.ExportRegionsRequested += async (_, _) =>
            {
                try
                {
                    if (s_themeService == null) return;
                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Export Custom Regions",
                        suggestedName: "regions.json",
                        filter: "JSON File (*.json)|*.json");
                    if (string.IsNullOrEmpty(path)) return;

                    var result = ((IColorThemeService)s_themeService).ExportUserRegionsToFile(path);
                    if (!result.Success)
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Export Regions",
                            result.ErrorMessage ?? "Export failed.",
                            expectsConfirmation: false);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] ExportRegions failed: {ex.Message}");
                }
            };

            // #2111 — one region, from its card's right-click menu.
            shell.ExportRegionRequested += async (_, name) =>
            {
                try
                {
                    if (s_themeService == null) return;
                    string safe = string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Export Region",
                        suggestedName: safe + ".json",
                        filter: "JSON File (*.json)|*.json");
                    if (string.IsNullOrEmpty(path)) return;

                    var result = ((IColorThemeService)s_themeService).ExportRegionToFile(name, path);
                    if (!result.Success)
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Export Region",
                            result.ErrorMessage ?? "Export failed.",
                            expectsConfirmation: false);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] ExportRegion failed: {ex.Message}");
                }
            };

            // Import regions — pick a path, merge, refresh the combo.
            shell.ImportRegionsRequested += async (_, _) =>
            {
                try
                {
                    if (s_themeService == null) return;
                    string? path = await AvaloniaDialogs.PickOpenFileAsync(
                        "Import Custom Regions",
                        filter: "JSON File (*.json)|*.json|All Files (*.*)|*.*");
                    if (string.IsNullOrEmpty(path)) return;

                    var result = ((IColorThemeService)s_themeService).ImportRegionsFromFile(path);
                    if (result.Success)
                    {
                        shell.RefreshRegionListsFromService();
                        if (result.Added == 0)
                            await AvaloniaDialogs.ShowMessageAsync(
                                "Import Regions",
                                "No new regions imported (all entries already exist).",
                                expectsConfirmation: false);
                    }
                    else
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Import Regions",
                            result.ErrorMessage ?? "Import failed.",
                            expectsConfirmation: false);
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] ImportRegions failed: {ex.Message}");
                }
            };

            // #945 — instant recording stopped: export prompt + encode.
            shell.LiveRecordingReady += async (_, rec) =>
            {
                try { await HandleLiveRecordingReadyAsync(rec); }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] LiveRecordingReady failed: {ex.Message}");
                }
            };

            // General application settings — pops the Avalonia AppSettings
            // dialog (animated-param ceiling override today). Persists on OK
            // and invalidates the animation bus's cached ceiling.
            shell.AppSettingsRequested += async (_, _) =>
            {
                try { await AvaloniaDialogs.ShowAppSettingsAsync(null); }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] AppSettings failed: {ex.Message}");
                }
            };

            // Audio-reactive settings — standalone entry (regression fix: was
            // only reachable from the Slideshow Settings dialog). Opens bound to
            // the persisted store; on close, reconfigure a running driver so any
            // edits (source / sensitivity / band weights) apply to live audio-
            // reactive consumers (Beat FX, Acid Fog beat-lock) without a restart.
            shell.AudioSettingsRequested += async (_, _) =>
            {
                try
                {
                    await OpenFracturedWavesAsync();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] AudioSettings failed: {ex.Message}");
                }
            };

            // Slideshow settings — load persisted settings, pop the dialog,
            // write back on OK. The Avalonia shell doesn't run the slideshow
            // engine yet (legacy Slideshow.cs stays intact per scope), but the
            // settings round-trip so the values persist for when it lands.
            // #789 slice B — "Travel to location…": collect endpoints + weights,
            // then let the shell plan the course and start the ordered slideshow.
            shell.TravelToRequested += (_, _) =>
            {
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        var req = await AvaloniaDialogs.ShowTravelToDialogAsync(shell.Main.SelectedRegion);
                        if (req == null) return;

                        var plan = shell.PlanTravel(req);

                        // Hard failure (missing start/end, start == end, nothing
                        // to visit): explain and stop.
                        if (plan.Ordered.Count < 2)
                        {
                            await AvaloniaDialogs.ShowMessageAsync(
                                "Travel to location",
                                plan.Warning ?? "Could not plan a course between those regions.",
                                expectsConfirmation: false);
                            return;
                        }

                        // Planned but degraded (cross-type direct hop, or the
                        // corridor removed every intermediate): confirm first.
                        if (!string.IsNullOrEmpty(plan.Warning))
                        {
                            var choice = await AvaloniaDialogs.ShowMessageAsync(
                                "Travel to location",
                                plan.Warning + "\n\nRun this route anyway?",
                                expectsConfirmation: true);
                            if (choice != AvaloniaDialogs.MessageResult.Yes) return;
                        }

                        var course = plan.Ordered.Select(w => w.Name).ToList();
                        if (req.AsVideo)
                            shell.StartPlannedVideoTravel(course, req.SecondsPerLeg);
                        else
                            shell.StartPlannedTravel(course);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[AvaloniaShellBootstrap] Travel failed: {ex.Message}");
                    }
                });
            };

            shell.SlideshowSettingsRequested += async (_, _) =>
            {
                try
                {
                    var file = SlideshowConfigLibrary.Load();
                    var themeNames = s_themeService?.EnumerateThemeNames();
                    var animationNames = s_themeService?.EnumerateAnimationNames();
                    var regionNames = FractalRegionLibrary.Instance
                        .AllSlideshowRegions
                        .Select(r => r.Name)
                        .ToList();
                    Action<Action<double, double, double>>? captureCallback = capture =>
                    {
                        var fm = shell.FloatingMenu;
                        if (fm == null) return;
                        capture(fm.Brightness, fm.Contrast, fm.Adaptive);
                    };
                    // #2082 — what the form needs from the host: each engine's region
                    // pool (so "Up next" is the real playlist), cached region
                    // thumbnails, and the live audio feed for the Music pacing analyzer.
                    var services = new AvaloniaDialogs.SlideshowFormServices
                    {
                        RegionUniverse = type =>
                        {
                            var all = FractalRegionLibrary.Instance.AllSlideshowRegions;
                            var pool = type == SlideshowType.Video
                                ? all.Where(FractalRenderHost.IsVideoSlideshowEligible)
                                : all;
                            return pool
                                .Select(r => new FracturingFog.Slideshow.SlideshowRegionInfo(
                                    r.Name, r.FractalType.ToString(), r.QualityPreset?.Name ?? string.Empty))
                                .ToList();
                        },
                        MorphUniverse = () => FractalRenderHost.VideoSlideshowRows(   // #1438
                            FractalRegionLibrary.Instance.SlideshowRegionsFor(VideoMotionMode.JuliaMorph)
                                .Where(r => FractalRenderHost.IsVideoSlideshowEligible(r, VideoMotionMode.JuliaMorph))),
                        RegionThumbnail = name =>
                        {
                            var render = FracturingFog.Assets.RegionAssetSource.ThumbnailRenderer;
                            var region = FractalRegionLibrary.Instance.AllSlideshowRegions
                                .FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal))
                                ?? FractalRegionLibrary.Instance.FindByName(name);   // #1438: an Extreme morph region
                            return region == null || render == null
                                ? null
                                : FracturingFog.Assets.RegionThumbnails.Get(region, render);
                        },
                        LiveSource = () => s_audioDriver?.BeatSource,
                        IsCapturing = () => s_audioDriver is { IsRunning: true },
                        Listen = on =>
                        {
                            s_slideshowFormDemand = on;
                            ReconcileAudioCapture();
                        },
                    };
                    // Seed the dialog's AudioReactive choice from the active
                    // preset (each SlideshowConfig carries its own flag) so
                    // toggling it in the dialog round-trips through the saved
                    // preset, not a separate per-session bit.
                    bool initialAudioReactive = SlideshowConfigLibrary.GetActive(file).AudioReactive;

                    // #2082 — no nested modals: "Open Fractured Waves…" closes the
                    // form with a resume token, the host opens Fractured Waves, then
                    // reopens the slideshow form where the user left it.
                    FracturingFog.UI.Avalonia.ViewModels.SlideshowFormResume? resume = null;
                    while (true)
                    {
                        var chosen = await AvaloniaDialogs.ShowSlideshowSettingsAsync(
                            file,
                            audioReactive: initialAudioReactive,
                            regionNames: regionNames,
                            themeNames: themeNames,
                            capturePostFxCallback: captureCallback,
                            animationNames: animationNames,
                            services: services,
                            resume: resume);
                        if (chosen == null) break;

                        if (chosen.Value.Resume is { } handOff)
                        {
                            await OpenFracturedWavesAsync();
                            resume = handOff;
                            file = SlideshowConfigLibrary.Load();   // a Save before the hand-off is on disk
                            continue;
                        }

                        // No persistence on dialog close — the Save button is the
                        // only persistence path. Start drives the engine with the
                        // in-memory working copy so unsaved edits don't get
                        // silently written back to the selected preset.
                        if (chosen.Value.StartRequested)
                        {
                            // Image AND Animation both run on the CPU cross-fade
                            // cycler (SlideshowEngine) — Animation just drives the
                            // shared ParameterAnimationBus during each leg. Only
                            // Video routes to the zoom engine.
                            if (chosen.Value.Config.Type != SlideshowType.Video)
                            {
                                // Stop any running video slideshow before kicking
                                // the image engine — the two share the render host.
                                if (shell.IsVideoRunning) shell.StopVideo();
                                shell.StartSlideshowFromConfig(chosen.Value.Config);
                            }
                            else
                            {
                                // Same the other way — stop a running image
                                // slideshow before starting the video engine.
                                if (shell.IsSlideshowRunning) shell.ToggleSlideshowCommand?.Execute().Subscribe();
                                shell.StartVideoSlideshowFromConfig(chosen.Value.Config);
                            }
                        }
                        break;
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] SlideshowSettings failed: {ex.Message}");
                }
            };

            // ── New #55 wires — colour-theme library IO ──────────────────

            // Export user themes — pick a path, then serialize the library.
            shell.ExportThemesRequested += async (_, _) =>
            {
                try
                {
                    if (s_themeService == null) return;
                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Export Color Themes",
                        suggestedName: "colorthemes.json",
                        filter: "JSON File (*.json)|*.json");
                    if (string.IsNullOrEmpty(path)) return;

                    var result = ((IColorThemeService)s_themeService).ExportUserThemesToFile(path);
                    if (!result.Success)
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Export Themes",
                            result.ErrorMessage ?? "Export failed.",
                            expectsConfirmation: false);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] ExportThemes failed: {ex.Message}");
                }
            };

            // Import themes — pick a path, merge, refresh the combo.
            shell.ImportThemesRequested += async (_, _) =>
            {
                try
                {
                    if (s_themeService == null) return;
                    string? path = await AvaloniaDialogs.PickOpenFileAsync(
                        "Import Color Themes",
                        filter: "JSON File (*.json)|*.json|All Files (*.*)|*.*");
                    if (string.IsNullOrEmpty(path)) return;

                    var result = ((IColorThemeService)s_themeService).ImportThemesFromFile(path);
                    if (result.Success)
                    {
                        shell.RefreshThemeListsFromService();
                        if (result.Added == 0)
                            await AvaloniaDialogs.ShowMessageAsync(
                                "Import Themes",
                                "No new themes imported (all entries already exist).",
                                expectsConfirmation: false);
                    }
                    else
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Import Themes",
                            result.ErrorMessage ?? "Import failed.",
                            expectsConfirmation: false);
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] ImportThemes failed: {ex.Message}");
                }
            };

            // Delete theme — confirm then ask the service. Built-in themes
            // aren't in the user library, so DeleteTheme returns false for them.
            shell.DeleteThemeRequested += async (_, tuple) =>
            {
                var (confirm, name) = tuple;
                try
                {
                    var result = await AvaloniaDialogs.ShowMessageAsync(
                        confirm.Title, confirm.Body, expectsConfirmation: true);
                    if (result == AvaloniaDialogs.MessageResult.Yes)
                    {
                        if (s_themeService!.DeleteTheme(name))
                            shell.RefreshThemeListsFromService();
                        else
                            await AvaloniaDialogs.ShowMessageAsync(
                                "Delete Theme",
                                "That theme is built-in and cannot be deleted.",
                                expectsConfirmation: false);
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] DeleteTheme failed: {ex.Message}");
                }
                finally
                {
                    confirm.Completion.TrySetResult(true);
                }
            };

            // Span — toggle borderless fullscreen across every monitor. The
            // ShellViewModel owns the intent (and the button label); we own the
            // Avalonia Window geometry and restore it verbatim on exit.
            shell.SpanToggleRequested += (_, enter) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    var win = AvaloniaDialogs.ActiveMainWindow;
                    if (win == null) return;
                    var stage = FracturingFog.UI.Avalonia.Services.RenderStage.Of(win);   // #2467
                    if (enter) stage?.CallBack();
                    if (enter) EnterSpanMode(win);
                    else ExitSpanMode(win);
                    stage?.Update();
                });
            };

            // Poster — open the Poster form (#2085); its Render poster… picks a path,
            // then renders offscreen at full resolution via the shared PosterRenderer
            // and saves (RenderPosterJobAsync).
            shell.PosterRequested += async (_, _) =>
            {
                try
                {
                    if (s_renderHost == null) return;

                    // #189 feature 4 — a second click while a render is in flight
                    // is a CANCEL. The render checks the token at each stage
                    // (alt/Calculate + ThrowIfCancellationRequested), so it stops
                    // at the next checkpoint; the awaiting call below surfaces the
                    // OperationCanceledException and resets the button.
                    if (s_posterCts != null)
                    {
                        try { s_posterCts.Cancel(); }
                        catch (Exception cex)
                        {
                            await AvaloniaDialogs.ShowMessageAsync(
                                "Poster",
                                "Could not cancel the poster render:\n" + cex.Message,
                                expectsConfirmation: false);
                        }
                        return;
                    }

                    // #2085 — the one Poster form (Poster Print + Poster Preview merged).
                    // Its Render poster… comes back through RenderPosterJobAsync.
                    ShowPosterForm(shell);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Poster failed: {ex.Message}");
                }
            };

            // ── #64 — Video zoom ─────────────────────────────────────────
            //
            // Pop the Video Zoom form (#2083, VideoZoomView) seeded from the
            // current view, then hand the request back to the shell on the UI
            // thread. The shell owns the button label + VCR visibility and the
            // IVideoZoomController start call; the engine itself runs on a
            // background Task and marshals its events via Dispatcher.
            shell.VideoRequested += async (_, _) =>
            {
                try
                {
                    if (s_renderHost == null) return;
                    var vs = s_renderHost.ViewState;
                    var current = new FracturingFog.UI.Avalonia.ViewModels.VideoZoomPoint(
                        vs.CenterX, vs.CenterXLo, vs.CenterX2, vs.CenterX3,
                        vs.CenterY, vs.CenterYLo, vs.CenterY2, vs.CenterY3,
                        vs.Zoom, vs.FractalType.ToString());
                    var themes = s_themeService;
                    var req = await AvaloniaDialogs.ShowVideoAsync(current, shell.VideoZoomChoices,
                        themes == null ? null : (r, w, h) => themes.RenderVideoZoomThumbnail(r, w, h));
                    if (req == null) return;
                    Dispatcher.UIThread.Post(() => s_shell?.StartVideoFromRequest(req));
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] Video failed: {ex.Message}");
                }
            };

            // ── Fractal-type parameters ──────────────────────────────────
            //
            // Pop the per-type parameter editor seeded from the shared
            // ViewState. The VM mutates ViewState.FractalParameters in place
            // and fires ParamChanged on every control edit, so we re-render
            // live. Shown modeless (legacy parity) and tracked so a second
            // click re-focuses the existing window instead of stacking copies.
            shell.FractalParamsRequested += (_, _) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (s_renderHost == null) return;
                    var vs = s_renderHost.ViewState;

                    // Toggle close — repeated invocation (e.g. P key, or a
                    // second right-click "Params") closes the editor instead
                    // of stacking duplicates or refusing to act.
                    if (s_userEqWin   != null) { try { s_userEqWin.Close();   } catch { } s_userEqWin   = null; return; }
                    if (s_sandboxWin  != null) { try { s_sandboxWin.Close();  } catch { } s_sandboxWin  = null; return; }
                    if (s_userBulbWin != null) { try { s_userBulbWin.Close(); } catch { } s_userBulbWin = null; return; }
                    if (s_paramsWin   != null) { try { s_paramsWin.Close();   } catch { } s_paramsWin   = null; return; }

                    // UserEquation / Sandbox / UserBulb carry their own
                    // source-compiled editors (source textbox + knobs), not the
                    // generic FractalParamsView. Route each to its dedicated
                    // window — mirrors legacy MainForm.ShowUserEquationDialog /
                    // ShowSandboxDialog / ShowUserBulbDialog.
                    switch (vs.FractalType)
                    {
                        case global::FracturingFog.FractalType.UserEquation:
                            OpenUserEquationEditor(vs.FractalParameters);
                            return;
                        case global::FracturingFog.FractalType.Sandbox:
                            OpenSandboxEditor(vs.FractalParameters);
                            return;
                        case global::FracturingFog.FractalType.UserBulb:
                            OpenUserBulbEditor(vs.FractalParameters);
                            return;
                    }

                    s_paramsWin = OpenParamsWindow(vs, pinned: false);
                });
            };

            // ── Standalone Volumetric Lighting & FX (S2) ─────────────────
            //
            // Surfaces the Lighting/FX block on its own so it isn't buried
            // inside Fractal Params. Its own FractalParamsViewModel over the
            // shared ViewState.FractalParameters — the LightingFxData partial
            // reads/writes _p.Lighting, which every fractal type shares, so the
            // panel is type-independent and needs no close/reopen on type
            // change (the type-change handler above leaves s_lightingFxWin
            // untouched). Toggle-close on repeated invocation.
            shell.LightingFxRequested += (_, _) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (s_renderHost == null) return;

                    // Menu toggles the single WindowService-owned window. The VM
                    // is built lazily (only when opening) over the shared
                    // ViewState so every Lighting/FX edit fires a re-render.
                    WindowService.ToggleLightingFx(NewLightingFxViewModel, "Volumetric Lighting & FX");
                });
            };

            // #1060 — Scene Editor shot Lighting "Edit…": open-or-retarget the
            // dialog (never toggles it closed) with the shot's preset loaded on
            // the live view. User preset → recalled + selected in "My FX preset"
            // (Save there updates it); built-in → picked in the curated list,
            // which overlays its fog look (built-ins are read-only, so saving
            // makes a user preset). No name → just open the dialog.
            shell.SceneLightingEditRequested += (_, e) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (s_renderHost == null) return;
                    var vm = NewLightingFxViewModel();
                    if (!string.IsNullOrWhiteSpace(e.Name))
                    {
                        if (e.BuiltIn)
                            vm.SelectedVolumetricPreset = e.Name!;
                        else
                        {
                            vm.RefreshUserFxPresets();
                            if (vm.UserFxPresets.Contains(e.Name!))
                            {
                                vm.SelectedUserFxPreset = e.Name;
                                vm.RecallUserFxPreset();
                            }
                        }
                    }
                    WindowService.ShowLightingFx(vm, "Volumetric Lighting & FX");
                });
            };

            // The Lighting & FX dialog VM over the shared ViewState (built lazily
            // when the dialog opens) — every edit re-renders; a preset save /
            // delete / import refreshes the Scene Editor's shot Lighting lists.
            FractalParamsViewModel NewLightingFxViewModel()
            {
                var vs = s_renderHost!.ViewState;
                var vm = new FractalParamsViewModel(vs.FractalType, vs.FractalParameters,
                    audioModulation: s_shell?.AudioModulation);
                vm.ParamChanged += () => s_renderHost?.Trigger();
                vm.UserFxPresetsChanged += () => s_shell?.SceneEditor?.RefreshNameLists();
                WireDropColorEyedropper(vm);
                return vm;
            }

            // ── Standalone Relief 3D (#147) ──────────────────────────────────
            //
            // Mirrors the Lighting & FX launcher above but for the Relief 3D
            // (2D heightfield) panel: its own FractalParamsViewModel over the
            // shared ViewState.FractalParameters, so every Relief2D* edit fires
            // ParamChanged → re-render. Independent of the Fractal Params window
            // (closing Params no longer closes Relief 3D) and reachable from the
            // Control Center. Re-focus if already open rather than toggle-close,
            // since it is launched from persistent buttons in two panels.
            //
            // Topmost is matched to the owner at show time so the panel is not
            // hidden behind the render window in Span mode (borderless Topmost).
            shell.Relief3DRequested += (_, _) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (s_renderHost == null) return;

                    if (s_relief3DWin is { IsVisible: true })
                    {
                        s_relief3DWin.Activate();
                        return;
                    }

                    var vs = s_renderHost.ViewState;
                    var vm = new FractalParamsViewModel(vs.FractalType, vs.FractalParameters,
                        audioModulation: s_shell?.AudioModulation);
                    vm.ParamChanged += () => s_renderHost?.Trigger();
                    // S2 (#396) — surface the global View transform + Exposure in the
                    // Relief 3D dialog (same knobs as the Post-FX HUD). Seed from the
                    // live ViewState, then route changes through MainViewModel so they
                    // write ViewState + RepaintWithPostFx exactly like the HUD path.
                    vm.SeedViewPostFx(vs.ViewTransform, vs.ViewExposureEv);
                    if (s_shell != null)
                    {
                        vm.ViewTransformChanged += (_, t) => s_shell.Main.ViewTransform = t;
                        vm.ViewExposureChanged  += (_, ev) => s_shell.Main.ViewExposure = ev;
                    }
                    // #147 fix — the mesh-export button lives in this standalone
                    // dialog; wire its handler here too (it was only wired on the
                    // Fractal Params window's VM, so export was a dead no-op when
                    // launched from the independent Relief 3D window).
                    AttachReliefMeshExport(vm);
                    // Isolation-cull "Pick" eyedropper — same gap as mesh export
                    // above: only the Params window wired it, so Pick was a no-op
                    // in the standalone Relief 3D dialog.
                    WireDropColorEyedropper(vm);

                    var win = new PanelHostWindow(
                        new Relief3DDialog(),
                        new PanelHostOptions(
                            "Relief 3D",
                            Width: 900, Height: 740, MinWidth: 380, MinHeight: 360,   // #2061 inspector; #2066 compact below 560
                            SizeToContentHeight: false, CompactWidth: PanelHostWindow.CompactPanel, CanResize: true, ShowInTaskbar: true,
                            StartupLocation: WindowStartupLocation.CenterOwner,
                            Background: new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28))))
                    {
                        DataContext = vm,
                    };
                    win.Closed += (_, _) => s_relief3DWin = null;
                    s_relief3DWin = win;
                    FracturingFog.UI.Avalonia.Services.WindowSizeMemory.Attach(win, "relief-3d");
                    FracturingFog.UI.Avalonia.Services.WindowService.RegisterWindow(
                        global::FracturingFog.Models.WindowRole.Relief3D, win);

                    var owner = AvaloniaDialogs.ActiveMainWindow;
                    if (owner != null)
                    {
                        // Match Span-mode Topmost so the panel floats above the
                        // borderless fullscreen render window instead of behind it.
                        win.Topmost = owner.Topmost;
                        ShowEditor(win);
                    }
                    else win.Show();
                });
            };

            // ── Workspace restore openers (#433 slice 2/3 — #470) ────────────
            //
            // Register how each persistent window opens from scratch, so slice 3's
            // restore can reopen a saved-visible window that is currently closed
            // (WindowService.Open(role)). Satellites flip their shell visibility
            // flag (MainWindow's property-changed sync shows the window); the
            // source editors reuse their host open paths on the live params; ASCII
            // FX and Relief 3D route through their existing shell commands.
            {
                var reg = new Action<global::FracturingFog.Models.WindowRole, Action>(
                    FracturingFog.UI.Avalonia.Services.WindowService.RegisterOpener);

                reg(global::FracturingFog.Models.WindowRole.MiniMap,
                    () => { if (s_shell != null) s_shell.IsMiniMapVisible = true; });
                reg(global::FracturingFog.Models.WindowRole.MiniDepth,
                    () => { if (s_shell != null) s_shell.IsMiniDepthVisible = true; });
                reg(global::FracturingFog.Models.WindowRole.PostFxHud,
                    () => { if (s_shell != null) s_shell.IsPostFxHudVisible = true; });
                // ColorTheme editor: must go through the command (it builds the VM
                // lazily). Setting IsColorThemeEditorVisible alone leaves the VM
                // null, so SyncEditor no-ops and nothing opens.
                reg(global::FracturingFog.Models.WindowRole.ColorThemeEditor,
                    () => s_shell?.ShowColorThemeEditorCommand.Execute().Subscribe());
                reg(global::FracturingFog.Models.WindowRole.AsciiFx,
                    () => s_shell?.ShowAsciiFxPanelCommand.Execute().Subscribe());
                reg(global::FracturingFog.Models.WindowRole.Relief3D,
                    () => s_shell?.ShowRelief3DCommand.Execute().Subscribe());
                // LightingFx toggles, but Open(role) fronts an already-open window
                // via Find() first, so the opener only fires when it is closed —
                // where toggle == open. The VM is rebuilt from the live ViewState
                // by the LightingFxRequested handler, same as a manual launch.
                reg(global::FracturingFog.Models.WindowRole.LightingFx,
                    () => s_shell?.ShowLightingFxCommand.Execute().Subscribe());
                reg(global::FracturingFog.Models.WindowRole.UserEquation,
                    () => { if (s_renderHost != null) OpenUserEquationEditor(s_renderHost.ViewState.FractalParameters); });
                reg(global::FracturingFog.Models.WindowRole.Sandbox,
                    () => { if (s_renderHost != null) OpenSandboxEditor(s_renderHost.ViewState.FractalParameters); });
                reg(global::FracturingFog.Models.WindowRole.UserBulb,
                    () => { if (s_renderHost != null) OpenUserBulbEditor(s_renderHost.ViewState.FractalParameters); });

                // Modeless editors made workspace-aware (#497). Each builds its VM
                // lazily via its Show*/Open* path, so the opener must call that (a
                // bare visibility flag would leave the VM null → no-op).
                reg(global::FracturingFog.Models.WindowRole.SceneEditor,
                    () => s_shell?.ShowSceneEditor());
                reg(global::FracturingFog.Models.WindowRole.AnimationEditor,
                    () => s_shell?.ShowAnimationEditor());
                // #2087 — Math Studio (flag-backed; MainWindow.SyncMathStudio shows it).
                reg(global::FracturingFog.Models.WindowRole.MathStudio,
                    () => { if (s_shell != null) s_shell.IsMathStudioVisible = true; });
                // #2088 — Math Studio 3D (flag-backed; MainWindow.SyncMathStudio3D shows it).
                reg(global::FracturingFog.Models.WindowRole.MathStudio3D,
                    () => { if (s_shell != null) s_shell.IsMathStudio3DVisible = true; });
                // #2256 — the Physics Lab (flag-backed; MainWindow.SyncPhysicsLab shows it).
                reg(global::FracturingFog.Models.WindowRole.PhysicsLab,
                    () => s_shell?.OpenPhysicsLab());
                // #2257 — the Lab's inspector sections bind a Params view model over the live view.
                if (s_shell != null)
                    s_shell.UserSystemParamsFactory = () => s_renderHost == null ? null : NewParamsViewModel(s_renderHost.ViewState);
                // #2258 — the badges' slow-render Cancel stops the frame in flight.
                if (s_shell != null)
                    s_shell.PhysicsBadges.CancelRender = () => s_renderHost?.CancelRender();
                // #2093 — the Help Centre as a workspace panel; its docked /
                // Follow focus state comes back through IWorkspacePanelState.
                reg(global::FracturingFog.Models.WindowRole.HelpCentre,
                    () => s_shell?.ShowHelpPanel());
                reg(global::FracturingFog.Models.WindowRole.ColorGenEditor,
                    () => OpenColorGenEditor());

                // Floating status panel (#499) — flag-backed; the host's
                // SyncStatusPanel shows/creates the window.
                reg(global::FracturingFog.Models.WindowRole.StatusPanel,
                    () => { if (s_shell != null) s_shell.IsStatusPanelVisible = true; });

                // Floating toolbar panel (#514) — flag-backed; SyncToolbarPanel
                // shows/creates the window.
                reg(global::FracturingFog.Models.WindowRole.ToolbarPanel,
                    () => { if (s_shell != null) s_shell.IsToolbarPanelVisible = true; });

                // Fractal Params editor (#504). Toggle-based like LightingFx;
                // Open(role) fronts an already-open window via Find() first, so the
                // command only fires when it is closed (toggle == open).
                reg(global::FracturingFog.Models.WindowRole.FractalParams,
                    () => s_shell?.ShowFractalParamsCommand.Execute().Subscribe());

                // Detached Control Center panels (#494): opener ensures the CC VM
                // exists (even if the Control Center was never shown) then opens the
                // section in its own window via the shared detach service.
                foreach (FracturingFog.UI.Avalonia.ViewModels.ControlCenterSection ccSection in
                         Enum.GetValues(typeof(FracturingFog.UI.Avalonia.ViewModels.ControlCenterSection)))
                {
                    var sectionCopy = ccSection;
                    reg(FracturingFog.UI.Avalonia.Services.ControlCenterDetachService.RoleFor(sectionCopy),
                        () =>
                        {
                            var vm = s_shell?.EnsureControlCenter();
                            if (vm != null)
                                FracturingFog.UI.Avalonia.Services.ControlCenterDetachService.Open(sectionCopy, vm);
                        });
                }
            }

            // Control Center workspace (#433 slice 3): wire its name-prompt +
            // file-picker + delete-confirm delegates to the host dialogs when the
            // VM is first created (UI.Avalonia can't reach AvaloniaDialogs).
            // #2505 — the Remote section's pickers.
            shell.FFClientCreated += (_, remote) =>
            {
                remote.CertificatePathRequested = title =>
                    AvaloniaDialogs.PickOpenFileAsync(title, "Certificate (*.pfx;*.p12)|*.pfx;*.p12|All files (*.*)|*.*");
            };
            shell.ControlCenterCreated += (_, cc) =>
            {
                cc.WorkspaceNamePromptRequested = def =>
                    AvaloniaDialogs.ShowPromptAsync("Save Workspace", "Workspace name:", def);
                cc.WorkspaceImportPathRequested = () =>
                    AvaloniaDialogs.PickOpenFileAsync(
                        "Import Workspace", "JSON (*.json)|*.json|All files (*.*)|*.*");
                cc.WorkspaceExportPathRequested = def =>
                    AvaloniaDialogs.PickSaveFileAsync(
                        "Export Workspace", def, "JSON (*.json)|*.json|All files (*.*)|*.*");
                cc.WorkspaceDeleteConfirmRequested = name =>
                    AvaloniaDialogs.ConfirmAsync("Delete Workspace", $"Delete saved workspace \"{name}\"?");
                // #1615 Explore > Import .kfr.
                cc.KfrImportPathRequested = () =>
                    AvaloniaDialogs.PickOpenFileAsync(
                        "Import Kalles Fraktaler Location", "KF location (*.kfr)|*.kfr|All files (*.*)|*.*");
                // #994 Command Builder — batch output (save) + input .exr (open).
                cc.CommandBuilder.SavePathRequested = def =>
                    AvaloniaDialogs.PickSaveFileAsync(
                        "Batch Output", def,
                        "PNG (*.png)|*.png|MP4 video (*.mp4)|*.mp4|OpenEXR (*.exr)|*.exr|All files (*.*)|*.*");
                cc.CommandBuilder.Tools.FolderRequested = () => AvaloniaDialogs.PickFolderAsync("Report Folder");   // #1210
                cc.CommandBuilder.OpenPathRequested = hint =>
                    hint.EndsWith(".kfr", StringComparison.OrdinalIgnoreCase)   // #1615
                        ? AvaloniaDialogs.PickOpenFileAsync(
                            "Kalles Fraktaler Location", "KF location (*.kfr)|*.kfr|All files (*.*)|*.*")
                        : AvaloniaDialogs.PickOpenFileAsync(
                            "Input OpenEXR", "OpenEXR (*.exr)|*.exr|All files (*.*)|*.*");
                // #995 — saved names for the Command panel's library pickers.
                // Read-only views of the in-memory libraries (loaded at startup);
                // the remote stores are read from disk without creating them.
                cc.CommandBuilder.NamesProvider = CommandBuilderNames;
                // #999 — save the command as a script for the chosen shell.
                cc.CommandBuilder.ScriptPathRequested = (name, shell) =>
                    AvaloniaDialogs.PickSaveFileAsync("Save Batch Script", name, shell switch
                    {
                        global::FracturingFog.Cli.CommandShell.PowerShell => "PowerShell script (*.ps1)|*.ps1|All files (*.*)|*.*",
                        global::FracturingFog.Cli.CommandShell.Cmd        => "Command script (*.cmd)|*.cmd|All files (*.*)|*.*",
                        _                                                  => "Shell script (*.sh)|*.sh|All files (*.*)|*.*",
                    });
                // #997 — live per-family settings (Julia constant, 3D camera, …)
                // as --param pairs, via the same snapshot a saved region uses.
                // #1313 — plus a User Bulb's dialog lighting (not region-owned, so not in the snapshot).
                cc.FamilyParamsSerializer = (type, fp) =>
                    global::FracturingFog.Models.RegionFractalParams.CommandKeyValues(type, fp);
                shell.FamilyParamsSerializer = (type, fp) =>   // #1996 — send a pixel's path to Math Plane 3D
                    global::FracturingFog.Models.RegionFractalParams.Snapshot(type, fp)?.ToKeyValues()
                    ?? (IReadOnlyList<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>();
                // #1305 — fractal QR code export (Capture > QR Code).
                cc.QrCode.Preflight = global::FracturingFog.Imaging.Qr.QrExport.Preflight;
                cc.QrCode.ExportRequested = (opt, size) => ExportQrCodeAsync(shell, opt, size);
                cc.QrCode.SearchRequested = (opt, size) => SearchQrViewAsync(shell, opt, size);
                cc.QrCode.MeshExportRequested = (opt, size) => ExportQrMeshAsync(shell, opt, size);
                cc.QrCode.HooksAttached();
            };

            // #1718 — Math Plane 3D mesh export (Control Center > Math Plane 3D > Export).
            shell.MathPlane3D.MeshExportRequested = () => ExportMathPlane3DMeshAsync(shell);

            // #493 — a region jump mutates FractalParameters in place; refresh any
            // open param-editor windows so Relief 3D / Lighting & FX / Fractal
            // Params reflect the region's saved settings instead of stale values.
            shell.RegionApplied += (_, _) =>
            {
                RefreshOpenParamEditor(s_paramsWin);
                RefreshOpenParamEditor(s_relief3DWin);
                RefreshOpenParamEditor(
                    FracturingFog.UI.Avalonia.Services.WindowService.Find(
                        global::FracturingFog.Models.WindowRole.LightingFx));
            };

            // ── Standalone Big Buttons (kid mode) ────────────────────────────
            //
            // Large, resizable dialog with three oversized buttons (Color /
            // Place / Show) for young explorers. Launched from the Control Center
            // View section (which auto-closes on launch). Bound to a
            // BigButtonsViewModel over the shell so every press drives the same
            // machinery the grown-up UI uses. Re-focus if already open.
            shell.BigButtonsRequested += (_, _) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (s_bigButtonsWin is { IsVisible: true })
                    {
                        s_bigButtonsWin.Activate();
                        return;
                    }

                    var win = new PanelHostWindow(
                        new BigButtonsView(),
                        new PanelHostOptions(
                            "Big Buttons",
                            Width: 560, Height: 720, MinWidth: 360, MinHeight: 420,
                            SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true,
                            StartupLocation: WindowStartupLocation.CenterOwner,
                            Background: new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28))))
                    {
                        DataContext = new BigButtonsViewModel(shell),
                    };
                    win.Closed += (_, _) =>
                    {
                        (win.DataContext as BigButtonsViewModel)?.Dispose();
                        s_bigButtonsWin = null;
                    };
                    s_bigButtonsWin = win;

                    var owner = AvaloniaDialogs.ActiveMainWindow;
                    if (owner != null)
                    {
                        // Match Span-mode Topmost so the panel floats above the
                        // borderless fullscreen render window instead of behind it.
                        win.Topmost = owner.Topmost;
                        ShowEditor(win);
                    }
                    else win.Show();
                });
            };

            // Asset Manager (Sub-goal A / A2) — the shell routes the three
            // source-editor asset types here because their editor windows are
            // host-owned and edit live params. Open the matching editor, then
            // select the saved entry so the picked asset loads into it.
            shell.AssetHostEditorRequested += (_, e) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (s_renderHost == null) return;
                    var p = s_renderHost.ViewState.FractalParameters;
                    switch (e.Kind)
                    {
                        case global::FracturingFog.Abstractions.Assets.AssetKind.UserEquation:
                            OpenUserEquationEditor(p);
                            if (s_userEqWin?.DataContext is UserEquationViewModel ueVm)
                                ueVm.SelectedSavedName = e.Name;
                            break;
                        case global::FracturingFog.Abstractions.Assets.AssetKind.SandboxEquation:
                            OpenSandboxEditor(p);
                            if (s_sandboxWin?.DataContext is SandboxViewModel sbVm)
                                sbVm.SelectedSavedName = e.Name;
                            break;
                        case global::FracturingFog.Abstractions.Assets.AssetKind.UserBulb:
                            OpenUserBulbEditor(p);
                            if (s_userBulbWin?.DataContext is UserBulbViewModel ubVm)
                                ubVm.SelectedSavedName = e.Name;
                            break;
                    }
                });
            };

            // Asset Manager bulk export (A3) — the VM assembled the zip in
            // memory; the host owns the save picker + file write.
            shell.AssetBundleExportRequested += (_, e) =>
            {
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        string? path = await AvaloniaDialogs.PickSaveFileAsync(
                            "Export Asset Bundle",
                            e.SuggestedName,
                            "Zip archive (*.zip)|*.zip|All files (*.*)|*");
                        if (string.IsNullOrEmpty(path)) return;

                        await System.IO.File.WriteAllBytesAsync(path, e.ZipBytes);
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Export Asset Bundle",
                            $"Exported {e.Count} asset{(e.Count == 1 ? "" : "s")} to:\n{path}",
                            expectsConfirmation: false);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[AvaloniaShellBootstrap] Asset bundle export failed: {ex.Message}");
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Export Asset Bundle",
                            "Export failed:\n" + ex.Message,
                            expectsConfirmation: false);
                    }
                });
            };

            // #1694 — Math Plane My scenes import / export: the host supplies the file
            // pickers; the section VM reads / writes through MathPlaneSceneStore.
            const string mathPlaneScenesFilter = "Math Plane scenes (*.json)|*.json|All files (*.*)|*";
            shell.MathPlane.PickSaveFile = (title, suggested) =>
                AvaloniaDialogs.PickSaveFileAsync(title, suggested, mathPlaneScenesFilter);
            shell.MathPlane.PickOpenFile = title =>
                AvaloniaDialogs.PickOpenFileAsync(title, mathPlaneScenesFilter);
            // #2088 — the same for Math Plane 3D's My scenes (MathPlane3DSceneStore).
            const string mathPlane3DScenesFilter = "Math Plane 3D scenes (*.json)|*.json|All files (*.*)|*";
            shell.MathPlane3D.PickSaveFile = (title, suggested) =>
                AvaloniaDialogs.PickSaveFileAsync(title, suggested, mathPlane3DScenesFilter);
            shell.MathPlane3D.PickOpenFile = title =>
                AvaloniaDialogs.PickOpenFileAsync(title, mathPlane3DScenesFilter);

            // Asset Manager bulk import (A3 import) — the host owns the open
            // picker + overwrite prompt + file read; the VM owns the zip parse and
            // per-source routing (shell.ImportAssetBundle forwards to it).
            shell.AssetBundleImportRequested += (_, __) =>
            {
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        string? path = await AvaloniaDialogs.PickOpenFileAsync(
                            "Import Asset Bundle",
                            "Zip archive (*.zip)|*.zip|All files (*.*)|*");
                        if (string.IsNullOrEmpty(path)) return;

                        // Ask once, up front, how same-name collisions resolve.
                        var choice = await AvaloniaDialogs.ShowMessageAsync(
                            "Import Asset Bundle",
                            "Overwrite assets that already exist?\n\n" +
                            "Yes — replace matching saved assets with the bundle's.\n" +
                            "No — keep your existing assets and skip those names.",
                            expectsConfirmation: true);
                        bool overwrite = choice == AvaloniaDialogs.MessageResult.Yes;

                        byte[] bytes = await System.IO.File.ReadAllBytesAsync(path);
                        var summary = shell.ImportAssetBundle(bytes, overwrite);

                        await AvaloniaDialogs.ShowMessageAsync(
                            "Import Asset Bundle", summary.Describe(), expectsConfirmation: false);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[AvaloniaShellBootstrap] Asset bundle import failed: {ex.Message}");
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Import Asset Bundle",
                            "Import failed:\n" + ex.Message,
                            expectsConfirmation: false);
                    }
                });
            };

            // #531 — asset bundle .zip(s) dropped on the render window. Same shape
            // as the bundle import above (one overwrite prompt, then import), but
            // the file(s) come from the drop payload instead of a picker.
            // #2072: Params form footer / paste / reset read and write the region
            // snapshot (Engine), the same keys the batch CLI's --param takes.
            FractalParamsViewModel.FamilyParamsSerializer = (type, fp) =>
                global::FracturingFog.Models.RegionFractalParams.Snapshot(type, fp)?.ToKeyValues()
                ?? (IReadOnlyList<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>();
            FractalParamsViewModel.FamilyParamsApplier = (type, fp, pairs) =>
            {
                var rp = global::FracturingFog.Models.RegionFractalParams.FromKeyValues(pairs, type, out var err);
                if (rp == null) return err ?? "Nothing to apply.";
                rp.ApplyTo(fp);
                return null;
            };
            FractalParamsViewModel.FamilyParamsResetter =
                global::FracturingFog.Models.RegionFractalParams.ResetFamilyToDefaults;
            // #2074: the physics forms' pictures use the engine's own geometry.
            FractalParamsViewModel.LagrangePointsProvider = global::FracturingFog.Scattering.ThreeBodySystem.LagrangePoints;
            FractalParamsViewModel.ThreeBodyOmegaProvider = global::FracturingFog.Scattering.ThreeBodySystem.Omega;
            FractalParamsViewModel.TalbotProfileProvider = global::FracturingFog.TalbotCarpetCalculator.ProfileSamples;
            // #2075: the Generative preset gallery renders its thumbnails off-screen;
            // the Billiards Table diagram draws the engine's scene (disks, gates).
            FractalParamsViewModel.PresetThumbnailProvider = (type, fp, w, h) => s_themeService?.RenderParamsThumbnail(type, fp, w, h);
            // #2193 — the camera path editor's Zoom path renders (camera view, plane overview).
            FracturingFog.UI.Avalonia.ViewModels.SceneEditorViewModel.View2DPreviewProvider =
                (type, pose, w, h) => s_themeService?.RenderView2DPose(type, pose, w, h);
            FractalParamsViewModel.BilliardSceneProvider = fp => global::FracturingFog.BilliardRayInspector.Scene(fp,
                s_renderHost?.ActiveAltCalculator?.ColorMap ?? s_renderHost?.ColorMap);
            // #2071: Library hooks — Engine owns "used by" and rename-with-references;
            // .zip bundles dropped on the Library import like the render-window drop.
            FracturingFog.UI.Avalonia.ViewModels.LibraryViewModel.UsedByProvider = (kind, name) =>
                FracturingFog.Assets.AssetLibraryOps.CanBeReferenced(kind)
                    ? FracturingFog.Assets.AssetLibraryOps.UsedBy(kind, name)
                        .Select(r => $"{FracturingFog.UI.Avalonia.ViewModels.LibraryViewModel.StoreName(r.ContainerKind).TrimEnd('s')} “{r.ContainerName}”").ToList()
                    : null;
            FracturingFog.UI.Avalonia.ViewModels.LibraryViewModel.RenameProvider = (src, oldName, newName) =>
                FracturingFog.Assets.AssetLibraryOps.Rename(src, oldName, newName);
            FracturingFog.UI.Avalonia.Services.WindowService.AnimationKey = stop =>   // #1245
            {
                if (stop) shell.StopAnimations(); else shell.ToggleAnimationsPaused();
            };
            FracturingFog.UI.Avalonia.Services.WindowService.CloseProgramKey =   // #2504
                () => shell.FloatingMenu.CloseProgramCommand.Execute().Subscribe();
            FracturingFog.UI.Avalonia.Views.LibraryView.BundlesDropped = paths => shell.RaiseAssetFilesDropped(paths);

            shell.AssetFilesDropped += (_, paths) =>
            {
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        var zips = (paths ?? System.Array.Empty<string>())
                            .Where(p => p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                        && System.IO.File.Exists(p))
                            .ToList();
                        if (zips.Count == 0) return;

                        var choice = await AvaloniaDialogs.ShowMessageAsync(
                            "Import Asset Bundle",
                            $"Import {zips.Count} dropped asset bundle{(zips.Count == 1 ? "" : "s")}?\n\n" +
                            "Overwrite assets that already exist?\n\n" +
                            "Yes — replace matching saved assets with the bundle's.\n" +
                            "No — keep your existing assets and skip those names.",
                            expectsConfirmation: true);
                        bool overwrite = choice == AvaloniaDialogs.MessageResult.Yes;

                        var total = new FracturingFog.UI.Avalonia.ViewModels.AssetImportSummary();
                        foreach (var z in zips)
                        {
                            byte[] bytes = await System.IO.File.ReadAllBytesAsync(z);
                            var s = shell.ImportAssetBundle(bytes, overwrite);
                            total.Added += s.Added; total.Replaced += s.Replaced;
                            total.Skipped += s.Skipped; total.Failed += s.Failed;
                            total.Unreadable |= s.Unreadable && s.Total == 0;
                        }

                        await AvaloniaDialogs.ShowMessageAsync(
                            "Import Asset Bundle", total.Describe(), expectsConfirmation: false);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[AvaloniaShellBootstrap] Asset drop import failed: {ex.Message}");
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Import Asset Bundle", "Import failed:\n" + ex.Message, expectsConfirmation: false);
                    }
                });
            };

            // Per-editor JSON import (Scenes / Animations / Watermarks). Same
            // shape as the bundle import above — picker, one up-front overwrite
            // prompt, then the shell routes every entry through the kind's own
            // asset source — but scoped to the editor's single kind.
            shell.AssetJsonImportRequested += (_, args) =>
            {
                Dispatcher.UIThread.Post(async () =>
                {
                    try
                    {
                        string? path = await AvaloniaDialogs.PickOpenFileAsync(
                            args.Title,
                            "JSON File (*.json)|*.json|All files (*.*)|*");
                        if (string.IsNullOrEmpty(path)) return;

                        var choice = await AvaloniaDialogs.ShowMessageAsync(
                            args.Title,
                            "Overwrite assets that already exist?\n\n" +
                            "Yes — replace matching saved assets with the file's.\n" +
                            "No — keep your existing assets and skip those names.",
                            expectsConfirmation: true);
                        bool overwrite = choice == AvaloniaDialogs.MessageResult.Yes;

                        // #1212 — byte-level read so UTF-16 / ANSI files decode correctly.
                        var decode = new FracturingFog.Abstractions.ImportTextReport();
                        byte[] raw = await System.IO.File.ReadAllBytesAsync(path);
                        string json = FracturingFog.Abstractions.ImportedJson.DecodeBytes(raw, decode);
                        var summary = shell.ImportAssetsFromJson(args.Kind, json, overwrite, decode);

                        await AvaloniaDialogs.ShowMessageAsync(
                            args.Title, summary.Describe(), expectsConfirmation: false);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[AvaloniaShellBootstrap] Asset JSON import failed: {ex.Message}");
                        await AvaloniaDialogs.ShowMessageAsync(
                            args.Title, "Import failed:\n" + ex.Message, expectsConfirmation: false);
                    }
                });
            };
        }

        // ── Source-compiled editors (UserEquation / Sandbox / UserBulb) ──────
        //
        // These three fractal types carry a dedicated editor window (source
        // textbox + per-type knobs) rather than the generic FractalParamsView.
        // The VMs are UI-agnostic: they raise CompileRequested / RenderRequested
        // / PromotionChanged plus synchronous prompt callbacks the host fills
        // here. Compile runs through FractalRenderHost's CompileXxx wrappers so
        // the calculator types stay inside the main project. Mirrors legacy
        // MainForm.ShowUserEquationDialog / ShowSandboxDialog / ShowUserBulbDialog.
        //
        // PromotionChanged is intentionally not wired: the Avalonia fractal-type
        // combo is bound to the fixed FractalType enum (MainViewModel.FractalTypes)
        // and does not surface promoted named equations as extra entries the way
        // the legacy WinForms combo did.

        private static void OpenUserEquationEditor(global::FracturingFog.Models.FractalParameters p)
        {
            if (s_renderHost == null) return;
            if (s_userEqWin != null) { s_userEqWin.Activate(); return; }

            var vm = new UserEquationViewModel(p);
            vm.CompileRequested += () =>
            {
                // Reclaim the live Roslyn path. A prior "Compile & Load" installs
                // a _dynamicAltCalculator that permanently overrides the
                // UserEquation slot, so live edits would recompile
                // _userEquationCalculator into a calculator the host no longer
                // selects — the editor looks dead (no render change) until app
                // close. Typing raw C# means the user wants the live path back;
                // drop the hot-load override so this compile is what renders.
                s_renderHost!.SetDynamicAltCalculator(null);
                var (ok, error) = s_renderHost.CompileUserEquation(p.UserEquationSource ?? "return z*z + c;");
                vm.ShowError(error);
                if (ok) s_renderHost.Trigger();
            };
            vm.RenderRequested += () => s_renderHost!.Trigger();
            vm.NamePromptRequested += def => PromptNameAsync("Save Equation", "Enter a name:", def);
            vm.ConfirmDeleteRequested += name => ConfirmYesNoAsync($"Delete saved equation \"{name}\"?", "Delete Equation");
            vm.ConfirmOverwriteRequested += name => ConfirmYesNoAsync(
                $"A saved equation named \"{name}\" already exists.\n\nOverwrite it?",
                "Overwrite Equation");
            vm.OpenFilePromptRequested += () =>
                PickOpenAsync("Import User Equations", "JSON (*.json)|*.json|All files (*.*)|*.*");
            vm.MessageRequested += (title, body, isErr) => ShowInfo(title, body, isErr);
            // #1089 — the Roslyn compile runs off the UI thread (the editor shows
            // "Compiling…"); the calculator is installed back on the UI thread.
            vm.HotLoadRequested += async (eq, baseName, stop) =>
            {
                try
                {
                    var result = await System.Threading.Tasks.Task.Run(() =>
                        FracturingFog.CalculatorGen.CalculatorGenHotLoad.TryCompileAndLoad(eq, baseName, stop));
                    if (!result.Ok) return result.Error;
                    int w = s_renderHost!.Mandelbrot.Width;
                    int h = s_renderHost.Mandelbrot.Height;
                    var calc = (FracturingFog.Interefaces.IFractalCalculator?)
                        Activator.CreateInstance(result.CalculatorType!, w, h);
                    if (calc == null) return "Activator returned null.";
                    s_renderHost.SetDynamicAltCalculator(calc);
                    return null;
                }
                catch (Exception ex)
                {
                    return $"Hot-load failed: {ex.GetType().Name}: {ex.Message}";
                }
            };

            vm.CookbookCentreRequested += (cx, cy, zoom) =>
            {
                if (s_renderHost == null) return;
                s_renderHost.ViewState.CenterX = cx;
                s_renderHost.ViewState.CenterY = cy;
                s_renderHost.ViewState.Zoom = zoom;
                s_renderHost.Trigger();
            };

            // Wave 2.3 — Persist + Hot-Load.
            vm.HotLoadAndPersistRequested += async (eq, baseName, stop) =>
            {
                try
                {
                    var result = await System.Threading.Tasks.Task.Run(() =>
                        FracturingFog.CalculatorGen.CalculatorGenHotLoad.PersistAndLoad(eq, baseName, stop));
                    if (!result.Ok) return (result.Error, result.SourcePath);
                    int w = s_renderHost!.Mandelbrot.Width;
                    int h = s_renderHost.Mandelbrot.Height;
                    var calc = (FracturingFog.Interefaces.IFractalCalculator?)
                        Activator.CreateInstance(result.CalculatorType!, w, h);
                    if (calc == null) return ("Activator returned null.", result.SourcePath);
                    s_renderHost.SetDynamicAltCalculator(calc);
                    return (null, result.SourcePath);
                }
                catch (Exception ex)
                {
                    return ($"Persist + Hot-load failed: {ex.GetType().Name}: {ex.Message}", (string?)null);
                }
            };

            // #2494: the Examples picker and the Morph panel.
            var tools = new EquationStudioTools(vm,
                async (shot, w, h, ct) =>
                    await Task.Run(() => s_themeService?.RenderEquationThumbnail(shot.Parameters, shot.CenterX, shot.CenterY, shot.Zoom, w, h, ct), ct) is { } px
                        ? FractalParamsViewModel.ToBitmap(px, w, h) : null,
                () => s_renderHost?.ThemeName ?? "", WireEquationMorph)
            {
                CannotShow = () => s_renderHost?.ViewState.FractalType == FractalType.UserEquation
                    ? null : "The live render shows another fractal type. Switch it to User Equation to see t on it.",
            };

            // #2492: the render docks inside the editor when it is wide enough.
            var view = new UserEquationView();
            var win = new PanelHostWindow(
                new global::FracturingFog.UI.Avalonia.Controls.DockedRenderFrame(
                    view, "UserEquation", s_renderHost, s_shell?.Main.Input,
                    () => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow),
                new PanelHostOptions(
                    "Equation Studio",
                    Width: 1280, Height: 860, MinWidth: 380, MinHeight: 480,
                    SizeToContentHeight: false, CompactWidth: PanelHostWindow.CompactPanel, CanResize: true, ShowInTaskbar: true,
                    StartupLocation: WindowStartupLocation.CenterOwner,
                    Background: new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28))))
            {
                DataContext = vm,
            };
            win.Closed += (_, _) => s_userEqWin = null;
            tools.Attach(win, view);
            s_userEqWin = win;
            FracturingFog.UI.Avalonia.Services.WindowService.RegisterWindow(
                global::FracturingFog.Models.WindowRole.UserEquation, win);

            ShowEditor(win);
            vm.TriggerCompile();
        }

        /// <summary>#2494 — draws, writes and copies for a new Morph panel. Its frames are drawn off screen from the live
        /// view, so the live render stays free.</summary>
        private static void WireEquationMorph(EquationMorphViewModel morph)
        {
            if (s_renderHost is not { } host) return;

            // The live view with parameters of its own; no edit reaches the frames any more.
            PosterRequest Template(int w, int h)
            {
                var req = host.CreatePosterRequest(w, h, rotate: false, string.Empty, FracturingFog.Imaging.ImageFileFormat.Png);
                return req with { FractalParameters = (req.FractalParameters ?? new global::FracturingFog.Models.FractalParameters()).Clone() };
            }

            morph.Draw = async (source, ct) =>
            {
                int fullW = Math.Max(1, host.Mandelbrot.Width), fullH = Math.Max(1, host.Mandelbrot.Height);
                const int w = 200;
                int h = Math.Clamp((int)Math.Round((double)w * fullH / fullW), 40, 400);
                var req = EquationMorphVideo.Frame(Template(w, h), source);
                try
                {
                    int gotW = 0, gotH = 0;
                    var px = await Task.Run(() => PosterRenderer.RenderDisplayPixels(req, ct, out gotW, out gotH), ct);
                    return ct.IsCancellationRequested ? null : FractalParamsViewModel.ToBitmap(px, gotW, gotH);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] morph preview failed: {ex.Message}");
                    return null;
                }
            };

            // The strip follows the live view.
            string View()
            {
                var v = host.ViewState;
                var fp = v.FractalParameters;
                return FormattableString.Invariant($"{v.CenterX:R} {v.CenterY:R} {v.ZoomLog10:R} {host.ThemeName} {host.Mandelbrot.MaxIterations} {host.Mandelbrot.Width} {host.Mandelbrot.Height} {fp?.EscapeRadius} {fp?.UserEquationSeed} {fp?.UserEquationBailoutCondition} {fp?.UserEquationBailoutReplacesModulus} {fp?.UserEquationSmoothing} {fp?.UserEquationColorInterior}");
            }
            string drawn = View();
            morph.LiveViewMayHaveChanged = () =>
            {
                if (View() is var now && now == drawn) return;
                drawn = now;
                morph.RefreshStrip();
            };
            EventHandler<RenderFrameInfo> onFrame = (_, _) => Dispatcher.UIThread.Post(() => morph.LiveViewMayHaveChanged?.Invoke());
            host.FrameCompleted += onFrame;
            morph.HasClosed += () => host.FrameCompleted -= onFrame;

            morph.Browse = () => AvaloniaDialogs.PickFolderAsync("Choose the folder of the morph");
            morph.Export = async (what, progress, stop, abandon) =>
            {
                // Video wants even sizes.
                var template = Template(Math.Max(2, host.Mandelbrot.Width & ~1), Math.Max(2, host.Mandelbrot.Height & ~1));
                var output = what.Profile.ToExportOptions();
                string path = System.IO.Path.Combine(what.Folder, $"FracturingFog_Morph_{DateTime.Now:yyyyMMdd_HHmmss}");
                if (output.Format != FracturingFog.Render.LiveRecordingFormat.PngSequence) path += "." + LiveRecordingEncoder.ExtensionFor(output.Format);
                var done = await EquationMorphVideo.RunAsync(new EquationMorphJob(template, what.A, what.B, what.Frames, output, path),
                    host.VideoWriterFactory, FfmpegEncoder.IsAvailable(),
                    new Progress<int>(n => progress.Report((n, 0))),
                    new Progress<double>(p => progress.Report((what.Frames, Math.Max(p, 0.001)))), stop, abandon);
                if (done.Ok) return (true, $"{(done.Frames < what.Frames ? $"Stopped after {done.Frames} of {what.Frames} frames" : $"{done.Frames} frames")}, written to {path}");
                return (false, done.Kept == null ? done.Log : $"The frames are drawn, but not written: {done.Log} They are in {done.Kept}.");
            };

            morph.CopyCommandLine = (source, t) =>
            {
                if (s_shell is not { } shell) return Task.FromResult("There is no window to copy from.");
                var (command, gaps) = shell.EnsureControlCenter().MorphPictureCommand(host.Mandelbrot.Width, host.Mandelbrot.Height, source, t);
                shell.RequestCopyToClipboard(command);
                return Task.FromResult("Copied. " + string.Join(". ", gaps) + ".");
            };
        }

        private static void OpenSandboxEditor(global::FracturingFog.Models.FractalParameters p)
        {
            if (s_renderHost == null) return;
            if (s_sandboxWin != null) { s_sandboxWin.Activate(); return; }

            var vm = new SandboxViewModel(p);
            vm.CompileRequested += () =>
            {
                var (ok, error) = s_renderHost!.CompileSandbox(p.SandboxSource ?? "z*z + c");
                vm.ShowError(error);
                if (ok) s_renderHost.Trigger();
            };
            vm.RenderRequested += () => s_renderHost!.Trigger();   // #2493 — a setting, not the equation
            vm.NamePromptRequested += def => PromptNameAsync("Save Sandbox Equation", "Enter a name:", def);
            vm.ConfirmDeleteRequested += name => ConfirmYesNoAsync($"Delete saved sandbox equation \"{name}\"?", "Delete");
            vm.ConfirmOverwriteRequested += name => ConfirmYesNoAsync(
                $"A saved sandbox equation named \"{name}\" already exists.\n\nOverwrite it?",
                "Overwrite Sandbox Equation");
            vm.SaveFilePromptRequested += defName =>
                PickSaveAsync("Export Sandbox Equations", "JSON (*.json)|*.json|All files (*.*)|*.*", defName);
            vm.OpenFilePromptRequested += () =>
                PickOpenAsync("Import Sandbox Equations", "JSON (*.json)|*.json|All files (*.*)|*.*");
            vm.MessageRequested += (title, body, isErr) => ShowInfo(title, body, isErr);

            var win = new PanelHostWindow(
                new global::FracturingFog.UI.Avalonia.Controls.DockedRenderFrame(   // #2493
                    new SandboxView(), "Sandbox", s_renderHost, s_shell?.Main.Input,
                    () => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow),
                new PanelHostOptions(
                    "Sandbox Equation",
                    Width: 1080, Height: 700, MinWidth: 380, MinHeight: 400,
                    SizeToContentHeight: false, CompactWidth: PanelHostWindow.CompactPanel, CanResize: true, ShowInTaskbar: true,
                    StartupLocation: WindowStartupLocation.CenterOwner,
                    Background: new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28))))
            {
                DataContext = vm,
            };
            win.Closed += (_, _) => s_sandboxWin = null;
            s_sandboxWin = win;
            FracturingFog.UI.Avalonia.Services.WindowService.RegisterWindow(
                global::FracturingFog.Models.WindowRole.Sandbox, win);

            ShowEditor(win);
            vm.TriggerCompile();
        }

        private static string? FormatAnalyticBadge(global::FracturingFog.Calculators.AnalyticDEKind kind, double power)
            => kind switch
            {
                global::FracturingFog.Calculators.AnalyticDEKind.None        => null,
                global::FracturingFog.Calculators.AnalyticDEKind.Square      => "Analytic engaged · Square",
                global::FracturingFog.Calculators.AnalyticDEKind.PowerN      => $"Analytic engaged · Pow N={power:0.##}",
                global::FracturingFog.Calculators.AnalyticDEKind.MandelbulbN => $"Analytic engaged · Triplex N={power:0.##}",
                global::FracturingFog.Calculators.AnalyticDEKind.QuatPolynomial => $"Exact with DE mode Analytic · Quaternion polynomial, degree {power:0}",
                _                                                           => "Analytic engaged",
            };

        private static void OpenUserBulbEditor(global::FracturingFog.Models.FractalParameters p)
        {
            if (s_renderHost == null) return;
            if (s_userBulbWin != null) { s_userBulbWin.Activate(); return; }

            var vm = new UserBulbViewModel(p);
            void ShowBadge()
            {
                var pat = s_renderHost!.UserBulbAnalyticPattern;
                vm.SetAnalyticBadge(FormatAnalyticBadge(pat.Kind, pat.Power));
            }
            vm.CompileRequested += (_, _) =>
            {
                var (ok, error) = s_renderHost!.CompileUserBulb(p.UserBulbSource ?? string.Empty);
                vm.ShowError(error ?? string.Empty);
                ShowBadge();
                vm.SetErrorSpan(
                    ok ? -1 : s_renderHost.UserBulbLastErrorPosition,
                    ok ? 0  : s_renderHost.UserBulbLastErrorLength,
                    ok ? -1 : s_renderHost.UserBulbLastErrorStep);   // #1102
                if (ok) s_renderHost.Trigger();
            };
            // #2230 — an imported Fragmentarium camera is given for zoom 1 and no pan.
            vm.ViewHomeRequested += (_, _) =>
            {
                if (s_shell == null) return;
                s_shell.RecordNavChange();
                s_shell.Main.ViewState.SetCenter(default);
                s_shell.Main.ViewState.Zoom = 1;
            };
            vm.ParametersReplaced += (_, _) =>
            {
                RefreshOpenParamEditor(s_paramsWin);
                RefreshOpenParamEditor(FracturingFog.UI.Avalonia.Services.WindowService.Find(
                    global::FracturingFog.Models.WindowRole.LightingFx));
            };
            vm.RenderRequested += (_, _) => { ShowBadge(); s_renderHost!.Trigger(); };   // #115 — sliders and Julia mode decide too
            // #535 — validate a candidate primitive source (compiles as a UserBulb
            // Vec3 step). The VM re-issues CompileRequested afterwards to restore the
            // live kernel, so clobbering the compiled state here is harmless.
            vm.PrimitiveValidator = src =>
            {
                var (ok, error) = s_renderHost!.CompileUserBulb(src ?? string.Empty);
                return ok ? null : (error ?? "The equation does not compile.");
            };
            vm.NamePromptRequested += async e => e.Result = await PromptNameAsync(e.Caption, "Enter a name:", e.DefaultValue);
            vm.ConfirmDeleteRequested += async e => e.Result = await ConfirmYesNoAsync(e.Message, "Confirm");
            vm.ConfirmOverwriteRequested += async e => e.Result = await ConfirmYesNoAsync(e.Message, "Overwrite Bulb Equation");
            vm.OpenFilePromptRequested += async e => e.Path = await PickOpenAsync(e.Title, e.Filter);
            vm.SaveFilePromptRequested += async e => e.Path = await PickSaveAsync(e.Title, e.Filter, e.DefaultName);
            vm.MessageRequested += (_, msg) => ShowInfo("UserBulb", msg, false);
            vm.AutoRangeRequested += (_, e) =>
            {
                if (s_renderHost == null) return;
                try
                {
                    var sampler = s_renderHost.MakeUserBulbExportSampler(e.Iterations, e.JacobianH);
                    global::FracturingFog.Export.SampleDistance de = sampler != null
                        ? (x, y, z) => sampler(x, y, z)
                        : (x, y, z) => s_renderHost!.SampleUserBulbDE(x, y, z);
                    e.Result = global::FracturingFog.Export.UserBulbMeshExporter.ProbeBoundingRange(
                        de, s_renderHost.UserBulbCenterX, -s_renderHost.UserBulbCenterY, 0);
                }
                catch
                {
                    e.Result = 0.0; // VM warns on no-surface
                }
            };

            vm.ExportMeshRequested += (_, e) =>
            {
                if (s_renderHost == null) { vm.NotifyExportDone(); return; }
                // Build the snapshot sampler on the UI thread (cheap) so it reads a
                // consistent kernel + params, then run the heavy marching-cubes off
                // the UI thread. Running it inline froze the app on high Grid/SS
                // (the DE field is millions of numerical-Jacobian evals); Task.Run
                // + a busy flag keeps the UI alive and the button disabled.
                var sampler = s_renderHost.MakeUserBulbExportSampler(e.Iterations, e.JacobianH);
                global::FracturingFog.Export.SampleDistance de = sampler != null
                    ? (x, y, z) => sampler(x, y, z)
                    : (x, y, z) => s_renderHost!.SampleUserBulbDE(x, y, z);
                double cx0 = s_renderHost.UserBulbCenterX, cy0 = -s_renderHost.UserBulbCenterY;
                // #275 — the bulb's own colours; off = no colour in the file.
                var colorFn = e.Colour ? s_renderHost.MakeUserBulbExportColor((x, y, z) => de(x, y, z)) : null;
                // #269 busy chip + cancellation. The chip's Cancel button trips the
                // token; ExportMarchingCubes' Parallel.For + cell loop honour it and
                // return without writing, so a long high-Grid/SS export is abortable.
                var cts = new System.Threading.CancellationTokenSource();
                IDisposable? busy = s_shell?.BeginRenderBusy("Exporting mesh…", cts.Cancel);
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        global::FracturingFog.Export.MeshReport? rep = null;
                        int tris = e.MeshingMode == global::FracturingFog.Models.MeshingMode.DualContouring
                            ? global::FracturingFog.Export.UserBulbMeshExporter.ExportDualContouring(
                                e.Path, de, cx0, cy0, 0,
                                e.Range, e.GridN, e.IsoScale, e.IsoAbsolute,
                                capBoundary: e.CapBoundary, repair: e.Repair,
                                sampleColor: colorFn, onReport: r => rep = r,
                                minPieceTriangles: e.MinPieceTriangles, largestPieceOnly: e.LargestPieceOnly, ct: cts.Token)
                            : global::FracturingFog.Export.UserBulbMeshExporter.ExportMarchingCubes(
                                e.Path, de, cx0, cy0, 0,
                                e.Range, e.GridN, e.IsoScale, e.IsoAbsolute, e.SuperSamples, e.CreaseDegrees,
                                capBoundary: e.CapBoundary, repair: e.Repair,
                                sampleColor: colorFn, onReport: r => rep = r,
                                minPieceTriangles: e.MinPieceTriangles, largestPieceOnly: e.LargestPieceOnly, ct: cts.Token);
                        bool cancelled = cts.IsCancellationRequested;
                        Dispatcher.UIThread.Post(() =>
                        {
                            busy?.Dispose();
                            vm.NotifyExportDone();
                            cts.Dispose();
                            if (cancelled)
                                ShowInfo("Mesh export", "Export cancelled.", false);
                            else if (tris == 0)
                                // #113 — a fold/IFS map under the numerical DE crosses
                                // no iso surface. Point the user at the scalar-KIFS knob.
                                ShowInfo("Mesh export",
                                    "Exported 0 triangles — the distance field never crossed the surface. " +
                                    "For fold / IFS maps (Menger, Sierpinski, Mandelbox, kaleidoscopic) set " +
                                    "KIFS Scale to the fold's per-iteration scale (e.g. 3 for Menger), then re-export. " +
                                    "Also check Range encloses the fractal.", true);
                            else
                                ShowInfo("Mesh export",
                                    $"Exported {tris} triangles to {e.Path}\n\n{rep?.PrintReadiness()}", false);
                        });
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            busy?.Dispose();
                            vm.NotifyExportDone();
                            cts.Dispose();
                            ShowInfo("Mesh export error", $"Export failed: {ex.Message}", true);
                        });
                    }
                });
            };

            // ~30 Hz animation pump. The VM advances t and raises RenderRequested
            // only when no frame is in flight; NotifyRenderDone re-opens the gate
            // off the host's AnimationFrameUploaded so timer ticks don't pile up.
            void OnFrameUploaded(object? _, EventArgs __) => vm.NotifyRenderDone();
            s_renderHost.AnimationFrameUploaded += OnFrameUploaded;

            var lastTick = FracturingFog.UI.Avalonia.ViewModels.Animation.AnimationClock.UtcNow;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            timer.Tick += (_, _) =>
            {
                var now = FracturingFog.UI.Avalonia.ViewModels.Animation.AnimationClock.UtcNow;
                if (now == lastTick) return;   // #1245 — paused
                double dt = (now - lastTick).TotalSeconds;
                lastTick = now;
                vm.AnimationTick(dt);
            };
            timer.Start();
            s_userBulbAnimTimer = timer;

            // #2067: the render docks inside the editor when it is wide enough.
            var win = new PanelHostWindow(
                new global::FracturingFog.UI.Avalonia.Controls.DockedRenderFrame(
                    new UserBulbView(), "UserBulb", s_renderHost, s_shell?.Main.Input,
                    () => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow),
                new PanelHostOptions(
                    "User Bulb (3D)",
                    Width: 1280, Height: 940, MinWidth: 380, MinHeight: 480,
                    SizeToContentHeight: false, CompactWidth: PanelHostWindow.CompactPanel, CanResize: true, ShowInTaskbar: true,
                    StartupLocation: WindowStartupLocation.CenterOwner,
                    Background: new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28))))
            {
                DataContext = vm,
            };
            // #2307 — the dialog's lights are the Lighting & FX block's: pick up edits made there.
            win.Activated += (_, _) => vm.RefreshLightingFromParams();
            win.Closed += (_, _) =>
            {
                timer.Stop();
                vm.StopPlaying();   // #1245
                if (s_renderHost != null) s_renderHost.AnimationFrameUploaded -= OnFrameUploaded;
                s_userBulbAnimTimer = null;
                s_userBulbWin = null;
            };
            s_userBulbWin = win;
            FracturingFog.UI.Avalonia.Services.WindowService.RegisterWindow(
                global::FracturingFog.Models.WindowRole.UserBulb, win);

            ShowEditor(win);
            vm.TriggerCompile();
        }

        // ── ColorGen editor ─────────────────────────────────────────────────
        //
        // A colour theme in the ColorGen language (#2498), which goes two ways:
        //   • Apply: the interpreted IColorMap goes into ColorPalette.HotLoadedPalettes
        //     and onto the active calculator, no rebuild.
        //   • Generate: write the rendered C# under
        //     Models/ColorSchemes/Generated/{Name}.cs so it ships with the
        //     next build (and the user keeps a long-lived diffable file).
        // Single-instance window; second click re-focuses the existing one.
        private static void OpenColorGenEditor()
        {
            if (s_renderHost == null) return;
            if (s_colorGenWin != null) { s_colorGenWin.Activate(); return; }

            static bool Taken(string name) => global::FracturingFog.Models.ColorPalette.BuiltIns
                .Concat(global::FracturingFog.Models.ColorPalette.UserPalettes)
                .Any(m => global::FracturingFog.Models.ColorPalette.GetStaticName(m) == name);

            var vm = new ColorGenEditorViewModel
            {
                OtherThemeHas = Taken,
                KnownCategories = global::FracturingFog.Models.ColorPalette.Palettes
                    .Select(global::FracturingFog.Models.ColorPalette.GetStaticCategory).Distinct().ToList(),
                // #1684 — the same options batch builds for a saved theme. #27 Phase 4 — the theme runs on the
                // DSL interpreter: a data object, no compiled assembly.
                SampleTheme = t => FracturingFog.Assets.ColorMapStrip.SampleArgb(
                    global::FracturingFog.Models.InterpretedColorMap.TryCreate(t.Source, ColorGenOptions(t), out _), 96),
                LoadTheme = (t, before) =>
                {
                    try
                    {
                        var map = global::FracturingFog.Models.InterpretedColorMap.TryCreate(t.Source, ColorGenOptions(t), out string? error);
                        if (map == null) return error ?? "The theme failed to parse.";
                        if (before != null)
                        {
                            global::FracturingFog.Models.ColorPalette.RemoveHotLoaded(before);
                            FracturingFog.Cli.SessionColorGenThemes.Remove(before);
                        }
                        global::FracturingFog.Models.ColorPalette.RegisterHotLoaded(map);
                        // #1684 — the Command builder compares this load with the saved library.
                        FracturingFog.Cli.SessionColorGenThemes.Add(map.DisplayName, t.Source, t.TrapShape, t.OutOfBoundsArgb);
                        s_renderHost!.ApplyColorMap(map);
                        s_shell?.RefreshThemeListsFromService();
                        return null;
                    }
                    catch (Exception ex)
                    {
                        return $"The theme did not load: {ex.GetType().Name}: {ex.Message}";
                    }
                },
                WriteClass = t =>
                {
                    try
                    {
                        var gen = FracturingFog.ColorGen.ColorGenApi.Generate(t.Source, t.Name, ColorGenOptions(t));
                        if (!gen.Ok) return (null, gen.Error);
                        string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                            AppContext.BaseDirectory, "..", "..", "..", "Models", "ColorSchemes", "Generated"));
                        System.IO.Directory.CreateDirectory(dir);
                        string path = System.IO.Path.Combine(dir, $"{gen.ClassName}.cs");
                        System.IO.File.WriteAllText(path, gen.Source, new System.Text.UTF8Encoding(false));
                        return (path, null);
                    }
                    catch (Exception ex)
                    {
                        return (null, $"The class was not written: {ex.GetType().Name}: {ex.Message}");
                    }
                },
            };
            vm.ConfirmRequested += question => ConfirmYesNoAsync(question, "ColorGen Editor");
            vm.Renamed += (from, to) =>
            {
                // Where another theme has the old name, a slideshow or a scene means that one.
                if (!Taken(from)) FracturingFog.Assets.AssetLibraryOps.RenameReferences(FracturingFog.Abstractions.Assets.AssetKind.ColorTheme, from, to);
            };

            var win = new PanelHostWindow(
                new global::FracturingFog.UI.Avalonia.Controls.DockedRenderFrame(   // #2498
                    new ColorGenEditorView(), "ColorGen", s_renderHost, s_shell?.Main.Input,
                    () => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow),
                new PanelHostOptions(
                    "ColorGen Editor",
                    Width: 1080, Height: 700, MinWidth: 380, MinHeight: 400,
                    SizeToContentHeight: false, CompactWidth: PanelHostWindow.CompactPanel, CanResize: true, ShowInTaskbar: true,
                    StartupLocation: WindowStartupLocation.CenterOwner,
                    Background: new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28))))
            {
                DataContext = vm,
            };
            win.Closed += (_, _) => s_colorGenWin = null;
            s_colorGenWin = win;
            FracturingFog.UI.Avalonia.Services.WindowService.RegisterWindow(
                global::FracturingFog.Models.WindowRole.ColorGenEditor, win);

            ShowEditor(win);
        }

        private static FracturingFog.ColorGen.GenerateOptions ColorGenOptions(ColorGenTheme t)
            => global::FracturingFog.Models.ColorGenThemeLoader.Options(t.Name, t.Description, t.TrapShape, t.OutOfBoundsArgb, t.Category);

        private static void ShowEditor(Window win) => FracturingFog.UI.Avalonia.Services.WindowService.ShowTool(win);

        // #493 — refresh an open FractalParamsViewModel-backed editor window so it
        // re-reads params mutated underneath it (e.g. after a region jump). No-op
        // when the window is closed/hidden or not a param editor.
        /// <summary>#995 — saved names for a Command-panel library picker. Themes
        /// are listed compatible-first for <paramref name="fractal"/> (all themes
        /// when the fractal comes from a region); regions filter to the fractal
        /// when one is given. Never throws — a missing store yields no names.</summary>
        private static IReadOnlyList<string> CommandBuilderNames(
            global::FracturingFog.Batch.BatchFlagSource source, global::FracturingFog.FractalType? fractal)
        {
            try
            {
                switch (source)
                {
                    case global::FracturingFog.Batch.BatchFlagSource.Region:
                        return global::FracturingFog.Models.FractalRegionLibrary.Instance.All
                            .Where(r => fractal is null || r.FractalType == fractal)
                            .Select(r => r.Name).ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.Theme:
                        if (s_themeService == null) return Array.Empty<string>();
                        return fractal is global::FracturingFog.FractalType f
                            ? s_themeService.EnumerateThemeNames(global::FracturingFog.Models.ThemeSortMode.ByFractalCompat, null, false, f)
                            : s_themeService.EnumerateThemeNames();
                    case global::FracturingFog.Batch.BatchFlagSource.SlideshowConfig:
                        return global::FracturingFog.Models.SlideshowConfigLibrary.Load().Configs.Select(c => c.Name).ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.Scene:
                        return global::FracturingFog.Models.SceneLibrary.Instance.Scenes.Select(sc => sc.Name).ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.RemoteConnection:
                        return global::FracturingFog.Client.ClientConnectionStore.LoadOrCreate().Entries.Select(e => e.Name).ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.RemotePreset:
                        return global::FracturingFog.Client.RenderOptionsStore.LoadOrCreate().Presets.Select(p => p.Name).ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.LSystemPreset:
                        return global::FracturingFog.Models.LSystemPresets.All.Keys.ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.FlamePreset:
                        return global::FracturingFog.Models.FlamePresets.All.Keys.ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.ParamKey:
                        return global::FracturingFog.Models.RegionFractalParams.KeyNames;
                    case global::FracturingFog.Batch.BatchFlagSource.LightingPreset:
                        return global::FracturingFog.Models.LightingFxPresetLibrary.Load().Presets.Select(p => p.Name).ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.Animation:
                        return global::FracturingFog.Models.AnimationLibrary.Instance.Animations.Select(a => a.Name).ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.AudioRecipe:   // #1434
                        return global::FracturingFog.Audio.AudioRecipeLibrary.All().Select(r => r.Name).ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.EnvRecipe:   // #2018
                        return global::FracturingFog.Cli.EnvRecipeLibrary.All().Select(r => r.Name).ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.Watermark:   // #2085
                        return global::FracturingFog.Models.UserWatermarkStore.Instance.EnumerateNames().ToList();
                    case global::FracturingFog.Batch.BatchFlagSource.Equation:   // #1249
                        return fractal switch
                        {
                            global::FracturingFog.FractalType.Sandbox => global::FracturingFog.Models.SandboxEquationStore.Instance.Equations.Select(e => e.Name).ToList(),
                            global::FracturingFog.FractalType.UserBulb => global::FracturingFog.Models.UserBulbStore.Instance.Equations.Select(e => e.Name).ToList(),
                            _ => global::FracturingFog.Models.UserEquationStore.Instance.Equations.Select(e => e.Name).ToList(),
                        };
                }
            }
            catch { }
            return Array.Empty<string>();
        }

        private static void RefreshOpenParamEditor(Window? win)
        {
            // #2072 — pinned Params panels (⋯ ▸ Open as panel) follow region recalls too.
            if (ReferenceEquals(win, s_paramsWin))
                foreach (var w in s_paramsDetach.Keys)
                    if (!ReferenceEquals(w, win)) RefreshOne(w);
            RefreshOne(win);
        }

        private static void RefreshOne(Window? win)
        {
            if (win is { IsVisible: true } &&
                win.DataContext is FracturingFog.UI.Avalonia.ViewModels.FractalParamsViewModel vm)
            {
                // #962 — also stop the dialog's own Julia orbit / sweep (no restore):
                // it would otherwise keep animating the newly recalled region.
                try { vm.OnRegionApplied(); } catch { }
            }
        }

        // ── Region save-default name ─────────────────────────────────────────
        // Spec: prefill the Save-Region prompt with "{FractalType} - " by
        // default. When the current fractal type is UserEquation, Sandbox, or
        // UserBulb AND the active parameters carry a named equation, prefill
        // "{FractalType} - {EquationName} - " instead so the user just appends
        // a region-specific suffix. Promoted (RegisteredFractal) entries
        // already carry the equation name as their toolbar label, so the
        // params-side name is dropped to avoid duplicating it.
        private static string BuildRegionNameDefault(ShellViewModel shell)
        {
            string typeLabel = shell.Main.SelectedFractalEntry?.Label
                ?? shell.Main.SelectedFractalType.ToString();

            string? eqName = null;
            if (shell.Main.SelectedFractalEntry?.Promoted == null && s_renderHost != null)
            {
                var p = s_renderHost.ViewState.FractalParameters;
                eqName = shell.Main.SelectedFractalType switch
                {
                    FractalType.UserEquation => p.UserEquationName,
                    FractalType.Sandbox      => p.SandboxName,
                    FractalType.UserBulb     => p.UserBulbName,
                    _                        => null,
                };
            }

            return !string.IsNullOrWhiteSpace(eqName)
                ? $"{typeLabel} - {eqName} - "
                : $"{typeLabel} - ";
        }

        // ── Async host prompts (#118) ────────────────────────────────────────
        //
        // The source-editor VMs now raise async prompt callbacks
        // (Func<…,Task<…>> / Func<Args,Task>), so the host satisfies them with
        // Avalonia's own async dialog stack — no WinForms, no nested dispatcher
        // frame. These work on every platform (Windows / Linux / macOS); the
        // former WinForms-backed BootstrapHooks.SyncDialogs bridge is retired.

        private static Task<string?> PromptNameAsync(string title, string prompt, string defaultValue)
            => AvaloniaDialogs.ShowPromptAsync(title, prompt, defaultValue);

        private static Task<bool> ConfirmYesNoAsync(string message, string title)
            => AvaloniaDialogs.ConfirmAsync(title, message);

        /// <summary>#2072 — a Params view model over the live ViewState, wired to
        /// re-render, mesh export, the drop-colour eyedropper and the Julia
        /// animation gate. Returns the view model and the action that unhooks it
        /// from the render host (call when its window closes or its form is
        /// swapped for another type's).</summary>
        private static (FractalParamsViewModel Vm, Action Detach) NewParamsViewModel(
            global::FracturingFog.ViewState.FractalViewState vs)
        {
            var vm = new FractalParamsViewModel(
                vs.FractalType,
                vs.FractalParameters,
                ifsPresets: new List<string>(IFSPresets.All.Keys),
                lsystemPresets: new List<string>(LSystemPresets.All.Keys),
                attractorPresets: null,
                attractorDefaults: global::FracturingFog.AttractorCalculator.DefaultParams,
                flamePresets: new List<string>(FlamePresets.All.Keys),
                audioModulation: s_shell?.AudioModulation,
                // #980 — dual-orbit layer theme pickers: themes compatible
                // with the dual-orbit calculator, fetched only on first use.
                layerThemeNames: () => s_themeService?.EnumerateThemeNames(
                    global::FracturingFog.Models.ThemeSortMode.ByFractalCompat, null, false,
                    global::FracturingFog.FractalType.JulibrotPair)
                    ?? (IReadOnlyList<string>)Array.Empty<string>());
            vm.ParamChanged += () => s_renderHost?.Trigger();
            // #1447 — the billiard panel's "Ray paths" button.
            vm.ShowBilliardRayInsetCommand = s_shell?.ToggleBilliardRayInsetCommand;
            // #2161 — "Open as user system": the VM wrote the source as system text; switch the
            // family and keep the view (User Potential / Hamiltonian / System share one pixel map).
            vm.OpenAsUserSystemRequested += () => Dispatcher.UIThread.Post(() =>
            {
                if (s_shell == null || s_renderHost == null) return;
                var vsx = s_renderHost.ViewState;
                double cx = vsx.CenterX, cy = vsx.CenterY, zoom = vsx.Zoom;
                s_shell.Main.SelectedFractalType = global::FracturingFog.FractalType.UserSystemBasins;
                vsx.CenterX = cx; vsx.CenterY = cy; vsx.Zoom = zoom;
                s_renderHost.Trigger();
            });
            // #2255 — the User System panel's system picker opens through the shell (as Library ›
            // Systems › Open); Save stores the live view with the system.
            vm.UserSysOpenRequested += name => Dispatcher.UIThread.Post(() => s_shell?.OpenUserSystem(name));
            // #2256 — "✎ Open Physics Lab" on the form.
            vm.PhysicsLabRequested += () => Dispatcher.UIThread.Post(() => s_shell?.OpenPhysicsLab());
            vm.UserSysViewProvider = () =>
            {
                var vsx = s_renderHost?.ViewState;
                return vsx == null ? (0.0, 0.0, 1.0) : (vsx.CenterX, vsx.CenterY, vsx.Zoom);
            };

            // #135 — drop-colour eyedropper (shared wiring).
            WireDropColorEyedropper(vm);

            // #101 — mesh export for the current DE raymarcher. Sampler
            // builds straight off the live FractalType + params via the
            // shared factory; marching cubes runs off-thread so the pick
            // dialog + UI stay responsive.
            vm.ExportMeshRequested += async () =>
            {
                var vsx = s_renderHost?.ViewState;
                if (vsx == null) return;
                var de = global::FracturingFog.Export.RaymarchMeshSampler.For(
                    vsx.FractalType, vsx.FractalParameters);
                if (de == null)
                {
                    ShowInfo("Mesh export",
                        "This fractal has no distance-estimated surface to export.", true);
                    return;
                }
                string? path = await PickSaveAsync("Export Mesh",
                    "OBJ (*.obj)|*.obj|glTF binary (colour + PBR, *.glb)|*.glb|glTF (*.gltf)|*.gltf|PLY (vertex colour, *.ply)|*.ply|3MF (colour + print units, *.3mf)|*.3mf|STL (*.stl)|*.stl|All files (*.*)|*.*",
                    vsx.FractalType.ToString());
                if (string.IsNullOrEmpty(path)) return;
                double range = global::FracturingFog.Export.RaymarchMeshSampler.SuggestedRange(
                    vsx.FractalType, vsx.FractalParameters);
                var colorFn = MakeMeshColorSource(s_renderHost?.ColorMap, range, de);
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        global::FracturingFog.Export.MeshReport? rep = null;
                        int tris = global::FracturingFog.Export.UserBulbMeshExporter.ExportMarchingCubes(
                            path, de, 0, 0, 0, range, 96, sampleColor: colorFn, onReport: r => rep = r);
                        Dispatcher.UIThread.Post(() =>
                            ShowInfo("Mesh export",
                                $"Exported {tris} triangles to {path}\n\n{rep?.PrintReadiness()}", false));
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.UIThread.Post(() =>
                            ShowInfo("Mesh export error", $"Export failed: {ex.Message}", true));
                    }
                });
            };

            // #138 — export the Oblique 3D heightfield object as a mesh.
            // #147 fix — shared with the standalone Relief 3D window
            // (Relief3DRequested) so the button works from either host;
            // the standalone launcher forgot to wire this event.
            AttachReliefMeshExport(vm);

            // Render-completion gate for the Julia animation. Without
            // this the timer-driven c-orbit fires Trigger every tick
            // and floods the render pipe — the UI thread loses ground
            // until the dialog appears to freeze. Forwarding
            // FrameCompleted lets the VM emit the next render only
            // after the previous one finishes.
            // #2257 — the User System sections' Launch rows show the view's ranges on the two launch axes.
            RenderFrameInfo? lastFrame = null;
            vm.UserSysViewRangeProvider = () =>
            {
                if (lastFrame is not { } f || f.Width <= 0 || f.Height <= 0) return null;
                var (a0, b0) = global::FracturingFog.UserSystemCalculator.PlaneAt(0, f.Height, f.Width, f.Height, f.CenterX, f.CenterY, f.Zoom);
                var (a1, b1) = global::FracturingFog.UserSystemCalculator.PlaneAt(f.Width, 0, f.Width, f.Height, f.CenterX, f.CenterY, f.Zoom);
                return (Math.Min(a0, a1), Math.Max(a0, a1), Math.Min(b0, b1), Math.Max(b0, b1));
            };
            vm.UserSysAnimateRequested += _ => Dispatcher.UIThread.Post(() => s_shell?.ShowAnimationEditor());
            EventHandler<RenderFrameInfo> onFrame = (_, info) =>
            {
                vm.NotifyRenderCompleted();
                if (vm.IsUserSystemFamily)
                {
                    lastFrame = info;
                    Dispatcher.UIThread.Post(vm.RefreshUserSysView);
                }
            };
            var host = s_renderHost!;
            host.FrameCompleted += onFrame;
            vm.OpenAsPanelRequested += (_, _) =>
                Dispatcher.UIThread.Post(() =>
                {
                    if (s_renderHost != null) OpenParamsWindow(s_renderHost.ViewState, pinned: true);
                });
            return (vm, () => { host.FrameCompleted -= onFrame; vm.StopAnimations(); });
        }

        /// <summary>#2072 — open the Params form for the live type. The main Params
        /// window (<paramref name="pinned"/> false) follows the toolbar type; a
        /// pinned panel (⋯ ▸ Open as panel) stays on the type it was opened for.</summary>
        private static PanelHostWindow OpenParamsWindow(
            global::FracturingFog.ViewState.FractalViewState vs, bool pinned)
        {
            var (vm, detach) = NewParamsViewModel(vs);
            vm.IsPinnedPanel = pinned;
            var template = ParamsFormRegistry.TemplateFor(vs.FractalType);
            var win = new PanelHostWindow(
                new FractalParamsView(),
                new PanelHostOptions(
                    vm.FormTitle + (pinned ? " (panel)" : ""),
                    // Each template has its own width (#2072); resizable so the
                    // audio rows' numeric fields keep room for their text (#1431).
                    Width: ParamsFormRegistry.WidthOf(template), MinWidth: 360,
                    SizeToContentHeight: true, CanResize: true, ShowInTaskbar: true,
                    StartupLocation: WindowStartupLocation.CenterOwner,
                    Background: new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28))))
            {
                DataContext = vm,
            };
            // The detach for whichever view model the window shows now (a type
            // change swaps it in place, see SwapParamsForm).
            s_paramsDetach[win] = detach;
            win.Closed += (_, _) =>
            {
                if (s_paramsDetach.Remove(win, out var d)) d();
                if (ReferenceEquals(s_paramsWin, win)) s_paramsWin = null;
            };
            if (!pinned)
                FracturingFog.UI.Avalonia.Services.WindowService.RegisterWindow(
                    global::FracturingFog.Models.WindowRole.FractalParams, win);

            ShowEditor(win);
            return win;
        }

        private static readonly Dictionary<Window, Action> s_paramsDetach = new();

        /// <summary>#2072 — the toolbar type changed while Params is open: give the
        /// same window the new type's view model, so the host swaps the form and
        /// resizes in place instead of closing and reopening.</summary>
        private static void SwapParamsForm(PanelHostWindow win, global::FracturingFog.ViewState.FractalViewState vs)
        {
            if (s_paramsDetach.Remove(win, out var old)) old();
            var (vm, detach) = NewParamsViewModel(vs);
            s_paramsDetach[win] = detach;
            win.DataContext = vm;
            win.Title = vm.FormTitle;
        }

        private static void ShowInfo(string title, string body, bool isError)
        {
            // Fire-and-forget info/error toast — callers don't await it.
            _ = AvaloniaDialogs.ShowMessageAsync(title, body, expectsConfirmation: false);
        }

        // #138 / #147 — export the active Oblique 3D heightfield object as a
        // watertight mesh (OBJ with vertex colour + smooth normals, or binary
        // STL). Pulls the active 2D calculator's height + flat albedo and
        // Per-vertex albedo source for the Marching-Cubes export (roadmap S9.4 MC
        // vertex colour, #391). The screen colour driver is view-dependent (raymarch
        // step count + view depth) so it can't be replayed at a bare surface point;
        // this drives the SAME active palette with a view-INDEPENDENT scalar (radial
        // distance from the object centre, normalised by the export range) plus the
        // vertex normal, so the exported solid carries the theme even though it is
        // not a pixel-exact match of any one camera. Returns null when there is no
        // colour map (mesh then falls back to a flat material / grey).
        // Orbit-trap-aware overload (roadmap S9, #391): when the distance estimator
        // also implements IOrbitTrapEstimator, drive the palette with its
        // view-independent, FRACTAL-MEANINGFUL orbit trap instead of the radial
        // fallback — the exported solid then carries the fractal's structure, not just
        // a radial gradient. Families without a trap fall back to radial.
        private static global::FracturingFog.Export.SampleSurfaceColor? MakeMeshColorSource(
            IColorMap? map, double range,
            global::FracturingFog.Rendering.Lighting.IDistanceEstimator? de)
        {
            if (map == null) return null;
            double inv = 1.0 / Math.Max(1e-9, range);
            var trap = de as global::FracturingFog.Rendering.Lighting.IOrbitTrapEstimator;
            return (x, y, z, nx, ny, nz) =>
            {
                double driver = trap != null
                    ? trap.OrbitTrap(x, y, z)                       // [0,1] fractal-meaningful
                    : Math.Clamp(Math.Sqrt(x * x + y * y + z * z) * inv, 0.0, 1.0); // radial
                float value = (float)driver * 256f;
                // Map returns a packed 0x00RRGGBB / 0xAARRGGBB albedo; force opaque.
                uint c = unchecked((uint)map.Map(value, 0f, 256, (float)nx, (float)ny));
                return c | 0xFF000000u;
            };
        }

        // tessellates a solid matching the on-screen cutout. Shared by the
        // Fractal Params window and the standalone Relief 3D window so the
        // export button works from either host (the standalone launcher used to
        // omit this wiring, leaving the button a dead no-op).
        // #135 — drop-colour eyedropper wiring, shared by every window that hosts
        // a FractalParamsViewModel (Fractal Params, standalone Relief 3D, Lighting
        // & FX). Routes the VM's SampleColorRequested through the same platform
        // colour-sample bridge the colour-theme editor uses. Without this on a
        // given window, the isolation-cull "Pick" button raises an unhandled event
        // and silently no-ops (the Relief 3D regression).
        private static void WireDropColorEyedropper(
            FracturingFog.UI.Avalonia.ViewModels.FractalParamsViewModel vm)
        {
            vm.SampleColorRequested += (_, args) =>
            {
                var bridge = BootstrapHooks.ColorSampleBridge;
                if (bridge == null || bridge.IsActive)
                {
                    args.Completion.TrySetResult(true);
                    return;
                }
                try
                {
                    bridge.Begin(
                        picked =>
                        {
                            args.PickedR = picked.R;
                            args.PickedG = picked.G;
                            args.PickedB = picked.B;
                            args.Completion.TrySetResult(true);
                        },
                        () => args.Completion.TrySetResult(true));
                }
                catch
                {
                    args.Completion.TrySetResult(true);
                }
            };
        }

        private static void AttachReliefMeshExport(
            FracturingFog.UI.Avalonia.ViewModels.FractalParamsViewModel vm)
        {
            // #1026 — "Lock current height" measures the live relief field.
            vm.ReliefHeightMeasurer = () =>
                s_renderHost is { } h && h.TryMeasureReliefHeight(out double b, out double r)
                    ? (b, r) : null;

            vm.ExportReliefMeshRequested += async () =>
            {
                var host2 = s_renderHost;
                if (host2 == null) return;
                if (!host2.TryGetHeightFieldExport(out var alb, out var hgt, out int hw, out int hh))
                {
                    ShowInfo("Relief mesh export",
                        "This fractal has no height field to export. Enable Relief 3D on a supported 2D type first.", true);
                    return;
                }
                var pex = host2.ViewState.FractalParameters.Clone();   // #2390: the settings the height was built with
                string? path = await PickSaveAsync("Export Relief Mesh",
                    "OBJ (*.obj)|*.obj|glTF binary (colour + PBR, *.glb)|*.glb|glTF (*.gltf)|*.gltf|PLY (vertex colour, *.ply)|*.ply|3MF (colour + print units, *.3mf)|*.3mf|STL (*.stl)|*.stl|All files (*.*)|*.*",
                    host2.ViewState.FractalType + "-relief");
                if (string.IsNullOrEmpty(path)) return;
                // Copy the live buffers before handing to the worker (the render
                // thread may overwrite them on the next frame).
                var albCopy = (uint[])alb.Clone();
                var hgtCopy = (float[])hgt.Clone();
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        global::FracturingFog.Export.MeshReport? rep = null;
                        int tris = global::FracturingFog.Export.HeightfieldMeshExporter.Export(
                            albCopy, hgtCopy, hw, hh, pex, path, onReport: r => rep = r);
                        string readiness = tris > 0 && rep != null
                            ? rep.Value.PrintReadiness()
                            : "Nothing to export (height field is flat or fully culled).";
                        string body = tris > 0
                            ? $"Exported {tris} triangles to {path}\n\n{readiness}"
                            : readiness;
                        Dispatcher.UIThread.Post(() =>
                        {
                            vm.ReliefMeshPrintStatus = readiness;   // live status in the expander
                            ShowInfo("Relief mesh export", body, tris == 0);
                        });
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            vm.ReliefMeshPrintStatus = $"Export failed: {ex.Message}";
                            ShowInfo("Relief mesh export error", $"Export failed: {ex.Message}", true);
                        });
                    }
                });
            };
        }

        private static Task<string?> PickOpenAsync(string title, string filter)
            => AvaloniaDialogs.PickOpenFileAsync(title, filter);

        private static Task<string?> PickSaveAsync(string title, string filter, string defaultName)
            => AvaloniaDialogs.PickSaveFileAsync(title, defaultName, filter);

        // ── FFmpeg startup prompt ────────────────────────────────────────────
        //
        // First-launch (or freshly-deleted ffmpeg.exe) prompt: offer the
        // install dialog when the binary is missing AND the user hasn't
        // previously chosen "I'll install manually" or "Continue without
        // video". The dialog itself persists the election to
        // FfmpegPreferences so subsequent launches honour it.
        private static void MaybeShowFfmpegStartupPrompt()
        {
            try
            {
                bool present = FfmpegEncoder.IsAvailable();
                // #951 — a "Continue Without Video" picked while ffmpeg was
                // missing no longer applies once it is installed (bundled with an
                // update, copied in manually, …): clear it so video features match
                // the Setup dialog's "Installed".
                var prefs = FracturingFog.Models.FfmpegPreferences.Instance;
                if (prefs.ReconcileStaleSkip(present))
                {
                    prefs.Save();
                    Console.WriteLine("[AvaloniaShellBootstrap] ffmpeg found — cleared stale 'Continue Without Video' election.");
                }
                if (present) return;
                if (prefs.SuppressStartupPrompt()) return;
                _ = FfmpegSetupDialog.ShowAsync(FracturingFog.UI.Avalonia.Services.WindowService.OwnerWindow);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"[AvaloniaShellBootstrap] FFmpeg startup prompt failed: {ex.Message}");
            }
        }

        // ── AppData location picker ─────────────────────────────────────────

        private static async Task ShowAppDataLocationDialogAsync()
        {
            string current = AppDataPaths.Root;
            string defaultPath = AppDataPaths.DefaultRoot;
            bool isOverridden = !string.Equals(current, defaultPath, StringComparison.OrdinalIgnoreCase);

            string body = isOverridden
                ? $"Current AppData folder:\n{current}\n\n(Default: {defaultPath})\n\nPick a new folder?"
                : $"Current AppData folder:\n{current}\n\nPick a new folder?";

            var pick = await AvaloniaDialogs.ShowMessageAsync(
                "AppData Location",
                body,
                expectsConfirmation: true);
            if (pick != AvaloniaDialogs.MessageResult.Yes) return;

            string? chosen = await AvaloniaDialogs.PickFolderAsync("Choose new AppData folder");
            if (string.IsNullOrWhiteSpace(chosen)) return;

            // Same folder selected — nothing to do.
            if (string.Equals(System.IO.Path.GetFullPath(chosen), System.IO.Path.GetFullPath(current),
                              StringComparison.OrdinalIgnoreCase))
                return;

            var migrate = await AvaloniaDialogs.ShowMessageAsync(
                "Copy Existing Data?",
                $"Copy existing settings from\n{current}\nto\n{chosen}?\n\n(No = leave old files in place; FracturingFog starts fresh in the new folder.)",
                expectsConfirmation: true);
            if (migrate == AvaloniaDialogs.MessageResult.Cancelled) return;

            try
            {
                AppDataPaths.SetRoot(chosen!, migrateFiles: migrate == AvaloniaDialogs.MessageResult.Yes);
            }
            catch (Exception ex)
            {
                await AvaloniaDialogs.ShowMessageAsync(
                    "AppData Location Failed",
                    $"Could not switch AppData folder:\n{ex.Message}",
                    expectsConfirmation: false);
                return;
            }

            await AvaloniaDialogs.ShowMessageAsync(
                "AppData Location Updated",
                $"AppData folder set to:\n{chosen}\n\nRestart FracturingFog so all settings reload from the new location.",
                expectsConfirmation: false);
        }

        // ── Recording save prompts (#945 / #946) ─────────────────────────────

        // Instant recording stopped (#945/#946). Ask-on-stop (default): prompt
        // for format / quality, pick the destination, encode — choices are
        // remembered in the active Output profile (#2081). Ask-on-stop off: save straight
        // to the prefs' folder with the defaults, falling back to the prompt
        // if that export fails. Discard (or a closed prompt) asks for
        // confirmation so a stray click can't lose a take; a failed encode
        // re-opens the prompt with the same frames.
        private static async Task HandleLiveRecordingReadyAsync(FracturingFog.Render.LiveRecordingResult rec)
        {
            // File presence, not IsEnabledForUser: pressing Record is explicit
            // intent to make a video, so a stale startup "Continue Without
            // Video" election (FfmpegUserElection.Skip) must not hide the
            // ffmpeg formats when ffmpeg is actually installed.
            bool ffmpeg = FfmpegEncoder.IsAvailable();
            var prefs = FracturingFog.Models.OutputProfileStore.Current;   // #2081 — the shared Output profile
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            if (!prefs.AskOnStop)
            {
                var opt = prefs.ToExportOptions();
                string folder = prefs.ResolveOutputFolder();
                string outPath = System.IO.Path.Combine(folder,
                    opt.Format == FracturingFog.Render.LiveRecordingFormat.PngSequence
                        ? $"FracturingFog_Recording_{stamp}"
                        : $"FracturingFog_Recording_{stamp}.{LiveRecordingEncoder.ExtensionFor(opt.Format)}");
                try { System.IO.Directory.CreateDirectory(folder); } catch { }
                var (ok, log) = await EncodeLiveRecordingAsync(rec, opt, outPath, ffmpeg);
                if (ok) return;
                await AvaloniaDialogs.ShowMessageAsync("Save Recording",
                    $"Automatic save to {folder} failed — choose how to save it instead.\n\n{log}",
                    expectsConfirmation: false);
            }

            while (true)
            {
                var opt = await AvaloniaDialogs.ShowLiveRecordingExportAsync(rec, ffmpeg, prefs.ToExportOptions());
                if (opt == null)
                {
                    if (await AvaloniaDialogs.ConfirmAsync("Discard Recording",
                            $"Discard the {rec.DurationSeconds:0.0}s recording? This cannot be undone."))
                    {
                        DeleteLiveTemp(rec);
                        SetStatus("Recording discarded.");
                        return;
                    }
                    continue;
                }
                prefs.SetExportOptions(opt);
                FracturingFog.Models.OutputProfileStore.Save();

                string? outPath;
                if (opt.Format == FracturingFog.Render.LiveRecordingFormat.PngSequence)
                {
                    string? dest = await AvaloniaDialogs.PickFolderAsync("Choose a folder for the PNG sequence");
                    outPath = string.IsNullOrEmpty(dest) ? null : System.IO.Path.Combine(dest, $"FracturingFog_Recording_{stamp}");
                }
                else
                {
                    string ext = LiveRecordingEncoder.ExtensionFor(opt.Format);
                    outPath = await AvaloniaDialogs.PickSaveFileAsync(
                        "Save Recording", $"FracturingFog_Recording_{stamp}.{ext}",
                        $"{ext.ToUpperInvariant()} (*.{ext})|*.{ext}");
                }
                if (string.IsNullOrEmpty(outPath)) continue; // back to the prompt

                var (ok, log) = await EncodeLiveRecordingAsync(rec, opt, outPath!, ffmpeg);
                if (ok) return;
                await AvaloniaDialogs.ShowMessageAsync("Save Recording",
                    $"Export failed — the recording is kept; try another format.\n\n{log}",
                    expectsConfirmation: false);
            }
        }

        // Encode with status-bar progress. On success: attach the audio file
        // (AudioSettings File source, #435 — parity with the old zoom MP4
        // recorder) to video containers, delete the temp intermediate and
        // report. On failure the intermediate is kept for another attempt.
        private static async Task<(bool Ok, string Log)> EncodeLiveRecordingAsync(
            FracturingFog.Render.LiveRecordingResult rec,
            FracturingFog.Render.LiveRecordingExportOptions opt,
            string outPath, bool ffmpeg)
        {
            SetStatus("Encoding recording…");
            int lastPct = -1;
            var progress = new Progress<double>(p =>
            {
                int pct = (int)(p * 100);
                if (pct != lastPct) { lastPct = pct; SetStatus($"Encoding recording… {pct}%"); }
            });

            (bool ok, string log) res;
            try
            {
                res = await LiveRecordingEncoder.EncodeAsync(rec, opt, outPath,
                    s_renderHost?.VideoWriterFactory, ffmpegAllowed: ffmpeg, progress: progress);
            }
            catch (Exception ex) { res = (false, ex.Message); }
            if (!res.ok) return res;

            bool muxed = false;
            if (opt.Format is not (FracturingFog.Render.LiveRecordingFormat.Gif
                                or FracturingFog.Render.LiveRecordingFormat.PngSequence))
                muxed = await TryMuxAudioIntoVideoAsync(outPath);
            DeleteLiveTemp(rec);
            SetStatus($"Recording saved{(muxed ? " (with audio)" : "")}: {outPath}");
            return res;
        }

        private static void DeleteLiveTemp(FracturingFog.Render.LiveRecordingResult rec)
        {
            try { if (System.IO.Directory.Exists(rec.Folder)) System.IO.Directory.Delete(rec.Folder, recursive: true); }
            catch { }
        }

        /// <summary>#435 Slice A — after a video / slideshow container is written,
        /// mux the audio FILE (when AudioSettings is enabled with Source == File)
        /// into it so an audio-reactive export actually carries its music. Reuses
        /// <see cref="FfmpegEncoder.MuxAudioAsync"/> (AAC, <c>-shortest</c>) — the
        /// same path the Scene Engine export uses — and syncs for free because the
        /// offline analysis and the mux both start from the file at t=0 at constant
        /// fps. Non-fatal: on any failure the (silent) video is kept. Streamed
        /// sources (loopback / mic) are recorded to a file first (#773). Returns true
        /// when the container was replaced with an audio-muxed copy.</summary>
        private static async Task<bool> TryMuxAudioIntoVideoAsync(string videoPath)
        {
            try
            {
                if (string.IsNullOrEmpty(videoPath) || !System.IO.File.Exists(videoPath)) return false;
                if (!FfmpegEncoder.IsEnabledForUser()) return false;

                var audio = AudioSettingsStore.Load();
                if (audio is not { Enabled: true, Source: AudioSourceKind.File }) return false;
                string? audioPath = audio.FilePath;
                if (string.IsNullOrWhiteSpace(audioPath) || !System.IO.File.Exists(audioPath)) return false;

                SetStatus("Muxing audio into video…");
                string ext = System.IO.Path.GetExtension(videoPath);
                string muxed = videoPath + ".audio" + ext;
                var (ok, log) = await FfmpegEncoder.MuxAudioAsync(videoPath, audioPath!, muxed);
                if (!ok)
                {
                    try { System.IO.File.Delete(muxed); } catch { /* best effort */ }
                    Console.Error.WriteLine("[AvaloniaShellBootstrap] audio mux failed: " + log);
                    return false;
                }
                try
                {
                    System.IO.File.Delete(videoPath);
                    System.IO.File.Move(muxed, videoPath);
                    return true;
                }
                catch (Exception ex)
                {
                    try { System.IO.File.Delete(muxed); } catch { /* best effort */ }
                    Console.Error.WriteLine("[AvaloniaShellBootstrap] audio mux swap failed: " + ex.Message);
                    return false;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[AvaloniaShellBootstrap] audio mux error: " + ex.Message);
                return false;
            }
        }

        // ── MiniMap thumbnail ────────────────────────────────────────────────
        //
        // Renders a 220×180 thumbnail of the active fractal at its
        // MiniMapDefaults framing on a background task, then pushes the
        // resulting Avalonia Bitmap into the ShellViewModel's MiniMap VM.
        // Mandelbrot only for now; other types render a placeholder via the
        // MiniMapViewModel.IsSupported path.
        // #29 — monotonic render token. Each MiniMap render request increments
        // it; a completing background render only publishes its thumbnail if it
        // is still the latest request. Without this, fire-and-forget Task.Run
        // renders raced — a slow prior type finishing after a fast new one
        // overwrote it, so the thumbnail sporadically showed a stale type
        // ("switch back to Mandelbrot doesn't change").
        private static int s_miniMapRenderGen;

        private static void RenderMiniMapAsync(ShellViewModel shell)
        {
            if (shell == null) return;
            int gen = System.Threading.Interlocked.Increment(ref s_miniMapRenderGen);
            // Read the committed combo selection, NOT ViewState.FractalType.
            // This handler is invoked synchronously from the
            // SelectedFractalType PropertyChanged, which RaiseAndSetIfChanged
            // raises BEFORE the setter assigns ViewState.FractalType — so
            // ViewState.FractalType is still the PREVIOUS type at this point
            // (the "minimap lags fractal-type change by one" bug, issue #29).
            // SelectedFractalType is already updated; the other call sites
            // (visibility toggle, ColorMapChanged) have both in sync anyway.
            var type = shell.Main.SelectedFractalType;
            if (!FracturingFog.Models.MiniMapDefaults.IsSupported(type)) return;
            if (s_renderHost == null) return;

            var bounds = FracturingFog.Models.MiniMapDefaults.For(type);
            var map = s_renderHost.Mandelbrot.ColorMap;
            int iters = FracturingFog.Models.MiniMapDefaults.IterationsFor(type);
            const int W = 220, H = 180;
            var fractalParams = shell.Main.ViewState.FractalParameters;

            _ = System.Threading.Tasks.Task.Run(() =>
            {
                uint[]? bgra = null;
                try
                {
                    // Use PosterRenderer's capture-calculator factory so the
                    // thumbnail reflects the active fractal type (Burning Ship,
                    // Julia, etc.) instead of always showing Mandelbrot.
                    var altReq = new FracturingFog.Imaging.PosterRequest
                    {
                        FractalType = type,
                        Width = W,
                        Height = H,
                        CenterX = bounds.CenterX,
                        CenterY = bounds.CenterY,
                        Zoom = bounds.Zoom,
                        MaxIterations = iters,
                        ColorMap = map,
                        Quality = QualityPreset.Standard,
                        FractalParameters = fractalParams ?? new FractalParameters(),
                    };

                    var alt = FracturingFog.Imaging.PosterRenderer.BuildCaptureCalculator(altReq);
                    if (alt != null)
                    {
                        alt.Calculate(System.Threading.CancellationToken.None);
                        bgra = alt.ColorBuffer;
                    }
                    else
                    {
                        // Mandelbrot path.
                        var calc = new MandelbrotCalculator(W, H)
                        {
                            CenterX = bounds.CenterX,
                            CenterY = bounds.CenterY,
                            Zoom = bounds.Zoom,
                            MaxIterations = iters,
                            ColorMap = global::FracturingFog.Interefaces.CategoryThemes.With(map, fractalParams),   // #2267
                            Quality = QualityPreset.Standard,
                            BlaTolerance = fractalParams?.BlaTolerance ?? FracturingFog.FFMath.BlaTable.DefaultEpsilon,   // #1275
                        };
                        calc.Calculate(System.Threading.CancellationToken.None);
                        bgra = calc.ColorBuffer;
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[AvaloniaShellBootstrap] MiniMap render failed: {ex.Message}");
                    return;
                }

                if (bgra == null) return;
                Dispatcher.UIThread.Post(() =>
                {
                    // Stale-render guard: a newer request superseded this one.
                    if (gen != System.Threading.Volatile.Read(ref s_miniMapRenderGen)) return;
                    try
                    {
                        var bmp = BgraToBitmap(bgra, W, H);
                        shell.MiniMap.SetThumbnail(bmp);
                        // Publish the type this thumbnail was rendered for so the
                        // reticle framing (MiniMapDefaults.For(ActiveType)) matches
                        // the bitmap immediately, instead of lagging until the next
                        // main-view FrameCompleted sets ActiveType (#29).
                        shell.MiniMap.ActiveType = type;
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[AvaloniaShellBootstrap] MiniMap upload failed: {ex.Message}");
                    }
                });
            });
        }

        // #2085 — the Poster form (Poster Print + Poster Preview, #511 A / #520, merged).
        // Modeless and single: Poster / Ctrl+Shift+P on an open form brings it forward.
        // The preview renders only on its button, through the same request the export
        // makes (framing mode and turn included), capped at PosterViewModel.PreviewCap.
        private static FracturingFog.UI.Avalonia.Services.PanelHostWindow? s_posterForm;

        private static void ShowPosterForm(ShellViewModel shell)
        {
            if (s_renderHost == null) return;
            if (s_posterForm != null) { s_posterForm.Activate(); return; }

            var services = new PosterFormServices
            {
                ScreenSize = () => s_renderHost?.PosterFrameSize ?? (1920, 1080),
                RenderPreview = (job, ct) => RenderPosterPreviewAsync(shell, job, ct),
                EstimateBytes = job =>
                {
                    var (rw, rh) = job.RenderSize;
                    bool relief = s_renderHost?.ViewState.FractalParameters?.Relief2DEnabled == true;
                    return PosterRenderer.EstimatePeakBytes(rw, rh, relief, job.Rotate);
                },
                AvailableBytes = PosterRenderer.AvailableMemoryBytes,
                WatermarkNames = UserWatermarkStore.Instance.EnumerateNames().ToList(),
                WatermarkDefault = shell.Main.UseCustomWatermark ? shell.Main.SelectedCustomWatermarkName : null,
                EditWatermark = () => Dispatcher.UIThread.Post(() => shell.ShowWatermarkEditor()),
                Render = job => Dispatcher.UIThread.Post(async () => await RenderPosterJobAsync(shell, job)),
                CopyCommand = job => Dispatcher.UIThread.Post(() => shell.OpenPosterCommand(job)),
            };
            var vm = new PosterViewModel(services);
            var view = new FracturingFog.UI.Avalonia.Views.PosterView { DataContext = vm };
            var host = new FracturingFog.UI.Avalonia.Services.PanelHostWindow(view,
                new FracturingFog.UI.Avalonia.Services.PanelHostOptions(
                    "Poster", Width: 1200, MinWidth: 960, Height: 820, MinHeight: 640,
                    SizeToContentHeight: false, CanResize: true, ShowInTaskbar: true,
                    StartupLocation: global::Avalonia.Controls.WindowStartupLocation.CenterOwner,
                    Background: new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0x1C, 0x1C, 0x1C))));
            host.Closed += (_, _) => s_posterForm = null;
            s_posterForm = host;
            WindowService.Show(host, FracturingFog.UI.Avalonia.Services.WindowService.OwnerWindow);
        }

        // Render a (capped) job through the export path and return it as the file
        // will look: the display buffer Save writes (grade, post-FX and the live
        // view's turn, #2223), turned when the job turns. The watermark, QR and math
        // overlay are drawn on save only.
        private static async Task<PosterPreviewPixels?> RenderPosterPreviewAsync(
            ShellViewModel shell, FracturingFog.Imaging.PosterJob job, CancellationToken ct)
        {
            if (s_renderHost == null) return null;
            var (rw, rh) = job.RenderSize;
            var customWm = job.WatermarkName != null ? UserWatermarkStore.Instance.GetByName(job.WatermarkName) : null;
            var req = PosterRenderer.Flattened(s_renderHost.CreatePosterRequest(rw, rh, rotate: job.Rotate, string.Empty,
                FracturingFog.Imaging.ImageFileFormat.Png, customWm, job.Fit), job.Flatten);   // #1283
            var busy = shell.BeginRenderBusy("Rendering poster preview…");
            try
            {
                return await Task.Run(() =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var px = PosterRenderer.RenderPreviewPixels(req, ct, out int w, out int h);
                    return new PosterPreviewPixels(px, w, h, sw.ElapsedMilliseconds);
                }, ct);
            }
            finally { busy.Dispose(); }
        }

        // #2085 — the one Save path: pick a file, check memory, render at full size.
        // Clicking Poster while this runs cancels it (s_posterCts).
        private static async Task RenderPosterJobAsync(ShellViewModel shell, FracturingFog.Imaging.PosterJob job)
        {
            try
            {
                if (s_renderHost == null || s_posterCts != null) return;

                    // The job's Width/Height are the labelled OUTPUT size (e.g.
                    // 24"×36" portrait → 7200×10800 px). PosterRenderer's rotate
                    // contract is "render LANDSCAPE (w×h), rotate 90° CW → portrait
                    // (h×w)", so for a portrait poster we must feed it the
                    // TRANSPOSED (landscape, wide) render dimensions and let the
                    // rotate produce the portrait output. Passing the tall dims
                    // directly (#190) rendered a portrait buffer whose calculator
                    // scale (3.5 / max(W,H)) anchored the view span to the vertical
                    // axis — cropping the sides into a zoomed-in centre — and then
                    // rotated that into a landscape file. Rendering landscape first
                    // keeps the on-screen framing and yields a true portrait file.
                    // #2085: the turn is the form's "Turn the picture 90°".
                    var (renderW, renderH) = job.RenderSize;
                    // Output (post-rotation) is always the labelled Width × Height.
                    int savedW = job.Width;
                    int savedH = job.Height;
                    string ext0 = job.Format is "tiff" or "bmp" ? job.Format : "png";
                    const string png = "PNG image (*.png)|*.png", tif = "TIFF image (*.tiff;*.tif)|*.tiff;*.tif", bmp = "BMP image (*.bmp)|*.bmp";
                    string filter = ext0 switch
                    {
                        "tiff" => tif + "|" + png + "|" + bmp,
                        "bmp" => bmp + "|" + png + "|" + tif,
                        _ => png + "|" + tif + "|" + bmp,
                    };

                    string? path = await AvaloniaDialogs.PickSaveFileAsync(
                        "Save Poster Image",
                        suggestedName: BuildSuggestedFileName(
                            ext0,
                            imageWidth: savedW,
                            imageHeight: savedH,
                            isPoster: true,
                            isPortrait: savedH > savedW),
                        filter: filter);
                    if (string.IsNullOrEmpty(path)) return;

                    string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                    var format = ext switch
                    {
                        ".bmp" => FracturingFog.Imaging.ImageFileFormat.Bmp,
                        ".tif" or ".tiff" => FracturingFog.Imaging.ImageFileFormat.Tiff,
                        _ => FracturingFog.Imaging.ImageFileFormat.Png,
                    };

                    var customWm = job.WatermarkName != null
                        ? UserWatermarkStore.Instance.GetByName(job.WatermarkName)
                        : null;
                    var req = WithRunReport(PosterRenderer.Flattened(s_renderHost.CreatePosterRequest(
                        renderW, renderH, rotate: job.Rotate,
                        path, format, customWm, job.Fit), job.Flatten) with { Dpi = job.Dpi });   // #2085: print size in the file

                    // #189 feature 5 — memory pre-flight. A print-resolution
                    // poster can need gigabytes; warn (and let the user back out)
                    // before a render that would exceed a safe share of RAM, so it
                    // fails a confirmation instead of the process OOM-ing.
                    bool relief = req.FractalParameters?.Relief2DEnabled == true;
                    long estBytes = PosterRenderer.EstimatePeakBytes(renderW, renderH, relief, job.Rotate);
                    long availBytes = PosterRenderer.AvailableMemoryBytes();
                    if (availBytes > 0 && estBytes > 0.85 * availBytes)
                    {
                        var proceed = await AvaloniaDialogs.ShowMessageAsync(
                            "Poster — large render",
                            $"This {savedW:N0} × {savedH:N0} px poster may use about "
                            + $"{estBytes / (1024.0 * 1024.0 * 1024.0):N1} GB of memory, out of "
                            + $"~{availBytes / (1024.0 * 1024.0 * 1024.0):N1} GB available.\n\n"
                            + "Rendering it could exhaust memory and fail. Continue anyway?",
                            expectsConfirmation: true);
                        if (proceed != AvaloniaDialogs.MessageResult.Yes) return;
                    }

                    var cts = new CancellationTokenSource();
                    s_posterCts = cts;
                    shell.FloatingMenu.PosterButtonText = "Cancel Poster";
                    // #189 feature 5 — cap CPU near 90% for the duration of this
                    // heavy offscreen render so it can't peg every core and starve
                    // the UI. Restored in the finally; batch/server renders (which
                    // never set this) still use the whole machine.
                    int prevDop = FracturingFog.Rendering.RenderThrottle.MaxDegreeOfParallelism;
                    FracturingFog.Rendering.RenderThrottle.MaxDegreeOfParallelism =
                        FracturingFog.Rendering.RenderThrottle.Cpu90();
                    var posterBusy = shell.BeginRenderBusy("Rendering poster…", () => { try { cts.Cancel(); } catch { } });
                    try
                    {
                        var result = await Task.Run(() => PosterRenderer.RenderToFile(req, cts.Token));
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Poster Saved",
                            $"Saved {result.SavedWidth}×{result.SavedHeight} px to:\n{path}\n({result.ElapsedMs} ms)" + SaveRunReport(req.RunCapture?.Report, path),
                            expectsConfirmation: false);
                    }
                    catch (OperationCanceledException)
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Poster", "Poster render cancelled.", expectsConfirmation: false);
                    }
                    catch (OutOfMemoryException)
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Poster",
                            "Ran out of memory rendering this poster. Try a smaller size or a lower DPI.",
                            expectsConfirmation: false);
                    }
                    catch (Exception ex)
                    {
                        await AvaloniaDialogs.ShowMessageAsync(
                            "Poster", $"Render failed:\n{ex.Message}", expectsConfirmation: false);
                    }
                    finally
                    {
                        posterBusy.Dispose();
                        FracturingFog.Rendering.RenderThrottle.MaxDegreeOfParallelism = prevDop;
                        s_posterCts = null;
                        cts.Dispose();
                        shell.FloatingMenu.PosterButtonText = "Poster";
                    }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[AvaloniaShellBootstrap] Poster failed: {ex.Message}");
            }
        }

        private static global::Avalonia.Media.Imaging.Bitmap BgraToBitmap(uint[] bgra, int w, int h)
        {
            // WriteableBitmap fully owns its pixel storage — no dangling-
            // pointer risk that arises with the IntPtr Bitmap ctor when the
            // backend defers the copy.
            var bmp = new global::Avalonia.Media.Imaging.WriteableBitmap(
                new global::Avalonia.PixelSize(w, h),
                new global::Avalonia.Vector(96, 96),
                global::Avalonia.Platform.PixelFormat.Bgra8888,
                global::Avalonia.Platform.AlphaFormat.Premul);
            byte[] bytes = new byte[w * h * 4];
            Buffer.BlockCopy(bgra, 0, bytes, 0, bytes.Length);
            using (var fb = bmp.Lock())
            {
                if (fb.RowBytes == w * 4)
                {
                    System.Runtime.InteropServices.Marshal.Copy(bytes, 0, fb.Address, bytes.Length);
                }
                else
                {
                    for (int y = 0; y < h; y++)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(
                            bytes, y * w * 4, fb.Address + y * fb.RowBytes, w * 4);
                    }
                }
            }
            return bmp;
        }

        // ── Span-mode helpers ────────────────────────────────────────────────

        /// <summary>Stretch the window borderless across the union of all
        /// monitor bounds (legacy WinForms parity: Bounds = VirtualScreen).
        /// Saves the prior geometry so <see cref="ExitSpanMode"/> can restore it.</summary>
        private static void EnterSpanMode(Window win)
        {
            if (s_spanning) return;

            var screens = win.Screens;
            if (screens == null || screens.All.Count == 0) return;

            // Capture restore state before mutating anything.
            s_preSpanState = win.WindowState;
            s_preSpanDecorations = win.WindowDecorations;
            s_preSpanPosition = win.Position;
            s_preSpanWidth = double.IsNaN(win.Width) ? win.Bounds.Width : win.Width;
            s_preSpanHeight = double.IsNaN(win.Height) ? win.Bounds.Height : win.Height;
            s_preSpanTopmost = win.Topmost;

            // Union of every screen's pixel bounds.
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (var s in screens.All)
            {
                var b = s.Bounds;
                if (b.X < minX) minX = b.X;
                if (b.Y < minY) minY = b.Y;
                if (b.X + b.Width > maxX) maxX = b.X + b.Width;
                if (b.Y + b.Height > maxY) maxY = b.Y + b.Height;
            }

            // Window.Width/Height are DIPs; screen bounds are physical pixels.
            double scaling = win.RenderScaling;
            if (scaling <= 0) scaling = 1.0;

            win.WindowState = WindowState.Normal;
            win.WindowDecorations = WindowDecorations.None;
            win.Topmost = true;
            win.Position = new PixelPoint(minX, minY);
            win.Width = (maxX - minX) / scaling;
            win.Height = (maxY - minY) / scaling;
            s_spanning = true;
        }

        /// <summary>Restore the window geometry captured by
        /// <see cref="EnterSpanMode"/>.</summary>
        private static void ExitSpanMode(Window win)
        {
            if (!s_spanning) return;
            win.WindowDecorations = s_preSpanDecorations;
            win.Topmost = s_preSpanTopmost;
            win.Position = s_preSpanPosition;
            win.Width = s_preSpanWidth;
            win.Height = s_preSpanHeight;
            win.WindowState = s_preSpanState;
            s_spanning = false;
        }

        // Build the default save-file name for Screenshot / Poster. Format:
        //   {ProgramName}[_{RegionName}][_{ColorThemeName}]_x{CX}_y{CY}_z{Zoom}
        //     _i{Iterations}_{W}x{H}[_wallpaper|_poster[_portrait]].{ext}
        // Spaces and characters invalid on Windows or Linux pathnames are
        // stripped. Region / theme tokens are omitted when empty.
        /// <summary>Strip filesystem-invalid characters (and spaces) from a name
        /// so it can seed a save-dialog filename. Falls back to a generic stem
        /// when nothing usable remains.</summary>
        private static string SanitizeFileStem(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Scene";
            var invalid = System.IO.Path.GetInvalidFileNameChars();
            var sb = new System.Text.StringBuilder(name!.Length);
            foreach (char c in name)
            {
                if (c == ' ') { sb.Append('_'); continue; }
                if (Array.IndexOf(invalid, c) >= 0 || c < 0x20) continue;
                sb.Append(c);
            }
            string s = sb.ToString().Trim('_');
            return s.Length == 0 ? "Scene" : s;
        }

        // Map a chosen save-path extension to an ASCII text-art format (#226).
        // Two variants each share the natural .ans/.txt containers, so distinct
        // extensions (.ansi, .brl) disambiguate the per-character ANSI and
        // braille formats in the save dialog. Unknown → HTML (safe default).
        private static FracturingFog.Imaging.AsciiArtFormat AsciiFormatFromExtension(string path)
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return ext switch
            {
                ".txt"          => FracturingFog.Imaging.AsciiArtFormat.PlainText,
                ".brl"          => FracturingFog.Imaging.AsciiArtFormat.Braille,
                ".ans"          => FracturingFog.Imaging.AsciiArtFormat.AnsiHalfBlock,
                ".ansi"         => FracturingFog.Imaging.AsciiArtFormat.Ansi,
                ".svg"          => FracturingFog.Imaging.AsciiArtFormat.Svg,
                ".html" or ".htm" => FracturingFog.Imaging.AsciiArtFormat.Html,
                _               => FracturingFog.Imaging.AsciiArtFormat.Html,
            };
        }

        // ASCII → MP4 (#230): pull the FX-animated grids from the host, rasterise
        // each on the UI thread (RenderTargetBitmap needs it), then encode via the
        // existing ffmpeg pipeline off-thread so the UI isn't blocked.
        private static async System.Threading.Tasks.Task ExportAsciiMp4Async(
            string path, FracturingFog.Imaging.AsciiFxSettings fx,
            int cols, int frames, double fps, bool rampFromColor)
        {
            if (s_renderHost == null) return;

            var raster = new FracturingFog.UI.Avalonia.Controls.AsciiFrameRasterizer();
            var grids = s_renderHost.RecordAsciiFrames(
                columns: cols, cellAspect: raster.CellAspect, invert: false,
                fineRamp: false, rampFromColor: rampFromColor, fx: fx, frames: frames, fps: fps);
            if (grids == null || grids.Count == 0) return;
            await ExportFramesToMp4Async(path, grids, fps, raster);
        }

        // Rasterise each AsciiFrame (UI thread) then encode via the ffmpeg pipeline
        // off-thread. Shared by the current-frame FX-loop MP4 and the live-record
        // MP4. A fresh rasteriser is made if none is supplied.
        private static async System.Threading.Tasks.Task ExportFramesToMp4Async(
            string path,
            System.Collections.Generic.IReadOnlyList<FracturingFog.Render.AsciiFrame> grids,
            double fps,
            FracturingFog.UI.Avalonia.Controls.AsciiFrameRasterizer? raster = null)
        {
            if (grids == null || grids.Count == 0) return;
            raster ??= new FracturingFog.UI.Avalonia.Controls.AsciiFrameRasterizer();

            var bufs = new System.Collections.Generic.List<uint[]>(grids.Count);
            int w = 0, h = 0;
            foreach (var g in grids)
            {
                var (bgra, gw, gh) = raster.Rasterize(g);
                w = gw; h = gh;
                bufs.Add(bgra);
            }
            if (w < 2 || h < 2) return;

            int encFps = (int)Math.Max(1, Math.Round(fps));
            await System.Threading.Tasks.Task.Run(() =>
            {
                using var vw = new FracturingFog.Imaging.FfmpegVideoWriter(
                    path, w, h, encFps, FracturingFog.FfmpegEncoder.Preset.HighQualityH264Mp4);
                long dt100ns = (long)(1e7 / encFps);
                long ts = 0;
                foreach (var b in bufs) { vw.WriteFrame(b, ts); ts += dt100ns; }
            });
        }

        /// <summary>#1305 — render the current view as a square fractal QR code:
        /// pick a path, run the shared poster pipeline with the QR options attached
        /// (View framing, so a wide window keeps its whole view), and report whether
        /// the saved file decodes. Null = the save dialog was cancelled.</summary>
        private static async Task<FracturingFog.UI.Avalonia.ViewModels.QrExportOutcome?> ExportQrCodeAsync(
            ShellViewModel shell, FracturingFog.Imaging.QrCodeOptions opt, int size)
        {
            if (s_renderHost == null) return null;
            string? path = await AvaloniaDialogs.PickSaveFileAsync(
                "Save QR Code Image",
                suggestedName: BuildSuggestedFileName("png", imageWidth: size, imageHeight: size, suffix: "_qrc"),
                filter: "PNG image (*.png)|*.png|JPEG image (*.jpg;*.jpeg)|*.jpg;*.jpeg|WebP image (*.webp)|*.webp");
            if (string.IsNullOrEmpty(path)) return null;

            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            var format = ext switch
            {
                ".jpg" or ".jpeg" => FracturingFog.Imaging.ImageFileFormat.Jpeg,
                ".webp" => FracturingFog.Imaging.ImageFileFormat.Webp,
                _ => FracturingFog.Imaging.ImageFileFormat.Png,
            };
            var customWm = shell.Main.UseCustomWatermark
                ? UserWatermarkStore.Instance.GetByName(shell.Main.SelectedCustomWatermarkName)
                : null;
            var req = s_renderHost.CreatePosterRequest(
                size, size, rotate: false, path, format, customWm,
                global::FracturingFog.PosterAspectMode.View) with { Qr = opt };

            var busy = shell.BeginRenderBusy("Rendering QR code…");
            FracturingFog.Imaging.PosterResult result;
            try { result = await Task.Run(() => PosterRenderer.RenderToFile(req, CancellationToken.None)); }
            finally { busy.Dispose(); }

            string name = System.IO.Path.GetFileName(path);
            var qr = result.Qr;
            if (qr?.Verify is { } v)
                return new FracturingFog.UI.Avalonia.ViewModels.QrExportOutcome(v.Ok,
                    v.Ok ? $"Saved {name} - {v.Summary} (version {qr.Code.Version}, {qr.Layout.ModulePixels} px/module)."
                         : $"Saved {name}, but it {v.Summary}. Try Steer style, a higher error fix, a shorter text or a larger size.");
            return new FracturingFog.UI.Avalonia.ViewModels.QrExportOutcome(true, $"Saved {name}.");
        }

        /// <summary>#2235 — <paramref name="req"/>, asked for its run report when its picture is one that gets one.</summary>
        private static PosterRequest WithRunReport(PosterRequest req)
            => FracturingFog.Imaging.RunReportBuilder.ByDefault(req.FractalType, req.FractalParameters)
                ? req with { RunCapture = new FracturingFog.Imaging.RunReportCapture() } : req;

        /// <summary>#2235 — write a picture's run report beside it, unless that was turned off in the Reliability panel. Returns the
        /// line that says so, or an empty string.</summary>
        private static string SaveRunReport(FracturingFog.Render.RunReport? run, string picture)
        {
            if (run == null || !FracturingFog.Models.RunReportPrefsStore.Load().SaveBesidePictures) return "";
            string? file = FracturingFog.Imaging.RunReportBuilder.SaveBeside(run, picture, out string? why);
            return file != null ? $"\nRun report: {System.IO.Path.GetFileName(file)}" : $"\nNo run report was written: {why}";
        }

        /// <summary>#1411 — export the QR as a 3D-printable tile from the current view
        /// (same framing as Export QR Image): pick a path, render the display buffer,
        /// build + write the mesh, and report the watertight check and the top-down
        /// scan. Null = the save dialog was cancelled.</summary>
        // #1718 — pick a path and write the Math Plane 3D scene's surfaces through the S9 writers.
        private static async Task<FracturingFog.UI.Avalonia.ViewModels.MathPlane3DMeshOutcome?> ExportMathPlane3DMeshAsync(
            ShellViewModel shell)
        {
            string? path = await AvaloniaDialogs.PickSaveFileAsync(
                "Save Math Plane 3D Mesh",
                suggestedName: BuildSuggestedFileName("glb", suffix: "_mesh"),
                filter: "glTF binary, colour (*.glb)|*.glb|glTF text, colour (*.gltf)|*.gltf|STL, geometry (*.stl)|*.stl");
            if (string.IsNullOrEmpty(path)) return null;
            if (!global::FracturingFog.Export.MathPlane3DMeshExporter.IsSupportedPath(path)) path += ".glb";

            // A copy, so the export reads one consistent scene and map while the view goes on.
            var fp = shell.Main.ViewState.FractalParameters.Clone();
            var busy = shell.BeginRenderBusy("Building the mesh...");
            try
            {
                var result = await Task.Run(() =>
                    global::FracturingFog.Export.MathPlane3DMeshExporter.Export(path, fp, CancellationToken.None));
                return new FracturingFog.UI.Avalonia.ViewModels.MathPlane3DMeshOutcome(true,
                    $"Saved {System.IO.Path.GetFileName(path)}: {result.Summary}.");
            }
            catch (InvalidOperationException ex)
            {
                return new FracturingFog.UI.Avalonia.ViewModels.MathPlane3DMeshOutcome(false, ex.Message);
            }
            finally { busy.Dispose(); }
        }

        private static async Task<FracturingFog.UI.Avalonia.ViewModels.QrExportOutcome?> ExportQrMeshAsync(
            ShellViewModel shell, FracturingFog.Imaging.QrCodeOptions opt, int size)
        {
            if (s_renderHost == null) return null;
            string? path = await AvaloniaDialogs.PickSaveFileAsync(
                "Save QR Tile Mesh",
                suggestedName: BuildSuggestedFileName("stl", imageWidth: size, imageHeight: size, suffix: "_qrc"),
                filter: "STL mesh, geometry (*.stl)|*.stl|3MF, colour + mm (*.3mf)|*.3mf|OBJ, vertex colour (*.obj)|*.obj");
            if (string.IsNullOrEmpty(path)) return null;

            var req = s_renderHost.CreatePosterRequest(
                size, size, rotate: false, string.Empty, FracturingFog.Imaging.ImageFileFormat.Png, null,
                global::FracturingFog.PosterAspectMode.View);
            var busy = shell.BeginRenderBusy("Building QR tile…");
            FracturingFog.Imaging.Qr.QrMeshResult mesh;
            try
            {
                mesh = await Task.Run(() =>
                {
                    var px = PosterRenderer.RenderDisplayPixels(req, CancellationToken.None, out int w, out int h);
                    return FracturingFog.Imaging.Qr.QrMesh.Export(px, w, h, opt, path);
                });
            }
            finally { busy.Dispose(); }

            string name = System.IO.Path.GetFileName(path);
            bool ok = mesh.Report.IsClosedManifold && mesh.Scan.Ok;
            return new FracturingFog.UI.Avalonia.ViewModels.QrExportOutcome(ok,
                ok ? $"Saved {name} - {mesh.Summary}."
                   : $"Saved {name}, but: {mesh.Summary}."
                     + (mesh.Scan.Ok ? "" : " For an STL with terrain, use 3MF / OBJ colour or Terrain 0."));
        }

        /// <summary>#1401 — run the QR view search on the live view at the export
        /// size (same framing as Export) and return the best view + mask.</summary>
        private static async Task<FracturingFog.UI.Avalonia.ViewModels.QrSearchOutcome?> SearchQrViewAsync(
            ShellViewModel shell, FracturingFog.Imaging.QrCodeOptions opt, int size)
        {
            if (s_renderHost == null) return null;
            var req = s_renderHost.CreatePosterRequest(
                size, size, rotate: false, string.Empty, FracturingFog.Imaging.ImageFileFormat.Png, null,
                global::FracturingFog.PosterAspectMode.View) with { TemporalAa = false };   // #1380: many probes
            var busy = shell.BeginRenderBusy("Searching for a matching QR view…");
            FracturingFog.Imaging.Qr.QrSearchResult found;
            try
            {
                found = await Task.Run(() => FracturingFog.Imaging.Qr.QrViewSearch.Run(
                    req, opt, FracturingFog.Imaging.QrSearchOptions.Default with { Seed = Environment.TickCount & 0x7FFFFFFF }));
            }
            finally { busy.Dispose(); }
            return new FracturingFog.UI.Avalonia.ViewModels.QrSearchOutcome(
                found.Best, found.BestScore.Mask, "Found: " + found.Summary + ".");
        }

        private static string BuildSuggestedFileName(
            string defaultExt,
            int? imageWidth = null,
            int? imageHeight = null,
            bool isSpanning = false,
            bool isPoster = false,
            bool isPortrait = false,
            string? suffix = null)
        {
            static string Sanitize(string? s)
            {
                if (string.IsNullOrWhiteSpace(s)) return string.Empty;
                var invalid = System.IO.Path.GetInvalidFileNameChars();
                var sb = new System.Text.StringBuilder(s!.Length);
                foreach (char c in s)
                {
                    if (c == ' ') continue;
                    if (Array.IndexOf(invalid, c) >= 0) continue;
                    if (c == '/' || c == '\\' || c == ':' || c == '*' || c == '?'
                        || c == '"' || c == '<' || c == '>' || c == '|' || c < 0x20) continue;
                    sb.Append(c);
                }
                return sb.ToString();
            }

            static string FmtNum(double v)
                => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    .Replace(".", string.Empty);

            var info = s_lastFrame;
            string program = Sanitize(s_renderHost?.ProgramName);
            if (string.IsNullOrEmpty(program)) program = "FracturingFog";
            string region = Sanitize(s_renderHost?.RegionName);
            string theme  = Sanitize(s_renderHost?.ThemeName);

            double cx   = info?.CenterX    ?? 0d;
            double cy   = info?.CenterY    ?? 0d;
            double zoom = info?.Zoom       ?? 0d;
            int    iter = info?.Iterations ?? 0;
            int    width  = imageWidth  ?? info?.Width  ?? 0;
            int    height = imageHeight ?? info?.Height ?? 0;

            var sb2 = new System.Text.StringBuilder();
            sb2.Append(program);
            if (!string.IsNullOrEmpty(region)) sb2.Append('_').Append(region);
            if (!string.IsNullOrEmpty(theme))  sb2.Append('_').Append(theme);
            sb2.Append("_x").Append(FmtNum(cx));
            sb2.Append("_y").Append(FmtNum(cy));
            sb2.Append("_z").Append(FmtNum(zoom));
            sb2.Append("_i").Append(iter.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb2.Append('_').Append(width).Append('x').Append(height);

            if (isSpanning) sb2.Append("_wallpaper");
            else if (isPoster)
            {
                sb2.Append("_poster");
                if (isPortrait) sb2.Append("_portrait");
            }
            // #1305 — export-kind tag appended verbatim (QR code images: "_qrc").
            if (!string.IsNullOrEmpty(suffix)) sb2.Append(suffix);

            string ext = (defaultExt ?? "png").TrimStart('.');
            if (string.IsNullOrEmpty(ext)) ext = "png";
            sb2.Append('.').Append(ext);
            return sb2.ToString();
        }

        // Convenience helper for the SaveRegion handler — pulls MainViewModel
        // through ShellViewModel so the prompt's "suggested name" can default
        // to the currently-selected theme (a common save pattern).
        private static MainViewModel Main => s_shell!.Main;

        // Status helper — null-conditional can't sit on an assignment LHS, so
        // route status updates through a guarded setter. Callers are already on
        // the UI thread (recording prompts run inside a Dispatcher.Post).
        private static void SetStatus(string text)
        {
            var sh = s_shell;
            if (sh != null) sh.Main.SetStatus(text);
        }

        private static void DescribeRenderer()
        {
            if (s_shell == null) return;
            string what = s_renderer?.RendererDescription ?? "";
            // #1455 — say whether the GPU computes (and why not), off Windows' D3D path.
            if (s_gpuCompute?.Status is { } gpuStatus)
                what = what.Length == 0 ? gpuStatus : $"{what}  ·  {gpuStatus}";
            s_shell.RendererDescription = what;
        }

        // #2439 — the picture is drawn by Avalonia now, or shown by the native window.
        private static void OnPictureSurfaceChanged(object? sender, EventArgs e)
        {
            s_renderHost?.ShowLastPictureAgain();
            DescribeRenderer();
            if (sender is IPictureSurface { DrawsPictures: false } and FracturingFog.UI.Avalonia.Controls.RenderSurfaceView { WhyNative: { } why })
                SetStatus($"The picture is now shown by the native window: {why}.");
        }

        private static void OnSurfaceResized(object? sender, EventArgs e)
        {
            var surf = s_surface;
            var host = s_renderHost;
            if (surf == null || host == null) return;

            int w = Math.Max(1, surf.PixelWidth);
            int h = Math.Max(1, surf.PixelHeight);
            host.DisplayScale = surf.DpiScale;   // #2437
            // #1768 — latest size wins. Each size step used to post its own Resize; while one
            // waited for the frame in flight, the steps behind it queued up and each waited in
            // turn (the UI thread stalled up to ~200 ms a step during a window-edge drag). Now one
            // post is pending at a time, and it applies the newest size.
            System.Threading.Interlocked.Exchange(ref s_pendingResize, ((long)w << 32) | (uint)h);
            if (System.Threading.Interlocked.Exchange(ref s_resizePosted, 1) == 0)
                Dispatcher.UIThread.Post(() => ApplyPendingResize(host));
        }

        private static long s_pendingResize;
        private static int s_resizePosted;

        private static void ApplyPendingResize(FractalRenderHost host)
        {
            System.Threading.Volatile.Write(ref s_resizePosted, 0);   // a size arriving from here on posts again
            long packed = System.Threading.Interlocked.Read(ref s_pendingResize);
            double scale = host.DisplayScale;
            if (packed == s_appliedResize && scale == s_appliedScale)   // a second post raced the first; same size
            {
                // #2467 — or the main window changed while a docked view decides the size: its native
                // window scales the picture, and has to do it again.
                if (s_surface is IPictureSurface { DrawsPictures: false } p && p.OwnPixels != (p.PixelWidth, p.PixelHeight)) host.ShowLastPictureAgain();
                return;
            }
            s_appliedScale = scale;
            s_appliedResize = packed;
            host.Resize((int)(packed >> 32), (int)(uint)packed);
        }

        private static double s_appliedScale;   // UI thread only
        private static long s_appliedResize;   // UI thread only

        public static void Shutdown()
        {
            lock (s_gate)
            {
                try { BootstrapHooks.NativeInputBridge?.Detach(); } catch { /* ignore */ }
                try { s_userBulbAnimTimer?.Stop(); } catch { /* ignore */ }
                s_userBulbAnimTimer = null;
                try { s_userEqWin?.Close(); }   catch { /* ignore */ } s_userEqWin = null;
                try { s_sandboxWin?.Close(); }  catch { /* ignore */ } s_sandboxWin = null;
                try { s_userBulbWin?.Close(); } catch { /* ignore */ } s_userBulbWin = null;
                try { s_audioDriver?.Dispose(); } catch { /* ignore */ }
                s_audioDriver = null;
                // Driver disposes the backend, but null the field for clarity.
                s_audioBackend = null;
                try { s_shell?.Dispose(); } catch { /* ignore */ }
                s_shell = null;
                try { s_renderHost?.Dispose(); } catch { /* renderer disposed via host */ }
                s_renderHost = null;
                s_renderer = null;
                s_input = null;
                s_surface = null;
            }
        }

        // ── AudioCaptureDriver lifecycle ──────────────────────────────────
        //
        // Created lazily on first audio-reactive slideshow. Reconfigure picks
        // up settings edits the user made via the Audio Settings dialog. Stop
        // (not Dispose) so the singleton stays warm across slideshow toggles.
        //
        // Backend selection (Phase X.B / Slice B.4): WindowsNAudioBackend on
        // Windows hosts (WASAPI loopback + mic + file + synth via NAudio),
        // NoopAudioBackend otherwise (file decode + analyzer-only synth).
        // Reflection-loaded so this assembly can stay net10.0-windows-free
        // when the Hosting csproj eventually flips. Today the file lives only
        // in FracturingFogCLD.csproj (net10.0-windows), so the Windows branch
        // is always taken — but write the gate so the cross-platform App
        // bootstrap reuses the same helper.
        private static void EnsureAudioCaptureStarted()
        {
            try
            {
                if (s_audioDriver == null)
                {
                    s_audioBackend = CreateAudioBackend();
                    s_audioDriver = new AudioCaptureDriver(s_audioBackend, AudioSettingsStore.Load());
                    // #2402 — the fractal synth plays the live view (lost with the WinForms shell, #116).
                    var synth = FractalSynth.ForMandelbrot();
                    synth.ViewSource = () => s_renderHost?.ViewState is { } v ? (v.CenterX, v.CenterY, v.Zoom) : (-0.5, 0.0, 1.0);
                    s_audioDriver.Synth = synth;
                    s_audioDriver.RecordingFinished += (_, r) => Dispatcher.UIThread.Post(() =>
                    {
                        SetStatus(FracturingFog.UI.Avalonia.ViewModels.AudioSettingsViewModel.DescribeRecording(r));
                        ReconcileAudioCapture();   // the recording may have been the last thing listening
                    });
                }
                // #277 — only (re)load settings + start when not already running.
                // Reconfiguring a live driver here restarts a File source from the
                // top, so a second consumer turning on would jog the music back to
                // zero. Mid-session edits go through the Audio Settings dialog's
                // explicit reconfigure instead.
                if (!s_audioDriver.IsRunning)
                {
                    s_audioDriver.Reconfigure(AudioSettingsStore.Load());
                    s_audioDriver.Start();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[AvaloniaShellBootstrap] Audio capture start failed: {ex.Message}");
            }
        }

        /// <summary>#2084 — the Fractured Waves form picked another source (or file):
        /// listen to it now. Only the capture fields matter; the saved settings are
        /// put back when the form closes.</summary>
        private static void PreviewAudioCapture(AudioSettings preview)
        {
            try
            {
                if (!s_audioFormDemand) return;
                EnsureAudioCaptureStarted();
                if (s_audioDriver != null && AudioCaptureSettingsChanged(s_audioDriver.Settings, preview))
                    s_audioDriver.Reconfigure(preview);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[AvaloniaShellBootstrap] Audio preview failed: {ex.Message}");
            }
        }

        private static void StopAudioCapture()
        {
            try
            {
                if (s_audioDriver is { IsRunning: true }) s_audioDriver.Stop();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[AvaloniaShellBootstrap] Audio capture stop failed: {ex.Message}");
            }
        }

        /// <summary>Opens the Fractured Waves form (audio-reactive settings) and applies
        /// capture changes afterwards. Shared by the menu entry and the Slideshow form's
        /// "Open Fractured Waves…" hand-off (#2082 — no nested modals).</summary>
        private static async Task OpenFracturedWavesAsync()
        {
            // Build one matrix row per animatable scalar of the current
            // fractal type, bound to the app-scoped manager (in-session).
            var mgr = s_shell?.AudioModulation;
            var rows = mgr?.DescriptorsForCurrentType()
                .Select(d => new FracturingFog.UI.Avalonia.ViewModels.AudioBindingRowViewModel(d, mgr))
                .ToList();
            // #1691 — same as the Fractured Waves rows: turning on the
            // AcidWarpFlow drive turns Morph on (Flow only shows with it).
            foreach (var row in rows ?? new())
                FracturingFog.UI.Avalonia.ViewModels.AudioBindingRowViewModel.TurnMorphOnWithFlow(row, () =>
                {
                    var fp = s_renderHost?.ViewState?.FractalParameters;
                    if (fp == null || fp.AcidWarpMorph) return;
                    fp.AcidWarpMorph = true;
                    RefreshOpenParamEditor(s_paramsWin);
                    s_renderHost?.Trigger();
                });
            // #1434 — recipe presets above the matrix; a recipe's side
            // settings (e.g. Morph) land on the live params and re-render.
            var vsr = s_renderHost?.ViewState;
            var recipes = mgr != null && rows is { Count: > 0 } && vsr != null
                ? new FracturingFog.UI.Avalonia.ViewModels.AudioRecipePickerViewModel(mgr, vsr.FractalType, rows,
                    FracturingFog.UI.Avalonia.ViewModels.AudioRecipePickerViewModel.SettingsOn(vsr.FractalParameters, () =>
                    {
                        RefreshOpenParamEditor(s_paramsWin);
                        s_renderHost?.Trigger();
                    }))
                : null;
            // #2084 — the form is an audio consumer while open, so its live
            // analyzer hears the music (capture used to start only for a
            // slideshow / binding / beat sync, so the analyzer sat idle).
            s_audioFormDemand = true;
            ReconcileAudioCapture();
            try
            {
                await AvaloniaDialogs.ShowAudioSettingsAsync(
                    owner: null, liveSource: s_audioDriver?.BeatSource, bindingRows: rows, audioRecipes: recipes,
                    liveSourceProvider: () => s_audioDriver?.BeatSource,
                    previewCapture: PreviewAudioCapture,
                    isCapturing: () => s_audioDriver is { IsRunning: true },
                    recording: s_audioRecording);
            }
            finally
            {
                s_audioFormDemand = false;
            }
            // #277 — only reconfigure a *running* driver, and only when the
            // capture-relevant settings actually changed. The old code
            // reconfigured unconditionally after every close (incl. Cancel),
            // which restarted a File source from the top even on no-op opens.
            // #2084 — compare against what the driver is running now: the form
            // may have switched it to another source card while open.
            var after = AudioSettingsStore.Load();
            if (s_audioDriver is { IsRunning: true }
                && AudioCaptureSettingsChanged(s_audioDriver.Settings, after))
                s_audioDriver.Reconfigure(after);
            ReconcileAudioCapture();   // stop again unless another consumer needs it
        }

        /// <summary>#277 — true when any audio-reactive consumer currently wants
        /// live capture. Keyed on the consumers' explicit on/off state (not a
        /// reference count) so <see cref="ReconcileAudioCapture"/> is idempotent:
        /// no leaked "warm forever" capture, and no premature stop while another
        /// consumer is still active.</summary>
        private static bool AnyAudioConsumerActive()
            => s_shell != null &&
               (s_shell.AsciiFxAudioReactive
                || s_shell.Main.AudioViewBreathe
                || s_shell.Main.AcidFogAmbientBeatSync
                || (s_shell.AudioModulation?.HasEnabledBindings ?? false)
                || s_shell.SceneAudioActive
                || s_slideshowAudioDemand
                || s_audioFormDemand
                || s_audioDriver is { IsRecording: true }   // #773 — goes on when the form closes
                || s_slideshowFormDemand);

        /// <summary>#277 — start or stop shared audio capture to match current
        /// demand. Idempotent; consumers call it after any toggle on or off.</summary>
        private static void ReconcileAudioCapture()
        {
            if (AnyAudioConsumerActive()) EnsureAudioCaptureStarted();
            else StopAudioCapture();
        }

        /// <summary>#277 — compare the capture-relevant fields of two AudioSettings
        /// so the Audio Settings dialog only reconfigures a live driver on a real
        /// change (source / file / sensitivity / band weights).</summary>
        private static bool AudioCaptureSettingsChanged(AudioSettings a, AudioSettings b)
        {
            if (a is null || b is null) return a is not null || b is not null;
            if (a.Source != b.Source) return true;
            if (!string.Equals(a.FilePath, b.FilePath, StringComparison.Ordinal)) return true;
            if (a.Sensitivity != b.Sensitivity) return true;
            if (a.RouteSynthThroughAnalyzer != b.RouteSynthThroughAnalyzer) return true;
            if (a.PlaySynthOutput != b.PlaySynthOutput) return true;
            if (a.SynthBpm != b.SynthBpm) return true;
            var wa = a.BandWeights;
            var wb = b.BandWeights;
            if (wa is null || wb is null) return !ReferenceEquals(wa, wb);
            if (wa.Length != wb.Length) return true;
            for (int i = 0; i < wa.Length; i++)
                if (wa[i] != wb[i]) return true;
            return false;
        }

        /// <summary>
        /// Backend capability flags for the live driver, or
        /// <see cref="AudioBackendCapabilities.None"/> when the driver hasn't
        /// been constructed yet. AvaloniaDialogs queries this when opening the
        /// Audio Settings dialog so the source picker can grey unsupported
        /// options on Linux / macOS.
        /// </summary>
        public static AudioBackendCapabilities AudioCapabilities
            => s_audioDriver?.Capabilities ?? AudioCapabilityProbe.Detect();

        private static IAudioCaptureBackend CreateAudioBackend()
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    var asm = System.Reflection.Assembly.Load("FracturingFog.Audio.Win");
                    var t = asm.GetType("FracturingFog.Audio.Win.WindowsNAudioBackend");
                    if (t != null && Activator.CreateInstance(t) is IAudioCaptureBackend win)
                        return win;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(
                        $"[AvaloniaShellBootstrap] WindowsNAudioBackend load failed, falling back to noop: {ex.Message}");
                }
            }
            else if (OpenAlRuntime.IsAvailable())
            {
                // #271 (parent #58) — Linux/macOS live audio. OpenAlAudioBackend
                // adds mic everywhere + monitor loopback on Linux; file/synth
                // still work through it. Falls back to noop if construction fails
                // (lib vanished between probe and here, or no capture extension).
                try
                {
                    var oal = new OpenAlAudioBackend();
                    if ((oal.Capabilities & AudioBackendCapabilities.Microphone) != 0)
                        return oal;
                    oal.Dispose(); // capture extension unusable — degrade to noop
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(
                        $"[AvaloniaShellBootstrap] OpenAlAudioBackend load failed, falling back to noop: {ex.Message}");
                }
            }
            return new NoopAudioBackend();
        }
    }
}
