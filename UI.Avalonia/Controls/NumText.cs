// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2436 — the one place that turns a number into the text of a number field and back (design
// Docs/Design/UI-Redesign-2026-11/12-UserSystem-Sections-and-Numeric-Fields.md, board 53).
// No Avalonia types here, so it can be tested on its own. The short text is for reading only:
// Num never parses it back.

using System;
using System.Globalization;
using System.Text;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>The class of a number field: its width, its spinner and how its value is shown.</summary>
public enum NumKind
{
    /// <summary>Not under the rule: a plain NumericUpDown.</summary>
    None,
    /// <summary>0 to 1, percent, small ratios. 64 px.</summary>
    Unit,
    /// <summary>Up to about six characters. 84 px.</summary>
    Short,
    /// <summary>Whole numbers to 10 000, with a stacked spinner when it stands alone. 96 px.</summary>
    Count,
    /// <summary>Larger counts, digits in groups of three. 120 px.</summary>
    Big,
    /// <summary>Very small or very large values. 104 px.</summary>
    Sci,
    /// <summary>A network port: a name, not an amount, so its digits are never grouped. 84 px.</summary>
    Port,
    /// <summary>High-precision coordinates: every digit, stretches.</summary>
    Coord,
}

/// <summary>Display and parsing of number fields (#2436).</summary>
public static class NumText
{
    /// <summary>Below this a value shows in scientific notation.</summary>
    public const decimal SmallBelow = 0.001m;
    /// <summary>From here on a value shows in scientific notation (whole numbers in Count and Big: from 1e9).</summary>
    public const decimal LargeFrom = 1_000_000m;
    private const decimal GroupFrom = 10_000m, GroupBelow = 1_000_000_000m;
    private const string AllDigits = "0.############################";

    /// <summary>The kind for a value range. <paramref name="whole"/>: only whole numbers make sense;
    /// <paramref name="alone"/>: no slider or picker beside it.</summary>
    public static NumKind KindFor(double min, double max, bool whole, bool alone, int longest = 0)
    {
        double span = Math.Max(Math.Abs(min), Math.Abs(max));
        if (whole && alone) return span <= 10_000 ? NumKind.Count : NumKind.Big;
        if (span >= (double)LargeFrom) return whole ? NumKind.Big : NumKind.Sci;
        return span <= 10 && longest <= 6 ? NumKind.Unit : NumKind.Short;
    }

    /// <summary>Every digit of the value: what a field shows while it is edited, and its tooltip.</summary>
    public static string Full(decimal value, CultureInfo? culture = null)
    {
        decimal abs = Math.Abs(value);
        return abs != 0 && abs < SmallBelow ? Scientific(value, 28, culture) : value.ToString(AllDigits, Digits(culture));
    }

    /// <summary>The short text of a field that is not being edited.</summary>
    /// <param name="value">The stored value.</param>
    /// <param name="kind">The field's class.</param>
    /// <param name="format">Number format for the ordinary range ("0.00", "F1"); null: six significant digits.</param>
    /// <param name="culture">Null: the current one (for its decimal separator).</param>
    public static string Short(decimal value, NumKind kind, string? format = null, CultureInfo? culture = null)
    {
        if (kind == NumKind.Coord) return Full(value, culture);
        decimal abs = Math.Abs(value);
        bool whole = decimal.Truncate(value) == value;
        if (abs != 0 && abs < SmallBelow) return Scientific(value, 4, culture);
        if (abs >= (whole && kind is NumKind.Count or NumKind.Big ? GroupBelow : LargeFrom)) return Scientific(value, 4, culture);
        var nfi = Digits(culture);
        if (whole && abs >= GroupFrom && kind != NumKind.Port) return value.ToString("#,0", nfi);
        if (string.IsNullOrEmpty(format))
        {
            int before = 1;
            for (decimal a = abs; a >= 10; a /= 10) before++;
            return value.ToString("0." + new string('#', Math.Max(1, 6 - before + (abs < 1 ? 1 : 0))), nfi);
        }
        string text = value.ToString(format, nfi);
        // "0.00" would show 0.004 as nothing at all.
        return abs != 0 && Math.Round(abs, Decimals(format)) == 0 ? value.ToString("0.####", nfi) : text;
    }

    /// <summary>Scientific notation with at most <paramref name="digits"/> significant digits: "1e-8", "3.2e7".</summary>
    public static string Scientific(decimal value, int digits, CultureInfo? culture = null)
    {
        if (value == 0) return "0";
        // Exact: "E28" of a decimal gives all its digits.
        string e = value.ToString("E" + Math.Clamp(digits - 1, 0, 28), CultureInfo.InvariantCulture);
        int at = e.IndexOf('E');
        string mantissa = e[..at];
        if (mantissa.Contains('.')) mantissa = mantissa.TrimEnd('0').TrimEnd('.');
        return mantissa.Replace(".", Digits(culture).NumberDecimalSeparator)
            + "e" + int.Parse(e.AsSpan(at + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Reads what a user types: "0.5", "1e-8", "2E5", "200 000", "1,234,567", "45°" (with <paramref name="unit"/>).
    /// A point is always the decimal separator; a single comma is one where the culture writes it so,
    /// and otherwise separates thousands when exactly three digits follow.</summary>
    /// <returns>False when it is not a number or a decimal cannot hold it.</returns>
    public static bool TryParse(string? text, out decimal value, string? unit = null, CultureInfo? culture = null)
    {
        value = 0;
        string s = (text ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(unit) && s.EndsWith(unit.Trim(), StringComparison.OrdinalIgnoreCase)) s = s[..^unit.Trim().Length].TrimEnd();
        s = s.Replace('\u2212', '-');
        if (s.Length == 0) return false;

        int start = s[0] is '-' or '+' ? 1 : 0;
        string sign = s[..start] == "-" ? "-" : "";
        int exp = s.IndexOfAny(['e', 'E']);
        string body = (exp < 0 ? s[start..] : s[start..exp]).Trim(), tail = exp < 0 ? "" : s[(exp + 1)..].Trim();
        int power = 0;
        if (exp >= 0 && !int.TryParse(tail, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out power)) return false;

        // Separators to a plain "123456.789".
        int commas = Count(body, ','), points = Count(body, '.');
        bool commaDecimal = (culture ?? CultureInfo.CurrentCulture).NumberFormat.NumberDecimalSeparator == ",";
        if (commas > 0 && points > 0)
        {
            bool commaLast = body.LastIndexOf(',') > body.LastIndexOf('.');
            if (!Split(body, commaLast ? ',' : '.', commaLast ? '.' : ',', out body)) return false;
        }
        else if (commas == 1 && (commaDecimal || !Grouped(body, ','))) body = body.Replace(',', '.');
        else if (commas > 0 && !Split(body, '.', ',', out body)) return false;
        else if (points > 1 && !Split(body, ',', '.', out body)) return false;
        if (!Spaces(body, out body)) return false;

        bool digit = false;
        foreach (char c in body) { if (char.IsAsciiDigit(c)) digit = true; else if (c != '.') return false; }
        if (!digit) return false;
        if (!decimal.TryParse(sign + body + "e" + power.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
        // Too small for a decimal is not the same as zero.
        return value != 0 || body.AsSpan().IndexOfAnyInRange('1', '9') < 0;
    }

    /// <summary>A double as a decimal with all its digits. The plain cast keeps only 15 of up to 17.</summary>
    public static bool TryExact(double value, out decimal result)
        => decimal.TryParse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out result);

    /// <summary>The double nearest to a decimal, so that <see cref="TryExact"/> and back changes nothing.</summary>
    public static double ToDouble(decimal value)
        => double.Parse(value.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static NumberFormatInfo Digits(CultureInfo? culture)
        => new()
        {
            NumberDecimalSeparator = (culture ?? CultureInfo.CurrentCulture).NumberFormat.NumberDecimalSeparator,
            NumberGroupSeparator = " ", NegativeSign = "-",
        };

    private static int Decimals(string format)
    {
        if (format.Length >= 2 && format[0] is 'F' or 'f' or 'N' or 'n' && int.TryParse(format.AsSpan(1), out int n)) return Math.Clamp(n, 0, 28);
        int dot = format.IndexOf('.');
        if (dot < 0) return format.IndexOfAny(['0', '#']) >= 0 ? 0 : 28;
        int d = 0;
        while (dot + 1 + d < format.Length && format[dot + 1 + d] is '0' or '#') d++;
        return Math.Min(d, 28);
    }

    private static int Count(string s, char c) { int n = 0; foreach (char x in s) if (x == c) n++; return n; }

    // "1.234.567,8" → "1234567.8"; false when the groups are not groups of three.
    private static bool Split(string s, char dec, char group, out string plain)
    {
        plain = s;
        int at = s.IndexOf(dec);
        string head = at < 0 ? s : s[..at], rest = at < 0 ? "" : s[(at + 1)..];
        if (!Grouped(head, group) || rest.Contains(dec) || rest.Contains(group)) return false;
        plain = head.Replace(group.ToString(), "") + (at < 0 ? "" : "." + rest);
        return true;
    }

    // One to three digits, then groups of exactly three. "0,125" is not grouped.
    private static bool Grouped(string s, char group)
    {
        var parts = s.Split(group);
        if (parts.Length < 2 || parts[0].Length is 0 or > 3 || parts[0][0] == '0') return false;
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0 && parts[i].Length != 3) return false;
            foreach (char c in parts[i]) if (!char.IsAsciiDigit(c)) return false;
        }
        return true;
    }

    // Space, no-break spaces, apostrophe and underscore between groups of three.
    private static bool Spaces(string s, out string plain)
    {
        var b = new StringBuilder(s.Length);
        foreach (char c in s) b.Append(c is ' ' or '\u00A0' or '\u2009' or '\u202F' or '\'' or '\u2019' or '_' ? ' ' : c);
        plain = b.ToString();
        if (!plain.Contains(' ')) return true;
        int dot = plain.IndexOf('.');
        string head = dot < 0 ? plain : plain[..dot], rest = dot < 0 ? "" : plain[dot..];
        if (rest.Contains(' ') || !Grouped(head, ' ')) return false;
        plain = head.Replace(" ", "") + rest;
        return true;
    }
}
