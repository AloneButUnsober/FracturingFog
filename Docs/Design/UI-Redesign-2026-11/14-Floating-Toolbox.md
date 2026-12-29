# Floating toolbox over the main render

This comes from a user request, filed as #2480. Board 55 is on the design
canvas. Back to the [pack README](README.md).

![Board 55](images/55-Toolbox.png)

## Idea

- **Icon column.** A small column over the main render shows the Control Center rail:
  same sections, same icons, same order.
- **Menus.** Clicking an icon opens a menu of that section's actions. A › opens a nested
  list (Discover › Find › Julia morph); picking an item runs it.
  - Items that don't apply to the current fractal type are dimmed, as in Discover today.
- **Panels.**
  - "Open … panel" shows the real section, in its compact layout, beside the column.
  - "Pop out" turns it into a detached section window (existing detach feature).
- **Shortcuts.** Right-click any menu item and choose "Add to toolbox" to pin it below a
  divider.
- **Moving and collapsing.** Drag the grip to move the column; it edge-snaps and stays
  attached to the main window. ‹ collapses it to a single icon.

## Feasibility

It's feasible, with one constraint. The main render is a native GPU surface
(`GpuSurfaceControl`), so normal Avalonia controls can't draw over it (see the
Docked-Render-Host spike, #2067). Math Studio's tool strip can overlay because Math Studio
shows a *mirror* of the render.

So the toolbox must be a small borderless owned window kept over the render, the same way
the MiniMap (`MiniWindowTether`) and the floating toolbar (`ToolbarWindow`) already work.
Its menus are popups, which also draw above the native surface. No GPU-level change is
needed.

## Avalonia notes

- **`ToolboxWindow`.**
  - Borderless, owned by `MainWindow`, tethered with `MiniWindowTether` (anchor plus a
    remembered user offset).
  - Hidden while the main window is minimised.
- **One source for menu items.**
  - A `MenuFlyout` per icon, built from one action list per section.
  - Reuse the command registry behind Quick Switch's "&gt;" scope and the existing
    commands (e.g. `JuliaMorphCommand`).
  - This keeps the toolbox, the Control Center and Quick Switch in step.
- **Panels.** Host the existing section views. Pop out goes through
  `ControlCenterDetachService`.
- **Settings.**
  - Show toolbox (on/off), which side, and the shortcut list, saved per workspace.
  - A hotkey still needs choosing: M, T, R and V are already taken.
- **Help.**
  - A `toolbox` help topic.
  - F1 on an item opens its section's page.
  - Update the related help pages (help rule).
- **Batch parity.** The toolbox only runs existing commands, so nothing new becomes
  live-only.

## Open questions

1. Should the toolbox be on by default, or turned on in Settings / Windows?
2. Should it be offered in all workspaces, or only where the Control Center is closed?
3. Shortcuts: per workspace, or global?

## As built (#2480)

- **Place.** Since #2472 controls can lie on the picture, so the toolbox is one (`ToolboxView` in `RenderOverlay.Floats`).
  Only while the native window shows the picture is it an owned window; both are `ToolboxHost`'s.
- **Actions.** `ShellViewModel.Actions` is the one list, with a section and an optional nested menu for each. Quick Switch's `>`
  scope reads it too and grew from 20 commands to all of them. A new command goes there, not into a menu.
- **Panels.** The section views in the panel of #2479 (`PickerKind.Section`), pinned at first.
- **Open questions, as decided:** off at first; offered in every workspace; place and shortcuts are global. The key is **B**.
- Not built: menu items that change with a selection (a list of regions or themes); those lead to the pickers.

## Suggested issue

Floating toolbox over the main render: icon column, nested section menus, section panels,
pinned shortcuts. Effort: medium.
