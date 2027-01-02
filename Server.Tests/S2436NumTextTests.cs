// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Globalization;
using System.Linq;
using FracturingFog.UI.Avalonia.Controls;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2436: how number fields show and read numbers. The fields themselves are tested in UI.Tests.</summary>
public class S2436NumTextTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US"), De = CultureInfo.GetCultureInfo("de-DE"), Inv = CultureInfo.InvariantCulture;

    private static decimal D(string s) => decimal.Parse(s, NumberStyles.Float, Inv);

    [Theory]
    [InlineData("0.00000001", NumKind.Sci, null, "1e-8")]
    [InlineData("32000000", NumKind.Sci, null, "3.2e7")]
    [InlineData("32000000", NumKind.Big, null, "32 000 000")]
    [InlineData("999999999", NumKind.Big, "0", "999 999 999")]
    [InlineData("1000000000", NumKind.Big, "0", "1e9")]
    [InlineData("200000", NumKind.Big, "0", "200 000")]
    [InlineData("9999", NumKind.Count, "0", "9999")]
    [InlineData("10000", NumKind.Count, "0", "10 000")]
    [InlineData("47823", NumKind.Port, null, "47823")]
    [InlineData("-200000", NumKind.Short, null, "-200 000")]
    [InlineData("0.001", NumKind.Unit, null, "0.001")]
    [InlineData("0.000999", NumKind.Unit, "0.00", "9.99e-4")]
    [InlineData("999999.5", NumKind.Short, null, "999999.5")]
    [InlineData("1000000", NumKind.Short, null, "1e6")]
    [InlineData("0.75", NumKind.Unit, "0.00", "0.75")]
    [InlineData("0.5", NumKind.Unit, "F2", "0.50")]
    [InlineData("0", NumKind.Unit, "F2", "0.00")]
    [InlineData("0", NumKind.Sci, null, "0")]
    [InlineData("0.004", NumKind.Unit, "0.00", "0.004")]
    [InlineData("0.4", NumKind.Short, "F0", "0.4")]
    [InlineData("-0.86602540378443865", NumKind.Short, null, "-0.866025")]
    [InlineData("1234.5678901", NumKind.Short, null, "1234.57")]
    [InlineData("-0.7436438870371587047521915", NumKind.Coord, "0.00", "-0.7436438870371587047521915")]
    public void Shown_as_the_rule_says(string value, NumKind kind, string? format, string expected)
    {
        Assert.Equal(expected, NumText.Short(D(value), kind, format, Inv));
        Assert.Equal(expected.Replace('.', ','), NumText.Short(D(value), kind, format, De));
    }

    [Theory]
    [InlineData("1e-8", "0.00000001")]
    [InlineData("2e5", "200000")]
    [InlineData("2E+5", "200000")]
    [InlineData("200 000", "200000")]
    [InlineData("200\u00A0000", "200000")]
    [InlineData("1'234'567.5", "1234567.5")]
    [InlineData(" -0.5 ", "-0.5")]
    [InlineData("\u22120.5", "-0.5")]
    [InlineData("+.5", "0.5")]
    [InlineData("5.", "5")]
    [InlineData("1.234", "1.234")]
    [InlineData("0,125", "0.125")]
    [InlineData("1,5", "1.5")]
    [InlineData("1,234,567", "1234567")]
    [InlineData("1.234.567", "1234567")]
    [InlineData("1.234,5", "1234.5")]
    [InlineData("1,234.5", "1234.5")]
    [InlineData("45°", "45")]
    [InlineData("45 °", "45")]
    [InlineData("0", "0")]
    [InlineData("0e5", "0")]
    public void Read_in_any_culture(string text, string expected)
    {
        foreach (var c in new[] { En, De, Inv })
        {
            Assert.True(NumText.TryParse(text, out var v, "°", c), $"{text} {c.Name}");
            Assert.Equal(D(expected), v);
        }
    }

    [Fact]
    public void One_comma_and_three_digits_follows_the_culture()
    {
        Assert.True(NumText.TryParse("1,234", out var en, null, En)); Assert.Equal(1234m, en);
        Assert.True(NumText.TryParse("1,234", out var de, null, De)); Assert.Equal(1.234m, de);
    }

    [Theory]
    [InlineData("")] [InlineData(null)] [InlineData("-")] [InlineData(".")] [InlineData("abc")] [InlineData("1e")] [InlineData("e5")]
    [InlineData("2 5")] [InlineData("1,2,3")] [InlineData("1.2.3")] [InlineData("0x10")] [InlineData("1e40")] [InlineData("1e-40")]
    [InlineData("1e99999999999")] [InlineData("NaN")] [InlineData("1 000 00")] [InlineData("--5")] [InlineData("45%")] [InlineData("(5)")]
    public void Not_a_number_is_refused(string? text) => Assert.False(NumText.TryParse(text, out _, "°", Inv));

    /// <summary>What a field shows while edited must read back as exactly the stored value.</summary>
    [Fact]
    public void The_full_text_reads_back_as_the_same_double()
    {
        var rng = new Random(2436);
        var values = Enumerable.Range(0, 20_000).Select(i =>
            (rng.NextDouble() - 0.5) * Math.Pow(10, rng.Next(-9, 20))).Concat([0.1, 1.0 / 3, Math.PI, 1e-13, 0.12345678901234567, 123456789.12345678, -1e-8]);
        foreach (double d in values)
            foreach (var c in new[] { En, De })
            {
                Assert.True(NumText.TryExact(d, out var m));
                Assert.Equal(d, NumText.ToDouble(m));
                Assert.True(NumText.TryParse(NumText.Full(m, c), out var back, null, c));
                Assert.Equal(m, back);
            }
    }

    [Fact]
    public void The_short_text_is_close_and_never_zero_for_a_value_that_is_not()
    {
        var rng = new Random(7);
        foreach (var kind in Enum.GetValues<NumKind>())
            for (int i = 0; i < 3000; i++)
            {
                NumText.TryExact((rng.NextDouble() - 0.5) * Math.Pow(10, rng.Next(-12, 12)), out var v);
                string s = NumText.Short(v, kind, null, De);
                Assert.True(NumText.TryParse(s, out var back, null, De), s);
                Assert.True(Math.Abs(back - v) <= Math.Abs(v) * 0.001m, $"{v} shows as {s}");
                Assert.True(s.Length <= 13 || kind == NumKind.Coord, s);
            }
    }

    [Theory]
    [InlineData(0, 1, false, false, NumKind.Unit)]
    [InlineData(-180, 180, false, false, NumKind.Short)]
    [InlineData(1, 64, true, true, NumKind.Count)]
    [InlineData(1, 64, true, false, NumKind.Short)]
    [InlineData(0, 999999, true, true, NumKind.Big)]
    [InlineData(-1e9, 1e9, false, true, NumKind.Sci)]
    [InlineData(-4096, 4096, false, true, NumKind.Short)]
    public void Kind_for_a_range(double min, double max, bool whole, bool alone, NumKind kind)
        => Assert.Equal(kind, NumText.KindFor(min, max, whole, alone));
}
