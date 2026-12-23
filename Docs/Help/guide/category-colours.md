---
id: guide/category-colours
title: Category colours and legend
aliases: [Category legend, CategoryColors, CategoryShade, PrimeBandColors, PeriodColors, root colours, gate colours, fate colours]
category: guide/colour
contexts: [params.categories]
related: [Technical/Physics-DSL-DesignPlan.md]
types: [Newton, Nova, Halley, Secant, ChaoticBilliard, BilliardRays, MirrorSpheres, BlackHoleShadow, HenonHeilesBasins, ThreeBodyBasins, SpinningBinaryBasins, MixmasterBasins, MagnetisedBlackHole, BlackHoleRingOrbits, UserPotentialBasins, UserHamiltonianBasins]
---

# Category colours and legend

Some fractals sort their pixels into categories: which root a point
converges to, which gate a ray leaves by, which fate a launch meets. For
those the **Categories** section under the fractal's Params lists every
category of the frame on screen, with its colour, its name and its share of
the frame.

**Change a colour:** click the swatch, then pick from the colour-blind-safe
palette or type `#RRGGBB` and press Enter. **Default** in the same box puts
that category back. A changed colour has a yellow edge.

**Shading** (`CategoryShade`): how much darker later outcomes are drawn.
1 is the family's usual look, 0 draws every category as one flat colour.

**Shared palette** gives every listed category a colour from the palette the
user systems use. **Reset colours** goes back to the defaults and full
shading.

## What is listed

| Fractal or theme | Categories | Key |
|---|---|---|
| Newton, Halley, Secant | roots | `CategoryColors` |
| Nova | sectors around the root | `CategoryColors` |
| Chaotic Billiard | gates | `CategoryColors` |
| Billiard Rays | gates, counted in rays, not pixels | `CategoryColors` |
| Wada Mirror Spheres (Basins) | openings | `CategoryColors` |
| Black Hole Shadows | holes, then escaped rays | `CategoryColors` |
| Hénon-Heiles Basins | exits | `CategoryColors` |
| Three-Body, Spinning Binaries, Mixmaster, Magnetised Black Hole, Black Hole and Ring (Fates) | fates | `CategoryColors` |
| User Potential, User Hamiltonian | exits | `CategoryColors` |
| Prime-band themes, on Mandelbrot and the escape-time types | prime classes | `PrimeBandColors` |
| Cycle Period theme, on Mandelbrot | periods 1, 2, 3, … | `PeriodColors` |

User systems have their own legend, *Outcomes*
([Physics Lab - Outcomes](../authoring/physics-lab/outcomes.md)).

## Good to know

- A colour set here also wins over a Billiard, Categorical or Newton theme,
  for that category only.
- The shares add up to 100 %. Pixels that are not a launch (outside the
  allowed region) are not counted.
- The colours belong to the region and to its kind of category. Root colours
  do not turn up on the gates of the next fractal.
- Nova without a Newton theme draws its sectors through the palette. The
  swatches are then labels until you set a colour.
- A colour for *escaped* on Black Hole Shadows replaces the delay palette
  with a flat sky. A picked sky (checker, stars, environment) stays.
- The Cycle Period theme can find hundreds of periods. The legend lists the
  twelve most common and sums up the rest.
- Mirror Spheres in Photo mode has its own opening colours.

## Batch

The keys are comma-separated colours in category order. An empty entry keeps
that category's default. `PrimeBandColors` is class A, class B, special.

```text
--fractal Newton --param CategoryColors=#4881F2,,#F28518
--param CategoryShade=0
--param PrimeBandColors=#E0F285,#4881F2
--param PeriodColors=#4881F2,#F28518,#8C4D81
```

The Command panel writes them when they are set.
