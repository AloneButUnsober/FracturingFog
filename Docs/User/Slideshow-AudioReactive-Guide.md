---
# Help.Topic keys that open this guide (#2093; moved here from Help/guide/fractured-waves.md in #2226)
contexts: [form.fractured-waves#7-fractured-waves-reactive-audio, form.slideshow#2-slideshow-form]
---

# Slideshow + Fractured Waves Reactive Audio Guide

How to use Fracturing Fog's hands-free guided-tour mode, including **Fractured Waves Reactive Audio** — the engine that lands transitions on detected beats. *(Fractured Waves Reactive Audio was previously called "Audio Reactive".)*

> Companion pages: [User Index](_Index.md) · [Regions Guide](Regions-Guide.md) · [Capture Guide](Capture-Guide.md)

![Slideshow Settings dialog — default state, dark theme. (Screenshot predates the #2082 form; see § 2.)](../Images/dialogs/slideshow-settings.png)

![Audio Settings dialog — default device, beat counters at 0.](../Images/dialogs/audio-settings.png)

---

## A friendly tour

The slideshow is Fracturing Fog's hands-free mode: it picks one of your saved regions, paints it
with a theme, cross-fades to the next region after a while, and keeps going forever. If you turn
on **audio-reactive** mode, those transitions land on the beat of whatever music is playing — your
desktop audio, a file, a microphone, or a synth the app generates from the fractal itself.

The whole experience can be recorded to MP4 — so you can leave it running for an hour and end up
with a video to share.

### The simplest way to start it

1. Have at least two regions in your **Region** dropdown (the built-ins are enough).
2. Open the Control Center (**`M`**) and click **Slideshow** on the Home page (also Capture ▸ Slideshow).
3. Watch.

The app changes the theme about every 12 seconds and the region every 36 seconds by default. To stop,
press **`Esc`** or click the button again (it reads **Stop** on the Capture page while the slideshow runs).

### Worked example — "Sync the slideshow to music I play in Spotify"

1. Start the music in Spotify / browser / any app — whatever you would normally listen to.
2. Control Center → Capture ▸ Slideshow → **Slideshow settings…**
3. **Pacing** step → **Follow the music**.
4. **Beats per theme** = `8` (about 2 bars in 4/4), **Beats per region** = `32` (about 8 bars).
5. The live analyzer should move with the music. If it doesn't, click **Open Fractured Waves…**
   and check **Source** = `System Loopback` (the default) and **Sensitivity** = `50%` (raise it if
   the music has no strong drums); closing Fractured Waves brings the slideshow form back.
6. Click **▶ Start slideshow**.

The next theme change will land on the next strong beat the detector hears. If the music is too
quiet, raise sensitivity; if every cymbal triggers a change, lower it.

> [!TIP]
> *No music playing?* Pick **Fractal synth** as the source: the app plays its own arpeggio, made from the
> current view, with a drum on every beat, at the tempo you set. Or pick **File** and choose any song: it
> plays through the speakers and drives the beat detector at the same time.

### Worked example — "Record a 5-minute audio-reactive video"

1. Set up the slideshow as above, but with a **File** source: pick the song in Fractured Waves and tick
   **Add this file's audio to exported videos** (needs ffmpeg), then **OK**.
2. Slideshow form → **Output** step → tick **Record this run**. **Edit…** on the same line sets the format,
   frame rate and folder.
3. Click **▶ Start slideshow**. What is on screen is recorded as it plays.
4. After 5 minutes press **`Esc`**. The recording ends and is saved, or you are asked where to save it.

For music from a stream or a microphone, record the sound first: [Recording live audio](#recording-live-audio).
To render every frame exactly instead of recording the screen, use a batch run:
[Cookbook § 6](Fractured-Audio-Cookbook.md#6-headless-batch-video).

> [!IMPORTANT]
> Fractured Waves timing of *recorded* slideshows uses the live timing from when the recording
> started. Re-running the same audio source on a different day produces a different video — that
> is by design (real-time response). If you want frame-exact reproducibility, record once and keep
> the file.

---

## Table of Contents

1. [Basic Slideshow](#1-basic-slideshow)
2. [Slideshow form](#2-slideshow-form)
3. [VCR Transport](#3-vcr-transport)
3a. [Travel to Location](#3a-travel-to-location)
4. [Single-Shot Video Zoom](#4-single-shot-video-zoom)
5. [Video Slideshow Loop](#5-video-slideshow-loop)
6. [Recording](#6-recording)
7. [Fractured Waves Reactive Audio](#7-fractured-waves-reactive-audio)
8. [Worked Audio Scenarios](#8-worked-audio-scenarios)
9. [Troubleshooting](#9-troubleshooting)

---

## 1. Basic Slideshow

Click **Slideshow** (Control Center → Home, or Capture ▸ Slideshow) to start an auto-cycle of regions + themes.

Default timing (no audio):

| Event | Default | Configurable in |
|---|---:|---|
| Region change | 36 s | Slideshow form → Pacing (timer: Time per region; music: Beats per region) |
| Theme change | 12 s | A third of the region time (three themes per region; an eighth with **More Colors**); music: Beats per theme |
| Cross-fade duration | 2 s | Slideshow form → Pacing (Theme fade / Region fade) |
| Watermark visible | Yes | Toolbar Watermark toggle |

Modifiers:

| Action | Effect |
|---|---|
| Shift+click Slideshow | Lock current region — only themes cycle |
| Esc | Stop the slideshow |
| Click ▶▶ / ◀◀ | Skip to next / previous region |

The Slideshow button label flips to **Stop** while running.

The region lock is now a button of its own: **Lock Region** in Control Center → Capture ▸ Slideshow, or
*Slideshow: Lock Region* in the picture's right-click menu, while the slideshow runs. **More Colors**
beside it switches between three and eight themes per region.

**Single-region slideshows (#436).** When the slideshow has only one region to show — the region is locked (Shift+click), the region filter matches just one region, or a travel course visits only one — it stays on that region and keeps cycling themes. There's no region cross-fade, and the region's view and animation aren't restarted. ▶▶ (next region) moves to the next theme instead. Add a region to the pool or unlock, and normal region changes resume at the next theme.

**Blank frames are skipped (#437).** Before each theme, the slideshow renders a tiny preview of the region with that theme. If one colour covers the preview (all black, or one flat colour), it tries another theme. If every theme comes out blank:
- a deep Mandelbrot region that simply needs more iterations gets them for the rest of the session (the saved region is not changed);
- otherwise the region is skipped.

A locked region is never skipped, and if every region in the pool is blank the slideshow shows them rather than spinning. User Equation, Sandbox and User Bulb regions can't be previewed in isolation, so they are not checked.

---

<a id="2-slideshow-settings-dialog"></a>

## 2. Slideshow form

Open via Control Center → Capture ▸ Slideshow → **Slideshow settings…** (#2082). The form
has a header, a left rail and a strip along the bottom:

- **Header:** the saved preset (pick, rename, **Save**, **⋯** for Delete / Import / Export), a dot
  when there are unsaved edits, the estimated length, and **▶ Start slideshow**. Start is greyed
  out, with the reason in yellow, when nothing would play (for example an empty hand-pick).
- **Type cards:** **Image** (still frames with fades), **Video** (each region is a zoom, fly-in or
  Ken-Burns leg) or **Animation** (each region plays an animation). The type decides which steps
  show; **Motion** is there only for Video.
- **Set-up steps:** What plays · Pacing · Motion · Look · Output. Each step shows a one-line
  summary in the rail.
- **Up next:** the first 12 regions the slideshow will play, with thumbnails, worked out by the same
  filter and shuffle the slideshow itself uses. With a fixed **Seed** this is exactly the order
  that plays (live, video and `--batch`). With seed 0 it is a sample, because every run shuffles
  afresh. **Shuffle again** picks a new seed (or a new sample when the seed is 0).

The form never opens a second dialog on top of itself. **Open Fractured Waves…** (Pacing) closes
it, opens Fractured Waves, and brings the form back where you left it, unsaved edits included.

### What plays

| Setting | Meaning |
|---|---|
| Regions: **All matching** | Every region the fractal-type and quality filters allow. |
| Regions: **Hand-picked** | Only the regions you tick (searchable list). None ticked = nothing plays, never "everything". |
| Regions: **Favourites** | The regions starred (★) in the Library. The list is copied into the preset when you Save or Start, so `--batch` plays the same set. |
| Fractal types | Category chips (2D escape-time, 3D, physics, …) tick a whole category; a yellow border means only some of its types are on. Single types are listed under **Individual types**. None ticked = all types. |
| Colour themes: **Any theme** | Any library theme that suits each region's zoom (the old default). |
| Colour themes: **Region's own** | Each region's curated themes (set in the Region editor). A region with none uses any theme. |
| Colour themes: **Random each region** | A freshly generated random theme every time; **Experimental** gives wilder output. See [Avalonia User Guide § Randomize color themes](Avalonia-UserGuide.md#randomize-color-themes-434). |
| Colour themes: **Picked list** | Only the themes you tick. |
| Quality | Only regions saved at the ticked quality presets. None ticked = all. |
| Animations | Turn leg animations on (always on for the Animation type), optionally only the ticked ones, optionally chosen to suit each fractal type. |

Presets saved before #2082 open with the matching choice: a saved region list opens as
Hand-picked, a theme list as Picked list, and the random-theme switch as Random each region.

### Pacing

Pick **On a timer** or **Follow the music**; only the chosen one's settings show.

| Timer | Meaning |
|---|---|
| Time per region | Seconds each region stays up. |
| Theme fade / Region fade | Cross-fade lengths in milliseconds. |
| Fade steps | Frames per cross-fade. |

| Music | Meaning |
|---|---|
| Beats per region / per theme | How many detected beats before the region / theme changes. |
| Fade length | The cross-fade as a fraction of a beat. |

With **Follow the music** a small live analyzer (BPM, level, five bands) shows what the beat
detector hears, and **Open Fractured Waves…** gets you to the source, sensitivity and band
weights. The music pacing is saved with the Fractured Waves settings when you Save or Start.

How the beats and the timer work together:

- The timer stays on as an upper limit, so a silent or beatless source still moves on. A theme changes
  at its beat count or after its share of the region time, whichever comes first. For slow counts, raise
  **Time per region** as well (switch to On a timer to see it).
- A region also ends after three themes (eight with **More Colors**). With 8 beats per theme that is 24
  beats, so 32 beats per region is not reached. Lower *Beats per region*, raise *Beats per theme* or use
  More Colors to choose which one decides.
- The beats drive **Image** and **Animation** slideshows. A **Video** slideshow keeps its leg length and
  does not follow the beats yet.
- *Fade length* is saved, but fades keep the timer lengths (Theme fade / Region fade) for now.

The last three are tracked in [#2403](https://github.com/AloneButUnsober/FracturingFog/issues/2403).

**Seed** (both modes): 0 = a fresh order every run; any other number plays the same region order
(and the same random themes) every time, live, video and `--batch` alike.

### Motion (Video only)

| Setting | Meaning |
|---|---|
| Motion | **Auto** (each fractal family's natural leg), **Zoom** (3D: camera fly-in), **Hold**, **Ken-Burns**, **Sweep** or **Julia morph** (each leg flies through a region's saved morph path and slows at every layer; only regions saved with a path play, and *Up next* shows them, #1438). |
| Speed | **Slow 15 s**, **Medium 8 s**, **Fast 4 s** per leg, or **Custom**. The same speeds as the Video Zoom form. A preset saved with another length (the old Medium was 30 s) opens as Custom with that length, so it plays as before. |
| 3D orbit | Degrees the camera orbits during a 3D leg. |
| Constant rate / Reverse | Even zoom speed; zoom out instead of in. |
| Drift | Animate constants on video legs, with optional varied start and speed. |
| Hold legs | Ken-Burns and parameter sweep on Hold legs. |
| Theme cross-fade | Cross-fade between themes inside a leg, and how many themes per leg. |

### Look

**Post-FX snapshot** captures the current brightness / contrast / adaptive values and applies them
to every slide. **Adaptive sweep** sweeps the adaptive amount across each leg (Forward, Reverse or
Ping-Pong, optionally looping or beat-locked). **Region watermark** shows each region's name.

### Output

The shared **Output profile** line (#2081): tick **Record this run** to record the slideshow. See
[Capture-Guide.md § 3a](Capture-Guide.md#3a-output-profile).

Nothing is written to disk until you **Save**. Start runs the form's current settings; if they are
unsaved you are asked first.

> [!NOTE]
> This form replaced the tabbed Slideshow Settings dialog (Timing / Filter / Audio / Video /
> Watermark tabs). The **Include extreme regions** box is gone: it had stopped doing anything, and
> the Quality filter (tick **Extreme**) covers it. The Audio tab became the Pacing step plus the
> link to Fractured Waves; the Video tab became the Motion step and the shared Output profile.

---

## 3. VCR Transport

The slideshow VCR row sits at the bottom of MainWindow, between the render surface and the status bar. Visible only while the slideshow is running.

```
◀◀   ◀   ▮▮   ▶   ▶▶
```

| Button | Action |
|---|---|
| ◀◀ | Skip back to the previous region (resets theme counter) |
| ◀ | Skip back one theme within the current region |
| ▮▮ | Pause / Resume |
| ▶ | Skip forward one theme |
| ▶▶ | Skip forward to the next region |

The VCR row is in its own layout band — never occluded by the GPU swap-chain HWND.

---

## 3a. Travel to Location

Instead of the usual random region order, **travel** plays your regions as a
*journey* from one point to another. Control Center → Capture ▸ Slideshow → **Travel to
location…** opens a small dialog:

| Field | Meaning |
|---|---|
| Start | Where the journey begins (defaults to your current region) |
| End | Where it ends |
| Plane weight | How much the plane (X/Y) distance matters when ordering |
| Zoom weight | How much the depth (zoom) distance matters |
| Corridor (0 = off) | Keep only regions near the straight start→end line |

**Plan & Start** analyzes every saved region **of the start's fractal type**,
positions each by its coordinates + zoom, and orders them so each region leads
to the next in coordinate space — start first, end last. The slideshow then
walks that course in order (looping the journey) with all the normal timing,
theme and recording behaviour.

Tick **As continuous video zoom** to fly the course instead: the zoom engine
dives into the first stop, then travels stop-to-stop as one continuous
animation — pulling back, panning, and diving in again between far-apart deep
regions (the same dolly the single-shot Video Zoom uses). Set **Seconds / leg**
for the pace. Unlike the image journey, the video travel plays **once** and then
stops at the destination.

> [!NOTE]
> Only regions matching the **start region's fractal type** are eligible — X/Y
> coordinates aren't comparable across different fractals. If the start and end
> are different types (or the corridor removes every region in between), the
> route degrades to a direct two-stop hop and a **confirmation dialog** asks
> whether to run it anyway. Raise the **Zoom weight** to favour a route that
> changes depth gradually; raise the **Corridor** to skip regions that sit far
> off the direct line.

---

## 4. Single-Shot Video Zoom

The **Video** button (Control Center → Capture ▸ Still) animates a smooth zoom from the current view to the currently-selected region. Independent from the slideshow.

Two-phase motion:

1. **Pan phase** (first 5 % of duration) — pan to the target center at the current zoom. Avoids the ""zoom-and-drift"" feel.
2. **Zoom phase** (remaining 95 %) — log-zoom interpolation with center fixed.

Both phases smoothstep-ease.

Frame rate is **calculation-bound**, not wall-clock. The loop advances by elapsed wall-clock time so total duration is honored even when individual frames are slow.

While running, the Video button label reads **Stop**. The old shell showed three extra Live TAA sliders at that point:

| Slider | Purpose |
|---|---|
| TAA Alpha | Temporal blend strength between frames. Higher = more smoothing, more ghosting. |
| Fade Start | Zoom at which deep-zoom artifact fade begins. |
| Fade End | Zoom at which fade reaches full strength. |

They are gone. The blend strength is now **Temporal smoothing** in the Output profile (**Edit…** on the
profile line, #2081), set before the run; the two fade settings have no control any more.

---

## 5. Video Slideshow Loop

Continuous variant: a Video-type preset plays each region as one leg (zoom in, 3D fly-in, hold or
Ken-Burns, see the **Motion** step), then moves to the next region.

| Setting | Default |
|---|---:|
| Leg length | Medium, 8 s (Slow 15 s, Fast 4 s, or Custom) |
| Region order | Shuffled, each region once before any repeats; a non-zero **Seed** fixes the order |

Before #2082 the loop's Medium was 30 s and its region order ignored the seed; a preset saved
with 30 s opens as Custom 30 s.

Stops independently from the single-shot Video feature (Esc or the Slideshow button toggles off).

---

## 6. Recording

Configure in the Slideshow form → **Output** step (the shared Output profile, #2081). The table below is the `--batch` encoder list.

| Format | Container | Encoder | Needs ffmpeg? |
|---|---|---|---|
| None | — | — | No |
| MP4 (built-in) | .mp4 | Media Foundation H.264 | No |
| Lossless H.264 | .mp4 | libx264 -qp 0, yuv444p, +faststart | Yes |
| Lossless FFV1 | .mkv | FFV1 v3 | Yes |
| H.264 HQ | .mp4 | libx264 -crf 18, yuv420p | Yes |
| PNG sequence | folder | (sidecar; can pair with any video format) | No |

ffmpeg.exe discovery order:

1. App folder.
2. `<install>\Tools\`, `<install>\Resources\`.
3. PATH.

Two-phase workflow when ffmpeg is engaged:

1. Render every frame to disk as `frame_NNNNNN.png` (image2-compatible).
2. Invoke ffmpeg with the preset's argument set; ffmpeg progress feeds a second progress meter.

`--keep-frames` / `--no-keep-frames` in the batch CLI controls whether the PNG folder is retained. Interactive recording follows the same on-disk flag.

---

## 7. Fractured Waves Reactive Audio

### What can follow the music

| What | Where to switch it on |
|---|---|
| Slideshow transitions | Slideshow form → Pacing → **Follow the music** |
| The Adaptive sweep of a slideshow, timed to the beat | Slideshow form → Look → **Adaptive sweep**, with Follow the music on |
| Any drivable parameter of the current fractal | Params ▸ **Audio** tab, or *Drive parameters* in Fractured Waves; one-click recipes in the [Cookbook](Fractured-Audio-Cookbook.md) |
| The view, zooming in and out with the kick | Toolbar → **Pulse** (shallow zoom only) |
| Acid Fog patterns, one per bar | Toolbar or This fractal → Acid Fog → **Beat**, with **Auto-VJ** on |
| ASCII / terminal effects (breathe, bloom, hue, glitch) | Toolbar in Terminal or Split mode → **Beat** |
| Exposure, bloom, vignette and more in a scene | Scene Editor → audio tracks: [Scene guide](SceneEngine-UserGuide.md#audio-tracks-fractured-waves) |
| A batch video or slideshow, from a file | `--audio`: [Cookbook § 6](Fractured-Audio-Cookbook.md#6-headless-batch-video) |

They all listen to the one source picked in Fractured Waves. Capture starts when the first of them needs it
and stops when none does. **F8** holds Pulse and audio-driven parameters; it does not stop the music.

### How it works

The audio-reactive engine replaces fixed-duration timers with a **beat counter** driven by spectral-flux onset detection: every N detected beats change the theme, every M beats the region, and the cross-fade scales with the detected BPM. Open Fractured Waves from Control Center, or from the Slideshow form → Pacing → **Open Fractured Waves…**

The form is modeless: leave it open while you start the slideshow, browse the view or change regions. **OK** applies the settings and **Cancel** discards the changes. Driving parameters from the music, audio recipes and headless audio video are in the [Fractured Audio Cookbook](Fractured-Audio-Cookbook.md).

### Master enable

The **Fractured Waves Reactive Audio** checkbox is the master switch. OFF = fixed-duration timing. ON = beat-driven, even if the dialog is closed.

That was the old dialog. Now there is no single switch: each user of the music has its own. A slideshow follows the beat with **Follow the music** in the Slideshow form, a parameter with its audio binding, and the exported video carries a file's sound with **Add this file's audio to exported videos** (under the File source, below).

State persists between launches via `%APPDATA%\FracturingFog\audio-settings.json`.

### Source

The cards in the form are named **System audio**, **File**, **Microphone** and **Fractal synth**.
On Linux and macOS some sources are missing: see the
[audio capability matrix](CrossPlatform-UserGuide.md#3-audio-capability-matrix).

| Source | Description |
|---|---|
| System Loopback | Captures whatever is currently playing on the default audio output (Spotify, browser, video player, game). Nothing else to configure. |
| Audio File | MP3 / WAV / FLAC / OGG / AIFF / WMA (**Browse…** picks it). Plays through speakers AND drives the detector — you hear what's being analyzed. Playback ends silently when the file finishes: restart with a new file or switch source. |
| Microphone | Default capture device. Good for live shows / external speakers. Raise Sensitivity if the mic level is low. |
| Fractal Synth | Internally generated audio derived from the fractal itself (closed-loop showcase). |

**Add this file's audio to exported videos** (File source only) puts the file under recorded Video Zooms and slideshows, from its start and cut to the shorter of the two. It needs ffmpeg.

### Recording live audio

An export is rendered frame by frame, not in real time, so it can follow a file but not a live stream. To use music that only exists as a stream, or a microphone, record it first (#773):

1. Pick **System audio**, **Microphone** or **Fractal synth** and press **● Record**. The line beside the button shows the length. The recording starts with the first sound, so press Record before you press play.
2. The form can be closed meanwhile: the recording goes on, and you can start a slideshow or fly around to the music. Reopen the form to stop it.
3. Press **■ Stop recording**. The line shows where the file is: a WAV in your Music folder under `FracturingFog`, named after the date and time.
4. Press **Use this recording** to make it the File source with its sound added to exports, then **OK**. The same file works as a scene's audio file and with `--audio` in batch, where the render follows it frame by frame.

Good to know:

- A pause in the playback is kept as silence of the same length, so later beats stay where they were.
- Picking another source ends the recording and keeps the file. So does **Cancel** if you had switched the source in the form. Changing the sensitivity or the band weights does not.
- The file is 16-bit WAV, about 11 MB a minute, and ends by itself after roughly three hours.
- A recording starts at its own first sound, so it does not line up by itself with a video you recorded from the screen in the same session.
- Recording something does not give you the right to publish it. Check the licence of the music before you share a video.

### Sensitivity

Range 0 – 100 %, default 50. Controls the onset-detection threshold. Lower = only strongest hits register (heavy drums); higher = subtler transients fire (ambient, speech).

The Fractured Waves form listens while it is open and shows the detector's **flux graph** (#2084): the music's spectral change over the last few seconds, a white tick on each frame that fired a beat, and the threshold as a yellow line. Drag the line down for more beats, up for fewer; the change is heard at once, and **Cancel** puts the old value back. With no live audio a plain slider stands in. Under the hood the threshold is the mean of the recent flux plus *k* standard deviations, with *k* going from 2.5 at 0 % to 1.0 at 100 %.

### Beat counters

| Setting | Default | Meaning |
|---|---:|---|
| Beats per Theme | 8 | ≈ 2 bars at 4/4 |
| Beats per Region | 32 | ≈ 8 bars at 4/4 |

A region change resets the theme counter so both events never fire on the same beat.

The timer and the number of themes per region can end a theme or region earlier: see [Pacing](#pacing).

### BPM

The tempo is estimated from the gaps between detected beats (the middle value, smoothed), after at least
eight of them, and folded into 60 to 200. So it takes a few seconds to settle, and it can show half or double
the real tempo on music with strong off-beats. A higher or lower sensitivity often fixes that. Every fourth
detected beat counts as the start of a bar.

### Synth BPM / routing (Fractal Synth only)

The synth reads the Mandelbrot iteration counts along a line through the middle of the current view and turns
them into notes, four to a beat, with a drum on every beat. Pan or zoom and the tune changes; the tempo is always
**Synth BPM**, and that is what the detector finds. From about 170 BPM up it misses a beat now and then.

- **Route through analyzer** is what makes the slideshow follow it. If it is off, the form says so in yellow.
  Settings saved before [#2402](https://github.com/AloneButUnsober/FracturingFog/issues/2402) may still have it off.
- **Play to speakers** off: silent, but the beats go on.
- On Linux and macOS the synth cannot be heard. It still gives beats and can be recorded.

| Setting | Range | Default |
|---|---:|---:|
| Synth BPM | 30 – 240 | 120 |
| Route through analyzer | — | On |
| Route to speakers | — | On |

### Band weights (formerly the EQ)

Five band weights, 0 – 200 %. Since #2084 they are the yellow handles in the analyzer's band bars (each bar shows that band's live level); drag a handle up or down. **Reset weights** sets all five to 100 %.

| Band | Default % |
|---|---:|
| Bass | 100 |
| Low-Mid | 100 |
| Mid | 100 |
| High-Mid | 100 |
| High | 100 |

Steer which instruments drive the beat detector. Boost Bass to lock onto kick drums; boost High-Mid for cymbal hats.

### Fade × beat

Range 0.10 – 2.00, default 0.75. Cross-fade duration as a fraction of one detected beat. Hard minimum of 120 ms even at high BPM.

At present the value is saved but not used: fades keep the timer lengths, Theme fade and Region fade
([#2403](https://github.com/AloneButUnsober/FracturingFog/issues/2403)).

---

## 8. Worked Audio Scenarios

### Scenario 1 — Dance music, system loopback

- Source: System Loopback
- Sensitivity: 60
- Beats per Theme: 4 (≈ 1 bar)
- Beats per Region: 32 (≈ 8 bars)
- Band weights: Bass 150, others 100
- Theme fade / Region fade: 300 ms (set under On a timer)
- **More Colors** on (up to eight themes per region, so the 32 beats are reached)
- Start Spotify, hit Slideshow.

Result: theme flips every bar, region every 8 bars, all snapped to the kick.

### Scenario 2 — Ambient drone, microphone

- Source: Microphone
- Sensitivity: 80 (drones are subtle)
- Beats per Theme: 16
- Beats per Region: 64
- Band weights: Bass 80, Low-Mid 120, Mid 120, High-Mid 100, High 80
- Time per region: 120 s or more, so the timer does not cut in first
- Theme fade / Region fade: 4000 ms (long cross-fades match the mood)

### Scenario 3 — Showcase video that can be repeated

- Pick a region whose parameters follow the music, or apply a recipe and save the region.
- Render it from the file, not from the screen:
  `--batch --mode video --region "<name>" --audio music.wav --seconds 60 --out show.mp4`
- Every frame reads the music at its own time, so the same file gives the same video every run, however slow
  the machine is.

A slideshow works too: `--batch --slideshow "<preset>" --audio music.wav`. There the music drives the regions'
parameters, not the transitions, which stay on the preset's timer.

No music at hand? Pick **Fractal synth** (Synth BPM 110), press **● Record** in Fractured Waves for as long as the
video, and use that file.

### Scenario 4 — Live VJ set, audio file

- Source: Audio File → pick the next track
- Sensitivity: 50
- Beats per Theme: 4
- Beats per Region: 16
- Fade × beat: 0.625
- Lock the region with Shift+click Slideshow if you want to focus on one location while themes cycle.

---

## 9. Troubleshooting

**No beats firing.**
- Confirm the source is producing audio (loopback: another app is playing; file: file has started; mic: the Level meter is moving).
- Raise Sensitivity (drag the flux graph's yellow threshold down until the white beat ticks appear).
- Boost the Bass band weight if you're listening to drum music.

**Beats too frequent.**
- Lower Sensitivity (drag the threshold up).
- Reduce Bass / Low-Mid band weights.
- The detector reports onsets, not just downbeats — for pure 4/4 downbeat sync, set Beats per Theme to 4 (≈ 1 bar) rather than 1.

**The region changes before its beat count is reached.**
- It has shown its three themes, or the timer ran out. See [Pacing](#pacing).

**The music has no effect on a Video slideshow.**
- Only Image and Animation slideshows follow the beats ([#2403](https://github.com/AloneButUnsober/FracturingFog/issues/2403)). Parameters bound to the music still move.

**Audio cuts out mid-slideshow.**
- File mode: end-of-file ends silently. Switch source or pick another file.
- Loopback: the source app stopped playing. Restart it.
- Mic: input device changed (e.g., headset unplugged). Reopen Fractured Waves.

**Cross-fades feel wrong tempo.**
- Set Theme fade and Region fade under **On a timer**: 300 ms is snappy, 3000 ms cinematic. *Fade × beat* is
  meant to do this from the tempo, but is not used yet ([#2403](https://github.com/AloneButUnsober/FracturingFog/issues/2403)).

**The Fractal synth makes no sound.**
- Tick **Play fractal synth audio to speakers**. On Linux and macOS it cannot be heard, only followed.

**The Fractal synth plays, but nothing follows it.**
- Tick **Route fractal synth output through analyzer**.

**Slideshow advances on every loopback noise (notification ping, system sound).**
- Lower Sensitivity. The detector is too eager.
- Switch source to a dedicated audio app rather than system loopback if other apps are sharing the output.

**Slideshow audio settings aren't sticking between launches.**
- Make sure you clicked **OK** (commit), not Cancel. The file is `%APPDATA%\FracturingFog\audio-settings.json`.

---

*Slideshow + Fractured Waves Reactive Audio Guide · Fracturing Fog · © 2026*
