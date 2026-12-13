---
id: guide/theme-editor
title: Theme Editor
aliases: [EditorText, Theme Editor]
category: guide/colour
contexts: [form.theme-editor]
related: [User/ColorThemeEditor-Guide.md]
types: []
actions: [theme-editor]
---

# Theme Editor

## Color Theme Editor

A modeless floating window that lets you create new color themes from
scratch or edit existing ones, with live preview into the main render
window. Bound to ColorThemeEditorViewModel; runs entirely off the
ShellViewModel's IColorThemeService bridge — no direct touches to the
renderer or the on-disk theme store.

```text
Open via:
  • Toolbar → "Edit Theme" button
  • Floating Menu → Color Themes → "Edit Theme…"
  • Hotkey "T"
```

The editor seeds from the currently-selected theme. Cancel-without-Save
restores the previously-active theme on close.

## Window Layout

```text
  Left column   Target (region + base theme), Identity (name, kind,
                category, description, max-zoom), Kind selector,
                Color Stops list, Cycle speed, In-Set color override,
                Post-FX defaults, action buttons.
  Right column  3D Lighting (Phong + PBR shared params: steepness /
                ambient / direction / colours / specular / shininess),
                Phong3D extras (key + fill + rim), Pbr3D extras
                (lighting mode, glow exp / scale, material bands).
```

Sections collapse / expand depending on the selected Kind so unused
controls are hidden.

## Theme Kinds

```text
  Gradient   Linear multi-stop interpolated palette stretched once
             across the iteration range. Best for escape-time +
             distance-estimation work.
  Cycling    Same gradient repeated N times along the iteration axis.
             CycleSpeed controls N (default 0.02 ≈ one cycle every
             50 smoothed iter units).
  Phong3D    Cycling gradient + Blinn-Phong directional lighting
             from a synthesised surface normal (Z = iter-derivative).
             Key + Fill + optional Rim lights.
  Pbr3D      Cycling gradient + Cook-Torrance physically-based
             lighting. Material bands let you switch metallic /
             roughness per iter range. Optional glow.
```

## Color Stops

```text
  Position   Normalised [0, 1]. 0 = start (low iter), 1 = end.
  Swatch     Click to open a colour picker. RGB / hex entry also OK.
  Add / Del  Insert above, delete selected.
  Drag       Reorder by dragging the position handle.
  Minimum 2 stops required. Linear interpolation between consecutive
  stops; outer stops clamp.
```

## Randomize (Random Theme Generator)

The "Random" button (dice icon) generates a whole theme in one click,
not just the palette. It always rebuilds the colour stops via a
golden-ratio hue walk, then adds extra randomized settings chosen by
the current Kind and by the toggle row beneath the button:

```text
  Colour stops   Always.
  Interpolation  Space / curve / transfer / strength / gamma. Toggle
                 "Interpolation" (default on).
  Cycle          Offset / density / speed / wrap. All Kinds but Gradient.
  3D light rig   Phong3D + Pbr3D (placement, colours, shininess,
                 steepness, ambient; rim included at random).
  Phong extras   Phong3D only (key/fill/rim spec + diff scales).
  PBR            Pbr3D only (lighting mode, glow, material bands).
  In-set colour  Toggle "In-set" (default on).
  Post-FX        Toggle "Post-FX" (default off).

Toggles:
  Random Experimental  Off = artful: values stay in logical ranges and
                       light / in-set colours are pulled from the
                       generated palette. On = experimental: caps removed,
                       full-range randomness.
  In-set               Include a random interior colour (artful = a dark
                       palette-family colour, opaque).
  Post-FX              Include random Brightness / Contrast / Adaptive-HE.
                       Ticking it also ticks the three Use-* Post-FX
                       checkboxes to match. Artful caps B/C at +/-20 and
                       Adaptive-HE under 50.
  Interpolation        Include random interpolation settings.

Seed / reproducibility:
  Each click records the seed in the Description and the Seed field.
  "Use Seed" off (default): the Seed field is disabled and a fresh seed
  is drawn each click. On: the field value drives the next click. Same
  seed + toggles + Kind + Experimental state reproduces the exact theme.
```

## 3D Lighting (Phong3D + Pbr3D)

```text
  Steepness   Z-scale on the synthetic surface normal. Higher =
              more relief. Negative = inverted relief.
  Ambient     Base illumination before lighting. 0 = pitch black
              shadows; 0.15 is typical.

  Key Light   Strong, often warm: Direction (X / Y / Z), Diffuse
              RGB, Specular RGB, Shininess (exponent 1 – 256).
  Fill Light  Dim, often cool: same fields. Sims sky / bounce.
  Rim Light   Optional back-light for silhouette highlight.
```

## Pbr3D Extras

```text
  Lighting mode    PBRRealistic | PBRBright. PBRBright pre-multiplies
                   incoming radiance for a punchier sci-fi look.
  Glow exp / scl   Additive emission curve near escape (t → 1).
  Material bands   List of (start t, end t, metallic, roughness)
                   tuples. Lets you make the cardioid look matte
                   while filaments stay chromed, for example.
```

## In-Set Color

Override the in-set fill (default opaque black). Useful when the
gradient's tail is dark and "black holes" would visually merge. The
override carries an alpha channel: below 255 the interior composites
over the 2D interior background (per-theme, #96), multiplied by the
global InteriorAlpha knob.

## Post-FX Defaults

Per-theme defaults for Brightness / Contrast / Adaptive. Applied
automatically when you switch to this theme — unless the relevant
slider's Lock checkbox is ticked, in which case the current value
is preserved.

## Live Preview & Actions

```text
  Live preview   When ticked, edits push to the main render via a
                 150 ms debounce. Drag freely; calculator re-runs once.
  Apply          Force a push regardless of live-preview state.
  New Blank      Discard edits, start from a fresh Gradient
                 (black → white, two stops).
  Revert         Reload from the last source theme name.
  Save to Library
                 Validates Name / ≥ 2 stops, then adds or replaces a
                 user theme in %APPDATA%\FracturingFog\colorthemes.json.
                 If the typed name already exists, a confirmation
                 prompt appears before overwriting.
  Export JSON…   Writes a single-theme JSON array to disk.
  Save C#…       Writes a compilable C# class via the shared
                 ColorThemeCsExporter so the theme can ship built-in.
  From Image…    Sample a user-supplied bitmap (PNG / JPG) and
                 generate a 5-stop palette via KMeans clustering.
                 Loads straight into the Color Stops list ready to
                 tweak. (See Image Palette helper.)
```

## Image Palette Helper

A small sibling dialog accessible from "From Image…" and from the
toolbar's ColorGen Editor. Loads an image, samples N centroids via
k-means in CIELAB space, returns them sorted by hue. Useful starting
point for matching real-world references (album cover, photograph,
product shot).

## File Format

```text
  Library file:  %APPDATA%\FracturingFog\colorthemes.json
  Source seed:   <install>\Resources\ColorThemes\colorthemes.json

  Each entry is a single ColorThemeData object emitted via
  WhenWritingNull semantics — anything left null in the editor is
  omitted from the JSON entirely.
```

## See Also

```text
  Docs\ColorGen-UserGuide.md         Algorithmic DSL palette authoring
  Docs\ColorThemeEditor-Guide.md     Full walkthrough + 20 worked examples
```

## See also

- [ColorThemeEditor Guide](../../User/ColorThemeEditor-Guide.md)
