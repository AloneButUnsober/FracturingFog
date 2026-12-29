# Docked render host — spike (#2067)

Issue: #2067. Design boards 12–15 (`Docs/Design/UI-Redesign-2026-11/`).
Question from the issue: should an editor window show the live render by
**re-parenting** the render window's surface, or by hosting a **second view**
of the scene? What do the two cost in GPU work and memory?

## What the code has today

- **Native surface.** The render is a `GpuSurfaceControl`
  (`UI.Avalonia/Controls/GpuSurfaceControl.cs`), an Avalonia `NativeControlHost`.
  On Windows it wraps a child HWND, and the D3D11/12 swap chain is bound to that
  HWND.
- **No overlays on the render.** Windows draws a child HWND above every Avalonia
  pixel, whatever the XAML Z-order. That is why the grid and watermark are
  composited on the CPU (`MainWindow.axaml`). It is also why the MiniMap and the
  right-click menu need workarounds (`NativeMouseForwarder`, a separate top-level
  window).
- **The frame already exists in CPU memory.** `FractalRenderHost` uploads a BGRA
  `uint[]` every frame.
  - `IFractalRenderHost.FrameBufferChanged` fires after **every** upload: full
    renders, post-FX / adaptive repaints, and external presents such as
    slideshow cross-fades.
  - `SnapshotFrame` returns a copy of that frame.
  - ASCII Terminal mode (#226) and live recording (#936) already mirror the
    render through this pair.
- **Input works in render-pixel coordinates.** `AvaloniaInputAdapter.Attach`
  connects any `InputElement` to the `IFractalInputController`.

## Options

| | A. Re-parent the native surface | B. Mirror the frame into an Avalonia `Image` |
|---|---|---|
| How | Move `GpuSurfaceControl` (or its HWND, via `SetParent`) into the editor's `RenderHost` slot while docked | On `FrameBufferChanged`, copy `SnapshotFrame` into a `WriteableBitmap` shown in the editor viewport |
| GPU cost | None extra | None extra (no second device or swap chain) |
| Memory / CPU | None extra | One BGRA bitmap the size of the render, e.g. 1280×720 = 3.7 MB. One copy per uploaded frame, under ~1 ms; it can be skipped while the editor is hidden |
| Overlays (pill bar, timeline strip, light compass, stats) | **Blocked by the native window drawing on top.** Each overlay would need a separate top-level window, like the MiniMap | Ordinary Avalonia controls drawn over the `Image` |
| Swap-chain risk | `NativeControlHost` destroys and recreates the native control when it moves to another top-level window → `HandleLost` → renderer rebuilds the swap chain on each dock/undock. This is the DX12 instability area (#375) | None; the renderer never changes |
| Resolution | Native, at the docked size | The main render's resolution and aspect, scaled to fit (letterboxed). Matching the dock size would need the host's target size driven from the dock (a later step) |
| Input | Unchanged | Same adapter on the `Image`, with pointer coordinates scaled from viewport to render pixels |
| Cross-platform | Different on X11 / macOS (`X11InputBridge` stacking) | Same on every platform |

## Recommendation

**Option B (mirror).**
- Overlays drawn over the viewport are the point of boards 12 and 14. Option A
  cannot provide them without top-level windows for each overlay.
- B adds no GPU work and leaves the swap chain alone.
- B reuses a path two features already rely on (ASCII view, live record).

The main render window stays the source of truth: it keeps rendering at its own
size while the editor shows a mirror of it. A follow-up can let the docked
viewport drive the render size, once a docked studio is the main way people use
it.

## Found while building it

- **Drag previews.** Progressive drag previews do not replace the last full
  upload and do not raise `FrameBufferChanged`, so a mirror fed by
  `SnapshotFrame` alone would freeze during a drag.
  - The host now has `SnapshotPresentedFrame` (whatever is on screen, previews
    included).
  - The mirror also listens to `FrameLanded`, which fires when a preview reaches
    the screen.
- **Screens narrower than 1500 px.** The width rule never docks on these
  screens. "Dock render here" therefore sets an explicit preference that docks
  from 920 px (600 px for the editor + 320 px for the render). "Float" sets the
  opposite. Both last for the session.
- **Theme scope.** The redesign theme is applied to the strip and the mirror
  only, so the editors keep their own button styles.

## Implementation slices

1. `RenderMirrorView` control (UI.Avalonia):
   - `Image` + `WriteableBitmap`, fed from `FrameBufferChanged` and marshalled
     to the UI thread;
   - copies are coalesced to the latest frame and paused while the control is
     not visible;
   - the input adapter attaches with scaled coordinates;
   - overlay slots on top (top pill bar, bottom strip, corner widgets).
2. A `RenderHost` slot plus width-based layout in editor windows:
   - ≥ 1500 px docked;
   - 900–1500 px floating, with the "Snap render window beside me" action;
   - < 560 px compact (#2066).
3. Wire into the Color Theme Editor and User Bulb 3D (#2068 / #2069 build on
   this).

## How it changed (#2467, 2026-12-28)

The follow-up named under *Recommendation* is built. The mirror is no longer a copy into a `WriteableBitmap` on the UI thread:

- **One picture, several views.** `PictureMailbox` has a reader per view. A frame is copied once, and every view draws the same buffer on Avalonia's render thread (`PictureView`, shared with the main window's
  `RenderSurfaceView`). The calculation waits only for the highest-ranked view that is awake and drawing: docked, then the main window. Small previews are never waited for. A covered, hidden or minimised
  view holds nobody up.
- **The docked view decides the size.** `RenderStage` (UI.Avalonia/Services) names the one view that decides; `RenderSurfaceView.RenderAt` reports its size to the host, and the main window shows the picture fitted.
  A main window in full screen or Span mode decides for itself.
- **Windows.** An editor with the render docked has no owner, so it stays open when the main window is minimised. Otherwise it belongs to the main window, as before.
- **Putting the main window away** minimises it. Hiding it was the plan, but Avalonia hides every owned window with its owner and refuses to show a dialog on a hidden one, and a hidden window has no taskbar
  button to fetch it back by. Open tool windows are lent to the editor meanwhile.
- **The right button** belongs to the picture (#2468). A right-drag on a tool window moves the whole workspace (#500), and that also took the drags over the docked picture. `UnitDragBehavior.KeepsRightDrag` marks
  the areas it leaves alone: `RenderMirrorView` and, in Math Studio, the panel that holds the picture with the tools over it. The outline of the zoom box is drawn into the picture, so it is converted from the
  pixels of the view it was drawn in (`SetSelectionBox`).
- **The native window** works the same: it scales the picture to its own size, and the docked view gets its copy from the mailbox.

Checked by `Server.Tests/S2467DockedStudioTests.cs` (readers, pacing), `UI.Tests/DockedStudioTests.cs` (size, pixels at several scales, owners, each way back) and `--rendersurfaceprobe` (the real application).

Batch parity: none of this changes what is rendered, so the headless `--batch`
path and the Command builder are unaffected.
