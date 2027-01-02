# Keyboard Shortcuts

Every keyboard binding in the Fracturing Fog Avalonia shell.

---

## Global (any fractal, any mode)

| Key | Action |
|---|---|
| `M` | Open the **Control Center** (the main menu) |
| `T` | Toggle Color Theme Editor |
| `R` | Reset view to default for the active fractal |
| `V` | Save current view as a new region |
| `Backspace` | **Back** — pop the most recent view off the navigation history and return to it |
| `Esc` | Exit Span mode / stop running slideshow / stop video zoom / close active sub-dialog |
| `Ctrl + Q` | **Close Program**, from any window. Asks first when an editor has unsaved changes. `Q` alone still pans the picture (#2504) |

> [!NOTE]
> `M` opens the Control Center — the single main menu. The old Floating Menu
> window was retired; the toolbar **Menu** button, `M`, and a right-click on the
> render surface all open the Control Center now.

---

## Overlays & Toggles (any fractal, any mode)

These single keys flip an on-screen overlay or open a companion window. They are
ignored while a text box has focus (see [Focus Behavior](#focus-behavior)).

| Key | Action |
|---|---|
| `G` | Toggle the coordinate **grid** overlay |
| `K` | Toggle the **watermark** overlay |
| `B` | Show or hide the **toolbox** on the picture: the Control Center's sections as menus, and your own shortcuts (#2480) |
| `H` | Toggle the **performance HUD** (frame time, iteration budget, precision tier) |
| `Shift + H` | **Reset** the performance HUD's rolling averages — do this before timing a fresh region or video capture |
| `X` | Toggle the **Post-FX HUD** overlay (live brightness / contrast / adaptive readout) |
| `Ctrl + H` | Toggle the **Post-FX HUD** — a second, discoverable binding for the same overlay as `X` (mnemonic: *H = HUD*) |
| `P` | Open the **Fractal Parameters** dialog |
| `O` | **Pin** the math overlay's point under the pointer (View → Math overlay must be on; on a 3D view, the point on the fractal's surface) |
| `F1` | Help for what you are on: in the main window, the current fractal's page in the help drawer on the picture, or in the **Help Centre** when that is open or the picture has no room (press again to close it); in a form, the help drawer for the focused control or the one under the pointer |
| `Shift + F1` | *What's this?* — outline every control with help; click one to read its help (Esc cancels) |
| `[` / `]` | **Previous / next colour theme** in the toolbar Theme gallery's filtered list |
| `Ctrl + K` | **Quick Switch** — find any fractal type, colour theme, region, physics system or command (prefixes `t:` `th:` `r:` `sy:` `>`) |
| `Shift + [` / `Shift + ]` | **Previous / next fractal type** in the toolbar Type picker's filtered list |
| `↑` / `↓`, `Enter`, `Esc` in a **pinned** picker | Show the next entry at once; keep it; close the picker and put the view back as it was (#2479) |

---

## Animations — pause, resume, stop

These work from **any** window, also while a text box has focus (#1245).

| Combo | Action |
|---|---|
| `F8` | **Pause** every running animation where it is; press again to **resume** all of them from there |
| `Shift + F8` | **Stop** every running animation |

They act on everything that moves the picture: region and shot animations, scenes, the slideshow, Warp
(palette cycling), the Acid Fog auto-VJ, the Julia `c` orbit, the Adaptive and L-system sweeps, Math
Plane 2D / 3D Play and scripts, User Bulb time, Pulse and audio-driven parameters. While paused the
window title shows `[PAUSED]`, and you can pan, zoom, change settings and save images as usual.
Starting any animation resumes the others too.

Stopping a region, scene or Julia animation puts the values it moved back, as its own Stop button does.
Pulse and audio-driven parameters follow the music, not a clock: `F8` holds them, `Shift + F8` leaves
them on. A running video zoom can't be paused; `Shift + F8` ends it. The Terminal effects are not
included. Both commands are also in Quick Switch (`Ctrl + K`, then *pause* or *stop*).

---

## The render docked in an editor

While the Color Theme Editor, the Scene Editor, the User Bulb editor, Math Studio, the Equation Studio, the Sandbox editor or the Physics Lab
has the render docked (#2467). Works from **any** window.

| Combo | Action |
|---|---|
| `F7` | **Minimise** the main render window; press again to fetch it back |

The main window's own shortcuts (`M`, `G`, `F9`, …) work over the docked picture as well. See
[the docked render](Avalonia-UserGuide.md#docked-render-size-2467).

---

## Accessibility — keyboard and screen readers

- `Tab` and `Shift` + `Tab` go through a form in the order you read it. In a picker the buttons of its header come last.
- In Quick Switch (`Ctrl` + `K`) `Tab` steps through the chips instead.
- The toolbox's buttons do not take the keyboard, which stays with the picture. Quick Switch runs the same commands.
- Buttons that show only a symbol (`⋯`, `↺`, `✕`) have a name for screen readers: their label, or the first sentence of their
  tooltip.

---

## Accessibility — UI Scale

Resize the whole interface — every dialog, menu, and companion window — up or
down along a fixed ladder. The choice is remembered between sessions.

| Combo | Action |
|---|---|
| `Ctrl` + `+` | **Increase** the global UI scale one step (`Ctrl` + `=` also works, and the numeric-keypad `+`) |
| `Ctrl` + `-` | **Decrease** the global UI scale one step |
| `Ctrl` + `0` | **Reset** the UI scale to 100% |

> [!NOTE]
> These work from **any** window, including the main render window, so you can
> resize the dialogs without first clicking into one. The render surface itself
> is deliberately **not** scaled — only the surrounding UI chrome — so the
> fractal view keeps its exact pixel framing.

---

## Composition & Export Preview

Aids for framing a shot the way the poster / wallpaper export will crop it
(see the [poster / wallpaper export](Capture-Guide.md) flow).

| Combo | Action |
|---|---|
| `Ctrl + Shift + P` | Open the **1:1 poster / wallpaper preview** — renders the current view through the export path in its own window so you see exactly what will be written. |
| `Ctrl + Shift + F` | Toggle the **export-aspect frame guide** — an overlay at the wallpaper (multi-monitor union) aspect, so you can compose inside the shape the export will use. |

---

## Performance & Deep-Zoom Diagnostics

Advanced switches for tuning the Mandelbrot render path. The GPU toggle is an
everyday speed control; the `Ctrl + Shift` combos are diagnostic — they turn off
one accelerator at a time so you can tell which math stage is responsible for a
visual artifact deep in a zoom. While a diagnostic is off, the window title gains
a suffix such as `[ACCEL OFF]` or `[SA OFF]`, the status bar says **Diagnostics on**, and
**Performance** in the Control Center has a yellow dot, so you never forget it is engaged.

| Combo | Action |
|---|---|
| `Ctrl + G` | Toggle **GPU compute** for the single-precision Mandelbrot path, using whichever compute backend the session attached (D3D11 on Windows, or Vulkan/SPIR-V under `--renderer vulkan`). Falls back to CPU automatically on backends that cannot engage it; the Control Center checkbox stays in sync. |
| `Ctrl + Shift + A` | Toggle Mandelbrot **acceleration** (perturbation / BLA fast path). Off = plain per-pixel iteration. |
| `Ctrl + Shift + S` | Toggle **Series Approximation** — the polynomial skip that fast-forwards the first thousands of iterations near the reference orbit. |
| `Ctrl + Shift + D` | Toggle **double-double (DD) BLA** precision on the bilinear-approximation step. |
| `Ctrl + Shift + G` | Toggle the **GPU relief-raymarch** path (default ON). Off forces the CPU sphere-trace — the parity oracle. The title gains `[RELIEF GPU OFF]` while it is off. |

> [!TIP]
> Chasing pixelation or smearing that only appears past a very deep zoom? Turn
> the accelerators off one at a time with the `Ctrl + Shift` combos and watch
> whether the artifact disappears. Whichever toggle "fixes" the image names the
> stage that needs attention. For the theory behind these stages see
> [Deep-Zoom & Perturbation](../Deep-Zoom-Perturbation.md).

> [!NOTE]
> Bare `A` and `S` are the WASD pan / zoom keys during 2-D and 3-D navigation, so
> the diagnostic toggles deliberately live on the `Ctrl + Shift` layer to stay
> out of their way.

---

## 2-D Navigation (Mandelbrot, Julia, Burning Ship, …)

| Key | Action |
|---|---|
| `W` | Zoom in (centred) |
| `S` | Zoom out (centred) |
| `A` | Pan left |
| `D` | Pan right |
| `Q` | Pan up |
| `E` | Pan down |
| `Shift + W` / `Shift + S` | Quarter-step zoom in / out (fine) |
| `Shift +` pan key | Quarter-step pan (precise nudge) |

---

## 3-D Navigation (Mandelbulb, User Bulb 3D)

| Key | Action |
|---|---|
| `W` | Move camera closer (distance −) |
| `S` | Move camera farther (distance +) |
| `Shift + W` / `Shift + S` | Quarter-step camera distance (fine) |
| `A` | Pan left (screen-space) |
| `D` | Pan right |
| `Q` | Pan up |
| `E` | Pan down |
| `↑` | Tilt camera up (phi +) |
| `↓` | Tilt camera down (phi −) |
| `←` | Orbit camera left (theta −) |
| `→` | Orbit camera right (theta +) |
| `PgUp` | Light azimuth − |
| `PgDn` | Light azimuth + |
| `Home` | Light elevation − |
| `End` | Light elevation + |

---

## Mouse — 2-D

| Input | Action |
|---|---|
| Wheel up | Zoom in at cursor |
| Wheel down | Zoom out at cursor |
| Left-click drag | Pan (fast pass mid-drag; full re-render 300 ms after release) |
| Double-click | Center on point + zoom in one step |
| **Right-click drag** | **Highlight-to-zoom** — marquee box; release centers + zooms to fill rectangle |
| `Alt` + double-click | **Relief DOF focus pick** — sets the depth-of-field focal plane from the clicked pixel's depth. Only on the Relief 3D raymarch with perspective + depth of field; a normal recenter otherwise. |
| `Ctrl` + click | **Pin a billiard ray** — with the Chaotic Billiard ray-path inset open (Control Center → Windows → **Ray Paths**, or **Ray paths...** in the billiard parameters), pins the ray under the pointer so you can compare it with its neighbours (up to 4; the oldest drops). Hovering traces the ray under the pointer. The inset is live only and is never part of a render or export. A normal pan otherwise. |

In **Billiard Rays** (#1523) the same inset shows the rays that pass through the hovered pixel, and `Ctrl` + click pins
them as a set, up to four sets.

In the billiard layout editor (the diagram on the parameters' **Table** page, or the Ray Paths window), `Ctrl` + `Z`
undoes the last change to the disks and `Ctrl` + `Y` redoes it (#1528). Click the drawing first.

---

## Mouse — 3-D

| Input | Action |
|---|---|
| Wheel up | Zoom in (camera closer) |
| Wheel down | Zoom out (camera farther) |
| Left-click drag | Pan in screen space |
| Right-click drag X | Orbit theta (azimuth) |
| Right-click drag Y | Orbit phi (elevation, **inverted** for natural ""tilt up"" feel) |
| **Middle-click drag** | **Marquee zoom** — the 3-D equivalent of the 2-D right-drag box; release recenters the camera target and zooms to fill the rectangle (right-drag stays camera-orbit in 3-D) |

---

## Mouse — Tool Windows

| Input | Action |
|---|---|
| **Right-click drag** on a tool window | Moves all open windows together, the render window included |
| Right-click drag on a render docked in an editor | As on the render window: orbit in 3-D, zoom box in 2-D (#2468) |

---

## Focus Behavior

Keyboard pan / zoom / camera keys are **ignored** while any text box has keyboard focus (CX, CY, Zoom, Iter, the equation editor, the search boxes in the Type picker, Theme gallery and Quick Switch, …).

Clicking the render surface restores focus to the canvas — including after a toolbar click. (v0.6.2 fixed a regression where toolbar interaction permanently stole focus.)

If keystrokes feel ""dead,"" click the rendering area once before pressing them.

---

## Slideshow VCR (mouse only)

The transport bar at the bottom of MainWindow exposes:

| Button | Action |
|---|---|
| ◀◀ | Previous region |
| ◀ | Previous theme within region |
| ▮▮ | Pause / Resume |
| ▶ | Next theme within region |
| ▶▶ | Next region |

Visible only while the slideshow is running.

---

## Sub-dialog Hotkeys

### Color Theme Editor

| Key | Action |
|---|---|
| `Ctrl+S` | Save to library |
| `Ctrl+E` | Export JSON |
| `Esc` | Close (cancels live preview if Live Preview is on) |

### User Equation / Sandbox / User Bulb editor

| Key | Action |
|---|---|
| `Ctrl+S` | Save under current name |
| `Ctrl+Shift+S` | Save As |
| `F5` | Force recompile |
| `Ctrl+Period` | **Apply fix**: replace the highlighted typo with the *Did you mean* suggestion, or convert C#-style text (User Equation, User Bulb). This is the full-stop key, not `Ctrl` and `+` |
| `Esc` | Close |

#### Code view (the `{ }` button in the equation box)

These work while the code view is on (#1360). The plain text box keeps the
ordinary text-box keys.

| Key | Action |
|---|---|
| `Ctrl+Space` | Open the completion list (functions, keywords, built-in names, your names) |
| `Enter` / `Tab` | Accept the selected completion |
| `Esc` | Close the completion list or the signature hint |
| `Ctrl+]` | Jump between a bracket next to the cursor and its matching bracket |
| `Shift+Alt+F` | **Format**: tidy spacing and indentation (also the **Format** button) |
| `Ctrl+Z` | Undo (a Format or **( )** bracket tidy is a single undo step) |

The UI-scale keys `Ctrl+=` / `Ctrl+-` / `Ctrl+0` keep scaling the interface
while you type in the editor; they never edit the equation.

### Equation Studio (#2492) and Sandbox editor (#2493)

The editors of the User Equation and [Sandbox](../Help/library/authoring/sandbox.md#the-editor) types; see [User Equation](../Help/library/authoring/user-equation.md#the-equation-studio).
The code box also takes the completion keys above.

| Key | Action |
|---|---|
| `Ctrl+Enter` | **Apply**: render the equation now; in the Equation Studio with CalcGen on, compile and load it |
| `Ctrl+.` | **Apply fix**: put the problem's suggestion in place |
| `Ctrl+S` | **Save** over the selected equation; an unsaved one asks for a name |
| `Ctrl+Shift+S` | **Save as…** |

### Physics Lab (#2256)

See [Physics Lab](../Help/authoring/physics-lab.md). The code box also takes the completion keys above.

| Key | Action |
|---|---|
| `Ctrl+Enter` | **Apply**: render the system text (only when it compiles) |
| `Ctrl+.` | **Apply fix**: put the problem's suggestion in place |
| `↑` / `↓` (the line above the tabs under the code) | Drawer higher / lower |
| `Alt + ←` (Math Studio or the render, after **J** sent a User System path) | Back to the system's view and the Physics Lab |

### Control Center (main menu)

| Key | Action |
|---|---|
| `Esc` | Close the pop-out / detached section window (does not exit the program) |
| `Enter` (inside the Explore section's CX/CY/Zoom/Iter fields) | Apply (same as the **Go** button) |

### Help Centre

See [Using Help](../Help/guide/help-centre.md).

| Key | Action |
|---|---|
| `Ctrl + F` | Search every help page, guide and note |
| `↓` / `↑`, `Enter` (in the search box) | Move through the results, open one |
| `Esc` (results open) | Close the results list |
| `Alt + ←` / `Alt + →` | Back / forward through the pages you opened (also the mouse's side buttons) |
| `Esc` | Close |

### Contextual help (every window)

See [Help where you are](../Help/guide/help-centre.md#help-where-you-are).

| Key | Action |
|---|---|
| `F1` | Help for the focused control, or the one under the pointer (then its section, its form, the current fractal, Help home) |
| `Shift + F1` | *What's this?*: outline the controls with help; the next click opens help instead of acting |
| `Esc` | Cancel *What's this?*; close the help drawer |
| Right-click | **? Help on '…'** at the top of the control's menu |
| **F1** button in the title bar of a tool window | Help for the window (#2471) |

### Remote connections

| Key | Action |
|---|---|
| `Enter` in the master password field | Unlock the connections |

---

## Right-Click Sort Menus

| Combo | Right-click options |
|---|---|
| Region (toolbar OR Control Center → Navigate) | Default · By Fractal Type → \<type\> |
| Theme (toolbar OR Control Center) | Default · All A–Z · per-kind filter (Cycling / Phong3D / Pbr3D / …) |

The selected sort persists until changed (per-shell, not on disk).

---

## Modifier Combinations

| Action | Combo |
|---|---|
| Lock current region in slideshow | `Shift` + click Slideshow button |
| Quarter-step pan | `Shift` + pan key |
| Quarter-step zoom / 3-D distance | `Shift + W` / `Shift + S` |
| Custom — TODO | (none reserved) |

---

*Keyboard Shortcuts · Fracturing Fog v0.6.x · © 2026*
