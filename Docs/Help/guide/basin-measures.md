---
id: guide/basin-measures
title: Basin boundaries, entropy and dimension
aliases: [BasinEdge, BasinEdgeWidth, BasinShade, BasinWada, Wada marker, Basin entropy, BasinField, BasinWindow, Uncertainty exponent, Fractal basin boundary, Boundary dimension, basin-stats]
category: guide/colour
contexts: [params.basins]
related: [Technical/Physics-DSL-DesignPlan.md]
types: [Newton, Nova, Halley, Secant, ChaoticBilliard, MirrorSpheres, BlackHoleShadow, HenonHeilesBasins, ThreeBodyBasins, SpinningBinaryBasins, MixmasterBasins, MagnetisedBlackHole, BlackHoleRingOrbits, UserPotentialBasins, UserHamiltonianBasins, UserSystemBasins, UserEquation]
---

# Basin boundaries, entropy and dimension

When every pixel ends in one of a few outcomes (a root, a gate, a fate), the
boundary between them can be a plain curve or a fractal. On a fractal
boundary, knowing the start twice as precisely barely helps to predict the
outcome. **Basin boundaries**, under *Categories* in Params, measures that
for the frame on screen and can draw it. The User Equation form has the same
section below the Newton potential.

Open the section to get the figures. They update with every frame while it
is open.

## Drawing it

**Draw** replaces the outcome colours:

| Choice | What a pixel shows |
|---|---|
| Outcomes (off) | the usual picture |
| Basin entropy | how mixed the outcomes in the window round the pixel are |
| Uncertainty exponent | how slowly the boundary in the window clears up as you look closer |

Both use one fixed scale, whatever the theme, so pictures can be compared:
dark means no boundary, then blue, amber and white.

- In **basin entropy**, amber is ln 2, the most that two outcomes can give.
  Paler than amber means three or more outcomes meet there.
- In **uncertainty exponent**, blue is a smooth boundary. Amber to white is
  more and more fractal.

**Window** is the side of the square measured round each pixel, in pixels.
A small window is sharp but noisy, a large one is smooth but blurred.

## Drawing over the outcomes

With **Draw** on *Outcomes*, three settings add to the usual colours:

| Setting | What it does |
|---|---|
| Outline | darkens the line between two outcomes; 1 is near black |
| Line (px) | thickness of that line, on each side of the boundary |
| Shade mixed | darkens a pixel the more its window mixes outcomes; two in equal parts are darkest |
| Mark where 3 or more meet | paints a pixel white when its window holds three or more outcomes |

The last one shows **Wada** boundaries: there, every boundary point touches
all of the outcomes, however closely you look. White along the whole
boundary suggests it. It is not a proof, since one picture shows one size
only: zoom in and see whether the white stays. Undecided pixels never count
as a third outcome.

The outline needs room. Where strips are thinner than the line, all of it
turns dark; use a thinner line or a larger picture.

## The figures

| Figure | Meaning |
|---|---|
| S_b | basin entropy, the mean over all boxes of 5 x 5 pixels |
| S_bb | the same over the boxes that hold a boundary |
| alpha | uncertainty exponent: the share of uncertain pixel pairs grows as (distance) to the power alpha |
| D = 2 - alpha | dimension of the boundary: 1 is a smooth curve, towards 2 is a fractal that fills the plane |
| box-count D | the same dimension by counting boxes over the boundary pixels |
| boundary | share of the pixels that touch another outcome |
| undecided | share of the pixels that reached no outcome |

**S_bb above ln 2** (0.693) means the boundary is fractal. The test works
one way only. Below ln 2 the boundary may still be fractal, above all when
only two outcomes meet. Undecided pixels are left out of this test, because
a line of them along a smooth boundary looks like a third outcome.

## Read them with care

- The figures belong to this view, this size and this iteration count. The
  readout names the size and the range of distances it used.
- A home view holds large plain areas and coarse strips. Zoom in on a
  boundary for its own dimension.
- Two smooth boundaries a few pixels apart look rougher than one. A strip
  thinner than a pixel is not seen at all.
- Compare alpha with the box-count dimension. If they disagree by much,
  render larger.

## Good to know

- Billiard Rays has no section: its pixels are densities of rays.
- Black Hole and Ring has one in the Fates view, Wada Mirror Spheres in
  Basins mode.
- Widths and windows are in pixels of the picture. A poster is larger, so its
  lines look thinner; raise them to match.
- While any of these is drawn, anti-aliasing works on the whole frame, and a
  cluster does not split the frame into parts, because a pixel needs its
  neighbours.

## Batch

```text
--param BasinField=Entropy        (None, Entropy, Uncertainty)
--param BasinWindow=9             (3 to 51, odd)
--param BasinEdge=0.8 --param BasinEdgeWidth=2
--param BasinShade=0.5
--param BasinWada=true
--basin-stats basins.json         (image mode)
```

`--basin-stats` prints the figures and writes them as JSON with the view, the
size, the iterations and every distance measured. It renders the view once
more at the output size, one sample per pixel, so anti-aliasing and the drawn
field do not change the figures. For a physics type the file also has
`centreLaunch`: the Lyapunov exponents and drifts of the launch in the middle of
the view ([Chaos indicators](chaos-indicators.md)).

## Sources

Basin entropy and its ln 2 test: Daza, Wagemakers, Georgeot, Guéry-Odelin and
Sanjuán, *Basin entropy: a new tool to analyze uncertainty in dynamical
systems* (2016). Uncertainty exponent: Grebogi, McDonald, Ott and Yorke,
*Final state sensitivity: an obstruction to predictability* (1983). The
per-pixel fields use the same measures inside a moving window. Counting the
outcomes round a pixel to find Wada boundaries: Wagemakers, Daza and Sanjuán,
*How to detect Wada Basins* (2020). Full entries:
[Resources and Bibliography](../../Resources-Bibliography.md#frontier--theoretical-fractal-rd).
