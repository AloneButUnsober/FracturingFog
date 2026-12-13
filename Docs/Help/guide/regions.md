---
id: guide/regions
title: Regions
aliases: [RegionsText, Regions]
category: guide/using
contexts: [form.regions]
related: [User/Regions-Guide.md]
types: []
actions: [regions]
---

# Regions

## Regions — Coordinate Bookmarks

A region captures a complete view: center coordinates (with full
DD / QD limb fidelity), zoom factor, iteration count, fractal type
tag, and an optional preferred color theme.

## Built-in vs User Regions

```text
  Built-in    A curated tour of classic Mandelbrot landmarks —
              cardioid valley, period-bulbs, seahorse valley,
              elephant valley, double-spirals, deep-zoom showpieces.
              Read-only: applying them works; deleting does not.
  User        Anything you save via the Floating Menu (Save button
              or hotkey V). Write-able, delete-able, exportable.
```

## Saving a region

```text
  1. Pan / zoom / type to the view you want.
  2. Press V (or Floating Menu → Region → Save).
  3. Type a name. If the name already exists the prompt asks to
     confirm overwrite (built-ins are still protected — the
     overwrite UI lists only user regions).
  4. The new region appears in both the toolbar combo and the
     menu combo.
```

## Applying a region

- Toolbar combo / menu combo — select by name.
- Slideshow — auto-cycles through regions on the configured interval (Slideshow Settings → Beats per Region).
- Client dialog — pick a remote-server region by name.

Selection mutates the view state in-place: pan/zoom anchored at
the saved coordinate, iteration count restored, fractal type
re-selected if it differs, and the preferred color theme applied
if one is recorded.

## Export / Import

```text
  Exp…   Write the user library to JSON (file picker on save).
  Imp…   Merge a region JSON into your library. Name collisions
         prompt per-region: Skip / Overwrite / Rename.

Stored at %APPDATA%\FracturingFog\regions.json. Built-in regions
live in <install>\Resources\Regions\ and are baked into the EXE —
the on-disk file holds user regions only.
```

## Sort / filter

Right-click the Region combo on the toolbar or in the Floating
Menu:

```text
  Default         Built-ins first, then user regions, original order.
  By Fractal Type Filter so only regions for the active family
                  show. "— select region —" is a non-selectable
                  header injected by the filter.
```

## Slideshow extreme-region filter

A checkbox in Slideshow Settings decides whether very-deep-zoom
regions are included in the auto-cycle. Useful when you want a
calmer rotation that stays at shallower zooms.

## Region JSON schema

Each entry is a single Region object with these fields:

```text
  name              user-visible name (unique within the file)
  type              fractal family enum (mirrors FractalType)
  centerXHi/Lo[3]   center.X DD/QD limbs
  centerYHi/Lo[3]   center.Y DD/QD limbs
  zoom              double
  iterations        int
  themeName         optional — preferred color theme
  sandboxName       optional — bound Sandbox equation
  userEquationName  optional — bound User Equation
  userBulbName      optional — bound User Bulb 3D source
  notes             optional — free-form description
```

JSON is indented (System.Text.Json) — easy to diff and share.

## See also

- [Regions Guide](../../User/Regions-Guide.md)
