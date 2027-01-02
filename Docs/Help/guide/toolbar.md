---
id: guide/toolbar
title: Toolbar
aliases: [ToolbarText, Toolbar]
category: guide/using
contexts: [toolbar, status.badges#badges-2272]
related: [User/Avalonia-UserGuide.md]
types: []
---

# Toolbar

## Top Toolbar

The Avalonia MainWindow's top toolbar surfaces the controls you reach
for most often. Anything not here lives in the Floating Menu (press M)
or one of the modeless dialogs.

```text
  Mode switch      Render | Terminal | Split — one segmented group:
                   the plain render, full-window ASCII (Terminal
                   Mode), or render + ASCII side by side.

  Type picker      Active fractal family. The button shows the
                   category above the type; click for a searchable
                   list grouped by category (Escape-time, Root-
                   finding, Orbit density, Julibrot space, 3D
                   raymarched, Mobius & circles, Chaos & maps,
                   Physics: Gravity / Basins / Waves, Generative,
                   Math Plane, User code, CalcGen).
                   • Chips: All, Favourites, 2D, 3D, Physics.
                   • Star a row to favourite it; Recent row on top.
                   • Keys: Up / Down move, Enter picks, Ctrl+F
                     favourites, Tab to the category rail, Esc
                     clears the search, then closes.
                   • Saved equations ticked "Promote to fractal
                     list" are listed under User code.
                   Selection updates the calculator + view defaults.
                   ‹ › beside it (or the mouse wheel, or Shift+[ /
                   Shift+]) step through the filtered list.

  Quality combo    Draft / Standard / High / Ultra / Extreme. Drives
                   the iteration scaler and DD / QD promotion. See
                   the Quality Presets section in Features.

  Region combo     Built-in tour + your saved regions. Follows the
                   current fractal type by default; the "All types"
                   chip lists every region. Right-click for the sort
                   menu (Default vs by-FractalType filter).

  Theme gallery    Active color map. The button shows category · kind
                   above the theme. Click for a gallery of palette
                   families: one card per palette with a gradient
                   swatch and a chip per kind (Gradient / Cycling /
                   Phong 3D / PBR). Search, category rail with
                   Favourites, kind chips, and a "Compatible with
                   <type>" toggle. Hover previews live, click applies,
                   Esc reverts. Keys: arrows, Enter, 1-4 switch kind,
                   Ctrl+F favourites. ‹ › beside it (or the mouse
                   wheel, or [ / ]) step through the filtered list.

  Find (Ctrl+K)    Quick Switch: search fractal types, themes, regions
                   and commands from one box. Prefixes: t: types,
                   th: themes, r: regions, > commands. Up / Down,
                   Enter runs, Esc closes.

  Systems          Quick Switch also finds physics systems (#2256,
                   prefix sy:); they open in the Physics Lab.

  Sub-bar          The ASCII controls show on a second row only while
                   Terminal or Split is on; the Acid Fog auto-VJ group
                   only while the type is Acid Fog.

  … (overflow)     On a narrow window the least-used items move into
                   a "…" menu at the end of the row.

  Grid toggle      Cartesian complex-plane overlay.

  Watermark        Toggle the region + theme + program watermark
                   drawn into the BGRA buffer (CPU-composited so it
                   appears in screenshots / videos).

  Params           Open the per-type parameters dialog. Content
                   depends on the active fractal:
                     Julia      → c constant
                     Newton     → polynomial degree + relaxation
                     Multibrot  → exponent
                     Phoenix    → coupling p
                     Buddhabrot → sample count + band cutoffs
                     IFS        → preset + iteration count
                     L-System   → preset + depth
                     Attractor  → preset + (a, b, c, d)
                     Mandelbulb → power, iter, max steps, ε, camera
                     User Equation / Sandbox / User Bulb → editor

  Reset            Restore default center / zoom / iter for the
                   active fractal.

  Edit Theme       Open the Color Theme Editor (T).

  Menu             Toggle the Floating Menu (M).

  Help             Open this Help window.
```

## Warp: moving colours

**Warp** moves the colours of the picture without moving the camera, one round in about 7 seconds (#249).
It works with every colour theme (#523):

- A **gradient** theme turns its palette.
- A **ColorGen** theme that reads the input `warp` moves as its text says. See
  [Built-in inputs](../authoring/colorgen.md#built-in-inputs).
- Every other theme turns its **hue**; brightness and saturation stay. A grey theme therefore does not move,
  nor does the colour of the inside of the set.

The picture is not calculated again for it, so Warp runs as smoothly at zoom 1e40 as at zoom 1, and keeps
its anti-aliasing with a theme that turns its hue. A gradient on an anti-aliased picture shows plain samples while it moves;
the smooth picture is back when you switch Warp off. These are still calculated for each step, and can
be slow: gradient themes that read the orbit (orbit traps, stripes) or the inside of the set, and
gradients on 3D and generated types. A step never interrupts a picture that is being calculated.

Math Plane draws its own colours, so Warp does nothing there. While Warp runs, an animation plays live and
not from its cache, and a cluster is not used. In a command, `--warp` and `--warp-rate` do the same: see
[Command line](batch-cli.md).

## Move, pin and resize the pickers

The Type picker, Quick Switch and the Theme gallery are panels on the picture (#2479).

- **Move**: drag the header. A picker dragged well beyond the edge of the picture becomes a small window of
  its own, also on another screen. Drop it on the picture again to put it back.
- **Size**: drag the corner at the bottom right, or click ⤢ in the header for the narrow list or the full
  picker. Below about 640 wide there is one column: without the category rail and the pane on the right. A
  picker opens narrow when the full one would cover more than half of the picture.
- **Pin**: click **pin** in the header (the border turns yellow). A pinned picker stays open, so you can browse:
  the arrow keys or a click show an entry at once, `Enter` keeps it, and `Esc` closes the picker and puts the
  whole view back as it was before you began. Closing it with × keeps what is shown. Commands and physics
  systems in Quick Switch run only on `Enter` or a click. While the pointer is over the picture a pinned
  picker turns see-through.
- Not pinned, it closes when you pick something or click beside it. That click does nothing else.

FF remembers place, size and pin for each picker. In Mini, Toy, Span and the ASCII modes, and when the picture
is in the native window, a picker is always a window of its own.

## Status bar (bottom)

- Live: CX, CY, Zoom, Iter, active precision (SP / DD / QD), render-time / progress hint.
- Right edge: ● Server, the render server of this computer: running with its port (blue) or off (grey). Click it to open Control Center → Remote → This computer as server.
- Also there while it applies: *Diagnostics on* (yellow), and an offline render such as an export or a poster, with **Cancel**.
- The status line on the picture has the same parts.
- Precision, render time and size, the GPU route and the trust numbers are badges beside the text (below).

### Badges (#2272)

Beside the text, small badges say how the last frame was drawn and how far to
trust it, for every fractal type. Click one for the reason and a link here. A
badge is there only when it has something to say. Yellow with ⚠ is a warning.

- **Route**: `GPU:` and the card (`GPU fp32:` in single precision), `CPU`, `CPU:`
  and the reason when GPU compute is on but the frame ran on the CPU, or
  `Cluster`. Other pages write these as [GPU: card] and [CPU: reason].
- **Precision**: the arithmetic that ran, such as `SP` (plain double precision) or
  `DD-PT` (perturbation from a double-double orbit); the flyout spells each part
  out. It warns near the zoom where this centre shows no more detail, and where plain
  double precision is too coarse for the pixels.
- **Frame**: the time the frame took and its size. `live` marks a frame in cheaper
  arithmetic; a final one follows when the view rests.
- **Iterations**: shown when they are locked, or were raised because the preset's
  own left the view solid.
- **At cap**: escape-time types: the share of pixels that used every iteration
  without escaping. They are drawn as inside the set. It warns when many pixels
  escaped only in the last half of the iterations, a sign that more would help.
  It starts behind the … button.
- **Undecided**: basin pictures: the share of launches that reached no outcome. It
  warns when some of them stopped early: out of steps, where the step size
  collapsed, or at a number that is not finite.
- **Drift**: families with a conserved quantity: the median and largest relative
  change of the energy (the Jacobi constant for three bodies, the Hamiltonian for
  the magnetised black hole, the length of the 4-velocity for the black hole with
  a ring) between launch and outcome. It warns when the median is over 1000 times
  the tolerance. A small drift says the integrator kept that quantity, not that
  every fate is right: for that, use **Check convergence** under
  [Reliability](reliability.md).
- **Model**: User System views: conservative, dissipative or driven. Route and
  Drift have more detail there too (see the Physics Lab page, "Badges and render
  states").
- **Info**: what the type measured (ray counts, a dimension, stars and
  magnification), or **Problem** with the error, for example in a formula.

In a narrow window the badges fold away behind the … button at the end, warnings
last, and the text is cut short only after that; point at it to read all of it.
The … button shows how many are folded and turns yellow when one of them is a
warning. Its list also has a switch per badge that chooses what the bar shows;
FF remembers the choice. The trust overlay (Control Center, Windows) marks the same
pixels on the picture. The 3D raymarched types do not count their march steps,
so they have no trust badge yet.

## Show / hide toggles

```text
  • Toolbar:    hidden by Span mode; otherwise always visible.
  • Status bar: Floating Menu → "Status" checkbox.
  • Grid:       Floating Menu / toolbar.
  • Watermark:  Toolbar.
```

The toolbar and status bar each occupy their own layout band — the
GPU swap-chain HWND cannot occlude them.

## See also

- [Avalonia UserGuide](../../User/Avalonia-UserGuide.md)
