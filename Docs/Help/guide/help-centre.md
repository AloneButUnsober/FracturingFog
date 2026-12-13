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

**F1**, **Help…** on the render window's right-click menu, and the **?** button on a form all open
the Help Centre: one window for every help page, user guide, technical note and the release notes.
A second request reuses the open window and adds a step to its history.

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
  a folder or a web address to use another copy. With neither, the page opens on GitHub.
- **Copy link** copies the page's path and section (for example
  `Help/library/3d-4d/mandelbox.md#the-two-folds`), ready to paste into a Markdown link in the docs.

## Docking

**Dock** turns the Help Centre into a full-height panel beside the main window: against its right
edge, or its left edge when the screen has no room on the right. It has a slimmer tree, no
right-hand column, and its header buttons wrap onto a second row; it follows the main window when
that moves or changes size. If you drag the docked panel, it keeps that place relative to the main
window. Only when the main window fills the screen does the panel sit over the render's right
edge. **Undock** puts it back where it was, at the size it was.

## See also

- [Help pages: how they are written](../_Index.md)
- [Keyboard shortcuts](../../User/Keyboard-Shortcuts.md)
