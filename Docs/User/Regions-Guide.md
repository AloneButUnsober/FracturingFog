---
# Help.Topic keys that open this guide (#2093; moved here from Help/guide/regions.md in #2226)
contexts: [form.regions]
---

# Regions Guide — Coordinate Bookmarks

A region in Fracturing Fog is a saved view: center coordinates with full DD/QD limb fidelity, zoom factor, iteration count, fractal type, and optional preferred theme + bound saved-equation name.

> Companion pages: [User Index](_Index.md) · [Avalonia User Guide](Avalonia-UserGuide.md) · [Slideshow Guide](Slideshow-AudioReactive-Guide.md)

![PLACEHOLDER — Region combo dropdown with built-ins above the divider and user saves below](../Images/_placeholders/placeholder.svg)

---

## A friendly tour

Think of regions as **bookmarks for the fractal**. You wander, you find a view you love, you press
**`V`** to bookmark it, and from that moment on it appears in the *Region* dropdown forever. Pick
it from any other session and you snap back to the exact same spot — same coordinates, same zoom,
same iteration count, same fractal family.

Two kinds of regions live in that dropdown:

| Kind        | Where they live                                                              | Editable? |
|-------------|------------------------------------------------------------------------------|:---------:|
| **Built-in** | Baked into the app — *Classic Full View*, *Seahorse Valley*, *Elephant Valley*, *Mini Mandelbrot*, *Period-3 Bulb*, etc. | no |
| **Yours**    | Anything you save with `V`. Stored as plain JSON under `%APPDATA%\FracturingFog\regions.json`. | yes |

> [!TIP]
> Right-click the Region dropdown to sort: **Default** (built-ins first, then yours), or
> **By Fractal Type** (Mandelbrot bookmarks together, Julia bookmarks together, etc.). The setting
> persists per dropdown — toolbar and Control Center remember independently.

### Worked example — "Bookmark something deep, come back tomorrow"

1. Pan and zoom freely until you find a swirl that grabs you. Pay no attention to coordinates.
2. Press **`V`**. A name prompt opens, pre-filled with something sensible like
   *"Mandelbrot zoom 1.4e12"*.
3. Change the name to anything you like — *"the swirl above the spike"* works.
4. Hit OK.

Tomorrow:

5. Launch the app. Open the **Region** dropdown.
6. Pick your bookmark. The view snaps to the exact saved coordinates, with the same iteration
   count and fractal family.

> **Deep regions that come up as one flat colour.** A deep Mandelbrot region saved with no
> iteration count (or too low a one) falls back to the quality preset's count, which can sit
> below the point where any pixel escapes, so every pixel reads as "inside the set". When a
> frame comes out entirely in-set and the iteration count is **not** locked, Fracturing Fog
> raises the count on a small probe until pixels escape and re-renders (#1267). A locked count
> is always used as is. Batch renders do the same when `--iterations` is not given.

> **Views that come up partly black (#1426).** When the count comes from the quality preset
> (nothing saved, typed or locked: a **Descend** landing, or a view you zoomed to), it can
> also be short for only part of a view, which then renders black where a higher count would
> colour it. When a large share of the frame escapes in the last half of its iterations,
> Fracturing Fog raises the count four times at a time on a small probe while each step still
> colours part of the frame, then re-renders. A count saved with a region is never raised
> this way: the black in it may be what the region is about. Black that is really inside the
> set (a minibrot, a bulb) is left alone. The status bar shows the count used, and the
> Command builder copies it, so a batch render matches the screen. Batch renders without
> `--iterations` and without a region's saved count do the same.

### Worked example — "Share a region with a friend"

1. Open Control Center → Navigate → Regions ⋯ → **Export regions…**.
2. Pick a `.json` filename and save it. The file is text — a few KB.
3. Email / DM / Discord that file to your friend.
4. They open Control Center → Navigate → Regions ⋯ → **Import regions…** and pick the file. Done — the
   region appears in their Region dropdown like any other.

> [!IMPORTANT]
> Regions remember the fractal type too. If you bookmark a Julia view, picking that bookmark snaps
> you straight into Julia — you do not need to switch the *Type* dropdown first.

### Worked example — "Paste a precise coordinate from a friend"

When deep-zoom enthusiasts swap coordinates online, they paste pipe-separated *limbs* like:

```text
-0.7548776661778 | 1.2e-17 | 0 | 0
```

Those four numbers are the high-precision representation of one axis. Fracturing Fog reads them
natively:

1. Open Control Center → Navigate.
2. Click into the **CX** textbox and paste the line above. Repeat for **CY** with the imaginary half.
3. Type your zoom into **Zoom** and your iteration count into **Iter**.
4. Click **Go**. The view jumps.

Now press **`V`** to bookmark it so you do not have to paste again next time.

---

## Table of Contents

1. [Why Regions](#1-why-regions)
2. [Built-in vs User Regions](#2-built-in-vs-user-regions)
3. [Save Workflow](#3-save-workflow)
4. [Apply Workflow](#4-apply-workflow)
5. [Sort + Filter](#5-sort--filter)
6. [Export + Import](#6-export--import)
7. [JSON Schema](#7-json-schema)
8. [Coordinate Notation (single-value vs pipe limbs)](#8-coordinate-notation-single-value-vs-pipe-limbs)
9. [Slideshow Integration](#9-slideshow-integration)
10. [Tips](#10-tips)

---

## 1. Why Regions

Manual pan + zoom + iter tuning to reach a memorable view takes minutes. Pasting the coordinates back later only works if you've recorded them at full precision — at zoom 10²⁵ a double-precision `(x, y)` is already inadequate.

Regions solve this by capturing every input the renderer needs, with extended-precision limbs preserved as-is, so re-applying a region is bit-exact.

---

## 2. Built-in vs User Regions

| Category | Source | Editable? |
|---|---|---|
| Built-in | Baked into `<install>\Resources\Regions\`, ships with the EXE | No |
| User | `%APPDATA%\FracturingFog\regions.json` | Yes |

The built-in tour covers cardioid valley, period bulbs (2 / 3 / 4 / 5), seahorse valley, elephant valley, double-spirals, the antenna, multiple mini-Mandelbrots, and several deep-zoom showpieces (e.g., a 1e25 location demonstrating QD math).

Applying a built-in works; deleting one does not — the Delete button only acts on user entries.

---

## 3. Save Workflow

1. Pan / zoom / type-switch to the view you want.
2. Press `V`, or click Control Center → Navigate → **+ Save this view as a region**.
3. The name prompt opens, pre-filled with a suggested name based on the active fractal + region area.
4. Type a final name and confirm.
5. **If the name already exists in the user library**, an overwrite confirmation prompt appears (added in v0.6.2). Confirm to replace, Cancel to back out.
6. The new region appears in every region combo (toolbar + menu).

Auto-captured fields:
- Center coordinates (Hi + 3 low limbs per axis when DD/QD precision is engaged)
- Zoom
- Iterations (current or locked)
- Fractal type
- Theme name (if a non-default theme is active)
- Bound Sandbox / User Equation / User Bulb entry name (if applicable)

Optional: **Save the Julia morph path with this region** (#1438). The box is enabled when Discover has a
morph path for the current fractal type. It starts ticked when you press **Save…** beside the path, or when
the view you save is one of the path's layers. A region saved this way is a *Julia morph region*: opening it
lists its layers in Discover again, the **Julia morph** video and slideshow motion flies through them, and a
scene shot of the region can import them as camera keys.

---

## 4. Apply Workflow

Selecting a region in any combo (toolbar OR menu):

1. Pauses any in-flight calculation.
2. Mutates the view state in place: pan/zoom anchored at the saved coordinate (full precision restored), iter count snapped to the saved value, fractal type re-selected if it differs.
3. Re-applies the recorded theme if one is stored AND the corresponding Lock checkbox in Post-FX is OFF.
4. Re-applies any bound saved equation (Sandbox / User Equation / User Bulb) by name. If the bound entry has been deleted, the engine falls back to the currently-loaded source — no error.
5. Triggers a full-quality re-render.

The Slideshow engine uses the same Apply path under the hood — there is no separate ""slideshow region"" type. A remote render takes a region with `--region` and sends it to the server; see the [Client / Server user guide](ClientServer-UserGuide.md#33-render-on-this-server).

A region can hold its animation instead of starting it: see *Starts by itself* below.

### Region Editor

**Control Center → Library → Region Editor…**, or right-click a region's card and pick **Edit metadata…**.
Choose the region at the top. **Save** writes it (another name renames it), **Save as…** writes a copy and leaves
the original alone, **Revert** goes back to the saved region, and **Go to region** opens it in the render. The **⋯**
menu has the favourite star, *Export…* and *Delete…*. The foot of the form says how many things you changed. The
editor asks before it drops them. A built-in region is never changed: saving makes a copy.

| Part | What it does |
|---|---|
| Stored view | A picture of the region, and its type, centre, zoom and iterations beside those of the current view. ● marks a difference. A region does not store a rotation. |
| Capture current view | Replaces the stored view with the one on the render when you save. *Revert* undoes it. |
| Animation | The animation that opening the region loads. |
| Starts by itself | On (the default): the animation and the palette rotation start when you open the region. Off: they wait, and `F8` starts them. Scenes, slideshows and videos always play them. |
| Cycle | Acid Fog only: palette rotation of this region. It wins over the toolbar's Cycle button. While it is on, the colour strips in the list of themes move as the palette will. |
| Themes | *Any* keeps the theme that is set. *Only chosen* sets the first theme of the list when you open the region. |
| Lighting | *Leave* keeps the lighting that is set. *Saved* sets the lighting stored in the region (offered when it has one). *Stock* sets the stock lighting, so the region looks the same on every computer. Saving with *Leave* or *Stock* removes a stored lighting. |
| Watermark | Keep or remove the watermark saved in the region. **Edit…** opens the Watermark Editor. |
| Themes of this region | Tick the themes that suit the region. Slideshows and scenes pick from them too. The filled chip is the first one: click another chip to put it first, or × to remove it. In a narrow window **+ Add…** opens the theme gallery. |

The line at the foot (`--region "name"`) is what a batch command takes. A batch picture of a region has no
animation, so *Starts by itself* changes nothing there.

---

## 5. Sort + Filter

The toolbar Region list **follows the current fractal type** by default: it shows only that type's
regions and refilters when you switch type. Turn on the **All types** chip next to it to list every
region. (The Control Center's region gallery shares the same setting.)

The Control Center's gallery (**Navigate ▸ Regions**, #2111) has two more chips, which work together
with **All types**:

| Chip | Shows |
|---|---|
| ★ Favourites | Regions with a star. Click the star on a card to add or remove one. The Library and Quick Switch (`Ctrl + K`) use the same stars. |
| Mine | Regions you saved or imported, without the built-in ones. |

Right-click any Region combo (toolbar OR menu) for the sort menu; an explicit pick there replaces
the follow-the-type default until **All types** is toggled again:

| Item | Effect |
|---|---|
| Default | Built-ins first, then user regions, original declared order |
| By Fractal Type → \<type\> | Filter to regions whose stored type matches \<type\> |

A non-selectable `— select region —` header is injected at the top of the filtered list — picking it has no effect (the VM filters em-dash-prefixed entries from selection handling).

---

## 6. Export + Import

### Export

To export one region, right-click its card in Control Center → Navigate → Regions and pick **Export…** (#2111). The same menu has **Edit metadata…** and **Delete…**. **Import regions…** reads the file back.

Control Center → Navigate → Regions ⋯ → **Export regions…** opens a Save File dialog. The exported JSON contains your entire user region library (built-ins are not exported — they're already in the recipient's EXE).

### Import

Control Center → Navigate → Regions ⋯ → **Import regions…** opens an Open File dialog and merges the loaded regions into your library.

**Name-collision handling** (per-entry prompt):

| Action | Effect |
|---|---|
| Skip | Keep your existing entry; discard the import |
| Overwrite | Replace your entry with the imported version |
| Rename | Append a numeric suffix to the imported entry's name |
| Skip All / Overwrite All | Apply the choice to remaining collisions silently |

The Library reads the same file: **Library → Regions → Import .json into Regions…** at the foot of the
detail pane (#780). It asks once whether to replace or skip regions with a name you already have.

### Bundles (regions alongside your other assets)

Regions are one of the asset kinds the **Library** (Control Center ▸ Library) can pack into a `.zip`
bundle with your themes, equations, workspaces and the rest. Two extra paths:

- **Library → Regions** — select regions and **Export selected…**, or use **⋯ ▸ Export this
  kind…** (every region) / *Export everything…*. Handy when you want to move a whole setup, not just regions.
- **Drag a bundle `.zip` onto the render window** — imports everything inside it,
  including any regions, after a single overwrite prompt. The Region dropdowns
  refresh in place.

Bundle import applies the same name-collision handling as the JSON path above.

---

## 7. JSON Schema

Each entry in `regions.json` is a single `Region` object:

```json
{
  "name": "Seahorse Valley Deep",
  "type": "Mandelbrot",

  "centerXHi": -0.7548409391432949,
  "centerXLo1": 1.2e-17,
  "centerXLo2": 0.0,
  "centerXLo3": 0.0,

  "centerYHi": 0.05716936067717272,
  "centerYLo1": -3.4e-18,
  "centerYLo2": 0.0,
  "centerYLo3": 0.0,

  "zoom": 1.2e15,
  "iterations": 8192,
  "quality": "Ultra",

  "themeName": "Inferno Cycling",

  "sandboxName": null,
  "userEquationName": null,
  "userBulbName": null,

  "notes": "Deep dive into the central seahorse — see ridges around the spiral arm",
  "isExtreme": false
}
```

Field rules:

| Field | Required? | Notes |
|---|---|---|
| `name` | Yes | Must be unique within the file |
| `type` | Yes | Mirrors `FractalType` enum (case-sensitive) |
| `centerXHi` / `centerYHi` | Yes | Standard double precision |
| `centerXLo1..3` / `centerYLo1..3` | No (default 0) | DD low limb + QD extra limbs |
| `zoom` | Yes | Double; scientific notation accepted |
| `iterations` | Yes | Integer ≥ 64 |
| `quality` | No | Suggested preset; falls back to current |
| `themeName` | No | Preferred theme |
| `sandboxName` / `userEquationName` / `userBulbName` | No | Bound saved-equation reference |
| `notes` | No | Free-form |
| `isExtreme` | No | True = filtered out when `Include extreme regions` is off |

JSON is indented (System.Text.Json) — easy to diff and share. Field omission follows `WhenWritingNull` so `null` values disappear from the file entirely.

A region saved with its Julia morph path (#1438) also has `MorphPath`: the start view, then each layer, with `CenterX` / `CenterY` (decimal text), `ZoomLog10`, `Period` and `Iterations`. It is left out when the region has none.

---

## 8. Coordinate Notation (single-value vs pipe limbs)

By **default the CX / CY boxes show a single decimal value** — the notation
every other fractal program uses. A **Pipe notation (FF-native limbs)** checkbox
in Control Center → Navigate switches the display **and** the **Copy** output to
pipe-delimited limbs for lossless deep-zoom precision. Either way, the boxes
**accept both notations on paste**, so an FF-native `Hi|Lo|…` value from a
forum post still pastes correctly whichever mode you are in.

> [!NOTE]
> Single-value notation carries 28 decimal places (about 29 significant
> digits), enough to type or copy a centre to about 1e25 zoom. A shallow centre
> shows the shortest digits that read back as the same value. A pure region jump
> stays lossless (the box isn't re-parsed unless you edit it). To hand off the **full** DD/QD/OD precision of a very deep
> coordinate by copy-paste, tick **Pipe notation** first.

The pipe **limb format** looks like:

```
-0.7548409391432949 | 1.2e-17 | 0 | 0
```

| Limb | Position | Meaning |
|---|---:|---|
| 1 | Hi | Standard double |
| 2 | Lo₁ | DD low word (~10⁻¹⁶ of Hi) |
| 3 | Lo₂ | QD second extra limb |
| 4 | Lo₃ | QD third extra limb |

Single-double paste-back drops the low limbs. Three- or four-limb paste-back round-trips DD / QD precision so a region saved at zoom 10²⁵ can be reproduced bit-exact across machines.

The Explore section's **Copy** button (Control Center) emits CX/CY in the current
notation (single-value by default, or pipe limbs when the checkbox is on), with
plain values for Zoom and Iter.

---

## 9. Slideshow Integration

The Slideshow form (#2082) decides which regions play and for how long:

| Setting | Effect |
|---|---|
| What plays ▸ Regions | **All matching** (every region the filters allow), **Hand-picked** (only the ticked ones; none ticked plays nothing) or **Favourites** (regions starred ★ in the Library, copied into the preset on Save / Start). |
| What plays ▸ Fractal types / Quality | Only regions of the ticked types / quality presets. Tick **Extreme** under Quality to include extreme regions (this replaced the old *Include extreme regions* box). |
| What plays ▸ Colour themes ▸ Region's own | Each region plays its curated themes (Region editor); a region with none uses any theme. |
| Motion ▸ Julia morph (Video) | Only regions saved with a Julia morph path play, at any quality (#1438). |
| Pacing ▸ Time per region / Beats per Region | How many seconds / beats before the next region. |

To hold the current region while the themes go on changing, use **Lock Region** (Control Center → Capture ▸ Slideshow, or the right-click menu) while the slideshow runs.

---

## 10. Tips

**Use descriptive names.** ""Seahorse Valley Deep"" beats ""DeepZoom27"" two weeks later.

**Group with categories.** The `notes` field is free-form — prefix with `[Demo]`, `[Showcase]`, `[Bug]` to filter by hand later.

**Save before exploring.** Pan + zoom doesn't undo. Save the current view as a region before chasing a new direction — if you lose the spot, the region is still in the library.

**Edit JSON by hand.** The file is plain JSON. Tweaking a stored zoom, iteration count, or theme name in your editor of choice and re-launching the shell picks up the change.

**Don't manually edit the limbs.** The Lo₁/Lo₂/Lo₃ fields are arithmetic residuals. Editing one value without the others produces a non-normalized DD/QD number that may render as visual noise.

**Pair regions with bound equations.** If your view depends on a Sandbox or User Equation entry, save the region while that entry is active so the binding is captured. Sharing the region JSON + the equation JSON gives the recipient a one-click reproduction.

**Use `isExtreme` for >10²⁰ zooms.** Set this field by hand-editing JSON for regions you don't want appearing in casual slideshow rotation — the calmer rotation makes for a better demo.

**Slideshow region filter applies to user regions too.** A user region with `isExtreme: true` will be filtered just like a built-in extreme region. Useful for keeping your library tidy without removing the entry.

---

*Regions Guide · Fracturing Fog · © 2026*
