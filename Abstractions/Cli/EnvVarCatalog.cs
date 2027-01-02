// #1668 (epic #1667, S1) — the catalog of Fracturing Fog's FF_* environment switches.
//
// One entry per switch the source reads. EnvVarCatalogTests scans every .cs file for
// "FF_..." string literals and fails when one has no entry here, or an entry is no
// longer read anywhere — the same posture as BatchFlagCatalog (#64). The Control
// Center Environment panel (#1669), the Restart handoff (#1670), safe mode (#1671)
// and the Command builder's environment prefix (#1672) are built on it.
//
// Most switches are read once (static readonly fields, type initialisers), so a
// change takes effect on the next launch; RequiresRestart says so per entry.

using System;
using System.Collections.Generic;
using System.Linq;

namespace FracturingFog.Cli
{
    /// <summary>How a switch's value is written.</summary>
    public enum EnvVarKind
    {
        /// <summary>On / off: FF writes "1" or "0".</summary>
        Toggle,
        /// <summary>A number in [Min, Max].</summary>
        Number,
        /// <summary>One of <see cref="EnvVarEntry.Choices"/>.</summary>
        Choice,
        /// <summary>Free text (a path, a list).</summary>
        Text,
    }

    /// <summary>Panel grouping.</summary>
    public enum EnvVarGroup
    {
        Renderer,
        GpuCompute,
        GpuDeepZoom,
        Vulkan,
        DeepZoomCpu,
        LinearApproximation,
        Denoise,
        Security,
        Diagnostics,
        Probe,
        Test,
    }

    /// <summary>What can go wrong when the switch is changed from its default.</summary>
    public enum EnvVarRisk
    {
        None,
        /// <summary>Slower, or a different render route; nothing breaks.</summary>
        Caution,
        /// <summary>Can hang or reset the GPU driver, or weakens a safety policy.</summary>
        Danger,
    }

    /// <summary>One FF_* switch.</summary>
    /// <param name="Default">The behaviour when unset, in the switch's own terms
    /// ("on", "off", "auto", a number).</param>
    /// <param name="DefaultOn">Toggles only: the switch's behaviour when unset.</param>
    /// <param name="Developer">Probe / test / diagnostic switch: hidden behind the
    /// panel's Developer filter.</param>
    /// <param name="AffectsRender">Changes the render route or output, so a batch
    /// command must carry it (#1672).</param>
    public sealed record EnvVarEntry(
        string Name,
        EnvVarKind Kind,
        EnvVarGroup Group,
        string Description,
        string Default,
        string? Issue = null,
        bool DefaultOn = false,
        IReadOnlyList<string>? Choices = null,
        double? Min = null,
        double? Max = null,
        EnvVarRisk Risk = EnvVarRisk.None,
        string? Warning = null,
        bool Developer = false,
        bool AffectsRender = false,
        bool RequiresRestart = true);

    public static class EnvVarCatalog
    {
        private static readonly string[] AutoGpuCpu = ["auto", "gpu", "cpu"];

        private static EnvVarEntry Probe(string name, string probe, string what, string? issue = null) =>
            new(name, EnvVarKind.Text, EnvVarGroup.Probe, $"{probe}: {what}", "unset", issue, Developer: true);

        public static readonly IReadOnlyList<EnvVarEntry> All =
        [
            // ── Renderer ────────────────────────────────────────────────────────
            new("FF_FORCE_D3D11", EnvVarKind.Toggle, EnvVarGroup.Renderer,
                "Use the Direct3D 11 presenter even where Direct3D 12 would be picked.", "off", "#375"),
            new("FF_PREFER_D3D12", EnvVarKind.Toggle, EnvVarGroup.Renderer,
                "Prefer the Direct3D 12 presenter (opt-in; D3D11 is the default).", "off", "#375",
                Risk: EnvVarRisk.Danger, Warning: "D3D12 is opt-in because of past instability (#375): it could hang or lose the GPU device and take FF down. Safe mode turns it off after a crash (#1671)."),
            new("FF_GPU_ADAPTER", EnvVarKind.Text, EnvVarGroup.Renderer,
                "Which graphics adapter the Direct3D renderer and every D3D11 GPU kernel use: unset or auto = the high-performance GPU (the discrete card on a machine with two), default = the Windows default adapter (the behaviour before #2196), a number = that adapter as --gpuinfo lists them, other text (or a number no adapter has as its index) = the first adapter whose name contains it (e.g. 5080, intel). The 3-D fractals and GPU post-effects (CUDA / OpenCL, #2203) follow it by name: text = the first device whose name contains it, default = the first device listed; unset = CUDA, then non-Intel OpenCL, then Intel. Vulkan picks its own device.",
                "auto", "#2196", AffectsRender: true, Risk: EnvVarRisk.Caution,
                Warning: "An integrated GPU is usually slower, and may not run double precision (the GPU deep-zoom and physics double kernels then use the CPU)."),
            new("FF_FRAME_QUEUE", EnvVarKind.Number, EnvVarGroup.Renderer,
                "How many finished frames may wait for the screen (Direct3D). 1 shows a drag soonest; 3 is what Windows does by itself, up to two refreshes later at the same frame rate.",
                "1", "#2438", Min: 1, Max: 3, Developer: true),
            new("FF_RENDER_SURFACE", EnvVarKind.Choice, EnvVarGroup.Renderer,
                "Who shows the picture: composition = the user interface draws it itself; native = a window of its own from Direct3D, as before. auto = composition on Windows with Direct3D 11, and native again when the graphics card cannot redraw a window of this size in time.",
                "auto", "#2439", Choices: ["auto", "native", "composition"]),
            new("FF_GLASS_BLUR", EnvVarKind.Choice, EnvVarGroup.Renderer,
                "Blur the picture behind the controls that lie on it. auto = on, and off when the graphics card does not keep up with it.",
                "auto", "#2472", Choices: ["auto", "on", "off"]),
            new("FF_TOOL_TITLE_BAR", EnvVarKind.Choice, EnvVarGroup.Renderer,
                "The title bar of the tool windows and editors: own = Fracturing Fog's, with Compact, Pin and F1; system = the one of the system, without them. auto = own on Windows; on Linux and macOS, where it has not been tried, system.",
                "auto", "#2471", Choices: ["auto", "own", "system"]),
            new("FF_NO_SHADER_CACHE", EnvVarKind.Toggle, EnvVarGroup.Renderer,
                "Bypass the compiled-shader blob cache: every shader compiles from source.", "off", "#456",
                Risk: EnvVarRisk.Caution, Warning: "Slower startup and first frames."),

            // ── GPU compute (shallow + general) ─────────────────────────────────
            new("FF_GPU_ORBIT", EnvVarKind.Toggle, EnvVarGroup.GpuCompute,
                "Run interpreted orbit colouring on the GPU.", "on", DefaultOn: true, AffectsRender: true),
            new("FF_GPU_BUDDHA", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Where Buddhabrot-family sampling runs.", "auto", Choices: AutoGpuCpu, AffectsRender: true),
            new("FF_GPU_MIRROR_SPHERES", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Where the Wada mirror-spheres tracer runs.", "auto", "#1439", Choices: AutoGpuCpu, AffectsRender: true),
            new("FF_GPU_BLACK_HOLE", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Where the black hole shadow tracer runs.", "auto", "#1926", Choices: AutoGpuCpu, AffectsRender: true),
            new("FF_GPU_BLACK_HOLE_BACKEND", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Which GPU backend the black hole shadow tracer uses: auto = ILGPU when present, else D3D11, else Vulkan.", "auto", "#1972",
                Choices: ["auto", "ilgpu", "d3d11", "vulkan"], AffectsRender: true),
            new("FF_GPU_HENON_HEILES", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Where the Henon-Heiles basin tracer runs when the GPU is allowed (live view: GPU compute; else GPU render): auto measures and keeps the faster.", "auto", "#2049",
                Choices: AutoGpuCpu, AffectsRender: true),
            new("FF_GPU_USER_SYSTEM", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Where the User System basin tracer runs when the GPU is allowed (live view: GPU compute; else GPU render), in fp32 (GPU precision Single, or a live frame): auto measures and keeps the faster.", "auto", "#2162",
                Choices: AutoGpuCpu, AffectsRender: true),
            new("FF_GPU_ODE", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Where the ODE families (three-body, ...) run when the GPU is allowed (live view: GPU compute; else GPU render): auto measures and keeps the faster. Henon-Heiles and User System follow it unless FF_GPU_HENON_HEILES / FF_GPU_USER_SYSTEM is set.", "auto", "#2049",
                Choices: AutoGpuCpu, AffectsRender: true),
            new("FF_GPU_ODE_BACKEND", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Which GPU backend the ODE families (Henon-Heiles, #2049) use: auto = D3D11, else Vulkan.", "auto", "#2049",
                Choices: ["auto", "d3d11", "vulkan"], AffectsRender: true),
            new("FF_GPU_COSMIC_WEB", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Where the Cosmic Web volume raymarch runs: auto = D3D11, else Vulkan, else the CPU.", "auto", "#2024",
                Choices: ["auto", "cpu", "d3d11", "vulkan"], AffectsRender: true),
            new("FF_GPU_USER_SYSTEM_VOLUME", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Where the User System Volume's fate raymarch runs when the GPU is allowed (live view: GPU compute; else GPU render): auto = D3D11, else Vulkan, else the CPU. The volume's trace follows FF_GPU_USER_SYSTEM.", "auto", "#2253",
                Choices: ["auto", "cpu", "d3d11", "vulkan"], AffectsRender: true),
            new("FF_BUDDHA_DISPATCH_BUDGET", EnvVarKind.Number, EnvVarGroup.GpuCompute,
                "Orbit iterations in the first Buddhabrot GPU dispatch; later dispatches are sized from measured time.",
                "400000000", Min: 1, Developer: true),
            new("FF_GPU_DEFER_READBACK", EnvVarKind.Toggle, EnvVarGroup.GpuCompute,
                "Read iteration / smooth / final-z buffers back from the GPU only when needed.", "on", "#1332", DefaultOn: true),
            new("FF_GPU_DEEP_SHADE", EnvVarKind.Toggle, EnvVarGroup.GpuCompute,
                "Colour GPU deep-zoom frames on the GPU where the theme has an HLSL palette; off: read every buffer back and colour on the CPU (as --batch does).", "on", "#2028", DefaultOn: true),
            new("FF_GPU_PERIODICITY", EnvVarKind.Toggle, EnvVarGroup.GpuCompute,
                "Periodicity checking in the GPU kernels (compiled variant): the shallow kernels, the deep orbit kernel (#1368), the deep kernels (#1805) and the LA stage kernels (#1809, a parameter there).", "on", "#1342", DefaultOn: true),
            new("FF_GPU_WAVEFRONT", EnvVarKind.Toggle, EnvVarGroup.GpuCompute,
                "Wavefront (work-queue) scheduling in the GPU kernels.", "on", "#1340", DefaultOn: true),
            new("FF_GPU_WAVEFRONT_PERTURB", EnvVarKind.Choice, EnvVarGroup.GpuCompute,
                "Wavefront scheduling for the GPU perturbation kernels: unset = auto, 0 = off, 1 = on.", "auto", "#1384",
                Choices: ["auto", "0", "1"]),
            new("FF_GPU_WAVEFRONT_SEED", EnvVarKind.Toggle, EnvVarGroup.GpuCompute,
                "Seed the wavefront schedule from a preview pass.", "off", "#1386"),
            new("FF_GPU_WAVEFRONT_THREADS", EnvVarKind.Number, EnvVarGroup.GpuCompute,
                "Persistent thread count of the wavefront schedule; set, the shallow kernels skip the per-device tuning (#2295).", "262144", "#1340", Min: 1, Developer: true),
            new("FF_GPU_WAVEFRONT_TUNE", EnvVarKind.Toggle, EnvVarGroup.GpuCompute,
                "Tune the shallow GPU schedule once per device (one thread per pixel or the wavefront's best thread count); off = the untuned 262144 threads.", "on", "#2295", DefaultOn: true, Developer: true),
            new("FF_SHALLOW_BANDROWS", EnvVarKind.Number, EnvVarGroup.GpuCompute,
                "Force the shallow GPU escape-time band height; 0 = auto (from the iteration budget).", "0", "#1481", Min: 0,
                Risk: EnvVarRisk.Danger, Warning: "A tall band can run past the driver's TDR limit and reset the GPU (#1671 safe mode).",
                Developer: true),
            new("FF_SHALLOW_BAND_MS", EnvVarKind.Number, EnvVarGroup.GpuCompute,
                "Worst-case time of one shallow GPU band, ms, on every device (10-1500); unset = 1000 where the OS can preempt compute work at an instruction boundary, else 100.",
                "auto", "#2302", Min: 10, Max: 1500, Developer: true,
                Risk: EnvVarRisk.Danger, Warning: "A long band can run past the driver's TDR limit and reset the GPU (#1671 safe mode)."),
            new("FF_SHALLOW_ADAPTIVE", EnvVarKind.Toggle, EnvVarGroup.GpuCompute,
                "Size the shallow GPU band budget from the device's calibrated and measured throughput; off = the fixed #1481 budget, no calibration (fast GPUs then run latency-bound bands).",
                "on", "#2296", DefaultOn: true, Developer: true),
            new("FF_GPU_GROUP_SHAPE", EnvVarKind.Text, EnvVarGroup.GpuCompute,
                "Override the autotuned thread-group shapes (format: see GpuGroupShape.cs).", "auto", "#1339",
                Developer: true),

            // ── GPU deep zoom ───────────────────────────────────────────────────
            new("FF_GPU_PERTURB", EnvVarKind.Toggle, EnvVarGroup.GpuDeepZoom,
                "Run deep-zoom perturbation on the GPU (falls back to the CPU when the GPU is too slow). Unset = the device's measured choice (#1665), else off; 0 = off even if measured faster.", "off", "#82",
                Risk: EnvVarRisk.Caution, Warning: "On a GPU with weak fp64 this is slower than the CPU (#1663).",
                AffectsRender: true),
            new("FF_GPU_PERTURB_PRECISION", EnvVarKind.Choice, EnvVarGroup.GpuDeepZoom,
                "GPU deep-zoom arithmetic: auto (the measured faster of double and fp32x2, else fp64 where present), double, fp32x2 (two floats per number, no fp64: the plain double kernel's pixels, #2030), or fp32 (one float: fastest, but on minibrot / spiral views up to ~13 % of pixels take another iteration count, #2017).", "auto",
                "#1331", Choices: ["auto", "double", "fp32x2", "fp32"], AffectsRender: true),
            new("FF_GPU_FP32_MIN_ULPS", EnvVarKind.Number, EnvVarGroup.GpuDeepZoom,
                "Minimum fp32 ulps per pixel before the fp32 deep kernels may run; 0 turns the check off.", "8", "#1331",
                Min: 0, AffectsRender: true),
            new("FF_GPU_LA", EnvVarKind.Toggle, EnvVarGroup.GpuDeepZoom,
                "GPU deep frames that want LA run the LA stage kernel instead of SA / BLA. Unset = the device's measured choice (#1665), else off.", "off", "#1630",
                Risk: EnvVarRisk.Caution, Warning: "Slower than SA / BLA on the GPUs measured so far.", AffectsRender: true),
            new("FF_GPU_LA_FX", EnvVarKind.Toggle, EnvVarGroup.GpuDeepZoom,
                "GPU deep frames that want LA run the LA stages on the float-exp kernel, where float-exp is the device's deep kernel (FF_GPU_PERTURB_PRECISION); also runs past the 1e50 GPU deep limit. Two floats per number in every fp32 mode (#1819).", "off", "#1664",
                Risk: EnvVarRisk.Caution, Warning: "Slower than the CPU's LA rows on most views on the GPUs measured so far.", AffectsRender: true),
            new("FF_D3D_LA", EnvVarKind.Toggle, EnvVarGroup.GpuDeepZoom,
                "The LA stage kernel on Direct3D 11 (used when FF_GPU_LA is on).", "on", "#1661", DefaultOn: true),
            new("FF_GPU_SA", EnvVarKind.Toggle, EnvVarGroup.GpuDeepZoom,
                "Series approximation in the GPU perturbation kernel.", "on", DefaultOn: true, AffectsRender: true),
            new("FF_GPU_BLA", EnvVarKind.Toggle, EnvVarGroup.GpuDeepZoom,
                "Bilinear approximation in the GPU perturbation kernel.", "on", DefaultOn: true, AffectsRender: true),
            new("FF_GPU_DEEP_ORBIT", EnvVarKind.Toggle, EnvVarGroup.GpuDeepZoom,
                "GPU deep orbit-colouring kernel (with GPU perturbation on).", "on", DefaultOn: true, AffectsRender: true),
            new("FF_GPU_PERTURB_BUDGET_MS", EnvVarKind.Number, EnvVarGroup.GpuDeepZoom,
                "Projected GPU deep-frame time above which the dispatch aborts and the CPU takes over; 0 disables the check.",
                "3000", "#1490", Min: 0,
                Risk: EnvVarRisk.Danger, Warning: "0 or a large value lets a slow GPU run into the driver's TDR limit and reset the GPU (#1671 safe mode)."),
            new("FF_AA_REUSE_ORBIT", EnvVarKind.Toggle, EnvVarGroup.DeepZoomCpu,
                "Anti-aliasing samples reuse the unjittered reference orbit (a recycle shift) instead of rebuilding it per sample.", "on", "#1427",
                DefaultOn: true, AffectsRender: true, Risk: EnvVarRisk.Caution, Warning: "Off rebuilds the deep reference orbit for every AA / TAA sample (slow)."),
            new("FF_SHARE_ORBIT", EnvVarKind.Toggle, EnvVarGroup.DeepZoomCpu,
                "Share one deep reference orbit between the progressive previews, the main frame and the solid-frame rescue of a view; off = each builds its own.", "on", "#1826",
                DefaultOn: true, AffectsRender: false, Risk: EnvVarRisk.Caution, Warning: "Off builds the same deep orbit once per preview stage (slow)."),
            new("FF_DEEP_PERIODICITY", EnvVarKind.Toggle, EnvVarGroup.DeepZoomCpu,
                "Periodicity early-out in the CPU deep-zoom rows (an exact repeat of the state at the periodic reference's wrap).", "on", "#1802",
                DefaultOn: true, AffectsRender: false),
            new("FF_PERTURB_BANDROWS", EnvVarKind.Number, EnvVarGroup.GpuDeepZoom,
                "Force the GPU perturbation band height; 0 = auto (from the time budget).", "0", "#1334", Min: 0,
                Developer: true),

            // ── Vulkan ──────────────────────────────────────────────────────────
            new("FF_VULKAN_MEMORY", EnvVarKind.Choice, EnvVarGroup.Vulkan,
                "Vulkan buffer placement, for every Vulkan kernel (#2274): auto (inputs in VRAM; outputs where this GPU runs them faster, measured once, #2294), host (all host memory), device-outputs (outputs in VRAM, staged), host-outputs (outputs in host memory, the #1228 auto).", "auto",
                "#1228", Choices: ["auto", "host", "device-outputs", "host-outputs"]),
            new("FF_VK_PIPELINE_CACHE", EnvVarKind.Toggle, EnvVarGroup.Vulkan,
                "Persist the Vulkan pipeline cache between runs.", "on", "#1341", DefaultOn: true),
            new("FF_VULKAN_SERIAL_BANDS", EnvVarKind.Toggle, EnvVarGroup.Vulkan,
                "Wait for the queue to go idle after every band (the pre-#1334 behaviour).", "off", "#1334",
                Developer: true),
            new("FF_VULKAN_ALLOW_CPU", EnvVarKind.Toggle, EnvVarGroup.Vulkan,
                "Allow a CPU Vulkan device (lavapipe / llvmpipe) to run the compute kernels; for testing only.", "off",
                Risk: EnvVarRisk.Caution, Warning: "Slower than FF's CPU path.", Developer: true),

            // ── Deep zoom (CPU) ─────────────────────────────────────────────────
            new("FF_PERIODIC_REFERENCE", EnvVarKind.Toggle, EnvVarGroup.DeepZoomCpu,
                "Stop a periodic reference orbit at its period instead of the iteration cap.", "on", "#1614",
                DefaultOn: true, AffectsRender: true),

            // ── Linear approximation (LA) ───────────────────────────────────────
            new("FF_DEEP_ROUTE_CALIBRATION", EnvVarKind.Toggle, EnvVarGroup.GpuDeepZoom,
                "Use the per-device measured deep-zoom route (LA crossover, GPU deep, GPU LA, LA SIMD, fp64 / float-exp) when one is stored; 0 = today's fixed defaults.", "on", "#1665",
                DefaultOn: true, AffectsRender: true),
            new("FF_LA", EnvVarKind.Choice, EnvVarGroup.LinearApproximation,
                "Override the Deep zoom → Evaluator setting for every calculator: unset = per-view setting, 0 = off, 1 = on.",
                "auto", "#1629", Choices: ["auto", "0", "1"], AffectsRender: true),
            new("FF_LA_AT", EnvVarKind.Toggle, EnvVarGroup.LinearApproximation,
                "Approximation transform (AT) before the LA stages.", "on", "#1627", DefaultOn: true, AffectsRender: true),
            new("FF_LA_AT_LOOSEN", EnvVarKind.Number, EnvVarGroup.LinearApproximation,
                "AT tolerance scale s ≥ 1 (1 = Imagina's AT).", "1", "#1627", Min: 1, Developer: true, AffectsRender: true),
            new("FF_LA_AT_OFFSET_BITS", EnvVarKind.Number, EnvVarGroup.LinearApproximation,
                "AT precision margin in bits (0 = FF's margin; Imagina uses 16).", "0", "#1627", Min: 0,
                Developer: true, AffectsRender: true),
            new("FF_LA_CLIMB", EnvVarKind.Toggle, EnvVarGroup.LinearApproximation,
                "After a rebase, climb back to the top LA stage.", "on", "#1626", DefaultOn: true, AffectsRender: true),
            new("FF_LA_ASCEND", EnvVarKind.Toggle, EnvVarGroup.LinearApproximation,
                "Climb back an LA stage at a step boundary the two stages share (FF; Imagina only drops). The GPU LA kernels too (#1822).", "on", "#1614",
                DefaultOn: true, AffectsRender: true),
            new("FF_LA_STAGE_BITS", EnvVarKind.Number, EnvVarGroup.LinearApproximation,
                "Fixed-length rule of LA stages above 0, in bits per stage (3 = FF's default, 4 = Imagina's).", "3", "#1614",
                Min: 1, Max: 4, Developer: true, AffectsRender: true),
            new("FF_LA_PERIOD", EnvVarKind.Choice, EnvVarGroup.LinearApproximation,
                "Period test the LA stages are cut with: default (threshold dip) or minmag (Imagina's minimum-|Z|).",
                "default", "#1626", Choices: ["default", "minmag"], Developer: true, AffectsRender: true),
            new("FF_LA_TAIL_BLA", EnvVarKind.Toggle, EnvVarGroup.LinearApproximation,
                "BLA in the LA evaluator's plain tail.", "off", "#1626", Developer: true, AffectsRender: true),
            new("FF_FX_TAIL_DOUBLE", EnvVarKind.Toggle, EnvVarGroup.LinearApproximation,
                "Past 1e290, run the float-exp LA tail in double where that is exact (the same frame, ~3x faster).", "on", "#1889",
                DefaultOn: true, Developer: true),
            new("FF_LA_SIMD", EnvVarKind.Toggle, EnvVarGroup.LinearApproximation,
                "4-lane AVX2 LA tail (where AVX2 is present). Unset = the CPU's measured choice (#1665), else off.", "off", "#1628",
                Risk: EnvVarRisk.Caution, Warning: "Gained nothing on the CPU measured (#1663)."),
            new("FF_LA_GATHER", EnvVarKind.Toggle, EnvVarGroup.LinearApproximation,
                "AVX2 gathers for the reference in the SIMD LA tail; for measuring.", "off", "#1628", Developer: true),
            new("FF_LA_STAGES", EnvVarKind.Toggle, EnvVarGroup.LinearApproximation,
                "Build the LA stages with the reference orbit even when no LA frame needs them.", "off", "#1625",
                Developer: true),

            // ── Denoise ─────────────────────────────────────────────────────────
            new("FF_OIDN_DISABLE", EnvVarKind.Toggle, EnvVarGroup.Denoise,
                "Treat Intel Open Image Denoise as absent.", "off", "#1338"),
            new("FF_OIDN_DIR", EnvVarKind.Text, EnvVarGroup.Denoise,
                "Folder to look for the Intel Open Image Denoise libraries in, before the default places.", "unset",
                "#1338"),

            // ── Security ────────────────────────────────────────────────────────
            new("FF_ROSLYN_USERCODE", EnvVarKind.Choice, EnvVarGroup.Security,
                "Which origins may compile raw C# user code.", "trusted-only",
                Choices: ["trusted-only", "allow-all", "deny-all"],
                Risk: EnvVarRisk.Danger, Warning: "allow-all lets externally loaded files compile and run C#."),

            // ── Diagnostics ─────────────────────────────────────────────────────
            new("FF_HELP_SITE", EnvVarKind.Text, EnvVarGroup.Diagnostics,
                "Where the Help Centre's Open in browser looks for the documentation site: a folder (Docs/site as Tools/DocSiteGen builds it) or a web address. Unset = a Docs/site folder above the program, else the page on GitHub.",
                "unset", "#2092", RequiresRestart: false),
            new("FF_GPU_PERTURB_DEBUG", EnvVarKind.Toggle, EnvVarGroup.Diagnostics,
                "Log why each deep frame did or did not take the GPU perturbation path (%TEMP%/ff_gpu_perturb_86.log).",
                "off", "#86", Developer: true),
            new("FF_INTERACTION_TRACE", EnvVarKind.Toggle, EnvVarGroup.Diagnostics,
                "Trace startup steps and each drag from pointer move to frame on screen (%TEMP%/ff_interaction_trace.csv; Tools/InteractionTrace analyses it).",
                "off", "#1762", Developer: true),
            new("FF_GL_DEBUG", EnvVarKind.Toggle, EnvVarGroup.Diagnostics,
                "Print OpenGL errors and first-frame stats (Silk renderer).", "off", Developer: true),
            new("FF_ROSLYN_DEBUG", EnvVarKind.Toggle, EnvVarGroup.Diagnostics,
                "Diagnostics for the Roslyn hot-load compile path.", "off", Developer: true),
            new("FF_LEAK_DEBUG", EnvVarKind.Toggle, EnvVarGroup.Diagnostics,
                "Periodic memory / leak diagnostics in the render host.", "off", Developer: true),
            new("FF_LEAK_DEBUG_EVERY", EnvVarKind.Number, EnvVarGroup.Diagnostics,
                "Frames between leak-diagnostic reports.", "30", Min: 1, Developer: true),
            new("FF_LEAK_DEBUG_FORCEGC", EnvVarKind.Toggle, EnvVarGroup.Diagnostics,
                "Force a garbage collection before each leak-diagnostic report.", "off", Developer: true),

            new("FF_TEST_DATA_DIR", EnvVarKind.Text, EnvVarGroup.Test,
                "Folder where the test suite keeps the settings, libraries and caches it writes, one subfolder per run. Unset = the temporary folder.",
                "unset", "#1210", Developer: true),
            new("FF_LAB_PICTURE", EnvVarKind.Text, EnvVarGroup.Test,
                "Existing folder where the UI tests of the Physics Lab and the User System form save pictures to look at. Unset = no pictures.",
                "unset", "#2484", Developer: true),

            // ── Probes (--xxxprobe measurement programs, Probes/) ───────────────
            Probe("FF_DEEPCOST_DUMP", "--deepcostprobe", "A/B dump target.", "#1613"),
            Probe("FF_DEEPCOST_EPS", "--deepcostprobe", "tolerance option.", "#1613"),
            Probe("FF_DEEPCOST_FFVIEWS", "--deepcostprobe", "run the built-in FF deep views.", "#1629"),
            Probe("FF_DEEPCOST_KFR", "--deepcostprobe", "folder of Kalles Fraktaler .kfr locations to measure.", "#1615"),
            Probe("FF_DEEPCOST_LA_AB", "--deepcostprobe", "A/B the same frame through the LA evaluator.", "#1626"),
            Probe("FF_DEEPCOST_LA_SIMD_AB", "--deepcostprobe", "A/B the scalar against the 4-lane LA tail.", "#1628"),
            Probe("FF_BIGFLOAT_ITERS", "--bigfloatprobe", "Orbit iterations per precision row (default 20,000).", "#1830"),
            Probe("FF_DEEPCOST_AA_REUSE_AB", "--deepcostprobe", "A/B a 16-sample MSAA pass reusing the reference orbit against rebuilding it per sample; cancel latency.", "#1427"),
            Probe("FF_DEEPCOST_LA_ASCEND_AB", "--deepcostprobe", "A/B Imagina's LA stages, the climb back, and the climb with 3 stage bits.", "#1614"),
            Probe("FF_DEEPCOST_NOREF", "--deepcostprobe", "reference-orbit option.", "#1613"),
            Probe("FF_DEEPCOST_PERIODIC_AB", "--deepcostprobe", "A/B the periodic reference against the full-length one.", "#1614"),
            Probe("FF_DEEPCOST_REGIONS", "--deepcostprobe", "regions JSON file to measure.", "#1629"),
            Probe("FF_DEEPCOST_REPS", "--deepcostprobe", "repetitions per view (default 2).", "#1613"),
            Probe("FF_DEEPCOST_SCENE", "--deepcostprobe", "scene filter.", "#1613"),
            Probe("FF_DF_CASES", "--distancefieldprobe", "case filter.", "#1336"),
            Probe("FF_DF_PNG", "--distancefieldprobe", "write PNGs.", "#1336"),
            Probe("FF_DYNRES_TRACE", "--dynamicresolutionprobe", "trace option.", "#1333"),
            Probe("FF_DYNRES_VIEW", "--dynamicresolutionprobe", "substring of a view name to run alone.", "#1333"),
            Probe("FF_GPULA_DEEP", "--gpulaprobe", "add the bench scenes past 1e50 (float-exp LA only).", "#1664"),
            Probe("FF_GPULA_MINIBROT", "--gpulaprobe", "add the antenna minibrots of periods 66, 125, 250 (~1e78 … 1e299): CPU against the float-exp LA kernel.", "#1887"),
            Probe("FF_GPULA_EXACT", "--gpulaprobe", "add an exact view past 1e100 (1e150, 1e285; #1882: 1e320, 1e600): CPU against the float-exp LA kernel.", "#1880"),
            Probe("FF_APCOST_KFR", "--apcostprobe", "directory of .kfr scenes past 1e100 to split frame time on.", "#2015"),
            Probe("FF_APCOST_EXACT", "--apcostprobe", "1 = also render with the full-length orbit and count the pixels whose iteration differs.", "#2032"),
            Probe("FF_APCOST_REPS", "--apcostprobe", "repetitions per scene (default 1).", "#2015"),
            Probe("FF_PGODEP_REPS", "--pgodependenceprobe", "rounds of the three runtime settings (default 3).", "#2038"),
            Probe("FF_PGODEP_SCENE", "--pgodependenceprobe", "DeepCostProbe scene name (default \"path 1e33\").", "#2038"),
            Probe("FF_FP32_KFR", "--fp32parityprobe", "directory of .kfr scenes to compare the GPU deep routes with the CPU on.", "#2017"),
            Probe("FF_FP32_WARP", "--fp32parityprobe", "1 = the software D3D11 device (WARP).", "#2017"),
            Probe("FF_FP32_BACKEND", "--fp32parityprobe", "vulkan = the Vulkan device instead of D3D11.", "#2030"),
            Probe("FF_DEEPHOST_VIEW", "--deephostprobe", "Only the views whose name contains this text.", "#2206"),
            Probe("FF_DEEPHOST_BACKEND", "--deephostprobe", "d3d11 or vulkan: only that backend.", "#2206"),
            Probe("FF_DEEPHOST_REPS", "--deephostprobe", "Frames per view (default 5).", "#2206"),
            Probe("FF_DEEPHOST_CPU", "--deephostprobe", "0 = skip the CPU column.", "#2206"),
            Probe("FF_DEEPHOST_CHECK", "--deephostprobe", "0 = skip the colour check, 1 = run only it.", "#2028"),
            Probe("FF_GPUDEEPPERIOD_LA", "--gpudeepperiodprobe", "1 = the LA stage kernels alone.", "#1809"),
            Probe("FF_GPULA_SAMPLES", "--gpulaprobe", "pixels per scene to iterate exactly, scoring every column against them (default 0).", "#1819"),
            Probe("FF_GPULA_BACKEND", "--gpulaprobe", "backend filter (D3D11 / Vulkan).", "#1630"),
            Probe("FF_GPULA_MODES", "--gpulaprobe", "mode filter.", "#1630"),
            Probe("FF_DEEPCAL_BACKEND", "--deeproutecalprobe", "backend: d3d11, vulkan or cpu (default all).", "#1786"),
            Probe("FF_DEEPCAL_BUDGET_S", "--deeproutecalprobe", "calibration budget in seconds.", "#1786"),
            Probe("FF_DEEPCAL_STORE", "--deeproutecalprobe", "1 = also write the deep-route store.", "#1786"),
            Probe("FF_DEEPCAL_SIZE", "--deeproutecalprobe", "frame size WxH (default 480x270).", "#1789"),
            Probe("FF_GPULA_REPS", "--gpulaprobe", "repetitions.", "#1630"),
            Probe("FF_GPULA_SCENE", "--gpulaprobe", "scene filter.", "#1630"),
            Probe("FF_GPULA_SKEW", "--gpulaprobe", "compile the D3D11 LA kernel with the forced rounding difference (LaKernelSource.SkewPlainMagnitudesForTests).", "#1661"),
            Probe("FF_GPULA_WARP", "--gpulaprobe", "use the software D3D11 device (WARP, no TDR).", "#1630"),
            Probe("FF_LAPROBE_BITS", "--laprobe", "reference precision in bits (default 320).", "#1624"),
            Probe("FF_LAPROBE_CLIMB", "--laprobe", "climb-back option.", "#1624"),
            Probe("FF_LAPROBE_SAMPLES", "--laprobe", "sample count.", "#1624"),
            Probe("FF_LAPROBE_SCENE", "--laprobe", "scene filter.", "#1624"),
            Probe("FF_OIDN_AUX3D", "--oidnprobe", "1 = 3D auxiliary-buffer pass.", "#1338"),
            Probe("FF_OIDN_PNG", "--oidnprobe", "write PNGs.", "#1338"),
            Probe("FF_RSP_BIG", "Probes/RenderSurface", "the large view as WxH instead of the largest that fits (test big).", "#2433"),
            Probe("FF_RSP_ROUTES", "Probes/RenderSurface", "which routes to measure, comma-separated (native, native3, shared, ahead, upload, upahead, app).", "#2439"),
            Probe("FF_RSP_COMPOSITION", "Probes/RenderSurface", "how Avalonia hands its window to Windows (a Win32CompositionMode name).", "#2433"),
            Probe("FF_RSP_DPI", "Probes/RenderSurface", "pretend a screen scale: 144 is 150 %.", "#2433"),
            Probe("FF_RSP_RENDERING", "Probes/RenderSurface", "what Avalonia draws with (a Win32RenderingMode name).", "#2433"),
            Probe("FF_SA_TOL", "Vulkan smoke perturbation SA probe", "series-approximation tolerance."),
            Probe("FF_SOLID_CASES", "--solidregionprobe", "case filter.", "#1343"),
            Probe("FF_AA_CASES", "--adaptiveaaprobe", "case filter (2d = the 2D alt calculators alone).", "#1382"),
            Probe("FF_SOLID_GPU", "--solidregionprobe", "1 = run the GPU variant.", "#1394"),
            Probe("FF_SOLID_VIEW", "--solidregionprobe", "substring of a view name to run alone.", "#1343"),
            Probe("FF_PERIOD_ONLY", "--periodicityprobe", "Only the rows whose name contains this text.", "#1979"),
            Probe("FF_PERIOD_REPS", "--periodicityprobe", "Runs per row, off and on (default 9).", "#1979"),
            Probe("FF_PERIOD_CAP", "--periodicityprobe", "Iteration cap (default 2000).", "#1979"),
            Probe("FF_NOVA_REPS", "--novaearlyoutprobe", "timed runs per configuration (default 5; the median).", "#1979"),
            Probe("FF_NOVA_CAPS", "--novaearlyoutprobe", "comma-separated iteration caps (default 1500,6000).", "#1979"),
            Probe("FF_NOVA_VIEWS", "--novaearlyoutprobe", "substring of a view name to run alone.", "#1979"),
            Probe("FF_SIMDP_VIEWS", "--simdperiodicityprobe", "substring of a view name to run alone.", "#2298"),
            Probe("FF_SIMDP_REPS", "--simdperiodicityprobe", "timed frames per view (median; default 5).", "#2298"),
            Probe("FF_NOVA_OUT", "--novaearlyoutprobe", "directory for off / both / difference PNGs.", "#1979"),
            Probe("FF_ANIMCACHE_TYPE", "--animcacheprobe", "fractal type to run instead of HenonHeilesBasins (plays its first built-in animation).", "#2198"),
            Probe("FF_ANIMCACHE_QUALITY", "--animcacheprobe", "quality of the warm-up run: live (default; as the live view plays) or final (as the batch video).", "#2198"),
            Probe("FF_ANIMCACHE_LIMIT", "--animcacheprobe", "seconds to wait for the loop to be cached (default 600).", "#2198"),
            Probe("FF_LIVECLUSTER_TYPE", "--liveclusterprobe", "fractal type to run instead of HenonHeilesBasins (must split into exact tiles).", "#2200"),
            Probe("FF_LIVECLUSTER_TILE", "--liveclusterprobe", "tile size in pixels (default 192).", "#2200"),
            Probe("FF_LIVECLUSTER_REPS", "--liveclusterprobe", "frames to time (default 3).", "#2200"),
            Probe("FF_NOVA_SCAN", "--novaearlyoutprobe", "1 = map one plane's non-converged share instead.", "#1979"),
            Probe("FF_NOVA_X", "--novaearlyoutprobe", "scan centre, real part.", "#1979"),
            Probe("FF_NOVA_Y", "--novaearlyoutprobe", "scan centre, imaginary part.", "#1979"),
            Probe("FF_NOVA_ZOOM", "--novaearlyoutprobe", "scan zoom.", "#1979"),
            Probe("FF_NOVA_JULIA", "--novaearlyoutprobe", "1 = scan the Julia plane.", "#1979"),
            Probe("FF_NOVA_JC", "--novaearlyoutprobe", "scan Julia c, real (default -0.45).", "#1979"),
            Probe("FF_NOVA_CAP", "--novaearlyoutprobe", "scan iteration cap (default 1500).", "#1979"),

            // ── Tests ───────────────────────────────────────────────────────────
            new("FF_OIDN_ZIP", EnvVarKind.Text, EnvVarGroup.Test,
                "Path to the official OIDN release zip for the OIDN tests (skipped without it).", "unset", "#1338",
                Developer: true),
        ];

        private static readonly Dictionary<string, EnvVarEntry> s_byName =
            All.ToDictionary(e => e.Name, StringComparer.Ordinal);

        public static EnvVarEntry? Find(string name) => s_byName.GetValueOrDefault(name);

        /// <summary>The switches shown without the Advanced toggle.</summary>
        public static IEnumerable<EnvVarEntry> UserFacing => All.Where(e => !e.Developer);
    }
}
