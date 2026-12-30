---
id: library/math-plane/math-plane
title: Math Plane
aliases: [MathPlaneText, Math Plane]
category: library/math-plane
contexts: [type.MathPlane]
related: [User/MathPlane-Guide.md]
types: [MathPlane]
order: 1
---

# Math Plane

## Math Plane

A Cartesian plane for the ideas behind the fractals: points,
vectors, curves, matrix and complex maps, orbits and cobwebs.
Not a computer-algebra system. Control Center -> This fractal
(with Math Plane as the type, or press Switch to Math Plane there).

Math Studio (#2087): Open Math Studio puts Math Plane in its own
window, the render docked beside a panel with the tabs Start,
Objects, Transform, Explore and Display. The render carries the
tool strip, the Axes / Grid / Labels / Fit scene pills and the
script strip; a dragged handle's value floats by the pointer.
Narrow: the tools and script strip move above the tabs; under
560 px the tabs become a < section > switcher. The scene text
is under ... -> Edit scene text. Keys: Esc = Select tool, Delete
removes, Ctrl+Z undoes the last open. After J sent a path from a
User System view, "← Back to Physics Lab" (or Alt+←) returns to
the system's view and opens the Physics Lab (#2256).

Scene text editor (#2220): one statement per line, with colours,
a list of what fits at the caret (Ctrl+Space), a yellow wavy line
under a mistake and its message below. Ctrl+Enter or leaving the
box applies the text. Format puts each statement on its own line;
{ } switches to a plain text box. A click on a row of Steps puts
the caret on that step. Drag the grey bar above the box for its
height, and the line beside the docked render for the panel's
width; a double-click on either brings the usual size back.

Start: Blank plane, Open my scene, Import..., and the demos
grouped by topic (Complex numbers, Orbits and periods, Cobwebs,
Linear maps, Animated scripts, Physics paths) with a preview,
Open and Open + play script. Opening keeps the old scene for
Undo. Built-ins never change; Save at the top keeps yours (a
demo's name gets " (mine)"). Manage my scenes: Save as, Rename,
Delete, Export... / Export all... (a .json file to share);
Import... adds a file's scenes (clashing names get a number,
nothing is overwritten; unreadable entries are skipped).

Tools: Select, Pan, Point, Vector (drag tail to tip), Segment,
Polyline (click vertices; double-click or Esc ends), Curve >,
Region. Shift snaps. Tools work at 0 s of a script only.

Objects: the list (drag the grip to reorder, eye shows / hides,
right-click to duplicate, label or delete) and the property
card: one number box per number (arrows step, drag the label to
scrub), a colour swatch, + / - Vertex, Limit the domain. The
expression field is checked as you type (Fix: offers the right
name), has insert chips and Examples, and switching the kind
keeps the text. Enter or leaving the box applies a good draft.

Transform: presets Identity, Rotate, Scale, Shear, Reflect,
Projection from one slider (typing a cell = Custom); drag i and
j on the mini plane. M's columns are where i and j land;
t from identity (0) to M (1), Play / Loop, Linear or Polar
interpolation, det (unit square's image), eigenvectors, lengths.
The grid-morph look follows 3Blue1Brown's Essence of linear
algebra (Grant Sanderson).

Complex map (Explore): z -> (1 - t) z + t f(z) for f in z and c
(presets z^2, z^2 + c, 1/z, exp z, i z); pick c on the small
Mandelbrot map (Pick on Mandelbrot...) or type it. Phase portrait colours each z by
arg f(z), after Elias Wegert's Visual Complex Functions; the
wheel uses Okabe-Ito colours (no red-green axis); Contours
steps where |f| crosses a power of 2. Probe: a small square and
its image, f'(z) as scale |f'| and turn arg f'.

Fractal bridge (Explore): a backdrop (Mandelbrot, Julia of c, Burning Ship
...), the orbit of 0 under z^2 + c with the escape circle and a
draggable c, and the cobweb of x -> f(x) (default x^2 + c).
Scattering backdrops (HenonHeiles, ThreeBody, MagnetisedBlackHole)
draw that family's basin map with its own settings, always in its
physical plane (Henon-Heiles Plane view, magnetised hole Meridional
view), so trajectories lie on the basins they belong to.

From a Henon-Heiles, three-body (Fates) or magnetised black hole
view, point at a launch and press J: Math Plane opens with that
launch's trajectory over the family's backdrop, in the same camera
(a section or kick launch frames the physical plane instead).
Press J again on the family to add more paths to the same scene.

```text
Trajectories (scene text): the path of one launch of a scattering
family, traced by that fractal's own code, so it ends where the
fractal's colour says (ring = launch, dot = end, label = fate).
  trajectory NAME henonheiles A B [tangential|radial|section|ANGLE]
                              [E= tmax= tol=]
  trajectory NAME threebody X Y [prograde|retrograde|radial|ANGLE]
                              [mu= C= crash= escape= tmax= tol=]
  trajectory NAME magbh A B [ANGLE|kick]
                              [b= E= l= branch=1|-1 escape= tmax= tol=]
A B are the family's launch coordinates: Henon-Heiles (x, y), or
(y, py) on x = 0 with section; three-body (x, y) in the rotating
frame; magnetised black hole (R, z) in the meridional plane, or
(rho0, E) with kick. ANGLE is degrees. Keys left out take the
family's defaults. The path is drawn in the physical plane: (x, y),
or (R, z) for the black hole. A position launch can be dragged and
moved by a script; draw NAME reveals the path as the particle moves.
Try the Path: demos (with the energy level V = E, the zero-velocity
curve 2 Omega = C, the saddles and L1-L5 as curves and points).
```

```text
User systems (#2166): the same for a User System, its whole text in
the quotes (\n is a line break, \\ a backslash, \q a quote; real
line breaks between the quotes work too):
  trajectory NAME user "SYSTEM" A B [PARAM= tmax= tol= maxstep=
                                     h0= budget= plot=U,V]
  flow NAME "SYSTEM" [PARAM= t= density=N]
A B is the launch point, in the system's launch pair. PARAM= sets
one of its first 8 params; others keep their declared values, and
settings left out take the User System defaults (a map takes only
tmax, its number of iterations). plot= draws two state variables
or t (default: the launch pair; a path drawn in another plane
cannot be dragged or moved). A map's iterations are drawn as dots.
flow draws streamlines of a system of two state variables in its
launch plane, each with an arrow the way the system moves: the
field at time t (default 0), about N lines across the view's short
side (4-60, default 20), spaced after Jobard & Lefer's evenly
spaced streamlines. The UserSystem backdrop draws the User System's
own basins; on a User System view, point at a launch and press J to
send its path there. draw NAME reveals a user path as it runs;
move NAME X Y moves its launch.
```

```text
Point clouds (#2268): the points of many launches of a User System,
brightness by how often a pixel is hit.
  cloud NAME "SYSTEM" A B [A2 B2] [launches= skip= every= tmax=
                density=off|linear|log|equal tint=none|fate|launch]
A B is one launch; with A2 B2 the launches (default 200) stand on a
grid over that box. A map draws every iteration; equations draw
their section every T samples, or one every=T. skip leaves out the
first points of each launch. Params and settings as for a user
trajectory; at most 10,000,000 points. Try the Cloud: demos.
```

View -> Math overlay draws the axes and the orbit of the pointer
(press O in the render window to pin the point under the pointer)
or a pinned point on Mandelbrot and Julia views. On 3D views
(Mandelbulb, Mandelbox, KIFS, quaternions) it draws the axes, the
bailout sphere and the orbit of the surface point under the
pointer under the fractal's own step, dashed where it is behind
the fractal. A pinned 3D point is drawn on exports, and on
--batch stills and --mode video frames (each with its own
camera) with --math-overlay-3d X,Y,Z[,STEPS].

```text
Scripts: step / with lines in the scene text make a timed sequence
(step model after Manim, the engine behind the 3Blue1Brown videos).
  step DURATION [ease none|in|out|inout] ACTION ...
  with [DURATION] [ease ...] ACTION ...   (runs alongside its step)
Actions: wait, show / hide NAME, move NAME X Y, draw NAME, t V,
matrix A B C D, c RE IM, orbit N, cobweb N, phase on|contours|off,
caption "TEXT", camera X Y [ZOOM]. The script strip plays,
scrubs and loops it (canvas editing at 0 s only); its Video
command makes --mode video --video-motion script. Try the
Script: demos.
```

Batch: every setting is a --param (MathPlaneScene=@file keeps the
quotes from cmd / PowerShell); --math-overlay RE,IM[,STEPS].
Sources: Docs/Resources-Bibliography.md.

On the render window (#2472): while Math Studio is open with the
render in its own window, the same tools lie on that picture, and
Esc there is the Select tool too. They go back above the tabs when
the picture is too small for them, in Mini, Toy, Span, Terminal and
side-by-side mode, and with the native window (FF_RENDER_SURFACE).
No picture, poster or video contains them.

## See also

- [MathPlane Guide](../../../User/MathPlane-Guide.md)
