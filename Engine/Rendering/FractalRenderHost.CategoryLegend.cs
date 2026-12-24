// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// The category legend (#2267): counts the frame on screen after it completed, on the render thread that
// drew it, and only while a legend is open (CategoryFrame.Wanted).

using System;
using System.Threading.Tasks;

using FracturingFog.Interefaces;
using FracturingFog.Models;

namespace FracturingFog.Rendering
{
    public sealed partial class FractalRenderHost
    {
        private void CountCategories()
        {
            if (BasinStats.Wanted) PublishBasins();   // #2285
            if (!CategoryFrame.Wanted) return;
            PublishCategories(themes: true);
        }

        private void PublishCategories(bool themes)
        {
            try
            {
                CategoryFrame.Publish(CategoryLegend.Of(ActiveAltCalculator ?? (object)_calculator, ViewState.FractalType,
                                                        ViewState.FractalParameters ?? new FractalParameters(), themes));
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidOperationException)
            {
                // The buffers were resized under the count: the next frame publishes its own.
            }
        }

        // #2285 — the basin measures of the frame on screen.
        private void PublishBasins()
        {
            try
            {
                BasinStats.Publish(ViewState.FractalType, BasinFieldPass.StatsOf(ActiveAltCalculator, ViewState.FractalType,
                                                                                 ViewState.FractalParameters ?? new FractalParameters()));
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidOperationException)
            {
                // Resized under the measurement: the next frame publishes its own.
            }
        }

        /// <summary>#2285 — measure and publish the frame on screen (the readout just opened).</summary>
        public void RefreshBasinStats() => Task.Run(PublishBasins);

        /// <summary>#2234 — measure the launch at the centre of the view on screen, off the UI thread, on a copy
        /// of its parameters.</summary>
        public Task<LyapunovReport?> MeasureLyapunov()
        {
            var type = ViewState.FractalType;
            var p = (ViewState.FractalParameters ?? new FractalParameters()).Clone();
            double x = ViewState.CenterX, y = ViewState.CenterY;
            return Task.Run(() => FracturingFog.Scattering.LyapunovReadout.AtViewCentre(type, p, x, y));
        }

        /// <summary>Publish the legend of the frame on screen (a legend just opened). A theme's categories
        /// need the escape counts, which may be on the GPU: those come with a fresh frame.</summary>
        public void RefreshCategoryLegend()
        {
            if (ActiveAltCalculator is null or global::FracturingFog.EscapeTimeCalculator)
            {
                if (ColorMap is ICategoryTheme) Trigger();
                else CategoryFrame.Publish(null);
            }
            else Task.Run(() => PublishCategories(themes: false));
        }
    }
}
