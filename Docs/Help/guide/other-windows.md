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

Control Center → Advanced → **App Settings…**. Today it holds one setting: the
**Animation** ceiling, how many animation tracks play at once. A positive value pins the
ceiling on any hardware; 0 uses the default for this computer, shown underneath. Past the
ceiling the most expensive tracks are dropped so playback stays smooth.

## Text art (ASCII FX)

The toolbar's **Terminal** button draws the fractal as text art, and **FX…** beside it
opens this panel: every text-art effect with its own switch and strength. **All off**
clears them. The groups are:

- **Glyph:** Breathe (density pulse), Ramp scroll (shimmer), Grain (glyph jitter) and
  Charset swap, plus the glyph set itself (pick one, from dark to light, or type your own).
- **Colour:** Hue cycle, Saturate, Monochrome tint, Invert, Solarize, Quantize
  (posterize), Dither, Duotone wash and Plasma / fire.
- **Spatial:** Chromatic aberration, Wave / ripple, Drift, Twist swirl, Glitch burst,
  Bloom / glow and Edge / contour.
- **Structural:** Matrix rain, Particles (snow), Vignette, CRT full (barrel and
  phosphor) and CRT scanlines.
- **Transitions:** Typewriter reveal, Dissolve reveal and Frame trails / echo.

The toolbar's **● REC** records the text art. Control Center → Capture → **Text art**
opens this panel too (**Text Art…**) and records it (**Record ASCII…**).

## Big Buttons

Control Center → Windows → **Big Buttons (Kids)**: three large buttons for children.
**Color** picks new random colours, **Place** goes somewhere new, and the third button
starts or stops the picture show (the slideshow). Opening it closes the Control Center.

## Equation Morph

In the User Equation editor, **Morph…** renders a PNG sequence that blends one equation
into another. Pick **Equation A** and **Equation B** (from the cookbook or typed in), the
number of **Frames** and an **Output dir**, then **Start**. Each frame renders
`(1 − t)·(A) + t·(B)` with t going from 0 to 1; **Stop** ends after the current frame.

## Scene debug overlay

In the Scene Editor, **Debug overlay** shows a small panel beside the render: the scene
clock, the current shot (number, name, local time, transition), what it pulls in (region,
theme, animation, lighting) and the camera key segment playing with its timing, easing and
live pose. It refreshes on every tick while the scene plays. Drag it to move
it; double-click to dock it again.
