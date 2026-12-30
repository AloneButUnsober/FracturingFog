---
id: guide/server-admin
title: Server Admin
aliases: [ServerAdminText, Server Admin]
category: guide/client-server
contexts: []
related: [User/ServerAdmin-Guide.md]
types: []
---
# Server Admin

The Server Admin dialog manages the **local** `--server` render worker. Since #2226 the facts live in
one place, the [Server Admin guide](../../User/ServerAdmin-Guide.md); this page points into it, section by section.

## Server Admin Dialog

What the dialog is, how to open it, and why it manages only the local server:
[1. Overview](../../User/ServerAdmin-Guide.md#1-overview) and [3. Server Admin Dialog](../../User/ServerAdmin-Guide.md#3-server-admin-dialog).

## Sections

Status, Lifecycle, Bind / Port, Limits, Rate limit, TLS hardening, Paths, Stale sweep, and what Apply
and Cancel do: [3. Server Admin Dialog → Sections](../../User/ServerAdmin-Guide.md#sections). Each setting in depth:
[7. TLS Hardening](../../User/ServerAdmin-Guide.md#7-tls-hardening), [8. Rate Limiting + Concurrency](../../User/ServerAdmin-Guide.md#8-rate-limiting--concurrency),
[9. Resource Limits](../../User/ServerAdmin-Guide.md#9-resource-limits) and [10. Stale Work Sweep](../../User/ServerAdmin-Guide.md#10-stale-work-sweep).

## Status-bar indicator

The green / grey / red ● Server pill: [14. Status Bar Indicator](../../User/ServerAdmin-Guide.md#14-status-bar-indicator).

## Self-signed cert bundle

The dev bundle the first run creates, and the production PKI steps:
[5. Self-Signed Cert Bundle](../../User/ServerAdmin-Guide.md#5-self-signed-cert-bundle) and
[6. Production PKI Deployment](../../User/ServerAdmin-Guide.md#6-production-pki-deployment).

## Connections

Control Center → Remote drives a remote server; see the
[Client / Server user guide](../../User/ClientServer-UserGuide.md#3-connections-and-remote-renders).

## See also

- [ServerAdmin Guide](../../User/ServerAdmin-Guide.md)
