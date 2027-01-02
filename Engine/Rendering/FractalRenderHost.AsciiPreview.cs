// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2514 — the small ASCII picture of the FX panel: the grid of RenderLastFrameAscii made once per frame that is taken,
// and the effect chain on a copy of it for every step. A step costs the cells of the small grid only.

using System;

using FracturingFog.Imaging;
using FracturingFog.Render;

namespace FracturingFog.Rendering
{
    public sealed partial class FractalRenderHost
    {
        /// <inheritdoc/>
        public IAsciiFxPreview? NewAsciiFxPreview() => new AsciiFxPreview(this);

        private sealed class AsciiFxPreview(FractalRenderHost host) : IAsciiFxPreview
        {
            private AsciiCell[]? _still;
            private AsciiCell[] _cells = [];
            private int _cols, _rows;
            private string _ramp = "";
            private AsciiFxState _state = new();

            public bool Take(int columns, double cellAspect, bool rampFromColor)
            {
                if (host._disposed || !host.TryGetAsciiSource(out var buf, out var smooth, out int w, out int h)) return false;
                var opt = BuildAsciiOptions(columns, cellAspect, invert: false, fineRamp: false, rampFromColor);
                int before = _cols * _rows;
                _still = AsciiArtRenderer.RenderCells(buf, smooth, w, h, opt, out _cols, out _rows);
                _ramp = opt.Ramp;
                if (_cols * _rows != before) { _cells = new AsciiCell[_cols * _rows]; _state = new(); }
                return true;
            }

            public AsciiFrame? Play(AsciiFxSettings fx)
            {
                if (_still == null) return null;
                int n = _cols * _rows;
                Array.Copy(_still, _cells, n);
                AsciiFxChain.Apply(_cells, _cols, _rows, _ramp, fx, fx.NeedsState ? _state : null);
                var glyphs = new char[n];
                var colors = new uint[n];
                for (int i = 0; i < n; i++)
                {
                    var c = _cells[i];
                    glyphs[i] = c.Glyph;
                    colors[i] = ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
                }
                return new AsciiFrame(_cols, _rows, glyphs, colors, true);
            }
        }
    }
}
