---
# Help.Topic keys that open this guide (#2093, contexts: key or key#section)
contexts: [form.relief-3d]
---

# Relief 3D — User Guide & Reference

Relief 3D turns a flat 2D fractal into terrain. It reads the fractal's own data
(how fast each point escapes, how many iterations it took, how dense the orbit is)
as a **height field**, then lights that height as raised relief — or renders it as
a full 3D landscape you can orbit, fog, and export as a printable mesh.

Two modes, from cheapest to richest:

1. **Screen-space relief** — embosses the flat image and drapes horizon cast
   shadows over it. Fast, keeps the exact framing of the 2D view.
2. **Oblique 3D raymarch** — a true 3D render of the height field from a tilted
   camera: real perspective, a silhouette against the sky, volumetric fog and
   god-rays, and mesh export.

For ready-made settings, see the companion
[Relief 3D Cookbook](Relief3D-Cookbook.md).

> Companion pages: [User Index](_Index.md) · [Relief 3D Cookbook](Relief3D-Cookbook.md) · [Volumetric Lighting Guide](Volumetric-Lighting-Guide.md) · [Heightfield Relief Spike (Technical)](../Technical/Heightfield-Relief-Spike.md)

> [!NOTE]
> **Fastest path to a 3D-looking fractal:** open Relief 3D, tick **Enable raised
> relief + cast shadows**, and lower the **Light elevation** to ~25° for long
> dramatic shadows. That's screen-space relief. For a true orbitable landscape,
> also tick **Oblique 3D raymarch**.

---

## 1. Where the controls live

Relief 3D has its own standalone panel:

- **Control Center → Look → "Open Relief 3D…"** — opens the panel. It's
  independent of Fractal Params and stays open when you close Params.
- **Fractal Params → "Open Relief 3D…"** — the same panel, shown whenever the
  current fractal supports relief.

The panel is an **inspector** (#2061), like Lighting & FX: a section list grouped Surface · Height ·
3D View · Output · Export, a **Find a setting** box, and rows of label · slider ·
typeable number · **↺** reset (changed values in yellow; a yellow dot on their section). The main
toggles are the **section switches**: **Relief & light** = enable relief, **Camera** = Oblique 3D
raymarch, plus **Volumetric fog**, **Relight (post)** and **Isolate object**; a section's rows are
disabled while its switch is off. The light and camera directions have a **direction dial** (the
degree numbers stay typeable). **Quality & detail** has a **Draft / Preview / Final** ladder that sets
anti-alias, far detail, hi-res field, bicubic sampling and settle together ("Custom" once you change
one). **Denoise & temporal** points to Intel OIDN (Lighting & FX ▸ Denoise); the bilateral passes and
their σ values are the legacy denoiser. Every setting is listed; there is no Basic / Advanced filter
any more (#2115). The top bar's **Open Lighting & FX** button is
enabled once the **Camera** switch (Oblique 3D raymarch) is on; the footer counts the settings changed
from default next to **Defaults** (click twice to reset) and **Close**. Below about 560 px wide (a
workspace panel) the panel switches to a compact layout by itself: one header row with `‹` [*Section ·
n / N* ▾] `›`, the section switch, **⌕** and **⋯** (reset section, reset all),
one-line rows with every setting listed, and **Open Lighting & FX** at the bottom.

The panel shares the **Lighting & FX** dialog (soft shadows, AO, PBR, IBL/HDRI,
reflections, volumetric fog). Its **"Open Lighting & FX…"** button opens it
without leaving Relief 3D.

### Which fractals support it

Relief 3D applies to **2D fractal families**, each with a natural height source:

| Family | Height comes from |
|---|---|
| Mandelbrot, Julia, Multibrot, Phoenix, Glynn, Spider, Burning Ship, Tricorn, Magnet 1 & 2, and the generated Mandelbrot Z²–Z⁵ / Tricorn / Burning Ship variants | **Escape potential** (smooth iteration count) |
| Newton, Nova, Halley (root-finding) | **Iteration count** to convergence |
| Buddhabrot family | **Orbit density** |
| Apollonian gasket | **Synthesised dome** (sphere-cap height per disc) |
| User Equation / DSL | **Escape potential** (smooth iteration count) |
| Physics families (Three-Body, Henon-Heiles, User Potential and others) | **Time** to the outcome, or the family's own [potential](#physical-height-2282) |

> User Equation relief renders a higher-resolution height twin like the
> escape-time families, so terrain stays crisp in small windows, and it shows a
> low-res 3D preview during pan/zoom (no flat→3D flash on settle). (A
> **Compile & Load** hot-loaded equation uses the display-resolution field and
> settles to 3D without the live preview, to stay consistent with its compiled
> colour.)

3D ray-marched fractals (Mandelbulb, Mandelbox, Quaternion, Kleinian, …) are
**already** 3D and don't use Relief 3D — they have their own camera and lighting.

---

## 2. How it works

The fractal's per-pixel value becomes a height `h(x, y)`. A **height curve**
shapes it first (see below), and a **height scale** exaggerates it. From there:

- **Screen-space relief** shades that height with a single light and marches
  along the light direction across the height field to drop **cast shadows** —
  all in the plane of the flat image. The result is blended over the themed color
  by **Relief strength**.
- **Oblique 3D raymarch** builds an actual 3D surface from the height field and
  sphere-traces it from a tilted camera. This gives true perspective, a
  silhouette edge, and access to the full shading pipeline (shadows, AO, PBR,
  IBL, and **volumetric fog / god-rays** — see
  [§6](#6-lighting--fx-shared-with-the-3d-pipeline)).

### The height curve

Raw fractal boundary data spikes hard — the escape count shoots up right at the
set edge. The **Height curve** tames that into terrain:

| Curve | Effect |
|---|---|
| **Log** (default) | Compresses the spikes into rolling terrain. Best general choice. |
| **Sqrt** | Gentler compression — more relief than Log, less spike than Linear. |
| **Linear** | Raw, un-tamed height. Spiky needles at the boundary; use for sci-fi/crystal looks. |

Batch: `--relief-height-curve log|sqrt|linear`. A [Physical height](#physical-height-2282) is curved about its own
reference level, in the hillshade as well as the raymarch.

---

## 3. Screen-space relief controls

Enabled by **"Enable raised relief + cast shadows."** Fast; keeps the 2D framing.

| Control | Range | Default | What it does |
|---|---|---|---|
| **Height scale** | 0 – 6 | — | Vertical exaggeration. Higher = deeper carving and longer shadows. |
| **Light azimuth** | 0 – 360° | — | Compass direction of the light. 0 = from the right, 90 = from the top. |
| **Light elevation** | 1 – 89° | — | Light height above the plane. **Lower = longer, more dramatic cast shadows.** |
| **Shadow strength** | 0 – 1 | — | How dark cast shadows go. 0 = no shadows; 1 = fully black. |
| **Relief strength** | 0 – 1 | — | Blend between relief lighting and the flat themed color. 1 = full relief. |

> [!NOTE]
> Screen-space relief reads best on **smooth, non-noisy themes** and when you're
> zoomed into filament structure. Busy rainbow palettes fight the shading.

---

## 4. Oblique 3D raymarch controls

Enabled by **"Oblique 3D raymarch (perspective + volumetric)."** Heavier than
screen-space relief, but a true 3D scene.

### Camera & quality

In the panel these rows are split across the **Camera**, **Quality & detail**, **Denoise & temporal**,
**Motion blur & DOF**, **Volumetric fog** and **Exposure & view** sections.

| Control | Range | What it does |
|---|---|---|
| **Camera azimuth** | −180 – 180° | Orbit the terrain around the up axis. 0 = straight on. |
| **Camera elevation** | 5 – 89° | Camera height. 90° ≈ top-down (looks flat); low = raking, dramatic silhouette. |
| **Camera FOV** | 15 – 100° | Vertical field of view. Wider = more perspective distortion. |
| **Frame-fill zoom** | 0.2 – 5 | How much of the window the terrain fills. 1.0 = auto-fit; >1 pulls in (edges may clip); <1 pulls back for margin. A Scene camera Dive can go further (up to 10 000); the slider then shows 5. |
| **Anti-alias (N×N)** | 1 – 4 | Supersampling: N×N rays/pixel averaged. 1 = fastest; 2–4 = smoother edges/silhouette at N² cost. |
| **Height curve** | Log / Sqrt / Linear | Tone curve on the height field (see [§2](#the-height-curve)). |
| **Edge fade** | 0 – 0.5 | Ramps the height to the base plane near the image edges, so structure running off-frame tapers out instead of forming streaky "arms". 0 = off. **Not** the same as the Lighting & FX panel's **Edge strength** — that is an unrelated screen-space silhouette-inking post-pass (colored strokes over edges), not a heightfield taper. |
| **Field floor (px)** | 480 – 2160 | Short-axis resolution the height field is computed at, independent of window size. Only active with **Hi-res height field**, and only when the window is smaller than this (with Real height and **Same height at any window size**, larger windows use it too). |
| **Far detail** | 0.15 – 1 | Distant-filament resolving power. On screen the raymarch keeps detail tall near the camera but lets it fall toward the floor with distance (the distance-cone fattens at low resolution); the poster keeps it tall throughout. **Drag left** to tighten the far cone so distant filaments stay tall on screen too — the poster look, live. Lower = more far detail **and** slower (more marching). 1 = off / byte-identical. |
| **Terrain smoothing (%)** | 0 – 5 | Real height only (default 2%). Smooths the terrain over this percentage of the view, so the thin needle walls an iteration-count field forms around the set become cliffs and mounds. Colour stays sharp. View-relative, so a small and a large window show the same shape. 0 = the raw, spiky field. Batch: `--relief-terrain-smoothing 0.02`. |
| **Same height at any window size** | on / off | Real height only (default on). Shapes the terrain on one fixed grid (the **Field floor**), so a small and a large window show the same heights; only the sharpness differs. Off shapes it at the window size, so the height shifts a little as you resize. Batch: `--relief-no-canonical-field` turns it off. |
| **Detail measured from** | Camera / Uniform | A ray counts as touching the surface within about one pixel's width at its distance, so the tolerance loosens with distance. **Camera** (default) measures it from the camera. **Uniform** measures it once at the nearest terrain and holds it, so far terrain resolves detail as finely as the near edge. Slower on far terrain. Combines with Far detail. Batch: `--relief-detail-anchor uniform`. |
| **Settle to full detail** | on / off | Best of both: render fast while you pan / zoom / orbit, then a moment after the view **stops**, auto re-render the relief at full far-detail (distant filaments resolve like the poster) — no fractal recompute. The next move drops back to fast. The extra render happens only while the view is idle, so interaction stays fluid. Off = the live view keeps whatever **Far detail** you set. |

> [!NOTE]
> On most windows the raymarch draws the relief as a shaded plate at full height: the fractal is shaded
> as terrain, but the surface stays flat. **Real height (experimental)** (Camera ▸ Advanced) traces the
> real surface instead, so small and large windows show the same shape. The real surface of an
> iteration-count field is spiky, so Real height smooths it by default (**Terrain smoothing**, 2%). It is
> still opt-in while it is being evaluated. With Real height, soft shadows and AO follow the real terrain
> (#1033): open ground is lit, ridges cast shadows, and a low light stretches them across the ground plane.
> The plate look keeps its established, mostly shadowed shading.

### Filament detail — raise the structure *relative to* the slab

**Height scale** is a single uniform multiplier: it scales the whole slab **and** the
filament texture on it together, so the fractal ridge never grows *relative* to the
slab it sits on. These knobs (in the **Filament detail** section; raymarch only) fix
that — the fractal outline grows and exaggerates while the base stays put:

| Control | Range | Default | What it does |
|---|---|---|---|
| **Detail exaggeration** | 1 – 6 | 1 (off) | Local high-pass (unsharp) on the height field: raises and sharpens the filament ridges **out of** the base slab, instead of scaling both together like Height scale. This is the main "make the structure taller and more distinct" knob. |
| **Feature size (px)** | 0 – 256 | 0 = auto | What counts as "slab" vs "detail" for the exaggeration — the blur radius of the base. Larger = a coarser base, so broader features get raised too. Auto ≈ 1.5% of the field. |
| **Height gamma** | 0.2 – 4 | 1 (off) | Top-end contrast on the height (`h^gamma`). Above 1 pushes the high filament band up away from the base (peak preserved); below 1 flattens it. |

> [!TIP]
> Keep the **Height curve** on **Log** (tames spikes) and reach for **Detail
> exaggeration** to bring the structure back up — you get terrain-like relief with
> filaments that still stand proud of the slab. Then **Height scale** sets the
> overall vertical size. Batch: `--relief-detail-gain`, `--relief-detail-radius`,
> `--relief-height-gamma`.

### Height consistency — keep the same height across views

By default the raymarch re-measures the field on every frame. The tallest point in
view is drawn at full height, and the ground level is re-picked each time. So the
same **Height scale** gives different heights on different views: pan one tall
needle into view and everything else flattens. The **Height consistency** section
(raymarch only) changes that:

| Control | What it does |
|---|---|
| **Height mode: Peak** | The default. The tallest point in view sets the scale, measured every frame. |
| **Height mode: Robust** | A high percentile (99.5%) sets full height, so lone needles no longer flatten the rest. Anything above it is softly capped just above full height (about 1.2×). A lock taken in Robust keeps that cap. |
| **Height mode: Fixed** | Uses the height stored by **Lock current height**. The same fractal detail keeps the same height across pans, zooms and window sizes. |
| **Lock current height** | Stores the reference and baseline the current frame is using, then switches to Fixed. The frame does not change; from then on the height stays put. |
| **Locked values** | Fixed mode shows the locked reference and baseline read-only. To make a locked view taller or flatter, use **Height scale**. |

> [!TIP]
> Frame a view you like, click **Lock current height**, then explore. Pans and small
> zooms keep the look. The values are in height-curve units, so after changing the
> **Height curve**, or zooming much deeper (the iteration counts climb), lock again.
> In Fixed mode a genuinely tall feature stays tall, so it can cover more of the
> view than it would in Peak. Batch: `--relief-height-mode peak|robust|fixed`,
> `--relief-height-ref`, `--relief-height-baseline`.

### Height from distance (#1029)

In **Height source**, **Distance** builds the relief from each point's distance to the set instead of its iteration
count. The set becomes a raised plateau (in the set's colour), and filaments become ridges that fall away with distance.
**Distance falloff** (default 2% of the view) sets how far they fall: small = narrow ridges, large = broad hills. It is
measured in view units, so it looks the same at any window size and zoom depth.

- **Best with Real height:** the plate look draws it as tall curtain walls.
- **Ground level:** the far-from-set ground sits at zero and the plateau at full height. There is no automatic ground level as with Smooth (#1041). If you locked a Distance view's height before this fix, lock it again.
- **Supported fractals:** Mandelbrot and the escape-time family. Others fall back to Smooth.
- **Very deep zooms:** past about 1e30 the distance estimate runs out of precision and it falls back to Smooth.
- **Batch:** `--relief-height-source distance --relief-distance-falloff 0.02`. `--relief-height-source` also takes
  `smooth|trap|blend|primeterrace`, with `--relief-height-blend`.

### Prime terraces (#1489)

**PrimeTerrace** builds terraces from the escape count n. The height is π(n), the number of primes up to n, so the
ground steps up by one at each prime escape count and each tread is as wide as the gap to the next prime. A **Terrace
ramp** (default 1 step) then tilts each tread up toward the set, following the same distance estimate as the Distance
source (its reach is **Distance falloff**). Where two parts of the set are equally near, the ramp changes direction,
which gives gem-like creases. The set itself is a plateau one ramp above the top tread.

- **To see the steps:** use **Real height** and lower **Terrain smoothing** (0 keeps the treads sharp; the default
  0.02 blurs them into slopes). Height curve and height mode change little.
- **Near the set** the treads get thinner than a pixel, so that zone reads as needle walls, like the Smooth source.
  The steps are clearest in the outer bands.
- **Ramp 0** gives a flat staircase. Larger ramps with a larger falloff tilt the outer treads too.
- **Supported fractals:** Mandelbrot and the escape-time family (they expose the integer escape count). Others fall
  back to Smooth.
- **Batch:** `--relief-height-source primeterrace --relief-terrace-ramp 1 --relief-distance-falloff 0.02`.

### Physical height (#2282)

The physics families have a height of their own. **Physical** in **Height from** uses it. Pick it with
**Physical field**; the line below says what it is in the current view, or why there is none (Relief 3D then uses the
Smooth height).

| Field | What the ground is |
|---|---|
| **Potential** | The energy a body at rest needs to be there. Hills are hard to reach, wells pull in, passes are the ways between them. |
| **Time** | The time, orbits or Newton iterations to the outcome. The basin boundaries become ridges. |

| Family | Potential | Time |
|---|---|---|
| Three-Body Basins | −Ω(x, y): L4 and L5 are the hilltops, L1 to L3 passes, the primaries wells | time to the fate, or Newton iterations |
| Henon-Heiles Basins | V(x, y): a bowl with three passes at 1/6; V(0, y) + py²/2 in the Section view | escape time |
| User Potential | your V(x, y); V(0, y) + py²/2 in the Section view | escape time |
| User Equation with a Newton Φ | your Φ(x, y) | Newton iterations |
| Magnetised Black Hole | U(R, z) in the Meridional view | time to the outcome |
| User System, User Hamiltonian, Spinning Binaries, Mixmaster Universe, Black Hole + Ring (Fates), Black Hole Shadows (Fate or Delay) | none | time, orbits or light delay |

- **Limits:** a potential runs to infinity at a mass or up a wall, so the ground and the full height are two values of
  the field. **Automatic limits** uses the family's own, or the range of the values in view for your own formulas.
  Switch it off to type them; they start at the limits of the frame on screen. Fixed limits keep a formula's terrain
  the same while you pan.
- **Height curve** works here too, but about the field's reference level (the top of the passes, the bottom of the
  bowl) instead of zero. Log and Sqrt show more of the depth of a well and still draw the passes in their true shape.
  Height is sign(u)·log(1 + |u|), Webber's two-sided logarithm (J. B. W. Webber 2013, *Meas. Sci. Technol.* 24,
  027001).
- **Upside down** turns wells into hills.
- **Best with Real height.** The potential is smooth, so it needs no smoothing; **Edge fade** at 0 keeps the slopes
  at the frame's edge.
- **Mesh export** builds the same terrain (section 8).
- **Batch:** `--relief-height-source physical --relief-physical-field potential|time`, with
  `--relief-physical-range MIN,MAX`, `--relief-physical-invert` and `--relief-height-curve log|sqrt|linear`.

### Toggles

| Toggle | What it does |
|---|---|
| **Hi-res height field** | Computes the field at **Field floor** resolution instead of the window size, so shrinking the window no longer turns terrain into a spiky needle-forest — every size matches the maximized look. Costs an extra field render below the floor; no effect at/above it. |
| **Orthographic camera** | Parallel projection — a clean relief-map look with no perspective stretch. |
| **Base ground plane** | Renders a floor so the fractal sits on the ground and cast shadows land on it, instead of a slab floating in the sky. |
| **Bicubic height sampling** | Catmull-Rom interpolation instead of bilinear — smoother terrain when zoomed in, at extra sample cost. |
| **Auto lighting defaults** | Fills sensible AO / soft-shadow / specular defaults for the 3D view **when those Lighting FX knobs are still zero.** Anything you set explicitly in Lighting & FX always wins. |

---

## 5a. Camera exposure (EV)

**Camera exposure (EV)** in the **Exposure & view** section exposes the relief image
the way a camera does — brighten (+) or darken (−) in **stops**, applied in linear
light. It's part of the camera, so it saves and animates with your view.

It's **separate from** the View transform's exposure (the **View exposure** row in the same
section / Post-FX HUD): the camera exposes the **scene**, then the output view
transform tonemaps the result. Use the camera EV to set the working brightness of a
shot; use the view transform + its exposure to grade the final look. 0 = unchanged.

Batch: `--camera-exposure EV` (−16..16; implies `--relief-raymarch`; distinct from
the global `--exposure`, which is the output-stage view-transform exposure).

---

## 5. Isolate object (standalone 3D cutout)

**"Isolate object (drop background → transparent)"** keeps only the fractal
structure as a standalone 3D object over a transparent background — it exports as
a cutout. Best paired with **Show sky backdrop OFF** (Lighting & FX) and **Base
ground plane OFF**.

Two independent cull methods (use either or both):

| Control | What it does |
|---|---|
| **Drop low-detail (keep filaments)** | Removes cells whose local height gradient is below a threshold — culls flat background and smooth plateaus, leaving the fine filaments. |
| **Drop amount** | Fraction of the flattest cells to remove (a quantile). Higher = drops more background. |
| **Drop colours** | Also culls cells whose themed color matches a listed color. |
| **Drop colours (hex)** | Comma-separated RGB/ARGB hex (e.g. `FF102030, 405060`). Use **Pick** to eyedrop a color from the screen. |
| **Colour tolerance** | How close a cell color must be to a drop color to be removed. Higher = a wider range goes. |

---

## 6. Lighting & FX (shared with the 3D pipeline)

In **oblique raymarch** mode, Relief 3D is a full member of the 3D shading
pipeline. Everything in the **Lighting & FX** dialog applies:

- Soft shadows, DE-cone + screen-space AO, PBR (roughness/metallic/specular),
  sub-surface, IBL / HDRI environment, one-bounce reflections, tone-map / bloom.
- **Volumetric fog and god-rays** — set **Fog density** + **Volume steps** in
  Lighting & FX and the terrain gets real light shafts and atmosphere, including
  shafts against the sky just above the ridge. See the
  [Volumetric Lighting Guide](Volumetric-Lighting-Guide.md) and
  [Cookbook](Volumetric-Lighting-Cookbook.md), but note relief needs
  **higher fog density** than a unit-scale 3D fractal and the fog is bounded to
  the terrain's height band — the relief-specific caveats are in the
  [Relief 3D Cookbook → god-rays recipe](Relief3D-Cookbook.md#6--foggy-valley-with-god-rays).

**Auto lighting defaults** (§4) is the quick way to a good-looking 3D view: it
seeds AO/shadow/spec only where you haven't set them.

---

## 7. GPU vs CPU relief

The oblique raymarch runs on the **GPU by default**, with shading-pipeline
parity for the surface (shadows, AO, PBR, IBL, reflections) and volumetric fog.

- **Toggle:** `Ctrl+Shift+G`, or **Control Center → Look → "GPU relief
  raymarch."**
- **Off** falls back to the **CPU sphere-trace** — the parity oracle used to
  verify the GPU output. The window title gains a **`[RELIEF GPU OFF]`** suffix
  so you always know which path rendered.
- The toggle is inert unless oblique raymarch mode is active.

> [!NOTE]
> **The two paths differ in the fog only.** The GPU path scatters fog from the
> **key light (Light 1) only** — Lights 2/3 still light the surface, but only
> Light 1 carves god-ray shafts and tints the haze (via **Anisotropy** and **Fog
> color**). The CPU path scatters all three lights and supports the palette-mapped
> fog (**Palette map**). For a single hero shaft the GPU path is exactly what you
> want; for multi-light colored haze or palette fog, turn GPU relief off.

Use the CPU path when you want the reference image, multi-light/palette fog, or
are debugging a GPU artifact; otherwise leave GPU on for speed.

**Batch (#1620).** `--batch` follows the same default: with a GPU device
(`--gpu auto` / `on`) the relief raymarch and froxel fog run on it, so a batch
frame matches the live view. `--relief-cpu` keeps the trace on the CPU (the live
`Ctrl+Shift+G` off; the Command builder emits it), and `--gpu off` does as well. A
stderr line says when the relief kernel opens. At 1080p on a GT 710 a relief frame
took 1.2 s on the CPU and 0.3 s on the GPU; 4K took 3.7 s and 1.0 s.

---

## 8. Mesh export (3D print / DCC)

The oblique 3D object exports as a **watertight mesh**:

- **OBJ** — with per-vertex color and smooth normals (for rendering / DCC apps).
- **STL** — binary (for slicers / 3D printing).

The mesh is built from the height chosen in **Height from** (#2390): smooth count, trap, blend, distance,
prime terraces or a physical field, and raised billiard disks. **Upside down** and typed limits count too.
It uses the frame at the size of the window, so a larger window gives the mesh more detail to work with.

Export honours the isolation cull and these knobs:

| Control | Range | What it does |
|---|---|---|
| **Height** | 0.02 – 0.6 | Relief (emboss) height of the mesh, independent of the on-screen 3D height. Lower = clean bas-relief from any angle; higher = dramatic but spikier side-on. |
| **Smoothing** | 0 – 1 | 0 = raw detail (spiky); 1 = heavy despike + merge dendrites into clean ridges. 0.5 is the tuned default. |
| **Detail (grid)** | 128 – 1536 | Grid resolution on the longer axis. Higher = finer detail **and** bigger file. |
| **File size cap (MB)** | 0 – 50 | When > 0, the grid is clamped so the estimate stays under this size. 0 = unlimited. |
| **Underside** | 0 – 1 | Contour the back with the same smoothed relief instead of a flat base. 0 = flat back; 1 = back bulges as deep as the top rises. |

The panel shows a live **Estimated size** as you tune. Click **"Export mesh
(OBJ / STL)…"** to save.

> [!NOTE]
> The mesh **Height** and **Smoothing** are separate from the on-screen relief —
> a scene tuned to look dramatic on screen (tall, spiky) often prints best with a
> lower mesh height and ~0.5 smoothing so it reads cleanly as a physical object.

---

## 8a. QR codes in Relief 3D

A fractal QR code can be built into the relief as raised blocks. See the
[Capture Guide, Extrude in Relief 3D](Capture-Guide.md#extrude-in-relief-3d) section. To
print a QR code, use **Export QR Mesh…** ([Capture Guide](Capture-Guide.md#3d-printable-tile-export-qr-mesh)),
not the relief mesh export: it keeps the module walls crisp.

## 9. Regions, slideshow, and animation

- **Saved per region.** Relief settings travel with a saved region, so a relief
  scene recalls exactly. Relief also carries through **slideshow cross-fades**.
- **Lock Relief 3D** (Control Center) — **off**: relief follows the region (on for
  relief regions, off for plain ones). **On**: relief stays as-is regardless of
  the region's saved setting — handy for auditioning relief across many regions.
- **Gamma** (Control Center, −100 … +100, default 0) is a post-FX brightness
  control that compounds with the theme's palette gamma — a quick way to lift or
  deepen relief contrast without touching the lighting.
- Animate camera azimuth (turntable), light angle, or fog over a Scene Engine
  timeline for video.
- **Camera pose (#2187).** A Scene shot's camera keys can also move the point
  the relief camera circles (**target x / y / z**: across, height, depth), roll
  it, change its lens, **Dive** at a constant zoom rate (past the slider's ×5) or
  **FlyThrough** over the terrain — see the Scene Engine guide's
  [Relief 3D shots](SceneEngine-UserGuide.md#relief-camera-pose). The pose is
  saved with a region; headless: `--relief-camera-target X,Y,Z` and
  `--relief-camera-roll DEG` (with `--relief-raymarch`).

---

## 10. Best-look and performance tips

- **Dedicated relief themes** — *Gold Relief*, *Marble Relief*, and *Neon Relief*
  are tuned for the height shading. Smooth, low-noise themes generally read best.
- **Long shadows** come from **low light elevation** (screen-space) or **low
  camera elevation** + a low-elevation Lighting FX key light (raymarch).
- **Tame the boundary** with the **Log** height curve; drop **Edge fade** in if
  panned structure grows streaky arms at the frame edge.
- **Shrinking the window makes needles?** Turn on **Hi-res height field** and set
  a **Field floor** (e.g. 1080) so small windows match the maximized look.
- **Field floor is a *quality* knob, not a height knob.** Use **Height scale** (and
  the **height curve**) to make filaments taller — not a low field floor, whose
  "height" is an undersampling artifact that won't survive the export.
- **Predicting the export.** A poster / wallpaper renders at far higher resolution
  (and often a wider aspect) than the window, so it shows more of the same field.
  Two aids:
  - **Poster preview — `Ctrl+Shift+P`.** Opens the **Poster** form (#2085), whose
    **⟳ Render preview** renders the current view through the exact export path at
    the poster's shape (up to 1600 px), with its framing mode. This is what the
    **Poster** will look like, so you see the extra detail the small window hides
    before you save. The form's dashed frame shows where your screen lands on the paper. (A *Wallpaper* spans all monitors, so it re-frames
    to that ultrawide shape — use the frame guide below to judge that crop.)
  - **Export frame guide — `Ctrl+Shift+F`.** Overlays the export (wallpaper /
    multi-monitor) aspect as a letterbox on the live view, so you compose inside the
    frame the export will actually use. (Composition guide — the export re-frames at
    its own aspect, it is not a pixel-exact crop.)
- **Performance:** oblique raymarch cost scales with resolution × Anti-alias²,
  plus the shading FX you enable. Tune at AA = 1, raise to 2–4 for the final
  frame. The GPU path is far faster for heavy scenes.

---

## 10a. Relight (post) — retune the lighting without re-tracing

The raymarch already resolves a **diffuse**, **specular** and **ambient-occlusion**
value at every surface pixel. **Relight (post)** in the Relief 3D dialog rebuilds
the image from those captured passes and the surface colour under your own gains,
so you can push the lighting look **without re-tracing the geometry** — the
compositor idea, built in:

- **Relight from lighting passes** — turn it on (needs the raymarch path).
- **Diffuse** / **Specular** gains — scale each lit layer (0 = drop it, >1 = boost).
- **AO** — how strongly ambient occlusion darkens the diffuse + ambient term.
- **Ambient** — a flat fill added to the shadows.

It recombines the **direct** lighting only — subsurface and reflections aren't part
of the relit result — and any fog still layers over the relit surface. Off (the
default) leaves the fully shaded beauty untouched.

Batch: `--relight` with `--relight-diffuse F` / `--relight-specular F` /
`--relight-ao F` / `--relight-ambient F` (each implies `--relief-raymarch`). Relight
forces the CPU relief trace (the lighting passes are captured on the CPU path).

**Relight a *saved* render (offline round-trip).** The live relight above retunes
the current scene; you can also relight a render you saved earlier, with no
re-trace. First export the lighting passes: render with `--relief-raymarch` and
`--aov-exr` (or the render-window **Export AOV EXR…** action) — the resulting
multi-layer `.exr` carries the albedo + diffuse/specular/AO layers. Then:

```
--batch --relight-from scene.exr --out relit.png \
        --relight-diffuse 1.4 --relight-ambient 0.1 --relight-specular 0.7
```

reads those passes back and recombines them under the same gains as the live
Relight (post), writing the relit image. No region, coordinate or size is needed
— the dimensions come from the EXR. The input must be an AOV EXR of a relief-
raymarch render (a plain beauty EXR has no albedo/diffuse layers to relight from).

---

## 11. Accessibility note

Relief reads through **light and shadow**, not hue — it's a strong choice if you
distinguish colors by hue with difficulty (e.g. red/green color vision
deficiency). Lean on **Height scale**, **light elevation** (shadow length), and
**Relief strength** for contrast. When adding colored fog or a themed palette,
prefer blue↔amber over red↔green, and use a yellow like `FFFFCC00` where you'd
reach for red.

---

## See also

- [Relief 3D Cookbook](Relief3D-Cookbook.md) — copy-paste recipes.
- [Volumetric Lighting Guide](Volumetric-Lighting-Guide.md) / [Cookbook](Volumetric-Lighting-Cookbook.md) — fog + god-rays on relief terrain.
- [Heightfield Relief Spike](../Technical/Heightfield-Relief-Spike.md) — the design/technical notes.
