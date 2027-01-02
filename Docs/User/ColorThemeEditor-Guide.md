---
# Help.Topic keys that open this guide (#2093; moved here from Help/guide/theme-editor.md in #2226)
contexts: [form.theme-editor]
---

# Color Theme Editor — Complete Guide

The Color Theme Editor is Fracturing Fog's modeless live-preview palette authoring tool. This guide covers every control, the persistence model, and 20 worked examples.

> Companion pages: [User Index](_Index.md) · [ColorGen DSL Guide](ColorGen-UserGuide.md)

![Color Theme Editor — new theme, Gradient kind selected.](../Images/dialogs/color-theme-editor.png)

---

## A friendly tour

The picture on screen is made of two layers stacked on top of each other:

1. **The fractal** — a black silhouette of points inside the set, surrounded by points outside it.
2. **The palette** — a paint-by-numbers rule that says "this number of escape steps ⇒ this colour".

The Theme Editor lets you edit that paint-by-numbers rule live, with the fractal repainting itself
as you drag sliders. Nothing you do here changes the math; it only changes how the math is
visualised.

### The three things worth understanding first

| Thing             | Plain meaning                                                                        |
|-------------------|---------------------------------------------------------------------------------------|
| **Colour Stops**  | A list of (position, colour) pairs. The picture fades between them in order.          |
| **Kind**          | Which colouring trick is applied: *Gradient*, *Cycling*, *Phong3D* (faux 3-D), *Pbr3D* (physically based). |
| **Live Preview**  | When the checkbox is ticked, edits appear in the main window within ~150 ms.          |

### Worked example — "Make my own sunset palette in two minutes"

1. Click **Edit** next to the toolbar's Theme picker (or press **`T`**).
2. Pick **Kind = Gradient**.
3. On the gradient bar, double-click to add stops (select one and press Delete to remove it) until there are four:
   - position `0.00` — `#1A0040` (very dark purple)
   - position `0.40` — `#C42E1C` (deep orange-red)
   - position `0.75` — `#FFB347` (warm orange)
   - position `1.00` — `#FFF4B5` (pale yellow)
4. Tick **Live Preview**. The fractal repaints with the sunset.
5. Tweak each stop's position by dragging its handle left/right. Watch the colour zones grow / shrink.
6. Type a name (`Sunset over Mandelbrot`) in **Identity** and click **Save**.
7. The new theme appears in the main *Theme* dropdown — you can pick it any time.

![Seahorse Valley at zoom 10³ painted with the "MS Standard Sunrise" gradient — warm amber filaments on cool blue voids.](../Images/examples/seahorse-sunset.png)

### Worked example — "Sample colours from a photo"

1. Choose **⋯ ▸ Stops from image…** in the editor's header.
2. Pick any JPG / PNG (an album cover, a landscape photo, a fabric swatch).
3. The Image Palette helper opens, samples the photo with k-means in CIELAB colour space, and
   gives you back five evenly-spaced stops.
4. Click **Use as Stops**. The Color Stops list is replaced.
5. Tick **Live Preview** — the fractal now wears the photo's palette.

> [!TIP]
> The Image Palette helper sorts stops by hue, then by lightness. If you want a *cooler* palette
> from a *warm* photo, swap stops 1↔5 and 2↔4 by dragging their position handles.

### Worked example — "Make the fractal look like polished metal"

1. Open the editor.
2. Switch **Kind = Pbr3D** (physically-based 3-D lighting).
3. **Steepness** = `1.5`. **Ambient** = `0.10`. **Glow exp** = `2.0`, **Glow scale** = `0.4`.
4. Material bands: a single entry with `metallic = 0.95`, `roughness = 0.15`.
5. Drag **K** on the light compass so the key light falls roughly top-left. Set its **Diffuse**
   colour to a warm white `#FFEBD0`.
6. Tick Live Preview. The fractal grows a metallic sheen with crisp specular highlights.

---

## Table of Contents

1. [Opening the Editor](#1-opening-the-editor)
2. [Layout](#2-layout)
3. [Identity Section](#3-identity-section)
4. [Kind Selector](#4-kind-selector)
5. [Color Stops](#5-color-stops)
6. [Randomize — Random Theme Generator](#6-randomize--random-theme-generator)
7. [Cycle Speed](#7-cycle-speed)
8. [3D Lighting (Phong + PBR)](#8-3d-lighting-phong--pbr)
9. [Phong3D Extras](#9-phong3d-extras)
10. [Pbr3D Extras](#10-pbr3d-extras)
11. [In-Set Color](#11-in-set-color)
12. [Post-FX Defaults](#12-post-fx-defaults)
13. [Live Preview + Actions](#13-live-preview--actions)
14. [Image Palette Helper](#14-image-palette-helper)
15. [JSON Schema](#15-json-schema)
16. [Worked Examples](#16-worked-examples)
17. [Tips + Troubleshooting](#17-tips--troubleshooting)

---

## 1. Opening the Editor

Three entry points:

- Toolbar **Edit** button next to the Theme picker.
- Control Center ▸ Look ▸ Colour theme ▸ **Edit…**.
- Hotkey `T`.

The editor seeds from the currently-selected theme. Cancel-without-Save restores the previously active theme on close — your live preview edits don't pollute the library.

The window is modeless and previews live into the main render. It is bound to
`ColorThemeEditorViewModel` and works only through the shell's `IColorThemeService` bridge, never
touching the renderer or the on-disk theme store directly.

---

## 2. Layout

The editor (#2068, design boards 12 / 13) picks one of three layouts from its own width. The
**gradient bar** is on top in every layout.

```
Docked studio (≥ 1500 px, or "Dock render here")
┌ Name · edited · Category · Kind ─────────────── Live  Revert  Apply  Save  ⋯ ┐
│ Library        │ Preview on [Current view ▾]   A | B compare  ⧉ Float │ Kind  (7 buttons)│
│ ⌕ search       │                                                      │ kind sections    │
│ All ★ Mine Kind│              live render (drag / scroll here)        │ 3D lighting:     │
│ CATEGORY       │                                                      │  compass K F R   │
│ ▬ theme  kind  │ Gradient  ▁▂▅▇▅▂▁ (histogram)                        │  Key Fill Rim    │
│ ▬ theme  kind  │ ███████████████████ ◆ stops                          │ Highlights / PBR │
│                │ Stop 3 of 6 · Position · Colour ◎ · Alpha · Midpoint │ ▸ Cycle          │
│ Random theme   │ Space · Curve · Transfer · Strength · Gamma          │ ▸ In-set, ▸ 2D bg│
│                │                                                      │ ▸ Post-FX ▸ Id.  │
└────────────────┴──────────────────────────────────────────────────────┴──────────────────┘

Floating (900–1500 px): header · gradient bar · [ library | settings | previews,
  Snap render window beside me, Dock render here, Random theme ]
Floating (560–900 px): the same, with the previews and Random theme under the settings
Compact (< 560 px, a workspace panel): header · gradient bar · ‹ [Section · n / N ▾] › ·
  one section at a time (Blend, Kind, Lighting (3D), In-set & background, Cycle, Post-FX,
  Random, Identity, Library)
```

- **Header** — the theme's name, a yellow **● edited** marker once you change something, its
  category and kind; **Live** (preview every edit), **Revert**, **Apply**, **Save** and **⋯**
  (*New theme*, *Copy current*, *Stops from image…*, *Import / Export palette…*,
  *Export JSON…*, *Export C#…*, *Delete from library…*, *Help*). Opening a theme does not mark it edited.
- **Library** — every theme with its swatch, grouped by category; type to search, **Mine**
  shows your saved themes (category *User*), **This kind** the themes of the kind you are
  editing, **★** your favourites; the filters can be combined. Click the **☆** on a row to make a
  theme a favourite (**★**), and again to remove it. Favourites are the same as in the toolbar's
  theme gallery, and count for every kind of a palette (2D, Phong, PBR). Click a theme to open it (you are asked first if you have unsaved changes).
- **Render** — docked: the live render inside the editor with **Preview on** (jump to a saved
  region), **A | B compare** (drag the divider: A = the theme as loaded or last saved, B = your
  edit; A follows pans and zooms until your first edit) and **⧉ Float**. Floating: the
  previews, **Snap render window beside me** and **Dock render here**.
- **Previews** (floating) — four pictures: a live copy of the render, and three saved regions with
  the theme as you have edited it. They follow your edits after a moment. Click one to go to that
  region. **Other regions** shows the next three; regions with a star come first, then those of the
  fractal you are looking at. Left out are regions the theme cannot colour (a gate-colour theme
  shows billiards and other types with outcomes), regions deeper than 10¹², your own equations,
  Sandbox and User Bulb regions, and any region that takes too long. The theme's brightness and
  contrast are in the pictures, *Adaptive* is not.
- **Columns** — drag the bar between two columns to change their widths; double-click it for the
  usual width. The editor remembers them.
- **Kind inspector** — the eight kinds as buttons; only the sections the kind uses are shown.

**Render inside the editor (#2067).** The docked view shows the one live render, calculated at the
docked view's own size (#2467); it does not render a second time, and the main window shows the same
picture, fitted. **Minimise render window** (top right) or `F7` puts the main window away meanwhile, see the
[user guide](Avalonia-UserGuide.md#docked-render-size-2467). Drag, scroll and
double-click on it exactly as on the main window. **⧉ Float** keeps the render in its own window
for the rest of the session; **Dock render here** brings it back (it widens the editor when the
screen allows, and docks from about 920 px on smaller screens). On screens narrower than 1500 px the editor
docks only after **Dock render here**.

---

## 3. Identity Section

| Field | Purpose |
|---|---|
| Name | Library key. Must be unique within `colorthemes.json`. |
| Kind | Gradient / Cycling / Phong3D / Pbr3D |
| Category | Free-form grouping label (used by the right-click sort menu) |
| Description | Optional free-text annotation |
| Max zoom | Optional metadata — UI does not enforce; future-proofing for adaptive theme switching |

**Save behavior:** if the typed Name already exists in the library, the editor prompts to confirm overwrite. Cancel returns to the editor with the existing entry untouched.

**Delete.** **⋯ ▸ Delete from library…** removes the theme from the library, after a question. It
works for your own themes only; a built-in theme cannot be deleted. The colours stay in the editor
as a new theme, so **Save** puts it back.

---

## 4. Kind Selector

| Kind | When to use |
|---|---|
| **Gradient** | Single-pass linear ramp across the iter range. Best for escape-time + distance-estimation maps where the iteration count is roughly monotonic. |
| **Cycling** | Repeats the gradient N times along the iter axis. Best for revealing fine band structure in shallow + medium zooms. |
| **Phong3D** | Cycling gradient + Blinn-Phong directional lighting computed from a synthesized surface normal (the Z component is built from the iter derivative). Gives a relief-mapped look. |
| **Pbr3D** | Cycling gradient + Cook-Torrance physically-based shading + per-band metallic/roughness. Gives a real-material look (chrome, brushed steel, ceramic, glass). |
| **Orbit Trap** | Colours by the closest distance from the orbit to a chosen **Shape**, mapped through the stops by **Scale** / **Power**. **Colour interior** colours the set from its orbit too. The **GaussianPrime** shape (#1634) traps against the Gaussian primes; it adds **Lattice scale** (6 = the built-in *Gaussian Prime Trap*; larger = more, smaller domes), **Tail window** (trap only the last N to 2N−1 iterations before escape, which keeps contrast when zoomed in; 0 = whole orbit) and **Interior by prime hits** (with Colour interior: carve the set into blocks by the share of its cycle on Gaussian primes, as the built-in *Gaussian Prime Hits*). |
| **Categorical** | Per-gate colours for the chaotic-billiard scatterer; stops are the per-gate palette. |
| **Prime Bands** | (#1634) Escape counts that are prime get flat colours by class, every other count the gradient (as Gradient) dimmed by **Others dim**. **Classes**: `Mod4` (1 mod 4 → colour A, 3 mod 4 → B, 2 → special; the built-in *Prime Escape (Gold-Cyan)*), `Mod6` (1 / 5 mod 6, with 2 and 3 special) or `Single`. Colours **A**, **B** and **Special** are colour pickers; left at the built-in's gold / cyan / white they are stored as "default" (empty). |
| **Two Channels** | (#2266) Two quantities at once pick a colour in a square, so the second one shows without being mixed into the first. See [Two Channels](#two-channels) below. |

The kinds are a grid of buttons at the top of the kind inspector. Changing Kind shows / hides the relevant sections (lighting, cycle, orbit trap, prime bands, categorical).

<a id="two-channels"></a>
**Two Channels.** The kind behind Dual Orbit's *Bivariate2D* and *JointEqualised* modes, for every
type. The section shows the square as edited, first channel left to right, second bottom to top.

| Control | What it does |
|---|---|
| **Escape-time** | The two channels on Mandelbrot, Julia and the other escape-time types. `IterationsDistance`: smooth iterations and the distance to the set. `IterationsTrap`: smooth iterations and the orbit's closest distance to **Trap shape** (types that do not sample the orbit use the distance to the set). |
| **Physics** | The two channels on the physics types. `FateTime`: fate and time to it. `AngleTime`: final angle and time. `AngleEnergy`: final angle and the energy drift. `FtleTime` (#2149): how fast launches next to each other part ([chaos indicators](../Help/guide/chaos-indicators.md)), and time. A type without a final angle or that growth rate uses its fate, one without an energy the time. |
| **Palette** | `Corners`: a square blended in OkLab between four corner colours (the pickers sit at the corners). `GradientByLightness`: the stops along the first channel, their brightness from the second. |
| **Equalise both channels** | Replaces each channel by its rank among the pixels of the picture, so every part of the square is used about equally. The adaptive contrast slider then changes nothing. |
| **Middle at** | Without equalising: the iteration count, and the distance in pixels (trap: hundredths of a plane unit), that land on the middle of the axes. Escape-time types only. |

Good to know:

- A final angle runs from one side of the square to the other and back over a turn, so there is no
  seam; angles that mirror each other share a colour.
- Equalising works on the Mandelbrot, escape-time and transcendental Julia types and the physics
  types. User Equation, Newton, Billiard Rays, Chaotic Billiard, Wada Mirror Spheres and User System
  Volume draw the theme without it.
- An equalised picture depends on the whole frame: the colour of a point can change as you pan, and
  frames of a video are ranked one by one. Such a picture is not split over a cluster, and adaptive
  anti-aliasing smooths every pixel instead of only the edges.
- Built-in: *Two Channels - Blue Amber*, *- Equalised*, *- Orbit Trap* and *- Hue by Lightness*.
  Their corner colours stay apart under protan, deutan and tritan colour vision.
- `--batch --theme "Two Channels - Equalised"` and the Command panel draw the same picture; a saved
  theme of your own goes by its name.

**Categorical themes on the physics types.** A Categorical theme (and the built-in *Billiard - …*
themes) also colours the fates of the physics types: the "gate" is the fate. What its second drive
(*Bounce shade*, *Bounce cyclic*, *Path length*) shows depends on the type:

| Type | "Bounces" | "Path length" |
|---|---|---|
| Chaotic Billiard, Wada Mirror Spheres | reflections | path travelled |
| Hénon-Heiles Basins, User Potential | turning points (up to 64) | log time to the exit |
| Three-Body, Mixmaster, Magnetised Black Hole, Black Hole and Ring (fates) | log time, 0 to 64 at the time limit (Lagrange view: iterations) | the same, 0 to 1 |
| Spinning Binaries | orbits, 0 to 64 at the orbit cap | the same, 0 to 1 |
| User System, User Hamiltonian (#2262) | bands of the time to fate: four per unit of ln(1 + time), times the palette / channel scale (up to 64) | log time to the fate |
| Black Hole Shadows | with *hue = fate* shading: half-turns around the hole; else 0 | the channel, or the delay |

With a type's *Hue = fate, brightness = this channel* switch on (#2262), the bounces are bands of
that channel, four per unit (for an angle: per turn), and the path length is the place in its
brightness cycle.

---

## 5. Color Stops

The stops live on the **gradient bar** (#2068). The bar shows the gradient as the renderer builds
it (with the chosen space, curve, transfer and gamma), one handle under each stop, and — behind
it — a **histogram** of where the current view's pixels land along the gradient, so you can see
which stops matter for this view (**Histogram** toggles it). The histogram matches each pixel to
the nearest gradient colour, so for the 3D kinds and with Post-FX it is an estimate.

| Action | Behavior |
|---|---|
| Click a handle | Select the stop (its handle and a line on the bar turn yellow). |
| Drag a handle | Move the stop (Position). |
| Double-click the bar | Add a stop there, in the colour the gradient has at that point. |
| Delete / Backspace | Remove the selected stop. The editor keeps at least 2 stops. |
| ← / → | Nudge the selected stop by 0.01 (Shift: 0.001). |
| **+ Stop** | Add a stop. |
| Stop row | *Stop n of N* · **Position** · **Colour** (picker) · **◎** (pick from the desktop) · **Alpha** · **Midpoint** (where the blend to the next stop is half-way). |
| **⋯** | *Inspect* (click the render to find the stop for that colour), sample the selected stop from the desktop, stops from an image, import / export a palette. |

The blend between stops follows **Space** (Srgb / OkLab / Hsv), **Curve** (Linear / Cosine /
Cubic / Step) and **Transfer** (Linear / Sqrt / Cubic / Log / Sine), plus **Strength** and
**Gamma** — segmented buttons under the bar (the *Blend* section in the compact panel).

**Position** is normalised to [0, 1]: 0 is the start (low iterations), 1 the end. Past the first
and last stops the colour clamps to them.

**Tip:** for smooth gradients, space stops by perceptual distance, not numeric distance. Two close stops in dark regions look smoother than the same stops evenly placed across the full range.

---

## 6. Randomize — Random Theme Generator

The **Randomise** button (the *Random theme* panel: under the library when docked, under the preview when floating, the *Random* section in the compact panel) generates a complete theme in one click — not just the palette. It always builds a fresh set of colour stops via a golden-ratio hue walk (maximally-spaced hues so no two stops crowd the wheel), then layers on extra randomized settings chosen by the **current Kind** and by the toggle row directly beneath the button.

### What gets randomized

| Area | When |
|---|---|
| Colour stops | Always. |
| Interpolation (Space / Curve / Transfer / Strength / Gamma) | When **Interpolation** is ticked (default on). |
| Cycle settings (offset / density / speed / wrap mode / scale) | Every Kind **except** Gradient. |
| 3D light rig + shared Steepness / Ambient | Phong3D and Pbr3D. Light **colours** only when **Theme light colour** is ticked (default on). |
| Scene 3D lighting colours (Lighting-FX Light 1/2/3) | When **Scene light colour** is ticked (default on) and the editor is over a live view. Independent of Kind. |
| Phong extras (key/fill/rim spec + diff scales) | Phong3D only. |
| PBR lighting mode, glow, and material bands | Pbr3D only. |
| In-set (interior) colour | When **In-set** is ticked (default on). |
| Post-FX defaults (Brightness / Contrast / Adaptive-HE) | When **Post-FX** is ticked (default off). |

Every part can also be left out (#872): the rows without a named switch above follow the switches **Colour stops**, **Cycle**, **Light setup**, **Material** and **Orbit trap** described below, all on by default. To randomise just the lights of a theme you like, leave only **Light setup** and **Theme light colour** on; to randomise just the colours, leave only **Colour stops** on.

### The toggle row

| Control | Default | Effect |
|---|---|---|
| **Random Experimental** | off | Off = *artful* mode: every value stays inside a logical range, and 3D light colours + the in-set colour are pulled from the palette just generated so the result reads as one family. On = *experimental* mode: caps are removed and the generator "goes wild" — full-range colours, wider counts, unconstrained placement. |
| **In-set** | on | Include a random interior colour. Artful mode picks a dark member of the palette family (opaque) so the in-set reads as a recessed pocket; experimental mode allows any colour and any alpha. |
| **Post-FX** | off | Include random Post-FX defaults. Ticking this also ticks the Brightness / Contrast / Adaptive *Use* checkboxes to match (and unticking clears them) so you never have to flip them by hand. Artful mode keeps Brightness/Contrast within ±20 and Adaptive-HE under 50; experimental mode uses the full slider ranges. |
| **Interpolation** | on | Include random Space / Curve / Transfer / Transfer-strength / Palette-gamma. Artful keeps strength and gamma near neutral; experimental spans their full ranges. |
| **Theme light colour** | on | Phong3D / Pbr3D only. Include random diffuse + specular colours for the theme's Key/Fill/Rim light rig. Off keeps each light's current colour while still re-placing the rig and re-rolling intensity/shininess — so you can re-roll the lighting without losing hand-picked light colours. No effect on non-3D Kinds. |
| **Scene light colour** | on | Also randomize the **scene** 3D lighting colours — the live Lighting-FX directional lights (Relief3D / Volumetric), independent of the theme Kind. Off leaves the scene lights' current colours untouched. Only shown when the editor is opened over a live view. |

These switches choose the remaining parts (#872). All are on by default, and a switch shows only for the Kinds that have the part:

| Switch | Kinds | What it randomises |
|---|---|---|
| **Colour stops** | all | The gradient. Off keeps your stops: the artful light, scene-light and in-set colours are then picked from them, and the Description stays as it is. |
| **Cycle** | all but Gradient | Offset, density, speed, wrap mode, scale mode, seamless, sparkle and XOR. |
| **Light setup** | Phong3D, Pbr3D | Light directions and shininess, the rim light on or off, Steepness, Ambient, and Phong3D's specular / diffuse strengths. The light colours have their own switch, *Theme light colour*. |
| **Material** | Pbr3D | Lighting mode, glow and the material bands. |
| **Orbit trap** | OrbitTrap | Shape, scale, power and interior colouring. |

With every part of the current Kind switched off, **Randomise** is disabled.

### Seed and reproducibility

- Every click records the seed used in the **Description** field and writes it into the **Seed** field.
- **Use Seed** (default off): while off, the Seed field is greyed out and each click draws a fresh seed — so repeated clicks keep producing new themes. Tick **Use Seed** to enable the field; the next click uses the value you enter.
- The same seed with the same toggles, Kind, and Experimental state reproduces an identical theme. A single seeded RNG drives every step in fixed order, so changing any of those inputs changes the result.

> [!TIP]
> Found a random theme you like? Its seed is already in the Seed field and the Description. Tick **Use Seed**, then flip **Random Experimental** on and off (or switch Kind) to explore controlled variations around the same starting point.

> [!NOTE]
> Randomize replaces the current stops and the settings it covers. Untick a scope toggle (In-set, Post-FX, Interpolation, Theme light colour, Scene light colour) to protect those sections from being overwritten.

---

## 7. Cycle Speed

Active for Cycling / Phong3D / Pbr3D kinds.

`Speed = 0.02` ≈ one full gradient cycle every 50 smoothed-iter units. Higher speed = more bands, tighter rings. Typical range 0.005 – 0.2.

For Phong3D + Pbr3D, the cycle controls the **base albedo** banding only — the lighting overlays on top, so a moderate cycle (0.02–0.05) usually reads better than a frantic high cycle.

---

## 8. 3D Lighting (Phong + PBR)

Shared parameters between Phong3D and Pbr3D kinds:

| Parameter | Purpose | Typical range |
|---|---|---:|
| Steepness | Z-scale on the synthesized normal. Higher = more relief depth; negative = inverted relief. | 0.5 – 4.0 |
| Ambient | Base illumination before lighting. 0 = pitch-black shadows. | 0.0 – 0.3 |

### Lights

**Aim the lights on the compass** (#2068): the compass is a top-down view (up = +Z, right = +X,
the centre = straight down). Drag **K**, **F** or **R** to aim that light; the distance from the
centre sets how far it leans from vertical, and its length and up / down side are kept. Grabbing
a handle also opens that light's tab. **Key / Fill / Rim** tabs show one light at a time (the box
on the Rim tab turns the rim light on). Each light carries:

| Field | Description |
|---|---|
| Diffuse | Colour picker (◎ picks from the desktop). Bright key, dim fill is typical. |
| Specular | Colour of the highlight (picker + ◎). White / warm for key, cool for fill. |
| Shininess | Specular exponent (slider). 1 = matte, 256 = chrome. |
| Direction X / Y / Z | The light vector, typeable (the compass writes these). |

**Key Light** is the strong, often warm primary. **Fill Light** is the dim, often cool sim of sky / bounce. **Rim Light** (optional) is a back-light that highlights silhouette edges.

A balanced 3-point setup: Key 1.0 / Fill 0.4 / Rim 0.3.

---

## 9. Phong3D Extras

Phong3D exposes five per-light scale factors on top of the shared 3D-lighting block, letting you dial each light's diffuse / specular contribution independently for atmospheric accent (e.g., a cyan fill halo opposite the warm key spec).

| Field | Purpose | Typical range |
|---|---|---:|
| Key spec | Specular strength of the Key light. | 0.4 – 1.2 |
| Fill spec | Specular strength of the Fill light. | 0.1 – 0.5 |
| Fill diff | Diffuse strength of the Fill light. | 0.2 – 0.6 |
| Rim spec | Specular strength of the Rim light (only when Rim is enabled). | 0.5 – 1.5 |
| Rim diff | Diffuse strength of the Rim light (only when Rim is enabled). | 0.1 – 0.4 |

Leave them near their defaults for a balanced rig; push a single value when you want one light to dominate.

---

## 10. Pbr3D Extras

Pbr3D uses a Cook-Torrance BRDF with a GGX normal-distribution function and Smith geometric occlusion. Material parameters drive the BRDF:

| Field | Purpose | Range |
|---|---|---:|
| Lighting mode | `PBRRealistic` (filmic curve) / `PBRBright` (pre-multiplied radiance for a punchier sci-fi look) | enum |
| Glow exp / scale | Additive emission near escape (t → 1). | 0–10 / 0–5 |
| Material bands | List of `(start t, end t, metallic, roughness)` tuples. Lets you make the cardioid matte ceramic while the filaments turn chrome. | per-band |

Material bands are evaluated in declared order — the first band whose `(start, end)` contains the current t wins. Out-of-range t falls back to a default (metallic 0, roughness 0.5).

---

## 11. In-Set Color

*In-set & surround* (folded in the docked inspector, a section of its own when floating or
compact). When the **Override** checkbox is ticked, the picker sets the colour for points that
never escape (the cardioid + bulbs) and **In-set alpha** its opacity. **Surround colour** (with
its own Override) colours the flat disc seen when zoomed out past the escape radius. The 2D
**Background** (Checkerboard / SolidColor / Gradient / Image / Transparent, two colour pickers
and an image path) is the view's background, shared with Params ▸ Interior. To save a file with one plain colour
behind every see-through pixel, use **Flatten over a colour** in the Poster form or `--flatten` in a batch command.

Default behavior (override off) draws the in-set with opaque black. Useful overrides:
- Dark navy `(8, 12, 32)` to keep contrast without harshness.
- Very-dark hue-matched color taken from the gradient's tail — keeps the in-set from popping visually.
- A partial alpha — the interior alpha **is** honored (per-theme, #96): below 255 the in-set composites over the 2D interior background, and the global `InteriorAlpha` knob multiplies this value. The swatch previews the authored alpha so a translucent interior reads as faded.

---

## 12. Post-FX Defaults

Per-theme defaults for the three Post-FX sliders.

When you select this theme from a combo, the renderer snaps each slider to the corresponding default — **unless** that slider's Lock checkbox is ticked. Locking lets you preserve a global brightness preference across theme browsing.

| Field | Range | Default |
|---|---:|---:|
| Brightness | −100 … +100 | 0 |
| Contrast | −100 … +100 | 0 |
| Adaptive | 0 … 100 | 0 |

---

## 13. Live Preview + Actions

Header buttons, with the rest in the header's **⋯** menu (#2068):

| Action | Behavior |
|---|---|
| Live | Edits push to the main render via 150 ms debounce. Drag freely; the calculator re-runs once per debounced commit. |
| Apply | Force a push regardless of live-preview state. |
| ⋯ ▸ New theme | Discard edits; start from a fresh Gradient (2 stops, black → white). |
| ⋯ ▸ Copy current | Start a new theme from the one being edited ("Copy of …"). |
| Revert | Reload from the last source theme name. |
| Save | Validate Name + ≥ 2 stops, upsert into `colorthemes.json`. Prompts to confirm overwrite if the name already exists. |
| ⋯ ▸ Export JSON… | Write a single-theme JSON array to disk. |
| ⋯ ▸ Export C#… | Write a compilable `ColorThemeData` C# class via `ColorThemeCsExporter`. Drop the file into `Models/ColorSchemes/Generated/` and rebuild to ship as built-in. |
| ⋯ ▸ Stops from image… | Open the Image Palette helper. |

---

## 14. Image Palette Helper

Sample any PNG / JPG / BMP, get a 5-stop palette via k-means clustering in CIELAB color space, loaded straight into the Color Stops list. It opens from **From Image…** here and from the ColorGen Editor.
Useful for matching real-world references (an album cover, a photograph, a product shot).

| Control | Purpose |
|---|---|
| Source image | Click to browse. Loads + downsamples for analysis. |
| Cluster count | 2 – 16 centroids. Default 5. |
| Sort | By hue / by lightness / by frequency. |
| Sample bias | Center / Edges / Uniform — bias which pixels feed the kmeans. |
| Use as palette | Load the centroids as Color Stops. |

Tip: pick a source image whose mood matches your fractal target. A sunset photo for a warm Mandelbrot, a CT scan for a sci-fi Mandelbulb.

---

## 15. JSON Schema

The library is `%APPDATA%\FracturingFog\colorthemes.json`; the shipped seed is
`<install>\Resources\ColorThemes\colorthemes.json`.

Each entry in `colorthemes.json` is a single `ColorThemeData` object. Field omission follows `WhenWritingNull` — null fields disappear entirely.

```json
{
  "name": "My Theme",
  "kind": "Phong3D",
  "category": "Custom",
  "description": "Warm dusk shading",
  "maxZoom": 1e20,
  "stops": [
    { "position": 0.0, "r": 8,   "g": 4,   "b": 16  },
    { "position": 0.4, "r": 255, "g": 80,  "b": 16  },
    { "position": 1.0, "r": 255, "g": 230, "b": 180 }
  ],
  "cycleSpeed": 0.03,
  "lighting": {
    "steepness": 1.6,
    "ambient": 0.12,
    "keyLight": {
      "dir": { "x": 0.4, "y": 0.6, "z": 0.7 },
      "diffuse": { "r": 1.0, "g": 0.9, "b": 0.8 },
      "specular": { "r": 1.0, "g": 1.0, "b": 1.0 },
      "shininess": 64
    },
    "fillLight": { ... },
    "rim": null
  },
  "inSet": null,
  "postFxDefaults": {
    "brightness": 0,
    "contrast": 10,
    "adaptive": 0
  }
}
```

Pbr3D entries add a `pbrExtras` block with `lightingMode`, `glowExp`, `glowScale`, and a `materialBands` array.

**Colour options (optional, all kinds).** Omit for the historical look:

| Field | Values | Default | Effect |
|---|---|---|---|
| `interpolationSpace` | `Srgb` / `OkLab` / `Hsv` | `Srgb` | Colour space the gradient blends stops in. `OkLab` = perceptually smooth mid-tones; `Hsv` = shorter-arc hue sweep. Zero render cost (baked into the LUT). |
| `interpolationCurve` | `Linear` / `Cosine` / `Cubic` / `Step` | `Linear` | Segment blend shape. `Cosine` eases at both stops; `Cubic` = Catmull-Rom spline through stops (sRGB); `Step` = hard bands. |
| `transferFunction` | `Linear` / `Sqrt` / `Cubic` / `Log` / `Sine` | `Linear` | Remaps the mapping scalar before lookup (Ultra-Fractal "transfer"). `Log`/`Sqrt` spread deep detail; `Cubic` compresses shadows. Gradient + Cycling only. |
| `transferStrength` | float `[0,1]` | `1` | Blends identity↔`transferFunction`. |
| `paletteGamma` | float `[0.2,3]` | `1` | Per-theme gamma baked into the LUT (`out = in^(1/gamma)`). `>1` lifts shadows/brightens, `<1` darkens. Zero render cost; compounds with the live image-gamma slider. |
| `colorOffset` | float | `0` | Phase rotation of the palette along the iteration axis (Cycling / Phong3D / Pbr3D). |
| `colorDensity` | float | `1` | Frequency multiplier — how many cycles fit, independent of `cycleSpeed`. |
| `wrapMode` | `Repeat` / `PingPong` / `Clamp` | `Repeat` | Boundary behaviour. `PingPong` mirrors so there is no 1→0 seam. |
| `gaussianLatticeScale` / `gaussianTailBlock` / `gaussianInteriorHits` | float `[0.5,16]` / int (0 = whole orbit) / bool | `6` / `10` / `false` | Orbit Trap kind with `trapShape: "GaussianPrime"` (#1634): lattice scale, tail window, interior by prime hits. |
| `primeModulus` / `primeCompositeDim` / `primeColorA`, `primeColorB`, `primeColorSpecial` | `Single` / `Mod4` / `Mod6`; float `[0,1]`; `{R,G,B}` or omitted | `Mod4` / `0.25` / built-in colours | Prime Bands kind (#1634): class split, brightness of non-prime counts, prime colours. |
| `twoChannelPalette` / `twoChannelEscape` / `twoChannelPhysics` | `Corners` / `GradientByLightness`; `IterationsDistance` / `IterationsTrap`; `FateTime` / `AngleTime` / `AngleEnergy` / `FtleTime` | the first of each | Two Channels kind (`Bivariate`, #2266): the 2D palette and the channel pairs. |
| `cornerLowLow`, `cornerHighLow`, `cornerLowHigh`, `cornerHighHigh` | `{R,G,B}` or omitted | near-black, blue, amber, near-white | Two Channels: corner colours, named first channel then second. |
| `twoChannelScaleA` / `twoChannelScaleB` / `twoChannelEqualise` | float / float / bool | `6` / `6` / `false` | Two Channels: value at the middle of each axis; equalise both channels over the frame. |
| `scaleMode` | `Iterations` / `FitToRange` | `Iterations` | What the palette cycles over (#1590). `Iterations` = a fixed iteration rhythm (`cycleSpeed`), the classic look. `FitToRange` = density 1 spreads the palette **once over 0..max iterations**, ignoring `cycleSpeed`. Cycling / Phong3D / Pbr3D. |

**When to use `FitToRange`.** Some fractal types scale their value onto 0..max iterations instead of
counting iterations: Lyapunov, Precision Field, the Julibrot Pair fields, Slit Cascade and Talbot Carpet.
With `Iterations`, a theme repeats many times across that range (at 400 iterations HSV wraps 8 times), so
the picture speckles and depends on the iteration count. With `FitToRange` the colours stay the same at any
iteration count. Pair it with **Clamp** for brightness-like values (intensity, dimension, Lyapunov
exponent) and with **Repeat** for phases (one full turn of the palette = one turn of phase, no seam).
The plain **Gradient** kind already maps this way, clamped; `FitToRange` adds density, offset and wrap.

Each entry in `stops` also accepts an optional `midpoint` (float in (0,1),
default `0.5`): the blend midpoint of the segment *starting* at that stop.
Values below 0.5 push the halfway colour toward this stop, above 0.5 toward the
next. Omit (or `0.5`) for a straight blend.

---

## 16. Worked Examples

### Example 1 — Warm Sunset Gradient

- Kind: Gradient
- Stops: (0.0, #0A0613) → (0.3, #4B1B30) → (0.6, #C8521C) → (0.85, #FFA13C) → (1.0, #FFE9A8)
- In-set: override #050308.

### Example 2 — Cool Glacier Cycling

- Kind: Cycling
- Cycle Speed: 0.025
- Stops: (0.0, #050E2B) → (0.4, #1E5780) → (0.7, #C0E6FF) → (1.0, #FFFFFF)

### Example 3 — Twilight Spiral (3-stop)

- Kind: Cycling
- Cycle Speed: 0.04
- Stops: (0.0, #1A0033) → (0.5, #FF5599) → (1.0, #FFFF99)

### Example 4 — Solar Flare Phong3D

- Kind: Phong3D
- Cycle Speed: 0.03
- Stops: (0.0, #100000) → (0.45, #C04000) → (0.85, #FFC050) → (1.0, #FFFFE0)
- Steepness 2.2, Ambient 0.08
- Key Light dir (0.5, 0.6, 0.6), diffuse (1.0, 0.85, 0.55), spec (1.0, 1.0, 1.0), shine 96
- Fill Light dir (-0.4, -0.3, 0.5), diffuse (0.2, 0.3, 0.6), spec (0.4, 0.5, 0.8), shine 32

### Example 5 — Brushed Copper Pbr3D

- Kind: Pbr3D
- Cycle Speed: 0.02
- Stops: (0.0, #110804) → (0.5, #C57033) → (1.0, #FFD79A)
- Lighting mode: PBRRealistic
- Material bands: [(0.0, 0.5, metallic 1.0, roughness 0.4), (0.5, 1.0, metallic 1.0, roughness 0.18)]
- Glow exp 6.0, scale 0.4

### Example 6 — Chrome Filament

- Kind: Pbr3D
- Stops: (0.0, #050505) → (1.0, #FFFFFF)
- Material bands: [(0.0, 1.0, metallic 1.0, roughness 0.05)]

### Example 7 — Domain Coloring Argument

- Kind: Gradient with HSV-cycling color stops (12 stops around the hue wheel)
- In-set: override #000000.

### Example 8 — Phosphor CRT

- Stops: (0.0, #000000) → (0.5, #003B00) → (1.0, #6CFFB1)
- Post-FX defaults: contrast +20, brightness -10.

### Example 9 — Bauhaus Primary

- Kind: Cycling
- Cycle Speed: 0.05
- Stops: (0.0, #E63946) → (0.5, #F1FA8C) → (1.0, #1D3557)

### Example 10 — Inferno-style

- Stops: (0.0, #000004) → (0.25, #420A68) → (0.5, #932667) → (0.75, #DD513A) → (1.0, #FCFFA4)

### Example 11 — Pastel Cotton Candy

- Stops: (0.0, #FFC4D6) → (0.5, #C4B5FF) → (1.0, #B8F0FF)
- Cycle Speed: 0.03

### Example 12 — Topo Map

- Kind: Cycling
- Cycle Speed: 0.08
- Stops: (0.0, #2E512E) → (0.4, #5A8C39) → (0.7, #C9B780) → (1.0, #FFFFFF)
- Repeats every ~12 iter units; reads like elevation rings.

### Example 13 — Iridescent Oil Slick

- Kind: Cycling
- Cycle Speed: 0.06
- Stops: 6 stops cycling through magenta → blue → green → yellow → red → magenta.

### Example 14 — Tron Grid

- Kind: Pbr3D
- Stops: (0.0, #00111A) → (0.5, #00B0E0) → (1.0, #80FFFF)
- Material bands: [(0.0, 1.0, metallic 0.6, roughness 0.25)]
- Glow exp 4.0, scale 1.2

### Example 15 — Vintage Sepia

- Stops: (0.0, #2A1505) → (0.6, #A07550) → (1.0, #F0E0C0)
- Post-FX defaults: contrast +5.

### Example 16 — Ice Cave

- Kind: Phong3D
- Cycle Speed: 0.025
- Stops: (0.0, #051F3B) → (0.5, #7EB5E0) → (1.0, #FFFFFF)
- Steepness 1.8, Ambient 0.15

### Example 17 — Volcanic Glass

- Kind: Pbr3D
- Stops: (0.0, #050505) → (0.7, #4B0010) → (1.0, #FF7050)
- Material bands: [(0.0, 0.7, metallic 0.0, roughness 0.6), (0.7, 1.0, metallic 0.0, roughness 0.05)]
- Glow exp 3.0, scale 0.8

### Example 18 — Watercolor

- Stops: (0.0, #F4E9DC) → (0.5, #B8D8E5) → (1.0, #D4A5A5)
- Post-FX defaults: brightness +10.

### Example 19 — Ultra-Violet

- Kind: Cycling
- Cycle Speed: 0.07
- Stops: 4 stops (#000033 → #6633CC → #CC33FF → #FFFFFF) repeated.
- Pair with Adaptive = 80 for psychedelic deep-zooms.

### Example 20 — Mono Ink

- Stops: (0.0, #FFFFFF) → (0.5, #777777) → (1.0, #000000)
- Cycle Speed: 0.04
- Useful for distance-estimation maps where shape, not color, is the goal.

---

## 17. Tips + Troubleshooting

**Live preview lagging.** Lower Cycle Speed temporarily, or untick Live preview and use Apply between edits.

**Banding visible at deep zoom.** Increase iteration count (Floating Menu → Iter), or raise Quality. The palette only colors what the calculator computes; bands appear when iter is too low for the depth.

**Phong3D looks plastic.** Drop Specular RGB and raise Roughness — actually, switch to Pbr3D and use the material band system. Phong's specular model lacks the energy conservation that makes PBR materials look ""real.""

**Pbr3D too dark.** Raise Ambient to 0.15–0.2, switch Lighting mode to PBRBright, or push the glow scale.

**In-set color washes out the rest.** Untick the override; the default opaque-black tends to read better. If you must override, pick a desaturated low-luma color.

**Save button silently overwrites.** As of v0.6.2, the overwrite confirmation prompt prevents accidental clobbering. If you're not seeing the prompt, the typed name doesn't match any existing user theme — Save proceeds as an insert.

**My theme disappears after reload.** Built-in themes don't write to `colorthemes.json`; only user-saved themes do. Use Save to Library, not Export JSON, for persistence.

**Image Palette returns washed-out colors.** Bias toward Edges or pick a more saturated source image. K-means clusters in CIELAB; pure-grey source images give a grey palette.

---

*Color Theme Editor Guide · Fracturing Fog · © 2026*
