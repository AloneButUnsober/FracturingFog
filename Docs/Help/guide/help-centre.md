---
id: guide/help-centre
title: Using Help
aliases: [Help Centre, Help window]
category: guide/using
contexts: [help.centre]
related: [Help/_Index.md, User/Keyboard-Shortcuts.md]
types: []
---

# Using Help

**Help…** on the render window's right-click menu and the toolbar's **Help** button open the Help
Centre: one window for every help page, user guide, technical note and the release notes. A second
request reuses the open window and adds a step to its history. **F1**, **Shift+F1**, right-click
and a form's **?** button give help for the control or form you are on (see
[Help where you are](#help-where-you-are) below).

## Finding a page

- The tree on the left groups every page: **Start here**, **Guides by task**, **Fractal library**,
  **History & people**, **Reference**, **Technical**, **Release notes** and **About & hardware**.
  A number beside a group is how many pages it holds.
- **Search** (Ctrl+F) looks through every page title, heading and older page name as you type.
  Use the arrow keys to move through the results, Enter to open one, and Esc to close the list.
  Each result shows where it sits in the tree.
- **Back** and **Forward** (Alt+Left / Alt+Right, or the mouse's side buttons) walk the pages you
  opened. **Home** opens the About page.

## Reading a page

- The line above the page shows where it sits in the tree.
- **On this page**, on the right, lists the page's sections. Click one to jump to it; the one you
  are reading is highlighted as you scroll.
- **In the app** offers what the page is about: a fractal page switches to that fractal and opens
  its Params; some pages open a form such as the Color Theme Editor.
- **Related** lists other pages on the same subject.
- **A−** and **A+** make the text smaller or larger.

## Sharing and the web version

- **Open in browser** opens the same page on the documentation site, at the same section. The
  site is built by `Tools/DocSiteGen` into `Docs/site`. The Help Centre uses that folder when it
  finds one above the program; set `FF_HELP_SITE` (Control Center → System → **Environment**) to
  a folder or a web address to use another copy. With neither, the page opens on GitHub. The
  site has the same pages, groups and section links as the Help Centre.
- **Copy link** copies the page's path and section (for example
  `Help/library/3d-4d/mandelbox.md#the-two-folds`), ready to paste into a Markdown link in the docs.

## Docking

**Dock** turns the Help Centre into a full-height panel beside the main window: against its right
edge, or its left edge when the screen has no room on the right. It has a slimmer tree, no
right-hand column, and its header buttons wrap onto a second row; it follows the main window when
that moves or changes size. If you drag the docked panel, it keeps that place relative to the main
window. Only when the main window fills the screen does the panel sit over the render's right
edge. **Undock** puts it back where it was, at the size it was.

## Help where you are

Help knows which control, section and form you are on (#2093).

- **F1** shows help for the control that has focus, or the one under the pointer. When that
  control has no help of its own, F1 uses its section, then its form; on a form about the current
  fractal (Params, Control Center → **This fractal**) it then opens that fractal's page in the
  library. It never ends on an empty page: with nothing else, it opens Help home. In the main
  window, F1 over the render opens the current fractal's page, on the picture itself
  ([The help drawer](#the-help-drawer)), and F1 again closes it.
- **Shift+F1** is *What's this?*: every control with help gets a dotted yellow outline and the
  pointer becomes a question mark. Click one to read its help instead of using it. Esc, or a click
  outside the outlines, cancels.
- **Right-click** a control with help: its menu starts with **? Help on '…'** (F1), and its own
  items (reset, animate, bind to audio and so on) stay below. A control or form background with
  help but no menu of its own gets a menu with just that item.
- **?** in a form's header opens help on that form. In Relief 3D and Lighting & FX each section
  has its own **?**. In the Control Center the **?** beside **Detach section** opens help on the
  section showing.
- A tooltip on a control with help ends with **F1 · More help**.

### The help drawer

In a form, help opens in the **drawer**: a narrow window beside the form (inside the form's right
edge when the form is too wide for the screen), which follows the form as it moves. The drawer
loads the whole guide and scrolls to the section, so the guide's links work. Above the text, a
small table says what the control is: its name, its range and default where known, the batch flag
that sets the same value, and its shortcut.

- **Open full guide** opens the guide from the top in the Help Centre; **Open in Help Centre**
  opens it at the same section.
- **‹ ›** step back and forward through what the drawer has shown.
- **Pin** keeps the drawer following focus: tab through the form's controls and it shows help for
  each one.
- **×** or Esc closes it. It also closes with its form.

In the main window the drawer lies on the right of the picture (#2475). The picture beside it
still pans and zooms, and the keyboard stays with the picture until you click in the drawer.
Drag the drawer's left edge to change its width, which is remembered. Math Studio's tools and the
status line move left to make room. **Open in Help Centre** closes the drawer.

F1 there opens the Help Centre instead when the Help Centre is already open, when the picture is
smaller than 560 by 240, in Mini, Toy, Span, Terminal and side-by-side mode, and when
[the native window shows the picture](control-center.md#who-shows-the-picture). There is one
drawer at a time: help for a form takes it to that form.

### Follow focus

**Follow focus** in the Help Centre's header turns it into a help panel for the other windows:
while it is on, the Help Centre shows help for whatever control has focus in them. Above the tree
it shows where focus is, **For the current fractal** (the current fractal's library page) and
**On this form** (the controls and sections with help on that form). Docked beside the main
window, it makes a help column you can keep open while you work. A workspace remembers the Help
Centre with the rest of the windows: where it was, docked or not, Follow focus, and the page.

## See also

- [Help pages: how they are written](../_Index.md)
- [Keyboard shortcuts](../../User/Keyboard-Shortcuts.md)
