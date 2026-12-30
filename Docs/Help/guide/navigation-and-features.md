---
id: guide/navigation-and-features
title: Navigation and features
aliases: [FeaturesText, Navigation and features]
category: guide/using
contexts: [view.mini-windows#overlays--mini-windows]
related: [User/Avalonia-UserGuide.md, User/Keyboard-Shortcuts.md]
types: []
actions: [control-center]
---

# Navigation and features

## Navigation — Mouse

Wheel zoom, drag to pan, double-click, right-drag highlight-to-zoom, and the 3D camera drags:
[Keyboard Shortcuts → Mouse — 2-D](../../User/Keyboard-Shortcuts.md#mouse--2-d) and [Mouse — 3-D](../../User/Keyboard-Shortcuts.md#mouse--3-d), with a walkthrough
in the [Avalonia user guide → 3. Navigating the Set](../../User/Avalonia-UserGuide.md#3-navigating-the-set).

## Navigation — Keyboard

Every key in one place, the [Keyboard Shortcuts](../../User/Keyboard-Shortcuts.md) page: commands
([Global](../../User/Keyboard-Shortcuts.md#global-any-fractal-any-mode)), [UI scale](../../User/Keyboard-Shortcuts.md#accessibility--ui-scale),
[2-D](../../User/Keyboard-Shortcuts.md#2-d-navigation-mandelbrot-julia-burning-ship-) and [3-D](../../User/Keyboard-Shortcuts.md#3-d-navigation-mandelbulb-user-bulb-3d)
navigation, [focus behaviour](../../User/Keyboard-Shortcuts.md#focus-behavior) and the [slideshow VCR](../../User/Keyboard-Shortcuts.md#slideshow-vcr-mouse-only).

## Toolbar (top of MainWindow)

```text
  Type        Active fractal family. The combo lists 17 built-ins
              plus a "— Registered —" divider followed by every
              promoted User Equation / Sandbox entry.
  Quality     Draft / Standard / High / Ultra / Extreme. Drives
              iteration count, wheel step, and DD / QD promotion
              thresholds. See Quality Presets below.
  Region      Named view bookmarks — built-in tour plus your saved
              regions. Right-click sorts by Default / FractalType.
  Theme       Active color map. Right-click sorts by Default / All /
              per-kind (Cycling / Phong3D / PBR3D / …).
  Grid        Toggle the Cartesian complex-plane overlay.
  Watermark   Toggle the region + theme + program watermark drawn
              into the BGRA buffer (CPU-composited so it survives
              into screenshots).
  Params      Open the per-type parameters dialog (Julia c, Newton
              degree, Phoenix p, IFS preset, etc.).
  Reset       Restore the view to the current fractal's default.
  Edit Theme  Open the modeless Color Theme Editor with the active
              theme loaded.
  Menu        Toggle the Floating Menu.
  Help        Open this Help window.
```

## Floating Menu (M)

The Floating Menu was retired: **M** opens the Control Center, the main menu. See the
[Control Center](control-center.md) page; the old layout is recorded in the
[Avalonia user guide → The Floating Menu layout (retired)](../../User/Avalonia-UserGuide.md#the-floating-menu-layout-retired).

## Coordinate Panel

```text
  CX, CY          Real / imaginary coordinates of the view center.
                  Accepts the pipe-separated DD / QD limb format
                  for high-precision paste-back (e.g.
                  "-0.7548...|1.2e-17|0|0").
  Zoom            Scalar zoom factor. Scientific notation accepted
                  up to ~5e58 (Extreme tier).
  Iterations      Max escape iterations. Minimum 64; no upper cap.
  Lock            Pin iterations across pan / zoom so deep regions
                  do not auto-recompute the iteration scaler.
  Go              Apply the typed values.
  Flip Y          Mirror the view vertically by negating every CY
                  limb (Hi + 3 low limbs) — deep-zoom precision is
                  preserved.
  Copy            Copy CX / CY / Zoom / Iter to the system clipboard.
```

## Post-FX

Brightness, Contrast and Adaptive, the per-slider Lock and the Adaptive Sweep:
[Avalonia user guide → 8. Post-FX](../../User/Avalonia-UserGuide.md#8-post-fx) and [9. Adaptive Sweep](../../User/Avalonia-UserGuide.md#9-adaptive-sweep).

## Color Themes

```text
  Categories  Escape-time, distance estimation, orbit traps,
              binary / argument decomposition, domain coloring,
              field lines, histograms, stripe averages, potentials,
              lemniscates, Phong3D + PBR3D lighting,
              chromostereopsis, post-process, JSON-imported,
              ColorGen DSL.
  Exp / Imp   Export / import individual themes as JSON.
  Delete      Remove a user-imported theme (built-ins protected).
  Reload      Re-scan disk for edited theme JSON files.
  Editor      "Edit Theme…" opens the modeless Color Theme Editor.
              Saving an existing user-theme name prompts to confirm
              overwrite.
```

## Overlays / Mini Windows

```text
  Grid        Cartesian complex-plane overlay (toolbar / menu).
  Mini Map    Inset window of the whole set with a marker for the
              current view. Click to jump.
  Mini Depth  Per-pixel iteration-depth heat-map miniature.
  Watermark   Region + theme + program label, CPU-composited into
              the BGRA buffer so it survives screenshots.
  Status bar  CX / CY / Zoom / Iter / active precision (SP/DD/QD)
              / render time / last operation + a green / grey ●
              Server indicator for the local render server.
```

## Capture

```text
  Image       Single-frame screenshot. Format chosen by file
              extension (.png / .tif / .tiff / .bmp). Honours the
              live brightness / contrast / adaptive sliders.
  Poster      Multi-tile composite render at print resolution.
              Tiles stitched into one large image; suitable for
              wallpaper or printing. Also reachable from the
              Control Center > Remote for remote-host posters.
  Video       Smooth animated zoom from the current view to the
              active region. Lossless H.264 / FFV1 / H.264HQ via
              ffmpeg, or browser-friendly Media Foundation MP4.
              Optional PNG-sequence sidecar.
  Video Slideshow
              Continuous zoom-out → next-region → zoom-in cycle.
```

## Slideshow

```text
  Region cycle    Default 30 s per region (configurable via
                  Slideshow Settings…). Set to 0 to lock the
                  current region.
  Theme cycle     Default 10 s per theme.
  Cross-fade      ~3 s linear blend between outgoing and incoming
                  buffers; falls to ~0.75 × beat when audio-reactive
                  is enabled.
  Fractured Waves Beat counter from system loopback / file / mic /
                  fractal-synth — see the Audio tab.
  VCR transport   ◀◀  ◀  ▮▮  ▶  ▶▶  bar at the bottom of the
                  MainWindow lets you pause, skip backward /
                  forward, or scrub through queued regions.
```

The defaults are now 36 s per region, 12 s per theme and 2 s for a fade, set in the Slideshow form; a region is
held with **Lock Region**. The timings, and what the music changes:
[1. Basic Slideshow](../../User/Slideshow-AudioReactive-Guide.md#1-basic-slideshow) and
[What can follow the music](../../User/Slideshow-AudioReactive-Guide.md#what-can-follow-the-music).

## Multi-Monitor & Window Modes

```text
  Span         Stretch the window across the entire virtual
               desktop. Toolbar + status auto-hide; the Span
               button reads "Back" while active.
  Full Screen  Borderless single-monitor full-screen.
  Mini Mode    Shrink + on-top + borderless companion view.
  On Top       Keep MainWindow above other windows.
```

## Quality Presets

```text
  Tier        Zoom ceiling   Iter range       Wheel step  Precision
  Draft       1e5            64 – 256          1.40       SP only
  Standard    1e13           256 – 2 048       1.20       SP → DD @ 1e12
  High        1e22           512 – 16 384      1.12       SP → DD @ 1e12
  Ultra       5e27           1024 – 65 536     1.08       SP → DD @ 1e12
  Extreme     5e58           2048 – 131 072    1.06       SP → DD → QD

  Iter auto-scales: IterBase + ⌊log10(Zoom) × IterPerDecade⌋,
  clamped to [IterBase, IterMax]. Lock Iterations pins the value.
```

When this formula's count is short for a view (the frame comes out wholly or partly
black where a higher count colours it), the renderer raises it on a small probe and
re-renders (#1267, #1426). A count saved with a region is raised only when the frame
is wholly black; a locked count never is.

## Precision

```text
  Double  (SP)    ~15 digits  — zoom ≤ ~1e13
  Double-Double   ~31 digits  — zoom ≤ ~1e25
  Quad-Double     ~62 digits  — zoom ≤ ~1e50+
  Auto-promotion crosses thresholds based on the active view.
  Perturbation + Series Approximation + BLA accelerate deep zooms;
  the status bar shows the live path label (SP, AVX2, DD, QD, PT,
  BLA, QD-PT).
```

## Persistence

Where every user file lives under `%APPDATA%\FracturingFog\`:
[Avalonia user guide → 17. Persistence](../../User/Avalonia-UserGuide.md#17-persistence).

## See also

- [Avalonia UserGuide](../../User/Avalonia-UserGuide.md)
- [Keyboard Shortcuts](../../User/Keyboard-Shortcuts.md)
