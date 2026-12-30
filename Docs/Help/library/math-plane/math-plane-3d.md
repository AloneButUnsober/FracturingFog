---
id: library/math-plane/math-plane-3d
title: Math Plane 3D
aliases: [MathPlane3DText, Math Plane 3D]
category: library/math-plane
contexts: [type.MathPlane3D]
related: [User/MathPlane3D-Guide.md]
types: [MathPlane3D]
order: 2
---

# Math Plane 3D

## Math Plane 3D

Space with a z axis, for the ideas behind the 3D fractals:
points, vectors, curves and surfaces, and 3x3 matrices acting
on them. Not a CAD tool or a modeller. Control Center -> This
fractal (with Math Plane 3D as the type). Tabs: Start, Objects,
Transform, Display (a < section > switcher when narrow); the
scene text is under ... -> Edit scene text.

Math Studio 3D (#2088): Open Math Studio 3D puts Math Plane 3D
in its own window with the render docked beside the tabs: the
tool strip down its edge (Select, Orbit, Point, Vector, Segment,
Polyline, Curve, Surface > z = f(x, y) or F(x, y, z) = 0,
Fractal), the Move in bar (View plane | x | y | z: where a
dragged handle moves) and the view cube (click a face, or
Front / Side / Top / Iso / Reset). Keys: F frames the selection,
Delete removes it, Esc finishes a polyline or returns to Select,
Ctrl+Z undoes the last open; the wheel zooms.

Scene text editor (#2220): one statement per line, with colours,
a list of what fits at the caret (Ctrl+Space), a yellow wavy line
under a mistake and its message below. Ctrl+Enter or leaving the
box applies the text. Format puts each statement on its own line;
{ } switches to a plain text box. A click on a row of Steps puts
the caret on that step. Drag the grey bar above the box for its
height, and the line beside the docked render for the panel's
width; a double-click on either brings the usual size back.

Scripts (#2217): step / with lines in the scene text play the
scene over time, as in 2D: wait, show / hide NAME..., t V,
matrix (nine numbers, row by row; with the map off it turns the
map on from the identity), move NAME X Y Z, draw NAME (curves,
segments, polylines, vectors, orbits, paths, written hidden),
caption "TEXT", camera YAW PITCH [DISTANCE] (degrees about z,
degrees up, a distance factor, on top of your view). The script
strip (Play, Restart, Loop, timeline, Steps, Video command) shows
when the scene has steps; edit on the render at 0 s. The clock is
MathPlane3DScriptTime; --mode video --video-motion script plays it
headless, and a Scene Editor shot plays it on the shot's time.

Start: the demos in four groups (Rotations, Folds and scales,
Surfaces, Fractal steps) with a preview and the idea; Open loads
one (Ctrl+Z brings back what was there; a scripted demo starts
playing). Built-ins never change.
My scenes: Save (a demo's name gets ' (mine)'), Save as, Rename,
Delete, Export / Export all, Import (clashing names get a number;
nothing is overwritten). A saved scene is Math Plane 3D params
plus a zoom, so it renders headless like any view.
Demos: Rotations about
x, y and z (polar vs linear frames at t = 1/2), the KIFS fold
as a reflection (det -1), the Mandelbox's scale step (det 8),
det as the volume of the cube's image, a saddle z = x^2 - y^2
and a parametric torus. Four demos put a 3D fractal mesh in the
scene with the orbit of one point under its own step:
'Mandelbulb: an escaping orbit',
'Mandelbox: fold, then scale',
'KIFS fold step beside the mesh' and
'Quaternion Julia slice and its orbit'.

On a 3D fractal view itself, View -> Math overlay draws the axes,
the bailout sphere and the orbit of the surface point under the
pointer (O pins it); --math-overlay-3d X,Y,Z draws it on a
--batch still or on every frame of a --mode video.

Objects: + Point / Vector / Segment / Polyline / Curve /
Surface (z = f(x, y)) / Implicit (F(x, y, z) = 0, marching
cubes) / Fractal (a 3D fractal meshed from its distance
estimate; pick the type, and the variant for KIFS folds,
Kleinian presets and bicomplex slice axes; its settings show
in the family's Params form and are stored as the --param keys
that differ from the defaults, such as BulbPower=6; 'Settings
as text' edits them directly, and an enum takes its name
or number: KifsFold=Dodecahedron or 3) / Orbit (z0, z1, z2 ... of a point under a
fractal's own step: Mandelbulb, Mandelbox, Kifs, quaternion
Julia / Mandelbrot; drag its start point; a ring marks where
it escapes). Drag a handle to move it (Shift snaps, Alt
keeps one axis); left-drag on empty space orbits; Delete
removes.

Transform: 1 a preset (Identity, Rotate about x / y / z,
Scale, Shear, Reflect, KIFS fold, Custom), 2 one slider (theta,
s or k) with its formula, 3 Play t. Columns are colour-coded
'i goes to' (orange), 'j goes to' (sky blue), 'k goes to'
(bluish green); typing in a cell makes it Custom. Rotations are
the basic R_x, R_y, R_z; Reflect is I - 2NN^T with N = (sin
theta, 0, cos theta); KIFS fold is s times the Sierpinski fold.
Map: the 3x3 matrix (columns = where i, j and k land), t from
identity (0) to M (1), Play / Loop, Linear or Polar frames
(polar keeps a rotation rigid), det (the unit cube's image),
eigenvectors and lengths. The grid-of-space look follows
3Blue1Brown's Essence of linear algebra (Grant Sanderson).

Camera: orbit with left-drag on empty space or right-drag,
wheel to zoom, the view cube (Front / Side / Top / Iso), Frame
selection (F), Reset view for the default orbit.

While you orbit or drag on High, Ultra or Extreme, frames render
without anti-aliasing so the view keeps up; the anti-aliased
frame follows when you stop (#1760).

Export: Export mesh... saves the visible surfaces, as the view
shows them, as .glb / .gltf (colours) or .stl (for printing).

```text
Scattering paths (#1996): whole 3D paths, traced by the family's
own code, so each ends in the fate its fractal shows there:
  geodesic NAME A B [KEY=VALUE ...]           a light ray round the
      black holes (Black Hole Shadow, image-plane point (A, B)); the
      holes are drawn as wire spheres of radius m
  orbit3 NAME spinbinary A B [KEY=VALUE ...]  the binary's relative
      orbit for spin angles (A, B), its plane precessing
  orbit3 NAME mixmaster A B [KEY=VALUE ...]   the universe point in
      (beta+, beta-, Omega), bouncing between the potential walls
KEY=VALUE are that family's --param keys (e.g. BlackHoleSeparation=1).
From a Black Hole Shadow, Spinning Binary or Mixmaster view, point
at a pixel and press J: Math Plane 3D opens with that pixel's path
(press J again on the family to add more). Settings a statement
cannot carry (a custom hole list, a user lens) are left out and the
status bar names them.
```

```text
User systems (#2166):
  orbit3 NAME user "SYSTEM" A B [PARAM= tmax= tol= maxstep= h0=
                                 budget= plot=U,V,W]
a User System launch, its whole text in the quotes (as Math
Plane's trajectory NAME user): A B in its launch pair, drawn in
three state variables or t. Default axes: the launch pair, then the
next state variable, or t for a system of two (the launch's path
against time).
```

Batch: every setting is a --param (MathPlane3DScene=@file keeps
the quotes from cmd / PowerShell); --math-plane-3d-mesh PATH
also writes the mesh. Sources: Docs/Resources-Bibliography.md.

On the render window (#2472): while Math Studio is open with the
render in its own window, the same tools lie on that picture, and
Esc there is the Select tool too. They go back above the tabs when
the picture is too small for them, in Mini, Toy, Span, Terminal and
side-by-side mode, and with the native window (FF_RENDER_SURFACE).
No picture, poster or video contains them.

## See also

- [MathPlane3D Guide](../../../User/MathPlane3D-Guide.md)
