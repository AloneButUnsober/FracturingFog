---
id: guide/slideshow-and-video
title: Slideshow and Video Zoom
aliases: [SlideshowText, Slideshow and Video Zoom]
category: guide/capture
contexts: [form.slideshow, form.video-zoom]
related: [User/Slideshow-AudioReactive-Guide.md, User/Capture-Guide.md]
types: []
---

# Slideshow and Video Zoom

## Slideshow + Video

The slideshow engine cycles regions and color themes hands-free.
The same engine drives the optional video-slideshow recording mode.

```text
Open the slideshow:
  Floating Menu → Slideshow button       (start / stop)
  Floating Menu → "Slideshow Settings…" (configure timings + audio)
  Shift+click Slideshow                  (lock current region — only
                                          themes cycle)

VCR transport bar (bottom of MainWindow):
  ◀◀     Skip back to the previous region
  ◀      Skip back one theme
  ▮▮     Pause / Resume
  ▶      Skip forward one theme
  ▶▶     Skip forward to the next region
```

The VCR row is only visible while the slideshow is running.

## Timing

```text
Default fixed-duration mode:
  Region every    30 s     (Beats per Region in audio mode)
  Theme every     10 s     (Beats per Theme in audio mode)
  Cross-fade      ~3 s     (~0.75 × beat with audio-reactive)
```

Set Beats per Region = 0 in Slideshow Settings to lock the active
region (Shift+click shortcut does the same).

## Region filter

A checkbox in Slideshow Settings controls whether very-deep-zoom
regions are included. Off by default — gives a calmer tour.

## Watermark

While the slideshow runs, region name + theme name are drawn into
the live frame. Toggleable from the toolbar (Watermark) — the same
toggle that controls the static watermark.

## Fractured Waves Reactive Audio

Enable from Slideshow Settings → "Fractured Waves Reactive Audio"
or from the Audio Settings dialog. When ON, transitions land on the
detected beat instead of a fixed timer. See the Fractured Waves tab.

## Video Zoom (single shot)

Floating Menu → Video button → currently-selected region.

```text
Two-phase animation:
  1. Pan phase  (first 5 % of duration)  — pan to the target
                center at the current zoom.
  2. Zoom phase (remaining 95 %)         — log-zoom into the
                target with center fixed.
```

Both phases use smoothstep easing. Frame rate is calculation-
bound, not wall-clock — total duration is honoured.

Recording (Floating Menu → Slideshow Settings → Video tab):

```text
  None              Live playback only.
  MP4 (built-in)    Media Foundation H.264 — no external deps.
  Lossless H.264    libx264 -qp 0, MP4, yuv444p. Needs ffmpeg.
  Lossless FFV1     FFV1 v3 in MKV. Needs ffmpeg.
  H.264 HQ          libx264 -crf 18, MP4, yuv420p. Needs ffmpeg.
  PNG sequence      Frame-by-frame lossless dump (any mode).
```

MP4 and PNG-sequence can record simultaneously.

```text
ffmpeg.exe is discovered in:
  1. The app folder.
  2. <install>\Tools\ and <install>\Resources\.
  3. PATH.
```

## Video Slideshow

Continuous mode: zoom in → pause → zoom out → next region → repeat.
Each leg defaults to 30 s with a 7 s pause between videos. Stops
independently from the single-shot Video button (Esc or the
Slideshow button toggles off).

## Per-region iteration override

Regions can carry a stored iteration target; the video engine
raises MaxIterations to at least that value during the leg so
deep targets don't render as all-in-set black just because the
quality preset's iter formula produced a smaller number.

## Live TAA tuning during video

While a video zoom is rendering, the Floating Menu surfaces three
extra sliders:

```text
  TAA Alpha    temporal blend strength between frames.
  Fade Start   zoom at which the deep-zoom artifact fade begins.
  Fade End     zoom at which the fade reaches full strength.
```

Use them to dial back persistent ghost trails on busy regions.

## See also

- [Slideshow AudioReactive Guide](../../User/Slideshow-AudioReactive-Guide.md)
- [Capture Guide](../../User/Capture-Guide.md)
