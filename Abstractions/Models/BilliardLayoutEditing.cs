// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/BilliardLayoutEditing.cs (#1528)
//
// Undo / redo and the snap grid of the billiard layout editor. The Params form's diagram
// and the Ray Paths window edit the same parameters, so they share one history per
// parameter set and one snap setting.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace FracturingFog.Models
{
    /// <summary>What a layout edit changes: the geometry and the Custom disk list, as stored.</summary>
    public readonly record struct BilliardLayoutState(BilliardGeometry Geometry, string Disks)
    {
        public static BilliardLayoutState Of(FractalParameters p) => new(p.BilliardGeometry, p.BilliardCustomDisks ?? string.Empty);
    }

    /// <summary>The edits of one parameter set's layout. A step is only offered while the layout is
    /// the one the step left behind: after a geometry change or a region load it does not apply.</summary>
    public sealed class BilliardLayoutHistory
    {
        public const int MaxSteps = 200;

        private readonly record struct Step(BilliardLayoutState Before, BilliardLayoutState After, string? MergeKey);

        private static readonly ConditionalWeakTable<FractalParameters, BilliardLayoutHistory> s_all = new();

        /// <summary>The history of a parameter set (every editor of it gets the same one).</summary>
        public static BilliardLayoutHistory For(FractalParameters p) => s_all.GetValue(p, static _ => new());

        private readonly List<Step> _undo = new(), _redo = new();

        /// <summary>Note a finished edit. Steps in a row with the same <paramref name="mergeKey"/>
        /// (wheel notches over one disk) count as one.</summary>
        public void Record(BilliardLayoutState before, BilliardLayoutState after, string? mergeKey = null)
        {
            if (before == after) return;
            if (_undo.Count > 0 && _undo[^1].After != before) _undo.Clear();   // changed elsewhere in between
            bool merge = mergeKey != null && _redo.Count == 0 && _undo.Count > 0 && _undo[^1].MergeKey == mergeKey;
            _redo.Clear();
            if (merge) _undo[^1] = _undo[^1] with { After = after };
            else _undo.Add(new Step(before, after, mergeKey));
            if (_undo.Count > MaxSteps) _undo.RemoveAt(0);
        }

        public bool CanUndo(BilliardLayoutState now) => _undo.Count > 0 && _undo[^1].After == now;
        public bool CanRedo(BilliardLayoutState now) => _redo.Count > 0 && _redo[^1].Before == now;

        /// <summary>The layout before the last edit, or null when there is nothing to undo.</summary>
        public BilliardLayoutState? Undo(BilliardLayoutState now)
        {
            if (!CanUndo(now)) return null;
            var s = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            _redo.Add(s with { MergeKey = null });
            return s.Before;
        }

        /// <summary>The layout after the edit undone last, or null when there is nothing to redo.</summary>
        public BilliardLayoutState? Redo(BilliardLayoutState now)
        {
            if (!CanRedo(now)) return null;
            var s = _redo[^1];
            _redo.RemoveAt(_redo.Count - 1);
            _undo.Add(s);
            return s.After;
        }
    }

    /// <summary>The editor's snap grid: a session setting, not part of the picture.</summary>
    public sealed class BilliardSnapGrid
    {
        public const double MinStep = 0.01, MaxStep = 1.0;

        /// <summary>The one both editors use.</summary>
        public static BilliardSnapGrid Shared { get; } = new();

        private bool _enabled;
        private double _step = 0.1;

        public event EventHandler? Changed;

        public bool Enabled
        {
            get => _enabled;
            set { if (_enabled == value) return; _enabled = value; Changed?.Invoke(this, EventArgs.Empty); }
        }

        /// <summary>Grid spacing, world units.</summary>
        public double Step
        {
            get => _step;
            set
            {
                double v = double.IsFinite(value) ? Math.Clamp(value, MinStep, MaxStep) : _step;
                if (v == _step) return;
                _step = v;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>The nearest multiple of the step, as the plain decimal number (0.3, not
        /// 0.30000000000000004). Off: <paramref name="v"/> itself.</summary>
        public double Snap(double v)
        {
            if (!_enabled || !double.IsFinite(v) || Math.Abs(v) > 1e6) return v;
            return (double)((decimal)Math.Round(v / _step) * (decimal)_step);
        }
    }
}
