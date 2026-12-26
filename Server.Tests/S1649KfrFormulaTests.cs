// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1649 — Kalles Fraktaler formulas, powers and turned views in .kfr import
// (KfrFormula, KfrLocation; format and formulas: Karl Runmo, Claude Heiland-Allen and
// KF's contributors, Docs/Resources-Bibliography.md #kf-kfr-format).
//   • Each of KF 2+'s 137 (FractalType, Power) pairs is the map KF computes: s_kf holds F(z)
//     of KF's own reference iteration (formula/formula_<type>_<power>.xml, read 2026-12-26)
//     at four points, one per quadrant, with FactorA = 1.25 - 0.5i. Numbers only, worked out
//     outside FF, so a wrong sign, abs or power in FF's table shows.
//   • Orientation: rendered frames match a direct escape count that walks the pixels as KF
//     does, with ImagPointsUp off and on, for symmetric and for non-symmetric formulas.
//   • The turn matches KF's pixel map; a stretched view, an unknown formula, an alternating
//     hybrid and a too-deep view are refused by name.
//   • --kfr and the live import set the type, its parameters or the User Equation.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using FracturingFog.Batch;
using FracturingFog.Explore;
using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1649KfrFormulaTests
{
    private static readonly Complex[] Points = [new(0.7, 0.4), new(-0.9, 0.3), new(-0.6, -0.8), new(0.5, -0.7)];

    // "type power Re F(z0) Im F(z0) Re F(z1) ...".
    private static readonly string[] s_kf =
    [
        "0 2 0.33 0.56 0.72 -0.54 -0.28 0.96 -0.24 -0.7",
        "0 3 0.007 0.524 -0.486 0.702 0.936 -0.352 -0.61 -0.182",
        "0 4 -0.2047 0.3696 0.2268 -0.7776 -0.8432 -0.5376 -0.4324 0.336",
        "0 5 -0.29113 0.17684 0.02916 0.76788 0.07584 0.99712 0.019 0.47068",
        "0 6 -0.274527 0.007336 -0.256608 -0.682344 0.752192 -0.658944 0.338976 0.22204",
        "0 7 -0.1951033 -0.1046756 0.4356504 0.5371272 -0.9784704 -0.2063872 0.324916 -0.1262632",
        "0 8 -0.09470207 -0.15131424 -0.55322352 -0.35271936 0.42197248 0.90660864 0.07407376 -0.2905728",
        "0 9 -0.005765753 -0.143800796 0.603716976 0.151480368 0.472103424 -0.881543168 -0.16636408 -0.197138032",
        "0 10 0.0534842913 -0.1029668584 -0.5887893888 0.0447827616 -0.9884965888 0.1512431616 -0.2211786624 0.01788584",
        "0 11 0.07862574727 -0.05068308436 0.5164756214 -0.2169413021 0.7140924826 0.7000513741 -0.0980692432 0.1637679837",
        "0 12 0.07531125683 -0.004027860144 -0.3997456687 0.3501898583 0.1315856097 -0.9913048105 0.06560296698 0.1505324621",
        "1 2 0.33 0.56 0.72 0.54 -0.28 0.96 -0.24 0.7",
        "1 3 0.007 0.524 0.486 0.702 -0.936 0.352 -0.61 0.182",
        "1 4 -0.2047 0.3696 0.2268 0.7776 -0.8432 -0.5376 -0.4324 -0.336",
        "1 5 -0.29113 0.17684 -0.02916 0.76788 -0.07584 -0.99712 0.019 -0.47068",
        "2 2 0.33 0.56 0.72 0.54 0.28 0.96 0.24 0.7",
        "2 3 0.007 0.524 0.486 0.702 0.936 0.352 0.61 0.182",
        "2 4 0.2047 0.3696 0.2268 0.7776 0.8432 0.5376 0.4324 0.336",
        "2 5 0.29113 0.17684 0.02916 0.76788 0.07584 0.99712 0.019 0.47068",
        "3 2 0.33 0.56 0.72 -0.54 0.28 0.96 0.24 -0.7",
        "3 3 0.007 0.524 0.486 0.702 0.936 -0.352 0.61 -0.182",
        "3 4 0.2047 0.3696 0.2268 -0.7776 0.8432 -0.5376 0.4324 0.336",
        "3 5 0.29113 0.17684 0.02916 0.76788 0.07584 0.99712 0.019 0.47068",
        "4 2 0.33 -0.56 0.72 0.54 -0.28 -0.96 -0.24 0.7",
        "4 3 -0.007 0.524 0.486 0.702 -0.936 -0.352 0.61 -0.182",
        "4 4 -0.2047 -0.3696 0.2268 0.7776 -0.8432 0.5376 -0.4324 -0.336",
        "4 5 -0.29113 -0.17684 0.02916 -0.76788 0.07584 -0.99712 0.019 -0.47068",
        "5 2 0.33 -0.56 0.72 0.54 0.28 -0.96 0.24 0.7",
        "6 2 0.33 -0.56 0.72 -0.54 -0.28 0.96 -0.24 0.7",
        "7 2 0.33 -0.56 0.72 0.54 -0.28 0.96 -0.24 -0.7",
        "8 2 0.33 -0.56 0.72 -0.54 0.28 0.96 0.24 0.7",
        "9 2 0.33 -0.56 0.72 0.54 0.28 0.96 0.24 -0.7",
        "10 3 0.007 -0.524 0.486 -0.702 -0.936 -0.352 -0.61 -0.182",
        "11 3 0.007 0.524 0.486 0.702 -0.936 -0.352 -0.61 -0.182",
        "12 3 0.007 0.524 -0.486 0.702 0.936 0.352 -0.61 0.182",
        "13 3 0.007 0.524 -0.486 0.702 0.936 0.352 -0.61 0.182",
        "14 3 0.007 -0.524 0.486 -0.702 -0.936 0.352 -0.61 0.182",
        "15 4 -0.2047 0.3696 0.2268 -0.7776 -0.8432 0.5376 -0.4324 -0.336",
        "16 4 -0.2047 0.3696 0.2268 0.7776 -0.8432 0.5376 -0.4324 0.336",
        "17 4 -0.2047 -0.3696 0.2268 -0.7776 -0.8432 -0.5376 -0.4324 -0.336",
        "18 4 0.2047 0.3696 0.2268 -0.7776 0.8432 0.5376 0.4324 -0.336",
        "19 4 0.2047 0.3696 0.2268 0.7776 0.8432 0.5376 0.4324 0.336",
        "20 4 0.2047 -0.3696 0.2268 -0.7776 0.8432 -0.5376 0.4324 -0.336",
        "21 4 -0.2047 0.3696 0.2268 0.7776 -0.8432 0.5376 -0.4324 0.336",
        "22 4 0.2047 -0.3696 0.2268 0.7776 0.8432 0.5376 0.4324 -0.336",
        "23 4 -0.2047 -0.3696 0.2268 0.7776 -0.8432 -0.5376 -0.4324 0.336",
        "24 4 -0.2047 0.3696 0.2268 -0.7776 -0.8432 0.5376 -0.4324 -0.336",
        "25 4 0.2047 -0.3696 0.2268 0.7776 0.8432 -0.5376 0.4324 0.336",
        "26 4 0.2047 0.3696 0.2268 -0.7776 0.8432 0.5376 0.4324 -0.336",
        "27 5 -0.29113 0.17684 -0.02916 0.76788 -0.07584 0.99712 0.019 0.47068",
        "28 5 -0.29113 -0.17684 -0.02916 -0.76788 -0.07584 -0.99712 0.019 -0.47068",
        "29 5 0.29113 -0.17684 0.02916 -0.76788 0.07584 -0.99712 0.019 -0.47068",
        "30 5 -0.29113 -0.17684 -0.02916 -0.76788 -0.07584 -0.99712 0.019 -0.47068",
        "31 5 -0.29113 -0.17684 -0.02916 -0.76788 -0.07584 0.99712 0.019 0.47068",
        "32 5 -0.29113 0.17684 -0.02916 0.76788 -0.07584 -0.99712 0.019 -0.47068",
        "33 4 -0.2047 0.3696 0.81 0 -0.8432 -0.5376 0.5476 0",
        "34 4 -0.2047 0.3696 0.2268 -0.7776 -0.8432 -0.5376 -0.4324 0.336",
        "35 4 -0.2047 -0.3696 0.2268 -0.7776 -0.8432 0.5376 -0.4324 0.336",
        "36 4 -0.2047 0.3696 0.2268 0.7776 -0.8432 -0.5376 -0.4324 -0.336",
        "37 4 0.2047 0.3696 0.2268 -0.7776 0.8432 -0.5376 0.4324 0.336",
        "38 4 0.2047 -0.3696 0.2268 -0.7776 0.8432 0.5376 0.4324 0.336",
        "39 4 0.2047 0.3696 0.2268 0.7776 0.8432 -0.5376 0.4324 -0.336",
        "40 6 -0.274527 0.007336 -0.729 -1.110223025e-16 -0.752192 0.658944 0.405224 5.551115123e-17",
        "41 2 -0.37 0.16 -0.18 0.24 -0.88 0.16 -0.74 0",
        "42 3 0.6995 1.059 0.144 -0.333 1.066 0.988 -1.26 -0.937",
        "43 3 0.6855 0.011 1.116 -1.737 -0.806 1.692 -0.04 -0.573",
        "44 3 0.653 0.596 1.926 -1.782 -1.496 2.272 0.13 -1.218",
        "45 4 0.4878 0.9046 0.8568 -1.8126 -0.7132 0.8024 -1.0824 -0.419",
        "46 4 0.8972 0.1654 0.4032 -0.2574 0.9732 1.8776 -0.2176 -1.091",
        "47 5 0.40137 0.71184 0.65916 -0.26712 0.20584 2.33712 -0.631 -0.28432",
        "48 5 0.98363 0.35816 0.60084 -1.80288 0.05416 0.34288 -0.669 -1.22568",
        "49 6 0.417973 0.542336 0.373392 -1.717344 0.882192 0.681056 -0.311024 -0.53296",
        "50 6 0.967027 0.527664 0.886608 -0.352656 -0.622192 1.998944 -0.988976 -0.97704",
        "51 4 -0.2047 0.3696 0.81 0 -1 0 0.4324 -0.336",
        "52 2 0.33 0.455 0.72 -1.08 -0.28 1.02 -0.24 -1",
        "53 2 0.65 0.455 0.9 -1.08 1 1.02 0.74 -1",
        "54 2 0.33 0.56 -0.9 0 0.28 -0.96 0.74 0",
        "55 3 0.007 0.524 -0.81 -0.27 0.936 -0.352 0.37 0.518",
        "56 3 0.007 0.524 0.81 -0.27 -0.936 0.352 0.37 -0.518",
        "57 4 -0.2047 0.3696 -0.648 -0.486 0.8432 0.5376 -0.1776 0.518",
        "58 4 -0.2047 0.3696 0.81 7.632783294e-17 -0.8432 -0.5376 0.5476 0",
        "59 4 -0.2047 0.3696 -0.648 0.486 0.8432 0.5376 -0.1776 -0.518",
        "60 5 -0.29113 0.17684 -0.4374 -0.6318 0.07584 0.99712 -0.4514 0.13468",
        "61 5 -0.29113 0.17684 0.729 0.243 -0.07584 -0.99712 0.2738 0.38332",
        "62 5 -0.29113 0.17684 -0.729 0.243 0.07584 0.99712 0.2738 -0.38332",
        "63 5 -0.29113 0.17684 0.4374 -0.6318 -0.07584 -0.99712 -0.4514 -0.13468",
        "64 6 -0.274527 0.007336 -0.20412 -0.69984 -0.752192 0.658944 -0.319976 -0.24864",
        "65 6 -0.274527 0.007336 0.5832 0.4374 0.752192 -0.658944 -0.131424 0.38332",
        "66 6 -0.274527 0.007336 -0.729 -5.03069808e-17 -0.752192 0.658944 0.405224 -1.387778781e-17",
        "67 6 -0.274527 0.007336 0.5832 -0.4374 0.752192 -0.658944 -0.131424 -0.38332",
        "68 6 -0.274527 0.007336 -0.20412 0.69984 -0.752192 0.658944 -0.319976 0.24864",
        "69 2 0.33 0.455 0.72 0.27 -0.28 1.02 -0.24 0.75",
        "70 2 0.65 0.455 0.9 0.27 1 1.02 0.74 0.75",
        "71 2 -0.03265694718 -5.186817655 0.0470300647 -0.02429544519 -0.1266056478 -0.4801749409 10.08862164 -2.170408234",
        "72 2 0.33 0.2625357292 0.72 -0.8176334355 -0.28 0.1735760944 -0.24 -1.150952381",
        "73 2 0.33 0.1537804495 0.72 -0.1497100847 -0.28 0.1952013689 -0.24 -0.1775434865",
        "74 2 0.2521069323 0.4278178245 0.6741151147 -0.5055863361 -0.28 0.96 -0.1988296127 -0.5799197037",
        "74 3 0.005347722806 0.40031525 -0.4550277025 0.6572622369 0.936 -0.352 -0.5053585989 -0.150779123",
        "74 4 -0.156382694 0.2823597641 0.2123462611 -0.7280443239 -0.8432 -0.5376 -0.3582246855 0.2783614578",
        "75 2 0.33 0.56 0.72 -0.54 1 0.96 0.74 -0.7",
        "76 3 -0.007 -0.524 0.486 -0.702 -0.936 0.352 0.61 0.182",
        "77 2 -0.246 0.56 0.432 -0.54 0.488 0.96 0.152 -0.7",
        "78 2 0.33 0.56 0.72 -0.54 1 -0.96 0.74 0.7",
        "79 2 2.198343195 -3.155976331 5.22 -1.776111111 0.6525 -0.95 3.282644266 0.5256208912",
        "80 4 0.1113 -0.1184 -0.09 0 0.7488 -0.2816 -0.4324 0.336",
        "81 4 0.1113 0.1184 -0.09 0 0.7488 0.2816 -0.4324 0.336",
        "82 4 0.1113 -0.1184 0.09 0 0.7488 -0.2816 0.4324 0.336",
        "83 4 0.1113 0.1184 0.09 0 0.7488 0.2816 0.4324 0.336",
        "84 3 0.007 -0.524 0.486 -0.702 0.936 0.352 0.61 0.182",
        "85 3 0.524 -0.007 0.702 0.486 0.352 0.936 0.182 -0.61",
        "86 3 0.524 -0.007 0.702 0.486 0.352 0.936 0.182 -0.61",
        "87 5 0.17684 -0.29113 0.76788 0.02916 -0.99712 0.07584 -0.47068 -0.019",
        "88 5 0.17684 -0.29113 0.76788 0.02916 0.99712 0.07584 0.47068 -0.019",
        "89 5 0.29113 -0.17684 0.02916 -0.76788 0.07584 0.99712 0.019 0.47068",
        "90 5 0.29113 0.17684 0.02916 0.76788 0.07584 -0.99712 0.019 -0.47068",
        "91 2 -4.4825 -0.56 -4.0925 0.54 -5.0925 -0.96 -5.0525 0.7",
        "92 2 1.85478907 0.7841922412 0.3884108313 0.1201495499 0.382360749 -0.3936933699 1.261011583 -1.062135404",
        "93 2 0.8268497575 -0.2646139134 0.6497928406 0.2385389404 1.103832694 -0.5014623584 1.101514432 0.3636843998",
        "94 2 0.6964459431 0.3141607073 -0.8188417878 0.1892928499 -0.7551725761 -0.7329854969 0.6017600766 -0.6657198285",
        "95 2 0.2573770492 0.268852459 -0.9 -2.7 -1.1 0.2 0.04744525547 -0.4445255474",
        "95 3 0.1453781513 0.3327731092 -0.3738461538 0.2907692308 0.2333333333 -0.8 -0.314911952 -0.5295241664",
        "95 4 -0.009671161121 0.3720632457 -0.5671070013 -0.7383091149 -0.3727272727 -0.3454545455 -1.240595171 0.2825940483",
        "96 2 0.2558673744 0.3034506853 -2.52 -1.485 -0.8075 0.09 -0.001392722042 -0.4550708615",
        "97 3 0.2311564991 0.2179342471 -3.6 -1.8 -0.9833333333 -0.2 0.07814303728 -0.3734278154",
        "98 2 0.1286885246 0.1344262295 -0.45 -1.35 -0.55 0.1 0.02372262774 -0.2222627737",
        "98 3 0.2311564991 0.2179342471 -3.6 -1.8 -0.9833333333 -0.2 0.07814303728 -0.3734278154",
        "98 4 0.3110999379 0.2700063001 -7.425 4.725 -1.04375 -0.6625 0.1392191679 -0.4717449627",
        "98 5 0.3729501415 0.3028382256 4.68 19.44 -0.7675 -0.94 0.1953431316 -0.5337705187",
        "99 2 0.0217823496 0.04734798843 -0.3983606557 1.018032787 0.06804123711 0.5030927835 -0.03392208107 -0.0630110049",
        "99 3 0.06034394496 0.1095038528 -0.81 0.63 -3.179310345 1.048275862 -0.05995255112 -0.1656958557",
        "99 4 0.1123958654 0.1706667841 -0.8389269796 0.5001232598 -1.132994807 -1.152129256 -0.05235265317 -0.2855378829",
        "99 5 0.1704015183 0.2211406702 -0.8504377156 0.4488354412 -0.6819006941 -0.9608115323 -0.009921774233 -0.3910395238",
        "100 2 -0.126407613 -0.1040444092 -0.7411764706 0.6352941176 1.117647059 -0.4705882353 -0.0671455652 0.2025341714",
        "100 3 -0.278526475 -0.2059858749 -0.8521939954 0.4572748268 -0.2641509434 -1.924528302 -0.1977251649 0.4465515228",
        "101 2 0.001140455792 0.01519091015 -0.5955882353 -0.3573529412 0.2838235294 -0.1852941176 -0.02171146873 -0.009864301158",
        "101 3 0.005619432072 0.04564478482 -1.042758621 1.713103448 -0.6509931839 -1.199983786 -0.06739214986 -0.03894249585",
        "102 3 0.1047233946 0.1472592776 -40.5 -4.5 -1.336805556 0.2430555556 -0.03128919182 -0.2408071891",
    ];

    private const string Where = "Re: -0.5\nIm: 0.25\nZoom: 10\n";

    private static KfrLocation Read(string keys, string where = Where)
    {
        Assert.True(KfrLocation.TryParse(where + keys, out var loc, out string? err), keys + ": " + err);
        return loc!;
    }

    private static string Refusal(string keys, string where = Where)
    {
        Assert.False(KfrLocation.TryParse(where + keys, out _, out string? err), keys);
        return err!;
    }

    // One step of the formula as FF draws it, without + c.
    private static Complex Step(KfrFormula f, Complex z)
    {
        switch (f.Type)
        {
            case FractalType.Mandelbrot: return z * z;
            case FractalType.Multibrot: return Power(z, f.Exponent);
            case FractalType.Tricorn: return Complex.Conjugate(z * z);
            case FractalType.BurningShip: return Power(new Complex(Math.Abs(z.Real), Math.Abs(z.Imaginary)), 2);
            case FractalType.Nova:   // FF's Newton step for z^d - 1, seen from the root 1
                var w = z + 1;
                return w - (Power(w, f.Exponent) - 1) / (f.Exponent * Power(w, f.Exponent - 1)) - 1;
            default:
                var e = SandboxExpression.Parse(f.Equation!);
                return e.EvalStep(z, Complex.Zero, 1, e.NewEnv());
        }
    }

    private static Complex Power(Complex z, int n)
    {
        var r = Complex.One;
        for (int i = 0; i < n; i++) r *= z;
        return r;
    }

    private static void Near(Complex want, Complex got, string what)
        => Assert.True((want - got).Magnitude <= 1e-8 * (1 + want.Magnitude), $"{what}: KF {want}, FF {got}");

    private static (int Type, int Power, Complex[] F) Row(string line)
    {
        var v = line.Split(' ').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        return ((int)v[0], (int)v[1], Enumerable.Range(0, 4).Select(i => new Complex(v[2 + 2 * i], v[3 + 2 * i])).ToArray());
    }

    private static string Keys(int type, int power, bool up = false)
        => $"FractalType: {type}\nPower: {power}\nFactorAR: 1.25\nFactorAI: -0.5\nImagPointsUp: {(up ? 1 : 0)}\n"
           + (type is 71 or 79 ? "SeedR: 0.1\n" : "");

    [Fact]
    public void Every_Kf_Formula_Is_The_Map_Kf_Computes()
    {
        Assert.Equal(s_kf.Select(l => (Row(l).Type, Row(l).Power)).Order(), KfrFormula.All.Select(a => (a.Type, a.Power)).Order());
        foreach (var (type, power, want) in s_kf.Select(Row))
        {
            var f = Read(Keys(type, power)).Formula;
            var up = Read(Keys(type, power, up: true)).Formula;
            for (int i = 0; i < 4; i++)
            {
                Near(want[i], Step(f, Points[i]), $"{type} {power} {f.Describe()} at {Points[i]}");
                // With the imaginary axis up FF's plane is KF's conjugate: conj F(conj z).
                Near(Complex.Conjugate(want[i]), Step(up, Complex.Conjugate(Points[i])), $"{type} {power} up: {up.Describe()}");
            }
        }
    }

    [Theory]
    [InlineData(0, 2, FractalType.Mandelbrot)]
    [InlineData(0, 3, FractalType.Multibrot)]
    [InlineData(0, 12, FractalType.Multibrot)]
    [InlineData(1, 2, FractalType.BurningShip)]
    [InlineData(1, 3, FractalType.UserEquation)]
    [InlineData(4, 2, FractalType.Tricorn)]
    [InlineData(4, 3, FractalType.UserEquation)]
    [InlineData(97, 3, FractalType.Nova)]
    [InlineData(98, 5, FractalType.Nova)]
    public void Ffs_Own_Types_Are_Used_Where_They_Are_The_Same_Map(int type, int power, FractalType want)
        => Assert.Equal(want, Read($"FractalType: {type}\nPower: {power}\n").Formula.Type);

    // z^2 + i*c is z^2 + c turned a quarter turn, so at zoom 1e20 around the Misiurewicz point c = i the two
    // frames hold the same counts. (A step with a bare i used to throw when its deep plan was built.)
    [Fact]
    public void A_Step_With_I_Renders_Past_Double()
    {
        const int N = 32;
        static int[] Render(string source, double cx, double cy)
        {
            var c = new UserEquationCalculator(N, N)
            {
                CenterX = cx, CenterY = cy, Zoom = 1e20, MaxIterations = 600, ColorMap = new HsvPalette(),
                FractalParameters = new FractalParameters { UserEquationSource = source, UserCodeOrigin = Security.UserCodeOrigin.Interactive },
            };
            c.Calculate(default);
            return c.IterationBuffer.ToArray();
        }
        var plain = Render("z^2 + c", 0, 1);
        var turned = Render("z^2 + i*c", 1, 0);
        int differ = 0;
        for (int y = 1; y < N; y++)
            for (int x = 0; x < N; x++)
                if (turned[y * N + x] != plain[x * N + (N - y)]) differ++;   // i*(dx + i dy) = -dy + i dx
        Assert.True(plain.Distinct().Count() > 5, "the frame has structure");
        Assert.True(differ <= 5, $"{differ} pixels differ");
    }

    // The table says which equations FF takes past double; the renderer decides that with the same rule
    // DeepEquationMap applies.
    [Fact]
    public void The_Deep_Formulas_Are_The_Ones_Ff_Renders_Deep()
    {
        var wrong = new List<string>();
        foreach (var (type, power, name) in KfrFormula.All)
            foreach (bool up in new[] { false, true })
            {
                var f = Read(Keys(type, power, up)).Formula;
                if (f.Type != FractalType.UserEquation) { Assert.True(f.Deep); continue; }
                var p = new FractalParameters();
                f.ApplyTo(p);
                bool deep = DeepEquationMap.TryCreate(p, out string? why) != null;
                if (deep != f.Deep) wrong.Add($"{type} {power} {name}{(up ? " up" : "")}: table {f.Deep}, renderer {deep} ({why})");
            }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Theory]
    [InlineData("0/1|0,0,0,0,3,1,0;0,0,0,0,0,0,0;0", 0, 3)]
    [InlineData("0/1|1,1,0,0,2,1,0;0,0,0,0,0,0,0;0", 1, 2)]
    [InlineData("0/1|0,0,0,0,3,1,0;0,0,0,0,0,0,0;0|1,1,0,0,1,1,0;0,0,0,0,0,0,0;0", 2, 3)]
    [InlineData("0/1|0,0,0,1,2,1,0;0,0,0,0,0,0,0;0", 4, 2)]
    [InlineData("0/1|0,1,0,1,2,1,0;0,0,0,0,0,0,0;0|1,0,0,0,1,1,0;0,0,0,0,0,0,0;0", 9, 2)]
    [InlineData("0/1|1,0,0,0,3,1,0;0,0,0,0,0,0,0;0|0,1,0,1,1,1,0;0,0,0,0,0,0,0;0", 10, 3)]
    [InlineData("0/1|1,1,0,0,2,1,0;1,1,0,0,1,1,0;1", 41, 2)]
    [InlineData("0/1|0,0,0,0,2,1.25,-0.5;0,0,0,0,3,1,0;1", 43, 3)]
    [InlineData("0/1|0,0,0,0,2,1,0;0,0,0,0,0,0,0;0|0,0,0,0,1,1,0;1,1,0,0,1,1,0;2", 51, 4)]
    [InlineData("0/1|0,0,0,0,4,1,0;1,1,0,0,1,1,0;2", 63, 5)]
    public void A_Hybrid_Is_The_Map_It_Spells(string hybrid, int type, int power)
    {
        var want = Row(s_kf.Single(l => l.StartsWith($"{type} {power} ", StringComparison.Ordinal))).F;
        // FractalType is then only where the hybrid started from.
        var f = Read($"FractalType: 74\nPower: 2\nUseHybridFormula: 1\nHybridFormula: {hybrid}\n").Formula;
        for (int i = 0; i < 4; i++) Near(want[i], Step(f, Points[i]), f.Describe());
    }

    [Fact]
    public void Hybrid_Signs_Division_And_Constants()
    {
        KfrFormula H(string h) => Read($"UseHybridFormula: 1\nHybridFormula: {h}\n").Formula;
        var z = Points[1];   // -0.9 + 0.3i
        Near(new Complex(-0.9, -0.3) * new Complex(-0.9, -0.3), Step(H("0/1|1,1,1,1,2,1,0;0,0,0,0,0,0,0;0"), z), "both abs, both signs");
        Near(new Complex(0.9, 0.3), Step(H("0/1|0,0,1,0,1,1,0;0,0,0,0,0,0,0;0"), z), "sign of x only");
        Near(new Complex(0.9, -0.3), Step(H("0/1|0,0,1,1,1,1,0;0,0,0,0,0,0,0;0"), z), "both signs");
        Near(z * z, Step(H("0/1|0,0,0,0,3,1,0;0,0,0,0,1,1,0;3"), z), "division");
        Near(z * z + new Complex(0, 2), Step(H("0/1|0,0,0,0,2,1,0;0,0,0,0,0,0,2;0"), z), "a constant");
        Near(-(z * z), Step(H("0/1|0,0,0,0,0,0,0;0,0,0,0,2,1,0;1"), z), "nothing minus");
    }

    // KF's Mandelbar power 3 is -conj(z^3); its hybrid is conj(z)^3. Not the same picture.
    [Fact]
    public void Mandelbar_Cubed_Differs_Between_The_Built_In_Formula_And_Its_Hybrid()
    {
        var z = Points[0];
        var c3 = Complex.Conjugate(z * z * z);
        Near(-c3, Step(Read("FractalType: 4\nPower: 3\n").Formula, z), "built in");
        Near(c3, Step(Read("FractalType: 4\nPower: 3\nUseHybridFormula: 1\nHybridFormula: 0/1|0,0,0,1,3,1,0;0,0,0,0,0,0,0;0\n").Formula, z), "hybrid");
    }

    [Theory]
    [InlineData("FractalType: 71\nPower: 2\n", "Omnibrot")]
    [InlineData("FractalType: 79\nPower: 2\n", "Mandelbrot Variation 5")]
    [InlineData("FractalType: 1\nPower: 7\n", "Burning Ship")]
    [InlineData("FractalType: 1234\n", "1234")]
    [InlineData("UseHybridFormula: 1\nHybridFormula: 0/1|0,0,0,0,2,1,0;0,0,0,0,0,0,0;0/1|0,0,0,0,3,1,0;0,0,0,0,0,0,0;0\n", "alternates")]
    [InlineData("UseHybridFormula: 1\nHybridFormula: rubbish\n", "rubbish")]
    [InlineData("StretchAmount: 0.5\n", "StretchAmount")]
    [InlineData("Ratio: 200\n", "Ratio")]
    [InlineData("RotateAngle: x\n", "RotateAngle")]
    public void What_Ff_Cannot_Draw_Is_Refused_By_Name(string keys, string name)
        => Assert.Contains(name, Refusal(keys));

    [Fact]
    public void A_Start_Value_Is_Kept()
    {
        var f = Read("SeedR: 0.1\nSeedI: -0.25\n").Formula;
        Assert.Equal(FractalType.UserEquation, f.Type);   // FF's Mandelbrot starts at 0
        Assert.Equal(new Complex(0.1, -0.25), SeedOf(f));
        Assert.Equal(new Complex(0.1, 0.25), SeedOf(Read("SeedR: 0.1\nSeedI: -0.25\nImagPointsUp: 1\n").Formula));
        Assert.Equal(1e13, f.MaxZoom);
        static Complex SeedOf(KfrFormula g) { var s = SandboxExpression.Parse(g.Seed!); return s.EvalStep(default, default, 0, s.NewEnv()); }
    }

    // KF: c = centre + scale * e^(i r) * (u + i v), u right and v down, conjugated as a whole with ImagPointsUp.
    [Theory]
    [InlineData(30, false)]
    [InlineData(-75.5, false)]
    [InlineData(30, true)]
    [InlineData(400, true)]
    public void The_Turn_Is_Kfs(double angle, bool up)
    {
        var loc = Read($"RotateAngle: {angle.ToString(CultureInfo.InvariantCulture)}\nStretchAngle: 20\nImagPointsUp: {(up ? 1 : 0)}\n");
        Assert.InRange(loc.TurnDeg, -180, 180);
        var (x, y) = loc.Centre();
        foreach (var (u, v) in new[] { (10.0, 0.0), (0.0, 10.0), (-3.0, 7.0) })
        {
            var kf = Complex.FromPolarCoordinates(1, angle * Math.PI / 180) * new Complex(u, v);
            if (up) kf = Complex.Conjugate(kf);
            kf += new Complex(-0.5, 0.25);
            var (px, py) = ViewTurn.ToPlane(u, v, loc.TurnDeg);
            var ff = new Complex(x[0] + px, y[0] + py);
            Near(up ? Complex.Conjugate(kf) : kf, ff, $"({u}, {v})");   // FF shows the conjugate plane
        }
    }

    // ── pictures against a direct count ──

    private static readonly (string Name, string Keys, Func<double, double, (double, double)> F)[] s_pictures =
    [
        ("Multibrot 3", "Power: 3\n", (x, y) => (x * x * x - 3 * x * y * y, 3 * x * x * y - y * y * y)),
        ("Burning Ship", "FractalType: 1\nPower: 2\n", (x, y) => (x * x - y * y, 2 * Math.Abs(x * y))),
        ("Burning Ship 3", "FractalType: 1\nPower: 3\n", (x, y) => ((x * x - 3 * y * y) * Math.Abs(x), (3 * x * x - y * y) * Math.Abs(y))),
        ("Tricorn", "FractalType: 4\nPower: 2\n", (x, y) => (x * x - y * y, -2 * x * y)),
        ("Mandelbar 3", "FractalType: 4\nPower: 3\n", (x, y) => ((3 * y * y - x * x) * x, (3 * x * x - y * y) * y)),
        ("Celtic", "FractalType: 3\nPower: 2\n", (x, y) => (Math.Abs(x * x - y * y), 2 * x * y)),
        ("Buffalo", "FractalType: 2\nPower: 2\n", (x, y) => (Math.Abs(x * x - y * y), 2 * Math.Abs(x * y))),
        ("Perpendicular Mandelbrot", "FractalType: 6\nPower: 2\n", (x, y) => (x * x - y * y, -2 * Math.Abs(x) * y)),
        ("Perpendicular Burning Ship", "FractalType: 7\nPower: 2\n", (x, y) => (x * x - y * y, -2 * x * Math.Abs(y))),
        ("TheRedshiftRider 3", "FractalType: 44\nPower: 3\n",
            (x, y) => (2 * (x * x - y * y) - (x * x * x - 3 * x * y * y), 4 * x * y - (3 * x * x * y - y * y * y))),
    ];

    public static IEnumerable<object[]> PictureNames => s_pictures.SelectMany(p => new[] { new object[] { p.Name, false }, [p.Name, true] });

    [Theory]
    [MemberData(nameof(PictureNames))]
    public void A_Rendered_Frame_Is_Kfs_Frame(string name, bool up)
    {
        const int W = 80, H = 60, Iter = 150;
        var (_, keys, f) = s_pictures.Single(p => p.Name == name);
        // Off the real axis, so a mirrored frame differs.
        var loc = Read(keys + $"ImagPointsUp: {(up ? 1 : 0)}\n", "Re: -0.3\nIm: 0.45\nZoom: 1.3\n");
        var p = new FractalParameters();
        loc.Formula.ApplyTo(p);
        var (cx, cy) = loc.Centre();
        double zoom = loc.FfZoom(W, H);
        int[] ff;
        if (loc.Formula.Type == FractalType.UserEquation)
        {
            var c = new UserEquationCalculator(W, H) { CenterX = cx[0], CenterY = cy[0], Zoom = zoom, MaxIterations = Iter, ColorMap = new HsvPalette(), FractalParameters = p };
            c.Calculate(default);
            ff = c.IterationBuffer.ToArray();
        }
        else
        {
            var c = new EscapeTimeCalculator(W, H) { FractalType = loc.Formula.Type, CenterX = cx[0], CenterY = cy[0], Zoom = zoom, MaxIterations = Iter, ColorMap = new HsvPalette(), FractalParameters = p, Quality = QualityPreset.Standard };
            c.Calculate(default);
            ff = c.IterationBuffer.ToArray();
        }

        double scale = 4.0 / 1.3 / H;   // KF: the height spans 4 / zoom
        int differ = 0, mirrored = 0, inSet = 0;
        bool Direct(int i, int j)
        {
            double cr = -0.3 + (i - W / 2.0) * scale, v = (j - H / 2.0) * scale, ci = 0.45 + (up ? -v : v), x = 0, y = 0;
            for (int n = 0; n < Iter; n++)
            {
                (x, y) = f(x, y);
                x += cr; y += ci;
                if (x * x + y * y > 1e4) return false;
            }
            return true;
        }
        for (int j = 0; j < H; j++)
            for (int i = 0; i < W; i++)
            {
                bool inside = ff[j * W + i] >= Iter;
                if (inside) inSet++;
                if (inside != Direct(i, j)) differ++;
                if (inside != Direct(i, H - j)) mirrored++;
            }
        Assert.InRange(inSet, 100, W * H - 100);
        Assert.True(mirrored > 200, $"{name}: the frame is too symmetric to show a mirror ({mirrored})");
        Assert.True(differ <= 25, $"{name}: {differ} of {W * H} pixels differ from KF's map ({inSet} in set, {mirrored} against the mirror)");
    }

    // The maps that settle on a root (Halley, Schroder, Householder) are coloured by how long that takes.
    [Fact]
    public void A_Map_That_Settles_Is_Drawn_By_The_Steps_It_Takes()
    {
        foreach (var (type, power, name) in KfrFormula.All.Where(a => a.Type is >= 99 and <= 102))
        {
            var p = new FractalParameters();
            Read(Keys(type, power)).Formula.ApplyTo(p);
            var c = new UserEquationCalculator(48, 48) { CenterX = 0, CenterY = 0, Zoom = 0.7, MaxIterations = 200, ColorMap = new HsvPalette(), FractalParameters = p };
            c.Calculate(default);
            Assert.Equal("", c.BailoutConditionError);
            Assert.True(c.ColorBuffer.Distinct().Count() > 15, $"{name}: {c.ColorBuffer.Distinct().Count()} colours");
        }
    }

    // ── batch ──

    private static bool Batch(string kfr, out BatchOptions opts, out string? err, params string[] extra)
    {
        string p = Path.Combine(Path.GetTempPath(), $"ff-s1649-{Guid.NewGuid():N}.kfr");
        File.WriteAllText(p, kfr);
        try
        {
            return BatchOptions.TryParse(new[] { "app.exe", "--batch", "--out", "o.png", "--kfr", p }.Concat(extra).ToArray(), 2, out opts, out err)
                   && BatchOptions.ResolveKfr(opts, out err);
        }
        finally { File.Delete(p); }
    }

    [Fact]
    public void Batch_Sets_The_Type_Its_Parameters_And_The_Turn()
    {
        Assert.True(Batch(Where + "Power: 5\nRotateAngle: 30\n", out var o, out string? err), err);
        Assert.Equal(FractalType.Multibrot, o.FractalType);
        Assert.Contains(new KeyValuePair<string, string>("MultibrotExponent", "5"), o.Params);
        Assert.Equal(-30, o.ViewTurn);
        Assert.Contains("Multibrot", o.KfrSummary);

        Assert.True(Batch(Where + "FractalType: 1\nPower: 3\n", out o, out err), err);
        Assert.Equal(FractalType.UserEquation, o.FractalType);
        Assert.Equal("fold(z)^3 + c", o.EquationSource);
        Assert.Null(o.ViewTurn);

        // What the user types wins.
        Assert.True(Batch(Where + "Power: 5\nRotateAngle: 30\n", out o, out err, "--view-turn", "10", "--param", "MultibrotExponent=4", "--fractal", "Multibrot"), err);
        Assert.Equal(10, o.ViewTurn);
        Assert.Equal(4, Applied(o.Params).MultibrotExponent);
    }

    private static FractalParameters Applied(IEnumerable<KeyValuePair<string, string>> pairs)
    {
        var p = new FractalParameters();
        var o = RegionFractalParams.FromKeyValues(pairs, null, out string? error);
        Assert.True(o != null, error);
        o!.ApplyTo(p);
        return p;
    }

    // The batch route (--param) and the live route (ApplyTo) set the same things.
    [Fact]
    public void Every_Formulas_Parameters_Mean_The_Same_In_Batch_And_Live()
    {
        foreach (var (type, power, name) in KfrFormula.All)
        {
            var f = Read(Keys(type, power)).Formula;
            var live = new FractalParameters { EscapeRadius = 3, UserEquationSeed = "1", NewtonExponent = 7, NewtonRelaxation = 0.5 };   // an earlier equation's
            f.ApplyTo(live);
            var batch = Applied(f.Params());
            string id = $"{type} {power} {name}";
            if (f.Type == FractalType.Multibrot) Assert.Equal(live.MultibrotExponent, batch.MultibrotExponent);
            if (f.Type == FractalType.Nova)
            {
                Assert.Equal((live.NewtonExponent, live.NewtonRelaxation, live.NovaZ0), (batch.NewtonExponent, batch.NewtonRelaxation, batch.NovaZ0));
                Assert.Equal(power, batch.NewtonExponent);
            }
            if (f.Type == FractalType.UserEquation)
            {
                Assert.True(live.EscapeRadius == batch.EscapeRadius, id);
                Assert.True(live.UserEquationSeed == batch.UserEquationSeed, id);
                Assert.True(live.UserEquationBailoutCondition == batch.UserEquationBailoutCondition, id);
            }
        }
    }

    [Fact]
    public void Batch_Refusals_Say_Why()
    {
        Assert.False(Batch(Where + "Power: 3\n", out _, out string? err, "--fractal", "Julia"));
        Assert.Contains("Multibrot", err);
        Assert.False(Batch(Where, out _, out err, "--equation-source", "z^2 + c", "--fractal", "UserEquation"));
        Assert.Contains("--equation-source", err);
        // Polarbrot renders in double only; a deep one is refused, the same place at a low zoom is not.
        string polar = "Re: -0.5\nIm: 0.25\nZoom: 1E40\nFractalType: 74\nPower: 2\n";
        Assert.False(Batch(polar, out _, out err));
        Assert.Contains("Polarbrot", err);
        Assert.True(Batch(polar, out _, out err, "--zoom", "100"), err);
        Assert.True(Batch(polar.Replace("74", "3"), out _, out err), err);   // Celtic goes deep
    }

    [Fact]
    public void A_Turned_Location_Is_Refused_For_A_Video()
    {
        var o = new BatchOptions { Mode = BatchMode.Video, KfrPath = Path.Combine(Path.GetTempPath(), $"ff-s1649-{Guid.NewGuid():N}.kfr") };
        File.WriteAllText(o.KfrPath, Where + "RotateAngle: 30\n");
        try
        {
            Assert.False(BatchOptions.ResolveKfr(o, out string? err));
            Assert.Contains("still image", err);
        }
        finally { File.Delete(o.KfrPath); }
    }
}

/// <summary>#1649 — the live import, on a real host.</summary>
[Collection(LiveRenderHostCollection.Name)]
public sealed class S1649KfrLiveImportTests : IDisposable
{
    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private readonly FractalViewState _vs = new() { FractalType = FractalType.Mandelbrot, CenterX = -0.5, CenterY = 0, Zoom = 1.0 };
    private readonly FractalRenderHost _host;
    private readonly ShellViewModel _shell;
    private readonly ControlCenterViewModel _cc;

    public S1649KfrLiveImportTests()
    {
        AnimationBusHost.Initialize(() => { });
        _host = new FractalRenderHost(new NullRenderer(), _vs, 64, 36, ColorPalette.BuiltIns[0]);
        _shell = new ShellViewModel(_host, new FractalInputController(_vs), new HostColorThemeService(_host), new HostHelpContentProvider());
        _cc = _shell.EnsureControlCenter();
        _cc.FamilyParamsSerializer = (type, fp) => RegionFractalParams.CommandKeyValues(type, fp);   // as the bootstrap wires it
        _host.Trigger();
    }

    // The zoom converts for the frame on screen; a turn that starts or ends rebuilds it.
    private string Import(string text, string name)
    {
        Assert.True(System.Threading.SpinWait.SpinUntil(() => _host.LastPresentedSize.Width > 0, 20000), "no frame");
        return _cc.ApplyKfr(text, name);
    }

    public void Dispose()
    {
        AnimationBusHost.LookAhead = null;
        _host.Dispose();
    }

    [Fact]
    public void The_Import_Switches_The_Type_And_Sets_Up_The_Formula()
    {
        const string where = "Re: -0.5\nIm: 0.25\nZoom: 10\n";
        int refreshed = 0;
        _shell.RegionApplied += (_, _) => refreshed++;

        string s = Import(where + "Power: 4\nRotateAngle: -20\n", "a.kfr");
        Assert.Contains("Multibrot", s);
        Assert.Equal(FractalType.Multibrot, _vs.FractalType);
        Assert.Equal(FractalType.Multibrot, _shell.Main.SelectedFractalType);
        Assert.Equal(4, _vs.FractalParameters.MultibrotExponent);
        Assert.Equal(20, _vs.ViewRotationDeg);
        Assert.Equal("20", _shell.FloatingMenu.Turn);
        Assert.Equal((-0.5, 0.25), (_vs.CenterX, _vs.CenterY));
        Assert.Equal(1, refreshed);

        s = Import(where + "FractalType: 3\nPower: 2\n", "b.kfr");
        Assert.Contains("Celtic", s);
        Assert.Equal(FractalType.UserEquation, _vs.FractalType);
        Assert.Contains("abs(re(w))", _vs.FractalParameters.UserEquationSource);
        Assert.Null(_vs.FractalParameters.UserEquationName);
        Assert.Equal(0, _vs.ViewRotationDeg);   // a level file levels the view

        // A refusal changes nothing.
        s = Import(where.Replace("Zoom: 10", "Zoom: 1E40") + "FractalType: 74\nPower: 2\n", "c.kfr");
        Assert.Contains("Polarbrot", s);
        Assert.Contains("abs(re(w))", _vs.FractalParameters.UserEquationSource);
        Assert.Equal(2, refreshed);
    }

    // The Command builder's line for an imported view brings the formula back.
    [Fact]
    public void The_Command_Line_Of_An_Imported_View_Keeps_The_Formula()
    {
        string s = Import("Re: -0.5\nIm: 0.25\nZoom: 10\nFractalType: 92\nPower: 2\nRotateAngle: 15\n", "exp.kfr");
        var seed = _cc.BuildLiveSeed(320, 180);
        Assert.True(BatchOptions.TryParse(new[] { "app.exe", "--batch" }.Concat(seed.Args).Concat(["--out", "o.png"]).ToArray(), 2, out var o, out string? err), s + err);
        Assert.Equal(FractalType.UserEquation, o.FractalType);
        Assert.Equal("exp(z) + c", o.EquationSource);
        Assert.Equal(-15, o.ViewTurn);
        Assert.Contains(o.Params, p => p.Key == "UserEquationEscapeRadius" && p.Value == "10000");
    }
}
