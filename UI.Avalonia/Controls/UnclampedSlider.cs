// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2316 — a Slider that never rewrites a value it cannot show. Avalonia's RangeBase coerces Value
// into [Minimum, Maximum], and with a TwoWay binding the coerced value is written back to the source
// when the binding (re)attaches: when the view first binds, and each time a layout rebuild re-parents
// the control. Beside a NumericUpDown with a wider range (the slider covers the useful span, the
// number box the full one), a value typed or loaded outside the slider's span was silently cut to
// the slider's end: a saved User Bulb with Cull radius 20 came back as 10, a parameter of 500 as 100
// (Value binds before Maximum, whose default is 100). Here Value is not coerced: the thumb sits at
// the end of the bar (Track clamps its position) and the value stays as set. A drag or click still
// picks a value inside the range.

using System;

using Avalonia;
using Avalonia.Controls;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>A <see cref="Slider"/> whose <see cref="Primitives.RangeBase.Value"/> is not clamped to
/// its range, so a TwoWay binding never writes back a value the bar cannot show (#2316).</summary>
public class UnclampedSlider : Slider
{
    static UnclampedSlider()
        => ValueProperty.OverrideMetadata<UnclampedSlider>(new StyledPropertyMetadata<double>(coerce: (_, v) => v));

    protected override Type StyleKeyOverride => typeof(Slider);
}
