// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering.D3D/GpuFiniteSource.cs (#2280 ODE template, #2279 black-hole shadow kernel)
//
// The finiteness test the GPU Dormand–Prince kernels use to reject a step whose error estimate is NaN
// or infinite, as the C# integrator (ScatteringIntegrator.Trace) does. One HLSL source for FXC (D3D11)
// and DXC (Vulkan); the file is linked into Rendering.Vulkan.
//
// Why it is not plain IEEE:
//  • v - v == 0 is the IEEE test, but compilers and drivers may assume float arithmetic makes no NaN
//    or infinity and fold it to true. The Vulkan specification allows this: unless the entry point
//    declares the SignedZeroInfNanPreserve execution mode for the operand's width, the NotInf and
//    NotNaN flags are assumed (Vulkan specification, "Precision and Operation of SPIR-V
//    Instructions"; see Docs/Resources-Bibliography.md#vulkan-spec-spirv-precision). #2163 found the
//    fold in the ODE template's fp64 build (RTX 5080, Vulkan) and replaced it by an exponent-bit test.
//  • The exponent-bit test alone, (asuint(v) & 0x7f800000) != 0x7f800000, still folded in the fp32
//    build on the RTX 5080 (#2280): a compiler that assumes v is finite can recognise the mask test as
//    a class test on v and fold it the same way.
//  • So the bits pass through an operand the compiler cannot see: a cbuffer word the host always
//    writes as zero. ((bits ^ zero) & mask) != mask is the same test at run time, but no longer a test
//    on v's bits alone, so no assumption about v can decide it. Cost: one integer XOR per test.
//
// Declaring SignedZeroInfNanPreserve (VK_KHR_shader_float_controls, or Vulkan 1.2) would give the
// guarantee on Vulkan, but the device context is Vulkan 1.1 without that extension, the mode needs the
// device's shaderSignedZeroInfNanPreserveFloat32 property, and it stops the driver's fast-math for all
// float arithmetic, not only these tests. D3D11 has no per-shader equivalent beyond FXC's IEEE
// strictness option (measured in the #2280 PR). The opaque operand works on every backend at no cost.
//
// Each kernel names its always-zero cbuffer word (FiniteZero) and pastes Hlsl after REAL / DBL are
// defined. The host's constant-buffer struct must leave that word zero.

namespace FracturingFog.Rendering;

public static class GpuFiniteSource
{
    /// <summary>The name of the always-zero cbuffer word each kernel declares for <see cref="Hlsl"/>.</summary>
    public const string ZeroWord = "FiniteZero";

    /// <summary>bool Finite(REAL v): false for NaN and ±infinity, in float or (DBL) double.</summary>
    public const string Hlsl = """
// Finite by the exponent bits, through the always-zero cbuffer word FiniteZero (GpuFiniteSource, #2280).
#if DBL
bool Finite(REAL v) { uint lo, hi; asuint(v, lo, hi); return ((hi ^ FiniteZero) & 0x7ff00000u) != 0x7ff00000u; }
#else
bool Finite(REAL v) { return ((asuint(v) ^ FiniteZero) & 0x7f800000u) != 0x7f800000u; }
#endif
""";
}
