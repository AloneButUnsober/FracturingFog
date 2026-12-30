---
# Help.Topic keys that open this guide (#2093, contexts: key or key#section)
contexts: [form.math-plane-3d]
---

# Math Plane 3D: the math behind the 3D fractals

**Math Plane 3D** is a render mode that draws space with a z axis. It is the 3D sibling of the
[Math Plane](MathPlane-Guide.md). You can place points, vectors, curves and surfaces, and move all of
space with a 3×3 matrix. FF's 3D fractals (Mandelbulb, Mandelbox, quaternion Julia sets, KIFS) are built
from these pieces: rotations, reflections ("folds") and scalings. This mode shows each piece on its own. It
is not a CAD tool or a general 3D modeller.

The look of space under a matrix follows 3Blue1Brown's *Three-dimensional linear transformations* (Grant
Sanderson, *Essence of linear algebra*, chapter 5). Polar frames use Higham's polar decomposition and
Shoemake's quaternion slerp. Sources are listed in the [bibliography](../Resources-Bibliography.md). The
design is in [MathPlane3D-DesignPlan.md](../Technical/MathPlane3D-DesignPlan.md).

Open it from **Control Center → This fractal**. Press **Switch to Math Plane 3D** there if another fractal is
showing. **Open Math Studio 3D** opens the same editor in its own window, with the render docked beside it
(see [Math Studio 3D](#math-studio-3d-2088)).

The editor has four tabs: **Start** (demos and My scenes), **Objects**, **Transform** (the linear map) and
**Display** (space, camera, export). Below 560 px wide the tab row becomes a ‹ section › switcher. The scene
text is under **⋯ → Edit scene text**.

---

## 1. Demos

The **Start** tab lists the built-in demos in four groups: **Rotations**, **Folds and scales**, **Surfaces**
and **Fractal steps**. Type in **Find a demo** to filter them by name or idea. Picking one shows a wire preview
and its idea; **Open** loads it. Loading a demo replaces the scene, the map, t, the camera and the zoom, and
**Undo (Ctrl+Z)** brings back what was there. The built-in demos never change.

### My scenes

To keep an edited demo or your own scene, press **Save** in the header (a demo's name gets " (mine)") or use
**Manage my scenes**:
- **Save as** stores the scene, the map, t, the camera (including its target) and the zoom under a name. A
  name you already use is overwritten; a built-in demo's name is refused.
- **Rename**, **Delete**, **Export…** (one scene) and **Export all…** write or change your list.
- **Import…** (on the Start tab) adds the scenes in a `.json` file. A name you already use, or a demo's name,
  gets " (2)", " (3)" …; nothing is overwritten, and entries this build can't read are skipped.
- **Open my scene ▾** opens one. The file is `mathplane3dscenes.json` in FF's data folder.

A saved scene is only Math Plane 3D parameters and a zoom, so it renders headless like any view (see
[Batch](#7-batch)).

| Demo | The idea |
|---|---|
| Rotation about z: polar, halfway | A quarter turn about z, stopped at t = ½. Polar frames turn the rotation's angle: i and j have turned 45° and keep length 1. |
| Rotation about z: linear, halfway | The same turn at t = ½ with linear frames: I + t(R − I) is not a rotation, so i and j shrink to length 0.71 (det ½). |
| Rotation about x | j goes to k and k goes to −j. x is the only real eigenvector, and det 1 keeps volumes. |
| Rotation about y | k goes to i and i goes to −k. The matrix's columns are where i, j and k land. |
| Scripted: a quarter turn about z | A [script](#scripts-2217): t plays the turn with polar frames while the camera swings 40°, with captions. i lands on j, j on −i; k stays. |
| KIFS fold: a reflection | FF's Sierpinski fold, "if x + y < 0 then (x, y) → (−y, −x)", is the reflection in the plane x + y = 0, applied to the half of space behind it. det −1: the cube turns inside out. |
| Uniform scale: the Mandelbox step | Each Mandelbox iteration ends with z → s·z + c, with s = 2 by default. Lengths double and volumes grow 8 times (det 8). |
| det is the volume of the cube's image | The unit cube's image is the parallelepiped on the matrix's columns. Its volume is \|det\| = 3. |
| Scripted: the KIFS fold, played | A script: the mirror fades in, then the fold plays with linear frames. Halfway the cube is flat (det 0); then it comes out inside out (det −1) and p lands in front. |
| Saddle z = x^2 - y^2 | The surface curves up along x and down along y. The origin is a saddle point. |
| Parametric torus | A circle of radius 0.6 swept round a circle of radius 2. u goes round the ring and v round the tube. |
| Scripted: building the saddle | A script: z = x² is drawn along x, then z = −y² along y, and the saddle z = x² − y² fades in through both. |
| Mandelbulb: an escaping orbit | The power-8 Mandelbulb as a mesh, and the orbit of one point under its own step. The orbit stays within \|z\| ≈ 1.2 for three steps, then jumps to \|z\| = 4.9 and escapes at step 4. |
| Mandelbox: fold, then scale | One Mandelbox step folds, scales by 2, then adds c. From (0.9, 0.6, −0.3), step 1 only scales and adds c, giving (2.7, 1.8, −0.9). Step 2 folds x and y back to −0.7 and 0.2 first, giving (−0.5, 1, −2.1). The grey cube is the fold box and the green ball the unit sphere. The s = 2 Mandelbox itself is a solid block 12 wide that would hide them, so it is left out. |
| KIFS fold step beside the mesh | The Sierpinski step: three mirror folds, then z → 2z − (1, 1, 1). The point (−0.8, 0.3, 0.6) is behind the x + y = 0 mirror. It is reflected to (−0.3, 0.8, 0.6), then scaled to (−1.6, 0.6, 0.2). |
| Quaternion Julia slice and its orbit | The quaternion Julia set of q² + c, sliced at w = 0, and an orbit that escapes at step 7. c has w = −0.4, so the orbit leaves the slice at once; the scene drops w. |
| Scripted: the Mandelbulb orbit, step by step | A script: the Mandelbulb orbit is drawn a step at a time while the camera moves round and in; it leaves the bailout sphere at step 4. |

The rotation, fold and scale demos start at their final frame, except the two halfway ones. Press **Play**
in the Map group to watch t run from the identity (0) to the matrix (1).

The four fractal demos give their numbers in the fractal's own axes, where y is up, as the fractal views
use. The scene is z up, so it shows the same points turned: (x, y, z) in the fractal is (x, −z, y) in the
scene. For example, the Mandelbox demo's start point is typed as `0.9 0.3 0.6`. See
[Fractals in the scene](#fractals-in-the-scene) and [Orbits](#orbits).

### Where these come from in the fractals

- **Rotations.** The 3D camera turns space. The rotated KIFS folds (Octahedron, Dodecahedron, Mandelbox-rot)
  rotate it between folds.
- **Folds.** A KIFS fold reflects the half of space on one side of a mirror plane onto the other side. On
  that half it is a reflection with det −1. The fold scheme is Knighty's *Kaleidoscopic IFS*
  (fractalforums.com, 2010).
- **Scale.** The Mandelbox (Tom Lowe, fractalforums.com, 2010) folds, then scales by s, then adds c. The
  KIFS scale about a corner (s = 3 for the Menger sponge, 2 for the Sierpinski tetrahedron) is the same step
  about another centre.

---

## 2. Objects

The **Objects** tab's **+ Add ▾** menu adds objects at the camera target (or place them with the tools of
[Math Studio 3D](#math-studio-3d-2088)):
- **+ Point**, **+ Vector**, **+ Segment** and **+ Polyline**;
- **+ Curve**: a space curve (x(t), y(t), z(t)). It starts as a helix.
- **+ Surface**: an explicit surface z = f(x, y). It starts as a gentle wave.
- **+ Implicit**: an implicit surface F(x, y, z) = 0, meshed by marching cubes. It starts as the unit
  sphere.
- **+ Fractal**: a 3D fractal as a surface (see [Fractals in the scene](#fractals-in-the-scene)). It starts
  as the power-8 Mandelbulb.
- **+ Orbit**: the orbit of a point under a fractal's own step (see [Orbits](#orbits)). It starts as a
  Mandelbulb point that escapes.

Pick an object in the list to edit its name, formulas, numbers, colour and visibility. Bad input is shown
in yellow, and the scene is left unchanged.

Surfaces have a **mesh N** setting: N cells a side, from 2 to 256, default 64. A colour with alpha (#RRGGBBAA)
draws the surface translucent.

On the render:
- **Drag a handle** (a point, a vector's tip or tail, a segment end or a polyline vertex) to move it.
  - **Shift** snaps the handle to the grid.
  - **Alt** keeps the drag on one axis, the one you first moved along most.
  - **Move in** (Display tab, and on the docked render) picks where a handle moves: **View plane** (the plane
    facing you, as above), or only along **x**, **y** or **z**.
- **Left-drag on empty space** orbits the camera. Untick **Drag objects on the render** (or pick the **Orbit**
  tool) to make every left-drag orbit.
- **Double-click** a handle to select it.
- **Delete** removes the selected object.

### Fractals in the scene

A **fractal** object puts one of FF's 3D fractals into the scene as a mesh. Points, vectors and the map
then act on it like any other surface. The supported types are Mandelbulb, Mandelbox, Kifs,
QuaternionJulia, QuaternionMandelbrot, Kleinian, BicomplexMandelbrot, Coquaternion, Julibrot and
AmazingOctahedron.
- **The mesh** is the one the fractal's own **Export Mesh (OBJ / STL)…** (Fractal Params) writes: its distance estimate, meshed by
  marching cubes on the cube the fractal fits in.
  - It is a mesh, not the raymarched picture: fine detail below a cell is lost.
  - Raise **Mesh** for more detail. 64 builds in well under a second on a desktop machine.
- **Axes:** the fractal views are y up and Math Plane 3D is z up, so the fractal is turned to stand as it
  does in its own view.
- **Type and settings:** pick the type in the **Type** list. Under it is the type's own **Params form**, the
  same one the Fractal Params window shows for that family (#2072). The window's tabs (Shape, 4D slice,
  Quality) are shown one under another, each under its title; Mesh export belongs to the main render and is
  left out of the object's card. Changing a setting there writes it to the
  scene as a `KEY=VALUE` pair: only the settings that differ from the type's defaults are kept. These are the
  same keys `--param` takes, such as `BulbPower=6`, `BulbIterations=12` or `MandelboxScale=-1.5`.
  **Settings as text (KEY=VALUE)** shows and edits the pairs directly; empty settings mean the type's
  defaults. Settings in the form that are not part of the family's `--param` keys (lighting, for instance)
  are not stored with the object.
  - **Variant:** for a type with sub-types, a second list next to **Type** picks one, as the params window
    does. It writes the setting for you and keeps the others:

    | Type | Setting written |
    |---|---|
    | Kifs | the fold, `KifsFold=Dodecahedron` |
    | Kleinian | the preset, `KleinianPreset=CubeCorner8` |
    | BicomplexMandelbrot | the slice axis, `BicomplexSliceAxis=I` |

    Kleinian's Custom preset needs a sphere list, so it isn't offered there.
  - An enum setting takes its name or its number, in Settings and in `--param` alike: `KifsFold=Dodecahedron`
    and `KifsFold=3` are the same.
  - Camera and Math Plane keys are refused.
  - As with `--param`, another family's key is accepted and changes nothing.
  - An unknown key is shown as a scene error on the render, and `--batch` refuses it.

### Orbits

An **orbit** shows what one iteration of a 3D fractal does to a point, by drawing z₀, z₁, z₂ and so on. A
point is in the fractal when its orbit stays bounded.
- **The step is the fractal's own**, the same arithmetic its renderer uses:

  | Fractal | z₀ | Each step | Stops when |
  |---|---|---|---|
  | Mandelbulb | the point | the triplex power, plus the point | \|z\| > 2 |
  | Mandelbox | the point | box fold, sphere fold, times the scale, plus the point | \|z\|² passes the bailout |
  | Kifs | the point | the fold kind's mirrors, then the scale about the offset | after the iteration count (Dodecahedron and Mandelbox-rot stop at their escape radius) |
  | QuaternionJulia | (x, y, z, slice w) | q² + c | \|q\|² passes the bailout |
  | QuaternionMandelbrot | 0, with c = (x, y, z, slice w) | q² + c | \|q\|² passes the bailout |

  The quaternion orbits are 4D, and the scene draws (x, y, z), so the fourth component w is dropped.
- **Drawing:**
  - Each step is a dot, and the start dot is larger.
  - The orbit is drawn only inside a ball around the origin: the escape radius, or 1.5 times the
    fractal's size if that is smaller. One escaping step (a Mandelbulb's can reach |z| of about 256) then
    doesn't shrink the rest of the scene.
  - A ring marks where an escaping orbit leaves the ball.
- **Start point:** set it in **Numbers** (x y z), or drag it on the render like a point.
- **Steps** caps how many steps are drawn. 0 means the fractal's own iteration count.
- **Type and settings** work as for a fractal object. A fractal and an orbit with the same type and
  settings line up in the scene.

### The math overlay on the fractal views

The same orbits can be drawn over the 3D fractal's own raymarched view, without Math Plane 3D:
- **View → Math overlay** on a Mandelbulb, Mandelbox, KIFS or quaternion view draws:
  - the axes;
  - the bailout sphere;
  - the orbit of the surface point under the pointer.

  Parts behind the fractal are dimmed and dashed.
- **Pinning:** press **O**, or use **Pin last point**, to pin that point.
- **Exports and batch:** a pinned point is drawn on exports, and `--math-overlay-3d X,Y,Z[,STEPS]` draws it on
  a `--batch` still. In `--mode video` it is drawn on every frame, with that frame's camera.

The point is in the fractal's own axes, as in the views. See the Math Plane guide,
[On 3D fractal views](MathPlane-Guide.md#on-3d-fractal-views).

## 3. Linear map

The **Transform** tab holds a 3×3 matrix M in three steps.
1. **Preset:** Identity, Rotate about x, Rotate about y, Rotate about z, Scale, Shear, Reflect, KIFS fold or
   Custom. Tick **Apply the matrix** to turn the map on or off.
2. **Amount:** one slider builds M from the preset (θ for the rotations and the mirror's tilt, s for the
   scales, k for the shear), with the formula shown under it:
   - Rotate about x / y / z: the basic rotations R_x(θ), R_y(θ), R_z(θ) (right-handed; θ = 90° is a quarter
     turn).
   - Reflect: the mirror with normal (sin θ, 0, cos θ), I − 2NNᵀ: θ = 0 is the x-y plane, 90° the y-z plane.
   - KIFS fold: s times the Sierpinski fold, the reflection in the plane x + y = 0 (s = 1 is the fold alone).
3. **Play t** (below).

The matrix's columns are colour-coded and headed **î goes to** (orange), **ĵ goes to** (sky blue) and
**k̂ goes to** (bluish green). Typing in a cell makes the matrix **Custom**. Loading a demo or a region puts
the matching chip on.
- **t** runs from the identity (0) to M (1). **Play** and **Loop** animate it.
- **Linear** frames are I + t(M − I).
- **Polar** frames split M into a rotation and a stretch, and turn the rotation at a steady angle. A turn
  then stays rigid all the way. M needs det > 0 for this; otherwise linear frames are drawn.
- **Read-outs** (toggles):
  - **det (volume)**: the unit cube's image as a shaded parallelepiped, labelled with det.
  - **eigen**: the real eigenvectors as lines through the origin, with their eigenvalues.
  - **lengths**: vector lengths after the map.

## 4. Camera

- **Orbit** with left-drag on empty space or with right-drag.
- **Zoom** with the wheel.
- **View cube** (Display tab, and top right of the docked render): click a face to look straight at it, or
  press **Front** (along +y: x right, z up), **Side** (along −x: y right), **Top** (down the z axis: x right,
  y up) or **Iso** (along (−1, −1, −1), the three axes equally foreshortened). The target and distance stay.
- **Frame selection (F)** aims the camera at the selected object (every object when none is selected) and
  backs off until it fits. Objects whose extent depends on their formula or type (space curves, parametric
  surfaces, fractals) frame the origin.
- **Reset view** returns to the default orbit: distance 9, looking at the origin.

The camera is part of the parameters, so regions, the Scene Engine and video keyframes carry it.

**Anti-aliasing while you drag (#1760).** On High, Ultra and Extreme each frame is rendered 4 or 16 times at
sub-pixel offsets and averaged. While you orbit or drag a handle the scene renders once a frame, at the Draft
rate, and the anti-aliased frame follows as soon as you stop. Exports and `--batch` always render with the
quality's anti-aliasing.

## Math Studio 3D (#2088)

**Open Math Studio 3D** (in the Control Center section, or **⋯** in the panel) opens Math Plane 3D in its own
window. It lays itself out by width, like Math Studio for 2D:
- **Docked** (wide): the live render on the left with the **tool strip** down its edge, the **Move in** bar at
  the top and the **view cube** top right; the tool hint, the pointer read-out and (for a scripted scene) the
  [script strip](#scripts-2217) under it; the four tabs on the right.
- **Floating:** the render stays in its own window (**Snap beside me** or **Dock here**), and the tools, Move in,
  the view cube and the hint lie on it (#2472). They sit above the tabs instead when that window is too small
  or cannot show them, [as in 2D](MathPlane-Guide.md#math-studio-2087).
- **Compact** (narrow): the panel only, with the ‹ section › switcher.

The tools:

| Tool | On the render |
|---|---|
| Select (Esc) | Drag a handle; drag on empty space orbits; double-click selects. |
| Orbit | Every drag turns the camera; objects stay put. |
| Point | Click to place a point. The tool stays on for the next one. |
| Vector | Press at the tail, drag to the tip. |
| Segment | Press at one end, drag to the other. |
| Polyline | Click each vertex (the next one follows the pointer); double-click or Esc finishes. |
| Curve | Click to add a helix centred there. |
| Surface ▸ | z = f(x, y) or an implicit surface F(x, y, z) = 0, centred where you click. |
| Fractal | Adds a Mandelbulb mesh; a fractal always sits at the origin. Pick its type and settings on the Objects tab. |

New positions lie on the plane through the camera target that faces you; **Shift** snaps them to the grid.
Keys (when no text box has the keyboard): **F** frames the selection, **Delete** removes it, **Esc** finishes
a polyline or returns to Select, **Ctrl+Z** undoes the last open. The wheel zooms. The window is saved with
workspaces.

## Scripts (#2217)

A Math Plane 3D scene can carry a **script**: timed steps in the scene text that move, fade, draw and caption
it, and move the map and the camera, as the 2D [Math Plane's scripts](MathPlane-Guide.md) do. The scene is
drawn as it stands at the **script time** (`MathPlane3DScriptTime`, seconds), so a scrubbed frame is the
frame a batch still or video renders. Opening a scripted demo starts it playing.

```
step DURATION [ease none|in|out|inout] ACTION ...   starts when the step before it ends
with [DURATION] [ease ...] ACTION ...               runs alongside the step before it
```

| Action | What it does |
|---|---|
| `wait` | Holds for the step's duration. |
| `show NAME ...` / `hide NAME ...` | Fades objects in or out (any kind, surfaces and fractals too). |
| `t V` | Moves the map's t to V. |
| `matrix A B C D E F G H I` | Moves the map's matrix to the nine numbers, row by row (M11 M12 M13 M21 … M33). With the map off, the script turns it on, starting from the identity. |
| `move NAME X Y Z` | Moves a point, a vector's tip (the tail stays) or a segment's or polyline's first vertex (the rest follows). |
| `draw NAME` | Draws a space curve, segment, polyline, vector, orbit or path along its length. It makes the object visible as it starts, so write the object `hidden`. |
| `caption "TEXT"` | Cross-fades a caption at the bottom of the picture; `caption ""` fades it out. |
| `camera YAW PITCH [DISTANCE]` | Turns the orbit camera YAW degrees about z and PITCH degrees up, and multiplies its distance by DISTANCE (below 1 moves in). It is relative to the view you set, so you can still orbit underneath. |

- A `with` without a duration or ease takes its step's. A step lasts as long as its longest member.
- Each member moves from the value it finds (as written, or as an earlier member left it) to its target.
  Two members that animate the same thing at overlapping times are an error.
- Eases: `inout` (the default) starts and ends gently, `in` speeds up, `out` slows down, `none` is linear.
  Angles move linearly and the camera distance geometrically, so a dolly reads as a steady push.
- With the map off and no `matrix` step, `t` steps change nothing: turn the map on, or add a `matrix` step.
- Objects named in steps must exist. Deleting or renaming one of them is refused with the parser's message
  until the steps are changed too.

The **script strip** (Play / Pause, Restart, Loop, the time slider with a tick where each step starts and
ends, the read-out, **Steps ▾** and **Video command**) shows when the scene has steps: at the top of the panel,
or under the render in the docked Math Studio 3D. Editing on the render works at 0 s; press **Restart** first.

- **Video command** loads the Control Center's Command builder with the live command plus
  `--mode video --video-motion script`: one frame per 1/fps over the script's length.
- In the **Scene Editor**, a shot on a scripted Math Plane 3D region plays the script on the shot's own time
  (**Play region script**); the shot's default length is the script's.
- `MathPlane3DScriptTime` is a `--param` and can be keyframed in the Animation Editor.

## 5. Export

**Export mesh...** saves the visible surfaces as the view shows them, after the map at the current t.
- **.glb / .gltf** keep the surface colours. These files are Y up, as glTF defines.
- **.stl** is shape only, z up, for printing.

The mesh is checked after it is written, and the result line says whether it is closed. A scene with no
visible surface has nothing to export.

## 6. Scene text

The **Scene text** box shows the whole scene, one statement on each line. The same text is what
`--param MathPlane3DScene=...` takes, where `;` separates the statements.

The box is the code editor that the [Math Plane guide](MathPlane-Guide.md) describes under *Scene text*:
**Ctrl+Enter** or leaving the box applies the text, **Ctrl+Space** lists what fits at the caret, and a mistake
gets a yellow wavy line with its message below. In 3D the list also holds:

- after `fractal NAME` and `orbit NAME`: the fractal types that can be drawn;
- after the type: the settings of that fractal, such as `BulbPower=`, each with its default. After `KifsFold=`,
  and other settings with named choices, it holds those names;
- after `move` and `draw`: only the objects that can be moved or drawn. Surfaces and fractals can be shown and
  hidden, not moved.

The statements:

```
v1
axes on|off   ticks on|off   grid xy|xz|yz ... | grid off   fill xy|xz|yz ... | fill off
point    NAME x y z                       [options]
vector   NAME x y z [from x0 y0 z0]       [options]
segment  NAME x1 y1 z1 x2 y2 z2           [options]
polyline NAME x1 y1 z1 x2 y2 z2 ...       [options]
curve    NAME "x(t)" "y(t)" "z(t)" tmin tmax                     [options]
surface  NAME explicit "f(x, y)" [xmin xmax ymin ymax]            [options] [mesh N]
surface  NAME parametric "x(u,v)" "y(u,v)" "z(u,v)" umin umax vmin vmax  [options] [mesh N]
surface  NAME implicit "F(x, y, z)" [xmin xmax ymin ymax zmin zmax]       [options] [mesh N]
fractal  NAME TYPE [KEY=VALUE ...]                                         [options] [mesh N]
orbit    NAME TYPE x y z [steps N] [KEY=VALUE ...]                         [options]
shading smooth|flat     det on|off     eigen on|off     lengths on|off
step DURATION [ease E] ACTION ...   with [DURATION] [ease E] ACTION ...        (see Scripts)
options: #RRGGBB  #RRGGBBAA  hidden  nolabel
```

## 7. Batch

Every setting is a `--param`, so any view renders headless. For example, the torus demo:

```bash
FracturingFog --batch --fractal MathPlane3D --x 0 --y 0 --zoom 1 --out torus.png --param "MathPlane3DScene=surface torus parametric \"(2 + 0.6*cos(v))*cos(u)\" \"(2 + 0.6*cos(v))*sin(u)\" \"0.6*sin(v)\" 0 6.283185307179586 0 6.283185307179586 #E69F00 mesh 48" --param Cam3DDistance=10 --param Cam3DTheta=0.9 --param Cam3DPhi=1.1
```

The camera keys `Cam3DDistance`, `Cam3DTheta` and `Cam3DPhi` each apply on their own. A key left out keeps
the current value, so `--param Cam3DDistance=10` alone moves the camera back at the default angles.
A Scene camera can also roll the view and change the lens (#2077): `--param Cam3DRoll=0.3` (radians) and
`--param Cam3DFov=60` (degrees; `0` keeps the 45° lens). The orbit target stays in the Math Plane 3D target
keys. With `Cam3DAdaptiveDetail=true` (a Dive or Fly-through shot) the near clipping plane shrinks as the
camera closes in, so a close-up keeps its foreground. See the
[Scene Engine guide](SceneEngine-UserGuide.md#camera-pose).

- `MathPlane3DScene=@file` reads the scene from a file. This avoids quoting trouble in cmd or PowerShell.
- A scripted scene renders at `--param MathPlane3DScriptTime=S` as a still; `--mode video --video-motion script`
  plays the whole script (frame k at k / fps; `--seconds` caps it).
- `--math-plane-3d-mesh PATH` also writes the surfaces as a .glb, .gltf or .stl mesh.
- The Control Center's **Command** builder writes the full command for the current view.
