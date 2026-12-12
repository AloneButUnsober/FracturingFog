# Scene Editor, camera paths and Animation Editor

Phase 1 of the Fracturing Fog UI redesign. Boards 21, 22, 23, 24 on the design canvas (claude.ai/artifact/M1nEmcFSHxv8Eh4Etwv6W4). Back to the [pack README](README.md).

## Issues (the canonical task list)

| Issue | Scope |
|---|---|
| [#2077](https://github.com/AloneButUnsober/FracturingFog/issues/2077) | Scenes/Engine: camera model for zooming into objects (3D poses, 2D camera track) |
| [#2078](https://github.com/AloneButUnsober/FracturingFog/issues/2078) | Scene Editor — timeline |
| [#2079](https://github.com/AloneButUnsober/FracturingFog/issues/2079) | Camera path editor — Orbit / Dive / Fly-through / Zoom path |
| [#2080](https://github.com/AloneButUnsober/FracturingFog/issues/2080) | Animation Editor redesign |

The issue bodies are the detailed specification. Snapshot them into `issues/` with `export-issues.ps1` before starting (see README).

## Key decisions

- A real camera model: 3D poses (position, target, roll, FOV) and a 2D camera track, so a camera can go into an object as well as around it. Old orbit keys convert to poses.
- The orbit drawing tool gains top + side + live camera views; paths inside the object are allowed in Dive mode.
- The Scene Editor gets a timeline with shot clips, camera keys, global tracks (first UI for SceneGlobalTrack) and audio lanes.
- Related open issues reviewed before filing: #1279, #1280, #1281, #568.

## Boards

### 21 · Scene Editor, camera path, Animation Editor — audit

![21 · Scene Editor, camera path, Animation Editor — audit](images/21-SceneAnimAudit.png)

Source: `source/SceneAnimAudit.dc.html`

### 22 · Scene Editor — timeline

![22 · Scene Editor — timeline](images/22-SceneStudio.png)

Source: `source/SceneStudio.dc.html`

### 23 · Camera path editor — Orbit / Dive / Fly-through / Zoom path

![23 · Camera path editor — Orbit / Dive / Fly-through / Zoom path](images/23-CameraPath.png)

Source: `source/CameraPath.dc.html`

### 24 · Animation Editor — proposed

![24 · Animation Editor — proposed](images/24-AnimationEditor.png)

Source: `source/AnimationEditor.dc.html`

## Avalonia implementation notes (from the canvas)

### Building blocks (scenes, cameras, animation)

- Timeline: a custom Panel that lays out lanes in seconds → pixels (zoomable, scrollable); shot clips, key diamonds and curve lanes are child controls with drag handles. Global tracks (SceneData.GlobalTracks) get their first editor here.
- Camera model: today CameraState = (Distance, Theta, Phi) around the origin, bound per 3D type by CameraParamBinding. Proposed: a CameraPose (position, look-at target, roll, FOV) for 3D, plus a 2D track (high-precision centre, log zoom, rotation). Orbit keys convert to poses, so old scenes keep working.
- Dive: CameraPathFit's 'path enters the object' rejection becomes a per-mode rule; distance is edited on a log axis; DE epsilon / step scale with camera distance in the raymarchers.
- Path editor views: top + side + live camera thumbnail; keys are draggable in every view; Ramer–Douglas–Peucker and arc-length timing from CameraPathFit stay.
- Animation Editor: curves drawn from the same AnimationMode formulas the animator uses (one shared sampler); range bar from AnimatableParamDescriptor Min/Max; complex params reuse the complex-c picker (#2073).
- Batch: every new camera field must reach the scene render plan and the --batch scene path in the same change (CLAUDE.md batch rule).

### #2078 as built (Scene Editor timeline)

- **One drawn control, not a panel of child controls.** `SceneTimelineCanvas`
  (`UI.Avalonia/Controls/SceneTimeline/`) draws every lane and hit-tests its own
  drags; `TimelineScale` maps seconds ↔ pixels (zoom about the pointer, scroll,
  fit, 1-2-5 ruler steps). Hundreds of key diamonds and curve points stay one
  visual, and the lane labels are a plain `ItemsControl` beside it.
- **Overlap = transition, drawn as stripes.** Shots stay back to back, as
  `SceneTimeline` plays them: a shot's transition is the opening window of its
  clip (yellow stripes, with a drag handle at their end). A Cut given a length
  becomes a Cross-fade. Clips are not drawn overlapping.
- **Camera path overlay** projects the selected shot's played path through the
  live camera with the raymarchers' own pinhole model
  (`Abstractions/Render/CameraPathOverlay.cs`). It shows only while the render
  shows that shot's 3-D type; Relief 3D shots have none yet.
- **Draft / Full preview**: `IFractalRenderHost.DraftPlayback` makes every
  render progressive and skips refinement while a scene plays; stopping refines.
- **Play from the playhead / pause holds the frame**: the shell pre-rolls the
  shot's bus animators to the playhead (`AnimationBusHost.AdvanceSceneShot`) and
  a paused or scrubbed playhead holds that moment (`HoldSceneShotAt`). Loop shot
  plays one shot's range.
- **Audio lanes** draw an envelope baked from the scene's audio file with the
  export's own offline analysis (`SceneAudioEnvelope`; WAVE in-process, other
  formats through ffmpeg). Binding lanes draw each audio track's output from it.
- **Render video…** is its own window (`SceneRenderVideoView`) bound to the same
  view model: size, fps, motion blur, burn debug overlay, Output profile,
  Preview first frame.
- **Not in this slice**: the curve-editor half of #1279 (global-track keys are
  dragged on their lane; no tangents), the sky-yaw lane (#1281) and the
  rack-focus template (#1280). Batch: UI only; the scene JSON and `--batch`
  scene path already carry everything the timeline edits (global tracks
  included).

### #2079 as built (camera path editor)

- **Window** `UI.Avalonia/Views/CameraPathEditorWindow.axaml(.cs)` replaces the
  #1056 `CameraPathDrawWindow` / `CameraPathDrawViewModel` (deleted). The views
  are drawn controls in `UI.Avalonia/Controls/CameraPathEditor/CameraPathViews.cs`
  (top, side, timing) over `CameraPathEditorViewModel`, which has no Avalonia
  types and is unit-tested directly (`Server.Tests/CameraPathEditor2079Tests.cs`).
- **Maths** in `Abstractions/Render/CameraPathEditing.cs`: view coordinates,
  moving a key in a view, target moves, retiming (arc length; a Dive measures
  step / distance so constant speed is a constant zoom rate), closing the loop
  (azimuth unwrapped the nearest way, so a figure 8 does not gain a turn), shape
  presets, the top-view silhouette and the target pick (both sphere-trace the live
  distance estimate). `CameraPathOverlay.Ray` is the inverse of `Project`.
- **Working vs played track.** The VM edits the open keys; the played track is a
  copy that is closed (if Closed loop) and retimed (Constant speed / Ease in/out;
  Per key keeps spacing, scaled to the shot). A closed track re-opened in the
  editor keeps its closing gap, so Apply without edits returns it unchanged.
- **Elevation fix.** The old dialog passed "elevation" straight into φ, which is
  the polar angle for the 3-D types. The editor converts it (`ElevationOf`,
  `PhiFromElevation`), so the side view and the inspector show true elevation.
- **Key space vs world.** Orbit keys are dollied by the live zoom about their
  target, as the renderer does. The silhouette scales the estimator to match;
  the pick and camera view go through `RendererDistance` / `ApplyTrack`.
- **Camera view** renders the live parameters with the track applied at the
  playhead through the preset thumbnail renderer
  (`FractalParamsViewModel.PresetThumbnailProvider`), debounced, newest wins.
- **Deferred to [#2193](https://github.com/AloneButUnsober/FracturingFog/issues/2193)**
  (after #2188): Zoom path mode and its presets, the Discover destination and
  the Julia-morph import. Relief 3D keys take the full pose and the Move modes
  since #2187 (`CameraParamBinding.ApplyReliefTrack`: Orbit / Dive blend the
  relief pose, FlyThrough blends positions in the relief's world); the path
  editor's views still skip relief shots.
- **Batch**: UI only. The editor writes ordinary camera keys (mode, look,
  interpolation, per-key ease), which the scene JSON and the `--batch` scene path
  already carry.

### #2080 as built (Animation Editor)

- **One sampler.** `Abstractions/Animation/AnimationMotion.cs` holds the
  `AnimationMode` formulas (scalar shape, Lissajous polar sweep, cardioid walk,
  integer / step rounding). `ProceduralAnimator` and `ComplexProceduralAnimator`
  call it every tick with their integrated phase (bit-identical to before, tested);
  the editor's curves, shape glyphs and complex path call it at `PhaseAt(t)`.
- **Animated-only list.** `AnimationEditorViewModel.Tracks` holds just the animated
  parameters; the rest are `AvailableParams` (filtered by search). Loading skips the
  untouched, disabled placeholder tracks the old editor saved for every parameter
  (`AnimationTrackRowViewModel.IsUntouchedPlaceholder`).
- **Targets as chips.** `TargetTypes` is saved whole as `TargetFractalTypes`. The
  picker offers only parameters every target has; a track a target lacks is flagged
  (that type skips it at play time, as the bus already does).
- **Scrub** holds the live view at a moment through
  `AnimationBusHost.HoldAnimationAt` (load, advance, drop the animators, render once),
  keeping the editor session's baseline so Stop / Close still restores.
- **Frame cost** uses the same ceiling the bus plays under
  (`AnimationBusHost.CeilingFor`).
- **Complex path** reuses `ComplexPlanePicker` (#2073), which gained `Path`,
  `PathHead` and `ShowMarker`. Dragging sets a Lissajous track's centre.
- **Fixed on the way:** the editor dropped `CenterX` / `CenterY` on save, so an
  off-origin Lissajous (the #911 implosion circle) lost its centre when re-saved.
- **Batch:** the editor writes the same `AnimationData` the batch path already
  plays (tracks, targets, centre); nothing render-side changed.

## Rules that apply to every slice

- **Source citation contract** (CLAUDE.md, overriding): credit any outside formula, technique or source in `Docs/Resources-Bibliography.md` in the same change; run `python Tools/CitationGuard/citation_guard.py --base origin/main` before every commit.
- **Batch parity** (CLAUDE.md): anything that changes what gets rendered stays reproducible through `--batch` and the Command builder, or is reported in `BatchCommandBuilder.DetectGaps` with an issue.
- **Avalonia only**: new UI goes in `UI.Avalonia/`; do not edit `FloatingMenuView.axaml(.cs)`.
- **Update the related help in the same change** (new rule, see [Project-Rules-Update.md](Project-Rules-Update.md)).
- **Commits** as `ABUDev <56877581+AloneButUnsober@users.noreply.github.com>`, no `Co-Authored-By: Claude` trailer (CLA gate).
- **Colour**: the user is red/green colour-blind — warnings and highlights use yellow, never red.
