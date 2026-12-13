---
id: guide/poster
title: Poster
aliases: [PosterText, Poster]
category: guide/capture
contexts: [form.poster]
related: [User/Capture-Guide.md]
types: []
---

# Poster

## Poster — Print-Resolution Capture

The Poster button renders a tiled composite image far larger than
the on-screen panel. Each tile is calculated separately at full
quality, then stitched into one PNG / TIFF / BMP. Ideal for
wallpaper, prints, or archive-quality stills.

```text
Open via:
  Toolbar Poster button (or Floating Menu → View → Poster).
  Client dialog → Mode = poster (remote host).
```

## Dialog options

```text
  Width / Height    Output pixel size. Capped at 32 768 × 32 768
                    (server cap; local cap matches). 64-megapixel
                    soft ceiling.
  Tile size         Per-tile pixel size. Default 1024. Smaller
                    tiles = more parallelism, more seam risk;
                    larger tiles = fewer seams, more memory.
  Format            .png (default) / .tif / .tiff / .bmp.
  Output path       File path or folder. Folder → filename is
                    synthesised from region + theme + timestamp.
  Tile previews     Live thumbnail strip while tiles render.
```

## Workflow

```text
  1. Pick a region (or use the current view).
  2. Open Poster.
  3. Set Width / Height (3840×2160 = 4K, 7680×4320 = 8K,
     15360×8640 = 16K, …).
  4. Pick tile size — leave default 1024 unless you have a
     reason.
  5. Browse to Output path.
  6. Render. Progress bar shows tile-of-total + ETA.
```

Cancel at any time — the partial frame buffer is dropped.

## Remote poster (Client dialog)

```text
  1. Pick a saved server connection.
  2. Set Mode = "image" (poster is just a large image to the
     server protocol).
  3. Set Width / Height to your poster dimensions.
  4. Pick fractal / region / theme / quality.
  5. Output: a local file path on YOUR machine — the server
     streams the bytes back via TLS.
```

Larger posters benefit from saved-path return mode (server keeps
the file on its own disk and replies with the path; read it later
over file share).

## Notes

- Brightness / Contrast / Adaptive sliders apply to every tile.
- Watermark text scales with the output resolution.
- Multi-monitor Span mode is unrelated — Span affects the live window only; Poster always renders at its own configured size.
- Posters honour the active quality preset's iter scaling. Use Lock Iterations + a manually-set iter count if you want consistency between local screen render and the poster.

## See also

- [Capture Guide](../../User/Capture-Guide.md)
