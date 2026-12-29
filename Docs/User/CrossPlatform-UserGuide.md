# Fracturing Fog — Cross-Platform User Guide

> Companion: [FEATURES.md](../../FEATURES.md) (full feature tour) ·
> [Avalonia-UserGuide.md](Avalonia-UserGuide.md) (Avalonia shell tour) ·
> [Keyboard-Shortcuts.md](Keyboard-Shortcuts.md)
>
> Plan: [CrossPlatform-Implementation Plan](../Technical/CrossPlatform-ImplementationPlan.md) ·
> [Roadmap](../Technical/CrossPlatform-Roadmap.md) ·
> Smoke tests: [CrossPlatform-SmokeTests.md](../Technical/CrossPlatform-SmokeTests.md).

Fracturing Fog ships natively on Windows, Linux, and macOS. The Avalonia
shell is the same on every host; the rendering, audio, and video paths
pick the best backend for the OS at startup. This guide covers what
changes per OS, what to install before the first launch, and where the
gaps still are.

---

## 1. Install per OS

### Windows (10 / 11, x64)

1. Download `FracturingFog-win-x64.zip` from the
   [Releases page](https://github.com/AloneButUnsober/FracturingFog/releases).
2. Unzip anywhere (`%LOCALAPPDATA%\Programs\FracturingFog\` works).
3. Double-click `FracturingFog.App.exe`. ffmpeg is not bundled — video
   export resolves it at runtime (in-app auto-download, or `ffmpeg` on
   `PATH`). An MSI installer (`FracturingFog-win-x64.msi`) is also on the
   Releases page for a Start-menu install.

### Linux (x64 or arm64, glibc 2.27+)

**Quick install (script):**

```bash
curl -fsSL https://github.com/AloneButUnsober/FracturingFog/releases/latest/download/web-install.sh | sh
```

This pulls the AppImage + installer and sets up a menu entry + `fracturingfog`
launcher. Add `FF_SYSTEM=1 ... | sudo -E sh` for a system-wide install.

> **Pre-release / RC note:** the `latest` path above only resolves **stable**
> (non-pre-release) releases. While the newest release is a pre-release (e.g.
> `v0.7.0-rc2`), bootstrap from its tag instead:
>
> ```bash
> curl -fsSL https://github.com/AloneButUnsober/FracturingFog/releases/download/v0.7.0-rc2/web-install.sh | FF_TAG=v0.7.0-rc2 sh
> ```
>
> (Once you run the script, it resolves the AppImage itself via the API and
> handles pre-releases automatically — only the initial bootstrap URL needs the
> tag.)

**Manual:**

1. Download `FracturingFog-linux-x64.AppImage` (or `-linux-arm64`) from
   the [Releases page](https://github.com/AloneButUnsober/FracturingFog/releases).
2. `chmod +x FracturingFog-linux-x64.AppImage`.
3. Run it. The AppImage extracts to `~/.cache/appimage/` on first launch.

Optional but recommended for video export:

```
sudo apt install ffmpeg        # Debian / Ubuntu
sudo dnf install ffmpeg        # Fedora
sudo pacman -S ffmpeg          # Arch
```

The app picks ffmpeg off `PATH` automatically and surfaces "Rescan PATH"
in the FFmpeg Setup dialog so you do not have to restart after the
install.

### macOS (Apple Silicon — Sonoma+; Intel — Big Sur+)

1. Download `FracturingFog-osx-arm64.tar.gz` (or `-osx-x64`) from the
   [Releases page](https://github.com/AloneButUnsober/FracturingFog/releases).
2. `tar xf FracturingFog-osx-arm64.tar.gz`.
3. Drag `FracturingFog.app` into `/Applications/`.
4. Right-click → Open the first time so Gatekeeper accepts the unsigned
   bundle (official signed builds are tracked in
   [CrossPlatform-Roadmap.md](../Technical/CrossPlatform-Roadmap.md)
   under "Phase X.6 follow-ups").

Optional for video export:

```
brew install ffmpeg
```

---

## 2. Renderer selection

Fracturing Fog auto-picks the best renderer for your host:

| OS      | Default                   | Override                                          |
|---------|---------------------------|---------------------------------------------------|
| Windows | DirectX 12 → DX11 fallback | `--renderer dx` \| `silk` \| `skia`               |
| Linux   | Silk.NET OpenGL (3.3 core / 4.10 fallback) + Vulkan GPU compute when a Vulkan GPU is present | `--renderer vulkan` \| `silk` \| `skia` |
| macOS   | Silk.NET OpenGL via CGL    | `--renderer silk` \| `skia`                       |

On Windows with DirectX 11 the user interface draws the finished frame itself (#2439);
with every other renderer in the table the frame is shown in a native window inside the main
window. `FF_RENDER_SURFACE=composition` asks for the first way on Linux and macOS too, where it
has not been tested yet; `native` asks for the second everywhere. See
[Who shows the picture](Avalonia-UserGuide.md#who-shows-the-picture-2439).

Use the `--renderer` CLI flag for parity testing or when the discrete
GPU is unavailable:

```
FracturingFog.App --renderer skia      # CPU fallback, works on every host
FracturingFog.App --renderer silk      # Force OpenGL on Windows
FracturingFog.App --renderer dx        # Force DirectX (Windows only)
FracturingFog.App --renderer vulkan    # Vulkan GPU compute (any OS with a Vulkan driver)
```

The Hardware tab in `Help → Hardware` lists the picked accelerator + the
full DXGI / Vulkan / ILGPU / audio backend so you can confirm what is live.

On every OS the window title ends with the GPU compute line, e.g.
`GPU compute: D3D11 (NVIDIA GeForce GT 710)` on Windows,
`GPU compute: Vulkan (NVIDIA GeForce GT 710)` on Linux, or `GPU compute off: …` with
the reason.

### GPU compute on Linux

On Linux the 2D fractals (and the GPU relief / volumetric passes) compute on
the GPU through **Vulkan**, while OpenGL presents the image. It switches on by
itself when all of these hold, and the window title says which way it went:

| Needs | Why | If it is missing |
|---|---|---|
| A Vulkan driver for your GPU | the compute kernels run on it | title: *GPU compute off: no Vulkan driver* |
| A real GPU device, not a CPU driver (llvmpipe / lavapipe) | a software Vulkan driver is slower than the CPU path | title: *GPU compute off: the only Vulkan device is a CPU driver* |
| The DXC shader compiler | the kernels compile their shaders when first used | title: *GPU compute off: no DXC shader compiler* |

* **DXC.** The x86-64 AppImage ships it (`usr/bin/dxc/`), so nothing to install.
  The arm64 AppImage and source builds look for `dxc` via `DXC_PATH`, the
  Vulkan SDK (`VULKAN_SDK`) or `PATH`. DXC's Linux builds are on the
  [DirectXShaderCompiler releases](https://github.com/microsoft/DirectXShaderCompiler/releases).
* **The driver.** Check with `vulkaninfo --summary` (package `vulkan-tools`): a
  device whose type is `PHYSICAL_DEVICE_TYPE_DISCRETE_GPU` or `INTEGRATED_GPU`
  means you are set. Older NVIDIA cards (Kepler — GT 710 / GT 730 class) need
  NVIDIA's legacy 470 driver, or Mesa's NVK on nouveau where your Mesa supports
  the card; without either, only llvmpipe shows up and the CPU computes.
* **Opting out.** `--renderer silk` keeps the CPU computing (OpenGL still
  presents); Ctrl+G toggles GPU compute live.
* **Deep zoom.** As on Windows, deep-zoom GPU perturbation is opt-in:
  `FF_GPU_PERTURB=1`, or `--renderer vulkan`. Since #1787 the Control Center has a
  switch for it (Advanced → GPU / Performance → **GPU deep zoom (perturbation)**, per
  session), and FF measures the deep-zoom routes once per device in the background
  and uses the faster one (the same panel shows the result, re-runs or resets it;
  `FF_DEEP_ROUTE_CALIBRATION=0` turns that off).
* **Testing on a software driver.** `FF_VULKAN_ALLOW_CPU=1` lets llvmpipe run the
  compute kernels (slower; for testing only).
* **Graphics memory.** On a card with its own memory, the Vulkan compute kernels keep
  what they read over and over (reference orbits, volume grids, relief height fields,
  the ODE integrator's state) in that memory, and FF picks once per card where the
  rendered pixels go (#2274). `FF_VULKAN_MEMORY=host` puts every buffer in system
  memory instead (the older, slower layout, for comparison); `device-outputs` and
  `host-outputs` pin where the pixels go. Integrated GPUs share one memory, so this
  changes nothing there.
* **3D fractals** (Mandelbulb, Mandelbox, …) use a separate GPU path (ILGPU) that
  needs CUDA (NVIDIA's proprietary driver) or OpenCL with double precision;
  `Help → Hardware` → *GPU Compute (ILGPU)* shows what it found.

---

## 3. Audio capability matrix

| Source            | Windows | Linux | macOS |
|-------------------|:-------:|:-----:|:-----:|
| System loopback   | ✓       | ✓ ¹   | —     |
| Microphone        | ✓       | ✓     | ✓     |
| File playback     | ✓       | ✓     | ✓     |
| Synthesised beat  | ✓       | ✓ ²   | ✓ ²   |

¹ Needs a PulseAudio / PipeWire monitor source (`<sink>.monitor`), which
PulseAudio and PipeWire-Pulse provide by default.

² Beats only: the Fractal synth drives the picture but cannot be heard there. A file source is silent
there too.

On Windows, loopback and microphone capture use WASAPI through the
`FracturingFog.Audio.Win` (NAudio) backend. On Linux and macOS, live
capture goes through OpenAL: the OpenAL Soft runtime ships with the app
(`Silk.NET.OpenAL.Soft.Native`), and FF opens the default sink's
`.monitor` device for system loopback on Linux. macOS has no native
monitor source, so system loopback needs a virtual audio device and is
not offered. If OpenAL cannot load, or no monitor device exists at
start, the audio settings dialog greys the unavailable rows with a
yellow banner (`#FFCC00`) and the audio-reactive slideshow falls back to
the file or synth source. Source selection persists across hosts, so a
setting saved on Windows still loads on Linux and vice versa — the
dialog just dims the unsupported options.

---

## 4. Video export

The video-export path uses Windows Media Foundation on Windows and
`ffmpeg` on Linux / macOS. On Windows the bundled `Tools/win-x64/
ffmpeg.exe` covers both the Media Foundation fallback (lossless H.264
when MF init fails) and the FFV1 preset that MF cannot encode.

When `ffmpeg` is missing on Linux or macOS, the video-export UI shows
the "Install ffmpeg" instructions panel with copy-paste commands for
apt, dnf, pacman, and Homebrew, plus a "Rescan PATH" button that
re-detects the binary so you do not have to restart after installing it.

| Preset                 | Container | Windows | Linux | macOS |
|------------------------|-----------|:-------:|:-----:|:-----:|
| Visually-Lossless H.264 | `.mp4`   | ✓       | ✓     | ✓     |
| Lossless H.264 (CRF 0) | `.mp4`    | ✓       | ✓     | ✓     |
| FFV1 (Lossless)        | `.mkv`    | ffmpeg only | ✓ | ✓     |

The `FfmpegSetupDialog` rescan flow + per-RID Tools probe (Slice 2.3)
also picks up a `ffmpeg` binary you drop into
`Tools/<rid>/` next to the published binary, in case a system-wide
install is not desirable.

---

## 5. Known limitations

* **Apple Silicon GPU compute via CPU.** ILGPU's Metal backend is not
  shipping yet, so `Help → Hardware` lists `CPU` as the preferred
  accelerator on macOS arm64. Compute kernels still run correctly, just
  slower than they would on CUDA / OpenCL.
* **Linux Wayland on NVIDIA.** The proprietary NVIDIA driver historically
  has issues with the EGL adapter the Silk renderer uses on Wayland. If
  the window stays black on a NVIDIA Wayland session, launch with
  `FracturingFog.App --renderer skia` (CPU) or switch to an X11 session.
  The CI matrix exercises both the X11 (xvfb) and Wayland (weston
  headless) legs so regressions in the Wayland adapter surface before
  release.
* **Touch / Mobile.** No iOS / Android / browser host today.
* **macOS system-audio loopback.** macOS has no native monitor source;
  capturing system output needs a virtual device (for example a CoreAudio
  aggregate device), which FF does not set up. Microphone, file and synth
  sources work.

---

## 6. Where to file bugs

Bugs against the cross-platform path go through the same channel as
WinForms bugs — the project's GitHub issues — but tag them
`cross-platform` plus the OS (`linux`, `macos`, `windows`) so the
triage filter picks them up. Attach:

1. Host OS + version (`uname -a` on Linux/macOS, `winver` on Windows).
2. `dotnet --info` output if you ran from a publish tree.
3. Hardware tab dump (`Help → Hardware → Copy`).
4. Stderr captured via `FracturingFog.App 2>&1 | tee /tmp/ff.log`.

The smoke playbook ([CrossPlatform-SmokeTests.md](../Technical/CrossPlatform-SmokeTests.md))
covers the per-phase reproduction steps for the most common regressions.
