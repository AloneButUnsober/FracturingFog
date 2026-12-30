---
# Help.Topic keys that open this guide (#2093, contexts: key or key#section)
contexts: [form.math-plane]
---

# Math Plane: the math behind the fractals

**Math Plane** is a render mode that draws a Cartesian plane. You can place points, vectors and curves on it,
transform it with a matrix or a complex map, and draw orbits and cobwebs over a fractal. It is built to explain
the ideas behind the fractals FF renders. It is not a general computer-algebra system.

The look of the grid morphs follows 3Blue1Brown's *Essence of linear algebra* (Grant Sanderson). The phase
portraits follow Elias Wegert's *Visual Complex Functions*. Sources are listed in the
[bibliography](../Resources-Bibliography.md); the design is in
[MathPlane-DesignPlan.md](../Technical/MathPlane-DesignPlan.md).

Open it from **Control Center → This fractal**: press **Switch to Math Plane** there if another fractal is showing, and the editor appears in that section.

---

## Math Studio (#2087)

**Open Math Studio** (top of the section, or **⋯ → Open Math Studio**) opens Math Plane in its own window,
with the render docked beside the panel:

- **On the render:** the tool strip down the left edge, the **Axes / Grid / Labels / Fit scene** pills top
  right, a hint line under it, and the script strip under that (when the scene has a script). While you drag a
  handle, its value floats by the pointer, e.g. `u = (2, 1.5) · |u| 2.5`.
- **Beside it:** the panel, with the tabs **Start · Objects · Transform · Explore · Display**. The scene's name
  and **Save** are at the top; **⋯** holds **Edit scene text**, **Fit scene** and **Undo open**.
- **Narrower window:** the render goes back to its own window (**Snap beside me** / **Dock here** at the top),
  and the tools, the pills and the hint line go with it: they lie on the picture there too (#2472). The script
  strip moves above the tabs. Below 560 px the tabs become a **‹ section ›** switcher.

The Control Center section shows the same panel, with the tools and the script strip above the tabs. Both edit
the same scene. The tools lie on the render window while Math Studio is open and Math Plane is showing. They
stay above the tabs when the render window is too small for them, in Mini, Toy, Span, Terminal and side-by-side
mode, and when `FF_RENDER_SURFACE` has the native window show the picture.

**Keys in Math Studio** (when no text box has the keyboard): **Esc** returns to the Select tool, **Delete**
removes the selected object, **Ctrl+Z** brings back the scene the last open replaced.

## 1. Start tab: demos and my scenes

The **Start** tab has **Blank plane**, **Open my scene ▾** and **Import…** at the top, then the demo list,
grouped by topic: *Complex numbers*, *Orbits and periods*, *Cobwebs*, *Linear maps*, *Animated scripts*,
*Physics paths* and *Point clouds*. Type in **Find a demo** to filter it by name or idea. Pick a demo to see a small preview and its
idea, then press **Open**, or **Open + play script** for a scripted demo.

Opening a demo, a saved scene or the blank plane replaces the scene, the map, c, the backdrop and the view. The
scene it replaced is kept: **Undo** (or **Ctrl+Z** in Math Studio) brings it back. The built-in demos never
change: to keep an edited demo, press **Save** (a demo's name gets " (mine)").

| Demo | The idea |
|---|---|
| Multiply by 1 + i | Multiplying by a complex number turns and scales: 45° and √2. Its matrix is [[1, −1], [1, 1]], with det = 2. |
| z^2 doubles angles | Squaring squares the length and doubles the angle (30° and 1.2 become 60° and 1.44). |
| Phase portrait of z^2 + c | Points coloured by the angle of f(z). Every colour meets at each zero of f. |
| Jacobian: f'(z) is the local map | Near z, a complex map is multiplication by f'(z): a small square turns and scales. |
| Orbit of c inside M | For c in the main cardioid, the orbit of 0 spirals into a fixed point. |
| Orbit of c outside M | For c = 0.5 + 0.5i, the orbit leaves \|z\| ≤ 2 at step 5. |
| Period 2: c = -1 | The orbit goes 0, −1, 0, −1 …, so c is in the period-2 bulb. |
| Period 3: the rabbit | The orbit closes a triangle, drawn over the Julia set of the same c. |
| Cobweb: fixed point / period 2 / period 4 / chaos | The real map x → x² + c at c = −0.5, −1, −1.3 and −1.9: period doubling along the real axis of the Mandelbrot set. |
| Shear, Rotation by 90 degrees, Projection | Three 2×2 matrices, with det and eigenvectors. |
| Script: multiply by 1 + i | A script: show a vector, then play the map z → (1 + i) z. Every vector turns 45° and grows by √2. |
| Script: period doubling | A script: the cobweb builds up, then c slides from −0.5 to −1.9 through a 2-cycle and a 4-cycle to chaos. |
| Script: c leaves the set | A script: the orbit of 0 stays bounded for c inside M, then escapes as c moves out past the edge. |
| Script: the rabbit orbit | A script: the rabbit's orbit is revealed step by step, then the camera moves in on its 3-cycle. |
| Path: Henon-Heiles escape | One launch in the Hénon–Heiles potential at E = 0.25, with the energy level V = E, the triangle V = 1/6 and its three saddles. The path leaves through one of the three channels. |
| Path: Copenhagen problem | The restricted three-body problem with equal primaries at C = 3: the zero-velocity curve, the primaries, L1–L5, one bound path and one that escapes. |
| Path: charged particle near a black hole | Three launches round a magnetised black hole in the (R, z) plane: one is captured, one escapes up the field and one down. |
| Script: a Henon-Heiles escape | A script: the Hénon–Heiles path is drawn as the particle moves, until it leaves through a channel. |
| Cloud: the standard map | A thousand launches of the standard map at K = 1.2: rings of islands, and one even chaotic sea around them. |
| Cloud: the Henon attractor | A million steps of one launch of the Hénon map; brighter pixels are visited more often. |
| Cloud: driven Duffing sections | A driven double-well oscillator seen once per drive period: every launch settles onto one folded attractor. |

The **Script:** demos are timed sequences: open one, then press **Play** on the script strip (see
[Scripts](#scripts)).

### My scenes

**Save** (top of the panel) keeps the current scene in My scenes under its name. **Manage my scenes** (Start tab)
has the rest:

- **Save as:** type a name and press **Save as**. It stores the scene text, the map, c, the backdrop and the view.
  Saving under a name you already used overwrites that scene. A built-in demo's name is refused, so the demos
  stay as they are.
- **Open:** **Open my scene ▾** lists your scenes. Like a demo, opening one replaces every Math Plane setting
  (and **Undo** brings the old scene back).
- **Rename / Delete:** pick a scene, then type the new name and press **Rename**, or press **Delete**.
- **Share:** **Export…** saves the selected scene to a `.json` file; **Export all…** saves every one.
  **Import…** adds the scenes from such a file:
  - **Name clashes:** a name you already use, or a demo's name, gets a number added ("Orbit (2)"), so
    nothing is overwritten.
  - **Unreadable entries:** they are skipped, and the rest still import.
  - **Damaged files:** files saved in another encoding, or with comments or trailing commas, are repaired
    on the way in.

Saved scenes are kept in `mathplanescenes.json` in FF's data folder. A saved region also keeps every Math
Plane setting, if you want the scene in the region list instead.

## 2. Objects tab and the tools

**Tools** (on the docked render, or above the tabs):

| Tool | What a press on the render does |
|---|---|
| **Select** | Drag a handle to move it; double-click empty space to add a point. |
| **Pan** | Every drag pans, double-click recentres (the old "Edit on the render" switched off). |
| **Point** | Adds a point where you press; keep the button down to drag it into place. |
| **Vector** | Press at the tail and drag to the tip. A click without a drag gives a short vector. |
| **Segment** | Press at one end and drag to the other. |
| **Polyline** | Each click adds a vertex; double-click or **Esc** ends the line. |
| **Curve ▸** | Adds y = f(x), a parametric or a polar curve, or F(x, y) = 0 at once. |
| **Region** | Adds a shaded region (x^2 + y^2 < 1 to start). |

Hold **Shift** to snap to the grid. **Delete** removes the selected object. **Esc** goes back to Select. The
hint under the render says what the current tool does. The tools work at 0 s of a script only: press
**Restart** on the script strip to edit.

**The object list** shows each object's colour, name and kind with its value ("vector · (2, 1.5)"):

- Drag **⋮⋮** to reorder. Later rows draw on top.
- The eye shows or hides an object.
- Right-click a row to **Duplicate**, show or hide its label, or **Delete** it.
- **+ Add ▾** adds any kind at the view centre.

**The property card** for the selected object has its name, a colour swatch (with the scene's palette) and one
number box per number: POSITION for a point, TIP and TAIL for a vector (a tail at 0, 0 starts at the origin),
START and END for a segment, one VERTEX per polyline point (**+ Vertex** / **− Vertex**), DOMAIN for a curve
(**Limit the domain** for y = f(x) and polar curves). The arrow keys step a box; drag its label left or right
to scrub it. Every change writes the same scene text as dragging on the render.

**The expression field** (curves and regions) is checked as you type. A wrong name gets a fix, e.g.
"Fix: sin" for `sinn(x)`. **Enter** or leaving the box applies it; a draft that does not check out stays in the
box with its message and the scene keeps the last good text. Under it:

- **Insert chips:** the kind's variable, `^`, `sqrt`, `sin`, `cos`, `exp`, `log`, `abs`, `pi`, `e`.
- **Examples ▾:** the starter expressions of each kind.
- **Kind switch:** y = f(x) / Parametric / Polar / F(x,y) = 0 keeps the text; a parametric curve gets y(t) = t.

Expressions use the equation language, with these variables:

| Variable | Used by |
|---|---|
| `x` | functions y = f(x) |
| `t` | parametric curves (x(t), y(t)) |
| `theta` | polar curves r(θ) |
| `x, y` | implicit curves F(x, y) = 0 and regions (shaded where the condition holds) |

## 3. Transform tab: linear map

The **Transform** tab sets the 2×2 matrix M (its columns are where î and ĵ land).

- **Presets** build M from one slider: **Identity**, **Rotate** (θ), **Scale** (s), **Shear** (k),
  **Reflect** (in the line at angle θ) and **Projection** (onto the line at angle θ). Typing in a matrix cell
  switches to **Custom**.
- **Mini plane:** drag the tips of î (orange) and ĵ (blue) to set the columns; the shaded square is the unit
  square's image. Hold **Shift** to leave the 0.05 grid.

- **t** runs from the identity (t = 0) to M (t = 1). **Play** animates t, and **Loop** plays back and forth.
- **Interpolation:**
  - *Linear* is the usual grid morph.
  - *Polar* rotates and stretches separately, so a rotation turns instead of shrinking half-way. It needs det > 0.
- **det** shades the image of the unit square and prints its area.
- **Eigenvectors** draws the real eigenvector lines, with their eigenvalues.
- **Lengths** prints each vector's length after the map.

## 4. Explore tab: complex map

The **Complex map** group (Explore tab) applies f(z) to the plane: z → (1 − t)·z + t·f(z). t, Play and Loop
are on the Transform tab.

- **Map:** pick a preset (z², z² + c, 1/z, exp z, i z) or type f in z and c.
- **c:** click or drag on the small Mandelbrot map (**Pick on Mandelbrot…**, the same picker as the Julia
  forms; hovering previews that c's Julia set), or type Re and Im. c is shared with the orbit and the Julia
  backdrop.
- **Phase portrait:** colours every point z by the angle of f(z).
  - The colour wheel uses colour-blind-safe Okabe–Ito colours.
  - **Contours** steps the brightness where |f| crosses a power of 2.
  - Zeros and poles are where every colour meets.
- **Probe:** a small square at z and its image under the map, with f'(z) as a scale |f'| and a turn arg f'.
- **Pointer:** the pointer read-out also shows f'(z) at the pointer.
- **Not mapped:** regions stay in place, and det and eigenvectors apply to matrices only.

## 5. Explore tab: fractal bridge

The **Fractal bridge** group is under the complex map on the Explore tab. The **Display** tab has the Axes, Grid
and Labels switches, **Fit scene** (centre and zoom on every visible object) and the pointer read-outs.

| Setting | What it does |
|---|---|
| **Backdrop** | Draws an escape-time fractal under the scene, at the same view. *Julia* draws the Julia set of c, so dragging c moves it. |
| **Orbit of 0** | Draws 0, z₁, z₂ … under the scene's map (z² + c if there is none), with the escape circle \|z\| = 2. Drag the white **c** handle. The read-out gives the step at which the orbit escapes, or the period it settles to. |
| **Cobweb** | Draws y = f(x), the line y = x, and the staircase from x0. f reads x and c, where c is the real part of the plane's c. |

These stay in the plain plane: a map does not move them.

The scattering backdrops (#2000) — **HenonHeiles**, **ThreeBody** and **MagnetisedBlackHole** — draw that family's
basin map with its own settings, always in its physical plane (the Hénon–Heiles Plane view, the magnetised
hole's Meridional view; the three-body view as set), so a trajectory lies on the basin it belongs to. They are
slower than the escape-time backdrops; the frame is kept while only the scene's objects change.

### Trajectories (#1993)

A `trajectory` draws the path of **one launch** of a gravitational-scattering family. The path is traced by
that fractal's own code, so it ends where the fractal's colour says it should: a ring marks the launch, a dot
marks the end, and the label gives the fate.

| Family | Launch point A B | Launch rule | Keys | Drawn in |
|---|---|---|---|---|
| `henonheiles` (Hénon–Heiles) | (x, y); with `section`, (y, py) on x = 0 | `tangential` (default), `radial`, `section` or an angle in degrees | `E` `tmax` `tol` | (x, y) |
| `threebody` (restricted three-body, rotating frame) | (x, y) | `prograde` (default), `retrograde`, `radial` or an angle | `mu` `C` `crash` `escape` `tmax` `tol` | (x, y) |
| `magbh` (magnetised black hole) | (R, z), with R < 0 for the mirrored half; with `kick`, (ρ0, E) | an angle from +R towards +z (default 0) or `kick` | `b` `E` `l` `branch` (1 or −1) `escape` `tmax` `tol` | (R, z) |

**Send a path from the fractal (#2000):** on a Hénon–Heiles, three-body (Fates) or magnetised-black-hole view,
point at a launch and press **J**. Math Plane opens with that launch's trajectory, every key written out from
the family's settings, over the family's backdrop in the same camera, so the ring sits on the pixel you
pointed at. A section or kick launch frames the physical plane instead. Go back to the family and press **J**
again to add more paths to the same scene (a scene without that backdrop is replaced).

Keys you leave out take the family's defaults (the values its fractal starts with). A launch from a position
can be dragged on the canvas and moved by a script's `move`. `draw NAME` reveals the path as the particle
moves. A launch that is not allowed (the energy is too low there, or the point is inside a body) draws only
the ring and says why. The curves the physics gives can be drawn as `curve ... implicit`, for example the
Hénon–Heiles level `0.5*(x^2 + y^2) + x^2*y - y^3/3 - 0.25` or the three-body zero-velocity curve. Try the
**Path:** demos.

### Point clouds (#2268)

A `cloud` draws the points of **many launches** of a User System at once, and shows how often each pixel is
hit. It is for pictures that need thousands of points: maps, attractors and Poincaré sections.

```
cloud NAME "SYSTEM" A B [A2 B2] [KEY=VALUE ...]
```

`A B` is one launch point. With `A2 B2` it is a corner of a box, and the launches stand on a grid over it. A map
draws every iteration. Differential equations draw their samples: the system's `section every T`, or `every=T`.

| Key | Meaning | Default |
|---|---|---|
| `launches` | how many launches the box holds (up to 100,000) | 200 |
| `tmax` | iterations of a map, or the time to follow a launch | the User System's |
| `skip` | leave out the first N points of each launch, before it settles | 0 |
| `every` | sampling time, when the system has no `section every` | - |
| `density` | brightness: `off` (every hit pixel the same), `linear` (hits), `log` (their logarithm), `equal` (their rank, so all brightness levels are used about equally) | `log` |
| `tint` | colour: `none` (the object's), `fate` (the User System fate colours) or `launch` (a colour per launch); a pixel hit by several shows their mix | `none` |
| a param, `tol`, `maxstep`, `h0`, `budget`, `plot` | as for a `user` trajectory | |

The label counts the points. A cloud holds at most 10,000,000; a map past that is an error, and sections
past it are marked *cut at the limit*. Brightness counts hits per pixel, so a larger picture spreads the
same points thinner: raise `launches` or `tmax` for a poster. In a script, `draw NAME` adds each launch's
points in order. Try the **Cloud:** demos.

## 6. Math overlay on other views

Use **Control Center → Windows → Math overlay** on a normal Mandelbrot or Julia view. It draws the axes and the
orbit of one point.
- On a **Mandelbrot** view, the point is c.
- On a **Julia** view, the point is z0.
- Other families get the axes only.

**Follow pointer** tracks the pixel under the pointer. **Pin last point** freezes it. A pinned orbit is
included when you export an image.

**Shortcut:** press **O** in the render window to pin the point under the pointer. You don't have to move the
pointer to the button, which would drag the point along the way. Press O again to re-pin somewhere else.

### On 3D fractal views

The same toggle works on the 3D raymarched fractals. It draws:
- **Axes:** x, y and z, in the fractal's own axes, where y is up.
- **The bailout sphere:** shown as its outline, when its radius is in view.
- **The orbit of a point:** under the fractal's own step (the same arithmetic as its renderer), for Mandelbulb,
  Mandelbox, Kifs, QuaternionJulia and QuaternionMandelbrot. The quaternion orbits are 4D, so w is dropped.
  Other 3D types get the axes only.

Lines are drawn with the renderer's own camera:
- **In front of the fractal:** solid.
- **Behind its surface, or inside it:** dimmed and dashed, so an orbit inside the set stays readable.

Choosing the point:
- **Follow pointer** uses the point on the fractal's surface under the pointer. The sky has none.
- **Pin last point** freezes that point.
- You can type a pin as `x y z`.

A pinned 3D overlay is part of the picture:
- **Exports** draw it with the export's own camera and depth.
- **`--batch`:** `--math-overlay-3d X,Y,Z[,STEPS]` draws it on a 3D still, and the Command builder emits it
  from the pin. For example:
  `--batch --fractal Mandelbulb --x 0 --y 0 --zoom 1 --math-overlay-3d 0.6,0.4,0.5,20 --out bulb.png`
- It cannot be combined with the 2D `--math-overlay`, and a 2D fractal type is refused.

Where it isn't drawn yet:
- **Slideshows and scenes:** these show many regions, and a pinned point belongs to one view, so
  `--math-overlay-3d` and `--math-overlay` are refused there.

**Video:** `--mode video` draws the overlay on every frame, with that frame's own camera and depth. With
`--orbit`, the camera circles the pinned point's orbit. For example:
`--batch --mode video --fractal Mandelbulb --x 0 --y 0 --zoom 1 --video-motion hold --orbit 180 --math-overlay-3d 0.6,0.4,0.5,20 --out bulb.mp4`
- **Ken-Burns:** the video pans one rendered frame, so the overlay is drawn on that frame and pans with the
  picture.
- **Stereo:** the overlay is not drawn on side-by-side stereo frames.
- **Thin-lens depth of field:** no depth is available, so hidden parts are not dimmed. A yellow note says so.

## 7. Scene text

Everything in sections 1–5 is stored as one line of text. To see and edit it, use **⋯ → Edit scene text** at
the top of the panel (the box also opens by itself when the text has an error).
Statements are separated by `;` or newlines.

### The editor

The box is the same code editor as the equation windows, with one statement on each line. What is stored
keeps its one-line form, so a region or `--param MathPlaneScene` does not change when you only look.

- **Apply:** press **Ctrl+Enter** or leave the box. A grey line says when an edit is not applied yet.
- **Size:** drag the short grey bar above the box to make it taller or shorter; the height is kept. A
  double-click makes it as tall as its text again. With the render docked in Math Studio, drag the line between
  the render and the panel to make the panel, and the box in it, wider; a double-click brings the usual width back.
- **Colours:** statements, actions, options, names, numbers and the expressions in quotes each have their own
  colour, and `#RRGGBB` is drawn on the colour it stands for. A blue bar beside the text marks each `step`, a
  shorter one each `with`.
- **Completion:** a list opens while you type, and **Ctrl+Space** opens it anywhere. It holds what fits there:
  statements at the start of a line, actions and `ease` after `step 1`, launch rules, keys and options after an
  object. After `show`, `hide`, `move` and `draw` it holds the objects of this scene that the action can use.
  Inside quotes it holds functions and the inputs that expression may read.
- **Mistakes:** a moment after you stop typing, the first mistake gets a yellow wavy line. The message is under
  the box with line and column, and also shows when you point at the mark.
- **Help on a word:** point at a statement, an action, a key or a function to read how it is written.
- **Steps:** while the box is open, a click on a row of **Steps** in the script strip puts the caret on that step.
- **Format** (or **Shift+Alt+F**) puts each statement on its own line, for example after pasting a scene.
- **{ }** switches between this view and a plain text box. The choice is kept, and Math Plane 3D shares it.

### Statements

```
v1
axes on|off   grid on|off   ticks on|off   labels auto|offset|fixed:N|sci:N
det on|off    eigen on|off  lengths on|off
point NAME x y            vector NAME x y [from x0 y0]
segment NAME x1 y1 x2 y2  polyline NAME x1 y1 x2 y2 ...
curve NAME explicit "f(x)" [xmin xmax]
curve NAME parametric "x(t)" "y(t)" tmin tmax
curve NAME polar "r(theta)" [thetamin thetamax]
curve NAME implicit "F(x, y)"
region NAME "condition(x, y)"
trajectory NAME henonheiles|threebody|magbh A B [LAUNCH] [KEY=VALUE ...]
cloud NAME "SYSTEM" A B [A2 B2] [KEY=VALUE ...]
map "f(z)"   phase off|on|contours   probe x y
orbit N      cobweb x0 [N] ["f(x)"]
step DURATION [ease none|in|out|inout] ACTION ...    with [DURATION] [ease ...] ACTION ...
  actions: wait | show NAME... | hide NAME... | t V | matrix A B C D | c RE IM | move NAME X Y
           draw NAME | orbit N | cobweb N | phase on|contours|off | caption "TEXT" | camera X Y [ZOOM]
options after an object: #RRGGBB  hidden  nolabel
```

### Scripts

`step` and `with` lines turn a scene into a timed sequence, like the animations in 3Blue1Brown's videos.
The step model (steps one after another, groups played together, each with a duration and an easing)
follows Manim, the engine those videos are made with.

```
step DURATION [ease none|in|out|inout] ACTION ...    starts when the previous step ends
with [DURATION] [ease ...] ACTION ...                runs alongside the step before it
```

- **Timing:** a `with` without a duration or ease takes its step's. A step lasts as long as its longest
  member, and the script's length is the end of its last step.
- **Easing:** `inout` (smooth start and stop) is the default. `none` is linear. `in` starts slowly and
  `out` stops slowly.
- **Values:** each step moves a value from wherever the earlier steps left it to its target.
- **Overlaps:** two steps changing the same thing at the same time are an error.

| Action | What it does over the step |
|---|---|
| `wait` | Nothing: a pause. |
| `show NAME...` / `hide NAME...` | Fades objects in or out. Mark an object `hidden` to start it invisible. |
| `move NAME X Y` | Moves a point (or a vector's tip, keeping its tail; or a whole segment or polyline; or a trajectory's launch position, tracing it again) to (X, Y). |
| `draw NAME` | Draws a curve, segment, polyline, vector or trajectory along its length. Meant for objects marked `hidden`. |
| `t V` | Moves the map's progress t to V. |
| `matrix A B C D` | Moves the matrix to [[A, B], [C, D]]. It shows only when the map mode is Matrix. |
| `c RE IM` | Moves c, which also moves the orbit, the Julia backdrop and `z^2 + c`. |
| `orbit N` / `cobweb N` | Reveals the orbit's or cobweb's steps up to N, one at a time, starting from the scene's own `orbit` / `cobweb` line. A cobweb needs its `cobweb x0 ...` line. |
| `phase on`, `phase contours`, `phase off` | Fades the phase portrait in or out. The scene needs a `map`. |
| `caption "TEXT"` | Shows a caption at the bottom, cross-fading from the previous one. `caption ""` fades it out, and `\n` starts a new line. |
| `camera X Y [ZOOM]` | Pans the view by (X, Y) and zooms by ZOOM (default 1), on top of your own view. `camera 0 0` goes back. |

**Playing a script:** when the scene has steps, the **script strip** appears (under the docked render in Math
Studio, above the tabs elsewhere).
- **Controls:** Play / Pause, Restart and Loop, or drag the time slider. Its ticks mark where steps start and
  end.
- **Steps ▾:** each step with its time span. The steps running now are bold, and clicking one jumps to its
  start.
- **Editing:** the tools and dragging work at 0 s only, so press **Restart** first (the strip and the tool hint
  say so).
- **Time setting:** the moment drawn is the setting `MathPlaneScriptTime` (seconds). At 0 you see the scene
  as written.

**Making a video:**
- **Batch:** `--mode video --video-motion script` renders the script, one frame per 1 / fps (see
  [Batch](#8-batch)). The script strip's **Video command** button loads that command into the Command panel.
- **Scene Editor:** a shot on a scripted region plays the script on the shot's own time.

**Example:**

```
v1
vector i 1 0; vector j 0 1
vector z 2 1 #009E73 hidden
step 1 caption "The basis"
step 1 show z
with caption "z = 2 + i"
step 2 camera 1 0.5 1.5
step 1 caption ""
```

## 8. Batch

Each setting is a `--param`. Put the scene in a file, so that cmd and Windows PowerShell keep its double
quotes:

```bash
FracturingFog --batch --fractal MathPlane --x -0.5 --y 0 --zoom 0.525 --param MathPlaneScene=@scene.txt --param MathPlaneBackdrop=1 --param MathPlaneCRe=-1 --param MathPlaneCIm=0 --out orbit.png
```

| Key | Meaning |
|---|---|
| `MathPlaneScene` | the scene text (or `@file`) |
| `MathPlaneMapMode` | 0 none, 1 matrix, 2 complex |
| `MathPlaneM11 … MathPlaneM22` | the matrix |
| `MathPlaneT` | map progress, 0 to 1 |
| `MathPlaneInterpolation` | 0 linear, 1 polar |
| `MathPlaneCRe`, `MathPlaneCIm` | c |
| `MathPlaneBackdrop` | 0 none, 1 Mandelbrot, 2 Julia, 3 Burning Ship, 4 Tricorn, 5 Multibrot, 6 Phoenix, 7 Magnet 1, 8 Magnet 2, 9 Glynn, 10 Spider, 11 Hénon–Heiles, 12 three-body, 13 magnetised black hole (#2000; the family's own keys, e.g. `HenonHeilesEnergy`, ride along) |
| `MathPlaneScriptTime` | the moment of the scene's script drawn, in seconds (0 = the scene as written) |

**Math overlay:** for the overlay on a 2D view, add `--math-overlay RE,IM[,STEPS]`.
- **Video:** `--mode video` draws it on every frame, with that frame's centre and zoom, so a zoom keeps the
  orbit of the same point.
- **Not with a Misiurewicz loop:** the frame turns in image space, so the overlay is refused there.
- **Slideshows and scenes:** refused.

**Script video:** a scene with `step` lines renders as a video of its script.

```bash
FracturingFog --batch --mode video --fractal MathPlane --x 0 --y 0 --zoom 0.30625 --param MathPlaneScene=@scene.txt --video-motion script --fps 30 --out script.mp4
```

- **Timing:** frame k shows the script at k / fps, and the last frame is the script's end. Leave out
  `--seconds` to get the script's own length.
- **Auto:** `--video-motion auto` picks `script` for a scene with steps.
- **From the app:** the script strip's **Video command** button loads this command into the Command panel.

**In the Scene Editor:** save the scripted scene as a region and use it in a shot.
- **Play script:** the shot plays the script on its own time, live and in export. Turn it off to hold
  the region's saved script time.
- **Length:** a new shot on such a region takes the script's length.

**y axis:** Math Plane's y axis points up, so `--y` is minus the world y of the view centre.

**Command builder:** the Control Center **Command** builder writes the full command for the current view.
