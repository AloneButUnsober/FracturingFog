# Phase 3: Advanced, Environment, Remote rendering

This phase is tracked in [#2096](https://github.com/AloneButUnsober/FracturingFog/issues/2096).
Boards 47–50 are on the design canvas. Back to the [pack README](README.md).

| # | Board | Image |
|---|---|---|
| 47 | Audit of Advanced, Environment, FF Client, and Server / Master / Cluster | [images/47-P3Audit.png](images/47-P3Audit.png) |
| 48 | Performance · System · Environment (replaces Advanced), full and compact | [images/48-P3AdvancedEnv.png](images/48-P3AdvancedEnv.png) |
| 49 | Remote rendering hub, Connections tab (replaces FF Client), plus the locked state | [images/49-P3Remote.png](images/49-P3Remote.png) |
| 50 | Remote rendering hub, server and Cluster tabs (replace six windows), plus Master settings | [images/50-P3Cluster.png](images/50-P3Cluster.png) |

## What the audit found

- **Advanced is a drawer of unrelated things.** One scroll mixes:
  - Remote Rendering (the Server… and Client… buttons);
  - GPU and performance settings;
  - System (App Settings, FFmpeg, OIDN, AppData, Help, Close Program);
  - the deep-zoom bypass diagnostics, with nothing marking them as test-only.
- **Environment has ten buttons for one list.** Text boxes are used even for on/off
  switches. Which changes need a restart shows only in a status line.
- **FF Client does three jobs in one form:** unlock the vault, manage connections and
  build a render request.
  - The render request duplicates the Command panel with fewer options (mode, fractal,
    region, theme, size, poster inches / DPI, video seconds / fps).
  - Connection and certificate health stay invisible until a request fails.
- **Server and cluster span six windows**, chained by buttons:
  - Server Admin → Cluster Dashboard → All Jobs → Job → Worker, and Server Admin → Master
    Config.
  - Status is plain numbers: uptime in seconds, "Done %" as text, heartbeat age.
  - Kill / Quiesce / Restart sit beside Refresh with the same weight.
  - The master limits have no units.

## Key decisions

- **Split Advanced** into four Control Center sections:
  - **Remote**;
  - **Performance**: GPU, deep-zoom route, preview / 3D, and Diagnostics, collapsed and
    marked "for testing only", with a rail dot while any bypass is on;
  - **Environment**;
  - **System**: App settings, FFmpeg, OIDN, AppData.

  Nothing is removed. Close Program moves to Ctrl+Q and the window menu.
- **Environment:**
  - Rows come from `EnvVarCatalog`. Booleans are switches.
  - A ⟳ badge marks switches that need a restart. Board 48 shows a restart flag per
    switch; if the catalog has no such flag yet, adding one is part of this slice.
  - One pending-changes bar: Save and restart / Save / Discard.
  - Recipe actions move into a ⋯ menu.
- **One Remote rendering hub** with three tabs: Connections, This computer as server, and
  Cluster.
  - The existing view models carry over.
  - Worker detail opens as a side sheet. Master settings open as a flyout, with units and
    plain names.
- **Render requests come from the Command panel** with Remote render on (#2086). The old
  client render presets migrate to Command recipes.
  - Before the old form goes, check that every one of its fields has a flag (batch
    parity).
- **Status shows a dot and words**, never red vs green:
  - blue = healthy / running, orange = busy, grey = idle / untested, yellow = needs
    attention.
  - Jobs get progress bars; workers get CPU bars.
  - Lists refresh automatically, with a pause toggle.
  - Force actions (Kill) sit in ⋯ with a confirm.
- **Security is unchanged.**
  - Vault unlock comes first, and certificate passwords are never shown.
  - Test connection uses the same mutual-TLS handshake as a render.
  - Certificate expiry is read from the files already loaded.
  - The Connections board's "Server reports" tiles appear only where the protocol already
    provides the data.
- **Help keys:** `cc.performance`, `cc.system`, `cc.environment`, `remote.connection`,
  `remote.server`, `remote.cluster`.

## Avalonia notes

- Split `ControlCenterSections/AdvancedSectionView` into `PerformanceSectionView` and
  `SystemSectionView`. Add a Remote section.
- `RemoteRenderingView` replaces `FFClientView`, `ServerAdminView`, `MasterConfigView`,
  `ClusterDashboardView`, `JobListView`, `JobDetailView` and `WorkerDetailView`. The view
  models stay.
- New small `StateDot` (dot + text) control.
- Numeric fields follow the [numeric-field rule](12-UserSystem-Sections-and-Numeric-Fields.md):
  Count / Big classes, with units.

## Open questions

1. Does the environment catalog already know which switches need a restart?
   *It does: `EnvVarEntry.RequiresRestart`. All but `FF_HELP_SITE` need one (#2504).*
2. Should the client keep a minimal "send current view" button, or is the Command panel
   always the route?
   *Decided in #2506: the Command panel is the route; Remote gets a button that opens it with the live view.*
3. Does the server protocol report jobs in flight, worker count and build, so the
   Connections tab can show them?
   *Jobs running, done and failed, time running and longest job: yes. Build: no. Workers: only with an admin
   certificate, so they stay in the Cluster tab (#2505).*
4. Should a pinned cluster status (state, in-flight count, active job progress) show in
   the status bar?

## Suggested issues

1. Control Center: split Advanced into Performance + System, with Diagnostics framing.
2. Environment section: switch rows, restart badges, one pending-changes bar.
3. Remote rendering hub: Connections tab, vault-first flow, certificate health, render
   via the Command panel, and preset migration.
4. Remote rendering hub: server and Cluster tabs (status tiles, worker cards, jobs with
   progress, tile map, Master settings flyout).
