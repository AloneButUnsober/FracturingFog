# Help pages

The in-app help text, one Markdown page per topic. These pages are the **one source** of the help the
app shows (#2091, part of the help uplift epic #2089): the Help Centre (F1, #2092) shows them,
`HelpTextBundle` renders them as plain text for older callers, and the documentation site builds them.

## Editing a page

- Edit the page here. `Abstractions/Help/HelpTextBundle.cs` only renders these pages; it holds no text.
- Every page starts with front matter that the help system reads:

```text
---
id: library/2d-escape-time/mandelbrot      path under Docs/Help, without .md
title: Mandelbrot                          also the page's "# Title" line
aliases: [MathMandelbrotText, Mandelbrot]  older names that still find the page
category: library/2d-escape-time           where the page sits in the help tree
contexts: [type.Mandelbrot]                Help.Topic keys that open it (#2093)
related: [User/MathPlane-Guide.md]         related docs, as paths under Docs/
types: [Mandelbrot]                        FractalType values the page covers
order: 1                                   place in its Help Centre group (#2092)
actions: [theme-editor]                    extra "In the app" buttons (#2092)
generated: system-info                     live text the Help Centre adds on open (#2092)
---
```

- `order`, `actions` and `generated` are optional. A page with `types` already offers "Switch to …"
  and "Open its Params" in the Help Centre; `actions` adds forms by key (`relief-3d`, `lighting-fx`,
  `theme-editor`, `colorgen-editor`, `scene-editor`, `regions`, `assets`, `control-center`,
  `ascii-fx`; see `HelpAppActions` in `Abstractions/Help/HelpCentre.cs`).
- `contexts` (#2093) lists the `Help.Topic` keys that open the page. Any doc under `Docs/` may
  carry it, in a small front-matter block of its own (the User guides do). `key#heading` opens a
  section (`form.animation-editor#the-animation-editor-2080`); a control may also name a section
  itself (`Help.Topic="form.relief-3d#shadows"`). `type.current` on a form means "the current
  fractal's page". Each key belongs to one doc, and every `Help.Topic` in the views must open a
  real page and section: `ContextHelp2093Tests` checks both, and its coverage report lists forms,
  sections and inputs that still have no topic.
- The Help Centre tree (#2092) places a page by its `category`; other docs are placed by the tables
  in `HelpNav`. A new guide that no table names shows under **Guides by task → More guides** until
  it is given a place, and `HelpCentre2092Tests` fails until then.
- Headings become anchors (`#historical-timeline`), the same slugs in the viewer and on the site.
- Aligned columns, formulas and code stay in ```` ```text ```` blocks so nothing re-flows them.
- Pages that state formulas or history link their sources in `Resources-Bibliography.md` (the
  **Sources** section at the end). A new source goes into the bibliography in the same change.

## Nothing historical or informational is removed

Help may be reorganised, reformatted and added to, but never cut. `_ledger.json` (beside this page)
lists every section the old C# help constants held, the `page#anchor` it moved to, and a hash of each
paragraph. `HelpPreservation2091Tests` fails when a heading or a paragraph goes missing. If text is
reworded on purpose, update that row's hashes and say why in its `note`.

`Tools/HelpMigration/` holds the one-shot script that made these pages and the ledger, for the record.
Don't re-run it: it would overwrite the pages.

## Pages

### About

- [About Fracturing Fog](about.md)
- [Hardware and system info](hardware.md)

### History

- [Benoit B. Mandelbrot](history/benoit-mandelbrot.md)

### Using the app

- [Navigation and features](guide/navigation-and-features.md)
- [Using Help](guide/help-centre.md)
- [Regions](guide/regions.md)
- [Solid blocks (faster basin pictures)](guide/solid-blocks.md)
- [Toolbar](guide/toolbar.md)
- [Toolbox on the picture](guide/toolbox.md)

### Capture

- [Poster](guide/poster.md)
- [Slideshow and Video Zoom](guide/slideshow-and-video.md)

### Colour

- [Basin boundaries, entropy and dimension](guide/basin-measures.md)
- [Chaos indicators (MEGNO, FLI, FTLE)](guide/chaos-indicators.md)
- [Reliability (run report and convergence check)](guide/reliability.md)
- [Path length (Lagrangian descriptors)](guide/lagrangian-descriptors.md)
- [Category colours and legend](guide/category-colours.md)
- [Theme Editor](guide/theme-editor.md)

### Audio

- [Fractured Waves (reactive audio)](guide/fractured-waves.md)

### Batch / CLI

- [Batch / CLI](guide/batch-cli.md)

### Client / Server

- [Client / Server walkthrough](guide/client-server.md)
- [Server Admin](guide/server-admin.md)

### Authoring

- [CalcGen](authoring/calcgen.md)
- [ColorGen](authoring/colorgen.md)
- [Physics Lab](authoring/physics-lab.md): sections [Params](authoring/physics-lab/params.md), [Launch](authoring/physics-lab/launch.md), [Outcomes](authoring/physics-lab/outcomes.md), [Colouring](authoring/physics-lab/colouring.md), [Integrator](authoring/physics-lab/integrator.md)

### Reference

- [Equation language](reference/equation-grammar.md)
- [System language](reference/system-language.md) (User System text; samples checked by a test)
- [Batch flags](reference/batch-flags.md) (generated from the flag catalog)

### Contributors

- [Architecture](reference/architecture.md)

### Fractal library: Overview

- [Overview](library/overview.md)

### Fractal library: 2D escape-time

- [Burning Ship](library/2d-escape-time/burning-ship.md)
- [Glynn](library/2d-escape-time/glynn.md)
- [Halley](library/2d-escape-time/halley.md)
- [Julia](library/2d-escape-time/julia.md)
- [Magnet 1](library/2d-escape-time/magnet-1.md)
- [Magnet 2](library/2d-escape-time/magnet-2.md)
- [Mandelbrot](library/2d-escape-time/mandelbrot.md)
- [Multibrot](library/2d-escape-time/multibrot.md)
- [Newton](library/2d-escape-time/newton.md)
- [Nova](library/2d-escape-time/nova.md)
- [Phoenix](library/2d-escape-time/phoenix.md)
- [Secant](library/2d-escape-time/secant.md)
- [Spider](library/2d-escape-time/spider.md)
- [Tricorn](library/2d-escape-time/tricorn.md)

### Fractal library: 3D + 4D

- [Amazing Octahedron](library/3d-4d/amazing-octahedron.md)
- [Bicomplex Mandelbrot](library/3d-4d/bicomplex-mandelbrot.md)
- [KIFS](library/3d-4d/kifs.md)
- [Kleinian](library/3d-4d/kleinian.md)
- [Mandelbox](library/3d-4d/mandelbox.md)
- [Mandelbulb](library/3d-4d/mandelbulb.md)
- [Quaternion Julia](library/3d-4d/quaternion-julia.md)
- [Quaternion Mandelbrot](library/3d-4d/quaternion-mandelbrot.md)
- [Wada Mirror Spheres](library/3d-4d/wada-mirror-spheres.md)

### Fractal library: Authoring

- [Sandbox](library/authoring/sandbox.md)
- [User Bulb 3D](library/authoring/user-bulb-3d.md)
- [User Equation](library/authoring/user-equation.md)

### Fractal library: Double slit

- [Path interference](library/double-slit/path-interference.md)
- [Slit Cascade](library/double-slit/slit-cascade.md)
- [Talbot Carpet](library/double-slit/talbot-carpet.md)

### Fractal library: Generated

- [Mandelbrot Z² (Generated)](library/generated/mandelbrot-z2-generated.md)

### Fractal library: Histogram

- [Buddhabrot](library/histogram/buddhabrot.md)
- [Logistic](library/histogram/logistic.md)

### Fractal library: Math Plane

- [Math Plane 3D](library/math-plane/math-plane-3d.md)
- [Math Plane](library/math-plane/math-plane.md)

### Fractal library: Procedural

- [Apollonian](library/procedural/apollonian.md)
- [Attractor](library/procedural/attractor.md)
- [DLA](library/procedural/dla.md)
- [Flame](library/procedural/flame.md)
- [IFS](library/procedural/ifs.md)
- [L-System](library/procedural/l-system.md)
- [Plasma](library/procedural/plasma.md)

### Fractal library: Scattering

- [Black Hole + Ring](library/scattering/black-hole-and-ring.md)
- [Black Hole Shadows](library/scattering/black-hole-shadows.md)
- [Cosmic Web](library/scattering/cosmic-web.md)
- [Henon-Heiles Basins](library/scattering/henon-heiles-basins.md)
- [Magnetised Black Hole](library/scattering/magnetised-black-hole.md)
- [Microlensing Map](library/scattering/microlensing-map.md)
- [Mixmaster Universe](library/scattering/mixmaster-universe.md)
- [Spinning Binaries](library/scattering/spinning-binaries.md)
- [Three-Body Basins](library/scattering/three-body-basins.md)
- [User Hamiltonian](library/scattering/user-hamiltonian.md)
- [User Potential](library/scattering/user-potential.md)
- [User System](library/scattering/user-system.md)
- [User System Volume](library/scattering/user-system-volume.md)
