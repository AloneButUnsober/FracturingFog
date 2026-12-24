// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Interefaces/IGpuKernel.cs
//
// Interface boundary between the cross-platform engine (calculators) and
// the platform-specific GPU compute backend. Extracted from
// MandelbrotGpuKernel in Phase X.0 / Slice 0.1b so the calculator fleet no
// longer holds a direct reference to a Vortice D3D11-bound type. The
// concrete D3D11 implementation (MandelbrotGpuKernel) lives in the
// Windows-only FracturingFog.Rendering.D3D assembly.
//
// Cross-platform compute backends (an ILGPU-based kernel, a Silk.NET
// compute-shader path, a future Metal/Vulkan backend) implement this same
// interface and slot in at the same calculator boundary.

using System;

namespace FracturingFog.Rendering
{
    /// <summary>
    /// Which fractal escape-time recurrence the GPU kernel evaluates.
    /// Kept narrow on purpose — only the families the GPU shader hard-codes
    /// today. CPU calculators support a much wider catalogue via their own
    /// IFractalKernel dispatch.
    /// </summary>
    public enum FractalKind
    {
        Mandelbrot = 0,
        Julia = 1,
        BurningShip = 2,
        Tricorn = 3,
        /// <summary>#1173-I — z^d + c; param0 = the integer exponent d.</summary>
        Multibrot = 4,
        /// <summary>#1173-I — z^2 + c + p·z_prev; (param0, param1) = p.</summary>
        Phoenix = 5,
    }

    /// <summary>#1173-I — the #253 cross-fractal domain warp
    /// (<c>FractalDomainWarp.Apply</c>) for a GPU frame: each pixel's offset from the
    /// view centre is displaced before it iterates. <see cref="Strength"/> 0 = off
    /// (the default; the kernel's un-warped c is untouched). <see cref="K"/> is the
    /// field's angular rate (3 · frequency, 3 when the frequency is ≤ 0) and
    /// <see cref="HalfSpan"/> half the longer view span in plane units.</summary>
    public readonly record struct GpuDomainWarp(float Strength, float K, float HalfSpan)
    {
        public bool Active => Strength != 0f && HalfSpan > 0f;
    }

    /// <summary>#838 — one Buddhabrot-family uniform sample batch
    /// (<see cref="IGpuKernel.RunBuddhaBatch"/>, and its CPU twin
    /// <see cref="BuddhaUniformSampler"/>). <see cref="Samples"/> c values are drawn
    /// over the fixed domain from a stream keyed by (<see cref="Seed"/>,
    /// <see cref="Batch"/>, sample index); hits go to three bands split at
    /// <see cref="Low"/> / <see cref="Mid"/> on the class iteration. #1218 — an
    /// escaping orbit is drawn only when it escapes at or after
    /// <see cref="MinIter"/>.</summary>
    public readonly record struct GpuBuddhaBatch(
        int Width, int Height, double Scale, double MidX, double MidY,
        int MaxOrbit, bool InSet, bool HighDefinition, int Low, int Mid,
        uint Seed, int Batch, int Samples, int MinIter = 0);

    /// <summary>#1332 — the per-pixel outputs a deferred <see cref="IGpuKernel.RunDeferred"/>
    /// can leave on the GPU until a CPU reader asks for them.</summary>
    [Flags]
    public enum GpuAuxOutputs
    {
        None = 0,
        Iterations = 1,
        Smooth = 2,
        /// <summary>The final z and dz (four arrays, one GPU buffer).</summary>
        FinalZ = 4,
        All = Iterations | Smooth | FinalZ,
    }

    /// <summary>
    /// Per-pixel SP escape-time compute backend exposed to the calculator
    /// fleet. Implementations are thread-affine — a single caller drives
    /// Run() from the calc thread; serialisation with the renderer's
    /// immediate context is the implementation's concern.
    ///
    /// Phase 4 of the Mandelbrot GPU path adds the optional <c>colorDst</c>
    /// out-buffer: when non-null AND <see cref="HasGpuPalette"/> is true,
    /// the kernel writes packed BGRA directly and the calculator skips its
    /// CPU palette pass.
    /// </summary>
    public interface IGpuKernel : IDisposable
    {
        /// <summary>True when SetPalette has been called with a non-null,
        /// HLSL/SPIR-V-compatible palette AND the implementation cached a
        /// compiled colour-emitting shader for it.</summary>
        bool HasGpuPalette { get; }

        /// <summary>Last dispatch latency in milliseconds (host-side wall
        /// clock around the Map/Dispatch/Unmap cycle). For perf overlays.</summary>
        double LastDispatchMs { get; }

        /// <summary>Last readback latency in milliseconds.</summary>
        double LastReadbackMs { get; }

        /// <summary>#1329 — the last frame's per-stage GPU time from GPU timestamp
        /// queries (device clock, so queue latency and host copies are excluded).
        /// Null when the device has no timestamps, the frame was aborted, or the
        /// backend doesn't measure.</summary>
        GpuStageTimes? LastGpuStageTimes => null;

        /// <summary>Activate a GPU-side palette evaluator. Pass null to
        /// disable the colour write path and fall back to CPU palette pass.
        /// Multiple palettes are compiled lazily and cached by PaletteId.</summary>
        void SetPalette(FracturingFog.Interefaces.IGpuHlslPalette? palette);

        /// <summary>Run the SP escape-time kernel. Output buffers are
        /// filled in-place; callers must size them to width*height before
        /// the call. #1173-J — <paramref name="trapDst"/>, when non-null and the
        /// active palette is an orbit palette (<see cref="IGpuOrbitPalette"/>), receives
        /// the per-pixel orbit-trap minimum the CPU orbit path writes to
        /// <c>TrapBuffer</c> (0 for in-set pixels); otherwise it is left untouched.</summary>
        void Run(
            int width, int height,
            double centerX, double centerY,
            double scale, int maxIter, double bailout2,
            int[] iterDst, float[] smoothDst,
            float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst,
            int[]? perRowMaxIter = null,
            FractalKind kind = FractalKind.Mandelbrot,
            float param0 = 0f, float param1 = 0f,
            uint[]? colorDst = null,
            float[]? trapDst = null,
            GpuDomainWarp warp = default);

        /// <summary>#1394 — the backend honours <see cref="PixelMask"/>.</summary>
        bool SupportsPixelMask => false;

        /// <summary>#1394 — when set, the following <see cref="Run"/>, <see cref="RunPerturb"/>,
        /// <see cref="RunPerturbSA"/> and <see cref="RunPerturbFloatExp"/> dispatches
        /// compute only the marked pixels and write back only those: every other element
        /// of the caller's arrays (colour and trap included) keeps what it held. A marked
        /// pixel gets the bytes an unmasked dispatch gives it (same shader, same
        /// instructions). A mask of another size than the dispatch is ignored (every
        /// pixel), and <see cref="RunDeferred"/> reads everything back while one applies.
        /// Null = every pixel. Ignored unless <see cref="SupportsPixelMask"/>.</summary>
        GpuPixelMask? PixelMask { get => null; set { } }

        /// <summary>#1332 — <see cref="RunDeferred"/> really defers (it is <see cref="Run"/>
        /// otherwise).</summary>
        bool SupportsDeferredReadback => false;

        /// <summary>#1332 — <see cref="Run"/>, but the iteration, smooth and final-z outputs
        /// may stay on the GPU: the colour and trap outputs come back as usual, and the
        /// returned set names what did NOT. <see cref="ReadDeferred"/> copies those into
        /// the arrays handed here; until then the arrays hold whatever they held before.
        /// The kernel keeps one pending frame: its next dispatch into the shared output
        /// buffers first copies a pending frame into its arrays, or drops it when that
        /// dispatch targets the same arrays (which it is about to overwrite). The default
        /// reads everything back.</summary>
        GpuAuxOutputs RunDeferred(
            int width, int height,
            double centerX, double centerY,
            double scale, int maxIter, double bailout2,
            int[] iterDst, float[] smoothDst,
            float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst,
            int[]? perRowMaxIter = null,
            FractalKind kind = FractalKind.Mandelbrot,
            float param0 = 0f, float param1 = 0f,
            uint[]? colorDst = null,
            float[]? trapDst = null,
            GpuDomainWarp warp = default)
        {
            Run(width, height, centerX, centerY, scale, maxIter, bailout2,
                iterDst, smoothDst, finalZrDst, finalZiDst, finalDrDst, finalDiDst,
                perRowMaxIter, kind, param0, param1, colorDst, trapDst, warp);
            return GpuAuxOutputs.None;
        }

        /// <summary>#1332 — copy the given outputs of the pending deferred frame into the
        /// arrays it was handed. <paramref name="iterDst"/> names the frame (its
        /// iteration array): a no-op when that frame is no longer pending (already read,
        /// flushed, or superseded) or the outputs were read already. Thread-safe against
        /// the kernel's dispatches.</summary>
        void ReadDeferred(int[] iterDst, GpuAuxOutputs outputs) { }

        /// <summary>#2028 — forget the pending deferred frame <paramref name="iterDst"/> names
        /// (no-op when it isn't pending): its owner is about to overwrite those arrays
        /// itself, and a later dispatch of another frame must not copy it into them.</summary>
        void DropDeferred(int[] iterDst) { }

        /// <summary>#2028 — the backend honours <see cref="DeepShade"/>.</summary>
        bool SupportsDeepShade => false;

        /// <summary>#2028 — compile the deep colour pass for a palette (cached by PaletteId).
        /// False when it has no HLSL body or doesn't compile: the CPU colours then.</summary>
        bool PrepareDeepShade(FracturingFog.Interefaces.IGpuHlslPalette palette) => false;

        /// <summary>#2028 — when set, a following <see cref="RunPerturb"/>,
        /// <see cref="RunPerturbSA"/>, <see cref="RunPerturbLa"/>, <see cref="RunPerturbFloatExp"/>,
        /// <see cref="RunPerturbFloat2"/> or <see cref="RunPerturbLaFloatExp"/> of its size
        /// colours the frame on the GPU, reads only the colour back, leaves the iterations
        /// and the final z / dz pending (<see cref="ReadDeferred"/>) and marks the request
        /// <see cref="GpuDeepShade.Done"/>. The smooth array is not written. Ignored under a
        /// <see cref="PixelMask"/>.</summary>
        GpuDeepShade? DeepShade { get => null; set { } }

        /// <summary>#1332 — right after <see cref="RunDeferred"/>: whether any pixel of
        /// that frame escaped (iteration &lt; maxIter), counted on the GPU, so a caller
        /// can answer "is the frame all in set?" without reading the iterations back.
        /// Null when the backend didn't count (no per-row caps are honoured here, so a
        /// frame run with them is never counted).</summary>
        bool? LastDeferredAnyEscaped => null;

        /// <summary>#1426 — counted with <see cref="LastDeferredAnyEscaped"/>: the frame's
        /// in-set pixels (iteration ≥ maxIter) and late escapes (maxIter / 2 ≤ iteration
        /// &lt; maxIter, <c>IterationRescue.LateFrom</c>), so the partial-solid check needn't
        /// read the iterations back either. Null when the backend didn't count.</summary>
        (int InSet, int Late)? LastDeferredCounts => null;

        /// <summary>True when this backend can run the deep-zoom PERTURBATION
        /// kernel (<see cref="RunPerturb"/>) — i.e. the device has FP64 support
        /// and the double perturbation shader compiled. Backends that only carry
        /// the shallow FP32 escape-time kernel return false, and the calculator
        /// keeps deep zoom on the CPU. See issue #82 / dev-plan §14.</summary>
        bool SupportsPerturbation => false;

        /// <summary>#1331 — the float-exp perturbation kernel (fp32 mantissa + int
        /// exponent, no fp64) is available: <see cref="RunPerturbFloatExp"/>.</summary>
        bool SupportsPerturbationFloatExp => false;

        /// <summary>#1331 — <see cref="RunPerturb"/> on the float-exp kernel: same
        /// inputs and outputs, all-fp32 arithmetic (for weak- or no-fp64 GPUs).</summary>
        void RunPerturbFloatExp(
            int width, int height,
            double scale, int maxIter, double escapeRadius2,
            double offsetX0, double offsetY0,
            double[] refZr, double[] refZi, int refLen,
            int[] iterDst, float[] smoothDst,
            float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst)
            => throw new NotSupportedException("This GPU kernel has no float-exp perturbation path.");

        /// <summary>#2030 — the two-float perturbation kernel (δ and the reference orbit as
        /// unevaluated sums of two floats, ~48 bits, no fp64) is available:
        /// <see cref="RunPerturbFloat2"/>.</summary>
        bool SupportsPerturbationFloat2 => false;

        /// <summary>#2030 — <see cref="RunPerturbFloatExp"/> in two-float arithmetic: the
        /// same inputs, outputs and entries (scaled / float-exp), about the double
        /// kernel's accuracy.</summary>
        void RunPerturbFloat2(
            int width, int height,
            double scale, int maxIter, double escapeRadius2,
            double offsetX0, double offsetY0,
            double[] refZr, double[] refZi, int refLen,
            int[] iterDst, float[] smoothDst,
            float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst)
            => throw new NotSupportedException("This GPU kernel has no two-float perturbation path.");

        /// <summary>#1173-M — short backend name for the HUD / status bar
        /// ("D3D11", "Vulkan").</summary>
        string BackendLabel => GetType().Name;

        /// <summary>#1457 — the adapter / device the kernel runs on (e.g. "NVIDIA
        /// GeForce GT 710"), for the window title's GPU compute line; null when
        /// unknown.</summary>
        string? DeviceName => null;

        /// <summary>#1665 — a stable key for this device (backend, adapter, ids, driver;
        /// the #1339 group-shape store's key): the deep-route calibration store keys its
        /// GPU rows by it. Null when unknown (no measured route applies).</summary>
        string? DeviceKey => null;

        /// <summary>Run the deep-zoom perturbation kernel over a precomputed
        /// reference orbit (Hi-limb doubles, length <paramref name="refLen"/>),
        /// the GPU twin of <c>MandelbrotCalculator.ComputePixelPTRebased</c>.
        /// Fills <paramref name="iterDst"/> + smooth + finalZD (zr,zi,drv,div)
        /// so the caller drives colour/dist/normal writeback itself. dc for
        /// pixel (x,y) = (offsetX0 + x, offsetY0 + y) · scale. Only valid when
        /// <see cref="SupportsPerturbation"/> is true.
        /// <para>#1660 — every deep kernel (this, LA, SA, orbit, float-exp) writes the
        /// derivative SCALED: finalDr/finalDi = dz/dc · 2^ILogB(scale). Multiply by
        /// <see cref="GpuPerturbDerivative.Unscale"/> (in double) for dz/dc.</para></summary>
        void RunPerturb(
            int width, int height,
            double scale, int maxIter, double escapeRadius2,
            double offsetX0, double offsetY0,
            double[] refZr, double[] refZi, int refLen,
            int[] iterDst, float[] smoothDst,
            float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst)
            => throw new NotSupportedException(
                "This GPU kernel has no perturbation path (SupportsPerturbation is false).");

        /// <summary>#1630 (epic #1623, S7) — the LA stage perturbation kernel
        /// (<see cref="RunPerturbLa"/>, fp64) is available.</summary>
        bool SupportsPerturbationLa => false;

        /// <summary>#1630 — the GPU twin of <c>MandelbrotCalculator.EvaluateLa</c> (AT,
        /// stages, plain tail with climbing back): <paramref name="laSteps"/> /
        /// <paramref name="laInts"/> are <c>LaStageTable.GpuSteps</c> / <c>GpuInts</c> (or <c>GpuIntsNoClimb</c>),
        /// <paramref name="at"/> the frame's AT (Len 0 = none). Same outputs as
        /// <see cref="RunPerturb"/>. Only valid when <see cref="SupportsPerturbationLa"/>.</summary>
        void RunPerturbLa(
            int width, int height,
            double scale, int maxIter, double escapeRadius2,
            double offsetX0, double offsetY0,
            double[] refZr, double[] refZi, int refLen,
            double[] laSteps, uint[] laInts, int stages, GpuLaAt at,
            int[] iterDst, float[] smoothDst,
            float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst)
            => throw new NotSupportedException("This GPU kernel has no LA perturbation path.");

        /// <summary>#1664 — the float-exp LA kernel (<see cref="RunPerturbLaFloatExp"/>, no
        /// fp64 needed) is available.</summary>
        bool SupportsPerturbationLaFloatExp => false;

        /// <summary>#1664 — <see cref="RunPerturbLa"/> in float-exp (LaKernelSource.BuildFloatExp):
        /// <paramref name="laStepsFx"/> is <c>LaStageTable.GpuStepsFloatExp</c>, the reference
        /// orbit goes up with an exponent per entry. #1819 — δ and what it depends on are two
        /// floats per number (~48 bits). Same outputs. Only valid when
        /// <see cref="SupportsPerturbationLaFloatExp"/>. #1882 — the pixel scale is
        /// <paramref name="scale"/> · 2^<paramref name="scaleExp2"/> (past double's range), and
        /// the derivative outputs are dz/dc · 2^E with E = ILogB(scale) + scaleExp2.</summary>
        void RunPerturbLaFloatExp(
            int width, int height,
            double scale, int maxIter, double escapeRadius2,
            double offsetX0, double offsetY0,
            double[] refZr, double[] refZi, int refLen,
            uint[] laStepsFx, uint[] laInts, int stages, GpuLaAt at,
            int[] iterDst, float[] smoothDst,
            float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst,
            int scaleExp2 = 0)
            => throw new NotSupportedException("This GPU kernel has no float-exp LA perturbation path.");

        /// <summary>#88 / G4.5 — true when this backend can run the perturbation kernel
        /// with a Series-Approximation prelude (<see cref="RunPerturbSA"/>).</summary>
        bool SupportsPerturbationSA => false;

        /// <summary>#88 / G4.5 — <see cref="RunPerturb"/> with a Series-Approximation
        /// prelude: each pixel first skips analytically to iteration k with the uploaded
        /// <c>SeriesApproximation</c> coefficients (A/B/C/D, length ≥ refLen + 1; k from
        /// the same FindSkip test as the CPU, valid up to <paramref name="safeMax"/>),
        /// then runs the same rebased δ loop. Only valid when
        /// <see cref="SupportsPerturbationSA"/> is true. <paramref name="safeMax"/> 0
        /// disables the SA skip. #88 / G4.5b — <paramref name="blaCoeffs"/>
        /// (<c>BlaTable.GpuCoefficients</c>: 5 doubles per entry, A re/im, B re/im, r²)
        /// with <paramref name="blaLevels"/> &gt; 1 adds the BLA skip inside the loop;
        /// null / 0 leaves it off.</summary>
        void RunPerturbSA(
            int width, int height,
            double scale, int maxIter, double escapeRadius2,
            double offsetX0, double offsetY0,
            double[] refZr, double[] refZi, int refLen,
            double saTolerance, int safeMax,
            double[] aR, double[] aI, double[] bR, double[] bI,
            double[] cR, double[] cI, double[] dR, double[] dI,
            int[] iterDst, float[] smoothDst,
            float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst,
            double[]? blaCoeffs = null, int blaLevels = 0)
            => throw new NotSupportedException(
                "This GPU kernel has no SA perturbation path (SupportsPerturbationSA is false).");

        /// <summary>#838 / G4.7 — true when this backend can run the Buddhabrot
        /// uniform sample pass (<see cref="RunBuddhaBatch"/>).</summary>
        bool SupportsBuddhabrot => false;

        /// <summary>#838 / G4.7 — run one Buddhabrot-family uniform sample batch on the
        /// GPU and ADD its hits into the three band histograms (W x H each). Only valid
        /// when <see cref="SupportsBuddhabrot"/> is true.</summary>
        void RunBuddhaBatch(in GpuBuddhaBatch batch, uint[] hitsR, uint[] hitsG, uint[] hitsB)
            => throw new NotSupportedException("This GPU kernel has no Buddhabrot path (SupportsBuddhabrot is false).");

        /// <summary>#607 / G4.6 — true when this backend can run the orbit-accumulating
        /// perturbation kernel (<see cref="RunPerturbOrbit"/>).</summary>
        bool SupportsPerturbationOrbit => false;

        /// <summary>#607 / G4.6 — <see cref="RunPerturb"/> that also accumulates the
        /// orbit-colouring inputs in <paramref name="orbitMask"/> (<c>GpuOrbitInputs</c>
        /// bits) on the reconstructed z = Z[m] + δ, the GPU twin of the CPU deep orbit
        /// path. Writes their means to <paramref name="orbitDst"/>: one float per
        /// mask'd input, in bit order, per pixel (0 for in-set pixels).
        /// <paramref name="centerRe"/>/<paramref name="centerIm"/> is the view centre
        /// (the triangle-inequality sample's c = centre + dc). Only valid when
        /// <see cref="SupportsPerturbationOrbit"/> is true.</summary>
        void RunPerturbOrbit(
            int width, int height,
            double scale, int maxIter, double escapeRadius2,
            double offsetX0, double offsetY0,
            double[] refZr, double[] refZi, int refLen,
            int orbitMask, double centerRe, double centerIm,
            int[] iterDst, float[] smoothDst,
            float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst,
            float[] orbitDst)
            => throw new NotSupportedException(
                "This GPU kernel has no orbit perturbation path (SupportsPerturbationOrbit is false).");
    }

    /// <summary>#1660 — the deep perturbation kernels' derivative output
    /// (<see cref="IGpuKernel.RunPerturb"/> and its LA / SA / orbit / float-exp twins).
    /// |dz/dc| ≈ 1/pixel passes float's 3.4e38 past zoom ~1e35, so a plain float
    /// derivative came back as ±inf and the normals and distance estimate built from it
    /// were garbage. The kernels write dz/dc · 2^E instead, E = <c>Math.ILogB(scale)</c>,
    /// which stays near |z| ln|z| / (distance in pixels): in float range at any depth.
    /// A power of two is exact both ways, so where the plain float was finite the
    /// decoded value is the same, bit for bit.</summary>
    public static class GpuPerturbDerivative
    {
        /// <summary>The factor that turns a kernel's derivative output back into dz/dc:
        /// 2^-E, E = <c>Math.ILogB(scale)</c>. Apply in double.</summary>
        public static double Unscale(double scale) => Math.ScaleB(1.0, -Math.ILogB(scale));
    }
}
