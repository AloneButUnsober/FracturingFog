---
id: guide/control-center
title: Control Center sections
aliases: [Control Center sections]
category: guide/using
contexts: [cc.home#home, cc.navigate#navigate, cc.look#look, cc.library#library, cc.windows#windows, cc.remote#remote, cc.performance#performance, cc.system#system, cc.system#file-locations, cc.environment#environment, cc.this-fractal#this-fractal, render.docked#the-render-docked-in-an-editor]
related: [User/Avalonia-UserGuide.md, User/Capture-Guide.md, Help/guide/batch-cli.md]
types: []
---

# Control Center sections

The Control Center is the main menu (toolbar **Menu**, the **M** key, or right-click on
the render). Its sidebar groups the sections below. Each section is a set of cards; the
**?** beside **Detach section** opens help on the section showing, and **F1** on a card
opens its part of this page. **⧉** in a card's corner opens just that card in its own window; a
saved workspace remembers it (#2111). The tour of the Control Center as a whole is in the
[user guide](../../User/Avalonia-UserGuide.md#the-control-center-2062).

## Home

### Now showing

The current fractal type, region and colour theme, each with **Change…** to search for
another (Quick Switch: `t:` types, `r:` regions, `th:` themes), plus the zoom, iteration
count and quality, beside a small live picture of the view. On a User System view, **Edit system…** beside the type opens the Physics Lab
(#2256) on its text. The search is a panel that can be moved, sized and pinned: see
[Move, pin and resize the pickers](toolbar.md#move-pin-and-resize-the-pickers).

### Workspace

Saved window layouts. **Recall** restores the chosen one; **Save…** stores the current
arrangement of windows under a name. The Library section manages them.

To move everything at once, drag with the **right** mouse button anywhere on a tool window: all open
windows, the render window included, move together. Over a docked render the right button belongs to
the picture instead (#2468).

The title bar of each tool window has the buttons **Compact**, **Pin**, **F1**, Minimise, Maximise and
Close, as far as the window has a use for them (#2471). **Compact** goes to the narrow layout and back,
**Pin** keeps the window above other programs. See
[the user guide](../../User/Avalonia-UserGuide.md#tool-window-buttons-2471).

Below the cards: **Quick actions** (Surprise me, Zoom to minibrot, Save region, Image,
Record, Slideshow) and **Recent places**, the regions you visited last, each with its picture.

## Navigate

### Location

The view's centre (**CX**, **CY**), **Zoom** and **Iterations**; edit them and press
Enter or **Go**. **Lock** keeps the iteration count while you pan and zoom. **Pipe
notation** shows and copies the centre as exact limbs (`Hi|Lo|…`) for deep zooms; paste
accepts either form. **Flip Y** turns the imaginary axis over. **Copy** puts the location
on the clipboard, and **Import .kfr…** opens a Kalles Fraktaler location.

An imported .kfr file also sets the fractal type, its parameters and the turn. A Kalles
Fraktaler formula that is not one of the program's own types opens as a User Equation. The
line under the button says what the file became, or why it was refused. See the
[Capture Guide](../../User/Capture-Guide.md#kalles-fraktaler-locations-1615).

**Turn (°)** turns the picture clockwise by that many degrees (type it and press **Go**);
**Level** turns it back. A 2-D scene shot's camera track sets it while it plays or when you
scrub, and **Capture view as key** records it. Pan and zoom follow the turned picture. It
applies to flat 2D views only (3D and Relief 3D have their own cameras), regions don't
store it (loading one levels the view), and the grid, heatmap and 2D math overlay are hidden
while the picture is turned. A still keeps it (`--view-turn`). See the
[Scene Engine guide](../../User/SceneEngine-UserGuide.md#2d-camera-track).

### Regions

The saved places for this fractal type, as cards with a picture. Click one to go there. The
buttons above narrow the list: **All types** shows every region, **★ Favourites** only the ones
with a star, **Mine** only the ones you saved or imported. Click the star on a card to add or
remove it; the Library and Quick Switch use the same stars.

Right-click a card for **Edit metadata…**, **Export…** and **Delete…** (the last two for your own
regions only). A picture is drawn the first time its card is shown and then kept, and it is drawn
again when the region changes. A card says *no picture* when the region needs a formula of your
own to be compiled first, or takes more than 20 seconds to draw. Every picture uses the same
colour theme, because regions are not tied to one.

The **⋯** menu acts on the selected region or on all of them: **Edit region metadata…**, **Export regions…**, **Import regions…** and **Delete
selected region**. See [Regions](regions.md).

## Discover

Tools that find interesting places: zoom to a minibrot, snap to a spiral, Julia morph,
period detection, external angles, critical points and Auto-explore. They are described
in the [user guide](../../User/Avalonia-UserGuide.md#finding-minibrots-and-spirals-control-center--discover).

The Julia morph path is a list under its button: click a layer to go to it, **Undo step**
removes the last one, **Clear** removes them all, and **Save…** keeps the path with a region,
for the **Julia morph** video motion and for a later session. **Show** beside **Detect
period** draws a box around the minibrot it finds.

## This fractal

Changes with the current type. **Fractal Params…** opens the type's own form and
**Change type…** picks another. **Math Plane** switches to the Math Plane in 2D or 3D. For
Acid Fog, the **auto-VJ** card holds each pattern while the palette cycles, then moves on
(**Lock** freezes the pattern, **Beat** follows the music, **Next ▸** skips). F1 here
opens the current fractal's page in the library.

## Look

### Colour theme

The active colour theme. **Browse themes…** searches them all, **Edit…** opens the Colour
Theme Editor, and the menu beside it imports, exports, reloads and deletes user themes.
**Save Lighting → Theme** stores the current Lighting & FX settings with the selected user
theme. See [Theme editor](theme-editor.md).

### Relief 3D

The switch turns a 2D fractal into lit terrain. **Mode** is **Flat relief** (the flat picture,
shaded as if raised) or **3D view** (a camera looking across the terrain), and **Quality** sets the
3D view's Draft, Preview or Final step (*Custom* = your own mix). The line below counts the
settings that differ from their defaults. **Open Relief 3D…** opens the inspector with all of them.
**GPU relief raymarch** (Ctrl+Shift+G) renders it on the graphics card; off uses
the CPU. Guide: [Relief 3D](../../User/Relief3D-Guide.md).

### Lighting & FX

The first line says what the lighting does now (lights, shadows, ambient occlusion, fog). **Fog
look** sets the fog to one of the presets and leaves the other settings alone; the lit one is the
fog in use. The line below counts the settings that differ from their defaults. **Open Lighting &
FX…** opens the lights, shadows, ambient occlusion, fog and tone-mapping inspector. **Lock Lighting & FX** keeps those settings when you pick another theme. Guide:
[Lights](../../User/Lights-Guide.md).

### Post-FX

Image adjustments after colouring: **Brightness**, **Contrast**, **Adaptive** contrast and
**Gamma** (each with a lock that keeps it when the region changes), **Deband** (an
ordered dither that smooths gradient banding) and **Alpha preview** (shows translucent
theme colours over a checkerboard; saved images keep their alpha). **Loop** sweeps
Adaptive over a set time (Forward, Reverse or Ping-Pong). The same controls float over the
render in the Post-FX HUD (**X**).

## Make

The fractal QR code: a scannable QR code drawn into the fractal, with 3D bevel, Relief 3D
extrusion and a 3D-printable tile. Guide:
[QR code](../../User/Capture-Guide.md#2a-qr-code-a-fractal-that-scans).

## Capture

Stills and video, quick recording, the slideshow, text art and the watermark. Guide:
[Capture](../../User/Capture-Guide.md).

## Command

Builds a headless `--batch` command from the live view, checks it, and runs it locally or
on a render server. Guide: [Batch and the command line](batch-cli.md).

## Library

### Regions

Saved places: centre, zoom, type, theme and look. **Region Editor…** edits them.

### Themes

**Theme Editor…** edits colour themes.

### ColorGen

Algorithmic palettes written in the ColorGen language; **ColorGen Editor…** opens the
editor.

### Scenes

Shot lists with camera paths, timing and audio; **Scene Editor…** opens the
[Scene Engine](../../User/SceneEngine-UserGuide.md).

### Animations

Parameter animations attached to regions; **Animation Editor…** edits them.

### All assets

**Open Library…** opens the Library window, which lists every saved asset.

### Workspaces

Saved window layouts: **Save**, **Recall**, **Delete**, **Import** and **Export**.

## Windows

### Tool windows

Buttons that open and close the floating windows (lit = open): Mini Map, Mini Depth, the
Post-FX HUD, the Status Panel, the Toolbar Panel, Ray Paths (the inset for Chaotic Billiard and Billiard Rays),
Lighting & FX, and Big Buttons, the three-button screen for children.

### Render window

**Reset** returns to the default view. **Span** stretches the window across every
monitor, **Mini Mode** shrinks it to a drag handle, and **Toy Mode** hides the toolbar and
status bar for a clean canvas. **Size** sets exact dimensions, and **Keep render window on
top** keeps it above other programs.

### The render docked in an editor

Six editors can hold the live render: the Color Theme Editor, the Scene Editor, the User Bulb editor,
Math Studio 2D and 3D, and the Physics Lab (#2067). The docked picture is calculated at the size it is
shown at, one picture pixel to one screen pixel (#2467). The render window shows the same picture,
fitted, until you float the render or close the editor; then its own size counts again.

**Minimise render window**, at the top right of the docked picture, puts the render window on the
taskbar whenever an editor has the render. It is off at first and is remembered. **F7** does it once,
in any window, and fetches the render window back. It also comes back when you float the render, make
the editor too narrow for it, close the editor, or click its taskbar button. If you fetch it back
yourself, it stays until the render is docked again. Tool windows that are open stay open.

The mouse works on the docked picture as on the render window. A right-drag orbits the camera in 3D
and draws the zoom box in 2D. To move all windows together, right-drag on the editor's own controls
(#2468).

### Overlays

**Status**, the coordinate **Grid** (with labels in fixed or scientific form) and the
**Math overlay**, which draws the orbit of the point under the pointer (**Follow pointer**
off keeps it on the pinned point; **Pin last point** pins it).

**Status on the picture** (#2472) lays the status line and its badges along the bottom of the
picture, also while the status bar is off. Only the badges take the mouse; a drag or the wheel
over the text still moves the view. Screenshots, posters and videos do not contain it. It needs
the picture drawn by the user interface (see [Who shows the picture](#who-shows-the-picture)).

**Toolbox** (#2480, key **B**) puts the sections of the Control Center on the picture as a column of
icons with menus: see [Toolbox on the picture](toolbox.md).

### Trust overlay

Marks the pixels of the shown frame that the render cannot vouch for, in one of three
styles: **Desaturate** (grey, the rest keeps its colours; black stays black), **Hatch** (diagonal lines) or
**Marker colour** (flat, yellow at first; it also shows single pixels that a hatch can
miss). It is off at every start. Choose what to look for:

- **Undecided**: launches of a physics or root picture that reached no outcome by the
  time limit.
- **Stopped early**: launches that ran out of steps, whose step size collapsed, or that
  ended as a number that is not finite.
- **Drift**: launches whose energy, or other conserved quantity, moved by more than the
  **Drift limit** between launch and outcome. Empty means automatic: 1000 times the
  integrator's tolerance, as the Drift badge (0.01 for a fixed-step method). A User System whose friction or drive
  changes the energy has no drift to mark. A block filled from its outline
  (solid-region skipping) takes the drift of its outline, as it takes its outcome.
- **Iteration cap**: escape-time pixels that used every iteration. They are drawn as
  inside the set; most are, and some may only need more iterations.
- **Whole frame**: a view past the zoom where its centre shows no more detail, one too
  deep for the double precision it was drawn in, or a live frame in cheaper arithmetic. A doubt about the whole frame greys or hatches all of it.

The line below counts what was marked, or says why nothing can be. 3D views, Relief 3D
and frames from the cluster have no marks, and neither do types that keep no such data.

The marks stay on the screen: Save Image, posters and window recordings leave them out
unless **Also on saved pictures** is on, and then the Command panel's command has them
too. From the command line (image mode):

```text
--trust-overlay desaturate|hatch|marker
--trust-doubts stopped,drift    (undecided, stopped, drift, cap, frame; default all)
--trust-drift 1e-6              (0 = automatic)
--trust-color FFCC00
--trust-mask mask.png           (white = marked; works without --trust-overlay)
```

The run prints how many pixels were marked and why. Whether the pixels that are
not marked are right is another question: see [Reliability](reliability.md). The status bar's badges give the
same facts as numbers, see [Toolbar](toolbar.md#badges-2272).

### UI & text scale

**A−**, **A+** and reset change the size of every window and dialog (Ctrl+−, Ctrl+=,
Ctrl+0).

## Advanced

Advanced is now three sections: [Remote](#remote), [Performance](#performance) and
[System](#system). Nothing went away. A saved workspace with a window of the old section opens
the part that replaced it.

## Remote

### Connections

Other computers that render for you, each with its state and its certificates. **Test connection** asks
the server for its status without rendering anything. Everything about it is in the
[Client / Server user guide](../../User/ClientServer-UserGuide.md#3-connections-and-remote-renders).

### Live Cluster

Hands the live view's heavy frames to the chosen connection's render cluster:
[3.7 Live Cluster block](../../User/ClientServer-UserGuide.md#37-live-cluster-block-2200).

### Render on this server

An image or a video, rendered by the chosen connection's server. **Render the live view** and **Open in
Command panel** open the Command panel with that connection:
[3.3 Render on this server](../../User/ClientServer-UserGuide.md#33-render-on-this-server).

### This computer as server

The second of the section's three parts. It starts, restarts and stops the render server of this computer, shows
what the server reports, and holds its settings:
[Server Admin guide, section 3](../../User/ServerAdmin-Guide.md#3-this-computer-as-server). See also
[Server admin](server-admin.md) and [Client and server](client-server.md).

### Cluster

The third part: a cluster's master, the table of its workers, the table of its jobs, and the details of the worker and
the job you click, with the map of its tiles:
[Distributed rendering guide, section 8](../../User/Distributed-UserGuide.md#8-the-cluster-page).
**Master settings…** changes the master's limits: [section 9](../../User/Distributed-UserGuide.md#9-master-settings).

## Performance

### GPU

Switches for GPU compute, the precision of live physics renders and GPU deep zoom.

### Deep-zoom route

The way to render deep views that was measured fastest on this computer. **Re-run calibration**
measures again, **Reset** forgets it.

### Preview and 3D

**Dynamic preview resolution** sizes the first picture while you drag or zoom, so that it is there
within the **Preview budget** (milliseconds for one frame); temporal 3D lighting; and the
distance-field cache used while moving a 3D camera.

### Diagnostics

Switches that turn off one deep-zoom acceleration at a time (BLA and series
approximation, series approximation, DD-BLA, rebasing), to compare against the slower
exact path. They are for testing: leave them off, deep views get many times slower. The card is
closed until you open it. While one of them is on, **Performance** has a yellow dot in the list of
sections and the status bar says **Diagnostics on**; the tooltip there names the ones that are on.

## System

**App Settings…** (see [Other windows](other-windows.md#app-settings)), **FFmpeg…**
(install or update the video encoder), **Denoiser (Intel OIDN)…** and **AppData
Location…** (where Fracturing Fog keeps its data).

### File locations

Where each kind of file goes. Each row shows the folder in use; **Choose…** takes another one, **Usual place**
goes back, **Show** opens it. Files that are in the old folder stay there.

| Kind | Used for | Usual place |
|---|---|---|
| Pictures | The save window for pictures and text art | where you saved last |
| Videos | Recordings, and the save window for videos. An Output profile with a folder of its own keeps it | `FracturingFog` in your Videos folder |
| Audio recordings | Sound recordings | `FracturingFog` in your Music folder |
| 3D models | The save window for meshes | where you saved last |
| Exports and scripts | The save window for exported regions, themes, presets, bundles and batch scripts | where you saved last |
| Test and benchmark reports | The tests and benchmarks of the Command panel | `Fracturing Fog Reports` in your documents |
| Work files | Frames of a recording or a video until it is finished; they need much room | the system's temporary folder |
| Shader cache | Compiled graphics card programs | `ShaderCache` in the data folder |
| Generated calculators | Calculators saved from Equation Studio. Copy the old ones to keep using them after the next start | `FracturingFog\UserCalculators` in your local app data |

A chosen folder that is missing or cannot be written to is not created. The usual place is used instead, and
the row and the status line say so; when the drive is back, your choice works again. `--batch`, `--server`,
`--master` and `--worker` use the same choices (`file-locations.json` in the data folder); a video from `--batch --mode video` keeps its frames beside the
video, as before. The server's own
folders are in [This computer as server](../../User/ServerAdmin-Guide.md#settings).

Help is **F1** or the **?** button of a window. **Close Program** is in the right-click menu of
the picture, and **Ctrl+Q** does the same from any window. If an editor (Color Theme, Scene,
ColorGen, Equation Studio or Sandbox) has unsaved changes, it asks first; **No** keeps Fracturing
Fog open.

## Environment

### Environment switches

The `FF_*` environment settings Fracturing Fog reads, one in each row, with the value it has now.
An on / off switch has three positions: **default** leaves it unset, **off** and **on** set it.
A row that is not at its default, or that you just changed, has a yellow edge. **⟳ restart** at the
end of a row means that a saved value counts from the next start; **live** means at once.

**Changed** lists only the rows with a yellow edge, **Developer** adds the probe, test and
diagnostic switches, and **Reset all** puts every switch back to its default.

Nothing is saved until you say so: the bar over the list counts your changes and has **Save and
restart**, **Save** and **Discard**. It stays in sight while you scroll.

The switches that change what is rendered also go into the **Command** builder: **Seed from
live view** writes them as an environment prefix before the executable, so a batch run takes
the same route.

### Who shows the picture

`FF_RENDER_SURFACE` decides how the finished picture gets to the screen. **composition**: the
user interface draws it, like any other control, so panels and menus can lie over it. **native**:
Direct3D shows it in a window of its own inside the main window, as before. **auto** (default)
takes composition on Windows with Direct3D 11 and goes back to the native window by itself when
the graphics card cannot redraw a window of this size in time, as an old card does with a large
window. The picture has the same pixels both ways, and exports and batch runs do not depend on it. The window
title says **Avalonia surface** or **native window**. If the picture stutters or stays black, try
the other one.

`FF_GLASS_BLUR` is about the controls that lie on the picture: Math Studio's tools, the status
line, the buttons over a docked render. The picture behind them is blurred, so that they stay
readable. **auto** (default) stops the blur when the graphics card does not keep up, before the
native window takes over; **on** keeps it and **off** goes without.

### Restart

Most switches are read once, when Fracturing Fog starts. **Save and restart** saves your changes and
relaunches Fracturing Fog with them, back at the view you were on: the same fractal, place, zoom,
equation and look. After a plain **Save** the bar keeps a **Restart** button until the new values
count. If an editor (Color Theme, Scene, ColorGen, Equation Studio or Sandbox) has unsaved changes, it asks
first; **No** keeps Fracturing Fog open. Every window closes and Fracturing Fog starts again on
its own (the splash screen shows while it loads). The new launch reads the saved switches fresh,
so a switch you turned off is off. A switch set outside Fracturing Fog (in the shell or a
shortcut) still wins after the restart.

### Safe mode

Switches marked **DANGER** can hang or reset the graphics driver. When a launch uses one and does
not reach its first picture (a crash or a hang), or the graphics driver resets during the session,
the next launch leaves those switches off. The title bar shows **[SAFE MODE]**, and the status
bar and this panel say which switches were skipped and why. Safe mode only starts after such a
failure: a launch that reaches its first picture leaves everything as saved. **Turn them
back on** applies them again (and restarts, when it can). Hold **Shift** while Fracturing Fog
starts to skip every saved switch for that one launch; the title bar then shows
**[SAVED SWITCHES SKIPPED]**.

### Recipes

A recipe is a named set of switches for a route comparison or a benchmark: **CPU only (deep)**,
**GPU deep: double**, **GPU deep: fp32x2 (two floats)**, **GPU deep: fp32 (float-exp)**, **LA
off**, **LA forced on**, **GPU LA (opt-in kernels)** and **Diagnostics: GPU route log** come built
in. The two-float recipe needs no double precision on the graphics card and gives the double
kernel's picture; the plain fp32 one is faster and gets some pixels wrong near minibrots and
spirals. Pick one to see what it sets
and what it would change. **Apply** fills the switches with it, and every switch it does
not name goes back to default, so recipes never pile up. **Save** then uses it. The **…** menu has
**Apply and restart** in one step, **Save the switches as a recipe** under a name, and **Rename** and
**Delete** for your own recipes (the built-in ones are read-only).

`--env-recipe NAME` applies a recipe to a batch run, or to a launch in place of the saved switches;
a switch set in the shell still wins. A batch run's log names the recipe and the values that
applied, so a shared result records its route. A launch with `--env-recipe` seeds the **Command**
builder with the same flag. **Restart** from this panel drops it and uses the saved switches.
