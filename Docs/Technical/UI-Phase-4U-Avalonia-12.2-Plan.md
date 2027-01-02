# Phase 4U: Avalonia 12.2 and UI redesign completion — development plan (2026-12-24)

This plan does two things:

1. Upgrades FF from **Avalonia 12.0.5** to **12.2.2**, the latest stable release (15 Dec 2026).
2. Builds every design board that has no code yet (boards 47–74), and closes the gaps
   recorded in the "As built" notes of boards 1–46.

It is written to run as **Phase 4U**, inserted between Phase 4 (research spikes, §8.1) and
Phase 5 (balanced rotation, §8.2) of
[Open-Issue-Development-Sequence.md](Open-Issue-Development-Sequence.md). That document's
hand-off protocol applies unchanged (§1): one branch per batch, one commit per issue, one
full suite per batch, and §9 updated at the end of every session.

- **Design inputs:**
  - `Docs/Design/UI-Redesign-2026-11/`: specs 11–17, `images/47-…` to `images/74-…`, and
    the "As built" notes in specs 05–09.
  - `Docs/Design/Physics-Lab/`.
  - The canvas *Fracturing Fog — Toolbar & Pickers*.
- **Canonical task list:** the GitHub issues, as always. The IDs below (U-S1, U1 …) are
  provisional until they are filed. File them per CLAUDE.md → *Brainstorm and design
  sessions*: the epic, the spike, and only the next one or two slices at a time. The rest
  stay listed as "not filed yet" in the epic body.
- **Status:** confirmed by the user on 2026-12-24. The phase runs after Phase 4 and before
  Phase 5, and the placement override is logged in the sequence doc §9.4. The 3O / 3P moves
  in §8.1 are approved. The character UI (#72) stays in T-INF.
- **Filed 2026-12-27:** epic #2432, U-S1 = #2433, U-S2 = #2434, U1 = #2435, U7 = #2436. #1276 is closed. 2026-12-28: U2 = #2459, U8 = #2460.

---

## 1. Why a dedicated phase, and why here

1. **One root cause behind many gaps.** The main render is a `NativeControlHost` child
   window (`GpuSurfaceControl`). Windows draws it above every Avalonia pixel. That single
   fact explains:
   - the Math Studio deviation (tools only on the docked mirror);
   - the owned-window workarounds: MiniMap, help drawer, context menu, toolbox and pickers
     (`NativeMouseForwarder`, `MiniWindowTether`, `HelpDockTether`);
   - the docked render's CPU copy (`RenderMirrorView`);
   - the main window that can't minimise while a studio has the render.

   Composition GPU interop (`ICompositionGpuInterop` + `CompositionDrawingSurface`) can
   remove it. Avalonia has offered it since 11.x, with fixes in 12.1, and FF doesn't use it
   yet. It is a research spike first, which is why the phase follows Phase 4.
2. **Platform change touches every view.** The bump changes rendering defaults: in 12.1,
   multiple dirty-rect clipping is off and stencil buffers are on. The only listed break
   is the removal of mutable `StreamGeometryImpl` in 12.2.0. A visual-regression pass is
   needed, and it is cheaper to do it once, before many new views land.
3. **Shared UI foundations.** Container queries, Num.Kind, the code-editor shell, drawn
   window decorations and TableView are each used by five to fifteen forms. Like the
   physics foundations (§4), they must be built once, first, and then reused.
4. **Phase 3 UI batches are better done on the new foundations.** 3O and 3P hold UI issues
   that this phase would rebuild (§8). Moving them here avoids doing the work twice.
5. **After Phase 4, before Phase 5.** Phase 5's tracks (T-PHY, T-COS, T-DYN, T-3D …) all
   add forms and parameters. Landing the platform first means every Phase 5 form is built
   once, on 12.2, with container queries, Num.Kind and the right shell.

**WIP limit (§2).** The phase runs as **one feature epic** (§3 of this plan). Phase 5
epics stay unstarted until the phase closes, so the limit of two is never exceeded.

---

## 2. Status of the boards in the code (summary of board 71)

Status: ● built as designed or close · ◐ built with recorded gaps · ○ no code.

| Boards | Area | Code | What this phase does |
|---|---|---|---|
| 1–4 | Toolbar, pickers, Quick Switch | ● | Movable / resizable pickers (U14); compact picker by container query (U8) |
| 5–7 | Lighting & FX, Relief 3D inspectors | ● | Container-query width classes, Num.Kind (U7, U8) |
| 8–9 | Control Center | ● | Container queries, FlexPanel, focus order (U8, U31) |
| 10 | Workspaces, compact panels | ● | Code-behind breakpoints → container queries (U8) |
| 11–15 | Color Theme Editor, User Bulb | ● | Built with U29 and U30; *Fit* is not needed since #2467 |
| 16–20 | Library, Params | ◐ | Julibrot two columns, TableView list mode (U8, U28) |
| 21–24 | Scene, camera path, animation | ◐ | Not in this phase (T-3D: #1279, #1280, #1281, #2193 done) |
| 25–28 | Slideshow, Video Zoom, Output profile, audio | ● | Container queries only |
| 29–31 | Poster, Command | ◐ | Container queries; Command recipes in U9 if the user wants them |
| 32–34 | Math Studio | ◐ | Tool strip on the main render (U5, U12); scene text in the code editor (#2220, built 2026-12-29) |
| 35–38 | Help | ● | In-window drawer (U13) |
| 39–46 | Physics Lab | ● | Bottom drawer for long inspectors (U10), shell reuse (U16) |
| 47–50 | Advanced, Environment, Remote, Server / Cluster | ○ | U24–U27 |
| 51–53 | User System sections; numeric rule | ● / ○ | Container queries (U8); Num.Kind rollout (U7, U11) |
| 54–55 | Movable pickers; floating toolbox | ○ | U14, U15 |
| 56–61 | Character UI (#72) | ○ | Not in this phase: T-INF (#72), designed in `15-Character-UI.md` |
| 62–69 | Group 1 editors | ○ | U16–U23 |
| 70–74 | Avalonia 12.2 re-analysis | — | This plan |

---

## 3. The epic

**Epic #2432: "UI platform 2 — Avalonia 12.2, render surface, and redesign
completion".**

- Body: this plan's batch list, with ticks.
- Links: the design pack (specs 11–17), board 71, and this document.
- Closes when 4U-A to 4U-H are done.

**Shared UI foundations** (to add to the sequence doc §4.1 as F-Q to F-U):

| ID | Foundation | Built in | Used by |
|---|---|---|---|
| F-Q | **Render surface in the Avalonia tree** (composition GPU interop, CPU fallback, runtime fallback to `GpuSurfaceControl`) | U-S1 → U4, U5 | U6, U12–U15, Math Studio, Physics Lab, #1523, #1526, #1371 / #1375 / #1758 (present path), #1273 |
| F-R | **Responsive rules**: container queries, FlexPanel, the Num.Kind control themes, and a guard test | U7, U8 | Every form; replaces the breakpoints in DockedRenderLayout, Command, Math Plane, Julibrot, InspectorView and UserSystemSections |
| F-S | **Tool-window chrome**: drawn decorations with TitleBarDecorations, corner preference, `PanelHostWindow` v2 | U11 | Pickers, toolbox, minis, every detached panel, #825 |
| F-T | **Code-editor shell**: header, DslCodeEditor, problems bar, docked / floating render, inspector rail, bottom drawer | U10, U16 | Equation Studio, Sandbox, ColorGen, Physics Lab, User Bulb, Math Plane scene text (#2220), #355 export UI |
| F-U | **Read-only tables** (TableView) | U26 | Cluster, Jobs, Workers, Connections, Processes, Derived maths, Library list mode |

---

## 4. Batches

Every issue carries a `Recommended effort` line when filed.

Every batch follows these rules:

- Help, the docs site and `Help.Topic` keys are updated in the same change, and the help
  checks run (CLAUDE.md → *Keep help in step*). Run `DocSiteGen` because `Docs/site/`
  mirrors the docs.
- The citation guard runs before every commit.
- Batch parity is kept for anything that renders (CLAUDE.md → *Keep batch processing in
  step*). Most UI-only slices change nothing that renders; each slice says so.
- `FloatingMenuView` is not touched.

Suite counts follow §4.2 of the sequence doc. 4U-A and 4U-B touch `FractalRenderHost` /
shell-wide code, so they plan **two** suites.

### 4U-A — Platform bump and responsive foundations (high; 2 suites)

| Order | ID | Issue | Effort | Notes |
|---|---|---|---|---|
| 1 | **U1** | Bump Avalonia 12.0.5 → 12.2.2 (UI.Avalonia, PaletteBuilder) with AvaloniaEdit and ReactiveUI.Avalonia builds for 12.2 | high | See the checklist below |
| 2 | **U2** | Baselines for the forms after the bump (#2459): the batch pictures did not change, and nothing in the repository compares forms | medium | Only differences explained by the 12.1 default changes are accepted; anything else becomes a bug issue |
| 3 | **U7** | Num.Kind control themes (Unit 64, Short 84, Count 96 + stacked spinner, Big 120, Sci 104, Coord stretch), sci display rules, grouped integers, guard test (no raw `NumericUpDown` width in views) | high | Board 53. Closes the code half of #2270's numeric finding |
| 4 | **U8** | Container-query infrastructure: `Container.Name` / `Sizing` on panel roots; replace the breakpoints in `DockedRenderLayout` (560), Command (980), Math Plane (560), Julibrot chips (600), InspectorView label / value widths, UserSystemSections. FlexPanel for chip and header rows | high | Board 73. Guard test: no `Bounds.Width <` breakpoint checks left in views (allowlist where geometry needs it) |

**Found by U-S2 (#2434):** the pin on `Tmds.DBus.Protocol` in `Hosting/FracturingFog.Hosting.csproj` must go from 0.92.0 to 0.94.1, and
`Hosting/PortalColorSampleBridge.cs` needs `DBusConnection` and `DBusAddress`. Then the UI, Hosting and Palette Builder library build on 12.2.2.

**U1 result (2026-12-28, #2435).** The app and the Palette Builder are on 12.2.2; ReactiveUI.Avalonia stays on 12.0.3 and AvaloniaEdit on 12.0.0.

- **Pictures that FF renders:** the visual regression passes 46 of 46 before and after.
- **Forms:** 76 forms and sections were drawn off screen on both versions and compared pixel by pixel. No form fails to open. What changed, for U2:
  - Colour pickers are now on the left of their cell and no wider than their minimum width; before they were centred. The colour theme editor
    set a minimum of 44, which left a sliver of colour, so it is 64 now, the width shown before.
  - The arrows of open branches in the help tree are drawn whole, and branches are indented a little more.
  - Letters move by less than a pixel in places.
- **Code editors:** typing, completion, undo, redo, search, bracket jump, error underline and scrolling give the same text and the same pixels
  in all four languages. The editors have no folding.
- **`StreamGeometry`:** the 21 places that build one open it once, so there was nothing to replace.
- **Linux colour picker:** picking, cancelling and a lost connection work against a small stand-in for the D-Bus service. Not tried on a real Linux desktop.
- **GT 710:** every window, terminal, split, mini and toy mode, resizing and maximising on Direct3D 11 and on OpenGL. This card falls back from
  Direct3D 12 to 11 and from Vulkan to OpenGL.
- **RTX 5080:** the user's smoke test is green (2026-12-28).

**U2 result (2026-12-28, #2459).** `Tools/FormRegression` draws 166 forms and sections off screen, 32 of them in a narrow window,
and compares them with a baseline. About a minute:

```powershell
dotnet run -c Release --project Tools/FormRegression -- verify
```

- `layout.txt` in the repository holds the place and size of every control, one line each. `verify` fails when one changes and names the form
  and the control. After a wanted change run `record` and commit the file; its diff shows the reviewer what moved.
- Pictures stay on the machine that made them (`out/form-regression/baseline`), because text is drawn a little differently elsewhere. With
  them, `verify` also compares pixels and writes before, after and difference pictures. So run `record` on the branch point first, then `verify`.
- `--only TEXT` draws only forms with TEXT in their name. `list` also names the views that no form shows (main window, splash, help drawer and a few more).
- The layout is the same on another machine: on the RTX 5080 machine 197 of 200 forms matched (2026-12-28). The other three showed values of the
  machine, its memory and its `FF_` variables; since #2465 the tool clears those variables for itself and hides the memory figures.

The same tool on 12.0.5 confirms the U1 list with 166 forms: the layout differs in 7 of them, and nothing there is a fault. New to the list:
User Equation in a narrow window no longer cuts off its editor and its **?** button, and a few symbols are drawn some pixels narrower. The user has
signed off the before and after pictures (2026-12-28).

**U7 result (2026-12-28, #2436).** `ff:Num.Kind` sets width, spinner, display, keys and tooltip of a number field. Lighting & FX, Relief 3D
and the User System sections use it. How to convert a form in U9:

- Add `ff:Num.Kind="Short"` (or another class) and take away `Width`, `MinWidth`, `ShowButtonSpinner` and a stretching alignment. A Count
  field beside a slider also gets `ShowButtonSpinner="False"`. Grid columns that held a fixed width become `Auto`.
- A unit goes into `ff:Num.Unit="°"`, not into the format string. `ff:Num.Scrub` on the label names the field that dragging it changes.
- Bind doubles through `Num.Exact`. Avalonia's own conversion to `decimal` keeps 15 digits.
- Lower the count of the file in `Server.Tests/S2436NumberFieldGuardTests.cs`. Today it lists 640 fields in 42 files.

The field has a text box of its own, so Avalonia never reads the short text back, and typing is taken over on Enter or on leaving the field, not
with every key. `UI.Tests` is a new test project for things that need real controls: focus, keys, mouse and templates, off screen.
Run it beside the big suite: `dotnet test UI.Tests -c Release` (about 45 s with the width tests of #2460).

**U8 result (2026-12-28, #2460).** Home, Command, both Math Plane panels, the section list of the Control Center and the light cards of
Lighting & FX change their layout by styles under a `ContainerQuery`. `SegChoice`, the choice rows and the top bar of the inspector, and
the flag rows of the Command panel use `FlexPanel`. How to convert a form in U9:

- `Container.Name="x" Container.Sizing="Width"` on the panel's root. The styles outside a query are the narrow layout; each
  `<ContainerQuery Name="x" Query="min-width:560">` adds to it. Later ones win.
- What a style shall set must not be set on the control itself. `Grid.ColumnDefinitions` cannot be styled: use `ctl:Adaptive.Columns` and `Rows`.
- `min-width` only. A `max-width` takes whole numbers, so 819.5 would match neither side of a border at 820.
- Name the parts after the panel. A selector also matches the parts of control templates: `Grid#Root` gave every scroll bar three columns.
- Inside a query a selector names the part alone. `.ffr Grid.x` matches nothing there and gives no error.
- `FlexPanel` shares out what is missing equally, also to an item that has no width to give. Such an item needs `Flex.Shrink="0"`,
  or the others stay too wide.
- A container takes the whole width it is offered, so it cannot be a control that is as wide as its content.
- Add both sides of the border to `Tools/FormRegression` before the change, and the panel to `UI.Tests/PanelWidthTests.cs`.

A query uses the width the panel is offered, before its content is measured, so a layout cannot switch itself back. The width tests drag
each panel over each border pixel by pixel, both ways: one change, nothing moves afterwards, same picture from both sides.
`Server.Tests/S2460PanelWidthGuardTests.cs` lists the 11 files that still watch their size, with the reason: drawings, windows that follow
another one, the docked render, card counts of virtualised lists, and the inspector, which builds other controls below 560 px.
The User System sections had no width checks.

Differences to before, all wanted: choice buttons wrap where a combo box stood or a button ran out of its box; the buttons of the top
bar stay on one line and the search goes below them; the flag fields of the Command panel shrink instead of being cut off at 980 px, and
its "…" buttons are whole in a narrow panel. Found on the way: #2461 (no room for the sliders of the inspector from 560 to about 700 px).

**U1 checklist:**

- AvaloniaEdit has no 12.2 build (12.0.0 is the newest and accepts it). ReactiveUI.Avalonia: 12.0.3 also accepts it,
  12.1.9 is the newest of this line; 14.7.1 is an older line for Avalonia 11 (nuget.org, 2026-12-27).
- Bump packages together in `UI.Avalonia.csproj`, `PaletteBuilder.csproj` and
  `PaletteBuilder.Lib.csproj`.
- Search for `StreamGeometry` mutations and replace them.
- Build with warnings as today, then fix new obsoletion warnings.
- Run the targeted UI tests, the visual regression, and a smoke test of every window
  through Control Center › Windows.
- Check the `GpuSurfaceControl` / `NativeControlHost` behaviour on D3D11, D3D12 and
  Vulkan, on the GT 710 box and the RTX 5080 box.
- Update `Docs/Resources-Bibliography.md` → *Direct dependencies* ("Avalonia 12" stays
  correct; note 12.2 where the version matters).
- No batch parity impact.
- **Done when:** the app runs on 12.2.2 on both test boxes, visual regression is clean or
  every difference is explained, and the full suite is green.

### 4U-B — Render surface inside Avalonia (xhigh; 2 suites + HW)

**U-S1 is a go (2026-12-27, #2433), with another U4:** [Render-Surface-Spike.md](Render-Surface-Spike.md). Finished frames are uploaded on Avalonia's
render thread; the shared texture described below is not needed for that. U4 is filed as #2439, which is the text that counts. U5 moved to #1371 (frames that
stay on the card). In U6 a docked form gets a second view of the same frame instead of a shared texture. The native window stays for large views on old cards.
#2437 and #2438 come first. The batch does not need 4U-A.

| Order | ID | Issue | Effort | Notes |
|---|---|---|---|---|
| 1 | **U4** #2439 | `RenderSurfaceView` (upload on Avalonia's render thread) | xhigh | Built 2026-12-28, see [Render-Surface-Spike.md](Render-Surface-Spike.md) §9; the description below is the old plan |
| 2 | ~~**U5**~~ | D3D12 and Vulkan export paths: moved to #1371 | xhigh | Proven in the spike. D3D12 via a shared handle; Vulkan via exportable memory. Parity: same pixels as today's present |
| 3 | **U6** #2467 | Docked studios draw the same frame; dock-driven render size; **Minimise render window** while docked | xhigh | Done 2026-12-29 (PR #2470), see [Docked-Render-Host-Spike-2067.md](Docked-Render-Host-Spike-2067.md), *How it changed*. The window is minimised, not hidden |

**U4 description (before the spike):**

- The renderer writes a keyed-mutex shared texture.
- `ImportImage` runs after checking that `DeviceLuid` matches the renderer's adapter.
- `CompositionDrawingSurface.UpdateWithKeyedMutexAsync` updates the surface.
- The CPU route uses `WriteableBitmap`.
- When the device is lost or the adapter doesn't match, it falls back to `GpuSurfaceControl`.
- Setting: `FF_RENDER_SURFACE=auto|native|composition`, registered in the Environment
  catalogue.

**U6 detail:**

- Owned editors stop minimising with the main window, because the editor no longer needs
  it visible.
- The editor gets its own taskbar button.
- Restore on undock, close or hotkey.

**Tests:**

- A pixel-parity test: composition surface vs native present, same frame.
- Frame-time traces through the existing pacer instrumentation (`Interaction-Trace.md`
  method): latency must not regress at 60 Hz on either box.
- Device-loss fallback.

**HW queue:**

- RTX 5080: D3D11, D3D12, Vulkan.
- GT 710 over RDP *and* local (RDP paces presents, see 2D notes).

**Interactions (see §8):** #1758 (present overlap rework), #1371 (resident present),
#1375 (async kernel overlap) and #1273 (fractional-DPI render scale). Read their current
state first. The surface changes the Present path they measure.

**Done when:**

- The composition surface is the default on both boxes with the same pixels and no
  latency regression.
- The fallback works.
- Help (render settings, Environment switch) is updated.

**If U-S1 is no-go:**

- Skip U4 and U5.
- U6 keeps the mirror, with 12.1's faster bitmap creation, plus the "hide while docked"
  option built on `Hide()` rather than minimise.
- U12–U15 take the **window route** (drawn-decoration owned windows) instead of
  in-window panels.

### 4U-C — Chrome, overlays, pickers, toolbox (high; 1 suite)

| Order | ID | Issue | Effort | Notes |
|---|---|---|---|---|
| 1 | **U11** #2471 | `PanelHostWindow` v2: drawn decorations + `TitleBarDecorations` (Compact / Pin / F1 / Minimise / Close), `WindowCornerPreference` for minis; fold #825 (keep grip-resize across a UI-scale change) | high | F-S. Board 74 |
| 2 | **U12** #2472 | Overlay host on the main render: tool strip (Math Studio), status pills, badges, with backdrop blur | high | Surface route only; window route: n/a. Closes the board 32 deviation |
| 3 | **U13** #2475 | Help drawer in-window (or DrawerPage); retire `HelpDockTether` on the surface route | medium | Board 37 |
| 4 | **U14** #2479 | Movable / pinnable / resizable pickers: `PickerPanelHost` replaces `PickerFlyoutHost.CreateScaled` and `ThemePickerView.Attach`; no fixed 980 × 620 / 1040 × 660; remember position and size per picker; opens compact when the full size would cover > 50 % of the render | high | Board 54. Surface route: in-window panel. Window route: U11 owned window |
| 5 | **U15** #2480 | Floating toolbox: Control Center rail with nested menus built from the Quick Switch command registry; hotkey **B** | high | Board 55. Off at first; the same in every workspace |

**U11 result (2026-12-29, #2471).** `ToolTitleBar` lies in `PanelHostWindow` over the panel, marked for the system with
`WindowDecorationProperties.ElementRole`; `TitleBarDecorations` is `None`, so Avalonia adds no buttons of its own. Windows takes
the bar, the edges and each button for what they are at 80 % to 200 % UI scale (`--toolwindowprobe`). What to know for U12 to U15:

- `PanelHostOptions` heights are the panel's. `PanelHostWindow.TitleBarHeight` comes on top; sizes are saved without it.
- `Content` of the window is the UI scale, then the bar with the panel. For the panel itself use `PanelHostWindow.Panel`.
- Do not set `Topmost` on a tool window; use `Pinned`. Windows takes a window that stops being topmost, its owner and the owner's
  other windows together, and Avalonia is not told. `StayOnTop.Refresh` puts all of them right.
- A change of `Width` or `Height` is a wish only when no `Resized` follows in the same call. Limits of the screen, maximising and
  opening write the same properties. `WindowService.AttachUiScale` keeps them apart for #825.
- Measured on Windows only. Linux and macOS keep the system's bar until someone tries `FF_TOOL_TITLE_BAR=own` there.
- Camera Path and Zoom Path are windows of their own, not panels, and still have the system's bar. (ASCII FX has FF's since #2499.)

**U12 result (2026-12-29, #2472).** `RenderOverlay` lies over the input area of the main window and is transparent for the
pointer, so only controls take it. Math Studio 2D and 3D put their tools there (`DockedRenderFrame.OnRenderWindow`, a
`RenderLayer`), and the status line can lie at the bottom (`StatusPill`). `Glass` is the one look for all of it, docked studios
included, with Avalonia's `BackdropEffect`; it sees the picture through the compositor and follows every frame. What to know for
U13 to U15:

- Ask `RenderLayer.IsShown`, not the settings: the overlay leaves with the native window, in Mini, Toy, Span and ASCII modes, and
  when the picture is smaller than `Needs`. A form needs its other place for that (Math Studio: the row in the panel).
- `RenderOverlay.KeyboardFree` gives the keyboard back to the picture after a click with the pointer. A panel with text boxes
  (U13, U14) must not go through that way.
- What has to lie exactly over the picture uses `RenderSurfaceView.BesidePicture`. `Bounds` is the old size while `PictureMoved`
  is raised; that was #2473.
- Blur costs by the size of the window more than by that of the glass. GT 710, 3440x1288, frames a second in a drag: 31 without,
  16 with. At 1280x719 no difference (the remote screen there turns over 32 times a second, so smaller costs do not show).
  `auto` gives the blur up first and then judges again, before the native window takes over: 29 a second, still drawn by Avalonia.
  Docked views are not judged; there the choice made for the render window holds, or `FF_GLASS_BLUR`.

**U13 result (2026-12-29, #2475).** F1 in the main window opens the help drawer on the right of the picture
(`RenderHelpDrawer`, `RenderOverlay.Side`). Before, it opened the Help Centre there, not a drawer. The Help Centre stays a window,
docked too: a workspace saves it as one, and docked it stands beside the picture without covering it. So `HelpDockTether` stays, for it
and for the drawers of forms. For U14 and U15:

- `RenderOverlay.Side` holds one panel; the layers and the status line get the width that is left. A picker there has to share it
  with help or move it away.
- A `ReactiveCommand` turns its button off while it runs, and the button loses the keyboard. `RenderOverlay` gives it back to the
  button, or to the picture when the button is gone.
- `UI.Tests` sees the internals of `UI.Avalonia` now.

**U14 result (2026-12-29, #2479).** `PickerPanelHost` holds the Type picker, Quick Switch and the Theme gallery, on the picture
(`RenderOverlay.Floats`) or in a borderless window; `PickerFlyoutHost` is gone. What to know for U15:

- `Floats` holds any number of panels, above the layers and beside the help drawer. `FloatRoom` is what they have at 100 % UI
  scale, and `FloatRoomChanged` also tells when the overlay goes on or off. `PickerFrame` is not tied to a picker.
- The host drags by hand: the layer catches the pointer, since the panel may leave the main window during the drag.
- A panel that changes its window builds all of its controls again. The Theme gallery had 5400, and the smoke test on the
  RTX 5080 found the application frozen (GT 710: 9.5 s out, 7 s back). It now builds only the rows in view, 400 controls and
  0.2 s. Long lists in a panel must do the same; the pickers' part of the app probe measures each panel.
- A picker model says how to browse (`IPickerModel`), and `ShellViewModel.NewBrowseUndo` puts the whole view back.
- The pointer hits what was drawn last. A probe that clicks must wait for drawn frames (`Pickers.Drawn`), above all in a
  disconnected remote session, where Windows gives the app about three frames a second.

**U15 result (2026-12-29, #2480).** The toolbox is a control on the picture, or a small owned window with the native one
(`ToolboxHost`). `ShellViewModel.Actions` is the list of actions for it and for Quick Switch. What to know for later:

- A new command gets one line in `BuildActions`, with its section, and is then in both places. Its key is saved with the user's
  shortcuts and must not change.
- `PickerPanels.Section(...)` shows any Control Center section in a panel on the picture.
- A menu takes the keyboard when it opens; `ToolboxHost.GiveBackKeyboard` returns it unless what was picked has taken it.
- In a probe, never call the blocking `Ui(...)` from inside another: it waits for the thread it runs on.

### 4U-D — Long inspectors and numeric rollout (high; 1 suite)

| Order | ID | Issue | Effort | Notes |
|---|---|---|---|---|
| 1 | **U10** #2484 | Bottom drawer (DrawerPage or a resizable pane) for read-only material: Problems · Derived · Symbols · Basins; sticky section headers; rail that follows the scroll; *Changed only* filter | high | Board 73. First host: Physics Lab |
| 2 | **U9** #2485 | Apply Num.Kind and container queries to the narrow-field forms from the audit: Color Theme Editor (9), User Bulb (7), Animation (6), Math Plane 2D (6), Scene (5), Raymarch3D (72 px spinners), Look / Audio / Poster (3 each), Billiards / Discover / Slideshow / VideoZoom / Math Plane 3D (2 each), Advanced (1) | medium | Board 53. Absorbs #1214's field part; Command recipes (board 31 extra) only if the user asks. The narrow layouts of the Scene and Animation Editors are #2462, with the timeline drag bug #2463. Also #2482, the arrow keys in the theme gallery, from the 4U-C smoke test |
| 3 | — | #2270 slices 1–4 (sections collapsible, summarised, host-aware; Launch / Outcomes edits) | high | Already designed (board 52). Checked 2026-12-29: the built view does not cover them. Filed: #2486 U9a (cards that open and close, summaries; Lab and Params form), #2487 U9b (Launch and Integrator to the Launch tab; medium) |

**U10 result (2026-12-29, #2484).** `Controls/BottomDrawer` (tabs, height by dragging or the arrow keys, hide, kept per window in
drawers.json) and `Controls/SectionScroll` (section names that follow the scroll, headers that stay, *Changed only*), both first
used by the Physics Lab. What to know for U16 and #2270:

- `DrawerPage` was not used: it slides a page over the content, and this drawer shares the height with the code.
- A panel tells `SectionScroll` its sections and which settings are changed through `IPanelSections`; `UserSystemSectionsView` has
  the pattern for rows in code (`Can`) and rows that a list makes (`CanWhileShown`). The yellow marks show in the Params form too;
  the names, the headers that stay and the filter do not, because the form scrolls as a whole (#2270).
- A setting put back to its default stays in *Changed only* until the filter is switched, so that no row vanishes under the mouse.
- `BottomDrawer.Notice` is a line that is in view whatever the drawer shows. It lies under the tabs and takes its room from the
  content: above them it pushed the tabs down, and a second click landed on *Apply fix*.
- **Avalonia 12.2.2:** when a grid row changes between `*` and `Auto` and a text in that row changes its width in the same pass,
  the text keeps its old place and is cut off. Give the part that stays an `Auto` row of its own.

**U9 result (2026-12-29, #2485, with #1214, #2461, #2462, #2463, #2482).** The 14 forms of the audit follow the number-field rule,
and the whole 3D raymarch form with its two shared panels. The other params forms, the camera and zoom path editors, the Make
section and the server windows do not yet; the guard test lists them. What to know for later:

- The compact border of Lighting & FX and Relief 3D is 720 px (it was 560): narrower, the section list left no room for sliders.
- The Scene Editor has a layout between one and three columns, from 560 to 1000 px (`SceneEditorView.BuildNarrow`).
- `UI.Tests/SceneEditorWidthTests` checks that no control overlaps another or leaves the window; it can take other forms too.
- **U9a result (2026-12-29, #2486).** `Controls/SectionHeader` is the header of a card that opens and closes; `Controls/SavedLayout`
  keeps such state for each window (drawers.json, sections.json). A view that `SectionScroll` hosts also says how to open a section
  (`IPanelSections.Open`, `Toggled`). The colourings are names in a wrapping row with one text for the chosen one.
- **Avalonia 12.2.2:** a `FlexPanel` gives the free room of a line to its items aligned `Left`, as buttons, combo boxes and check
  boxes are by default. Align the direct children `Stretch`.

### 4U-E — Code-editor shell and the group 1 editors (high; 2 suites: shell + editors)

| Order | ID | Issue | Effort | Notes |
|---|---|---|---|---|
| 1 | **U16** #2491 | Code-editor shell control (F-T): header, DslCodeEditor, problems bar (Apply fix Ctrl+.), docked / floating render, inspector rail, U10 drawer | high | Physics Lab migrates onto it in the same issue (no visual change intended) |
| 2 | **U17** #2492 | Equation Studio: rebuild `UserEquationView` on the shell; Derived maths section / drawer; Newton rows only when used; ⋯ menu | high | Board 63–64. Check that escape r / seed / bail-if / rotation reach `--batch` (`--equation`, `--equation-source`); report a DetectGaps gap or add keys |
| 3 | **U18** #2493 | Sandbox onto the shell, in its own window | medium | Decided by the user 2026-12-29: no language tab in the Equation Studio |
| 4 | **U19** #2494 | Examples picker (was Cookbook) on the movable picker host + Equation Morph panel (A / B pickers, frame strip, t scrub, Output profile line) | high | Board 65. Supersedes #532 and #871; no morph batch flag → DetectGaps gap + #2495 |
| 5 | **U20** | Region Editor | medium | Board 66: thumbnail, stored vs current, theme chips, 3-way Lighting. Folds #256 (animation auto-start opt-out). **Built 2026-12-29 (#2496).** Mapping: a saved override always wins, so the "authoritative" box only matters without one; the choices are *Leave*, *Saved* and *Stock* |
| 6 | **U21** | Watermark Editor | medium | Board 67: library list, image preview, swatch flyouts, placement diagram. #1546 done before. **Built 2026-12-29 (#2497)**: the preview is drawn by the code of the real one; another name renames; `ColorField` (swatch + hex) is there for U22 |
| 7 | **U22** | ColorGen Editor on the shell (DslCodeEditor replaces the TextBox; gradient strip) | medium | Board 68. #523 (warp for algorithmic themes) followed on its own, done 2026-12-30 (PR #2502). **Built 2026-12-29 (#2498)**: the code box knows the ColorGen language; the category is saved now; another name renames; `CodeEditorShell.RenderTop` is the strip above the render |
| 8 | **U23** | ASCII FX panel: typeable values, on-counts, Only on, presets shared with the terminal panel | medium | Board 69. **Built 2026-12-29 (#2499)** in FF's own tool window: `AsciiFxCatalog` (effects, groups, ranges) and `AsciiFxPresetStore` are in Abstractions for the terminal panel. Colour has 9 effects, not 10: *Snap to ANSI-16* is a setting of Quantize. Not docked beside the Terminal view: the window moves and snaps |

**U16 result (2026-12-29, #2491).** `Controls/CodeEditorShell` has the layout of the Physics Lab: code with banner, drawer and
status line, the render docked or in its own window, the inspector, and the keys Ctrl+Enter and Ctrl+. . The Physics Lab is on it
and looks as before; its status line shows from the start now and not only after the first edit. What to know for U17, U18 and U22:

- The host gives the header and the inspector as controls and adds its own drawer tabs after Problems (`Shell.Drawer.Add`). It
  implements `IDockedRenderClient` and passes the two calls on, because `DockedRenderFrame` asks the view it holds.
- The header is the host's own. What Equation Studio and the Lab have in common there is taken out when U17 is built.
- Problems are a list of `CodeProblem`. With `IsHint` the underline is the blue one of a hint, as for C#-style text.
- `Start` puts one page in place of everything, the header too.
- The strip above the render (the gradient of U22) is `RenderTop` since #2498. Language tabs are not needed: Sandbox stays in its own
  window (user, 2026-12-29).

**U17 result (2026-12-29, #2492).** `UserEquationView` is the Equation Studio, built in C# on the shell. The cards with their
one-line summaries, yellow labels and *Changed only* are a shared base, `Controls/SectionsPanel`; the User System sections and
`EquationSectionsView` derive from it. Every command of the old window has a place, and a test compares the list. Where it
differs from boards 63 and 64:

- *Compile + Save* stays a command of its own in the ⋯ menu. It writes a calculator that every later start loads, which a
  plain Save must not do.
- Edits still render by themselves, as before. *Auto-apply* turns that off, and then only Apply renders.
- The Newton section is always there, closed and marked *not used*, because Φ is entered in it. Roots and basin measures show
  only with a Φ.
- Derived maths is a tab of the drawer under the code, where there is room for the typeset equation, and not in the inspector.
- The name list has no *Open from Library…* and no recent ones on top yet.
- Below 560 px, the width at which every studio changes, the code and the inspector take turns. The code is in front at first.

Save writes over the selected equation without a question, so whatever puts another equation into the box has to clear the
selection, as the examples do now. Batch: all settings of the inspector were rendered headless with and without their
`--param` key, and each changes the picture. Skip Jacobian had no key; `UserEquationSkipJacobian` is new and a saved region
keeps it too.

**U18 result (2026-12-29, #2493).** The Sandbox editor is on the shell, in its own window. The two equation editors share
`Controls/EditorHeader` (names, buttons, switches, ⋯ menu; U22 can use it) and `Views/EquationRowsPanel`, the rows of
`IEquationSettings`. Its inspector shows four settings that the Sandbox render always read and only the other editor could set.
Export stays in the ⋯ menu. Sandbox and User Equation use one parser, so the window checks a text itself and passes on only
one that parses; before, a typo and then a pan left the picture empty.

**U19 result (2026-12-29, #2494).** The Examples picker is the picker panel of U14 with `PickerKind.Away`: it belongs to the window
of its button and never goes on the picture. New in `PickerViewModel`, for any picker: a picture in the detail pane, a note, a
code subtitle, and `ShowsAtOnce = false`, where a click only selects. The pictures showed that the examples Lambda and Newton
had always been blank (z₀ = 0 is a fixed point, or divides by 0); they have a start value now.

Morph draws its frames off screen with the poster renderer (`Engine/Export/EquationMorphVideo`) and writes them with the encoder
of the live recordings. Before, each frame was compiled with Roslyn and drawn on the live render. *Show t on render* puts the
blend into the parameters, so a saved region or a poster has what is on screen; `UserEquationViewModel.ShowBlend` puts the
equation back, unless something else replaced it meanwhile. Where it differs from board 65: *Copy as command* gives the picture
at t, because a whole morph has no batch flag (#2495).

### 4U-F — Phase 3 panels: Advanced, Environment, Remote, Server / Cluster (high; 1 suite)

| Order | ID | Issue | Effort | Notes |
|---|---|---|---|---|
| 1 | **U24** #2504 | Remote · Performance · Environment · System (was Advanced) | high | Board 48. Rail, nothing removed; Close Program → Ctrl+Q. Built 2026-12-30 |
| 2 | **U25a** #2505 | Remote hub: Connections (was FF Client) | high | Board 49. Vault first, states, test, certificates. "Server reports" tiles only where the protocol provides them (no build, no worker count). Live Cluster block kept (#2200). Built 2026-12-30 |
| 2b | **U25b** #2506 | Remote renders from the Command panel; the old request form goes | high | Board 49. `--remote` without `--render` takes the ordinary options, sent as one inline region; what a server cannot do is refused by name. Run hands the master password over on standard input. Old render presets open as options. Built 2026-12-30 |
| 3 | **U26** #2508 | TableView foundation (F-U) + Server and Cluster screens (was six windows): workers, jobs, tile map, config with diff | high | Board 50. TableView is read-only; config edits stay rows. Two parts of the Remote section beside the connections; tables are `ctl:ListTable`. Built 2026-12-30, with bug #2509 |
| 4 | **U27** #2510 | Server mode `TrayIcon` (optional) and #71 custom file locations in System | medium | Includes #71. Built 2027-01-01; the icon is off by default |
| 5 | **#2503** | Bug: the Library's *Apply to view* changes a theme's name but not the picture | low | Found 2026-12-30; built 2026-12-30 |
| 6 | **#2512** | Bug: no server badge on the picture's status line; a click on it in the docked bar does nothing | medium | Found and built 2027-01-02, after the smoke test |

Closes #2096 (its design part is done; this is its build).

### 4U-G — Polish, theme and accessibility (medium to high; 1 suite)

| Order | ID | Issue | Effort | Notes |
|---|---|---|---|---|
| 1 | **U28** #2513 | Library list mode (TableView) + Julibrot two-column field gallery when wide | medium | Board 71 gaps for boards 16–20. Built 2027-01-02 |
| 2 | **U29** #2514 | Composition-brush animated previews: palette cycle (Region, Theme gallery), hue cycle and ASCII FX previews | medium | Board 74. Built 2027-01-02. Before: the gallery's and the Region Editor's swatches stood still, the ASCII FX panel had no preview. Now `WarpStrip` draws a turn of the theme on the render thread (a custom visual: no brush of Avalonia's can hold the mix of two rows), and `AsciiFxPreview` steps the effects on a timer, as they have to be calculated. `--rendersurfaceprobe only=previews` with a visible desktop on an RTX 5080: no difference (63.9 and 64.0 frames a second). Open: the same on the GT 710 |
| 3 | **U30** #2515 | Color Theme Editor and User Bulb leftovers: #2118 rest (favourites, Fit, Delete; thumbnails need offscreen renders), Bulb Julia c / Light / Stats viewport toggles; #525 | high | Moved from 3O / 3P. Built 2027-01-02. Before: from 580 to 900 px the settings of the theme editor were squeezed between two fixed columns (30 px wide at 580). Now the previews go under them and the columns can be dragged. *Fit* was dropped: the docked render has the view's own size since #2467 |
| 4 | **U31** #2516 | Accessibility: focus traversal order (pickers, toolbox, Quick Switch); cancel focus on invalid field values; `AutomationProperties.Name` on every F1 target and icon button; **Palette Builder WCAG contrast matrix: replace the green / dark-green / olive / red-brown pass brushes in `PaletteBuilder/Views/InspectorWindow.axaml.cs` with symbol + word + ratio, pass blue, fail yellow** (user, 2026-12-25; board 77); guard tests | medium | Built 2027-01-02. Before: 384 buttons and F1 targets in 228 forms had no name. `SpokenName` gives them one from their text, the label beside them or their tooltip; a test opens every form and fails for a new one without. `InvalidInput` keeps the focus on Tab only, never for the mouse. Tab stopped at every card of the theme gallery (two stops each); it skips them now. Left as designed: Tab in Quick Switch changes the scope (board 4), the toolbox leaves the keyboard to the picture (#2480) |
| 5 | **U-S2 result** | **Declined 2026-12-28 (#2434):** FF stays on the Fluent theme | — | [Fluent2-Theme-Spike.md](Fluent2-Theme-Spike.md). No follow-up issue |

### Character UI (#72) — not in this phase

The user kept #72 in T-INF (2026-12-24). Its design is ready: boards 56–61 and
`Docs/Design/UI-Redesign-2026-11/15-Character-UI.md`, with four suggested slices (admin verbs; `ff admin`; config and
processes; `--batch` progress, `--batch -i`, ASCII HUD). When T-INF reaches #72, file those slices. The ASCII HUD shares
presets with U23, so build it after U23.

### 4U-H — Close-out (medium; 0–1 suite)

- Write "As built" sections in specs 11–17 and the README.
- Final VisualRegression baselines.
- Update the Docs site (`DocSiteGen`).
- Tick the epic and close it.
- Re-scope #75 (Avalonia code review / reduction): after this phase it reviews the new
  code, and dead workarounds go (`NativeMouseForwarder` paths, tethers) on the surface
  route.

---

## 5. Additions to Phase 4 (research spikes, §8.1)

| Order | Spike | Output | Unblocks |
|---|---|---|---|
| 11 | **U-S1** Render surface via composition GPU interop | go / no-go, numbers, design note in `Docs/Technical/` | 4U-B, and the surface route of 4U-C |
| 12 | **U-S2** Fluent2 under the Redesign tokens | Visual-regression diff, list of broken templates (NumericUpDown, ComboBox, SplitView), colour-rule check, adopt / decline | 4U-G |

**U-S1 checks:**

1. GPU interop is available on the Windows backend in use, and `DeviceLuid` matches the
   renderer's adapter on the GT 710 and the RTX 5080.
2. A D3D11 keyed-mutex round trip at 60 fps, with latency against today's present.
3. D3D12 and Vulkan feasibility.
4. A device-lost fallback at run time.
5. Linux / X11 (`FracturingFog.App`) as a later note.

Effort: xhigh. Output is a probe in `Probes/` plus a row in `Probes/README.md` (#1468
rule).

**U-S2:** effort medium. A probe branch only; no merge.

Both spikes add only docs and probes, so they need targeted tests, the guard and the help
checks; no full suite unless engine code changes.

---

## 6. Order and dependencies

```
U1 ─┬─ U2
    ├─ U7 ─ U8 ─┬─ U9 ─ (#2270 slices)
    │           ├─ U10 ─ U16 ─┬─ U17 ─ U18
    │           │             ├─ U19 (needs U14 host)
    │           │             ├─ U22
    │           │             └─ (#2220, #355 after)
    │           ├─ U20, U21, U23
    │           └─ U24 ─ U25 ─ U26 ─ U27
    ├─ U11 ─┬─ U14 ─ U15
    │       └─ (#825 folded)
    └─ (U-S1 go) ─ U4 ─ U5 ─ U6 ─ U12 ─ U13
U28–U31 after U8 / U11; U-S2 any time after U1. Character UI: T-INF.
```

Batch order: **4U-A → 4U-B** (only if U-S1 = go; otherwise skip to 4U-C on the window
route) **→ 4U-C → 4U-D → 4U-E → 4U-F → 4U-G → 4U-H (close-out).**

**Size:** about 31 issues in 8 batches. That is about 10 full suites (two each for 4U-A,
4U-B and 4U-E).

**HW queue additions (§8.3):**

- U-S1 and U4–U6 on the RTX 5080 and the GT 710 (local and RDP).
- U1 smoke on both boxes.
- U2 visual sign-off (user's eyes).

---

## 7. Filing plan (per the brainstorm rules)

1. File the **epic**, with this batch list as "not filed yet" items.
2. File **U-S1**, **U-S2** and **U1**, **U7** (the next slices). Record the user's
   placement override in the sequence doc §9.4.
3. File each later batch's issues when the batch before it closes. One or two batches
   ahead at most.
4. **Consolidation:** the pack's earlier "suggested issues" map onto these IDs. Don't file
   them separately.

| Pack | Suggested issue | Becomes |
|---|---|---|
| 11 Phase 3 | Performance · System · Environment | U24 |
| 11 | Remote hub | U25 |
| 11 | Server / Cluster | U26 |
| 11 | Tray / file locations | U27 |
| 12 #2270 | Sections (4 slices) | U9a–U9d (or close) |
| 12 | Num.Kind rule | U7 |
| 13 | Movable pickers | U14 |
| 14 | Floating toolbox | U15 |
| 15 CUI | 6 issues | Not in Phase 4U: four slices under #72 when T-INF reaches it |
| 16 Group 1 | Shell | U16 |
| 16 | Equation Studio | U17 |
| 16 | Sandbox | U18 |
| 16 | Examples + Morph | U19 |
| 16 | Region | U20 |
| 16 | Watermark | U21 |
| 16 | ColorGen | U22 |
| 16 | ASCII FX | U23 |
| 17 Avalonia | Bump | U1 / U2 |
| 17 | Surface spike | U-S1 |
| 17 | Container queries | U8 |
| 17 | TableView | U26 / U28 |
| 17 | Drawn decorations | U11 |
| 17 | Bottom drawer | U10 |
| 17 | Composition brushes | U29 |
| 17 | Fluent2 | U-S2 |
| 17 | Accessibility | U31 |

---

## 8. Impact on existing UI issues

### 8.1 Phase 3 UI batches (3O, 3P): move, keep or close

3O and 3P run in Phase 3, before this phase. Without changes, several of their items
would be built on the old layouts and rebuilt here. Recommendation:

| Issue | Today | Impact of Phase 4U | Recommendation |
|---|---|---|---|
| #2096 Phase 3 design review | 3P | Design done (boards 47–50) | Close as designed, or keep it as the tracking issue for U24–U27 |
| #2270 User System sections + narrow fields | 3P | Design done (51–53); sections built (`UserSystemSectionsView`); numeric rule not built | Check what the built view covers. File the rest as U9a–U9d; the numeric part is U7 / U9 |
| #1214 Kleinian Parameters reorg | 3P | Numeric rule + container queries; the sphere table stays editable (TableView is read-only) | **Move to 4U-D** (after U7) |
| #532 Equation Morph UI adjustments | 3P | Superseded by the Morph panel (board 65) | **Fold into U19**; close with it |
| #871 Morph video function | 3P | Output profile line in the Morph panel | **Fold into U19** |
| #2220 Math Plane code editor (DSL editor parity) | 3P | Built on the code-editor shell | **Move after U16** (4U-E tail). **Built 2026-12-29** with `DslCodeEditor` in the scene-text pane, not the whole shell: a scene has its panel and render beside it already. `MathPlaneSceneLanguage` (Abstractions) holds colours, completion and marks for both grammars |
| #525 Color Theme Editor component adjustments | 3P | Overlaps #2118 and board 12–13 as built | **Move to U30**; check against #2068 first |
| #523 ColorGen warp | 3P | Feature, but lives in the editor rebuilt by U22 | **Keep, after U22**. **Built 2026-12-30**: the ColorGen editor says under its strip what Warp does with the text |
| #872 Random theme generator | 3P | Unaffected (a generator option) | Keep in 3P |
| #1438 Julia Morph / Explore enhancements | 3P | Partly the toolbox and Discover; read the body | Keep in 3P for the engine parts; UI parts follow U15 |
| #2118 Theme Editor thumbnails, favourites, delete | 3O | Same editor; thumbnails need offscreen renders either way | **Move to U30** |
| #2111 Control Center follow-ups (region thumbnails, filters, Look counts, Lighting & FX …) | 3O | Container queries, FlexPanel, toolbox share the registry | Keep in 3O if started; otherwise move to 4U-G |
| #1276 Split FractalParamsView per type | 3O | Superseded by #2072 (one form per template, built) | **Close as superseded** (the sequence doc already flags this) |
| #825 UI scale: keep grip-resize of Status / Toolbar windows | 3O | Tool-window chrome changes in U11 | **Fold into U11** |
| #256 Region editor: animation auto-start opt-out | 3O | Region Editor rebuilt in U20 | **Fold into U20** |
| #1245 Global animation pause / stop shortcuts | 3O | Unaffected; uses the Quick Switch registry the toolbox reads | Keep in 3O |
| #780 Asset Manager per-asset import / export | 3O | Asset Manager replaced by the Library (#2070 / #2071) | **Check and close** if the Library's actions cover it |

**Approved by the user, 2026-12-24.** 3O is now #2111, #1245, #780 (check) and #2361; 3P is #872 and #1438.
Appendix A of the sequence doc carries the new batch codes.

### 8.2 UI issues still open when Phase 5 starts

| Issue | Batch | Impact | Recommendation |
|---|---|---|---|
| #72 CLI admin program | T-INF | Designed (boards 56–61) | Stays in T-INF (user, 2026-12-24); file its four slices from `15-Character-UI.md` when the track reaches it |
| #75 Avalonia code review / reduction | T-INF | Many views replaced; workaround code may retire | Do **after** 4U-H (close-out); re-scope to the new code |
| #71 Custom file locations | T-INF | Lands naturally in System (U24 / U27) | Move to 4U-F, or keep in T-INF and build on U24's System section |
| #355 C++ codegen export UI on the four dialogs | T-INF | Three of the four dialogs are rebuilt (U17, U18, U22; User Bulb unchanged) | Keep after #351–#354; update its body to target the shell's ⋯ menu |
| #1279 Bézier curve editor | T-3D | Timeline is custom-drawn; unaffected by the bump | Keep; could use the U10 drawer for the curve pane |
| #1280 Rack-focus preset | T-3D | Unaffected | Keep |
| #1281 HDRI sky yaw lane | T-3D | Unaffected | Keep |
| #191 Poster tile rendering | T-3D | Engine work | Keep |
| #1526 Ray-path inset for Wada spheres | T-3D | An overlay on the render: easier on the surface route | Keep; build after U12 if the surface route is taken |
| #1523 Billiard Rays hover-a-pixel rays | 3M | Overlay on the render | Keep in 3M on today's inset / mirror; revisit if 4U-B lands first |
| #1528 Billiard layout editor (undo, snap, typed positions) | 3M | Typed positions use Num.Kind | Keep in 3M; adopt U7 when it exists |
| #1546 Watermark enhancements | 3N | Same editor as U21 | Keep in 3N for the render side; editor UI follows U21 |
| #2027 Live AA samples override in the Control Center | 3N | Unaffected (one row) | Keep |
| #1210 Command builder: benchmarks and test suites | 3N | Same catalog the `--batch -i` builder uses (U35) | Keep; U35 picks it up |
| #1273 Fractional-DPI render scale onto ViewCamera | PARK | The surface route changes how the render is sized and scaled | Re-evaluate in U4; may unpark or close |
| #2178 Orientation audit | PARK | Unaffected | Keep parked |
| #117 macOS eyedropper | T-INF | Unaffected | Keep |

**Non-UI issues that the surface work touches.** These sit in the present path and must
be re-read before U4:

| Issue | Batch | Note |
|---|---|---|
| #1758 Overlap next calculation with Present | 2D rework (`perf/present-overlap-1758`) | Settle it before U4 (or close as no-go per its measurements); U4 replaces the Present path |
| #1371 Present GPU-coloured frames from the GPU (D3D11 resident present) | T-GPU | **Synergy**: the shared texture *is* a resident present. Fold the D3D11 part into U4 / U5, or schedule it right after |
| #1375 Async kernel calls + double-buffered outputs | T-GPU | Keyed-mutex sync changes the buffer handoff; measure after U4 |
| #1350 G-buffers on the device | T-GPU | Independent, but uses the same "keep data on the GPU" pattern (F-L) |
| #2325 / #2326 Cancel latency, DynamicResolution level 0 | Intake | Measure again after U4 (present timing changes) |
| #2332 / #2333 Synchronous repaint on edits; unpaced `Trigger()` | Intake (next interactivity batch) | Independent; composition brushes (U29) take colour-strip previews off the UI thread, which helps #2332's symptoms but doesn't fix the cause |

---

## 9. Risks

| Risk | Mitigation |
|---|---|
| Composition interop slower than the native swap chain, or adapter mismatch on hybrid laptops | U-S1 gate; `FF_RENDER_SURFACE=native` fallback; runtime fallback on device loss |
| DX12 instability (#375) returns through a new path | D3D11 first (U4); D3D12 only in U5 with HW sign-off |
| 12.1 default changes alter pixels in the UI (not the render) | U2 visual regression before any new view lands |
| Companion packages lag 12.2 | Check their releases before U1; pin and hold U1 if a 12.2 build is missing |
| Fluent2 breaks the Redesign look or the colour rules | It is a spike (U-S2); decline is a valid result |
| Phase too long, Phase 5 delayed | 4U-G items can join Phase 5 debt batches |
| Help drift across about 35 UI changes | Help checks per issue; `DocSiteGen --check` in CI |

---

## 10. Done when

- FF runs on Avalonia 12.2.2.
- Boards 47–55 and 62–69 are built (56–61 follow in T-INF).
- The "As built" gaps in board 71 are closed or explicitly moved.
- The main render carries Avalonia overlays (surface route), or the window route is
  complete.
- Every form follows Num.Kind and container queries, with guard tests.
- Help, the docs site and the design pack's "As built" notes are current.
- The epic is closed, and §9 of the sequence doc records the phase.

---

## Sources

The plan relies on Avalonia's own release notes and API documentation for 12.0–12.2
(composition GPU interop, TableView, container queries, drawn decorations, FlexPanel,
composition brushes, Fluent2). See
`Docs/Resources-Bibliography.md` → [Avalonia 12.x documentation](../Resources-Bibliography.md#avalonia-12x-docs).
Design inputs: `Docs/Design/UI-Redesign-2026-11/` (specs 11–17).

## After this phase: Palette Builder (T-PAL)

Palette Builder's redesign (boards 75–80, `Docs/Design/UI-Redesign-2026-11/18-Palette-Builder.md`) is a Phase 5
track, T-PAL (user, 2026-12-25). It reuses F-R, F-S, F-U and F-Q from this phase. Only its contrast-colour fix is
done here, in U31.
