# Point clouds of 3D fractals (#66)

Issue: #66 (Phase 4 spike). Probe: `--pointcloudprobe` ([Probes/README.md](../../Probes/README.md)), prototype in `Probes/PointCloud.cs`.
Sources: [Resources-Bibliography.md](../Resources-Bibliography.md#point-clouds), *Point clouds*.

**Question.** Can Fracturing Fog turn its fractals into point clouds, and what would that give that its mesh export does not?

**Answer: go, as an export.** Random lines through the object, with every crossing of the surface kept, give points spread evenly over the
surface of any fractal that has a distance estimate. At the same file size such a cloud lies about four times nearer to the true surface
of a rough fractal than the marching-cubes mesh. The method is known and needs about 60 lines. Slice 1 is filed as #2425.
A point renderer inside FF is not worth building.

The check of the method against known dimensions also found a bug: the Menger fold of the Kifs family is not the Menger sponge (#2424, §6).

## 1. Method

1. Take a ball around the object. Draw random lines through it: direction uniform, foot uniform in the disc across the direction.
2. Walk along each line with the distance estimate. Outside, advance by 0.8 of the estimate. Inside, the estimate says nothing, so advance
   by a fixed part of the detail eps.
3. Where the sign of (estimate - eps) changes, bisect and keep the point with its normal. Both directions of crossing count.

By the Cauchy-Crofton formula the points are uniform by area whatever the shape, and the mean number of crossings per line gives the area:
S = mean x (area of the ball's surface) / 2. Palais, Palais and Karcher build point clouds on this formula; Ling, Madan, Sharp and
Jacobson (2025) do it for implicit surfaces with sphere tracing. FF adds only its own estimators and the fixed step inside.

## 2. Is it right?

| shape | measured | exact |
|---|---|---|
| sphere, area | 12.603 | 12.592 |
| torus, area | 15.842 | 15.831 |
| evenness in 20 bands of equal area, chi-square (19 expected) | 17.1 and 21.7 | |
| Menger sponge, dimension | 2.702 | 2.727 |
| Sierpinski tetrahedron, dimension | 1.999 | 2 |
| octahedron flake, dimension | 2.587 | 2.585 |

The dimension comes from how the area grows when the detail gets finer: area ~ eps^(2 - D). A sampler that favoured or missed fine parts would
fail this test.

**The step inside matters.** Thin parts are skipped when it is too long. Area found at eps = 0.002, against a step of 0.25 eps:

| step inside | Mandelbulb | Menger sponge | quaternion Julia | Kleinian |
|---|---|---|---|---|
| 0.5 eps | 97.1 % | 98.5 % | 99.7 % | 99.8 % |
| 1 eps | 93.7 % | 95.9 % | 99.5 % | 99.4 % |
| 2 eps | 90.0 % | 91.0 % | 99.2 % | 98.7 % |
| 5 eps | 83.5 % | 71.0 % | 98.0 % | 97.3 % |

The Mandelbulb has not settled at 0.25, so its true area at that detail is a few percent larger still. The step outside is safe: 0.8 of the
estimate finds at least 99.65 % of what 0.3 finds.

## 3. Against the mesh FF exports today

Distance from 4,000 other points of the true surface (estimate = 0.001) to the exported mesh, and to a cloud of the same file size. A cloud
point counts as a small disc across its normal.

| shape | file | mesh 256³, 95 % within | cloud, 95 % within | mesh time | cloud time |
|---|---|---|---|---|---|
| sphere | 9.7 MB | 3.0e-5 | 1.7e-5 | 0.4 s | 0.2 s |
| quaternion Julia | 11.3 MB | 5.1e-3 | 1.1e-3 | 0.4 s | 1.0 s |
| Mandelbulb | 29.2 MB | 8.0e-3 | 1.8e-3 | 0.9 s | 11.8 s |
| Menger sponge | 70.9 MB | 1.3e-2 | 3.2e-3 | 0.7 s | 1.1 s |

Here the mesh was made at the same detail as the cloud. By default FF's mesh lies half a cell outside the surface, so that thin parts
survive. That is right for printing, and it puts the mesh another 2 to 15 times further away on the rough shapes.

A mesh has what a cloud does not: it is closed, and a printer or a game engine can use it. So the cloud is a second format, not a replacement.

## 4. How many points for a picture

Points drawn as opaque discs, 800 pixels wide, from a direction the cloud knows nothing about, against the ray-marched picture. *Holes* are
pixels that show something behind the surface, *spill* pixels that show something in front of it.

| Mandelbulb, disc radius in spacings | holes | spill |
|---|---|---|
| 1,000,000 random points, 0.8 | 13.9 % | 3.4 % |
| 1,000,000 random points, 1.3 | 0.9 % | 10.1 % |
| 786,834 evenly spaced points, 0.8 | 2.4 % | 4.5 % |
| 786,834 evenly spaced points, 1.0 | 0.3 % | 7.5 % |

- Even spacing (drop a point that has a neighbour facing the same way within 0.76 of the spacing) saves about half of the points at equal
  holes. It costs about four times as many points before thinning, and a few seconds.
- Holes depend on the disc radius in spacings and hardly on the number of points. Spill falls as the points get denser. A spacing of
  about two pixels gives a usable picture, always grainier than the ray-marched one.

**Cost.** 0.10 million points a second for the Mandelbulb (143 estimates a point, 61 % of them inside) and 2.3 million for the sponge, on
eight cores. A point is 27 bytes: position, normal, colour.

## 5. Gaussian splats without training

The same points can be written in the file layout of 3D Gaussian splatting (Kerbl et al. 2023): one flat Gaussian across each normal, colour
baked in, 68 bytes a splat. Difference from the ray-marched picture, 600 pixels wide, higher is better:

| shape | splats | best splats | opaque discs, 0.8 |
|---|---|---|---|
| sphere | 174,030 | 37.5 dB (sigma 0.8 spacings) | 26.6 dB |
| Mandelbulb | 169,365 | 18.6 dB (0.6) | 17.6 dB |
| Menger sponge | 191,423 | 16.9 dB (0.6) | 16.0 dB |

To the eye the splats are clearly smoother than the discs. On fractals the gain in numbers is only 1 dB, and light is fixed in the file. The
splats were read back and drawn by the probe's own small renderer. **They were not opened in a real splat viewer**, so the layout is not yet
proven there. Parked as a card.

## 6. Bug found: the Menger fold

The surface of FF's Menger fold grows with dimension 2.266. That is log 12 / log 3 (12 copies a level), not the sponge's log 20 / log 3. Only
9.5 % of points of the sponge lie on it, and the 8 corner cubes are missing. The cause is one line that leaves out the offset of the smallest
coordinate, in three places. With the line put right, every one of 100,000 sponge points is on the shape. #2424 has the details. It changes
saved pictures, so it is not fixed here.

## 7. Decision

| part | decision |
|---|---|
| Point cloud export (PLY) for the 3D fractals | **Go.** Slice 1, #2425 |
| Gaussian-splat file | Later, after a test in a real viewer (card) |
| Clouds of attractors and limit sets | Later (card). Such sets have no surface and no normals; their orbit points can be written as they are |
| Point renderer inside FF | **No.** FF ray-marches the surface itself, without grain. CloudCompare, MeshLab, Blender and Potree draw clouds; Schütz et al. 2021 is the source if that ever changes |
| Dimension of a cloud | Already in FF: `Engine/CosmicWeb/FractalDimension.cs` |
| Neural completion of clouds (PF-Net) | **No.** It guesses missing parts of scans. FF can compute any part |

## 8. Predictions made before measuring

| prediction | result |
|---|---|
| area within 0.3 %, even density | yes |
| dimensions within 0.03 | yes, with a finer step inside than first tried; FF's Menger fold missed it and turned out to be a bug |
| cloud about 2 times nearer on rough shapes, mesh better on smooth ones | 4 times on rough shapes; the cloud is ahead on the sphere too |
| 5 to 10 million points for under 1 % holes at 1000 pixels | far fewer: under one million with discs of one spacing, at the price of spill |
| even spacing saves 2 to 3 times the points | about 2 times |
| 0.2 million points a second | 0.1 (Mandelbulb) to 2.3 (sponge) |
