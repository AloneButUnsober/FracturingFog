// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #749 — the 3D-fractal GPU kernels must actually JIT. They silently did not:
// every kernel called System.Math.Clamp(double,double,double), which lowers to
// a call to Math.ThrowMinMaxException, and ILGPU cannot compile the Throw IL
// that leaves in the kernel graph ("Not supported IL instruction of type
// 'Throw'"). So LoadAutoGroupedStreamKernel threw for all eight families, the
// calculators fell back to the CPU ShadingPipeline, and the whole 3D GPU test
// family was passing trivially via that fallback -- never exercising the kernel.
//
// Fixed by GpuKernelUtils.Clamp (a branch-only, throw-free clamp; byte-identical
// for ordered bounds) replacing every device-path Math.Clamp. This test locks it
// in: each family kernel is JIT-loaded on the ILGPU CPU accelerator (forced via
// GpuAcceleratorHost.SetTestOverride so it is device-independent and available on
// every CI runner) and TryInit must succeed. A reintroduced Math.Clamp -- or any
// other throw -- in a kernel path fails the load and trips this test.
//
// JIT only, no render: the compile is what #749 was about, and it keeps the test
// cheap (no per-pixel CPU-accelerator raymarch). UserBulbGpuCalculator is covered
// by its own suite; it owns its accelerator (ignores the override) so it is not
// forced onto the CPU device here.

using System;
using System.Linq;
using System.Reflection;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using ILGPU;
using ILGPU.Backends.EntryPoints;
using ILGPU.Backends.OpenCL;
using ILGPU.Backends.PTX;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using ILGPU.Runtime.OpenCL;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S749Gpu3DKernelJitTests
{
    public static readonly TheoryData<Type> FamilyCalculators = new()
    {
        typeof(MandelbulbGpuCalculator),
        typeof(MandelboxGpuCalculator),
        typeof(MengerGpuCalculator),
        typeof(SierpinskiGpuCalculator),
        typeof(QJuliaGpuCalculator),
        typeof(QMandelGpuCalculator),
        typeof(KleinianGpuCalculator),
        typeof(BicomplexGpuCalculator),
        typeof(KifsFoldGpuCalculator),   // #1173-D
        typeof(CoquaternionGpuCalculator),   // #1173-G
        typeof(AmazingOctahedronGpuCalculator),   // #2229: the shared kernel over a distance struct
    };

    [Theory]
    [MemberData(nameof(FamilyCalculators))]
    public void Family_Kernel_Jits_On_Cpu_Accelerator(Type calcType)
    {
        using var ctx = GpuAcceleratorHost.CreateContext();
        var cpuDev = ctx.Devices.FirstOrDefault(d => d.AcceleratorType == AcceleratorType.CPU);
        Assert.NotNull(cpuDev); // ILGPU always exposes a CPU device.
        using var acc = cpuDev!.CreateAccelerator(ctx);

        AssertKernelJits(calcType, acc,
            "#749 regression — a Math.Clamp or other throw is back?");
    }

    // #1164 — the CPU accelerator has .NET math for every intrinsic, so the test
    // above can't see backend-specific failures. On CUDA every family failed to
    // load ("SinF does not have an intrinsic implementation for this backend")
    // because the context lacked ILGPU.Algorithms, and the app silently rendered
    // on the CPU. JIT each family on every real fp64 GPU device present, through
    // the same GpuAcceleratorHost.CreateContext the app uses. A GPU-less runner
    // has no such device and the test passes vacuously; on a dev box with a GPU
    // it catches the next backend gap.
    [Trait(TestSpeed.Name, TestSpeed.Slow)]
    [Theory]
    [MemberData(nameof(FamilyCalculators))]
    public void Family_Kernel_Jits_On_Every_Gpu_Device(Type calcType)
    {
        using var ctx = GpuAcceleratorHost.CreateContext();
        foreach (var dev in ctx.Devices.Where(d =>
                     d.AcceleratorType != AcceleratorType.CPU && GpuAcceleratorHost.SupportsFloat64(d)))
        {
            // CUDA launch failures are sticky for the whole PROCESS. Another test
            // in this run may have launched a kernel that faulted on this device
            // (#1169 / #1170 on weak hardware) — then the device is unusable here
            // and that is not this test's subject. JIT never launches, so it can't
            // be the cause; skip rather than misreport.
            Accelerator acc;
            try { acc = dev.CreateAccelerator(ctx); }
            catch (ILGPU.Runtime.Cuda.CudaException ex)
            {
                Assert.Skip($"{dev.Name} unusable in this process (sticky CUDA fault from an earlier test: {ex.Message})");
                return;
            }
            using (acc)
                AssertKernelJits(calcType, acc,
                    $"on {dev.AcceleratorType} '{dev.Name}' (#1164 — missing EnableAlgorithms or another backend gap?)",
                    skipOnStickyFault: true);
        }
    }

    // #2229 — the same back ends without a card: ILGPU generates the CUDA (PTX) and OpenCL code from the
    // kernel method alone, so a gap like #1164 fails on every machine, also where the test above has no
    // device or the card has no memory left for a context. The driver's own compile and the run still
    // need the card.
    [Theory]
    [MemberData(nameof(FamilyCalculators))]
    public void Family_Kernel_Compiles_For_Cuda_And_OpenCL_Without_A_Card(Type calcType)
    {
        using var ctx = GpuAcceleratorHost.CreateContext();
        using var acc = ctx.Devices.First(d => d.AcceleratorType == AcceleratorType.CPU).CreateAccelerator(ctx);
        MethodInfo[] kernels = Array.Empty<MethodInfo>();
        AssertKernelJits(calcType, acc, "on the CPU accelerator", inspect: inst => kernels = KernelMethods(inst));
        Assert.NotEmpty(kernels);
        CompileOffline(ctx, kernels);
    }

    /// <summary>#1202 — the same for the User Bulb: the built-in power map, and the kernels made from an
    /// equation, with and without the orbit pass of the orbit colour drivers.</summary>
    [Theory]
    [InlineData(null, false, false)]
    [InlineData("z^8 + c", false, false)]
    [InlineData("z^8 + c", false, true)]
    [InlineData("qpow(z, 2) + c", true, true)]
    [InlineData("sin(z) + exp(z) + c", false, false)]   // #2397 — GpuMath
    [InlineData("qsin(z) + qexp(z) + c", true, false)]
    [InlineData("z^3 - 0.5*z + qmul(qconj(z), c)*z.w + c", true, true, true)]   // #115 — with the exact derivative
    public void User_Bulb_Kernel_Compiles_For_Cuda_And_OpenCL_Without_A_Card(string? source, bool quat, bool orbit, bool exact = false)
    {
        using var ctx = GpuAcceleratorHost.CreateContext();
        using var acc = ctx.Devices.First(d => d.AcceleratorType == AcceleratorType.CPU).CreateAccelerator(ctx);
        GpuAcceleratorHost.SetTestOverride(acc);
        try
        {
            using var sandbox = new UserBulbSandboxGpuCompiler();
            Delegate load;
            if (source is null) load = UserBulbGpuDispatch.Load(acc, UserBulbShadeKernel.Kernel);
            else
            {
                var map = exact ? UserBulbQuatPolynomial.TryCreate(FracturingFog.Models.SandboxBulbExpression.Parse(source, Array.Empty<string>()), out _) : null;
                Assert.Equal(exact, map is not null);
                Assert.True(sandbox.TryCompile(source, Array.Empty<string>(), quat, orbit, map), sandbox.LastError);
                load = (Delegate)typeof(UserBulbSandboxGpuCompiler).GetField("_kernel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sandbox)!;
            }
            var kernels = KernelMethods(load.Target!);   // the launcher sits inside the lambda that Load returns
            Assert.NotEmpty(kernels);
            CompileOffline(ctx, kernels);
        }
        finally { GpuAcceleratorHost.SetTestOverride(null); }
    }

    private static void CompileOffline(Context ctx, MethodInfo[] kernels)
    {
        foreach (var kernel in kernels)
        {
            var entry = EntryPointDescription.FromImplicitlyGroupedKernel(kernel);
            // Kepler: the oldest architecture in use here (GT 710); ILGPU's code only gains instructions after it.
            var arch = CudaArchitecture.SM_35;
            using var ptx = new PTXBackend(ctx, new CudaCapabilityContext(arch), arch, CudaInstructionSet.ISA_43, null!);
            Assert.Contains(".entry", ((PTXCompiledKernel)ptx.Compile(entry, KernelSpecialization.Empty)).PTXAssembly);
            using var cl = new CLBackend(ctx, new CLCapabilityContext(float16: false, float64: true, genericAddressSpace: true, int64_Atomics: false, subGroups: false),
                CLDeviceVendor.Intel, CLCVersion.CL20);
            Assert.Contains("kernel void", ((CLCompiledKernel)cl.Compile(entry, KernelSpecialization.Empty)).Source);
        }
    }

    /// <summary>The kernel methods behind a calculator's loaded launchers.</summary>
    private static MethodInfo[] KernelMethods(object calc)
        => calc.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Select(f => f.GetValue(calc)).OfType<Delegate>()
            .Select(d => d.TryGetKernel(out var k) ? k : null).OfType<Kernel>()
            .Select(k => ((EntryPoint)s_entryPoint.GetValue(k.CompiledKernel)!).MethodInfo).ToArray();

    // Not public in ILGPU 1.5.
    private static readonly PropertyInfo s_entryPoint = typeof(ILGPU.Backends.CompiledKernel)
        .GetProperty("EntryPoint", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

    private static void AssertKernelJits(Type calcType, Accelerator acc, string hint, bool skipOnStickyFault = false, Action<object>? inspect = null)
    {
        GpuAcceleratorHost.SetTestOverride(acc);
        try
        {
            var inst = Activator.CreateInstance(calcType)!;
            try
            {
                var tryInit = calcType.GetMethod("TryInit",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
                bool ok = (bool)tryInit.Invoke(inst, null)!;
                var lastError = (string)calcType.GetProperty("LastError")!.GetValue(inst)!;
                if (!ok && skipOnStickyFault && lastError.Contains("unspecified launch failure", StringComparison.Ordinal))
                    Assert.Skip($"device poisoned by an earlier test's CUDA fault: {lastError}");
                Assert.True(ok, $"{calcType.Name} kernel failed to JIT {hint}: {lastError}");
                inspect?.Invoke(inst);
            }
            finally
            {
                (inst as IDisposable)?.Dispose();
            }
        }
        finally
        {
            GpuAcceleratorHost.SetTestOverride(null);
        }
    }
}
