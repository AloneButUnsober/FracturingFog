# Slideshow, Video Zoom, Video Settings and Fractured Waves

Phase 1 of the Fracturing Fog UI redesign. Boards 25, 26, 27, 28 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2081](https://github.com/AloneButUnsober/FracturingFog/issues/2081) | Shared Output profile (retire the Video Settings dialog) |
| [#2082](https://github.com/AloneButUnsober/FracturingFog/issues/2082) | Slideshow form redesign |
| [#2083](https://github.com/AloneButUnsober/FracturingFog/issues/2083) | Video Zoom — From → To form (move out of code into .axaml) |
| [#2084](https://github.com/AloneButUnsober/FracturingFog/issues/2084) | Fractured Waves — live analyzer and one shared audio binding editor |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- One Output profile is shared by Slideshow, Video Zoom, Scene export and Quick Record.
- Slideshow: the type (Image / Video / Animation) drives the steps; pacing is Timer or Music; an "Up next" strip shows the real playlist.
- Fractured Waves: live band meters, flux graph and BPM instead of text meters; one AudioBindingEditor used everywhere.
- Related open issues reviewed: #862, #773, #1311 (slideshow batch parity gap), #1688, #533, #58.

## Boards

### 25 · Slideshow, Video Zoom, Video Settings, Fractured Waves — audit

![25 · Slideshow, Video Zoom, Video Settings, Fractured Waves — audit](images/25-MediaAudit.png)

Source: `source/MediaAudit.dc.html`

### 26 · Slideshow — proposed (click type and steps)

![26 · Slideshow — proposed (click type and steps)](images/26-SlideshowBuilder.png)

Source: `source/SlideshowBuilder.dc.html`

### 27 · Video Zoom — From → To

![27 · Video Zoom — From → To](images/27-VideoZoom.png)

Source: `source/VideoZoom.dc.html`

### 28 · Fractured Waves — live analyzer + binding editor

![28 · Fractured Waves — live analyzer + binding editor](images/28-AudioSettings.png)

Source: `source/AudioSettings.dc.html`

## Avalonia implementation notes (from the canvas)

### Building blocks (slideshow, video, audio)

- Output profile: one saved object (record?, format, encode preset, post-encode, TAA, band dither, iter cap, ask-to-save) used by Slideshow, Video Zoom, Scene Render video… and Quick Record. VideoSettingsConfig is most of it already; the Video Zoom dialog's session-only copies go away.
- Video Zoom moves from code in AvaloniaDialogs to an .axaml view; From / To thumbnails are small offscreen renders; ⇄ replaces the Reverse checkbox.
- Slideshow: Type (Image / Video / Animation) drives which steps exist; Pacing is Timer OR Music, never both on screen; the Up next strip runs the same region picker / shuffle the engine uses, so the preview is the real playlist.
- Filters: 'All matching' is an explicit choice; an empty hand-picked list is not 'everything'.
- Fractured Waves: analyzer bars and the flux graph bind to the existing beat-detector frames (band levels, flux, beats, BPM); EQ weights and sensitivity are dragged on them.
- One AudioBindingEditor control for AudioModulationBinding, used here, in Params ▸ Audio (#2072) and in Scene audio lanes (#2078). The curve thumbnail is drawn from AudioResponseCurve.
- Batch: no setting is added; Output profile and filters must keep round-tripping through SlideshowConfig and the --batch slideshow path (see #1311 for the open parity gap).

## As built — Output profile (#2081)

- `OutputProfile` + `OutputProfileStore` (Abstractions/Models, `output-profiles.json`): named profiles and the active one; first run seeds "Default" from the #946 `live-recording.json` Quick Record prefs. Fields: Record, Format + Quality (the `LiveRecordingFormat` / `LiveRecordingQuality` of the Save Recording prompt), capture / saved fps, size %, ask-where-to-save + folder, TAA, band dither, iteration cap.
- One active profile for every path: `OutputProfileLine` (UI.Avalonia/Controls) is the compact line (name ▾ · summary · Edit…, optional Record this run, yellow fallback note for offline encoders); `OutputProfileEditorView` edits copies of all profiles and writes them back in one step.
- Used by: Slideshow Settings (replaces Record Slideshow + encode preset + Video Settings…), Video Zoom (replaces Record + TAA / dither / iteration cap; `s_videoDialogRecord` removed — Motion / orbit statics go with #2083), Scene editor export (replaces the Encode list), Control Center ▸ Capture ▸ Record (replaces the Quick Record option grid), F9 live recording.
- The offline encoders (image slideshow recording, Scene export, batch) have four presets; H.265 / WebM / PNG sequence fall back to high-quality H.264 (PNG sequence keeps the frames for an image slideshow).
- Video Settings dialog deleted; its motion half (speed, constant rate, reverse, theme fade) is the Video motion block of a Video-type slideshow preset (`SlideshowConfig.Video`, still read by `--batch` slideshows). The old output fields on `VideoSettingsConfig` / `SlideshowSettings` stay as legacy so older files load.
- Batch: no new rendered state. "Seed from live view" sets `--encode` / `--lossless` from the profile (`LiveCommandSeed.Output` → `CommandComposer.SeedOutput`).

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
