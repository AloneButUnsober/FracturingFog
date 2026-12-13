---
id: guide/navigation-and-features
title: Navigation and features
aliases: [FeaturesText, Navigation and features]
category: guide/using
contexts: [help.features, view.navigation, view.mini-windows#overlays--mini-windows]
related: [User/Avalonia-UserGuide.md, User/Keyboard-Shortcuts.md]
types: []
actions: [control-center]
---

# Navigation and features

## Navigation — Mouse

```text
  Wheel              Zoom in / out anchored at the cursor.
  Left-click drag    Pan. While dragging, the renderer runs a Fast
                     pass; a 300 ms debounce after release fires a
                     full-quality re-render.
  Double-click       Center on the clicked point + zoom in one step.
  Right-click drag   Highlight-to-zoom. Draws a marquee on the canvas;
                     releasing centers the view on the box and snaps
                     zoom so the marquee fills the panel. Mid-drag the
                     status bar shows the live target rectangle.
  Right-click (3D)   In Mandelbulb / User Bulb 3D, drag rotates the
                     camera — X = theta, Y = phi (inverted for natural
                     "tilt up" mapping).
  Middle-drag (3D)   Highlight-to-zoom for 3D fractals. Same marquee as
                     the 2D right-drag, on the middle button so right-
                     drag stays camera rotation. Outline a box, release
                     to recentre + zoom in; Esc cancels before release.
```

## Navigation — Keyboard

```text
  Commands (any fractal)
    M       Open the Control Center (the main menu).
    T       Toggle the Color Theme Editor.
    R       Reset the view to the default for the current fractal.
    V       Save the current view as a named region.
    Esc     Exit borderless multi-monitor Span; stop a running
            slideshow / video zoom; close a modal sub-dialog.

  UI scale (accessibility)
    Ctrl++  Increase the global UI scale one step (Ctrl+= also).
    Ctrl+-  Decrease the global UI scale one step.
    Ctrl+0  Reset the UI scale to 100%.
            Works from any window incl. the render window; the
            fractal surface itself is not scaled, only the UI chrome.

  2-D pan & zoom
    W / S   Zoom in / out (centred).
    A / D   Pan left / right.
    Q / E   Pan up / down.
    Shift   Hold with a pan key for a precise quarter-step.
            Shift+W / Shift+S give quarter-step (fine) zoom.

  3-D (Mandelbulb / User Bulb 3D)
    W / S   Move the camera closer / farther.
            Shift+W / Shift+S = quarter-step (fine) distance.
    A D Q E Pan in screen space.
    Arrows  Orbit the camera (↑↓ = phi, ←→ = theta).
    PgUp / PgDn   Rotate the key-light azimuth.
    Home / End    Rotate the key-light elevation.

  Focus behaviour
    Pan / zoom / camera keys are ignored while a text box (CX, CY,
    Zoom, Iter, equation editor, …) has keyboard focus. Clicking
    the render surface restores focus to the canvas — including
    after a toolbar click — so the canvas accepts keystrokes again
    without further intervention.

  Slideshow capture
    All keys (except Esc) are passed to the slideshow VCR transport
    while the slideshow is running.
```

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

```text
  Sections (top → bottom):

  View row 1     Reset · Span · Image · Poster
  View row 2     Slideshow · Video (toggle) · Close Program
  Toggles        Status · Grid + Resolution combo
  Region Nav     Region combo + Save · Delete · Exp… · Imp… +
                 CX / CY / Quality / Zoom / Iter textboxes + Lock
                 Iterations checkbox + Go · Flip Y · Copy buttons
  Color Themes   Theme combo + Exp… · Imp… · Delete · Reload +
                 Edit Theme…
  Post-FX        Brightness · Contrast · Adaptive sliders with
                 per-slider Lock checkbox + Sweep button +
                 sweep-duration NumericUpDown (seconds)
  Slideshow      Slideshow Settings…
  Remote         Server… · Client…

  Span / Video / Adaptive-Sweep button labels flip while their
  modes are active ("Back" / "Stop" / "Stop Sweep").
```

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

```text
  Brightness    −100 … +100  Additive offset. 0 = neutral.
  Contrast      −100 … +100  Multiplicative gain. 0 = neutral.
  Adaptive       0 … 100     Histogram equalisation strength.
                              Surfaces flat detail in deep zooms.
  Per-slider Lock pins the value when a theme switch would
  otherwise snap to that theme's authored default.
  Sweep button animates Adaptive 0 → 100 over the configured
  duration with a sine ease-in/out, then stops automatically.
  Re-press to cancel mid-sweep.
```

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
              Client dialog for remote-host posters.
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

```text
  All user data lives under %APPDATA%\FracturingFog\:

    regions.json              User-defined coordinate bookmarks
    colorthemes.json          User-imported / authored themes
    colorgen.json             ColorGen DSL source library
    userequations.json        User Equation source library
    sandboxequations.json     Sandbox DSL source library
    userbulbs.json            User Bulb 3D source + chain library
    audio-settings.json       Fractured Waves Reactive Audio config
    client-connections.json   Sealed (AES-GCM) server connections
    client-render-presets.json    Client render presets
    server-config.json        Local server settings
    server-certs\*.pfx        Self-signed mTLS bundle
    server-logs\*.log         Server session logs
    server-work\              Server scratch dir (auto-purged)

  All JSON files are human-readable indented output. Theme + region
  files round-trip with full DD / QD limb fidelity.
```

## See also

- [Avalonia UserGuide](../../User/Avalonia-UserGuide.md)
- [Keyboard Shortcuts](../../User/Keyboard-Shortcuts.md)
