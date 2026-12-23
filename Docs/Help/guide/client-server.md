---
id: guide/client-server
title: Client / Server walkthrough
aliases: [ClientServerText, Client / Server walkthrough]
category: guide/client-server
contexts: []
related: [User/ClientServer-UserGuide.md, User/Distributed-UserGuide.md]
types: []
---

# Client / Server walkthrough

Render fractals on one machine and drive the render from another, over mutual TLS. Since #2226 the
facts live in one place, the [Client / Server user guide](../../User/ClientServer-UserGuide.md); this page points into it, section by
section.

## Fracturing Fog — Client / Server

The three ways to run `FracturingFog.exe` (UI, `--server`, `--batch --remote`) and the encrypted
connection vault: [overview](../../User/ClientServer-UserGuide.md) and
[a friendly tour](../../User/ClientServer-UserGuide.md#a-friendly-tour).

## 1. Starting the server

First run, the certificate bundle it creates, `--bind 0.0.0.0` and the other server flags, the Server
admin dialog and the status-bar indicator: [1. First-time server setup](../../User/ClientServer-UserGuide.md#1-first-time-server-setup).

## 2. Certificate setup

Same machine, different machine, and per-user certificates from your own PKI:
[2. Certificate setup](../../User/ClientServer-UserGuide.md#2-certificate-setup).

## 3. Master password

How the master password seals saved certificate passwords, Unlock, and what to do if it's
forgotten: [3.1 Master password](../../User/ClientServer-UserGuide.md#31-master-password).

## 4. Client dialog

Saving a connection, render presets, output and rendering a still:
[3. Client dialog walkthrough](../../User/ClientServer-UserGuide.md#3-client-dialog-walkthrough).

## 4a. Rendering a video from the Client dialog

Video mode, the video options (seconds, fps, start zoom, reverse, lossless presets), output and
return modes: [3.6 Rendering a video from the dialog](../../User/ClientServer-UserGuide.md#36-rendering-a-video-from-the-dialog).

## 4b. Live cluster mode

Handing the live view's heavy frames to a render cluster while you explore (#2200): the
**Live Cluster** block, its threshold and status line, which frames go and the limits:
[3.7 Live Cluster block](../../User/ClientServer-UserGuide.md#37-live-cluster-block-2200), with the
full rules in the [Distributed guide, 10.1](../../User/Distributed-UserGuide.md#101-live-cluster-mode-2200).

## 5. Batch / remote batch

Headless renders against a saved connection and preset:
[4. Batch / remote batch](../../User/ClientServer-UserGuide.md#4-batch--remote-batch).

## 6. Common errors

Every error message, what it means and the fix: [5. Error messages](../../User/ClientServer-UserGuide.md#5-error-messages).

## 7. Security summary

[6. Security notes](../../User/ClientServer-UserGuide.md#6-security-notes).

## 8. File locations

[7. File locations](../../User/ClientServer-UserGuide.md#7-file-locations).

## See also

- [ClientServer UserGuide](../../User/ClientServer-UserGuide.md)
- [Distributed UserGuide](../../User/Distributed-UserGuide.md)
