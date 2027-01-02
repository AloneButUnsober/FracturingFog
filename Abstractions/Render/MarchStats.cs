// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

namespace FracturingFog.Render
{
    /// <summary>#2515 — what the rays of a ray-marched frame did.</summary>
    /// <param name="Rays">Rays that met the cull sphere.</param>
    /// <param name="Steps">Steps they took together.</param>
    /// <param name="OutOfSteps">Rays that had neither hit the surface nor left the sphere after the last step allowed.</param>
    public sealed record MarchStats(long Rays, long Steps, long OutOfSteps)
    {
        public double StepsPerRay => Rays > 0 ? (double)Steps / Rays : 0;
        public double OutOfStepsShare => Rays > 0 ? (double)OutOfSteps / Rays : 0;
    }

    /// <summary>#2515 — a calculator that counts them.</summary>
    public interface IMarchStatsSource
    {
        /// <summary>Null when the last frame was not counted.</summary>
        MarchStats? LastMarch { get; }
    }
}
