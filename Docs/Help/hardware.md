---
id: hardware
title: Hardware and system info
aliases: [Hardware, GetSystemInfoText]
category: about
contexts: [help.hardware]
related: [User/GPU-Shader-Cache.md, User/Benchmarks-Guide.md]
types: []
generated: system-info
---

# Hardware and system info

This page is a live report, not fixed text. The Help Centre builds it each time the page opens, from
what the app finds on this machine (`IHelpContentProvider.GetSystemInfoText`), and shows it under
**This computer** below. Press **Refresh** after plugging in or switching a GPU to build it again.

The report has these sections:

- GPU Adapters (DXGI): each graphics adapter Windows reports.
- D3D11 Feature Level: the Direct3D level the renderer runs at.
- CPU / OS: logical CPU count, machine and user name, operating system, .NET runtime and architecture.
- Memory: physical memory, and the memory the app is using.
- GPU Compute (Vulkan): whether the Vulkan compute path is used, and why.
- GPU Compute (ILGPU): the ILGPU device used for GPU calculation.
- Audio capture backend: the audio input Fractured Waves listens to.

On a system without one of these (for example no Direct3D outside Windows), its section says so
instead of failing.
