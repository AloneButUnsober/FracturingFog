---
id: library/3d-4d/wada-mirror-spheres
title: Wada Mirror Spheres
aliases: [MathMirrorSpheresText, Wada Mirror Spheres]
category: library/3d-4d
contexts: [type.MirrorSpheres]
related: []
types: [MirrorSpheres]
order: 8
---

# Wada Mirror Spheres

## Wada Mirror Spheres

Four mirrored balls stacked like cannonballs (three on the bottom,
one on top), every pair touching. Sweet, Ott and Yorke built this
with Christmas-ornament-like mirror balls and photographed it for
Nature in 1999 (see the Bibliography).

The gaps between each three balls are openings into the small
'inner chamber' in the middle, four openings in all, one in each
face of the tetrahedron the ball centres form. Look in through
one of them and the light you see has bounced between the mirrors,
perhaps many times, after entering through one of the other
openings.

## What a pixel shows

Each pixel follows one ray backwards from the camera. It reflects
off the balls (angle in = angle out) until it leaves the chamber
through one of the four openings, and the pixel takes that
opening's colour.

The set of rays leaving through one opening is that opening's
basin. Basins are not neat regions. Near any boundary between
two colours you find all four colours, however far you zoom.
That is the Wada property, named after the Lakes of Wada (three
lakes sharing one boundary; Yoneyama 1917, credited to Takeo Wada).
It is why the escape route is unpredictable: a ray near a
boundary can leave through any of the four openings.

## Why the boundary is fractal

A ray that grazes a ball can go either way, so the pattern of the
whole view is repeated, squeezed, inside every reflection of every
ball. Each repetition holds smaller ones, without end. The
boundary's fractal dimension is about 1.6.

## Rendering

There is no distance estimator: a ray meets a sphere where a
quadratic has a root, so each bounce is exact. Rays stop when they
leave the chamber, since a ray that has left can never come back.
The bounce cap ends rays that are still bouncing (trapped, drawn
black). The boundary needs many bounces.

## Modes

```text
  Basins  Each pixel in its opening's colour, darkened by
          the light lost per bounce. Billiard themes and
          billiard ColorGen programs recolour it: gateId is
          the opening (0-3), gateCount is 4, bounceCount,
          maxBounces and pathLength as for the billiard.
  Photo   The photograph's setup. Each opening has a coloured
          board behind it, or is open to the Lighting & FX
          sky / HDRI. The opening the camera looks through is
          black (the dark room). Mirrors keep more light at
          grazing angles (Schlick's Fresnel term).
```

## Parameters

```text
  Ball radius     Fraction of the touching radius. 1 = the
                  touching stack; smaller opens the gaps and the
                  basins simplify.
  Max bounces     Reflections before a ray counts as trapped.
  Reflectance     Light kept per bounce (head-on, in Photo mode).
  Mute misses     Basins mode: rays that never enter the chamber
                  are drawn dark.
  Opening colours Photo mode: four entries, #RRGGBB or env.
  Room            Photo mode: what the balls' outer sides
                  reflect, env (the sky) or #RRGGBB.
  Orientation     CubeCorners (world up) or VertexUp (one ball
                  on top of the other three, as stacked in the
                  experiment; the camera orbits the vertical).
  Camera          Right-drag orbits, wheel dollies. The default
                  looks straight in through one opening; the ray
                  at the centre comes back out to you (you see
                  yourself).
```

## The 1999 photograph

The built-in region 'Wada Mirror Spheres - 1999 Photograph' sets
up the photo: the stack stood up with one ball on top, viewed
through an upper opening. Red and blue boards cover the other two
upper openings, and white light comes from below. The viewing
opening and the room are dark. Vermillion stands in for the red
board (colour-blind safe).

```text
On the command line every setting is a --param key, e.g.
  --param MirrorSpheresMode=1
  --param "MirrorSpheresOpeningColors=#D55E00,env,#F2F2F2,#000000"
and the camera is Cam3DFamily=MirrorSpheres with Cam3DDistance /
Cam3DTheta / Cam3DPhi.
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
- [Kunizô Yoneyama](../../../Resources-Bibliography.md#yoneyama-lakes-of-wada)
- [Paul Bourke](../../../Resources-Bibliography.md#bourke-wada)

Each opening's colour and its share of the frame: Params, *Categories* ([Category colours and legend](../../guide/category-colours.md)).

How fractal the boundaries are, as figures or as a picture: Params, *Basin boundaries* ([Basin boundaries, entropy and dimension](../../guide/basin-measures.md)).
