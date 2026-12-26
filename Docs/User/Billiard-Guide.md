---
# Help.Topic keys that open this guide (#2093, contexts: key or key#section)
contexts: [form.billiard-rays]
---

# Chaotic Billiards and Billiard Rays

Fracturing Fog has two ways to look at the same thing: rays of light bouncing between mirrored disks until
they escape.

- **Chaotic Billiard (Scatter)** maps *where rays start*. Every pixel is one ray; its colour says which gap it
  finally leaves through. Zoom in on a boundary between colours and it never gets simpler: that is the
  fractal.
- **Billiard Rays (Ray Density)** looks down on the disks *in real space* and draws the rays themselves:
  thousands of them, their paths, where they cross each other, and where neighbouring rays part company.

Both use the same mirrors, so a layout you build in one shows up in the other. Background and sources: the
R&D notes ([Theoretical Fractal R&D §2.5](../Technical/Theoretical-Fractal-RnD.md)) and the bibliography.

---

## 1. The mirrors (both types)

In the fractal parameters panel:

| Setting | What it does |
|---|---|
| **Geometry** | `ThreeDisk` (the classic scatterer), `Ring` (disks evenly on a circle), `NDisk` (a seeded random field), `Custom` (your own layout, see §2), `Polygon` (disks on a triangle, square, hexagon, octagon ...), `SquareLattice` / `HexLattice` (a patch of a square or hexagonal grid, the Lorentz gas). |
| **Disk count / radius / separation / seed** | Size and spacing of the generated layouts, up to 256 disks (more disks trace slower). A yellow note appears when neighbours touch, which closes the gaps. |
| **Sides** (Polygon) | 3 to 12. One disk goes on each corner and the rest are spread evenly along the edges, so changing the disk count re-arranges them. With fewer disks than corners they sit on some corners only, and a note says so. **Separation** is the corner radius. |
| **Fill** (Polygon) | Also fills the inside with disks on a grid at the edge spacing: a square grid for 4 and 8 sides, a triangular one otherwise. For the triangle, square and hexagon the edge disks are grid points too, so the whole shape is one even patch; on the other shapes a thin gap is left along the edges. The disk count still sets the perimeter. A note says when the fill would pass 256 disks; the ones nearest the edges are then left out. The exit gates stay the gaps between the edge disks. |
| **Lattices** | The disk count takes the grid points nearest the centre, so the patch grows ring by ring (complete rings at 5, 9, 13, 21 ... on the square grid and 7, 19, 37, 61 ... on the hexagonal one). **Separation** is the grid spacing and **Rotation** turns the grid. A lattice has no ring of gaps, so `ExitGap` uses compass sectors. |
| **Max bounces** | A ray still inside after this many reflections counts as *trapped*. |
| **Gate mode / count** | `ExitGap`: the gates are the gaps between disks. `Sector`: equal compass sectors. |

## 2. The Ray paths window

**Ray paths...** in the panel (or Control Center → Windows → **Ray Paths**) opens a small window showing the disks
from above.

- In **Chaotic Billiard**, hover the render to see that pixel's ray; **Ctrl+click** pins up to four rays, so
  you can compare neighbours on either side of a colour boundary.
- In **Billiard Rays** (#1523), hover the render to see the rays that pass through that pixel. The text gives how many
  there are and which gates they leave through. The window draws up to 24 of them, spread evenly over the sweep, with
  a ring on the pixel, and lists six: launch, gate and bounces. **Ctrl+click** pins the set, up to four sets. A pinned
  set keeps its rays while you pan and zoom; if you change the mirrors, the same launches are traced again. All rays of
  the sweep that **Min bounces** and **Sweep progress** let through are found, also those that `Escaped` or `Crossings`
  does not draw. With **Relief 3D** on, the look-up is off.
- In either type, **edit the layout**:
  - **drag** a disk to move it;
  - **mouse wheel** over a disk resizes it;
  - **double-click** empty space adds a disk;
  - **right-click** a disk removes it.

  The first edit switches the geometry to `Custom`. The window updates as you drag, and the render follows when
  you let go. Disks always keep a small gap between them.

  More editing help (#1528), in the window and under the diagram on the panel's **Table** page:
  - **Undo** and **Redo** step through moves, resizes, added, removed and typed disks. After a click on the drawing
    **Ctrl+Z** and **Ctrl+Y** do the same. Undoing the first edit brings the old geometry back. The window and the
    panel share one history. If you pick another geometry or load a region, the earlier steps no longer apply.
  - **Snap to grid** puts dragged and added disks on multiples of the grid step (0.01 to 1 world units, set on the
    panel). The grid is drawn when its lines are not too dense. A point too close to another disk is skipped.
  - **Disk positions** on the panel is a table of each disk's x, y and radius for exact layouts. Press Enter or leave
    the box to apply. Values that break a rule (radius 0.05 to 1.5, inside 10 units, a gap to every other disk) stay in
    the box with the reason, and the layout does not change until the whole row fits.

The window is never part of a render or an export.

## 3. Billiard Rays

### Sweeps: how the rays come in

| Sweep | Rays |
|---|---|
| `BSweep` (default) | Parallel beams with the offset swept across the circle. **Beams** sets how many directions, spaced evenly from **Angle**. |
| `AngleSweep` | An emitter going round the circle, aiming inward within **Spread**. |
| `PointSource` | A fan from (**Source X**, **Source Y**) over **Spread**, centred on **Angle**. |
| `RandomFarField`, `PhaseSpace` | Random rays from outside, or random rays leaving disk 0 (**Ray seed**). |

**Angle**, **Spread** and **Source X / Y** show and keep up to 10 decimals; type them in. The tracer works
in doubles, so digits past about 15 significant figures change nothing (the command line accepts the full
value too). **Rays** is the total count. **Min bounces** hides rays with fewer reflections (2 hides straight misses and
single glances). **Sweep progress** draws only the first part of the sweep. Animate it from 0 to 1 to watch the
rays arrive in order.

For a video of the rays arriving no animation is needed: pick **Sweep** as the motion in Video Zoom or in a video
slideshow, or use `--mode video --video-motion sweep` in batch (#1524). Live, this is one render shown in parts
over the video's length. If the video starts empty for a while, the first part of the sweep misses the mirrors or
is hidden by **Min bounces**: narrow **Spread** or lower **Min bounces**. Batch renders each frame on its own, so many rays and many frames take time.

### What to draw

| Draw | Picture |
|---|---|
| `Paths` | How much ray path crosses each pixel (log scale). **Colour by** picks the hue: the theme gradient, the **Gate** each ray leaves through, or a per-ray value (bounces, path length, entry / exit angle, gates between entry and exit, self-crossing). |
| `Crossings` / `Both` | Points where a ray crosses one of the rays fired just before it (**Crossing window**). **Crossing colour**: count, bounce difference (`DeltaN`), angle, or path length from entry / to exit. `Both` draws them over the paths. |
| `Divergence` / `DivergenceOverPaths` | Where each ray parts from the ray launched next to it. With **Divergence colour** = `GateChange` the lines are the boundary between exit basins, in real space. Random sweeps have no neighbours. |
| `Escaped` | Rays that leave without crossing any earlier ray in the window are drawn (**Escaped colour**); the rest show only their crossings. The status bar counts escaped / crossing / trapped rays. Few rays escape a mirror array: a reflected ray nearly always crosses its neighbour's incoming path. |

**Counts as crossing** (#1522) sets which crossings stop a ray from counting as escaped. It changes the classes
only: every crossing is still drawn.

| Counts as crossing | Effect |
|---|---|
| `All` (default) | Every crossing counts. Rays that hit a mirror side by side cross just off its surface, one going in and one coming out, so almost none escape: 1 of 1,705 in the default view. |
| `AwayFromMirrors` | Crossings close to a mirror do not count. **Mirror distance** is in radii of that mirror (default 0.3). The closer the rays are packed, the closer to the mirror these crossings lie, so more rays or a larger distance let more escape. |
| `NonAdjacentLegs` | A crossing does not count when one ray is on its way to a mirror and the other on its way from the same mirror, however far from the mirror they meet. |

To see it, set **Draw** = `Escaped`, **Counts as crossing** = `NonAdjacentLegs` and **Escaped colour** = `GateDistance`.
In batch: `--param BilliardRaysMode=5 --param BilliardRaysEscapeRule=2` (0 = All, 1 = AwayFromMirrors with
`BilliardRaysEscapeDistance`, 2 = NonAdjacentLegs).

Crossings, divergence and the colour values can also drive **Relief 3D** as height.

**Raise disks in Relief 3D** (#1532) makes the mirrors solid shapes standing in the rays. **Disk shape** is `Dome`
(a half sphere), `Cylinder` (flat top, straight walls) or `Rounded` (flat top, rounded rim). **Disk height** is a
multiple of the highest ray terrain (default 3), so a larger value leaves the rays lower beside the disks. The
relief's **Height scale** sets the size of the whole scene: lower it when the mirrors are small, or the domes stand
up like fingers. The **Linear** height curve keeps a dome's true shape; `Log` and `Sqrt` flatten its top.

- The mirrors keep their dark grey, so give the scene a strong light in **Lighting & FX**.
- Relief 3D has one material for the whole surface: shiny mirrors mean a shiny floor. Reflections show the terrain,
  not light bouncing between the mirrors.
- Straight walls (`Cylinder`) look rougher than the other two shapes.
- In batch: `--param BilliardRaysDiskRelief=true --param BilliardRaysDiskProfile=0 --relief-raymarch` (0 = Dome,
  1 = Cylinder, 2 = Rounded).

A ColorGen theme can mix all of these: density, mean bounces, dominant gate, crossings and more are the
`ray…` inputs of [ColorGen §2.3](ColorGen-UserGuide.md#23-inputs-read-only-built-ins). It takes the place of **Colour by**.

**Speed.** Most of the time goes into drawing the paths. 200 000 rays at 1920x1080 take about 0.3 s (release
build). Large crossing windows cost more because the number of crossings grows fast. While you drag, a fast
low-resolution preview stands in.

### Presets

Open the regions list and pick one:

- **Billiard Rays - Three-Disk Gate Flow:** three beams, every ray in its exit gap's colour.
- **Billiard Rays - Ring Crossings:** six mirrors, rays from all round, crossings coloured by bounce
  difference, with relief.
- **Billiard Rays - Custom Five-Disk Divergence:** an irregular layout with the exit-basin boundary drawn over
  the paths. Edit it in Ray paths.
- **Billiard Rays - Hexagonal Lorentz Gas:** 61 mirrors on a hexagonal grid, one beam from the left, rays
  coloured by their bounce count.

## 4. Batch rendering

Everything above renders headless. A preset:

```bash
FracturingFog.exe --batch --region "Billiard Rays - Three-Disk Gate Flow" --width 1920 --height 1080 --out gate-flow.png
```

Any setting, through `--param` (the same names the regions store):

```bash
FracturingFog.exe --batch --fractal BilliardRays --x 0 --y 0 --zoom 0.525 --width 1920 --height 1080 --param BilliardRaysCount=200000 --param BilliardRaysAngleCount=3 --param BilliardRaysAngle=90 --param BilliardRaysColorSource=1 --out three-beams.png
```

A custom layout (`x,y,r` per disk, separated by `;`):

```bash
FracturingFog.exe --batch --fractal BilliardRays --x 0 --y 0 --zoom 0.525 --width 1600 --height 1200 --param BilliardGeometry=3 --param "BilliardCustomDisks=0,1.1,0.55;1.05,0.2,0.5;0.55,-1,0.6;-0.75,-0.85,0.45;-1.1,0.35,0.5" --param BilliardRaysMode=4 --param BilliardRaysDivergenceValue=1 --out custom.png
```

A filled hexagon (`BilliardGeometry` 4 = Polygon, 5 = SquareLattice, 6 = HexLattice):

```bash
FracturingFog.exe --batch --fractal BilliardRays --x 0 --y 0 --zoom 0.30625 --width 1600 --height 1200 --param BilliardGeometry=4 --param BilliardPolygonSides=6 --param BilliardDiskCount=24 --param BilliardDiskRadius=0.15 --param BilliardSeparation=2 --param BilliardPolygonFill=true --out filled-hexagon.png
```

Enum settings take their number in the order the panel lists them, for example `BilliardRaysMode` 0 = Paths,
1 = Crossings, 2 = Both, 3 = Divergence, 4 = DivergenceOverPaths, 5 = Escaped. The Control Center **Command**
builder writes the full command for whatever is on screen.
