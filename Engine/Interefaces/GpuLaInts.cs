// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

namespace FracturingFog.Rendering
{
    /// <summary>The LA kernels' integer buffer (t3 of LaKernelSource's kernels, <c>gLaInt</c>):
    /// two words per stage (its first step, its step count without the sentinel), then
    /// <see cref="StepWords"/> words per step (Len, Next, Up). Written by
    /// <c>LaStageTable</c> and <c>LaStageTableFx</c>, read by both backends.</summary>
    public static class GpuLaInts
    {
        /// <summary>Words per step.</summary>
        public const int StepWords = 3;

        /// <summary>An empty buffer for <paramref name="steps"/> steps with the stage words set.</summary>
        public static uint[] Create(ReadOnlySpan<int> stageStart, ReadOnlySpan<int> stageCount, int steps)
        {
            int s = stageStart.Length;
            var a = new uint[2 * s + StepWords * steps];
            for (int k = 0; k < s; k++) { a[2 * k] = (uint)stageStart[k]; a[2 * k + 1] = (uint)stageCount[k]; }
            return a;
        }

        /// <summary>Step <paramref name="i"/>'s words. <paramref name="up"/> (#1822): the step of
        /// the stage above that starts where this one does (<c>LaStageTable.Up</c>), or -1: no
        /// climb there.</summary>
        public static void SetStep(uint[] a, int stages, int i, int len, int next, int up)
        {
            int o = 2 * stages + StepWords * i;
            a[o] = (uint)len; a[o + 1] = (uint)next; a[o + 2] = (uint)up;
        }

        /// <summary>#1809 — the longest step (iterations): the periodicity check's cap guard.</summary>
        public static int MaxLen(uint[] a, int stages)
        {
            uint m = 0;
            for (int o = 2 * stages; o < a.Length; o += StepWords) m = Math.Max(m, a[o]);
            return (int)m;
        }
    }
}
