---
id: library/3d-4d/mandelbulb
title: Mandelbulb
aliases: [MathMandelbulbText, Mandelbulb]
category: library/3d-4d
contexts: [type.Mandelbulb]
related: []
types: [Mandelbulb]
order: 1
---

# Mandelbulb

## The Mandelbulb

Daniel White & Paul Nylander (2007–2009). A 3D analogue of the
Mandelbrot set using the "triplex" power formula:

```text
        for v = (x, y, z) in ℝ³:
          r     = |v|
          θ     = arctan2(√(x² + y²), z)        (polar angle)
          φ     = arctan2(y, x)                 (azimuth)

          v^p   = r^p · ( sin(p·θ)·cos(p·φ),
                          sin(p·θ)·sin(p·φ),
                          cos(p·θ) )

          vₙ₊₁ = vₙ^p + c                       (c = pixel ray)
```

Power p = 8 is the classic Mandelbulb; other powers give
different bulb shapes.

## Rendering

Mandelbulb is rendered via DISTANCE ESTIMATION + RAYMARCHING:

```text
  1. For each pixel cast a ray from the camera.
  2. At each ray position v, iterate the triplex formula and
     track an analytic running derivative dr.
  3. Distance estimate:
       DE(v) ≈ 0.5 · log(r) · r / dr
  4. Step the ray forward by DE(v) until DE < ε (hit) or
     ray exits bounding sphere (miss).
  5. Estimate the surface normal by central differences of DE
     and shade with a directional light.
```

## Parameters

```text
  BulbPower           : double  Triplex power p. Default 8.
  BulbIterations      : int     DE inner iters. Default 8.
  BulbMaxSteps        : int     Raymarch step cap. Default 96.
  BulbEpsilon         : double  Hit threshold. Default 0.0015.
  MarchRelaxation     : double  Over-relaxed sphere tracing ω, shared by
                                the DE raymarchers (not User Bulb,
                                Coquaternion or Kleinian). 1 = plain
                                march (default);
                                1.3–1.6 = fewer steps, same surface,
                                5–35% faster; gradient themes (which
                                colour by step count) shift hue.
                                --param key.
  BulbCameraDistance  : double  Camera-origin distance. Default 3.
  BulbCameraTheta/Phi : double  Camera spherical angles.
  BulbLightTheta/Phi  : double  Light spherical angles.
```

## Sources

The works this page draws on are credited in the bibliography:

- [Fractal geometry and complex dynamics](../../../Resources-Bibliography.md#fractal-geometry-and-complex-dynamics)
- [Specific fractal families](../../../Resources-Bibliography.md#specific-fractal-families)
