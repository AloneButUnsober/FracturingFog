---
id: guide/toolbar
title: Toolbar
aliases: [ToolbarText, Toolbar]
category: guide/using
contexts: [toolbar]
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

## Status bar (bottom)

- Live: CX, CY, Zoom, Iter, active precision (SP / DD / QD), render-time / progress hint.
- Right edge: ● Server indicator (green = local server up, grey = down, red = error). Click via Floating Menu → Server… to open the admin dialog.
- Physics badges (#2258): on a User System view, the Route, Model and Drift badges sit before the right edge; click one for the reason (see the Physics Lab page, "Badges and render states").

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
