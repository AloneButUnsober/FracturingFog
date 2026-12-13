---
id: guide/fractured-waves
title: Fractured Waves (reactive audio)
aliases: [AudioText, Fractured Waves (reactive audio)]
category: guide/audio
contexts: [form.fractured-waves]
related: [User/Slideshow-AudioReactive-Guide.md, User/Fractured-Audio-Cookbook.md]
types: []
---

# Fractured Waves (reactive audio)

## Fractured Waves Reactive Audio

(Formerly "Audio Reactive".)

The slideshow can be driven by music or any audio source so that
color-theme and region transitions land on the beat. When enabled,
the standard fixed-duration timer (12 s / 3 s) is replaced by a
beat counter: every N detected beats trigger a theme change, every
M beats trigger a region change. Cross-fade duration also scales
with the detected BPM (default 3/4 of one beat).

```text
Open the audio settings from:
  Floating Menu  →  Audio  →  "Audio Settings…"
```

The dialog is MODELESS — you can leave it open while you start the
slideshow, browse the main view, or change regions. Settings are
applied only when you click OK; clicking Cancel discards changes.

## Headless (batch)

```text
Audio-driven settings saved on a region play in a batch VIDEO
from a music file (#1432):
  --batch --mode video --region "<name>" --audio music.wav
Each frame reads the file at its own time (same attack, release,
Rate and Edge as live); the music is muxed into the video.
--audio-bind PARAM=SIGNAL,min=..,max=.. adds or replaces one
binding. A WAV needs nothing else; other formats and the mux
need ffmpeg. A still renders the settings' own values.
--audio-preset "<recipe>" adds an audio recipe's bindings
(#1434); --audio-bind still lies over them.
```

## Recipes

The Recipes picker above the binding rows (Fractured Waves
expander, Audio Settings) sets a whole audio recipe in one click:
Apply sets its bindings (and any setting it needs, e.g. Acid Fog
Morph), Undo puts back what was there, Save stores the bindings
that are on now as your own recipe. Only recipes that fit the
current fractal are listed; built-ins can't be overwritten.

Which signal, curve, mode and range give which look (endless
flow, beat punches, downbeat accents, spins, calm stillness),
one recipe per fractal family, and the pitfalls: see
Docs/User/Fractured-Audio-Cookbook.md (#1433).

## Master Enable

The Fractured Waves checkbox in Slideshow Settings (next to the
"Audio Settings…" button) is the master switch. When OFF the
slideshow uses fixed-duration timing. When ON the engine is
started automatically whenever the slideshow runs (or remains
running if you start it directly from the dialog).

```text
State persists between launches via
  %APPDATA%\FracturingFog\audio-settings.json
```

## Source

Four input sources are available, selected by the "Source"
combo at the top of the dialog:

```text
  System Loopback  Captures whatever is currently playing on the
                   default audio output (Spotify, browser, video
                   players, games). Nothing else to configure;
                   start playing audio anywhere on the PC and the
                   detector will pick it up.

  Audio File       Plays a local file (MP3 / WAV / FLAC / OGG /
                   AIFF / WMA) through the engine. Click "Browse…"
                   to pick a file. File playback drives the
                   detector and is also rendered to speakers so
                   you hear the same audio that's being analyzed.
                   Playback ends silently when the file finishes
                   — restart with a new file or switch source.

  Microphone       Default capture device. Good for live shows or
                   external speakers. Raise Sensitivity if the
                   mic level is low.

  Fractal Synth    Internally generated audio derived from the
                   fractal itself (closed-loop showcase mode).
                   No external source needed. Two extra options
                   apply only to this source — see below.
```

## Sensitivity

Range 0–100 %. Default 50 %.

Controls the onset-detection threshold of the spectral-flux beat
detector. Lower values report only the strongest hits (good for
heavy drums); higher values fire on subtler transients (good for
ambient or speech).

## Beats per Theme / Beats per Region

Default 8 (≈ 2 bars at 4/4) for themes, 32 (≈ 8 bars) for regions.
A region change resets the theme counter so both events never fire
on the same beat.

## Synth BPM / Routing (Fractal Synth source only)

Range 30–240, default 120. Controls the synth arpeggio's tempo.
Two checkboxes route the synth: through the analyzer (closed
loop) and / or out to speakers.

## Beat-Detector EQ

Five band-weight sliders (Bass / LowMid / Mid / HighMid / High),
each 0–200 %. Steer which instruments drive the beat detector.

## Fade × beat

0.10 – 2.00, default 0.75. Cross-fade duration as a fraction of
one detected beat. Minimum 120 ms absolute even at high BPM.

## Persistence

```text
All values commit to disk on OK as JSON at
  %APPDATA%\FracturingFog\audio-settings.json
```

## See also

- [Slideshow AudioReactive Guide](../../User/Slideshow-AudioReactive-Guide.md)
- [Fractured Audio Cookbook](../../User/Fractured-Audio-Cookbook.md)
