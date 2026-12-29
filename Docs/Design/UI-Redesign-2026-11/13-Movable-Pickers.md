# Movable pickers: Region / Type picker and Theme gallery

This comes from a user request; no issue has been filed yet. Board 54 is on the design
canvas. Back to the [pack README](README.md).

![Board 54](images/54-PickerMove.png)

## Today

- The shared picker (`PickerFlyoutView`) and the Theme gallery (`ThemePickerView`) are
  `Flyout`s built by `PickerFlyoutHost.CreateScaled`. The shared picker is used by:
  - the Type picker and its "Regions for this type";
  - Quick Switch, including regions.
- The picker is a fixed 980 × 620 (720 × 520 compact) and the gallery 1040 × 660.
- Both are anchored to their button and close on any outside click. They can't be moved
  or resized.
- On small render windows they cover almost the whole render.

I took "Finder Region selection" to mean this picker; please confirm.

## Decisions

- **Move.** A 26 px header with a grip lets you drag the picker anywhere.
  - Dragged outside the main window, it becomes a small owned tool window, like the Help
    drawer.
  - It edge-snaps to the render window (`EdgeSnapBehavior`).
- **Resize.**
  - A corner grip, minimum 320 × 300.
  - Below about 640 px wide, the picker drops its rail and detail pane and shows the
    compact list Quick Switch already uses.
- **Opens to fit.** If the full size would cover more than half the render, the picker
  opens compact beside its button, on the side with more free space.
- **Pin = browse mode.**
  - A pinned picker stays open; ↑ / ↓ apply the highlighted entry live.
  - Enter keeps the entry; Esc restores the value from before the picker opened.
- **See-through.** A pinned picker fades to 35 % while the pointer is over the render.
- **Remember.**
  - Position, size and pin state are saved per picker (`WindowSizeMemory`).
  - A saved position that is off the visible screens is pulled back on.

## Avalonia notes

- A new `PickerPanelHost` replaces `PickerFlyoutHost.CreateScaled` for the Type picker,
  Quick Switch and the Theme gallery.
  - Unpinned: a `Popup` (light dismiss) with a header. Dragging the header moves the popup
    offset.
  - Torn off or pinned: a borderless owned `PanelHostWindow` (`SystemDecorations` none,
    `BeginMoveDrag` on the header, a resize grip).
  - Both draw above the native render surface.
- Keep the per-popup UI-scale `LayoutTransform`. Replace the fixed Width / Height with
  MinWidth / MinHeight, with `PickerViewModel.Compact` switching at 640 px.
- Pin / browse reuses the existing `PickerViewModel` highlight and `ChooseHighlighted`;
  add Revert-on-Esc.
- Help: the picker help pages get a "Move, pin and resize" paragraph (help rule).

## As built (#2479)

`PickerPanelHost` with one `PickerFrame` for both places. On the picture it is a control in `RenderOverlay.Floats`,
not a popup. Pinned pickers stay on the picture too; a window is only for a picker that was dragged out, or when
Avalonia does not draw the picture. The drag is FF's own, not `BeginMoveDrag`, because the panel changes its place
in the middle of it. Regions have no picker of their own yet: they are found with Quick Switch (`r:`).

## Suggested issue

Movable, resizable, pinnable pickers (Type / Region picker, Quick Switch, Theme gallery).
Effort: medium.
