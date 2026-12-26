// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Imaging/PosterJob.cs
//
// #2085 — what the Poster form hands the host: the saved file size, the turn,
// the framing mode, the screen it is framed against, the watermark and the
// format. The same record builds the batch arguments for "Copy as command", so
// the form, the export and the --batch run cannot drift apart.

using System.Collections.Generic;
using System.Globalization;
using FracturingFog.Batch;

namespace FracturingFog.Imaging
{
    /// <param name="Width">Saved file width in pixels.</param>
    /// <param name="Height">Saved file height in pixels.</param>
    /// <param name="Rotate">Render the transposed size and turn it 90° clockwise.</param>
    /// <param name="Fit">How a shape different from the screen is reconciled.</param>
    /// <param name="FrameW">On-screen width the view is framed on.</param>
    /// <param name="FrameH">On-screen height the view is framed on.</param>
    /// <param name="WatermarkName">A saved custom watermark, or null for the default.</param>
    /// <param name="Format">png, tiff or bmp.</param>
    /// <param name="Dpi">Pixels per inch stamped into the file (0 = encoder default).</param>
    /// <param name="Flatten">#1283: flatten see-through pixels over this colour (0xFFRRGGBB), or null.</param>
    public sealed record PosterJob(
        int Width, int Height, bool Rotate, PosterAspectMode Fit,
        int FrameW, int FrameH, string? WatermarkName, string Format, int Dpi = 0,
        uint? Flatten = null)
    {
        public static readonly string[] Formats = { "png", "tiff", "bmp" };

        /// <summary>The size the fractal is rendered at (before the turn).</summary>
        public (int W, int H) RenderSize => PosterFraming.RenderSize(Width, Height, Rotate);

        /// <summary>The batch arguments that reproduce this poster's size, turn,
        /// framing and watermark (the view itself comes from the live seed).</summary>
        public IReadOnlyList<string> BatchArgs()
        {
            var ci = CultureInfo.InvariantCulture;
            var a = new List<string>
            {
                BatchFlags.Width, Width.ToString(ci),
                BatchFlags.Height, Height.ToString(ci),
            };
            if (Rotate) a.Add(BatchFlags.Rotate);
            if (Dpi > 0) { a.Add(BatchFlags.Dpi); a.Add(Dpi.ToString(ci)); }
            if (Flatten is { } f) { a.Add(BatchFlags.Flatten); a.Add("#" + (f & 0xFFFFFF).ToString("X6", ci)); }
            if (Fit != PosterAspectMode.Aspect && FrameW > 0 && FrameH > 0)
            {
                a.Add(BatchFlags.Fit); a.Add(PosterFraming.Token(Fit));
                a.Add(BatchFlags.FitFrame); a.Add(FrameW.ToString(ci) + "," + FrameH.ToString(ci));
            }
            if (!string.IsNullOrWhiteSpace(WatermarkName)) { a.Add(BatchFlags.WatermarkName); a.Add(WatermarkName!); }
            a.Add(BatchFlags.Out); a.Add("poster." + (Format is "tiff" or "bmp" ? Format : "png"));
            return a;
        }

        /// <summary>The live command with this poster's arguments in place of its own
        /// size / output (and any earlier poster arguments).</summary>
        public List<string> MergeInto(IEnumerable<string> liveArgs)
        {
            var replaced = new HashSet<string>
            {
                BatchFlags.Width, "-w", BatchFlags.Height, "-h", BatchFlags.Out, "-o",
                BatchFlags.Fit, BatchFlags.FitFrame, BatchFlags.WatermarkName, BatchFlags.Dpi,
            };
            if (Flatten != null) replaced.Add(BatchFlags.Flatten);   // else the live view's own stays
            var outArgs = new List<string>();
            var list = new List<string>(liveArgs);
            for (int i = 0; i < list.Count; i++)
            {
                string t = list[i];
                if (t == BatchFlags.Rotate) continue;
                if (replaced.Contains(t)) { i++; continue; }   // skip the flag and its value
                outArgs.Add(t);
            }
            outArgs.AddRange(BatchArgs());
            return outArgs;
        }
    }
}
