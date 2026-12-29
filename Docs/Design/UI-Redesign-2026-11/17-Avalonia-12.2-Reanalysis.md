# 17 · Avalonia 12.2 re-analysis

Boards 70–74 (`images/70-AvFeatures.png` … `images/74-AvChrome.png`). This assumes FF
moves from **Avalonia 12.0.5** to **12.2.2** (latest stable, 15 Dec 2026) and wants to use
the new features. It does three things:

- re-reads the boards in that light;
- compares them with the code in `UI.Avalonia` and the pack's "As built" notes;
- names the feature that would close each gap.

## Avalonia features that matter (board 70)

| Feature | Since | Where FF would use it |
|---|---|---|
| Composition GPU interop (`ICompositionGpuInterop`, `CompositionDrawingSurface`) | 11.x, fixes in 12.1 | Render surface inside the Avalonia tree (board 72) |
| Faster bitmap creation from pixels | 12.1 | RenderMirrorView per-frame copy (#2067) |
| Backdrop effects (blur) | 12.2 | Overlay pills, toolbox, in-window panels over the render |
| Composition brushes (render-thread animation) | 12.2 | Palette-cycle and hue-cycle previews, gradient strips |
| OpenGL context API · opt-in composition swap chain (Win32) | 12.2 | Options for the surface spike |
| Container queries | 11.x, unused | Replace every code-behind breakpoint (board 73) |
| FlexPanel · WrapPanel Justify / Stretch | 12.2 | Chip rows and header bars that wrap |
| TableView (read-only, resizable columns, recycled rows) | 12.1 | Cluster, Jobs, Workers, Connections, Derived maths, Library list mode |
| TabView · DrawerPage · PipsPager | 12.0 | Bottom drawer for long inspectors, tabs, slideshow steps |
| Drawn window decorations · TitleBarDecorations | 12.0 · 12.2 | Pin / F1 / compact buttons in tool-window title bars |
| Window corner preference | 12.1 | Small tool windows |
| Focus traversal API | 12.0 | Keyboard order; cancel focus on invalid values |
| Geometry hit testing · faster hit tests | 12.2 · 12.1 | Lasso where items are visuals; large galleries |
| Fluent2 theme · `[GeneratedStyledProperty]` | 12.2 | Evaluate under the Redesign tokens; less property boilerplate |
| Native Wayland backend (experimental) | 12.1 | Linux leg (`FracturingFog.App`) |

**Upgrade notes:**

- The one listed breaking change is that mutable `StreamGeometryImpl` was removed (12.2.0).
- 12.1 changed two rendering defaults: multiple dirty-rect clipping is now off and stencil
  buffers are on. Run `Tools/VisualRegression` after the bump.
- In the same change, move AvaloniaEdit (12.0.0) and ReactiveUI.Avalonia (12.0.3) to
  builds for 12.2.
- PaletteBuilder moves to 12.2 with the main app.

## Design vs code (board 71)

Status: ● built as designed or close · ◐ built with gaps the docs record · ○ no code yet.

| Boards | Area | Code | Gaps found in the code | 12.2 bridge |
|---|---|---|---|---|
| 1–4 | Toolbar, pickers, Quick Switch | ● | Pickers have a fixed size and can't be moved (board 54 open) | Drawn decorations, or an in-window panel once the surface is in the tree; container queries |
| 5–7 | Lighting & FX, Relief 3D | ● | Label and value widths are set in code; numeric fields are narrow | Container queries; Num.Kind control themes |
| 8–9 | Control Center | ● | Compact layout is switched in code | Container queries; FlexPanel; focus traversal |
| 10 | Workspaces, compact panels | ● | Breakpoints are hand-coded: DockedRenderLayout 560, Command 980, Math Plane 560, Julibrot falls back to a combo at 600 | Container queries; FlexPanel |
| 11–15 | Color Theme Editor, User Bulb | ◐ | #2118 open; Bulb viewport toggles not built; sections are tabs | Composition brushes; backdrop blur (thumbnails still need offscreen renders) |
| 16–20 | Library, Params | ◐ | Themes not folded into families; Julibrot two-column layout built as one column | Container queries (two columns); TableView list mode |
| 21–24 | Scene, camera path, animation | ◐ | Zoom path deferred to #2193; curve editor, sky-yaw lane and rack focus not built | Mostly engine and custom-drawing work |
| 25–28 | Slideshow, Video Zoom, Output profile, audio | ● | — | PipsPager (minor) |
| 29–31 | Poster, Command | ◐ | Print profiles, tiling and recipes not built; Command layout switched in code-behind | Container queries |
| 32–34 | Math Studio 2D / 3D | ◐ | Tool strip can't sit on the main render (native child window); scripted editing and a workspace preset not built | **GPU-interop render surface** |
| 35–38 | Help | ● | The help drawer is a tethered owned window | DrawerPage or an in-window drawer; automation names |
| 39–46 | Physics Lab | ● | Inspector grows long; overlays only on the mirror | Drawer bottom pane; two columns; interop surface |
| 47–50 | Phase 3 | ○ | Old layouts remain | TableView; FlexPanel; drawn decorations; TrayIcon |
| 51–52 | User System sections | ● | Host-aware layout is in code | Container queries |
| 53 | Numeric-field rule | ○ | — | Control themes + container queries |
| 54–55 | Movable pickers, toolbox | ○ | — | Drawn decorations (window route), or in-window panels with blur (surface route) |
| 56–61 | Character UI | ○ | Console, not Avalonia | Glyph outlines for an exact ASCII `.svg` (optional) |
| 62–69 | Group 1 editors | ○ | — | Code shell with a drawer; TableView; composition brushes; FlexPanel |
| — | Docked render mirror (#2067) | ● | One CPU copy per frame at the main render's size; main window can't minimise (editors are owned windows); overlays only on the mirror | Faster bitmaps now; interop surface later |

## Reconsidered layouts

### Board 72 — render surface inside Avalonia

Most overlay gaps share one root cause. `GpuSurfaceControl` is a `NativeControlHost`, and
Windows draws its child window above every Avalonia pixel.

**Proposal:**

- The renderer writes to a shared texture. For D3D11 this is a keyed-mutex texture;
  D3D12 and Vulkan export one. The CPU path keeps `WriteableBitmap`.
- Avalonia imports it with `ICompositionGpuInterop.ImportImage`, first checking that
  `DeviceLuid` matches the renderer's adapter.
- It is shown through `CompositionDrawingSurface` (`UpdateWithKeyedMutexAsync`) as a
  visual in the main window and in each docked studio.
- Overlays become ordinary controls drawn on top.

**What it unblocks:**

- Math Studio tools on the main render.
- An in-window toolbox, pickers, help drawer and context menu. Owned windows and
  `NativeMouseForwarder` are no longer needed.
- Zero-copy docked views that can drive their own size.
- A main window that can hide or minimise while a studio has the render.

**This needs a spike first.** Keep `GpuSurfaceControl` as the fallback until the spike shows
the same frame rate and no DX12 instability (#375). The spike checks:

1. GPU interop is available on the Windows backend in use, and the adapter matches.
2. Latency and frame rate at 60 fps with the D3D11 keyed mutex.
3. The D3D12 and Vulkan export paths.
4. Falling back to the native host at run time when the device is lost.
5. Linux, as a separate step.

### Board 73 — responsive panels

- Container queries move every width breakpoint into styles on the panel itself:
  stacked below 560 px, label · slider · value in the middle, two columns from 960 px.
  The XAML on the board is a sketch; check property names against the 12.2 docs.
- FlexPanel wraps chip rows instead of falling back to a combo.
- Built in #2460. The Julibrot chips were wrap panels already; the combo box came from `SegChoice`
  (theme editor, tolerance presets, Indra's Pearls), which now wraps. How to write a query: plan doc, *U8 result*.
- **Long inspectors:** a DrawerPage, or a resizable bottom pane, under the code column
  holds Problems · Derived maths · Symbols · Basins. The inspector keeps only rows you edit.
  Built in #2484 as a resizable pane, first in the Physics Lab. Notes: plan doc, *U10 result*.

### Board 74 — tables, chrome, previews, theme

- **TableView:** for read-only tables (workers, jobs, derived maths). Editable tables
  (Kleinian spheres, Physics params, Command flags) stay custom. A DataGrid package would
  need a licence check and a `THIRD-PARTY-NOTICES.md` entry.
- **Window chrome:** drawn decorations put Compact / Pin / F1 / Minimise / Close in the real
  title bar, so tool windows keep native move, snap and resize. Square corners for small
  windows.
- **Animated previews:** composition brushes animate palette-cycle previews on the render
  thread.
- **Fluent2:** evaluate it under the Redesign tokens with VisualRegression before adopting.
  Check that NumericUpDown, ComboBox and SplitView still look right, and that the colour
  rules hold (yellow for warnings, never red vs green).
- **Keyboard and screen readers:** use the focus traversal API for keyboard order, and add
  `AutomationProperties` names to F1 targets and icon buttons. Today they appear in only
  one file.

## Effects on earlier boards

- **54 / 55:** if the surface spike succeeds, build in-window panels (no owned windows).
  Otherwise use drawn-decoration tool windows.
- **63 / 40:** move read-only material to a bottom drawer.
- **66 / 69:** use composition brushes for the cycle and FX previews.
- **47–50:** use TableView for the Server and Cluster screens.
- **53:** build Num.Kind as control themes with container queries.

## Suggested issues (file on request)

1. Bump to Avalonia 12.2.2, with companion packages, a VisualRegression pass and the
   StreamGeometry check.
2. Spike: render surface through composition GPU interop (D3D11 first), keeping the
   native fallback.
3. Container queries: replace the code-behind breakpoints (DockedRenderLayout, Command,
   Math Plane, Julibrot chips, InspectorView widths), and add FlexPanel for chip rows.
4. TableView for the Cluster, Jobs, Workers and Connections screens (with Phase 3) and for
   Derived maths.
5. Drawn decorations for tool windows and pickers (supports board 54).
6. Bottom drawer for long inspectors (Physics Lab, Equation Studio).
7. Composition-brush gradient and cycle previews.
8. Fluent2 evaluation spike.
9. Accessibility pass: focus traversal order and AutomationProperties names.

## Sources

Avalonia release notes and blog posts for 12.0, 12.1 and 12.2; Avalonia API docs for
`ICompositionGpuInterop` and `CompositionDrawingSurface`; NuGet. These are product
documentation, not formulas or algorithms. If any third-party package is adopted, credit it
in that slice's change, per the citation contract.

- https://github.com/AvaloniaUI/Avalonia/releases
- https://avaloniaui.net/blog/avalonia-12
- https://avaloniaui.net/blog/release-12-1
- https://avaloniaui.net/blog/release-12-2
- https://docs.avaloniaui.net/api/avalonia/rendering/composition/icompositiongpuinterop
- https://docs.avaloniaui.net/api/avalonia/rendering/composition/compositiondrawingsurface
- https://www.nuget.org/packages/Avalonia
