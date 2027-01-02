---
id: guide/other-windows
title: Other windows
aliases: [App Settings, ASCII FX, Text art, Big Buttons, Equation Morph, Scene debug overlay]
category: guide/using
contexts: [form.app-settings#app-settings, form.ascii-fx#text-art-ascii-fx, form.big-buttons#big-buttons, form.equation-morph#equation-morph, view.scene-debug#scene-debug-overlay]
related: [User/Avalonia-UserGuide.md]
types: []
---

# Other windows

Smaller windows that don't have a guide of their own.

## App Settings

Control Center → System → **App Settings…**. It holds the **Animation** settings.

**Animated-param ceiling:** how many animation tracks play at once. A positive value pins
the ceiling on any hardware; 0 uses the default for this computer, shown underneath. Past
the ceiling the most expensive tracks are dropped so playback stays smooth.

**Play region animations from a look-ahead cache** (off by default, #2198). When you recall
a region that has an animation, the next frames are rendered in the background and played
from memory. While the loop fills, the animation plays at its own speed: every 32nd frame
is cached first, then the frames halfway between, and so on, so you see the whole animation
in steps after the first pass and it gets smoother with each. Once the whole loop is cached
it plays at full speed with no more rendering: a heavy physics animation that renders one
frame every second or two then plays at 30 frames a second. The status bar shows which pass
is ready, how long until full speed, and the frame size used.

- **When a frame is not ready:** applies only to an animation with no loop (its tracks never
  line up again) or one too long for the budget even at a quarter size. *Wait for it* holds
  the picture until the next frame is rendered, so the animation stays smooth but slower
  than real time. *Skip it* keeps real time and skips frames that are not ready yet.
- **Render cached frames:** *As the live view* (the default) renders each frame the way
  the live view plays the animation: a physics family traces in the live precision, on the
  GPU when GPU compute (`Ctrl+G`) is on, which is what makes the cache fast on a strong
  graphics card. *As a batch video* renders the exact frame `--batch --animation` writes
  (full precision, the region's own GPU render switch): slower, often far slower for the
  physics families, but the frames match a saved video pixel for pixel.
- **Cache budget (MB, 0 = auto):** the most memory the cache may use. 0 (the default) uses a
  quarter of this computer's memory, at most 16 GB; the line underneath shows the size and
  how many 1920x1080 frames it holds. Most built-in animations loop every 25 seconds, 750
  frames at 30 frames a second, about 6 GB at 1920x1080. When a loop does not fit at the
  window's size, its frames are cached smaller (down to a quarter of the window's width) and
  scaled up on screen, so the whole loop still fits; the status bar says the size used. A
  loop that does not fit even then is played straight: frames behind the playhead are
  dropped to make room and rendered again on the next pass.
- **Frames per second:** the frame rate of cached playback. Frame *k* is the animation at
  *k* / fps seconds, the time a batch video (`--batch --animation`, `--fps`) renders it at.

Any change to the view or a setting (pan, zoom, theme, a parameter, the window size)
starts a fresh cache, and no frame of the old settings is shown after the change. The
animation's loop is the time after which all its tracks are back at the start together;
when that is not a whole number of frames, the animation plays straight with look-ahead
only.

The cache is used only for an animation that a recalled region plays. Slideshows, scenes,
videos and the Animation Editor's live preview play live as before, and starting one stops
the cache. Views with Relief 3D play live, because the relief reads the frame on screen.
The cached frames are rendered like a saved image at the window's size, so screen overlays
(grid, watermark) are not drawn over them.

## Text art (ASCII FX)

The toolbar's **Terminal** button draws the fractal as text art, and **FX…** beside it
opens this panel: every text-art effect with its own switch. The title says how many are on.

| Part | What it does |
|---|---|
| Find effect | Shows the effects with this in their name; the name of a group shows the whole group. |
| Preset | A combination of effects: the built-in ones, then your own. The toolbar has the same list. It says *Custom* when the effects are not those of a preset. |
| Save preset… | Saves all effects and their values under a name. The name of a preset of yours replaces it. |
| Delete… | Deletes the chosen preset. It is there for your own ones only; the effects stay as they are. |
| Only on (n) | Leaves out the effects that are off. |
| Preview | The effects on a small copy of the picture, while the picture itself is not shown as ASCII. In the Terminal and Split views you see them on the picture, and the preview is hidden. |
| All off | Turns every effect off and sets the values back. |

A row has the switch and the name of an effect. Where the effect has a value, there is a slider and a field to
type it in. A row whose effect is on is highlighted. In a wide window (from 560 px) the range of the value is
beside it. Each group says how many of its effects are on, also when it is closed. The groups are:

- **Glyph:** Breathe (density pulse), Ramp scroll (shimmer), Grain (glyph jitter) and
  Charset swap, with the glyph set to use (pick one, or *Custom…* to type your own from dark to light).
- **Colour:** Hue cycle, Saturate, Monochrome tint, Invert, Solarize, Quantize
  (posterize), Dither, Duotone wash and Plasma / fire. *Snap to ANSI-16* belongs to Quantize: it takes
  the 16 terminal colours.
- **Spatial:** Chromatic aberration, Wave / ripple, Drift, Twist swirl, Glitch burst,
  Bloom / glow and Edge / contour.
- **Structural:** Matrix rain, Particles (snow), Vignette, CRT full (barrel and
  phosphor) and CRT scanlines.
- **Transitions:** Typewriter reveal, Dissolve reveal and Frame trails / echo. *Reveal time* is for the
  first two.

A preset also keeps what has no control here, such as the amber of *Amber Terminal*; it stays while you change
other effects, until *All off* or another preset. **Hue**, **CRT** and **Breathe** in the toolbar are the same
switches as Hue cycle, CRT scanlines and Breathe here. Your presets are in `asciifxpresets.json` in FF's data folder.

The toolbar's **● REC** records the text art. Control Center → Capture → **Text art**
opens this panel too (**Text Art…**) and records it (**Record ASCII…**).

## Big Buttons

Control Center → Windows → **Big Buttons (Kids)**: three large buttons for children.
**Color** picks new random colours, **Place** goes somewhere new, and the third button
starts or stops the picture show (the slideshow). Opening it closes the Control Center.

## Equation Morph

In the Equation Studio (the editor of the User Equation type), **Morph…** blends one equation into another, as a
video or a picture sequence. Frame by frame it draws `(1 − t)·(A) + t·(B)`, with t going from 0 to 1.

**A** starts as the equation in the editor. Choose A and B from the list (the current equation, the examples, your saved
equations), with **Examples…**, or type them. The settings of the Equation Studio, such as the escape radius, *Bail if*
and the start value, count for every frame; those of an example or a saved equation are not taken along.

**Preview** shows six frames at the live view, and follows it when you move. Click a frame, or use the slider or the
field, to choose a t. **Show t on render** draws that blend on the live render; it goes back to your equation when
you turn it off, edit the equation or close the panel.

**Output**

| Control | What it does |
|---|---|
| Frames | How many frames. The first is A and the last is B. Next to it: how long the video plays. |
| Output profile | The format, quality, size and frame rate: MP4, WebM, MKV, GIF or a PNG sequence. It is the profile that the slideshow and Video Zoom use too. |
| Folder | Where the output goes: the profile's folder, or another one for this morph. |
| ▶ Start | Draws the frames beside the live render, at the size of the render window, and writes them. The render stays free while it works. With Relief 3D and stereo on, the video is side by side. |
| Stop | Ends it. The frames drawn so far are written. |
| Copy as command | Copies the batch command of the picture at t. A whole morph has no batch flag yet (#2495). |

If the output cannot be written, the frames are kept and the panel says where they are.

## Scene debug overlay

In the Scene Editor, **Debug overlay** shows a small panel beside the render: the scene
clock, the current shot (number, name, local time, transition), what it pulls in (region,
theme, animation, lighting) and the camera key segment playing with its timing, easing and
live pose. It refreshes on every tick while the scene plays. Drag it to move
it; double-click to dock it again.
