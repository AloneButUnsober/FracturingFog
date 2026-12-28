# Fracturing Fog — Technical Documentation

This is the contributor / developer entry point. For end-user docs, see the
[User Index](../User/_Index.md). For a top-level router that bridges both audiences plus
the project-wide roadmaps, see [Docs Index](../_Index.md).

Fracturing Fog is a Windows-first, cross-platform-foundation Avalonia application that wraps a
DirectX 11/12 render surface, a SIMD + double-double + quad-double maths pipeline, an ILGPU GPU
JIT path, a Roslyn-backed equation compiler, a mutual-TLS render server, and a 200-palette colour
system. The codebase is a single .NET 10 solution.

---

## Solution layout (at a glance)

| Project                          | Role                                                                                  |
|----------------------------------|---------------------------------------------------------------------------------------|
| `FracturingFogCLD.csproj`        | Top-level WinExe. Bootstraps WinForms shell *(deprecated)* or Avalonia shell.         |
| `UI.Avalonia/`                   | **Active UI.** Avalonia 12 + ReactiveUI MVVM shell. All new UI work lands here.       |
| `Abstractions/`                  | UI-free contracts shared by every project.                                            |
| `Rendering.Silk/`                | Cross-platform GPU rendering scaffolding (Silk.NET).                                  |
| `Rendering.Silk.Smoke/`          | Smoke-test runner for the cross-platform backend.                                     |
| `Rendering.Skia/`                | Skia software / OpenGL rendering path.                                                |
| `Server/`                        | mTLS JSON-RPC render server (headless).                                               |
| `Server.Tests/`                  | xUnit coverage for the server.                                                        |
| `Client/`                        | mTLS JSON-RPC client + AES-GCM credential vault.                                      |
| `CalculatorGen/`                 | Library + tool that compiles user-supplied fractal equations into native code.        |
| `ColorGen/`                      | Library + tool that compiles ColorGen DSL palette source into runtime themes.         |
| `PaletteBuilder/`                | Standalone Avalonia palette-authoring tool + extraction library.                      |
| `Tools/DocSiteGen/`              | Markdown → static HTML site generator for these docs.                                 |
| `Tools/InteractionTrace/`        | Analyser for the opt-in drag trace (`FF_INTERACTION_TRACE`, #1762).                   |

---

## Where to start reading

| If you are…                                                | Read first                                                  |
|------------------------------------------------------------|-------------------------------------------------------------|
| New to the codebase                                        | [Architecture Overview](Architecture-Overview.md)           |
| Picking the next open issue / handing work to the next session | [Open-Issue Development Sequence](Open-Issue-Development-Sequence.md) (supersedes the #1298 work order) |
| Adding a new fractal family                                | [Fractal Equation Design Guide](FractalEquation-DesignGuide.md) |
| The 2D equation language (grammar, precedence, errors)     | [Equation Language Specification](Equation-Language.md) |
| Letting users write physics (ODE systems, potentials, lenses) in the equation language, and the Physics Lab UI | [Physics DSL Design Plan](Physics-DSL-DesignPlan.md) (epic #2159) |
| Particles coloured by fate: dust, spacecraft, stars, rings (foundation F-G) | [Solar-System Fates Spike](Solar-System-Fates-Spike.md) (#2286) |
| Zooming into the basins of a differential equation past double precision | [ODE Deep Zoom Spike](ODE-Deep-Zoom-Spike.md) (#2133) |
| The Mandelbrot set as a gravitational lens (magnification maps, sky through the fractal) | [Mandelbrot Lens Spike](Mandelbrot-Lens-Spike.md) (#2131) |
| A Buddhabrot with a phase per visit (period map) | [Spectral Buddhabrot Spike](Spectral-Buddhabrot-Spike.md) (#2132) |
| Early universe: which starts inflate, preheating charts, models against data, primordial field | [Early Universe Spike](Early-Universe-Spike.md) (#2190) |
| End-of-the-world branes: reflections in several boundary circles, dimension of a limit set | [EOW Branes Spike](EOW-Branes-Spike.md) (#2191) |
| Magnet 1 and 2 as a Potts magnet: temperature plane, free energy, quantum time | [Potts Magnet Spike](Potts-Magnet-Spike.md) (#2378) |
| Engraving: line art on the field lines of the set, even spacing, exact ink | [Engraving Spike](Engraving-Spike.md) (#2381) |
| Lavaurs sets and parabolic implosion for z^d + c | [Parabolic Beyond Quadratic Spike](Parabolic-Beyond-Quadratic-Spike.md) (#2183), then [Parabolic Implosion Design Plan](Parabolic-Implosion-DesignPlan.md) |
| Touching the calculator generator                          | [CalculatorGen Architecture](CalculatorGen-Architecture.md) and [Authoring](CalculatorGen-Authoring.md) |
| Large and many files: video frames, server downloads, picture size limits | [Large Files Spike](Large-Files-Spike.md) (#70) |
| The picture drawn by Avalonia itself: pixels, delay, shared textures, large views | [Render Surface Spike](Render-Surface-Spike.md) (#2433) |
| Avalonia's Fluent2 theme against the Fluent theme, and why FF keeps the old one | [Fluent2 Theme Spike](Fluent2-Theme-Spike.md) (#2434) |
| Point clouds of 3D fractals: sampling, cloud against mesh, splats | [Point Cloud Spike](Point-Cloud-Spike.md) (#66) |
| How right the deep reference orbits are, in pixels (DD, QD, OD, BigFloat) | [OD Orbit Accuracy](OD-Orbit-Accuracy.md) (#1271) |
| Tracking the GPU JIT / perturbation roadmap                | [Performance Development Plan](Performance-DevelopmentPlan.md) |
| Closing GPU/CPU parity gaps — phase/slice order            | [GPU Parity Development Plan](GPU-Parity-DevelopmentPlan.md) (tracker #1173) |
| Measuring perf — running/reading the benchmark harness     | [Benchmark Subsystem](Benchmark-Subsystem.md)               |
| Finding why a drag or pan feels slow (input to screen)     | [Interaction Trace](Interaction-Trace.md) (#1762, epic #1756) |
| Porting away from Direct3D                                 | [Cross-Platform Roadmap](CrossPlatform-Roadmap.md) and [Implementation Plan](CrossPlatform-ImplementationPlan.md) |
| Extending the 3-D Mandelbulb / User Bulb engine            | [User Bulb 3D Development Plan](UserBulb3D-DevelopmentPlan.md) and [Sandbox](UserBulbSandbox-DevPlan.md) |
| Adding non-escaping / user-supplied DE (pseudo-Kleinian, Amoser sine) | [Non-Escaping DE Dev Plan](NonEscaping-DE-DevPlan.md) |
| Building the Region Editor (Animation Roadmap Sub-goal B)   | [Region Editor Dev Plan](RegionEditor-DevPlan.md) |
| Building the cross-asset Asset Manager (Sub-goal A, deferred) | [Asset Manager Dev Plan](AssetManager-DevPlan.md) |
| Working on cinematic Scenes — camera track, timeline, offline render | [Scene Engine Architecture](SceneEngine-Architecture.md) |
| Planning FF's move deeper into 3D — AOV passes, linear/tonemap, camera, denoise | [3D Rendering Roadmap](3D-Rendering-Roadmap.md) (parent issue #389) |
| Understanding why a lighting/FX knob works on a 3D fractal but not Relief 3D | [Lighting & FX — 3D vs Relief 3D](Lighting-FX-3D-vs-Relief3D.md) |
| Fog / volumetrics around 3D fractals (background fog, froxel port plan) | [Froxel / environment volumetrics for 3D — spike](Froxel-3D-Spike-1061.md) |
| Why Relief 3D height changes with the view, camera or window size, and the fixes (#1025) | [Relief 3D consistency](Relief3D-Consistency.md) |
| Helping users find detail-rich locations (minibrots, Misiurewicz spirals, external angles, Julia morphing, auto-explore) | [Interesting-Location Finder Design Plan](Interesting-Location-Finder-DesignPlan.md) (epic #1184) |
| Exporting a render that scans as a QR code (encoder, verifier, styles, view search, QArt shaping) | [Fractal QR Codes](Fractal-QR-Codes.md) (epic #1305) |
| Colouring the dual-orbit family (pair-native fields, Dual Buddhabrot) | [Dual-Orbit Colouring R&D](DualOrbit-Coloring-RnD.md) (epic #1114) |
| Double-slit fractals (interference, slit cascades, Talbot carpets, vortex filaments) | [Double-Slit Fractals R&D](DoubleSlit-Fractal-RnD.md) (epic #1565) |
| Growing PaletteBuilder into a perceptual, colorblind-first color assistant | [PaletteBuilder Design](PaletteBuilder-Design.md) (roadmap S10, issue #392) |
| Adding the Acid Warp palette-cycling mode + color-motion ideas | [Acid Warp Mode Design](AcidWarp-Mode-Design.md) |
| Building the distributed master/worker rendering cluster   | [Distributed Rendering Development Plan](DistributedRendering-DevelopmentPlan.md) — phase notes D-1 and D-2 (session notes not published in the repository) |
| Maintaining the docs themselves                            | [Documentation Plan](../Documentation-Plan.md)              |
| Citing the maths behind a piece of code                    | [Resources & Bibliography](../Resources-Bibliography.md)    |

---

## Build / run cheatsheet

```powershell
# Full solution
dotnet build FracturingFogCLD.sln -c Release

# Avalonia shell (default)
dotnet run --project FracturingFogCLD.csproj

# Legacy WinForms shell (deprecated but still wired)
dotnet run --project FracturingFogCLD.csproj -- --winforms

# Headless render server
dotnet run --project FracturingFogCLD.csproj -- --server

# Headless batch render
dotnet run --project FracturingFogCLD.csproj -- --batch --help

# Regenerate this site
dotnet run --project Tools/DocSiteGen
# ...and fail on any broken page link or #anchor (#2095; CI: help-checks.yml)
dotnet run --project Tools/DocSiteGen -- --check
```

---

## Conventions for technical docs

1. **Code blocks must compile or be clearly marked as pseudo-code.** Reach for fenced ` ```csharp `,
   ` ```hlsl `, ` ```text `, etc., so the static-site syntax highlighter and the in-app viewer can
   colour them correctly.
2. **LaTeX is allowed.** Inline `$\\alpha + \\beta$`, blocks delimited by `$$ ... $$`. The web export
   runs KaTeX over both; the in-app viewer keeps the raw source so users can copy it.
3. **Cite sources** when introducing a formula. Add a permanent link to a paper, textbook, or canonical
   resource. The bibliography file is the right place for the actual citation; cross-link from the
   prose using `[Author Year](../Resources-Bibliography.md#anchor)`.
4. **Show diagrams.** SVG preferred (smaller, editable). The `Docs/Images/diagrams/` folder is the home.
5. **Be verbose.** Technical docs are reference material, not tweets. Pour on the worked examples.
