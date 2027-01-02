// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2436 — one rule for number fields (board 53). ff:Num.Kind="Short" on a NumericUpDown gives it the
// width, spinner, display and keys of its class. The look is in Themes/NumField.axaml, the text rules
// are in NumText.
//
// The field has its own text box (PART_NumBox), which Avalonia's NumericUpDown does not know (the one it
// knows is hidden), so its own parsing of the displayed text never runs: a short text such as "3.2e7" cannot get back into the
// value. The value is written only when the user commits a text they changed, steps or scrubs.

using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Attached properties of the number-field rule (#2436).</summary>
public static class Num
{
    /// <summary>The field's class. Do not set Width, MinWidth, a stretching alignment or a spinner as well.</summary>
    public static readonly AttachedProperty<NumKind> KindProperty =
        AvaloniaProperty.RegisterAttached<NumericUpDown, NumKind>("Kind", typeof(Num));

    /// <summary>Text after the number ("°"), left out while the field is edited.</summary>
    public static readonly AttachedProperty<string?> UnitProperty =
        AvaloniaProperty.RegisterAttached<NumericUpDown, string?>("Unit", typeof(Num));

    /// <summary>On a label: the field that dragging the label left and right changes.</summary>
    public static readonly AttachedProperty<NumericUpDown?> ScrubProperty =
        AvaloniaProperty.RegisterAttached<Control, NumericUpDown?>("Scrub", typeof(Num));

    private static readonly AttachedProperty<Field?> FieldProperty =
        AvaloniaProperty.RegisterAttached<NumericUpDown, Field?>("Field", typeof(Num));

    /// <summary>Binding converter that keeps all 17 digits of a double. Avalonia's own keeps 15.</summary>
    public static readonly IValueConverter Exact = new ExactConverter();

    static Num()
    {
        KindProperty.Changed.AddClassHandler<NumericUpDown>((n, _) => Apply(n));
        UnitProperty.Changed.AddClassHandler<NumericUpDown>((n, _) => n.GetValue(FieldProperty)?.Refresh());
        ScrubProperty.Changed.AddClassHandler<Control>((c, e) => { if (e.OldValue == null && e.NewValue != null) _ = new Scrubber(c); });
    }

    public static NumKind GetKind(NumericUpDown n) => n.GetValue(KindProperty);
    public static void SetKind(NumericUpDown n, NumKind v) => n.SetValue(KindProperty, v);
    public static string? GetUnit(NumericUpDown n) => n.GetValue(UnitProperty);
    public static void SetUnit(NumericUpDown n, string? v) => n.SetValue(UnitProperty, v);
    public static NumericUpDown? GetScrub(Control c) => c.GetValue(ScrubProperty);
    public static void SetScrub(Control c, NumericUpDown? v) => c.SetValue(ScrubProperty, v);

    private static void Apply(NumericUpDown n)
    {
        var kind = GetKind(n);
        foreach (var k in Enum.GetValues<NumKind>())
            if (k != NumKind.None) n.Classes.Set("num-" + k.ToString().ToLowerInvariant(), k == kind);
        if (kind == NumKind.None) { n.ClearValue(StyledElement.ThemeProperty); return; }
        if (n.GetValue(FieldProperty) == null) n.SetValue(FieldProperty, new Field(n));
        if (Application.Current?.TryGetResource("NumField", null, out var t) == true && t is ControlTheme theme) n.Theme = theme;
        n.GetValue(FieldProperty)!.Refresh();
    }

    /// <summary>Shift: ten times the step. Ctrl: a tenth.</summary>
    private static decimal Factor(KeyModifiers m)
        => (m.HasFlag(KeyModifiers.Shift) ? 10m : 1m) * (m.HasFlag(KeyModifiers.Control) ? 0.1m : 1m);

    /// <summary>Adds <paramref name="by"/> steps, stopping at the ends of the range. A value already
    /// outside the range (#2316) is only moved towards it.</summary>
    internal static void Step(NumericUpDown n, decimal by)
    {
        if (n.IsReadOnly || !n.IsEffectivelyEnabled || by == 0) return;
        n.GetValue(FieldProperty)?.Commit();
        decimal v = n.Value ?? Math.Clamp(0m, n.Minimum, n.Maximum), next;
        try { next = v + n.Increment * by; } catch (OverflowException) { return; }
        if (next > v ? v >= n.Maximum : v <= n.Minimum) return;
        n.SetCurrentValue(NumericUpDown.ValueProperty, next > v ? Math.Min(next, n.Maximum) : Math.Max(next, n.Minimum));
    }

    /// <summary>Behaviour of one field.</summary>
    private sealed class Field
    {
        private readonly NumericUpDown _n;
        private TextBox? _box;
        private string _shown = "";
        private bool _escape;

        public Field(NumericUpDown n)
        {
            _n = n;
            // Nothing that Avalonia's control does with its own text may change the value.
            n.TextConverter = new KeepValue(n);
            n.TemplateApplied += (_, e) => Attach(e.NameScope);
            n.PropertyChanged += (_, e) =>
            {
                if (e.Property == NumericUpDown.ValueProperty || e.Property == NumericUpDown.FormatStringProperty) { if (!Edited) Refresh(); }
                else if (e.Property == TemplatedControl.FontSizeProperty || e.Property == Layoutable.MaxWidthProperty) Refresh();
            };
            n.GotFocus += (_, e) => { if (ReferenceEquals(e.Source, n)) _box?.Focus(e.NavigationMethod); };
            // A text typed for one object must not go to the next one shown here.
            n.DataContextChanged += (_, _) => Refresh();
            n.DetachedFromVisualTree += (_, _) => Commit();
            n.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            n.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
            n.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        }

        private bool Editing => _box?.IsFocused == true;

        // By comparing: TextBox raises TextChanged later, when it no longer tells who changed the text.
        private bool Edited => _box != null && (_box.Text ?? "") != _shown;

        private void Attach(INameScope scope)
        {
            _box = scope.Find<TextBox>("PART_NumBox");
            if (_box == null) return;
            _shown = _box.Text ?? "";
            _box.GotFocus += (_, e) =>
            {
                Refresh();
                if (e.NavigationMethod == NavigationMethod.Tab) _box.SelectAll();
            };
            _box.LostFocus += (_, _) => { Commit(); Refresh(); };
            InvalidInput.Hold(_box, () => !Edited || NumText.TryParse(_box.Text ?? "", out _, GetUnit(_n)) ? null : "Not a number", Refresh);
            ToolTip.SetTip(_box, " ");
            _box.AddHandler(ToolTip.ToolTipOpeningEvent, (_, _) => { if (!_box.Classes.Contains(InvalidInput.Class)) ToolTip.SetTip(_box, Tip()); });
            if (scope.Find<Button>("PART_NumUp") is { } up) up.Click += (_, _) => Step(_n, 1);
            if (scope.Find<Button>("PART_NumDown") is { } down) down.Click += (_, _) => Step(_n, -1);
            Refresh();
        }

        // The whole value first, then the field's own tooltip.
        private object? Tip()
        {
            if (_n.Value is not { } v) return ToolTip.GetTip(_n);
            string full = NumText.Full(v) + GetUnit(_n);
            return ToolTip.GetTip(_n) switch
            {
                null => full,
                string s => full + "\n" + s,
                var other => other,
            };
        }

        /// <summary>Shows the value: all of it while the field has the focus, the short text otherwise.</summary>
        public void Refresh()
        {
            if (_box == null) return;
            string text = "";
            if (_n.Value is { } v)
            {
                var kind = GetKind(_n);
                string? unit = GetUnit(_n);
                if (Editing) text = NumText.Full(v);
                else
                {
                    text = NumText.Short(v, kind, _n.FormatString) + unit;
                    // Too long even for the widest the field gets: fewer digits, never a cut number.
                    for (int digits = 5; digits >= 1 && kind != NumKind.Coord && !Fits(text); digits--)
                        text = NumText.Scientific(v, digits) + unit;
                }
            }
            _shown = text;
            if (_box.Text != text) _box.Text = text;
        }

        private bool Fits(string text)
        {
            double room = _n.MaxWidth;
            if (double.IsInfinity(room) || double.IsNaN(room)) return true;
            room -= _box!.Padding.Left + _box.Padding.Right + 3 + (_n.ShowButtonSpinner ? 18 : 0);
            using var layout = new TextLayout(text, new Typeface(_box.FontFamily, _box.FontStyle, _box.FontWeight), _box.FontSize, null);
            return layout.Width <= room;
        }

        /// <summary>Takes over a text the user has changed. One that is no number is dropped; a number
        /// outside the range goes to its nearest end.</summary>
        public void Commit()
        {
            if (!Edited) return;
            string typed = _shown = _box!.Text ?? "";
            if (_n.IsReadOnly || !NumText.TryParse(typed, out var v, GetUnit(_n))) return;
            v = Math.Clamp(v, _n.Minimum, Math.Max(_n.Minimum, _n.Maximum));
            if (v != _n.Value) _n.SetCurrentValue(NumericUpDown.ValueProperty, v);
        }

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Up: Step(_n, Factor(e.KeyModifiers)); e.Handled = true; break;
                case Key.Down: Step(_n, -Factor(e.KeyModifiers)); e.Handled = true; break;
                // Not handled: a dialog's default button still sees Enter.
                case Key.Enter: Commit(); Refresh(); break;
                // Dialogs close on Esc when the key comes up, so that is held back too.
                case Key.Escape when Edited: Refresh(); _escape = e.Handled = true; break;
            }
        }

        private void OnKeyUp(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || !_escape) return;
            _escape = false;
            e.Handled = true;
        }

        // Only with the focus, so that scrolling a form over its fields changes nothing.
        private void OnWheel(object? sender, PointerWheelEventArgs e)
        {
            if (!Editing) return;
            // Shift turns the wheel sideways on some systems.
            double d = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
            if (d != 0) Step(_n, Math.Sign(d) * Factor(e.KeyModifiers));
            e.Handled = true;
        }
    }

    /// <summary>Dragging a label changes its field: one step every four pixels.</summary>
    private sealed class Scrubber
    {
        private const double PixelsPerStep = 4;
        private readonly Control _label;
        private bool _down, _dragging;
        private double _x;

        public Scrubber(Control label)
        {
            _label = label;
            if (label is TextBlock { Background: null } t) t.Background = Brushes.Transparent;   // the gaps between letters too
            label.Cursor = new Cursor(StandardCursorType.SizeWestEast);
            label.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(label).Properties.IsLeftButtonPressed || GetScrub(label) == null) return;
                (_down, _dragging, _x) = (true, false, e.GetPosition(label).X);
            };
            label.PointerMoved += OnMoved;
            label.PointerReleased += (_, e) => { if (_dragging) { e.Pointer.Capture(null); e.Handled = true; } _down = _dragging = false; };
            label.PointerCaptureLost += (_, _) => _down = _dragging = false;
        }

        private void OnMoved(object? sender, PointerEventArgs e)
        {
            if (!_down || GetScrub(_label) is not { } n) return;
            if (!e.GetCurrentPoint(_label).Properties.IsLeftButtonPressed) { _down = _dragging = false; return; }
            int steps = (int)((e.GetPosition(_label).X - _x) / PixelsPerStep);
            if (steps == 0) return;
            if (!_dragging) { _dragging = true; e.Pointer.Capture(_label); }
            _x += steps * PixelsPerStep;
            Step(n, steps * Factor(e.KeyModifiers));
            e.Handled = true;
        }
    }

    private sealed class KeepValue(NumericUpDown n) : IValueConverter
    {
        // Text to value: whatever the text says, the value stays.
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => n.Value;
        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => (value as decimal?)?.ToString(CultureInfo.InvariantCulture);
    }

    private sealed class ExactConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            switch (value)
            {
                case null: return null;
                case decimal m: return m;
                case double d when NumText.TryExact(d, out var m): return m;
                case float f when decimal.TryParse(f.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var m): return m;
                case double or float: return BindingOperations.DoNothing;   // no decimal can hold it (NaN, 1e30)
                default: return System.Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            }
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is not decimal m) return Nullable.GetUnderlyingType(targetType) != null ? null : BindingOperations.DoNothing;
            var t = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (t == typeof(decimal)) return m;
            if (t == typeof(float)) return float.Parse(m.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (t == typeof(double) || t == typeof(object)) return NumText.ToDouble(m);
            try { return System.Convert.ChangeType(Math.Round(m, MidpointRounding.AwayFromZero), t, CultureInfo.InvariantCulture); }
            catch (Exception ex) when (ex is OverflowException or InvalidCastException) { return BindingOperations.DoNothing; }
        }
    }
}
