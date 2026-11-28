# Phase 3 — later review: Advanced, Environment, Server and Client

Tracked in [#2096](https://github.com/AloneButUnsober/FracturingFog/issues/2096). This is a
placeholder for a **later review and analysis**, not implementation yet. No boards exist.
Back to the [pack README](README.md).

## Scope

| Area | View(s) | Today (inputs / buttons, from the AXAML) |
|---|---|---|
| Control Center **Advanced** | `ControlCenterSections/AdvancedSectionView` | 6 / 10 |
| Control Center **Environment** | `ControlCenterSections/EnvironmentSectionView` + `EnvironmentPanelViewModel` | 5 / 3 |
| **Client** | `FFClientView` | 35 / 11 |
| **Server admin** | `ServerAdminView` | 10 / 12 |
| Cluster | `ClusterDashboardView`, `JobListView`, `JobDetailView`, `WorkerDetailView` | 3 / 5, 3 / 3, —, 0 / 5 |
| Distributed master | `MasterConfigView` | 9 / 4 |

## Method (same as phases 1 and 2)

Audit board → mockups (full size and compact) → Avalonia notes → issues, then add the
results to this pack as new area files.

## Starting questions

- How these surfaces fit the Control Center sections and Workspaces.
- Connection and certificate flows (mutual TLS, vault) and first-time setup.
- Job and worker status shown visually rather than as text.
- The environment prefix in the Command builder (#1672).
- Help topics and pages for every one of these forms (#2093, #2094).
