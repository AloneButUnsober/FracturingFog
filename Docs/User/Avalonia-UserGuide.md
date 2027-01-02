---
# Help.Topic keys that open this guide (#2093, contexts: key or key#section)
contexts: [form.control-center#the-control-center-2062, cc.discover#finding-minibrots-and-spirals-control-center--discover, form.animation-editor#the-animation-editor-2080, form.library#library, form.quick-switch#the-toolbar, form.theme-picker#6-color-themes, form.post-fx#8-post-fx, form.sandbox#sandbox]
---

# Fracturing Fog — Avalonia User Guide

**Version 0.6.x · Windows x64 · .NET 10 · Direct3D 11/12 · Avalonia 12**

A complete tour of every feature exposed by the Avalonia shell — toolbar, floating menu, modeless editors, slideshow, capture, remote rendering. Companion to the in-app Help Centre (`F1`, the toolbar **Help** button, or a form's `?` button).

> Companion pages: [User Index](_Index.md) · [Capture Guide](Capture-Guide.md) · [Regions Guide](Regions-Guide.md) · [Color Theme Editor Guide](ColorThemeEditor-Guide.md) · [Slideshow Guide](Slideshow-AudioReactive-Guide.md) · [CalcGen Guide](CalcGen-UserGuide.md) · [User Bulb 3D Guide](UserBulb-Guide.md) · [ColorGen Guide](ColorGen-UserGuide.md) · [Client/Server Guide](ClientServer-UserGuide.md) · [Keyboard Shortcuts](Keyboard-Shortcuts.md)

![PLACEHOLDER — Annotated MainWindow showing toolbar, render surface, VCR row, status bar](../Images/_placeholders/placeholder.svg)

---

## A friendly tour

The fastest way to feel at home in Fracturing Fog is to know the five things you will use every
session, in the order you typically use them. Everything else is a refinement.

| Step | What you do                                                                        | UI surface                              |
|:----:|-------------------------------------------------------------------------------------|------------------------------------------|
| 1    | Pick a **fractal family** (Mandelbrot, Julia, Newton, …)                            | Toolbar → *Type* dropdown                |
| 2    | Navigate to something interesting (mouse + keyboard)                                | The render surface itself                |
| 3    | Pick a **palette / theme** you like                                                 | Toolbar → *Theme* dropdown               |
| 4    | Bookmark the view (press **`V`**) so you can come back                              | Region Navigation                        |
| 5    | Capture it — screenshot, poster, QR code, or video                                   | Floating Menu → *Image / Poster / Video*; Control Center → Make → *QR Code* |

That is the whole core loop. You can spend an hour on step 2 alone. The hot keys make it muscle memory:

| Key           | What it does                                                       |
|---------------|--------------------------------------------------------------------|
| **`M`**       | Open / close the Floating Menu — the big stack of everything       |
| **`T`**       | Open / close the Color Theme Editor (live preview)                 |
| **`R`**       | Reset the view to whatever the current fractal's "home" is         |
| **`V`**       | Save the current view as a new region (bookmark)                   |
| **`Esc`**     | Stop a slideshow, exit Span mode, close a sub-dialog               |
| **`W/S`**     | Zoom in / out (centred)                                            |
| **`A/D/Q/E`** | Pan around                                                         |

### Worked example — "First five minutes, in plain English"

1. **Launch the app.** A classic Mandelbrot opens. The black blob in the middle is the *set* —
   points that, when you run the recipe `z = z*z + c` on them forever, stay finite. The colourful
   halos around it are points that escape. Hue shows *how fast* they escape.

2. **Hover the mouse over a swirl on the boundary** and roll the mouse wheel toward you. The view
   zooms in anchored at the cursor. Keep rolling. The picture grows new spirals, mini-cardioids, and
   filaments at every scale — that is the whole point.

3. **Hold the right mouse button and drag** to draw a rectangle over a tiny detail you want to
   inspect. Let go. The view jumps and zooms straight to that rectangle.

4. **Open the *Theme* dropdown** in the toolbar and click *Fire*. The picture repaints with warm
   oranges and reds. Try *Plasma*, *Phong3D Stone*, *Pbr3D Bronze*, *Domain Coloring*. There are
   hundreds; you will find favourites.

5. **Press `V`**. A prompt asks for a name. Pick anything. You have a bookmark.

You are now operating Fracturing Fog. Everything else in this guide is just expanding on each step.

---

## Table of Contents

1. [First Launch](#1-first-launch)
2. [The MainWindow](#2-the-mainwindow)
3. [Navigating the Set](#3-navigating-the-set)
4. [Floating Menu](#4-floating-menu)
5. [Region Bookmarks](#5-region-bookmarks)
6. [Color Themes](#6-color-themes)
7. [Color Theme Editor](#7-color-theme-editor)
8. [Post-FX](#8-post-fx)
9. [Adaptive Sweep](#9-adaptive-sweep)
10. [Slideshow + Video](#10-slideshow--video)
11. [Fractured Waves Reactive Audio](#11-fractured-waves-reactive-audio)
12. [Screenshot + Poster](#12-screenshot--poster)
13. [Fractal Families](#13-fractal-families)
14. [User Equation + Sandbox + User Bulb](#14-user-equation--sandbox--user-bulb)
15. [Local Server + Remote Client](#15-local-server--remote-client)
16. [Quality + Precision](#16-quality--precision)
17. [Persistence](#17-persistence)
18. [Troubleshooting](#18-troubleshooting)

---

## 1. First Launch

Double-click `FracturingFog.exe`. The Avalonia shell opens at 1280×800 centered on the primary monitor. The default view is the classic Mandelbrot set at center (-0.5, 0), zoom 0.3.

On first run, `%APPDATA%\FracturingFog\` is created and populated with seed JSON files (built-in regions, default themes, an empty audio settings file). Nothing is written outside that directory.

The right edge of the status bar says whether a render server runs on this computer: `● Server: running` with its port (blue), or `● Server: off` (grey).

---

## 2. The MainWindow

```
┌──────────────────────────────────────────────────────────────────────┐
│ Type ▾  Quality ▾  Region ▾  Theme ▾    Grid Watermark Params Reset │
│                                          Edit Theme  Menu  Help     │
├──────────────────────────────────────────────────────────────────────┤
│                                                                      │
│                       (Render surface — Direct3D)                    │
│                                                                      │
│                                                                      │
├──────────────────────────────────────────────────────────────────────┤
│  ◀◀  ◀   ▮▮   ▶   ▶▶              (VCR — only while slideshow runs) │
├──────────────────────────────────────────────────────────────────────┤
│ CX -0.5  CY 0  Zoom 0.3  Iter 256  SP        ● Server                │
└──────────────────────────────────────────────────────────────────────┘
```

- **Toolbar (top)** — Render / Terminal / Split mode switch, the fractal **Type picker**, quality preset, region / theme lists, record / warp / pulse toggles, modeless-dialog launchers. See [The toolbar](#the-toolbar) below.
- **Render surface (center)** — the picture. On Windows with Direct3D 11 the user interface draws it itself, so panels and menus can lie over it; otherwise it is a native window (`NativeControlHost`) of its own. See [Who shows the picture](#who-shows-the-picture-2439). An invisible `Border` ("InputSponge") above it captures pointer / key events for the Avalonia input adapter.
- **Slideshow VCR row** — only visible while a slideshow is running; never covered by the picture, also when it is a native window.
- **Status bar (bottom)** — live fractal type, Zoom / Iter / CX / CY, the **badges** (#2272) and, at the right edge, `● Server`: whether the render server of this computer runs. Click it to open Control Center → Remote → *This computer as server*. An offline render (an export, a poster) also shows there, with **Cancel**. The status line on the picture has the same parts. The badges say how the last frame was drawn and how far to trust it: Route (GPU or CPU), Precision (`SP` = plain double; at depth the perturbation tier `DD-PT` to 1e25, `QD-PT` to 1e50, `OD-PT` beyond — other families show their own path labels), Frame (time and size), and per type the undecided launches, the energy drift, the pixels at the iteration cap, or what the type measured. Click one for the reason. Yellow with ⚠ is a warning. In a narrow window they fold behind the **…** button, whose list also chooses which badges the bar shows. The [Toolbar help page](../Help/guide/toolbar.md#badges-2272) describes each one.

Both the toolbar and status bar can be hidden via the Floating Menu (`Status` checkbox). Span mode hides them automatically.

### Picture size on a scaled screen (#2437)

The render has as many pixels as the window has on the screen, also when Windows shows everything larger
(Settings → System → Display → Scale: 125 %, 150 %, …). The picture is therefore as sharp as at 100 %. A
window that looks the same size has more pixels there, 2.25 times as many at 150 %, so a heavy fractal takes
longer. A smaller window makes it faster. The grid's labels, the watermark and the status block keep their
size on the screen.

### The toolbar

- **Layout** — **Reset**, **Menu**, **Find** and **Rec** sit together at the left. **Rec** shows a dot over
  the word "Rec"; while recording it turns yellow and shows the elapsed time.
- **Mode switch** — `Render | Terminal | Split` is one segmented group: the plain render, full-window ASCII (Terminal Mode), or render + ASCII side by side.
- **Pickers** — the Type, Region and Theme pickers are two-line boxes: a small grey caption on top and
  the current value below. Type reads *Type · category*; Region reads *Region · for <type>* (or
  *Region · all types*) over the chosen region, or *Choose a region…*; Theme reads *Theme · category*
  with the kind (Gradient, Cycling, …) as a small badge, the theme name, and its gradient as a thin
  strip underneath.
- **Type picker** — the two-line button shows the category above the current type. Click it for a searchable, categorised list: type to search (name, category, keywords; the box shows how many types match, e.g. *70 of 77*), filter with the chips (**All**, **★ Favourites**, **2D**, **3D**, **Physics**), narrow to one category from the rail on the left (each with a colour dot and its count), star rows to favourite them, or pick from the **Recent** types at the right of the chip row. Each category heading has its colour and a one-line description, and each row is tagged **2D** or **3D**. The pane on the right shows the highlighted type's category, name, *2D · enum <name>* and description, with **Render <type>** (or Enter) to switch to it, **Regions for this type** (switches and opens the region list for that type) and **Compatible themes** (switches and opens the theme gallery with *Compatible with* on). Keys inside the picker: `↑` / `↓` move, `Enter` picks, `Ctrl + F` favourites, `Tab` reaches the category rail, `Esc` clears the search then closes. Saved equations promoted to the fractal list appear under **User code**.
- **Theme gallery** — the Theme button shows the category, the kind badge, the theme name and its gradient. Click it for a gallery of palette **families** in three columns: a theme saved as several kinds (Gradient, Cycling, Phong 3D, PBR) is one card with a full-width gradient swatch, its name and star, its category, and a chip per kind. The search box shows how many families and themes are listed. Search, pick a category from the rail (with counts) or **★ Favourites** at the bottom of it, filter by **Kind**, or turn on **✓ Compatible with <current type>** to hide themes the current fractal type can't feed. **Show Warp** lets the swatches move as Warp moves each theme, at the same speed and in the same direction, while the picture stays as it is (#2514). The button is off when the system is set to show less motion. The current theme's card has a yellow border. Hovering a card or chip previews it live on the render; clicking applies it; `Esc` (or clicking away) puts the previous theme back. Keys: arrows move across the grid, `Enter` applies, `1`–`4` switch the highlighted card's kind, `Ctrl + F` favourites. `Tab` goes through the search box, the chips, the rail and the buttons of the header; it does not stop at the cards.
- **Steppers** — `‹` / `›` beside the Type picker and the Theme gallery (and the mouse wheel over either) step to the previous / next entry of the *filtered* list. Keyboard: `Shift + [` / `Shift + ]` for types, `[` / `]` for themes.
- **Find (`Ctrl + K`)** — Quick Switch: one search box over fractal types, colour themes, regions (labelled with their fractal type) and commands (Reset view, Record, Render / Terminal / Split, Warp, Pulse, Params, the region and theme editors, Control Center, Help, and the Explore tools: Zoom to minibrot, Snap to spiral, Detect period, Julia morph, Surprise me). It is one compact list: each group has a capitalised heading with its count, and each row a coloured mark and its kind (*type*, *theme*, *region*, *command*) at the right. Chips narrow the scope (`Tab` / `Shift + Tab` step through them), or type a prefix: `t:` types, `th:` themes, `r:` regions, `>` commands. Under **All** each group shows its top 8 hits. `↑` / `↓`, `Enter` runs the highlighted row, `Esc` closes. Each command runs exactly as its own button does.
- **Region list** — follows the current fractal type: it lists that type's regions. Turn on the **All types** chip to list every region.
- **Contextual sub-bar** — the ASCII controls (Ramp: FX, Hue, CRT, Breathe, Beat, FX preset, watermark style, FX…, ● REC) appear on a second row only while Terminal or Split is on, and the Acid Fog auto-VJ group (Auto-VJ, Lock, Beat, Next ▸) only while the type is Acid Fog.
- **Narrow windows** — when the window is too narrow for the whole row, the least-used items (Help, Warp / Pulse, Quality, Params, the Edit buttons) move into a **…** menu at the end of the row, so the pickers keep their room.

Quick Switch also lists physics systems (#2256: the built-in examples and your saved ones; prefix `sy:`), which open in the Physics Lab, and the command *Physics Lab…*.

**Warp** — moves the colours of any theme without moving the camera: a gradient turns, other themes turn their hue, and a ColorGen theme can say itself what moves. The picture is not calculated again, so it runs at any zoom. See [Warp](../Help/guide/toolbar.md#warp-moving-colours).

**Move, pin and resize a picker (#2479)** — the Type picker, Quick Switch and the Theme gallery lie on the picture as panels with a header. Drag the header to move one, also out of the window, where it becomes a window of its own; drop it on the picture to put it back. Drag the corner, or click ⤢ for the narrow list or the full picker; it opens narrow when the full one would cover more than half of the picture. **Pin** it to browse: the arrow keys or a click show an entry at once, `Enter` keeps it, `Esc` closes the picker and puts the view back as it was, × keeps what is shown. A pinned picker turns see-through while the pointer is over the picture. Place, size and pin are remembered for each.

**Keys in the Theme gallery (#2482)** — the keyboard is in the search box when the gallery opens, and the arrows move between the cards
from there. While you type a search, `←` / `→` move in its text; `→` at its end, `↑` or `↓` go back to the cards until you type
the next letter. `1`–`4` switch the kind once an arrow key was pressed, so that a search can start with a digit (*3D*).

**Toolbox (#2480)** — `B` puts a column of icons on the picture: the sections of the Control Center as menus, with nested lists, and what the current type cannot do dimmed. Right-click a menu item to keep it in the toolbox as a shortcut. **Open … panel** shows a whole section beside it. Drag the dots to move it; ‹ folds it. It is off at first. See [Toolbox on the picture](../Help/guide/toolbox.md). Quick Switch now lists all of these actions under `>`.

### Number fields (#2436)

The number fields of most forms follow one rule: **Lighting & FX**, **Relief 3D**, the **User System** sections (Params form and
Physics Lab), and since #2485 the Color Theme, User Bulb, Animation and Scene editors, both Math Plane panels, Poster, Audio,
Slideshow and Video zoom settings, the Look, Discover and Performance sections of the Control Center, and the Params forms of the 3D
fractals and the billiards. The remaining forms get it later.

- **Typing.** `0.5`, `1e-8`, `2e5` and `200 000` are all read. A point is always the decimal point. A comma is one too where your
  system writes numbers that way; otherwise `1,234` is one thousand two hundred thirty-four.
- **Enter** or leaving the field takes the number over; until then nothing renders. **Esc** brings the old value back. A number
  outside the range becomes the nearest one allowed.
- **A text that is no number** (`1.5x`) keeps the cursor when you press `Tab`: the field gets a yellow frame and says what is
  wrong. Correct it, or press **Esc** for the old value. A click somewhere else also brings the old value back. Colour fields
  (`#RRGGBB`) do the same.
- **Stepping.** With the cursor in a field, ↑ / ↓ and the mouse wheel step it: **Shift** ten times as far, **Ctrl** a tenth.
  You can also drag the label left or right. A slider beside the field works as before.
- **Short display.** Values below 0.001 and from a million on show as `1e-8` or `3.2e7`; whole numbers from 10 000 on show in
  groups (`200 000`). Only the display is shortened. Click into the field, or rest the mouse on it, to see every digit.

### Right-click sort menus

- **Region combo (toolbar OR menu):** right-click → `Default` or `By Fractal Type` filter. Picking one replaces the follow-the-type default until **All types** is toggled again.
- **Theme combo (Floating Menu / Control Center):** right-click → `Default` / `All A–Z` / per-kind filter (Cycling / Phong3D / PBR3D / …). The toolbar's Theme gallery has kind chips and the compatibility toggle instead.

### The Help Centre (`F1` and `?` buttons)

The toolbar **Help** button opens the **Help Centre**: one window with every help page,
guide, technical note and the release notes (#2092; full tour in
[Using Help](../Help/guide/help-centre.md)). Help also knows where you are (#2093): `F1`
shows help for the focused control or the one under the pointer (over the render, the
current fractal's page), `Shift+F1` outlines every control with help so you can click one,
and right-click adds **? Help on '…'** to a control's menu. That help opens in a
**drawer**: in the main window on the right of the picture (#2475), in a form beside the form, with the control's range, default, batch flag and shortcut; a
form's `?` button opens the drawer on that form's guide (see
[Help where you are](../Help/guide/help-centre.md#help-where-you-are)). The **whole guide**
loads and scrolls to the relevant section, which flashes yellow for a moment. The guide's
own table-of-contents links scroll within the page.

- **One window.** A second request reuses the open Help Centre instead of stacking
  another window.
- **Tree and search.** The tree on the left groups every page (Start here, Guides by
  task, Fractal library, History & people, Reference, Technical, Release notes, About &
  hardware). `Ctrl+F` searches page titles, headings and older page names.
- **Right-hand column.** *On this page* follows the section you are reading; *In the
  app* switches to the page's fractal or opens a form; *Related* lists linked pages.
- **Back / Forward / Home** buttons (also `Alt+←` / `Alt+→` and the mouse's back /
  forward buttons) walk the pages you have visited; **Home** opens the About page.
- **Open in browser**, **Copy link**, **A− / A+** (text size), **Dock** (a panel
  beside the main window, right or left, that follows it) and **Follow focus** (show help
  for the control you are on in the other windows) are in the header.
- **Links:** links to other guides open in the viewer (a guide that lives in the other
  `User/` / `Technical/` folder is still found); web links, links to source files
  (`.cs` and so on) and repository files outside `Docs/` (such as `FEATURES.md`) open
  their page in your browser (source files on GitHub).

---

## 3. Navigating the Set

### Mouse

| Input | Action |
|---|---|
| Wheel up / down | Zoom in / out anchored at the cursor |
| Left-click drag | Pan. A fast pass renders mid-drag; 300 ms after release a full-quality pass re-renders. |
| Double-click | Center on point + zoom in one step |
| Right-click drag | **Highlight to zoom** — marquee on the canvas; release centers + zooms to fill the rectangle. Mid-drag, the status bar shows the target box. |
| Right-click drag (3D) | Orbit camera. X = theta (azimuth), Y = phi (elevation, inverted for natural feel). |

### Keyboard

| Key | Action |
|---|---|
| `M` | Toggle Floating Menu |
| `T` | Toggle Color Theme Editor |
| `R` | Reset view (per-fractal default) |
| `V` | Save current view as a new region |
| `Esc` | Exit Span mode / stop slideshow / stop video zoom / close a sub-dialog |
| `W / S` | Zoom in / out (centered) |
| `A / D` | Pan left / right |
| `Q / E` | Pan up / down |
| `Shift+` pan key | Quarter-step pan |
| `Shift+W / Shift+S` | Quarter-step zoom / 3-D distance (fine) |
| Arrows (3D) | Orbit camera (↑↓ = phi, ←→ = theta) |
| `PgUp / PgDn` | Light azimuth |
| `Home / End` | Light elevation |

Keyboard pan/zoom/camera keys are **ignored** while a text box has focus (CX, CY, Zoom, Iter, equation editor, search box, …). Clicking the render surface restores focus — including after a toolbar click, since v0.6.2 fixed a focus regression that swallowed keystrokes after toolbar interaction.

### Finding minibrots and spirals (Control Center → Discover)

The **Find** group locates miniature copies of the set ("minibrots") and the exact centres of spirals for you. Everything below works on the Mandelbrot set (z² + c). **Zoom to minibrot**, **Snap to spiral** and **Julia morph** also work on Multibrot (z³, z⁴, …), Burning Ship, Tricorn and User Equation (see the end of the list):

- **Zoom to minibrot** searches the current view for a minibrot whose centre is really inside it, then jumps there and frames it the way the home view frames the whole set. It may appear rotated, because minibrots are rotated copies. The readout names its **period** (how many steps its orbit cycles through) and its size. The jump:
  - raises the **Quality** tier if the new depth needs it (it never lowers a tier you chose);
  - sets the first render's iterations to about 100 × the period, which a minibrot needs to render cleanly. Like a region jump, that count holds until you pan or zoom. If **Lock Iterations** is on, your locked count is kept and the readout says if it is too low.
- **Snap to spiral**: click the button, then click a spiral centre or a point where filaments branch. The view recentres exactly on the nearest such hub within about 48 px of your click (a *Misiurewicz point*); the zoom is unchanged. The readout names the point and how its pattern repeats, e.g. "repeats every ×1.04 zoom, turning 173°": zooming in by that factor shows the same picture again, rotated. **Cancel** disarms the click.
  - **Loop video**: after a snap, the Find group offers a seamless loop. Each loop zooms in by the repeat factor and turns by the angle, so the last frame leads straight back into the first and the video repeats forever. **Loop video** loads the command into **Command**: set `--out` and press **Run**. It also works on Multibrot and User Equation spirals. Tricorn and Burning Ship spirals don't turn uniformly, so they get no loop.
  - **Julia set at this point**: a small preview of the Julia set at the snapped point. Near that point the Mandelbrot set looks like this Julia set (z² + c only).
- **Angle → Go to angle**: type an *external angle* and jump to where its ray lands. Use binary with the repeating part in brackets (`.(001)`, `.01(10)`) or a fraction (`1/7`). Each binary digit is a left/right turn on the ray's way into the set. A **periodic** angle (all bits repeat) lands on a minibrot, which is framed like **Zoom to minibrot**. A **preperiodic** angle lands on a spiral or branch hub (a Misiurewicz point), shown with its first ring of structure. As you type, the line below shows the exact angle, its fraction, and its **internal address** (e.g. `1→2→3` for the airplane, `1→3` for the rabbit). Try `1/3`, `1/7`, `3/7`, `.0(01)` (the point *i*) or `1/2` (the tip at −2).
  - **Long angles** work too: a 64-bit periodic angle lands on a minibrot smaller than 1e-35 in a few seconds.
  - **Internal addresses:** the box also takes an internal address such as `1 → 2 → 4` (type `->` or `→`). **Go** works out the angle pair of the component with that address and lands there. Where several mirror-image components share an address, add the sublimb angle to pick one: `1_2/3 → 3` is the rabbit's twin.
  - **Angles of where you are:** after **Zoom to minibrot** or **Snap to spiral**, a line under the status shows the external angles of the point found, with its *angled* internal address (e.g. `1_3/4 → 4_1/2 → … → 53`). Each angle is checked by landing it again. **Copy angle** and **Copy address** put them on the clipboard, or you can select the text. Pasting either one into **Angle** brings you back to exactly that point, which also makes a find easy to share. A plain address without the `_k/m` parts can match several mirror-image components, so it may land on another one.
- **Julia morph** ("shape stacking"): click the button, then click a point in the pattern. The view zooms halfway (in zoom terms) toward a minibrot near that point. That depth is where the minibrot's *embedded Julia set* sits, so the pattern doubles around the point you picked. Keep clicking new points to stack layers into trees, X-shapes and layered spirals; each step is listed under **Morph path**. **Undo step** goes back one layer, and **Cancel** stops. Works best starting from a busy field of small minibrots (e.g. the *Lakes and Rivers* region).
  - **Morph video:** a morph path ends at one view, and an ordinary zoom video into that view passes through every layer you stacked. So **Capture ▸ Video** (or `--batch … --video-motion zoom`) records it; nothing extra is needed.
- **Backspace** returns to the view you jumped from.
- **Detect period** is a quick read-only scan. It reports the lowest period *candidate* in view. That is a lower bound: the minibrot that **Zoom to minibrot** actually finds often has a higher period.
- **Other families.** Multibrot, Burning Ship, Tricorn and User Equation support **Zoom to minibrot**, **Snap to spiral** and **Julia morph**. **Detect period** is Mandelbrot-only.
  - These families render past zoom 1e13 too, and their finders go on there, in arbitrary precision on the view's exact centre. **Zoom to minibrot** and **Snap to spiral** do so on Multibrot, Burning Ship and Tricorn (#1916) and on User Equation (#1952), **Julia morph** and **Angle** as well (#1952). A jump or a morph step that starts in a shallower view and ends past 1e13 is taken, not refused.
  - **User Equation past 1e13** works where the equation itself renders there: a step in `z` and `c` only, no z₀ seed and no *Bail if*. The status line gives the reason when it does not. **Zoom to minibrot** and **Julia morph** also need the orbit to start at a critical point, that is f′(0) = 0. `z^2 + c`, `c*z^2 + 1` and `cos(z) + c` have that, `z^2 + z + c` does not. **Snap to spiral** works either way.
  - **Angle on Multibrot (z^d + c):** angles are written in **base d**, because each step of the ray multiplies the angle by d instead of 2. For z³ + c the digits are 0, 1 and 2: `1/8` = `.(01)`, `1/6` = `.0(1)`. Fractions work in any base. Long angles are traced again in arbitrary precision when they land past 1e13 (#1952): `.(0111…1)` with 40 digits on z³ + c is a period-40 minibrot at 1e41, found in about half a second. A periodic angle lands on a minibrot. For d > 2 every minibrot has d − 1 "roots", so more rays reach each one: on z³ + c, `1/8`, `1/4` and `3/8` all land on the bulb at *i*. A preperiodic angle lands on a spiral or branch point. Internal addresses are Mandelbrot-only.
  - **Critical points (User Equation):** **Critical points** lists the points where the equation's derivative f′(z) is zero. Each one has its own Mandelbrot-like set in the parameter plane, and the render shows the set of its start point z₀. Pick one and press **Use as z0** to make it the start point; the minibrot finders then find true (superattracting) nuclei of that set.
    - A point that moves with c, such as ±√(−c/3) for `z^3 + c*z`, is listed with its value at the view centre but cannot be set as a constant. Type its formula into the editor's z₀ seed instead.
    - Needs a holomorphic equation: no `conj`, `abs`, `re`, `im` or conditions.
    - The **Command** builder carries the seed as `--param UserEquationSeed=…`. It carries the equation itself as `--equation NAME` when a saved equation matches it exactly, and otherwise as `--equation-source …` (#1249).
  - On Tricorn and Burning Ship the readout gives the spiral's repeat factor but no rotation angle: their spirals are not rotation-symmetric.
  - A User Equation works when its step uses only `z` and `c`, not `n`, `iter` or `prev`. Equations with `conj`, `abs`, `re` or `im` work too. Minibrots are found for the equation's own start point (0, or its z₀ seed).

Works at any depth up to the Extreme tier's 1e100 limit. A search runs in the background (usually well under a second; a few seconds on very busy views) and can be cancelled.

On the Mandelbrot set, **Detect period** and **Zoom to minibrot** also work past 1e100, in the Unbounded tier (#1866):
- The search runs in arbitrary precision on the view's exact centre.
- The jump keeps the minibrot's exact centre and its zoom, even past 1e308.
- A minibrot found in a shallower view whose framing lies past 1e100 is carried on in the same way, instead of being refused.
- Past 1e100 the minibrot's external angles and address are found too (#1873), in arbitrary precision. Each candidate angle is verified by landing it, so this takes from seconds to a few minutes at depth; the jump itself does not wait for it. At any depth, angles are only searched up to period 1,000 (preperiod + period for a spiral point): each angle digit is a step of ray tracing, and the cost grows with the square of the digits. Past that the location line says so at once.
- **Snap to spiral** works past 1e100 too (#1868). It snaps to the exact point, reports its repeat factor and turn, then finds its external angles (#1873), and offers the loop video (#1878).
- **Auto-explore** descends past 1e100 too (#1878): **Descend** from a view past 1e100 keeps exact centres all the way down, and `--batch --explore` does the same from a deep `--x` / `--y` / `--zoom`.
- **Angle** lands past 1e100 too (#1870): when the ordinary trace cannot land a ray, or lands it deeper than 1e100, it is traced again in arbitrary precision and the view jumps to its minibrot or spiral point. Long angles take a while: a period-125 minibrot near 1e-149 lands in a few seconds, a point with a preperiod of several hundred in under a minute.
- **Julia morph** works past 1e100 too (#1876): the step is taken on the minibrot's exact centre, at any depth; a step from a shallower view that would pass 1e100 carries on instead of being refused.
- **Julia morph waits for each layer** (#1827): the next click is taken once the new layer is on screen. Until then the window still shows the previous layer, and the status line says *Rendering it*. Deep layers can take a few seconds.
- **Import .kfr** accepts locations past 1e100 and past 1e308 (#1876), with the file's full centre digits; `--batch --kfr` does the same.
- **Import .kfr** also sets the fractal type, its parameters and the view's turn (#1649), so there is no need to switch to Mandelbrot first. A Kalles Fraktaler formula that is not one of FF's types opens as a User Equation. The status line says what the file became, or why it was refused. See [Kalles Fraktaler locations](Capture-Guide.md#kalles-fraktaler-locations-1615).

**The morph path (#1438).** The start view and every layer of a **Julia morph** are listed under its button; the marked one is where you are.
- **Click an entry** to go to that view, with its own zoom and iterations. Nothing is removed: click a deeper entry to go back down. A new morph step from an earlier layer replaces the layers after it. An armed **Julia morph** stays armed.
- **Undo step** removes the last layer and shows the one before it. **Clear** removes every step and leaves the view where it is.
- **Save…** opens the save-region dialog with **Save the Julia morph path with this region** ticked. The same box is in the ordinary save dialog (`V`), where it can be ticked whenever there is a path for the current fractal type; it starts ticked when you save one of the path's own views.
- Opening a region that has a path puts the path back in this list. A region without one leaves the list alone. The built-in *Seahorse Julia Morph* region has four layers to try it with.
- **Fly through a saved path:** the **Julia morph** motion of Capture ▸ Video, the Slideshow form and `--batch` moves through a region's saved layers and slows down at each one, instead of heading straight for the last. See the [Capture guide](Capture-Guide.md#julia-morph-motion-1438).

**The box from Detect period (#1438).** With **Show** ticked (the default), **Detect period** also looks for the minibrot itself and draws a box around it on the picture. The scan's number is only a bound and has no place in the view, so the box marks the first minibrot that is really there, and the status line gives that one's period when it differs. A very small minibrot gets a small box around its centre. The box goes away when the view changes, or when you untick **Show**.

**Other families by a spiral point (#1954).** On Multibrot, Burning Ship and Tricorn, the minibrots right next to a spiral or branch point can be too fine for double precision, even in a shallow view. Double precision then can't tell a minibrot from a near miss. In that case:
- **Zoom to minibrot** searches the view again in arbitrary precision, which takes a few seconds. It jumps only to a real minibrot, or says there is none. It no longer jumps to a point that only looks like one.
- **Snap to spiral** does the same.
- On a User Equation the same happens when the equation renders past 1e13 (see *Other families* above). Otherwise the status line says that double precision can't resolve the minibrots there.
- **Julia morph** searches on in arbitrary precision too (#1952), and asks you to click elsewhere when that finds nothing.

**Auto-explore** (every 2D type: Mandelbrot, Burning Ship, Julia, Newton, Lyapunov, User Equation, …) needs no theory about the fractal. It renders many small test views, scores each one for detail (how much boundary it shows, how many colour bands, how fractal the edges are, and not mostly flat or inside the set), and keeps descending into the best ones:

- **Surprise me** starts from the type's home view with a fresh random seed, so every click goes somewhere new.
- **Descend** starts from the current view.
  - It lands with the quality preset's iteration count. When that count is short for part of the view, the renderer raises it before the frame is shown (#1426; see the [Regions guide](Regions-Guide.md)).
- **Depth** is the number of levels (each zooms in 4×); **Beam** is how many views are kept per level. More of either searches longer.
- The best view is shown; the other finalists are listed below as buttons, each with its score. **Backspace** returns.
- The readout names the seed (`--explore seed=…`). The same seed from the same view always finds the same place, and `--batch --explore seed=…` renders it headlessly (see the Capture Guide, §8).
- **Heatmap** overlays the score of each part of the view: deep blue = dull, yellow = detail-rich. It is a guide only and never appears in exports. Pick **Score** or one of its parts (boundary, entropy, dimension, penalty).
  - The sliders re-weight the score instantly: **Boundary** (edge density), **Entropy** (colour-band variety), **Dimension** (how fractal the edges look) and **Preferred dim.** (1 = smooth curves, 2 = noise). **Reset weights** restores the defaults.
  - The same weights steer **Surprise me** and **Descend**. Their `--explore` spec includes them (`wb`, `we`, `wd`, `dc`), so a batch run follows them too.
- 3D types, the Buddhabrot family, Flame and the non-pannable generators (Plasma, Acid Warp, DLA, Random Tile) are not supported. Each type stops at its own deepest zoom: the types with a deep renderer (Mandelbrot, Julia, Multibrot, Burning Ship, Tricorn, Phoenix, Spider, Magnet, Glynn, Nova, Transcendental Julia and the generated ones) go on past 1e13, User Equation and the rest stop there.

---

## 4. Floating Menu

> [!NOTE]
> The Floating Menu window is retired: `M`, the toolbar **Menu** button and the render
> window's right-click all open the **Control Center** (below). The layout further down is
> kept as a record of the Floating Menu; every control in it lives on in the Control Center.

### The Control Center (#2062)

The Control Center is the main menu. A section list on the left, grouped by task — the rail
shrinks to icons when the window is narrow — and the selected section on the right, laid out
as cards that use the full width:

| Group | Section | What's in it |
|---|---|---|
| Start | **Home** | *Now showing* (type with its category, region, theme with its gradient — each with **Change…**, which opens Quick Switch scoped to types / regions / themes), zoom / iterations / quality, quick actions (Surprise me, Zoom to minibrot, Save region, Image, Record, Slideshow), the workspace (Recall / Save), and **Recent places** (regions you visited, any type). |
| Explore | **Navigate** | Location (CX / CY / Zoom in a monospace font, Iterations + Lock, Quality, Pipe notation, Go, Flip Y, Copy, Import .kfr…) and the **Regions** list (current type's regions; **All types** chip; **+ Save this view**; ⋯ for edit / export / import / delete). |
| Explore | **Discover** | The finders as a grouped list: *Minibrots and spirals*, *External angles*, *Critical points*, *Auto-explore* (with heatmap and weights). Each group names the types it supports; rows that don't apply to the current type are dimmed. |
| Explore | **This fractal** | The current type's summary with **Fractal Params…**, then its own editor (Math Plane, Math Plane 3D, the Acid Fog auto-VJ). Math Plane's **Open Math Studio** opens it in its own window with the render docked (#2087, see [MathPlane-Guide.md](MathPlane-Guide.md#math-studio-2087)); Math Plane 3D's **Open Math Studio 3D** does the same for 3D, with a view cube and Move in (#2088, see [MathPlane3D-Guide.md](MathPlane3D-Guide.md#math-studio-3d-2088)). |
| Make it look | **Look** | The colour theme (Browse / Edit / ⋯ import, export, reload, delete, save lighting into the theme), Relief 3D and Lighting & FX (open the inspectors; GPU relief raymarch; Lock Lighting & FX), and Post-FX. |
| Output | **Capture** | Tabs: Still · Record · Slideshow · Text art · Watermark. |
| Output | **Make** | QR Code with its image and mesh export. |
| Output | **Automate** | The Command builder (the `--batch` command line for the current view). |
| Organise | **Library** | Cards (with counts) that open the Region, Theme, ColorGen, Scene, Animation and Asset editors, and Workspaces. |
| Organise | **Windows** | Tool windows as toggles that light up while open (Mini Map, Mini Depth, Post-FX HUD, Status Panel, Toolbar Panel, Ray Paths), the render window (Reset, Span, Mini / Toy Mode, Size, Keep on top), overlays (Status, Grid + labels, Math overlay) and UI & text scale. |
| System | **Remote** | Connections to other computers that render for you, with a test and their certificates; the live cluster; a render request; **Server…** to let others use this one. |
| System | **Performance** | GPU compute and precision, the measured deep-zoom route, preview and 3D options, and the deep-zoom diagnostics (for testing only; a yellow dot here and *Diagnostics on* in the status bar while one is on). |
| System | **Environment** | The `FF_*` environment switches. **Changed** lists only the ones not at their default; **Developer** adds the probe, test and diagnostic ones. |
| System | **System** | App settings, FFmpeg, the denoiser, the data folder, and the folder for each kind of file. |

Navigate → Location also has **Turn (°)** and **Level** (#2223): the live view's turn for a flat 2D view, set by a 2-D scene shot's camera track or typed and applied with **Go**; see the [Scene Engine guide](SceneEngine-UserGuide.md#2d-camera-track).

Since #2111 four sections show more at a glance:

- **Home** has a small live picture of the current view, and each recent place has its own picture.
- **Navigate → Regions** is a gallery: one card with a picture per region. The **★ Favourites** and **Mine**
  chips work together with **All types**; right-click a card to edit, export or delete that region. See the
  [Regions guide](Regions-Guide.md#5-sort--filter).
- **Look** says what Relief 3D and Lighting & FX do now and how many of their settings differ from the
  defaults, with the relief switch, Flat relief / 3D view, Draft / Preview / Final and the fog looks on the cards.
- **Windows → Tool windows** shows whether Lighting & FX is open, like the other tool windows.

The small **⧉** in a card's corner opens that card alone in its own window. It stays in sync with the
Control Center, and a saved workspace reopens it where it was.

There is no Beginner / Power mode: every section is always listed. The **Search** box at the
top of the list filters the sections by name and contents; press **Enter** (or *Search
everything*) to look up types, themes, regions and commands in Quick Switch (`Ctrl + K`).
Each section opens under a header with its name and a one-line summary;
**⧉ Detach section** at the right of that header pops the section into its own window. The
**This fractal** entry shows the current type's name, and the foot of the list reminds you that
`M` opens the Control Center. On **Home**, Now showing and Workspace sit side by side, the quick
actions are tiles (icon, name, hint) and Recent places are cards; in a narrow window they
reflow to three or two per row and Workspace moves under Now showing.

### The Command panel (#2086)

<a id="command-panel"></a>
Control Center ▸ **Automate** (Command) builds a `--batch` command line. Every change is checked
by the real batch parser.

- **Header.** Pick the **Mode** (Image, Video, Slideshow, Scene, Regrade EXR, Relight EXR), and
  optionally **Remote render** (Image and Video only): a saved connection's server renders it
  ([what differs](ClientServer-UserGuide.md#35-what-differs-from-a-render-here)). **Seed from live view** copies the current look, and **Reset**
  starts over. Docked in the Control Center the panel is one column; **⧉ Full size** (or detaching
  the section) opens it in its own window, where the groups, the flags and the command sit side by
  side.
- **Groups** (full size). Each group shows a badge with the number of flags you set, and a yellow
  ⚠ when one of them has a problem. Click a group to jump to it. **All | Set only** filters the
  list to the flags in the command; a flag you clear stays listed until you switch the filter
  again. Groups that don't apply to the mode are hidden, and their flags are kept.
- **Flags.** **⌕ Find a flag** (Ctrl+F) searches names, short aliases (`-w`), help text and
  choices. Typing a value puts a flag in the command; **⟲** takes it out. A set flag has a yellow
  left edge. Hover a row for its full help. A flag that needs another one says so, with a fix such
  as *Add --glass* or *Set --video-motion loop*.
- **Command.** The command line is drawn as tokens: click one to jump to its row. Choose the
  **PowerShell | Cmd | Bash** quoting, then **Copy** or **Save script…**. **Parse pasted** turns the
  box into a text box: paste a command (from any of the three shells, or a saved script) and press
  **Parse** to load it into the rows. A command that can't be read is reported, and the rows stay
  as they were.
- **Environment prefix** ([#1672](https://github.com/AloneButUnsober/FracturingFog/issues/1672)).
  **Seed from live view** also takes the `FF_*` switches set in this session that change what is
  rendered (the GPU route, perturbation, linear approximation, …) and writes them before the
  executable, so the batch takes the same route: `$env:FF_GPU_PERTURB='1'; FracturingFog.exe --batch …`
  (PowerShell), `set "FF_GPU_PERTURB=1" && FracturingFog.exe --batch …` (Cmd) or
  `FF_GPU_PERTURB=1 ./FracturingFog --batch …` (Bash). **Parse pasted** reads the prefix back,
  and the yellow banner names a rendering switch set in this session that the pasted command
  leaves out. **Run** sets the prefix's switches and clears the other rendering switches, so it
  renders what the copied command renders. Switches that only change speed or diagnostics are
  left out.
- **Checks** lists what would stop or change the render: a parser error, unmet needs and conflicts
  (each with a fix or a *Show* link), a missing output path (*Choose…*), and flags that are kept but
  unused in this mode. The yellow banner lists live effects the command can't express.
- **Run** runs the command in the background. A progress bar shows the frame count and ETA, and the
  run log folds away. **Cancel** stops it.
- **Benchmarks and tests** (#1210). Unfold it to time the program or run its test suite, with a report
  folder of your choice. See the [Benchmarks Guide](Benchmarks-Guide.md#benchmarks-and-tests-in-the-command-panel-1210).

### Workspaces and compact panels

A workspace (Control Center ▸ Home ▸ Workspace, or Library ▸ Workspaces) saves where every tool
window sits. The inspector-style panels — **Lighting & FX** and **Relief 3D** — switch to a
**compact layout** by themselves when they are narrower than about 720 px, so they fit side by
side in a workspace: a single header with `‹` [*Section · n / N* ▾] `›`, the section's on / off
switch, **⌕** to find a setting and **⋯** for *Reset <section>* and *Reset all to defaults*; one-line
rows (label · slider · typeable value, changed values in yellow), every setting listed (there is no
Basic / Advanced filter, #2115); and the form's own buttons at the bottom. Widen the panel
and the full layout (section list, footer) comes back. A saved workspace also remembers which
section each of these panels was showing and how far it was scrolled, and reopens them there.

<a id="move-workspace-2468"></a>**Move everything at once.** Drag with the **right** mouse button anywhere on a tool window: all
open windows, the render window included, move together and keep their places to each other. A right
click without a drag still opens the control's menu. The drag does not start on the render window or
on a render docked in an editor, where the right button orbits the camera (3D) or draws the zoom box
(2D); start it on the editor's own controls there (#2468).

<a id="tool-window-buttons-2471"></a>**The buttons in the title bar (#2471).** Every tool window and editor has
these, as far as it has a use for them:

- **Compact** makes the window narrow, so that it shows its compact layout, and brings back the size from
  before. The Color Theme, Scene and User Bulb editors, Math Studio 2D and 3D, the Physics Lab, the Equation Studio, the Sandbox editor, Lighting & FX
  and Relief 3D have it. The button is yellow while the window is compact, also when you made it narrow by hand.
- **Pin** keeps the window above other programs. The button is yellow while it is on. It does not depend on the
  render window's **On Top**: with On Top all tool windows stay above other programs, without it the pinned ones do.
- **F1** opens the help for the window.
- **Minimise**, **Maximise** and **Close** work as in other programs, and so do dragging the bar, a double click on
  it and Windows' own snapping. **Tab** reaches the buttons after the last control of the window.

Dialogs that wait for an answer have **Close** only. The small editors for camera paths and zoom paths, the
help drawer, and all windows on Linux and macOS keep the title bar of the system. `FF_TOOL_TITLE_BAR` in Control Center →
System → **Environment** chooses (`own` or `system`).

**Window sizes and the UI scale (#825).** A window you made larger or smaller by hand, the toolbar and status
panels included, grows and shrinks with the UI scale from that size. Before, it went back to the size it was
first opened with.

Rows of choice buttons (light type, transfer, tolerance…) go on in a second row where a panel is too narrow for
them, so every choice stays in view (#2460).

### Render inside editor windows

The **Color Theme Editor** (#2068) uses this for its studio layout: theme library on the left,
the render (with A | B compare and *Preview on*) and the gradient bar in the middle, and the
kind inspector on the right; floating, it shows the library, the settings and a small live
preview; under 560 px it is a one-section-at-a-time panel. See the
[Colour Theme Editor guide](ColorThemeEditor-Guide.md#2-layout).

The **User Bulb (3D)** editor (#2069) docks the render between its code pane and its tabs, with
the gestures hint on top, a light compass in the corner and the **t** timeline along the bottom;
floating it shows code | tabs (with a View tab for the camera); under 560 px it is a
one-section-at-a-time panel of params, animation, view and render settings. See the
[User Bulb guide](UserBulb-Guide.md#1-open-the-editor).

The **Scene Editor** (#2078) is a timeline: the **Add to timeline** library on the left, the
render in the middle with the camera path and safe frame drawn over it, the transport (play /
pause, Loop shot, Draft / Full) and the timeline lanes (Shots, Camera, global tracks, Audio)
under it, and the Shot / Key / Scene inspector on the right. **Render video…** opens the export
in its own window. With the render in its own window and less than 1000 px, the timeline takes the whole width,
with the library and the inspector side by side under it; under 560 px the library is left out (#2462). **Edit camera path…** opens the camera path editor (#2079): top and side
views, a camera view to pick the target on, timing and shape presets. See the
[Scene Engine guide](SceneEngine-UserGuide.md#the-timeline) and its
[camera path editor](SceneEngine-UserGuide.md#camera-path-editor) section.

The **Color Theme Editor**, the **User Bulb (3D)** editor, the **Scene Editor**, **Math Studio** 2D
and 3D, the **Physics Lab**, the **Equation Studio** and the **Sandbox** editor can show the live render inside their own window (#2067). At 1500 px or wider the render is **docked** beside the controls, with a
pill bar (**⧉ Float**, **Render window**) and a corner showing the render size and frame rate; drag
(left and right button), scroll and double-click work on it as on the main window. Narrower, the render stays in its **own
window** and a strip offers **Snap render window beside me** and **Dock render here** (docks from
about 920 px). Below 560 px the editor is a compact panel. **Float** keeps an editor floating for
the rest of the session; **Dock render here** brings it back.

<a id="docked-render-size-2467"></a>**Size** (#2467). There is one render, and the docked view decides its size: the picture is
calculated for exactly the pixels the view covers, so it is as sharp as in the main window. The
main window meanwhile shows the same picture, fitted. With two docked editors the one you used last
decides. A main window in full screen or Span mode keeps its own size, and the docked view then shows
the picture fitted. Floating the render or closing the editor gives the size back. A recording that
is running keeps the size it began with.

**Without the main window** (#2467). Tick **Minimise render window** at the top right of the docked
picture to keep the main window on the taskbar while an editor has the render, or press `F7` in any
window to do it once. It comes back when you press `F7` again, float the render, narrow the editor
until it no longer docks, close the editor, or click the main window's taskbar button. Open tool
windows stay open, new ones belong to the editor meanwhile, and the main window's shortcuts work over
the docked picture. The little windows that hang on the main window's edge (Mini Map, Mini Depth, the
Post-FX HUD) go and come with it. An editor that has the render also stays open when you minimise the
main window yourself.

### The Animation Editor (#2080)

<a id="animation-editor"></a>
The **Animation Editor** (Library → Animations, or **Edit…** beside a shot's Animation) builds
the procedural animations that regions, slideshows and scene shots play. An animation moves one
or more fractal parameters with simple repeating shapes.

- **Header.** Load a saved animation, rename it, and pick the fractal types it is **For**. The
  types are chips: **+ type** adds another (its parameters must be shared), **×** removes one.
  **Live preview** plays the animation on the render while you edit. **Revert** and **Save**
  work as before. **⋯** holds New, Import…, Delete, Close and the description, category and tags.
- **Parameters (left).** Only the parameters the animation moves are listed, each with its
  kind, shape and cost. The tick mutes a track without removing it, and **×** removes it.
  The rest are listed under **Available for …**; **⌕ Find a parameter** filters them and a
  click adds one. A parameter that one of the target types lacks is flagged in yellow; that
  type skips the track when it plays.
- **Frame cost** (bottom left) counts the playing tracks by cost and compares them with the
  animated-param ceiling (App Settings, or the hardware default). Over the ceiling, the most
  expensive tracks are dropped while the animation plays; the text turns yellow.
- **Motion over time.** Every track is drawn over the animation's **Length**, each between its
  own Min and Max, the selected one brighter. A complex parameter draws its real part solid and
  its imaginary part dashed. An empty Length loops forever; the chart then spans the longest
  track's cycle. **Drag** on the chart to scrub: the render holds the animation at that moment.
  With Live preview on, it plays again when you let go; with it off, the render stays on that
  moment until you press Stop or close the editor (which puts the values back). Click a curve
  to select its track.
- **Shape.** Six buttons: **Hold** (stays at Min), **Triangle**, **Sine**, **Linear**
  (sawtooth), **Lissajous** (circles a complex c) and **CardioidApproach** (walks c along the
  main cardioid toward the cusp at ¼: the faithful parabolic implosion). The last two only
  apply to complex parameters and are greyed out for the others.
- **Range.** The bar spans the parameter's allowed range; drag its two thumbs, or type
  **Min** and **Max**. For Lissajous these are the circle's radius, and for CardioidApproach the
  cardioid angles θ.
- **Speed and phase.** Speed reads as **one cycle every … s**, or switch to **Hz**. **Phase**
  (degrees) sets where in its cycle the track starts.
- **Path of c.** For a complex parameter, the right-hand map is the Mandelbrot-map picker from
  the Params form. It draws the path c takes, with a dot where c is at the playhead. For
  Lissajous, drag on the map to move the circle's centre.

The curves and the path are drawn with the same formulas the animation plays, so what you see is
what renders. Animations saved by the old editor kept a muted copy of every parameter; those
untouched copies are hidden when such an animation is loaded.

#### Look-ahead cache for region animations (#2198)

A region's animation normally plays live: every frame is rendered when it is due, so a heavy
animation (the physics families, a deep view) plays frame by frame. **App Settings → Play region
animations from a look-ahead cache** renders the frames in the background instead and plays them
from memory. While the loop fills it plays at its own speed, in steps at first (every 32nd frame,
then the frames between) and smoother with each pass; once the whole loop is cached it plays at the
chosen frame rate with no more rendering. The status bar shows the pass, the time to full speed
and the frame size. The budget is automatic (a quarter of the computer's memory); a loop that does
not fit at the window's size is cached at a smaller size and scaled up on screen. Frame *k* is the animation at
*k* / fps seconds, the time a batch video renders it at. By default the frames render as the live
view plays them (physics families in fp32 on the GPU when `Ctrl+G` is on); *As a batch video*
renders the exact frames of `--batch --animation` instead, which is slower. A change to the view or any
setting starts a fresh cache. Slideshows, scenes, videos and the editor's live preview still play
live. See [App Settings](../Help/guide/other-windows.md#app-settings) for the options (wait or
skip when a frame is not ready, live or batch-video frames, memory budget, frame rate).

### The Floating Menu layout (retired)

The Floating Menu was a modeless control panel containing every parameter exposed by the renderer.

```
View
  [Reset]  [Span]   [Image]   [Poster]
  [Slideshow]   [Video]   [Close Program]
  ☐ Status   ☐ Grid     Resolution ▾

Region Navigation
  Region ▾
  [Save] [Delete] [Exp…] [Imp…]
  CX  __________
  CY  __________
  Quality ▾
  Zoom  ________
  Iter  ________
  ☐ Lock Iterations
  [Go] [Flip Y] [Copy]

Color Themes
  Theme ▾
  [Exp…] [Imp…] [Delete] [Reload]
  [ Edit Theme… ]

Post-FX
  Brightness: ___  [—————◉—————]  ☐ Lock
  Contrast:   ___  [—————◉—————]  ☐ Lock
  Adaptive:   ___  [—————◉—————]  ☐ Lock
  [ Sweep ]   [5.0]  s

Slideshow
  [ Slideshow Settings… ]

Remote
  Connections   Live Cluster   Render on this server   [ Server… ]
```

The Span / Video / Adaptive Sweep button labels flip while active (`Back`, `Stop`, `Stop Sweep`).

---

## 5. Region Bookmarks

A region captures **center coordinates (with full DD/QD limb fidelity)**, zoom factor, iteration count, fractal type, and an optional preferred theme.

### Saving

1. Pan / zoom to the view you want.
2. Press `V` or click the menu's **Save** button.
3. Type a name. If the name already exists, an overwrite confirmation appears (v0.6.2 added this; previously the existing entry was silently replaced).
4. The new region appears in both toolbar and menu combos.

### Applying

Pick the region in any combo. The view jumps with full precision, iter count restores, fractal type re-selects if it differs, and the preferred theme applies if recorded.

### Params

**Params** (toolbar *Params*, the **P** key, or Control Center ▸ This fractal ▸ *Fractal Params…*)
shows one form per fractal type (#2072). Types that behave alike share one of ten family
templates, so the same kind of setting is always in the same place: **Escape-time 2D**,
**Chaos maps**, **Orbit density**, **3D raymarched**, **Generative**, **Billiards**,
**Physics · Basins**, **Physics · Gravity optics**, **Physics · Waves** and **Special**
(Julibrot Pair, Precision Field, Math Plane). User equations, sandbox equations and User Bulb
open their own editors instead.

- **Header.** The type's name and its family (with the family colour). **Preset ▾** lists the
  type's named presets where it has them (IFS, L-System, attractors, flames, Indra's Pearls,
  Kleinian). **↺** resets this fractal's settings to their defaults: click once to arm it
  (it turns yellow), again within four seconds to reset. **⋯** has *Copy settings* (every
  setting of this type as `Key=Value` lines), *Paste settings* (those lines, or a pasted
  `--param Key=Value …` command) and *⧉ Open as panel*.
- **Tabs.** **Settings** is the type's form. **Rendering** holds settings several families
  share (adaptive anti-aliasing, interior alpha and background, march relaxation, mesh
  export) and appears only when one applies. **Audio** (Fractured Waves) appears on types
  with audio-drivable parameters (see *Driving parameters from audio*).
- **Escape-time 2D tabs** (#2073). Mandelbrot, Julia, Burning Ship, Phoenix, Newton, Nova and
  the rest of the family split their form into **Shape** (the type's own numbers: Julia c,
  the Multibrot power, Phoenix p, the Glynn exponent and c, Newton / Nova roots, …),
  **Interior & domain** (interior alpha and background, domain warp, rotation domains) and
  **Speed & accuracy** (deep-zoom accuracy, solid-region skip, chaos early-out, adaptive
  anti-aliasing), plus **Audio**. The generated types and Teardrop have the adaptive
  anti-aliasing row too, and the generated Z² to Z⁵ the solid-region row. A tab shows only when the type has settings on it, so
  Mandelbrot has no Shape tab. These types have no Rendering tab: its rows are on their own
  tabs instead. Julia's parabolic implosion and *Animate c* rows sit under Shape.
- **Complex-c picker.** Julia c, Glynn c and Phoenix p are set on a small map of the
  Mandelbrot set. Click or drag on it to move the yellow marker; the Re / Im boxes beside it
  follow, and typing in them moves the marker. Click the map, then use the arrow keys to
  nudge the value by 0.01 (**Shift** for 0.001). The marker is drawn hollow when the value is
  off the map. On the Julia picker, hovering shows a small preview of the Julia set for the
  point under the pointer. The map spans −2.25 … 0.75 on the real axis and −1.5 … 1.5 on the
  imaginary axis, and is drawn the same way up as the render window (positive imaginary values
  lie *below* the real axis), so the preview matches the render and **↑** lowers Im.
- **Chaos maps tabs** (#2073). Logistic Bifurcation and Lyapunov use **Map** (the logistic
  seed), **Sequence** (the Lyapunov A/B sequence) and **Speed** (burn-in / warm-up and
  adaptive anti-aliasing). The Lyapunov sequence is shown as letter chips (B chips are
  yellow): click a chip to flip it between A and B, **+ A** / **+ B** add a letter at the end
  (up to 64) and **⌫** removes the last one. The *As text* box holds the same sequence as a
  string; any letter other than A reads as B.
- **Physics tabs** (#2074). Each physics family splits its settings over tabs; a tab shows
  only when the type (and, for some, the current view) has settings on it.
  - **Physics · Basins** (Hénon–Heiles, Three-Body, Magnetised Black Hole, Spinning Binaries,
    Mixmaster, User System, User Hamiltonian, User Potential, Black Hole + Ring):
    **System** (the physics and the energy level: mass ratio, field, spins, the formula,
    energy or Jacobi constant, exit rules), **Launch** (how a pixel becomes a start: launch
    direction and angle, axes, speeds; Three-Body's only in the Fates view), **View** (what
    the pixel shows and how it is coloured) and **Integration** (tolerance, time and step
    limits, crash / escape radii, GPU precision, adaptive anti-aliasing).
  - **Three-Body diagram.** The System tab draws the rotating frame: the heavier primary
    (grey, left) and the lighter one (yellow) sized by mass, the Lagrange points L1–L5, and
    in the Fates view the region a launch at this Jacobi constant cannot reach (dark grey).
    The bar under it spans the useful range of C with marks at C(L1), C(L2), C(L3) and
    C(L4) = C(L5), where the necks round each point open as C falls; click or drag the bar
    to set C (the number box stays).
  - **Physics · Gravity optics** (Black Hole Shadows, Microlensing Map, Cosmic Web):
    **Scene · Camera · Sky / render · Integration · Colour**. Black Hole Shadows picks its
    layout from small pictures (Binary, Single, Triangle, Square, Custom, User Lens), and
    its camera inclination and azimuth can be aimed on the dial on the Camera tab (centre =
    looking down the axis, rim = 180°; the angle round the dial is the azimuth). Cosmic Web's
    settings are grouped under Generator, Box, Render, Volume and Classification weights.
  - **Physics · Waves** (Talbot Carpet, Slit Cascade): **Source · View · Detections**
    (Detections appears when *Show* on the View tab is set to *Detections*). Adaptive
    anti-aliasing is on the View tab. The Detections view, contour lines and the Talbot
    slice overlay read the whole frame, so with one of them on every pixel is sampled. The
    Talbot Source tab plots the grating the carpet propagates, rebuilt from its first
    *Modes* Fourier terms, so a low mode count shows ringing at the slit edges.
  - **Formula boxes.** V(x, y) (User Potential), H(q, p) (User Hamiltonian) and U(x, y, z)
    (User Lens) use the equation editor: **{ }** switches to the code view with colouring,
    and a parse error is underlined where it occurs as well as shown in yellow below. The
    formula applies when you click away or press **Ctrl+Enter**.
- **3D, orbit density, generative and billiard tabs** (#2075).
  - **3D raymarched** (Mandelbulb, Mandelbox, KIFS, Quaternion Julia / Mandelbrot, Bicomplex,
    Coquaternion, Julibrot 3D, Mirror Spheres, Kleinian): **Shape** (the formula's own
    settings, then the camera), **4D slice** (where the 3D cut sits in the fourth
    dimension), **Quality** (DE iterations, Kleinian's step factor, Mirror Spheres' bounces,
    march relaxation and adaptive anti-aliasing) and **Mesh export**. These rows left the
    Rendering tab, which these types no longer show.
  - **4D slice dial.** Quaternion Julia / Mandelbrot, Coquaternion and Bicomplex set their
    slice on a dial: −2 at the lower left, 0 at the top, 2 at the lower right. Drag round it,
    use the wheel or arrow keys to nudge (0.01, Shift 0.1), double-click for 0; the number
    box under it stays typeable.
  - **Kleinian** Custom spheres: the sphere table has column heads (centre x, y, z, radius).
  - **Orbit density** (Buddhabrot, Nebulabrot, Anti-Buddhabrot, Anti-Nebulabrot, Dual
    Buddhabrot): **Sampling** (samples, the orbit cap *Iter high*, quality, Metropolis,
    seed, zoom compensation), **Channels** and **Colour** (Dual Buddhabrot). The Nebulabrots'
    *Iter low* / *Iter mid* sit on Channels with a bar of the three bands: orbits escaping in
    fewer steps than *Iter low* go to the red channel, fewer than *Iter mid* to green, the rest
    to blue. Each band carries its letter (R, G, B); the bar is on a log scale over the three
    decades below *Iter high*, and dragging a yellow divider moves *Iter low* or *Iter mid*.
    The plain Buddhabrot types add the bands back together, so they no longer show these two
    rows. Dual Buddhabrot shows the bar (numbered 1–3, in its channel colours) when *Outcome
    Nebulabrot* is not Off, and picks its three channel colours with colour pickers.
  - **Generative** (IFS, L-System, Strange Attractor, Flame, Plasma, Acid Fog, DLA, Random
    Tiling, Apollonian, Indra's Pearls): **Preset**, **Shape** and **Growth / seed**. Types
    with named presets show them first as a gallery: each preset rendered small with the
    current view and theme (the pictures fill in a moment after the tab opens and are kept for
    the session); click one to use it. Indra's Pearls picks its group family (Maskit, Grandma,
    Riley) as a segmented choice on Shape.
  - **Billiards** (Chaotic Billiard, Billiard Rays): **Table** (the geometry and an editable
    diagram of the table), **Launch / sweep** and **Colour**. The diagram is the Ray paths
    inset's editor: drag a disk to move it, wheel over it to resize, double-click empty space
    to add one, right-click to remove one. The first edit makes the layout Custom, starting
    from the disks shown. The Chaotic Billiard has adaptive anti-aliasing on its Colour tab.
- **Special tabs** (#2076). Julibrot Pair has four tabs: **Field**, **Seeds & map**,
  **Overlays** and **Quality**. The other Special types (Math Plane, Precision Field, Math
  Plane 3D) keep one **Settings** tab.
  - **Field gallery.** *What to measure* shows the 41 fields in six groups (Escape & timing,
    Angles & winding, Stability, Traps & stripes, Themes & outlines, Path interference). Pick a
    group, then click a tile to measure that field. Each tile is the field rendered small with
    the current view, seeds and theme. The tiles of the group on screen fill in one at a time,
    and they render again a moment after the seeds, map, slice or bailout change.
    In a wide window (from about 920 px) the gallery is on the left and the colour mode, with the
    chosen field's settings, on the right (#2513).
  - **How to colour it** lists the seven colour modes. The settings of the chosen mode (layer
    themes, Böttcher domain contours, the 2D palette, phase κ) follow it.
  - **Settings for *field*** shows only the settings the chosen field reads: for example
    *Ratio span* for GreenRatio, the trap shape, scale, frame and angle for the trap fields,
    or κ, γ, η, ℓ and the paths for path interference. A line under it says when the field has
    no settings of its own, when its lines or dots are set on Overlays, or when the colour
    mode does not read the field at all.
  - **Seeds & map**: the map (ComplexPlane or Quaternion), the c-seed on the complex-c
    picker (the Mandelbrot map is a backdrop for orientation; the picker is off while c.x or
    c.y is an image axis or *Mandelbrot control* is on), the number boxes, and for Quaternion
    two dials for k and s_z. The slice axes and the fixed s.x / s.y follow.
  - **Overlays**: the DualOutline outlines, the phase contours over the interference Domain
    colours, the LIC flow texture, and the particle detections.
  - **Quality**: the bailout radius, the Relief height field, interior alpha (which left the
    Rendering tab for this type) and adaptive anti-aliasing. Every pixel is still sampled when
    the picture reads the whole frame: phase contours, the LIC texture, particle detections,
    the JointEqualised colour mode or a Relief height field of its own. Black areas can hold
    isolated threads thinner than a pixel; adaptive anti-aliasing leaves those out.
- **Footer.** How many of this fractal's settings differ from their defaults, and the
  `--param Key=Value` line that reproduces them in a `--batch` command (**Copy** puts it on
  the clipboard). The keys are the ones a saved region stores. **Relief 3D…** and
  **Lighting & FX…** open those dialogs when they apply.
- **Changing type** in the toolbar swaps the form in the same window and resizes it to the
  new form. A form opened with *⧉ Open as panel* stays on the type it was opened for, so a
  workspace can keep, say, the Julia settings beside the render while you browse other types.

In the Three-Body **Lagrange** view the Jacobi constant C is not used (the Lagrange points and
their basins do not depend on it), so the C bar under the diagram is greyed with the caption
*C is not used in this view* and the C number box is disabled, with a tooltip giving the
reason (#2281).

**Amazing Octahedron** (#2229) is a 3D raymarched type with the **Shape** and **Quality** tabs. Shape
has the scale, fold, inversion and shell of the formula, Julia mode with its constant C, the colour
source and the camera. Quality has **Step rule**: *Published* is the author's quick distance, *Bound*
never steps past the surface, and *Auto* picks Bound in Julia mode. See the
[Amazing Octahedron](../Help/library/3d-4d/amazing-octahedron.md) help page.

### Library

The **Library** (#2071; Control Center ▸ Library ▸ *Open Library…*) replaces the Asset Manager.
Everything you've saved is grouped by kind on the left: **Places** (Regions, Workspaces) ·
**Looks** (Colour themes, Lighting & FX presets, Watermarks) · **Motion** (Animations, Scenes,
Slideshows) · **Code** (User equations, Sandbox equations, User bulbs, Systems), each with its count.
**Systems** (#2255) lists the built-in User System examples by group (Pendulums, Oscillators, Maps,
Celestial) and then your saved systems (My systems); its main action is *Open in Physics Lab* (#2256:
the system renders and the Lab opens on it), and **Duplicate** on an example makes an editable copy.

- **Browsers.** Regions, themes and watermarks open as a grid of pictures, workspaces, presets,
  animations, scenes and slideshows as a list, and equations / bulbs as code cards showing the
  first lines of the source. **▦ / ☰** switch between pictures and list. **Mine** hides built-in
  items, **★** shows only favourites, and the box beside them sorts: by name, group, kind, your own
  first, last update (newest first) or approximate size (largest first).
- **List** (☰, #2513). A table with picture, name, group (Systems), *From* (built-in or mine), last
  update, size and ★; a search through every kind adds the kind. Click a column's title to sort by it
  and again to turn the order round; the sort box follows. Items without a date or size stay last. In a
  narrow window the last columns go first; the detail pane has what they say. ↑ / ↓ choose, with Shift
  or Ctrl+A several, and Enter does the main action.
- **Search** at the top looks through every kind at once; clear it to go back to the kind you
  were on.
- **Detail pane.** Click an item to see a large picture, its kind, where it is stored, Created /
  Updated and **Used by** (the scenes, slideshows and workspaces that name it). **✎** renames it
  (Enter to keep, Esc to cancel) and **☆ / ★** makes it a favourite. The green button is the
  kind's main action: *Go to region*, *Apply to view* (themes), *Recall workspace*, or opening
  the item where it is used (Lighting & FX, the Watermark, Animation and Scene editors,
  slideshow settings, the equation editors). **Open in editor**, **Duplicate** (adds "Name (copy)"), **Export…** and **Delete…**
  sit under it. Double-click an item for the main action. *Apply to view* on a theme is the same as
  picking it in the Color Theme gallery: its Lighting & FX come with it unless the lighting is locked.
- **Several at once.** Shift-click selects a range and Ctrl-click adds or removes one; the bar
  at the bottom exports, favourites or deletes the selection.
- **Delete** asks once (click again to confirm), then removes the items at once and shows
  **Undo** at the bottom. Built-in items can't be renamed or deleted.
- **Import…**, **Back up library…** (every saved asset in one `.zip`), and **⋯** (*Export this
  kind…*, *Export everything…*). Drop `.zip` bundles anywhere on the Library to import them.
- **Import .json into (kind)…** at the foot of the detail pane (#780) adds the items of one `.json`
  file to the kind you are on: one item or a list, from an editor's own export, from **Export
  regions…**, or taken out of a bundle. You choose whether items with a name you already have are
  replaced or skipped. A file of another kind is counted as failed and adds nothing.
- **⧉ Panel** opens the kind you are on as its own window, so a workspace can keep, say, the
  Regions browser next to the render.

### Export / Import

- **Exp…** writes your user library to a JSON file.
- **Imp…** merges a region JSON into your library. Name collisions prompt per-region: Skip / Overwrite / Rename.
- **Drag-and-drop an asset bundle** (#531): drop a `.zip` asset bundle (exported from the Library's **Export…** or **Back up library…**) anywhere on the render window to import it. One overwrite prompt appears, then every asset in the bundle is merged and the affected lists refresh — no need to open the Asset Manager first. Multiple `.zip`s dropped at once are all imported; non-zip files are ignored.
- **Asset dates and region pictures** (#2070): the Library shows when each saved asset was
  **Created** and last **Updated**. Fracturing Fog records these whenever a library saves, so an
  asset saved before this version shows "—" until you save it again. Size sorting is marked
  *approx.*: the libraries keep many assets per file, so the size is that asset's share of the
  file. Saved regions get a small picture, rendered once with the default theme and kept with the
  region library (`thumbnails/regions` in the data folder); it is redrawn when the region changes.
  Renaming a region, theme, Lighting & FX preset, watermark or animation in the Library
  also updates the scenes, slideshows and workspaces that name it; batch scripts that name the old
  name are not changed.

### Built-in tour

The shell ships a curated tour: cardioid valley, period-bulbs, seahorse valley, elephant valley, double-spirals, deep-zoom showpieces. Built-ins are read-only — selecting works, deleting does not.

### Slideshow filter

The Slideshow form's **What plays** step (#2082) chooses the regions: **All matching** (every
region the fractal-type and quality filters allow), **Hand-picked** (only the ones you tick; none
ticked plays nothing) or **Favourites** (the regions starred in the Library, copied into the
preset on Save / Start). The old `Include extreme regions` checkbox had stopped doing anything and
is gone; tick or untick **Extreme** under Quality instead. Details:
[Slideshow guide § 2](Slideshow-AudioReactive-Guide.md#2-slideshow-form).

### Randomize color themes (#434)

The Slideshow form's colour-theme choice **Random each region** (formerly the **Randomize color themes** checkbox). When chosen, the slideshow generates a fresh random colour theme for every theme slot (via the same engine as the Color Theme Editor's 🎲) instead of rotating named library themes. **Experimental** (shown only with Random each region) switches the generator from *artful* (clamped, coherent) to *wilder* full-range output. A fixed **Random Seed** reproduces the whole sequence — themes included. The theme *kind* is chosen to suit each region's fractal type: every type gets Gradient / Cycling; orbit-capable types (Mandelbrot, Julia, …) can also draw Orbit-Trap; normal-capable types can draw the Phong3D / PBR3D embossed kinds — so a random theme never lands an orbit-trap on a point-cloud or a 3D lighting rig on a flat histogram fractal.

See [Regions-Guide.md](Regions-Guide.md) for the complete JSON schema.

---

## 6. Color Themes

200+ built-in palettes plus unlimited user themes. Categories include:

| Category | Examples |
|---|---|
| Escape Time | HSV, Fire, Plasma, Inferno, Twilight |
| Distance Estimation | Filament Glow, Dendrite, Distance Heatmap |
| Orbit Traps | Trap Circle, Trap Cross, Trap Image |
| Argument / Binary | Phase Spiral, Binary Decomposition |
| Domain Coloring | Argument HSV, Magnitude Log |
| Stripe Average (TIA) | Stripe Smooth, Stripe Banded |
| Lemniscate | Equipotential Rings |
| Phong3D | Bernstein, Copper Sheen, Solar Wind |
| PBR3D | Cesium Spectrum, Golden Phi |
| Chromostereopsis | Depth-3D Red/Blue |
| Post-Process | Painterly, Film Grain |
| ColorGen | Algorithmically-generated DSL output |
| JSON Imported | User-shared theme files |

Toolbar / Floating Menu Theme combo:
- **Exp…** — save the active theme to a JSON file.
- **Imp…** — load a theme JSON into your library.
- **Delete** — remove a user theme (built-ins protected).
- **Reload** — re-scan disk for edited JSON.
- **Edit Theme…** — open the live-preview editor.

Each theme can carry default Brightness / Contrast / Adaptive values. The Post-FX **Lock** checkboxes prevent a theme switch from overwriting your manual slider values.

---

## 7. Color Theme Editor

A modeless floating window. Open with `T`, the toolbar **Edit Theme** button, or the menu's **Edit Theme…** button.

### Kinds

| Kind | Description |
|---|---|
| Gradient | Multi-stop linear ramp once across iter range |
| Cycling | Same gradient repeated N times (CycleSpeed) |
| Phong3D | Cycling + Blinn-Phong from synthesized normals |
| Pbr3D | Cycling + Cook-Torrance PBR + material bands |

### Editing

- **Color stops** — add / delete / drag-reorder; click swatch for picker; minimum 2.
- **Lights** — Key + Fill + optional Rim. Direction, diffuse, specular, shininess.
- **Material bands (PBR)** — per-iter range (metallic, roughness) tuples.
- **In-set override** — opaque RGB for points that never escape.
- **Post-FX defaults** — per-theme brightness / contrast / adaptive.
- **From Image…** — sample a bitmap via k-means in CIELAB → 5-stop palette.

### Live preview

Tick **Live preview** to push edits through a 150 ms debounce. Calculator re-runs once per debounced commit, not per-keystroke.

### Save

- **Save to Library** validates name + ≥ 2 stops, then upserts into `colorthemes.json`. **v0.6.2 added an overwrite confirmation** when the typed name matches an existing user theme.
- **Export JSON…** writes a single-theme JSON array.
- **Save C#…** writes a compilable `ColorThemeData` C# class for ship-built-in inclusion.

See [ColorThemeEditor-Guide.md](ColorThemeEditor-Guide.md) for a deep-dive plus 20 worked examples.

---

## 8. Post-FX

Three real-time CPU sliders, applied before the BGRA buffer uploads to the GPU.

| Control | Range | Behavior |
|---|---:|---|
| Brightness | −100 … +100 | Additive offset; 0 = neutral |
| Contrast | −100 … +100 | Multiplicative gain; 0 = neutral (1.0×) |
| Adaptive | 0 … 100 | Histogram equalization; 0 = off, 100 = full |

Adaptive surfaces flat detail in deep-zoom shots where iteration counts cluster in a narrow band. Sliders debounce repaints to ~30 Hz so dragging never thrashes the pipeline.

### Lock checkboxes

Each slider has a **Lock**. When ticked, theme switches do not overwrite the current value. Useful for keeping your global brightness preference across theme browsing.

---

## 9. Adaptive Sweep

New in v0.6 — the Sweep button animates Adaptive 0 → 100 over a configurable duration with a sine ease-in/out. Re-press to cancel mid-sweep.

| Field | Range | Default |
|---|---:|---:|
| Duration (s) | 0.25 – 600 | 5.0 |

Use to demo the effect, find the sweet spot for a region, or generate a slow-build dramatic reveal in a video recording.

Internally, the sweep timer ticks at ~20 Hz (50 ms) and writes the slider value through the normal Adaptive setter — the throttled `RepaintWithAdaptive` debounce absorbs ticks at the renderer's preferred cadence.

---

## 10. Slideshow + Video

### Slideshow

Click **Slideshow** to start an auto-cycle. Defaults:

- 30 s per region
- 10 s per theme
- 3 s cross-fade

Configure via **Slideshow settings…** (the Slideshow form, #2082: type cards, then What plays ·
Pacing · Motion · Look · Output, and an **Up next** strip showing the real playlist). See
[Slideshow guide § 2](Slideshow-AudioReactive-Guide.md#2-slideshow-form). Use
**Lock Region** (Control Center → Capture ▸ Slideshow, or the right-click menu) while it runs to hold the region.

#### Record the slideshow to video

Tick **Record this run** on the **Output profile** line (Output step of the Slideshow form)
to record the run. Every slideshow type uses the instant recorder (the same as
**● Rec** / F9): it samples what is on screen at the profile's live capture
fps (holds, leg animations and fades, in real time) from the moment the first
slide is up. On Stop the **Save Recording** prompt offers MP4 H.264 / H.265,
WebM, MKV, GIF or a PNG sequence at the profile's saved fps; with the profile's
*Ask where to save* off, Stop saves straight to its folder. The Output profile
(#2081) is shared by Slideshow, Video Zoom, Scene export and Quick Record — see
[Capture-Guide.md § 3a](Capture-Guide.md#3a-output-profile). It replaced the
*Record Slideshow* box, its encode preset and the Video Settings… dialog (whose
speed / constant rate / reverse / theme fade are now the **Motion** step
of a Video-type preset; #2082 made its speeds Slow 15 s / Medium 8 s / Fast 4 s, as in Video Zoom). The old image-slideshow prompt (*Convert / Save Frames
/ Cancel*) recorded only the cross-fades and is gone.

For headless capture, use the batch CLI:

```
FracturingFog.exe --batch --slideshow ""Default"" --seconds 90 \
                  --width 1920 --height 1080 --encode h264hq \
                  --out C:\out\slideshow.mp4
```

See [Capture-Guide.md §4a](Capture-Guide.md) for the full recording flow and
[§8 Batch CLI](Capture-Guide.md) for more `--slideshow` examples.

### VCR transport

Visible at the bottom of MainWindow while a slideshow is running:

```
◀◀  ◀   ▮▮   ▶   ▶▶
prev prev pause next next
region theme       theme region
```

### Single-shot Video Zoom

**Video** button → the **From → To** form (#2083): pick where the zoom starts
(classic full view, current view or a region) and where it ends (current view, a
region, or typed / pasted coordinates), each with a preview. **⇄** swaps the
direction (zoom out to the classic view; it replaced *Reverse zoom*), and a
depth bar shows how many powers of ten the zoom covers. Timing, Motion + 3D
orbit, theme cycling and the shared Output profile sit below; the form
remembers its choices for the session. See
[Capture-Guide.md § 3](Capture-Guide.md#3-video-zoom-single-shot).

Two-phase motion: 5% pan, 95% log-zoom, both smoothstep-eased.

### Recording

Configure with the Output profile (the Slideshow form's Output step, #2081 / #2082). Batch encoders:

| Format | Notes |
|---|---|
| None | Live playback only |
| MP4 (built-in) | Media Foundation H.264; no external deps |
| Lossless H.264 | libx264 -qp 0, yuv444p, +faststart — needs ffmpeg |
| Lossless FFV1 | FFV1 v3 in MKV — needs ffmpeg |
| H.264 HQ | libx264 -crf 18 — needs ffmpeg |
| PNG sequence | Per-frame lossless dump (any mode) |

MP4 and PNG can record simultaneously. ffmpeg.exe is discovered in the app folder, `<install>\Tools\`, `<install>\Resources\`, or PATH.

### Live TAA tuning during video

The old shell showed three extra sliders while a video zoom was rendering: **TAA Alpha** (temporal blend
strength), **Fade Start** and **Fade End** (the zoom range of the deep-zoom artifact fade). The first is now
**Temporal smoothing** in the Output profile, set before the run; the fade settings have no control any more.
See [Capture-Guide.md § 3a](Capture-Guide.md#3a-output-profile).

---

## 11. Fractured Waves Reactive Audio

Open the **Fractured Waves** form from Control Center → Capture → Slideshow → **Audio Settings…** (or the Slideshow form → Pacing → **Open Fractured Waves…**, which closes the slideshow form and reopens it when you are done). Settings commit on **OK**; **Cancel** discards them (#2084 redesign).

**Source cards** — click one:

| Card | Description |
|---|---|
| System audio | Captures the default audio output. Play Spotify / browser / game; the engine listens. |
| File | MP3 / WAV / FLAC / OGG / AIFF / WMA. Plays through speakers AND drives the detector. A file box and **Browse…** appear under the cards. |
| Microphone | Default capture device. Raise Sensitivity if the signal is low. |
| Fractal synth | Closed-loop showcase: fractal-derived audio drives the slideshow. Synth BPM and the two routing boxes appear under the cards. On Linux and macOS it gives beats but cannot be heard. |

A source this OS can't capture is dimmed ("Not available here"); it can still be picked and saved.

**Record** (every source but File) writes what is being heard to a WAV file in your Music folder; **Use this recording** then makes that file the source, so exports can follow it and carry its sound. The recording goes on when the form closes. See [Recording live audio](Slideshow-AudioReactive-Guide.md#recording-live-audio).

**Add this file's audio to exported videos** (File only) puts the file under recorded Video Zooms and slideshows. It needs ffmpeg.

**Live analyzer** — shows what the beat detector hears, so it is tuned by eye instead of blind. The form turns audio capture on while it is open (the line beside the heading says "Listening to system audio", or whichever source is picked) and off again when it closes, unless something else still needs it (an audio-reactive slideshow, an audio binding, beat sync). Clicking another source card switches what it listens to straight away; the saved source is used again after Cancel.

- **Band bars**: Bass, LowMid, Mid, HighMid and High levels right now. The yellow handle in each bar is that band's **beat weight** (0–200 %, 100 % at mid-height). Drag it up to make that band count more toward beat detection: Bass for kick drums, HighMid for hats. **Reset weights** puts all five back to 100 %. (This replaces the old EQ sliders.)
- **BPM**: the estimated tempo, large ("…" while detecting, "—" with no audio). **Level** is the overall loudness.
- **Flux graph**: the music's spectral change over the last few seconds; white ticks mark the frames that fired a beat. The yellow line is the beat threshold: drag it **down for more beats**, **up for fewer**. That sets **Sensitivity** (0–100 %, shown beside the graph). With no live audio the graph is replaced by a plain Sensitivity slider.
- While audio is running, dragging a band handle or the threshold changes the live detector at once. **Cancel** puts the detector's previous values back; **OK** saves the new ones.
- **Beats per theme / region** (default 8 / 32) and **Fade × beat** (cross-fade as a fraction of a beat, default 0.75) sit under the analyzer. While beats arrive they alone move the slideshow on; without them the timer does: see [Pacing](Slideshow-AudioReactive-Guide.md#pacing).

Parameters are not the only thing that can follow the music: [What can follow the music](Slideshow-AudioReactive-Guide.md#what-can-follow-the-music) lists every switch (slideshow, Pulse, Acid Fog Beat, ASCII Beat, scenes, batch).

Settings persist to `%APPDATA%\FracturingFog\audio-settings.json`.

### Driving parameters from audio

**Drive parameters** in the Fractured Waves form and the **Audio** tab of the Fractal Params panel list every single-number animatable knob of the current fractal, one **card** per knob (complex constants such as Julia's c are not offered). Both places edit the same binding. The Scene Editor's audio tracks use the same card (#2084).

Each card shows, left to right: **▸** (open or close its settings), the on/off box, the knob's name with a one-line summary, a **sparkline** of the source signal over the last few seconds, the **response curve** (signal across, drive up, after curve / invert / gain, with a dot at the signal now), and the **output range** bar with Min, Max and the value the binding asks for now ("/s" in Rate mode). The live parts move only while audio is running. Tick the box to let the music drive the knob; this also opens its settings:

- **Signal**: Bass / LowMid / Mid / HighMid / High, RMS (overall loudness), BeatPulse / DownbeatPulse (a quick hit on each beat / bar), BpmPhaseSaw / BpmPhaseSine (smooth tempo-locked ramps).
- **Curve / Gain / Invert**: shape the signal before it lands.
- **Mode**:
  - **Position**: the music sets the value between Min and Max. The knob follows the music and falls back when it gets quieter.
  - **Rate**: the music sets a *speed*: Min/s .. Max/s units per second, added up over time. The knob keeps flowing and never jumps back. Switching mode re-seeds an untouched range (Rate starts at 0 .. a tenth of the knob's range per second).
- **Edge** (Rate only): what happens at the ends of the knob's range.
  - **Clamp**: stop at the end. The default for most knobs.
  - **Wrap**: jump to the other end. Seamless on looping knobs, so it is the default for Acid Fog `AcidWarpFlow` and angles.
  - **PingPong**: turn around and come back. The music sets the speed and the ends set the direction, so the knob never stalls and never jumps. Best for knobs that don't loop, such as `AcidWarpFrequency` or `AcidWarpWarpStrength`.
- **Attack / Release**: seconds for the drive to rise / fall (0 = instant). A short attack with a longer release turns jittery bands and beat pulses into smooth swells.

Example (Acid Fog, music pushes the patterns from one to the next): `AcidWarpFlow`, Signal RMS, Mode Rate, Min/s 0.05, Max/s 1.5, Edge Wrap, Release 0.8. Enabling an audio drive on `AcidWarpFlow` turns **Morph** on automatically.

Which signal, curve, mode and range to use for a given look: see the [Fractured Audio Cookbook](Fractured-Audio-Cookbook.md) (#1433).

**Recipes** (#1434): the recipe **chips** above the binding cards (Params ▸ Audio and the Fractured Waves form) set a whole recipe in one click. They show the recipes that fit the current fractal: built-ins first, then your own; hover a chip for its description. A fractal with no recipe yet shows a hint instead of the chips, and **Save** still makes its first one.
- **Clicking a chip** sets the recipe's bindings, plus any setting it needs to show (Acid Fog Morph, the Domain-warp toggle). Bindings this fractal can't animate are skipped. With **Replace this fractal's other bindings** on, the fractal's other bindings are turned off; with it off, the recipe is laid over them. (Before #2084 this was a list plus an **Apply** button.)
- **Undo** puts back the bindings and settings from before the last recipe.
- **Save** stores the bindings that are on now as your own recipe (in `audio-recipes.json`). Built-in names can't be reused, and built-ins can't be deleted. **Delete** removes the last chip you clicked if it is one of yours.
- Built-ins: *Acid Fog - Endless flow*, *Acid Fog - Beat nudge*, *Acid Fog - Breathe between patterns*, *Bass-swelled domain warp*, *Spin with the music*, *Fringes collapse on the beat*, *Calm passages hold still*, *Bulb breathes with the bass*, *Downbeat slice*.

An applied recipe is ordinary bindings, so it saves with the region and the Command builder writes it as `--audio-bind`. A batch video can also name a recipe: `--audio-preset "Spin with the music"` (needs `--audio`). Its bindings lie over the region's, and `--audio-bind` lies over both.

Audio drive is saved with the region. A batch **video** plays it from a music file: `--batch --mode video --region "<name>" --audio music.wav` drives the region's bindings at each frame's time (same attack / release / Rate / Edge as live) and muxes the music into the video (#1432). `--audio-bind PARAM=SIGNAL,min=…,max=…` adds or replaces one binding, and the Control Center **Automate** (Command) builder writes one per live binding. An uncompressed WAV needs nothing else; other formats, and the mux, need ffmpeg. A still image renders the knobs at their current values.

A batch **slideshow** takes the same flags (#1688): `--batch --slideshow "<preset>" --audio music.wav` drives each leg's region bindings from the music at the show's time, so the track runs on across legs, and muxes it into the video.

---

## 12. Screenshot + Poster

### Screenshot (Image button)

- One PNG / TIFF / BMP at the current panel resolution.
- Honours live Brightness / Contrast / Adaptive.
- Filename: `FracturingFog_Theme_Region_x...y...z...i..._WxH.png`.
- Watermark embedded (contrast-aware text color).
- In Span mode, covers the entire virtual desktop.

### Poster
<a id="poster"></a>

The **Poster** button, **Ctrl+Shift+P** and the render window's menu all open the same **Poster** form (#2085).
It replaced the old Poster Print dialog and the separate Poster Preview window. The form saves one picture of the
current view at print size.

- **Preview (left).** **⟳ Render preview** renders the real export at up to 1600 px, through the same path as the
  saved poster, with the framing mode and the turn applied. It runs only when you click it. The **paper outline**,
  the dashed **screen frame** ("your screen (16:9)") and the darkened bands where your view is cut follow every
  change at once. A yellow chip says when the picture is out of date ("settings changed since — ⟳ to refresh").
  **Fit / 100%** switches between the whole sheet and the preview's own pixels. **Show screen frame** hides the
  overlay. The watermark is added when the poster is saved, so it is not in the preview.
- **Paper.** One-click sizes: Letter, Tabloid, A4–A1, 18 × 24 in and 24 × 36 in, plus the screen sizes (SD to
  8K UHD), and **Custom**. Width and height are in **in / cm / px**. **⛓** locks the ratio.
  **Portrait / Landscape** swaps the two sides. **Turn the picture 90°** renders the other way round and turns
  the result clockwise, so a landscape view lies on its side on a portrait sheet (the old Portrait checkbox).
- **Print quality.** 150 / 300 / 600 / Custom DPI. Paper keeps its size (more DPI = more pixels); a screen size
  keeps its pixels. The DPI is written into a PNG file (`pHYs`) or a TIFF file (XResolution / YResolution, #2211), so a printer scales it to the paper size.
- **When the shapes differ.** What happens when the paper's shape is not your window's shape:
  - **Fill (crop)** keeps your zoom, so parts of your view may be cut (was *Aspect*).
  - **Show more** keeps your whole view, and extra fractal fills the rest (was *View*).
  - **Fit with bars** shows exactly your view, with bars in the theme's out-of-bounds colour (was *Letterbox*).

  Each card's thumbnail draws the frame for the current paper.
- **Read-out.** Output pixels and megapixels, the estimated memory, and the estimated time. The time is scaled
  from the last preview, so render a preview first. If the poster may need more than half the free memory, a
  yellow warning suggests a lower DPI. Tiled rendering for very large posters is #191.
- **Watermark.** The default (region + theme) or a watermark saved in the Watermark Editor (**Edit…**). The program
  line is always drawn.
- **Footer.**
  - **Format**: PNG / TIFF / BMP. TIFF is LZW-compressed and carries the DPI as its resolution (#2211).
  - **Copy as command** opens the Control Center **Command** panel with this poster as a `--batch` image command
    and copies it.
  - **Render poster…** asks where to save and renders at full size. Click **Poster** again while it renders to
    cancel.

Batch parity: `--width` / `--height`, `--dpi N`, `--rotate`, `--fit crop|more|bars` with `--fit-frame W,H` (the
on-screen size the view was framed on), and `--watermark-name NAME`. A turned live view (Navigate → Turn, #2223)
renders turned on the poster too, in the preview and the saved file; its batch flag is `--view-turn DEG`.

### Remote poster (Control Center → Remote)

Choose a connection and click **Render the live view** under **Render on this server**. In the Command panel set `--width`, `--height` and `--dpi` for your poster and `--out`, then **Run**. The file comes back over TLS. See the [Client / Server user guide](ClientServer-UserGuide.md#33-render-on-this-server).

See [Capture-Guide.md](Capture-Guide.md) for resolution / DPI calculations and ffmpeg flag references.

---

## 13. Fractal Families

The toolbar **Type picker** groups every built-in type by category (Escape-time, Root-finding, Orbit density, Julibrot space, 3D raymarched, Möbius & circles, Chaos & maps, Physics · Gravity / Basins / Waves, Generative, Math Plane, User code, CalcGen) and lists every User Equation / Sandbox / User Bulb saved with the **Promote to fractal list** option under **User code**.

Built-ins:

| Family | Engine | Notes |
|---|---|---|
| Mandelbrot | SP/DD/QD + Pert+BLA | The reference family |
| Julia | SP/DD/QD | Per-pixel z₀ = pixel, fixed c |
| Burning Ship | SP/DD/QD | abs() before squaring |
| Tricorn | SP/DD/QD | conj(z)² + c |
| Multibrot | SP/DD/QD | z^d + c |
| Phoenix | SP | z² + c + p·z_{n-1} (2-step memory) |
| Newton | SP | Root-finding basins |
| Buddhabrot | SP density | Stochastic histogram |
| IFS | Affine | Chaos game |
| L-System | Turtle | String rewriting |
| Strange Attractor | SP density | Clifford / De Jong / Lorenz |
| Mandelbulb (3D) | Raymarch | Triplex power p=8 |
| Tear Drop | SP | Wikipedia-flavoured deformation |
| Mandelbrot Z² Generated | All 5 paths | CalcGen-emitted reference |
| Mandelbrot Z³/⁴/⁵ Generated | Scalar/AVX2/GPU/Pert/BLA | Higher-power generated |
| Tricorn Generated | All 5 paths | CalcGen Tricorn |
| Burning Ship Generated | All 5 paths | CalcGen Burning Ship |

See the Help Centre's **Fractal library** for per-family math + history; the in-app docs cover Mandelbrot / Julia / Burning Ship / Tricorn / Multibrot / Phoenix / Newton / Nova / Buddhabrot / IFS / L-System / Attractor / Mandelbulb / User Equation / User Bulb / Sandbox / Mandelbrot Z² Generated.

### Reference renders

Each thumbnail is the family's *home view* — what you get from a fresh `Reset` with the default HSV palette (or the **New 3D** Phong palette for Mandelbulb). Compare silhouettes against your own renders to confirm the maths and palette dispatch are wired correctly.

![Mandelbrot — the canonical reference family, home view.](../Images/fractals/mandelbrot.png)
*Mandelbrot — `z² + c`, the canonical reference family.*

![Julia — fixed-c slice of the Mandelbrot iteration.](../Images/fractals/julia-default.png)
*Julia — same iteration, but `c` is fixed and `z₀` sweeps the pixel grid.*

![Burning Ship — Mandelbrot with absolute values folded into the squaring step.](../Images/fractals/burningship.png)
*Burning Ship — `(|x| + i·|y|)² + c`. The "smokestacks" come from the abs() fold.*

![Tricorn — Mandelbrot iteration on the complex conjugate.](../Images/fractals/tricorn.png)
*Tricorn — `conj(z)² + c`. Threefold symmetry, hence the nickname.*

![Newton — basins of attraction for z³ − 1.](../Images/fractals/newton.png)
*Newton — root-finding basins. Each colour marks the root a starting point converges to.*

---

## 14. User Equation + Sandbox + User Bulb

Three authoring engines for one-off custom fractals.

### User Equation (CalcGen)

The editor of a User Equation is the **Equation Studio** (#2492), with **one equation box** and a **CalcGen** toggle (#1089).
The equation and its **Problems** and **Derived** tabs are on the left, the settings (Iteration, View, Rendering, Newton) in
sections on the right, and from 1500 px wide the live render is docked between them:

- **The equation** — the equation language: `z*z + c`, `sin(z)`, `if norm(z) > 4 then z else z*z + c`. The safe interpreter renders it live about two seconds after the last keystroke. A typo is selected and a fix suggested (**Apply fix**, shortcut **Ctrl+Period**, the full-stop key; Ctrl and + scales the UI instead). C#-style text (`return Complex.Pow(z, 2) + c;`) is still accepted and translated; **Ctrl+Period** converts it.
- **⋯ → Paste LaTeX / Paste MathML** — convert clipboard math into an equation. With **Tidy brackets** ticked (the default, remembered), redundant brackets are dropped from the import, e.g. `((z^2)) + (c)` becomes `z^2 + c`; a bracket goes only when the equation's meaning is unchanged (#1419).
- **CalcGen** toggle — on: **Apply** (**Ctrl+Enter**) also compiles the equation in the background and loads it, the line below the equation says which of the two is rendering, and **Derived** says what CalcGen will and won't accelerate. **Compile + Save** and **Generate via CalcGen** are in the **⋯** menu. The toggle is saved with the equation and restored when you select it.

3D (Phong) colour themes light a User Equation, a Sandbox equation and the Generated types the same way,
with the **Adaptive** slider at any setting. Until #938 a CalcGen-compiled equation or a Generated type
went flat under a 3D theme once Adaptive was above 0.

- **Save** (**Ctrl+S**) writes over the selected equation without asking; **Save as…** (**Ctrl+Shift+S**) asks for a name. **Revert** goes back to the equation as it was saved or opened. An equation from **Examples…** is unsaved, so Save never puts it over a saved one.
- **Auto-apply** off: an edit is only checked, and renders with **Apply**.

Opening a saved equation or an example clears **Newton Φ**, which would hide it. **Import**, **Delete** and the guides are in the **⋯** menu. F1 on any part opens its help.

```equations
z*z + c                                  // classic Mandelbrot
z*z + (-0.7 + 0.27015*i)                 // Julia: set z₀ seed = c
fold(z)^2 + c                            // Burning Ship
z*z + c + 0.56667*prev                   // Phoenix
```

CalcGen can also **code-generate** a full 5-path calculator (scalar + AVX2 + perturbation + BLA + ILGPU GPU) from a one-line equation. See [CalcGen-UserGuide.md](CalcGen-UserGuide.md).

### Sandbox

The light editor for the same equation language (no .NET access — safe to share), without the CalcGen toggle or the z₀ seed. Since #2493 its window looks like the Equation Studio: Save without a question, Revert, Auto-apply, a problem list, a docked render, and an inspector with Escape radius, *Bail if*, *Replaces the radius* and Smoothing. Those four are shared with the User Equation, and a saved region keeps them. While the text has a problem, the render keeps the last equation that worked. `z*z + c`, `let x = expr in body`, `cond ? a : b`, `if … then … else`, `sin / cos / sqrt / exp / log / conj`, `abs / norm / re / im / arg`.

```equations
z*z + c
let w = abs(re(z)) + abs(im(z)) * i in w*w + c
n < 8 ? z*z + c : z^3 + c
```

### User Bulb 3D

The 3D analogue. Roslyn-compiled `Vec3 Step(Vec3 z, Vec3 c, int n, double[] p)` or `Quat Step` for 4D mode. Mandelbulb-style raymarching with analytic or numerical DE. Animated `t` parameter. OBJ mesh export.

```
Vec3.Pow(z, 8) + c                       // canonical Mandelbulb
Vec3.SphereFold(Vec3.BoxFold(z, 1.0), 0.5, 1.0) * 2.0 + c   // Mandelbox
Vec3.Pow(z, 4 + 2*Math.Sin(t)) + c       // breathing bulb
```

### Code view (all three editors)

Every equation box (User Equation, Sandbox, and the User Bulb source, DE body and
chain-step boxes) has a small **`{ }`** button in its top-right corner that
switches between the plain text box and a **code view** (#1360). The choice is
remembered per window; all User Bulb boxes switch together. The equation text is
identical either way: code view never changes what is saved, rendered or sent to
`--batch`, so turning it off is also "remove formatting".

In code view you get:

- **Line numbers and colouring.** Keywords and types purple, functions blue,
  built-in names (`z`, `c`, `n`, `t`, …) and `.x/.y/.z` members orange, numbers
  tan, comments grey italic. The palette avoids red/green pairs; yellow is kept
  for problems.
- **Bracket matching.** Brackets are coloured by nesting depth, the pair next to
  the cursor is boxed, an unmatched bracket is yellow and underlined, and
  **Ctrl+]** jumps to the partner.
- **Error underlines.** A parse error gets a yellow wavy underline under the bad
  token (a blue one for hints such as "C#-style, Ctrl+Period converts"); hover it
  for the message. The underline follows your edits until the next check, about
  a second after you stop typing. In User Bulb a chain-step error is underlined in
  that step's box. (In the plain text box the bad token is selected instead,
  as before.)
- **Completion.** Start typing a name, or press **Ctrl+Space**: functions (with
  their signature and a one-line description), keywords, types, built-in names,
  names already used in the equation and, in User Bulb, your params and
  chain-step output names. After `.` in User Bulb you get `x y z w`. Picking a
  function inserts `name(`.
- **Signature help.** Inside a function call a hint shows the parameters, with
  the one you are typing in bold.
- **Hover help.** Hover a built-in function or name for its description.
- **Format** (button, or **Shift+Alt+F**). Tidies spacing and indentation in the
  house style (`z*z + c`, `pow(z, 3)`, one statement per line). It only changes
  whitespace, keeps your comments and line breaks, and is refused, leaving the
  text alone, if it would change the equation.
- **( )** (minimise brackets). Removes brackets that don't change the equation:
  `((z*z)) + (c)` becomes `z*z + c`, but `(-z)^2` keeps its brackets. Needs an
  equation that parses.

Format and **( )** are each one **Ctrl+Z** undo step, and say what they did (or
why they didn't) in a short tooltip. Full key list:
[Keyboard-Shortcuts.md](Keyboard-Shortcuts.md#code-view-the---button-in-the-equation-box).

All three engines persist to JSON under `%APPDATA%\FracturingFog\`. Saved entries with **Promote to fractal list** ticked appear in the toolbar Type picker (under **User code**) as first-class fractal types.

---

## 15. Local Server + Remote Client

Render on a workstation, drive from a laptop. Both sides are the same `FracturingFog.exe`.

### Server mode (workstation)

```
FracturingFog.exe --server                       # loopback only
FracturingFog.exe --server --bind 0.0.0.0        # LAN-visible
```

First run generates a self-signed `ca.pfx` / `server.pfx` / `client.pfx` bundle in `%APPDATA%\FracturingFog\server-certs\`.

### Server admin dialog (in-shell)

Floating Menu → **Server…**:
- Status (uptime, in-flight, completed, last error)
- Lifecycle (Start / Restart / Kill)
- Limits (max-minutes / queue depth / max concurrent TLS)
- Rate limit (per-IP / burst)
- TLS hardening (1.3-only / revocation / pinned thumbprints)
- Paths (cert / log / work)
- Stale sweep (auto-purge work dir)

See [ServerAdmin-Guide.md](ServerAdmin-Guide.md).

### Connections (laptop)

Control Center → **Remote**. The master password unlocks the sealed connection vault (AES-GCM, PBKDF2-SHA256 200k iter). Then:
- Add, test, save, duplicate or delete a named server connection (certificate + CA + optional password), and see until when its certificates are valid.
- **Render on this server**: **Render the live view** or **Open in Command panel** open the Command panel with
  **Remote render** on. Set the options and the output file there and press **Run**
  ([how](ClientServer-UserGuide.md#33-render-on-this-server)).

### Remote batch CLI

```
FracturingFog.exe --batch --remote ^
    --connection NAME ^
    --region "Seahorse Valley" --width 3840 --height 2160 ^
    --out C:\out\poster.png
```

The CLI prompts for the master password on stdin (no echo). Exit 0 on success.

Forbidden fractal types (User Equation / Sandbox / User Bulb) are blocked at the protocol layer to prevent RCE — the server only accepts built-in calculators.

See [ClientServer-UserGuide.md](ClientServer-UserGuide.md) for a full walkthrough including cert distribution and the master password vault.

---

## 16. Quality + Precision

| Tier | Zoom ceiling | Iter range | Wheel step | Precision |
|---|---:|---|---:|---|
| Draft | 1×10⁵ | 64 – 256 | ×1.40 | SP only |
| Standard | 1×10¹³ | 256 – 2048 | ×1.20 | SP → DD @ 10¹² |
| High | 1×10²² | 512 – 16384 | ×1.12 | SP → DD @ 10¹² |
| Ultra | 5×10²⁷ | 1024 – 65536 | ×1.08 | SP → DD @ 10¹² |
| Extreme | 5×10⁵⁸ | 2048 – 131072 | ×1.06 | SP → DD → QD |

**Anti-aliasing samples** (Navigate → **AA samples**, #2027). How many points are worked out inside each
pixel and averaged, for smooth edges. **Tier default** keeps the tier's own: 1 on Draft and
Standard, 4 on High and Unbounded, 16 on Ultra and Extreme, plus the extra samples a still view adds while it settles.
**1** turns anti-aliasing off, the settling samples included: the fastest, and what a one-sample benchmark
draws. **4**, **9** and **16** take about that many times the work of 1. The tier still sets the iterations and
precision. The choice is kept between runs, not stored in regions, and used for posters, wallpaper and
saved images too. The Command panel writes it as `--aa-samples`, and the perf HUD shows an `aa` line when it
differs from the tier. While it differs, live cluster mode renders on this machine only.

Auto-promotion is transparent — status bar shows the live label (SP / DD / QD / AVX2 / PT / BLA / QD-PT; a trailing `LA` — e.g. `QD-PT LA` — when the LA stages rendered the frame).

**BLA accuracy (Mandelbrot, Fractal Params → Deep zoom).** At deep zoom the renderer skips blocks of iterations with a bilinear approximation (BLA). The default, **Fast (1e-6)**, can leave some pixels near deep minibrots a few iterations off an un-skipped render, at high iteration counts. That's invisible on busy palettes, but can show on smooth ones. **Balanced (1e-8)**, **Accurate (1e-10)** and **Exact (1e-12)** trade speed for accuracy: on a period-998 minibrot at 1.6×10¹⁵ with 30 000 iterations, Exact took ~5× as long as Fast. Most views look identical at every setting. The choice is saved with regions and carried by `--batch` as `--param BlaTolerance=1e-10`.

**Evaluator (Mandelbrot, Fractal Params → Deep zoom).** How the CPU renders deep zoom. **Auto** (default) uses the **LA stages** (period-synchronised linear approximation, the method of the Imagina renderer) from zoom 10³⁰: 1.2–1.7× faster on the deep built-in regions, 2–5× near deep minibrots. Below 10³⁰ it keeps **BLA**, whose 4-wide rows are faster there. **LA stages** uses LA at every deep zoom (and instead of GPU perturbation when that is on); **BLA** is the renderer before LA. The two agree except for the last few iterations of chaotic boundary pixels, where LA matched exact iteration more often in the tests. Saved with regions; `--batch` carries it as `--param DeepLa=0` (BLA) or `--param DeepLa=2` (LA stages).

**GPU or CPU?** When GPU rendering is switched on (GPU compute for 2D and the physics families, *Use GPU render* for 3D, Backend = GPU for User Bulb), the status bar's **Route** badge also shows where the frame actually ran (written in brackets here):

- `[GPU: RTX 5080]` means the frame ran on the GPU, and names the graphics card it ran on, shortened (brand words such as *NVIDIA*, *GeForce* and *Intel* are dropped; the perf HUD's `gpu` line has the full name). `[GPU fp32: …]` means it ran in single precision, and `[GPU fp32 live: …]` that a physics family's live frame ran in single precision and the view will settle in double (see *Physics families* under [GPU compute](#gpu-compute)). Which card is used is described under *Which graphics card* in [GPU compute](#gpu-compute).
- `[CPU: reason]` means the GPU was asked for but this frame rendered on the CPU. Examples: `[CPU: preview frame]`, `[CPU: froxel + thin-lens]`, `[CPU: zoom > 1e4]`, `[CPU: device faulted]`, `[CPU: GPU too slow]` (the card is far too slow for this fractal, so the CPU is faster). A plain `CPU` means GPU rendering is off, or the fractal type has no GPU path.

The perf HUD's `gpu` line gives the full reason, often with the tracking issue. Below it, the `gclk` line shows the same GPU work timed on the graphics card's own clock: `up` is the upload, `dis` the compute dispatch, `cp` the copy back. These times leave out the waiting and copying the CPU does around the GPU work, which the `gpu dis / rb` figures include. Clicking the badge gives it too. Headless `--batch` runs print the reason to stderr, once per distinct reason.

Perturbation theory + Series Approximation + BLA make zooms past 10²⁵ interactive on consumer hardware.

### GPU compute

At shallow zooms the single-precision Mandelbrot pass can run on your graphics
card instead of the CPU. Turn it on with the **GPU compute** checkbox in the
Control Center, or toggle it any time with `Ctrl + G`. The two stay in sync, so
whichever you use, the other reflects the change.

- **When it engages.** GPU compute covers the fast, single-precision zoom band.
  Once a zoom crosses into double-double / quad-double territory the renderer
  transparently returns to the CPU high-precision path — the checkbox can be on
  without slowing deep dives down.
- **Automatic fallback.** On a machine whose graphics backend can't run the
  compute path, the toggle simply reports that it didn't engage and rendering
  continues on the CPU. Nothing breaks; you just don't get the speed-up.
- **Series Approximation on the GPU.** The polynomial skip that fast-forwards the
  early iterations can run in-shader as well, so the acceleration follows the
  render onto the card. The diagnostic toggles for these stages are listed under
  [Keyboard Shortcuts → Performance & Deep-Zoom Diagnostics](Keyboard-Shortcuts.md#performance--deep-zoom-diagnostics).
- **Buddhabrot family.** Buddhabrot, Nebulabrot and the two Anti types use one
  sampler on the GPU and the CPU, so switching GPU compute never changes the
  picture, and `--batch` renders the same image as the live view. With GPU compute
  on, the first render of each kind (escape or Anti, Standard or HD) measures both
  paths: the GPU takes 1/8 of the first batch and the CPU the rest, so measuring adds
  no samples. Fracturing Fog then keeps whichever is faster on your machine. The status
  bar shows `[GPU: card]`, or `[CPU: CPU faster]`, and the perf HUD shows the measured
  ns/sample. It measures again when the window or sample budget changes by more than
  4×. On a weak card the measuring render takes longer once: up to ~0.5 s on a
  GeForce GT 710. `FF_GPU_BUDDHA=1` forces the GPU and `FF_GPU_BUDDHA=0` the CPU.
  Metropolis sampling and Dual Buddhabrot always run on the CPU.
- **Physics families** (Hénon–Heiles, Three-Body Fates, Spinning Binaries, User
  System, Black Hole Shadows). In the live view, with GPU compute on, their
  trajectories run on the GPU (D3D11, else Vulkan). They used to need *Use GPU
  render* in Lighting & FX, which is off by default, so they stayed on the CPU
  (#2197). Exports, posters and `--batch` keep that rule: the GPU only with *Use GPU
  render* on, and never with `--gpu off`. Their own precision is
  double, and most graphics cards run double many times slower than single, so
  **Physics live precision** (Control Center → Performance) lets
  *live* frames trace in single precision (fp32): while you drag, zoom, change a
  parameter or play an animation. Once the view is still, one more frame renders in
  the family's own precision, the same image an export or `--batch` gives. **Auto**
  (default) uses fp32 when it measures faster than the CPU, **fp32 always** uses it
  whenever there is a GPU, and **Double** never does (the old behaviour). The status
  bar shows `[GPU fp32 live: card]` on an fp32 frame. Single precision moves a few pixels
  on the basin boundaries, which the settle frame puts back.
- **Which graphics card** (#2196). On a machine with two GPUs (a laptop with
  integrated and discrete graphics, or a desktop whose display is plugged into the
  integrated GPU), Fracturing Fog uses the **high-performance** one: Windows' own
  high-performance choice, normally the discrete card. Before, it took the Windows
  *default* adapter, which could be the integrated GPU. On a machine with one GPU
  nothing changes. The renderer and every D3D11 GPU path (GPU compute, deep zoom,
  relief, the physics families, black hole shadows, the Cosmic Web volume) use the
  same card, and `--batch` follows the same rule. To pick another card, set
  `FF_GPU_ADAPTER` in Control Center → System → **Environment** (restart to apply)
  or in the shell before starting Fracturing Fog: a number picks that adapter as
  `FracturingFog --gpuinfo` lists them, other text (or a number that is no adapter's
  index) the first adapter whose name contains it (`5080`, `intel`), and `default` the
  Windows default adapter (the old behaviour). `--gpuinfo` lists the adapters, which
  one Fracturing Fog chose and why,
  whether each runs double precision, and the device each GPU path landed on. The
  window title and the status bar name the card. Vulkan (`--renderer vulkan`) picks
  its own device, preferring a discrete GPU. The discrete card is not always the
  faster one: on the dev machine an old GeForce GT 710 ran the single-precision
  physics kernel slower than the integrated Intel UHD Graphics, but only the
  GT 710 runs double precision.
- **Which card the 3-D fractals use** (#2203). The 3-D fractals (Mandelbulb, the
  Mandelbox and KIFS families, Kleinian, Mirror Spheres, User Bulb, quaternions and
  the rest), the black-hole CUDA/OpenCL route and the GPU post-effects (SSAO, bloom,
  depth of field) run through CUDA or OpenCL, not D3D11, so they pick their device
  separately. They prefer an NVIDIA card through CUDA, then a non-Intel OpenCL GPU,
  then Intel graphics, and the 3-D fractals only use a device that runs double
  precision. Before #2203 they took the first such device in the list, which on
  some machines (an Intel Core Ultra with an RTX 5080) was the integrated graphics.
  `FF_GPU_ADAPTER` applies here too: text picks the first device whose name contains
  it (`5080`), and `default` restores the old first-in-list rule. A number that is
  only a DXGI adapter index matches no device here, so the automatic choice stays.
  `--gpuinfo` and Help → Hardware list these devices and say which one the 3-D
  fractals use and why. `--gpuinfo` also says whether `dxc`, the shader compiler
  Vulkan needs, was found; without it every Vulkan frame renders on the CPU (#2204).
- **Buddhabrot samples and speed.** **Samples** is the budget for a 640×480
  frame. With **Scale samples with window size** (on by default), a larger
  window or export samples proportionally more, so it is as bright and smooth
  as the preview, and takes proportionally longer. Zoom compensation raises the
  sample count as you zoom in (up to 64×, shared with the window factor, so a
  large zoomed frame stays interactive). It keeps the fast uniform sampler up to
  zoom 100 and switches to Metropolis past it; Dual Buddhabrot switches past
  zoom 1.2. Metropolis costs far more per frame (seconds rather than tens of
  milliseconds), so tick it only when you want its look.
- <a id="controls-on-the-picture-2472"></a>**Controls on the picture** (#2472). With the Avalonia surface, controls can lie on the
  render: Math Studio's tools while the render is in its own window, and the status line with its badges
  (Control Center → Windows → Overlays → **Status on the picture**, off at first). Everything beside a control
  still pans, zooms and opens the menu, and the keyboard goes back to the picture after a click. Screenshots,
  posters, videos and batch runs never contain them. They are left out in Mini, Toy, Span, Terminal and
  side-by-side mode. The picture behind them is blurred. On a GeForce GT 710 that halves the frame rate of
  a drag in a 3440x1288 window and costs nothing at 1280x720. `FF_GLASS_BLUR` = `auto` therefore stops the blur by
  itself when the card does not keep up.
- <a id="who-shows-the-picture-2439"></a>**Who shows the picture** (#2439). The finished frame reaches the screen in one of two
  ways. The user interface can draw it like any other control (*Avalonia surface*), or
  Direct3D shows it in a window of its own inside the main window (*native window*, the only
  way before). The pixels are the same, one picture pixel to one screen pixel. The window title says
  which one is in use. `FF_RENDER_SURFACE` in Control Center → System → **Environment**
  (restart to apply) chooses:
  **auto** (default) uses the Avalonia surface on Windows with Direct3D 11. It goes back
  to the native window by itself when the graphics card cannot redraw a window of this
  size in time, meaning about half the screen's rate or less, and tries again when the window is
  made a good deal smaller. An old card does that with large windows: a GeForce GT 710
  above about 2.8 million pixels (2560x1080 is still fine). With Direct3D 12, on Linux and on macOS `auto` is the
  native window. **composition** always uses the Avalonia surface, unless it cannot work at all;
  **native** always uses the native window. Rendering, exports, `--batch` and recording do
  not depend on this switch: they read the same finished frame.

> [!TIP]
> If you are comparing GPU vs CPU output, open the performance HUD with `H` first
> and press `Shift + H` to reset its averages after each toggle — you get a clean
> before/after frame-time read that way.

---

## 17. Persistence

```
%APPDATA%\FracturingFog\
    regions.json                  user coordinate bookmarks
    colorthemes.json              user-imported / authored themes
    colorgen.json                 ColorGen DSL source library
    userequations.json            User Equation source library
    sandboxequations.json         Sandbox DSL source library
    userbulbs.json                User Bulb 3D library + chain steps
    audio-settings.json           audio-reactive slideshow config
    slideshow-settings.json       slideshow timing config
    client-connections.json       sealed mTLS connections
    client-render-presets.json    render presets of the older request form
    server-config.json            local server config
    server-certs\*.pfx            self-signed mTLS bundle
    server-logs\*.log             server session logs
    server-work\                  server scratch dir (auto-purged)
```

All JSON is human-readable indented output via `System.Text.Json`. Region + theme files round-trip with full DD/QD limb fidelity, so paste-back at zoom >10¹⁵ is bit-exact.

---

## 18. Troubleshooting

**Keystrokes ignored after clicking the toolbar.** Fixed in v0.6.2 — toolbar buttons no longer steal focus permanently from the canvas. Click the render surface once if the issue recurs.

**Saving a region/theme/bulb silently overwrote an existing one.** Fixed in v0.6.2 — Save now prompts to confirm overwrite when the typed name matches an existing entry.

**Slideshow VCR row not visible.** The row is only rendered while a slideshow is actively running. Start the slideshow from the menu first.

**Black screen at zoom > 10¹³ on Standard quality.** Auto-promotion is gated by Quality. Use High / Ultra / Extreme for deeper zooms, or pin iterations.

**Video records but the file is missing audio / artifacts.** The Lossless H.264 / FFV1 / H.264HQ presets require ffmpeg.exe on disk. The built-in `none` preset uses Media Foundation MP4 and needs no external dependency.

**Server status pill stays grey.** No local `--server` is running. Open Control Center → Remote → **This computer as server** and click **Start**, or launch `FracturingFog.exe --server` from a separate command line.

**A remote render reports `forbidden-fractal`.** It asks for a User Equation / Sandbox / User Bulb type. These are blocked over the wire. Pick a built-in fractal type instead.

**Sweep button is greyed out.** Adaptive must be enabled (not locked at 0 by a theme). Tick the Adaptive checkbox in Post-FX.

**Screen flickered and the status bar says "GPU reset".** The graphics driver reset (a slow GPU job hit the Windows watchdog, another app, or a driver hiccup). With the default DirectX 11 renderer the app rebuilds its display and its GPU compute on its own, and keeps the last frame on screen. The status bar says "display restored". After three resets in one session, or if the driver does not come back, it says to restart the app instead. GPU deep-zoom perturbation stays on the CPU after a reset it caused.

**The picture stutters, stays black or lies over a menu.** Try the other way of showing it: Control Center → System → **Environment**, `FF_RENDER_SURFACE` = `native` (or `composition`), then **Restart**. The window title says which one is in use. See [Who shows the picture](#who-shows-the-picture-2439).

**Ctrl-Z / undo doesn't work in the canvas.** There is no view-history undo. Save important views as regions before exploring further.

---

### See Also

- [ColorThemeEditor-Guide.md](ColorThemeEditor-Guide.md)
- [Slideshow-AudioReactive-Guide.md](Slideshow-AudioReactive-Guide.md)
- [Regions-Guide.md](Regions-Guide.md)
- [ServerAdmin-Guide.md](ServerAdmin-Guide.md)
- [ClientServer-UserGuide.md](ClientServer-UserGuide.md)
- [CalcGen-UserGuide.md](CalcGen-UserGuide.md)
- [ColorGen-UserGuide.md](ColorGen-UserGuide.md)
- [UserBulb-Guide.md](UserBulb-Guide.md)
- [Architecture-Overview.md](Architecture-Overview.md)
- [Capture-Guide.md](Capture-Guide.md)
- [Keyboard-Shortcuts.md](Keyboard-Shortcuts.md)

---

*Fracturing Fog · Real-time high-precision Mandelbrot exploration · © 2026*
