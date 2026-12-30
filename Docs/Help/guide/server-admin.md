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

Control Center → Remote → **This computer as server** manages the **local** `--server` render worker (the
Server Admin window until #2508). Since #2226 the facts live in one place, the
[Server Admin guide](../../User/ServerAdmin-Guide.md); this page points into it, section by section.

<a id="server-admin-dialog"></a>
## This computer as server

What it is, how to open it, and why it manages only the local server:
[1. Overview](../../User/ServerAdmin-Guide.md#1-overview) and [3. This computer as server](../../User/ServerAdmin-Guide.md#3-this-computer-as-server).

## Sections

State, start / restart / stop, the settings, and what Apply and Discard do:
[3. This computer as server](../../User/ServerAdmin-Guide.md#sections). The settings that are flags or entries in the file:
[7. TLS Hardening](../../User/ServerAdmin-Guide.md#7-tls-hardening), [8. Rate Limiting + Concurrency](../../User/ServerAdmin-Guide.md#8-rate-limiting--concurrency),
[9. Resource Limits](../../User/ServerAdmin-Guide.md#9-resource-limits) and [10. Stale Work Sweep](../../User/ServerAdmin-Guide.md#10-stale-work-sweep).

## Status-bar indicator

The blue / grey ● Server pill: [14. Status Bar Indicator](../../User/ServerAdmin-Guide.md#14-status-bar-indicator).

## Self-signed cert bundle

The dev bundle the first run creates, and the production PKI steps:
[5. Self-Signed Cert Bundle](../../User/ServerAdmin-Guide.md#5-self-signed-cert-bundle) and
[6. Production PKI Deployment](../../User/ServerAdmin-Guide.md#6-production-pki-deployment).

## Connections

Control Center → Remote drives a remote server; see the
[Client / Server user guide](../../User/ClientServer-UserGuide.md#3-connections-and-remote-renders).

## See also

- [ServerAdmin Guide](../../User/ServerAdmin-Guide.md)
