---
# Help.Topic keys that open this guide (#2093, contexts: key or key#section)
contexts: [form.scene-editor, form.camera-path#the-camera-path-editor, form.zoom-path#zoom-path-mode-2-d-shots, form.scene-render#exporting-a-scene-to-video]
---

# Scene Engine — User Guide

> **Companion pages:** [User Index](_Index.md) · developer-facing counterpart:
> [Scene Engine Architecture](../Technical/SceneEngine-Architecture.md) ·
> project roadmap: [Scene Engine Roadmap](../Scene-Engine-Roadmap.md).

The **Scene Engine** is the cinematic layer of Fracturing Fog. Where a *region*
saves a single frozen view and an *animation* wiggles the numbers behind one
view, a **Scene** strings several views together into a timeline, flies a camera
around the 3-D fractals, fades between shots, ramps the exposure across the whole
clip, and — when you are ready — renders the result to a video file.

If you have ever wanted the app to *make a little film* instead of just showing
you a picture, this is the page for you.

---

## What is a Scene, in plain words?

Think of a Scene as a **shot list for a short film**:

- A **Scene** is the whole film.
- A **Shot** is one continuous clip inside it — one fractal, one palette, for a
  set number of seconds.
- A **Camera track** is the path the camera flies along *during* a 3-D shot.
- A **Transition** is how one shot hands over to the next — a hard cut, a
  cross-fade, a wipe.
- A **Global track** is a change applied to the *whole* Scene on top of every
  shot — for example, fading the exposure up from black over the opening.

You author and preview a Scene inside the app in real time, then export it to an
MP4 (or a folder of PNG frames) at whatever quality your machine can manage,
taking as long as it needs.

![The Scene Editor with a two-shot timeline and a camera keyframe row.](../Images/dialogs/scene-editor.png)

> [!NOTE]
> Scenes reference your existing assets *by name* — they do not copy them. A
> Scene that uses the region "Seahorse Deep" simply remembers the name; if you
> later re-paint that region, the Scene picks up the new look automatically. If
> you delete or rename the region, the shot quietly falls back to a default
> rather than crashing.

---

## The two ways a Scene is shown: preview vs. export

This is the single most important idea on the page, so it comes first.

| | **Preview (realtime)** | **Export (offline)** |
|---|---|---|
| **Goal** | stay smooth while you author | look as good as possible |
| **Speed** | keeps up with the clock, dropping quality if it must | renders each frame to completion, however long that takes |
| **Transitions** | **cuts only** — shots hard-cut between each other | full cross-fades, wipes, and morphs |
| **Motion blur** | none | optional, silky |
| **Output** | the live window | an MP4 / PNG sequence |

Why the split? A cross-fade needs *two* fractals drawn at once. For two live 3-D
raymarchers that is more work than a mid-range machine can do without stuttering,
and Fracturing Fog refuses to bog down your computer to keep the promise (see
[Resource use](#a-note-on-resource-use-and-speed-tiers) below). So **realtime
preview cuts between shots**, and the pretty transitions appear **only in the
exported video**, where the renderer can take its time and draw both sides.

> [!IMPORTANT]
> If you preview a Scene and the cross-fades look like hard cuts, nothing is
> broken — that is by design. Export the Scene and the fades will be there.

---

## Opening the Scene Editor

There are two doors into the editor:

1. **Floating menu → Edit Scene…** Press **`M`** to raise the floating menu,
   then click **Edit Scene…**. This opens the editor on a blank Scene (or the
   last one you were editing).
2. **Library → Scenes.** Open the Library (Control Center ▸ Library), pick **Scenes**, and
   double-click any Scene (or select it and click **Open in Scene Editor**). Built-in demo
   Scenes live here too.

Either way you land in the same editor.

---

## The timeline

Since #2078 the Scene Editor is a timeline, like a video editor. From left to
right:

- **Add to timeline** (the library) — cards for your **Regions**, **Themes** and
  **Anims**, with a search box. Drag a region onto the **Shots** lane to add a
  shot there (a yellow line shows where it lands), or double-click it to add a
  shot at the end. Drop a theme or an animation on a clip to use it in that shot
  (double-click: the selected shot).
- **The preview** — the render, with the camera path and the safe frame drawn
  over it (see below), then the **transport** and the **timeline** under it.
- **The inspector** — three tabs: **Shot** (everything about the selected
  clip), **Camera key** / **Track key** (the selected key) and **Scene** (name,
  description, audio file and audio tracks).

The timeline's lanes, top to bottom:

| Lane | What it shows | What you can do |
|------|---------------|-----------------|
| **time** | the ruler and the yellow playhead | click or drag to move the playhead |
| **Shots** | one clip per shot, with its region's picture | click to select · drag to reorder · drag the right edge to set the duration · drag the end of the yellow stripes to set the transition · double-click to put the playhead there |
| **Camera** | the selected shot's camera keys (diamonds); for a 2-D shot, its [2D keys](#2d-camera-track) | click to select · drag to retime · double-click to add a key (it sits on the path, so the motion does not change) · **Delete** removes the selected key |
| **Global tracks** | one lane per look track, its curve and keys | click / drag a key (left–right = time, up–down = value) · double-click to add a key · right-click a key to remove it · **✕** removes the track |
| **+ Global track** | — | adds a track for a look that has none yet |
| **Audio** | the scene's audio file as a waveform | click to open the **Scene** tab |
| **Audio → …** | one lane per audio track: what it drives, drawn from the file | click to open the **Scene** tab |

**Ctrl + wheel** zooms the timeline around the pointer, **Shift + wheel** (or
the scroll bar) scrolls it, and **Fit** shows the whole scene. Drags snap to a
tenth of a second.

A drag starts after about 4 pixels, so a click does not change a clip. If the mouse is lost in the middle of a
drag (another window comes to the front, or the editor changes its layout), the clip or key goes back to where it
was (#2463).

The clips sit back to back. A shot's transition is drawn as yellow stripes at
the start of its clip: it blends in from the shot before over that time (the
export draws the blend; live playback cuts, see above).

### The transport

- **▶ / ❚❚** (or **Space**) plays from the playhead and pauses. A pause holds the
  frame where the playhead stopped; moving the playhead while paused shows that
  moment of the scene on the render.
- **■** stops and puts the playhead back at the start.
- **Loop shot** plays the selected shot over and over instead of the whole scene.
- **Preview quality: Draft / Full.** **Draft** shows only each frame's fast first
  pass while playing (smoother, softer); **Full** refines every frame. Stopping
  always refines the last frame.
- **Debug overlay** shows the scene clock, shot and camera key beside the render
  window (not in exports; **Render video…** can burn it in).

### Camera path overlay and safe frame

**Camera path overlay** draws the selected shot's camera path over the preview,
as the live camera sees it: a dashed yellow line, with a dot for each key (the
selected key is the big yellow one). It shows only while the render shows that
shot's 3-D fractal, and parts of the path behind the camera are left out. Use it
to frame a move: put the live camera somewhere outside the path, then edit keys
and watch the line follow.

**Safe frame** outlines the frame **Render video…** will make (its width and
height) and dims what that shape crops away, with the action-safe (90 %) and
title-safe (80 %) areas inside it.

When the editor window is narrower, the render stays in its own window and the
editor shows a small live copy with **Snap render window beside me** and **Dock
render here**; at the narrowest it keeps only the transport, timeline and
inspector.

Docked, the render has the size of the docked view, and `F7` or **Minimise render
window** puts the main window away meanwhile (#2467), see the
[user guide](Avalonia-UserGuide.md#docked-render-size-2467). **Render video…** is
not affected: it uses its own width and height.

---

## A five-minute first Scene

Let us build a Scene from scratch — a single flying orbit of a Mandelbulb.

1. Open the Scene Editor (see above). Click **···** → **New scene** to start
   with an empty Scene.
2. On the inspector's **Scene** tab, type a **Name** — say `My First Orbit`.
3. A new Scene has one shot. Click its clip on the **Shots** lane.
4. On the **Shot** tab, set **Fractal** to **Mandelbulb** and **Duration** to
   `20` seconds (or drag the clip's right edge). Leave **Region** blank — a
   blank region just renders the fractal type with its default look, which is
   perfect for a first try.
5. Because Mandelbulb is a 3-D type, the shot has camera keys. Double-click the
   **Camera** lane four times to add four keys, then click each diamond and set
   it on the **Camera key** tab:

   | Time (s) | Distance | θ (theta) | φ (phi) | Ease |
   |----------|----------|-----------|---------|------|
   | 0        | 2.6      | 0.0       | 0.35    | None |
   | 5        | 2.3      | 1.57      | 0.9     | None |
   | 10       | 2.3      | 3.14      | 0.9     | None |
   | 20       | 2.6      | 6.28      | 0.35    | None |

   That sweeps the camera one full circle (θ goes `0 → 6.28`, which is `2π`,
   one turn), rising up over the top (φ climbs then settles) and pushing in a
   little at the far side.
6. Press **▶** (or **Space**). The render flies the orbit and loops. Press
   **❚❚** to pause on a frame, or **■** to stop.
7. Click **Save**. Your Scene is now in the library, ready to export.

That is the whole loop. Everything below is refinement.

> [!TIP]
> Not sure what numbers to type? Load the built-in **"Mandelbulb Orbit"** Scene
> and read its camera keys — it is exactly this orbit, hand-tuned. Copy it,
> rename it, and tweak.

---

## Understanding the camera: distance, θ, φ

The 3-D fractals are viewed with an **orbit camera** — imagine the fractal
floating at the centre of a globe and the camera riding on the globe's surface,
always looking inward at the centre. Three numbers place the camera:

- **Distance** — how far the camera sits from the centre. Smaller = closer =
  the fractal fills more of the frame (a *dolly in*). Larger = further away.
- **θ (theta)** — the **azimuth**: how far *around* the globe, measured in
  **radians**. `0` is the front, `1.57` (≈ π/2) is a quarter-turn, `3.14` (≈ π)
  is the back, `6.28` (≈ 2π) is all the way around to the front again.
- **φ (phi)** — the **elevation**: how far *up or down*. Small values look from
  near the equator; larger values climb toward the top pole.

> [!NOTE]
> **Radians, not degrees.** One full turn is `2π ≈ 6.283`. Handy values:
> quarter-turn `1.571`, half-turn `3.142`, three-quarter `4.712`, full turn
> `6.283`. Want two full turns? Use `12.566`. The camera follows your numbers
> *literally* — asking for `θ = 12.566` really does orbit twice.

A **camera track** is just a list of these poses at different times, and the
engine smoothly flies the camera through them.

### Why an orbit can look like a spin (and how to fix it)

If you sweep only θ at a fixed distance and elevation, a centred, roughly
symmetric fractal looks like it is *spinning in place* rather than the camera
flying around it — there is nothing else in the frame to tell your eye which is
moving. The cure is to also change **φ** (rise up and over) and **distance**
(loom in) as you orbit. The parallax that creates reads unmistakably as *the
camera flying around a solid object*. Every built-in orbit does this; copy the
pattern.

---

## Zooming into an object: target, Dive and Fly-through

<a id="camera-pose"></a>
An orbit always circles the centre of the object. To go *into* it — dive at a
detail, fly past a spire, roll the horizon — each camera key carries the rest of
the camera's **pose** under the distance / θ / φ row:

- **target x / y / z** — the point the camera circles and looks at. `0, 0, 0` is
  the object's centre (every older Scene). Set it to a point on the surface to
  orbit that detail; distance, θ and φ are then measured *from the target*.
- **roll** — turns the camera about its view direction, in radians (positive
  turns the picture clockwise; `0.26` ≈ 15°).
- **fov°** — the vertical field of view in degrees. `0` keeps the fractal's own
  lens (60°; 45° for Math Plane 3D and Cosmic Web; User Bulb's own setting).
  A smaller value is a telephoto, a larger one a wide angle.

The **Move** combo next to the path shape picks how the camera travels between
keys:

| Move | What the camera does | Good for |
|------|----------------------|----------|
| **Orbit** *(default)* | blends distance, θ, φ (and target, roll, lens) — the camera swings round each key's target | classic turntable moves |
| **Dive** | like Orbit, but the distance changes at a **constant zoom rate**: every second covers the same zoom *ratio*, whether you are 10 or 0.001 away | plunging into a picked detail |
| **FlyThrough** | blends the camera's **position in space**, so two keys on opposite sides fly straight through the middle instead of round it | fly-bys, tunnels |

A FlyThrough also has a **Look** combo: **AtTarget** keeps looking at each key's
target, **AlongPath** faces the way the camera is travelling (the key's distance
is how far ahead it looks), **Free** blends each key's own view direction.

**Distance-aware detail.** Dive and FlyThrough turn on *distance-aware detail*:
the surface's hit tolerance (and the shading steps built from it) shrinks with
the camera's distance from the surface, and the camera may come closer than the
usual "stay outside the object" limit, so a close-up stays sharp instead of
going blurry or solid. From the usual viewing distances nothing changes — the
picture is identical. Orbit keys with a target also lift the "stay outside"
limit; plain orbits round the centre keep it.

**Check path.** A dive or fly-through may brush or cross the surface on purpose.
**Preview** the shot so the live view shows its fractal, then press **Check
path**: the editor plays the keys against the fractal's own distance estimate and
lists, in yellow, the times the camera is inside the object. Mirror Spheres, Math
Plane 3D and Cosmic Web have no distance estimate and report *Not checked*.
The [camera path editor](#camera-path-editor) draws the same check as you edit:
segments inside the object turn yellow. A drawn Orbit path must stay outside the
object; a Dive or FlyThrough path may cross it (only the exact centre is refused).

<a id="relief-camera-pose"></a>
**Relief 3D shots** take the same pose and Move modes (since
[#2187](https://github.com/AloneButUnsober/FracturingFog/issues/2187)). The row
reads in the relief camera's own terms:

- **distance** is `1 / frame-fill zoom` (`1` = the auto-fit, `0.5` = zoom 2).
  The Relief 3D panel's slider stops at zoom 5; a key can go much closer (zoom
  up to 10 000, distance 0.0001), so a Dive can close in on one ridge.
- **θ / φ** are the camera's azimuth and elevation, in radians (φ stays
  between 5° and 89°).
- **target x / y / z** is the point on the terrain the camera circles and looks
  at: **x** across the picture, **y** height, **z** depth, from the terrain's
  centre (the terrain spans x ±aspect/2 and z ±0.5 — about ±0.89 × ±0.5 in a
  16:9 window). `0, 0, 0` is the old camera.
- **roll** and **fov°** work as for the 3-D types; `fov° 0` keeps the region's
  own Camera FOV.

A Relief **Dive** keeps the target and changes the zoom at a constant rate.
A **FlyThrough** blends the camera's position over the terrain, the framing
distance at each key's elevation and lens included. Dive and FlyThrough turn on
distance-aware detail here too: the hit tolerance follows the camera's distance
to the terrain, so a low pass over a ridge stays sharp. **Check path** is hidden
for Relief 3D (the height field has no distance estimate), and the path overlay
is not drawn on a relief view.

---

## Zooming a 2D fractal: the 2D camera track

<a id="2d-camera-track"></a>
A shot of a **2-D fractal** (Mandelbrot, Julia, Newton, Burning Ship, …) has a
**Camera (2D)** section instead of the orbit camera (since
[#2188](https://github.com/AloneButUnsober/FracturingFog/issues/2188)). Each key
is a view:

- **centre** — the real and imaginary parts as decimal text, with as many digits
  as the depth needs (a key captured at 1e200 carries a few hundred digits);
- **zoom** — at any depth, typed like `2.5E+40` or `1e500`;
- **rotation°** — turns the picture; positive turns it clockwise;
- **ease** — the time easing of the segment that starts at the key.

**Capture view as key** adds a key at the live view's centre and zoom (preview
the shot, frame it, capture; repeat deeper). **+ Key** repeats the last key one
second later and ten times closer, for you to edit. **Edit zoom path…** opens the camera path
editor's [Zoom path mode](#zoom-path-mode): plane and depth views, shapes
(Straight zoom, Zoom + rotate, Zoom to minibrot), timing and the Julia morph
import.

The timeline's **Camera** lane shows a 2-D shot's keys as diamonds, as for a 3-D
shot ([#2224](https://github.com/AloneButUnsober/FracturingFog/issues/2224)):
click one to select it (its values are in the shot's Camera (2D) list), drag it
to retime, **Delete** removes it, and double-click the lane to add a key holding the
view the zoom plays at that moment, so adding it changes nothing until you edit
it. With no keys yet, start with **Capture view as key**.

Between keys the zoom changes at a **constant rate** (every second covers the
same zoom ratio, as a Dive), and the centre moves so that the one point both
keys show at the same place on screen **stays put** while the zoom grows. A
straight zoom into a key therefore looks like zooming about one spot, not like a
pan followed by a zoom. Turning keys spiral about that same point. **CatmullRom**
(the combo) smooths the zoom rate through the keys; **Linear** keeps it constant
per segment.

The deep-zoom engine takes over by itself as a key's depth needs it (perturbation,
then arbitrary precision past 1e100), in the live preview and the export alike;
each key's iteration count is at least what the quality preset gives at its zoom.

**Turning keys in the live view.** Previewing or playing a 2-D shot turns the live
picture with the track, and scrubbing the timeline holds the turn of that moment
(since [#2223](https://github.com/AloneButUnsober/FracturingFog/issues/2223);
before it, only the export turned the picture). **Capture view as key** records the
live turn with the centre and zoom. The turn stays on the live view after the shot
stops: pan and zoom follow the turned picture, the turn shows in **Control Center →
Navigate → Location → Turn (°)** (type a value and press **Go** to set it), and
**Level** clears it. Loading a region, **Home** and picking a fractal type also level
the view, since regions have no rotation.

A turned frame, live or exported, is rendered on a square canvas that covers the
turned frame at the same pixel size, then resampled into the frame. So a turned
live view computes about twice the pixels of a level one, and the coordinate grid,
the Explore heatmap and the 2D math overlay are not drawn over a turned picture
(they map the plane onto a level frame). The turn applies to flat 2D views; 3D types
and Relief 3D keep their own cameras. A still of a turned view keeps the turn: the
Poster form renders it, and the Command panel carries it as `--view-turn DEG`.

---

## The camera path editor

<a id="camera-path-editor"></a>
**Edit camera path…** (on the timeline toolbar, or on a 3-D shot's camera row)
opens the camera path editor for the selected shot; on a 2-D shot it opens the
[Zoom path mode](#zoom-path-mode) (also **Edit zoom path…** in the shot's
Camera (2D) section). It replaces the older
*Draw…* dialog, which could only draw a top-down orbit. What you build here
replaces the shot's camera keys when you press **Apply to shot**; **Cancel** (or
Esc) leaves them as they were.

**Mode.** The chips along the top pick how the camera moves: **Orbit**, **Dive**
or **Fly-through** (see the table above). **Zoom path** is the 2-D shots' mode
([below](#zoom-path-mode)); it is greyed out for a 3-D shot. Relief 3D shots
offer Orbit and Dive here; pick Fly-through with the shot's Move combo in the
Scene Editor and the editor keeps it ([Relief 3D camera pose](#relief-camera-pose)).

**Shape presets** replace the keys with a ready-made move around the current
target, at the keys' current distance:

| Mode | Shapes |
|------|--------|
| Orbit | Circle, Spiral up, Figure 8, Rise & fall |
| Dive | Straight in, Spiral in, Swoop |
| Fly-through | Fly-by, Tunnel, Corkscrew |

A dive aimed at the origin stops just outside the object. Once you have picked a
target, it closes right in on that detail.

**The four views**

- **Top view** shows the path from above around the target (the cross). For a
  Relief 3D shot, further out means zoomed out. When the live view shows the
  shot's fractal, the object is drawn as its real silhouette, traced from the
  fractal's distance estimate. Otherwise a dashed circle marks its rough size.
- **Side view** shows one value along the path, left to right: **elevation**
  above the horizon for an Orbit, **distance on a log scale** for a Dive, and
  **height** for a Fly-through.
- **Camera view** is a small render of what the camera sees at the playhead. It
  needs the live view to be showing the shot's fractal (Preview the shot first).
  **Click it to pick the look-at target**: the point under the click becomes
  every key's target, so you can orbit or dive at that detail. **Origin** in the
  inspector puts the target back at the centre.
- **Timing** is the strip under the side view. Keys are diamonds on a time ruler
  with the playhead (click or drag to move it). The line under them is the
  camera's speed along the path. Yellow bars mark the times the camera is inside
  the object.

**Editing keys** works the same way in every view:

- drag a key to move it;
- drag the path itself to bend it (a key is added there and follows the
  pointer);
- double-click the path to add a key;
- press **Delete** to remove the selected key (a path keeps at least two).

Drag on empty space in the top view to **draw a new path**. The stroke is
simplified to at most **Max keys** keys and keeps the target and the keys' mean
elevation. Drag on empty space in the side view to **draw a profile**: every key
takes the stroke's value at its place along the path. The selected key's time,
ease, distance, azimuth and elevation can also be typed in the inspector.

**Timing**

- **Constant speed** spaces the keys so the camera moves at one speed (a Dive
  at one zoom rate).
- **Ease in/out** does the same but eases out of the first key and into the
  last.
- **Per key** keeps each key's own time and ease. Dragging a diamond, typing a
  time or changing a key's ease switches to Per key.

**Closed loop** ends the path back on its first key, so a looping shot has no
jump. A circle keeps turning the same way; a figure 8 swings back.

**Path check.** When the live view shows the shot's fractal, the editor plays
the path against its distance estimate as you edit. Segments inside the object
turn yellow in every view, and the status line lists the times. An Orbit inside
the object is a warning; a Dive or Fly-through may cross the surface on purpose.

> [!NOTE]
> The silhouette, the camera view, the target pick and the path check all use
> the *live view*. Press the shot's **Preview** (or play the scene to it) before
> opening the editor. Mirror Spheres, Math Plane 3D and Cosmic Web have no
> distance estimate: they get the dashed circle and no check.

### Zoom path mode (2-D shots)

<a id="zoom-path-mode"></a>
For a 2-D shot the editor edits its [2D camera track](#2d-camera-track)
(since [#2193](https://github.com/AloneButUnsober/FracturingFog/issues/2193)).
The keys are views: an exact centre, a zoom at any depth and a turn.

- **Plane view** (top left) is the complex plane over a small render of an
  overview. The blue line is the centre's path; each key is drawn as the frame it
  shows, at its size and turn (a tick marks the frame's top edge), and the dashed
  frame is the view at the playhead. Drag a key to move its centre (the move is
  added exactly, so a deep key keeps its other digits); double-click empty space
  for a new last key there, ten times closer; the **mouse wheel** zooms the
  overview about the pointer, and **Fit** frames it on the shallowest key. Deep
  keys are too small to see until you wheel in on them.
- **Depth view** (top right) is the zoom on a log scale (deeper is lower) along
  the shot's time. Drag a key **up or down** to change its zoom, **sideways** to
  retime it; click or drag elsewhere to move the playhead.
- **Camera view** (bottom left) renders the frame at the playhead, turn
  included, at the live view's colours and parameters when the live view shows
  the shot's fractal (Preview the shot first for its region's look). **Click it
  to aim** the selected key (or the last) at that point, keeping its zoom.
- **Timing and destination** (bottom right): **Constant zoom rate** gives each
  segment time in proportion to the decades it zooms (plus a little for its
  turn and pan), so a straight zoom plays at one zoom ratio per second; **Ease
  in/out** eases out of the first key and into the last; **Per key** keeps the
  keys' own times. **Closed loop** returns to the first key (zoom in, then back
  out). **Use live view** makes the live view the last key: frame a spot with a
  **Discover** tool in the Control Center (find a minibrot, a spiral, a
  Misiurewicz point…), then use it here. **Import Julia morph path** replaces
  the keys with a *Discover ▸ Julia morph* path, from the view before the first
  layer to the last layer: the path saved with the shot's region when it has
  one (#1438), otherwise this session's.

**Shapes** replace the keys with a move from the first key to the destination
(the last key, or the live view when the path doesn't move yet):

| Shape | Move |
|-------|------|
| Straight zoom | a constant-rate zoom to the destination |
| Zoom + rotate | the same, turning the picture a whole turn clockwise on the way |
| Zoom to minibrot | a straight zoom to the minibrot nearest the destination, framed as the home view frames the whole set (Mandelbrot shots) |

The inspector types a selected key's time, ease, zoom (`1e500` works), turn and
centre digits. **Key at playhead** adds a key holding the view there.

> [!NOTE]
> A morph path is kept with a region by *Discover ▸ Julia morph ▸ Save*
> ([#1438](https://github.com/AloneButUnsober/FracturingFog/issues/1438)), so
> the import works in a later session too.

---

## Path shape: Linear, Catmull-Rom, Bezier

Each camera track has one **interpolation** setting that decides how the camera
flies *between* your keys:

| Setting | Feel | When to use |
|---------|------|-------------|
| **Linear** | constant speed, a slight jolt of direction at each key | mechanical, deliberate moves |
| **Catmull-Rom** *(default)* | smooth curved path that still passes exactly through every key | almost everything — the natural cinematic choice |
| **Bezier** | eases to a gentle stop at every key, then accelerates away | shot-to-shot moves that pause on each pose |

Catmull-Rom is the default and the right answer most of the time. It gives you a
flowing path with no visible "corners" at the keyframes.

> [!TIP]
> Catmull-Rom can *overshoot* slightly on a sharp change of direction — the
> camera bulges a hair past a key before curving back. Usually this looks
> great (it is how a real crane move behaves). If you need the camera to hit a
> pose dead-on with no overshoot, add an extra key just before it, or switch
> that track to **Linear**.

---

## Per-key easing: accelerate and decelerate

Interpolation shapes the *path in space*; **easing** shapes the *speed along it*.
Every camera key carries an **Ease** setting that controls how the camera
accelerates out of that key toward the next one:

| Ease | Behaviour |
|------|-----------|
| **None** *(default)* | steady speed across the segment |
| **Ease In** | slow start, speeding up (accelerate out of the pose) |
| **Ease Out** | fast start, slowing down (decelerate into the next pose) |
| **Ease In-Out** | slow at both ends, quick in the middle — the classic "settle" |

Because easing and path-shape are independent, you can combine them freely — a
Catmull-Rom path with **Ease In-Out** keys glides *and* breathes.

> [!TIP]
> A push-in that starts slow, accelerates, then eases to a stop feels far more
> expensive than a constant dolly. Set the first key to **Ease In** and the
> last key to **Ease Out** (or use **Ease In-Out** on both).

---

## Transitions between shots

When a Scene has more than one shot, each shot (after the first) has a
**Transition** that decides how it arrives:

| Transition | What it does | Realtime preview | Exported video |
|------------|--------------|------------------|----------------|
| **Cut** | instant switch on the next frame | cut | cut |
| **Cross-fade** | one shot dissolves into the next | *cut* | dissolve |
| **Light-sweep** | a soft-edged wipe sweeps left→right | *cut* | wipe |
| **Param-morph** | the fractal's shape morphs from one shot into the next | *cut* | shape morph* |

`*` **Param-morph** only *morphs the shape* when both shots are the **same**
fractal type (so there is a shape to morph between). If the two shots are
different types, it automatically falls back to a cross-fade in the export.

Each non-cut transition also has a **length in seconds** — how long the fade or
wipe takes. It overlaps into the tail of the previous shot. On the timeline,
drag the end of a clip's yellow stripes to set it (a Cut given a length becomes
a Cross-fade).

> [!IMPORTANT]
> Remember: **every transition except Cut looks like a Cut in the live preview.**
> The fades and wipes are drawn only when you **Export**. This is not a bug — it
> is how Fracturing Fog protects your machine (see below).

---

## Per-shot tone-map

Each shot can pin its own **HDR tone-map operator** — the curve that squashes
the bright, high-dynamic-range render down to something your screen can show:

| Operator | Character |
|----------|-----------|
| *(inherit)* | use whatever the shot's region already uses (default) |
| **None** | clip highlights hard — punchy, can blow out |
| **Reinhard** | gentle, rolls off highlights softly |
| **Reinhard Extended** | Reinhard with a white point you can push |
| **ACES** | filmic, cinematic contrast — a common "movie" look |

Leave it on *inherit* unless you specifically want one shot to look different
from its region's normal grade. This is a per-shot *look decision*, so it lives
next to the region/theme pickers, not on a keyframe track.

---

## Global tracks: changing the whole Scene at once

A **global track** keyframes one look-setting across the **entire Scene**, on
top of whatever every shot is doing. It is sampled at *global* Scene time, so it
sweeps continuously even across shot boundaries. Available targets:

| Target | What it controls |
|--------|------------------|
| **Exposure** | overall brightness before tone-mapping (1 = neutral, <1 darker, >1 brighter) |
| **Bloom strength** | how much the bright parts glow |
| **Bloom threshold** | how bright a pixel must be before it glows (lower = more glow) |
| **Vignette** | darkening toward the frame edges (0 = none) |
| **Chromatic aberration** | coloured-fringe lens look (0 = off) |

Global tracks use the **same** keyframe/easing/interpolation vocabulary as the
camera track — a list of `(time, value, ease)` keys with a path shape (default
**Linear**, because a look-ramp usually wants a steady, predictable sweep).

The built-in **"Exposure Ramp"** Scene is the reference example: a Mandelbulb
orbit that fades up out of near-black, over-exposes to a bright bloom, then falls
back toward black — driven entirely by one Exposure global track.

**Where do I edit global tracks?** On the timeline (#2078): **+ Global track**
adds a track holding the look's default value at the start and end of the Scene.
Drag its keys up and down to change the value, left and right to move them in
time, and double-click the lane to add a key. The **Track key** tab sets a key's
exact time, value and easing, and the track's blend (Linear / Catmull-Rom /
Bezier). Global tracks also round-trip as readable text in the Scene's JSON (see
[Hand-editing scenes.json](#hand-editing-scenesjson)).

### Audio tracks (Fractured Waves)

The Scene Editor's audio tracks (the inspector's **Scene** tab) drive the same
targets from the music instead of keyframes. **+ Audio track** adds one (a
bass-driven exposure pump to start from); pick its target (**Audio →**) and
remove it with **✕**. The timeline draws the audio file on the **Audio** lane
and each track's output on its own **Audio → …** lane (a .wav file is read
directly; other formats need ffmpeg). Each track
is edited with the same binding card as Params ▸ Audio (#2084): signal, curve,
gain, Min / Max and invert, with a live sparkline, response curve and output
bar while audio runs. Scene tracks are applied directly each frame, so the
card does not offer Rate mode or attack / release. Export samples the
**Audio** file at each frame's scene time.

---

## Playing, previewing, saving

The editor's header:

- **The Scene list** — pull an existing Scene from the library into the editor.
- **● edited** — shows when the Scene has changed since it was loaded or saved.
- **Revert** — throw away unsaved edits, reloading the saved version.
- **Save** — write the Scene to your library (`scenes.json`).
- **···** — **New scene**, **Import scenes…**, **Delete this scene…**, **Reset
  preview lighting** and **Close**.
- **Render video…** — render the Scene to a video (see next section).

Playing is on the transport under the preview (see [The
transport](#the-transport)): play from the playhead, pause on a frame, loop one
shot. Playback runs the *whole* Scene live on the render, cut-sequenced, and
loops it (so does **Loop shot**, over one shot).

On the inspector's **Shot** tab:

- **Preview** — apply just that one shot's region + theme + animation to the
  live view, so you can frame it. This is a single static framing, not
  sequenced playback.
- **◀ Earlier / Later ▶** — move the shot (or drag its clip).
- **Edit…** *(beside Animation)* — open the Animation Editor with the shot's
  animation loaded (or empty, when the shot has none).
- **+ Add shot / Duplicate shot** — a new empty shot at the end, or a copy of
  the selected one right after it.

**Right-click a shot's dropdown** for the same menu the main toolbar combos
carry. **Region** and **Lighting** can be filtered to one fractal type, **Theme**
can be sorted (grouped by kind, A–Z, one kind, or only themes compatible with the
shot's fractal type), and **Fractal** can be filtered to 2D / 3D / User /
CalcGen. When something is picked, the menu also offers **Edit region… / Edit
theme… / Edit animation…**. Each shot keeps its own sort. A pick that the filter
hides stays in the list, so changing the filter never changes the shot. The
**Load** list of saved Scenes is sorted A–Z.

Dropdowns pick up new regions, themes and animations as soon as they are saved
elsewhere. You don't need to reopen the editor.

---

## Exporting a Scene to video

Click **Render video…** in the editor's header. A window opens with the output
knobs (the editor stays open beside it):

| Knob | Meaning | Typical |
|------|---------|---------|
| **Width / Height** | output resolution in pixels | `1920 × 1080` |
| **FPS** | frames per second | `30` (or `60` for silky motion) |
| **Motion blur** | sub-frames averaged per frame for motion blur (1 = off) | `1`, or `8`–`16` for blur |
| **Burn debug overlay** | stamp the scene clock, shot and camera key into every frame | off |
| **Output profile** | the shared [Output profile](Capture-Guide.md#3a-output-profile) (#2081; replaced the Encode list): its format picks H.264 MP4 (high quality, or lossless with the Lossless preset), FFV1 MKV or **GIF**; H.265 / WebM / PNG sequence write H.264 MP4 (yellow note) | `Default` (MP4) |

**Preview first frame** renders frame one exactly as the export will, so you can
check it first. **Render…** starts the export: choose an output file (or, with
the profile's *Ask where to save* off, the file
goes straight to the profile's folder), and the app renders every frame to completion on a
background thread — this is the *offline* path, so it is slower than realtime and
that is expected. When it finishes you get the video, with all the cross-fades,
wipes, morphs, and motion blur that the live preview could not show.

> [!NOTE]
> **No ffmpeg?** Video encoding uses ffmpeg. If it is not installed, the export
> still succeeds — it keeps the rendered **PNG frame sequence** in the output
> folder and tells you so. Install ffmpeg and you can encode the folder later,
> or the app will encode automatically next time.

> [!NOTE]
> **GIF** uses a built-in encoder, so it needs no ffmpeg. It loops forever and
> has no audio (audio-reactive tracks still shape the look). GIF frame timing is
> in hundredths of a second and can't go below 1/50 s, so keep **FPS** at 50 or
> lower. Above that, the GIF plays back slower than the scene. GIFs get large
> quickly: a small size (e.g. 640 × 360) and a short scene work best.

### Motion blur, explained

With **motion-blur sub-frames** set above 1, each output frame is rendered
several times at slightly different moments across the frame's duration and the
results are averaged — exactly how a real camera's shutter smears fast motion.
It is only affordable in the offline export (never in realtime), and it makes
camera moves look dramatically more expensive. The **shutter fraction** (exposed
in the headless CLI, default `0.5` ≈ a 180° film shutter) controls how far
across each frame the samples are spread.

> [!TIP]
> Motion blur costs render time linearly: 8 sub-frames means roughly 8× the work
> per frame. Author and preview with it off; turn it up only for the final
> export.

---

## Rendering Scenes from the command line

Everything the **Export…** button does is also available headless, for batch
jobs and scripting:

```powershell
dotnet run --project FracturingFogCLD.csproj -c Release -- `
  --batch --mode scene --scene "Mandelbulb Orbit" `
  --fps 30 --motion-blur 8 --shutter 0.5 `
  --width 1920 --height 1080 --encode h264hq `
  --out Videos\mandelbulb-orbit.mp4
```

| Flag | Meaning |
|------|---------|
| `--scene NAME` | the saved Scene to render (from `scenes.json`) |
| `--fps N` | output frame rate (default `30`) |
| `--motion-blur N` | accumulation motion-blur sub-frames, `1`–`64` (1 = off) |
| `--shutter F` | open-shutter fraction `0 < F ≤ 1` (default `0.5`) |
| `--encode TYPE` | `h264hq` (default) · `h264` (lossless) · `ffv1` (lossless MKV) · `gif` (looping GIF, no ffmpeg / audio) |
| `--width` / `--height` | output resolution |
| `--out PATH` | output file (or folder) |
| `--keep-frames` | keep the intermediate PNG sequence after encoding |

This is the same engine the GUI export uses, so the output is identical —
including each camera key's target, roll and lens and the Dive / FlyThrough moves,
a Relief 3D shot's pose, and a 2-D shot's [2D camera track](#2d-camera-track)
(centre, zoom and rotation).

A still `--batch` image reproduces a posed camera through the region keys the
**Command** builder writes: `--param Cam3DTargetX=…` (`Y`, `Z`), `Cam3DRoll`
(radians), `Cam3DFov` (degrees, `0` = the fractal's own), `Cam3DAdaptiveDetail=true`
and `Cam3DDetailDistance` (the distance from the surface where the detail is the
normal one; default `1`). Each key applies on its own; a full `Cam3DDistance` /
`Cam3DTheta` / `Cam3DPhi` set resets the pose keys it leaves out to their
defaults.

---

## Using the example Scenes

Fracturing Fog ships four hand-authored example Scenes alongside this guide, each
demonstrating one feature. They live in
[`Docs/Examples/Scenes/`](../Examples/Scenes/_Index.md) as importable files.

| Example file | Shows off |
|--------------|-----------|
| `push-in-ease-demo.json` | a dolly-in with **Ease In-Out** keys |
| `elevation-reveal.json` | a **φ (elevation)** sweep rising up over a Kleinian |
| `transition-showcase.json` | **Light-sweep** + **Cross-fade** between shots (export to see them) |
| `bloom-breath.json` | two **global tracks** — a bloom swell and a closing vignette |

To use one:

1. Open the **Scene Editor** (Library → Scenes, or Control Center ▸ Library ▸ *Scene Editor…*).
2. Use its **Import…** and pick the example `.json` file, **or** hand-merge its
   contents into your `scenes.json` (see below). (In the Library, use **Import .json
   into Scenes…** at the foot of the detail pane; its **Import…** button takes `.zip` bundles.)
3. The Scene now appears in the editor's **Load** list. Load it, **Play** it,
   and read its shots and keys to learn the pattern.

See the [examples index](../Examples/Scenes/_Index.md) for a walkthrough of each.

---

## Hand-editing scenes.json

Scenes are stored as human-readable JSON at:

```
%APPDATA%\FracturingFog\scenes.json
```

(On Windows that expands to something like
`C:\Users\<you>\AppData\Roaming\FracturingFog\scenes.json`.) The file is a list
of Scenes; every enum is written as a readable string (`"Mandelbulb"`,
`"CatmullRom"`, `"EaseInOut"`), so you can safely edit it by hand. A minimal
one-shot orbit looks like this:

```json
[
  {
    "Name": "Hand-Edited Orbit",
    "Category": "User",
    "Description": "A single Mandelbulb orbit, authored by hand.",
    "Tags": [ "demo", "3D" ],
    "Shots": [
      {
        "Name": "Orbit",
        "RegionName": "",
        "FractalType": "Mandelbulb",
        "DurationSeconds": 20.0,
        "Transition": "Cut",
        "TransitionSeconds": 1.0,
        "Camera": {
          "Interpolation": "CatmullRom",
          "Keys": [
            { "Time": 0.0,  "State": { "Distance": 2.6, "Theta": 0.0,  "Phi": 0.35 }, "Ease": "None" },
            { "Time": 10.0, "State": { "Distance": 2.3, "Theta": 3.14, "Phi": 0.9  }, "Ease": "None" },
            { "Time": 20.0, "State": { "Distance": 2.6, "Theta": 6.28, "Phi": 0.35 }, "Ease": "None" }
          ]
        }
      }
    ]
  }
]
```

A posed key adds `TargetX` / `TargetY` / `TargetZ`, `Roll` and `Fov` to its
`State`, and the track adds `"Mode": "Dive"` or `"Mode": "FlyThrough"` (plus
`"Look": "AlongPath"` or `"Free"` for a fly-through). Each is left out at its
default, so older files are unchanged. A dive into a point on the surface:

```json
"Camera": {
  "Interpolation": "Linear",
  "Mode": "Dive",
  "Keys": [
    { "Time": 0.0,  "State": { "Distance": 2.0,   "Theta": 0.8, "Phi": 1.1, "TargetX": 0.62, "TargetY": 0.41, "TargetZ": 0.35 } },
    { "Time": 12.0, "State": { "Distance": 0.002, "Theta": 0.8, "Phi": 1.1, "TargetX": 0.62, "TargetY": 0.41, "TargetZ": 0.35 } }
  ]
}
```

A 2-D shot's [2D camera track](#2d-camera-track) is a `"Camera2D"` block (left out
when the shot has none). The centre is decimal text, the zoom its log10 (`12` =
zoom 1e12), the rotation in degrees:

```json
"Camera2D": {
  "Interpolation": "Linear",
  "Keys": [
    { "Time": 0.0,  "CenterX": "-0.75", "CenterY": "0.1", "ZoomLog10": 0.0,  "RotationDeg": 0.0 },
    { "Time": 15.0, "CenterX": "-0.743643887037158704752191506114774",
                    "CenterY": "0.131825904205311970493132056385139", "ZoomLog10": 30.0, "RotationDeg": 90.0 }
  ]
}
```

> [!WARNING]
> Edit `scenes.json` while the app is **closed**, or your changes may be
> overwritten when the app next saves. Keep a backup copy before large hand
> edits — a malformed file is skipped on load (you lose the custom Scenes in it,
> but the app still starts and the built-in demos still appear).

---

## A note on resource use and speed tiers

Fracturing Fog is built to **never crash your computer to draw a fractal**. It
aims to leave headroom — roughly a 90 % ceiling on processor and memory — and it
watches itself while previewing. On a laptop it turns quality down to keep the
window responsive; on a powerful desktop it deliberately uses more of the machine
to look its best. Same target, opposite intent.

For Scene authoring, the two consequences you will actually feel are:

1. **Realtime preview cuts between shots** (it will not run two 3-D fractals at
   once) — the fades appear in export.
2. **Preview may soften** under load (lower resolution, fewer effects) to hold a
   smooth framerate. The **export** always renders at full quality regardless of
   your machine, just more slowly.

None of this needs configuration to author a Scene. If you want to bias the
preview toward smoothness or fidelity, that lives in the app's performance
settings, not the Scene Editor.

---

## Troubleshooting

| Symptom | Likely cause & fix |
|---------|--------------------|
| Cross-fades look like cuts in preview | Working as intended — export to see them. |
| No camera path on the preview | The overlay draws only while the render shows the selected shot's 3-D fractal (press **▶** or the shot's **Preview** first), and not for Relief 3D shots (their keys still play — see [Relief 3D shots](#relief-camera-pose)). Parts of the path behind the camera are left out. |
| No waveform on the Audio lane | The file is not a .wav and ffmpeg is not installed (the lane says so). Export still carries the audio when ffmpeg is there. |
| No camera section on a shot | Every shot has one: a 2-D type shows **Camera (2D)** (the [2D camera track](#2d-camera-track)). The 3-D types have the orbit camera — Mandelbulb, Mandelbox, KIFS, Quaternion Julia/Mandelbrot, Kleinian, Bicomplex, Coquaternion, Julibrot, Amazing Octahedron, User Bulb, Mirror Spheres, Math Plane 3D, Cosmic Web — and so does a Relief 3D shot. |
| A dive goes blurry or solid near the end | Use **Move: Dive** (or FlyThrough) — it turns on distance-aware detail. An Orbit at a tiny distance keeps the normal detail. |
| Check path says *Not checked* | Preview the shot first (the check reads the live view's distance estimate), or the type has none (Mirror Spheres, Math Plane 3D, Cosmic Web). |
| Orbit looks like the object spinning in place | Add **φ** (elevation) and **distance** changes to your keys, not just θ. See [Why an orbit can look like a spin](#why-an-orbit-can-look-like-a-spin-and-how-to-fix-it). |
| "This scene has no shots with a positive duration to play." | Every shot has a duration of 0 (or less). Give at least one shot a positive **Duration**. |
| Camera whips around unexpectedly | θ interpolates *literally*. A jump from `6.0` back to `0.1` unwinds a whole turn. Keep θ monotonic (always increasing) for a clean orbit. |
| Export produced PNGs but no MP4 | ffmpeg is not installed. Install it, then re-encode the frame folder (or the app encodes next time). |
| A Scene's shot renders the "wrong" fractal | The named region was renamed/deleted, so the shot fell back to a default. Re-point the shot's **Region** in the editor. |

---

## See also

- [Regions Guide](Regions-Guide.md) — the saved views shots point at.
- [Slideshow + Fractured Waves Guide](Slideshow-AudioReactive-Guide.md) — the
  cross-fade machinery Scenes build on.
- [User Bulb 3D Guide](UserBulb-Guide.md) — the 3-D fractals the camera flies
  around.
- [Capture Guide](Capture-Guide.md) — single-image and video export basics.
- [Scene Engine Architecture](../Technical/SceneEngine-Architecture.md) — how it
  all works under the hood.
- [Scene Engine Roadmap](../Scene-Engine-Roadmap.md) — what shipped and what is
  still to come.
