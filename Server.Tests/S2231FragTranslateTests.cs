// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FracturingFog.Abstractions;
using FracturingFog.Batch;
using FracturingFog.Calculators;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>#2231 — a Fragmentarium script's distance function as a User Bulb. The scripts are our own,
/// written in the ways the common ones are; each has its distance written out again by hand in C#, and
/// what is compared with it is the rendered bulb's own distance, not the translator's idea of it.</summary>
[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S2231FragTranslateTests(ITestOutputHelper output)
{
    private readonly record struct V(double X, double Y, double Z)
    {
        public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator *(V a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public double Dot(V b) => X * b.X + Y * b.Y + Z * b.Z;
        public double Length => Math.Sqrt(Dot(this));
        public V Cross(V b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public V Map(Func<double, double> f) => new(f(X), f(Y), f(Z));
        /// <summary>Right-handed turn about an axis, in degrees (Rodrigues' formula).</summary>
        public V Turn(V axis, double degrees)
        {
            var k = axis * (1 / axis.Length);
            double a = degrees * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
            return this * c + k.Cross(this) * s + k * (k.Dot(this) * (1 - c));
        }
    }

    // ── the scripts and their references ──────────────────────────────────

    // Pupukuusikko's Amazing Octahedron (fractalforums.org, topic 5705), our writing.
    private const string Octahedron = """
        #info Amazing Octahedron, formula by Pupukuusikko
        #include "DE-Raytracer.frag"
        #group Shape
        uniform int Iterations; slider[0,30,60]
        uniform float Scale; slider[-5,1,5]
        uniform float Fold; slider[0,0.56,2]
        uniform float MinR; slider[0,0.0000000001,1]
        uniform float MaxR; slider[0.1,1,3]
        uniform float Shell; slider[0,0.32,2]
        float DE(vec3 p) {
          vec3 z = p; float dr = 1.0; float d = 1e20;
          for (int i = 0; i < Iterations; i++) {
            float k = MaxR*MaxR / max(dot(z, z), MinR*MinR);
            z *= k; dr *= k;
            z = clamp(z, -Fold, Fold)*2.0 - z;
            z = z*Scale + p;
            dr = dr*abs(Scale) + 1.0;
            d = min(d, abs(length(z) - Shell)/dr);
          }
          return d;
        }
        #preset Default
        FudgeFactor = 0.5
        #endpreset
        #preset Odd
        Scale = -1.4
        Fold = 0.8
        MinR = 0.2
        MaxR = 1.1
        Shell = 0.5
        Iterations = 12
        #endpreset
        """;

    private static double OctahedronBy(V p, Func<string, double> u)
    {
        V z = p;
        double dr = 1, d = 1e20;
        for (int i = 0; i < u("Iterations"); i++)
        {
            double k = u("MaxR") * u("MaxR") / Math.Max(z.Dot(z), u("MinR") * u("MinR"));
            z = z * k; dr *= k;
            z = z.Map(x => 2 * Math.Clamp(x, -u("Fold"), u("Fold")) - x);
            z = z * u("Scale") + p;
            dr = dr * Math.Abs(u("Scale")) + 1;
            d = Math.Min(d, Math.Abs(z.Length - u("Shell")) / dr);
        }
        return d;
    }

    // A polar bulb: a while loop on |z|, the power in functions with inout parameters, a Julia switch,
    // a turn after the length was taken.
    private const string Bulb = """
        #define providesInit
        #include "DE-Raytracer.frag"
        #include "MathUtils.frag"
        #group Bulb
        uniform int Iterations; slider[0,7,100]
        uniform int ColorIterations; slider[0,9,100]
        uniform float Power; slider[0,8,16]
        uniform float Bailout; slider[0,5,30]
        uniform bool Other; checkbox[false]
        uniform vec3 TurnAxis; slider[(0,0,0),(1,0.5,1),(1,1,1)]
        uniform float TurnAngle; slider[0.00,20,180]
        uniform bool Julia; checkbox[false]
        uniform vec3 JuliaC; slider[(-2,-2,-2),(0.3,-0.4,0.2),(2,2,2)]
        uniform float time;
        mat3 turn;
        void init() { turn = rotationMatrix3(normalize(TurnAxis), TurnAngle); }
        void raiseA(inout vec3 z, float r, inout float dr) {
          float th = acos(z.z/r);
          float ph = atan(z.y, z.x);
          dr = pow(r, Power - 1.0)*Power*dr + 1.0;
          float zr = pow(r, Power);
          th = th*Power; ph = ph*Power;
          z = zr*vec3(sin(th)*cos(ph), sin(ph)*sin(th), cos(th));
        }
        void raiseB(inout vec3 z, float r, inout float dr) {
          float th = asin(z.z/r);
          float ph = atan(z.y, z.x);
          dr = pow(r, Power - 1.0)*Power*dr + 1.0;
          z = pow(r, Power)*vec3(cos(th*Power)*cos(ph*Power), cos(th*Power)*sin(ph*Power), sin(th*Power));
        }
        float DE(vec3 pos) {
          vec3 z = pos; float r; float dr = 1.0; int i = 0;
          r = length(z);
          while (r < Bailout && (i < Iterations)) {
            if (Other) { raiseB(z, r, dr); } else { raiseA(z, r, dr); }
            z += (Julia ? JuliaC : pos);
            r = length(z);
            z *= turn;
            if (i < ColorIterations) orbitTrap = min(orbitTrap, abs(vec4(z.x, z.y, z.z, r*r)));
            i++;
          }
          return 0.5*log(r)*r/dr;
        }
        #preset Default
        #endpreset
        #preset Latitude
        Other = true
        Power = 5.5
        #endpreset
        #preset A Julia set
        Julia = true
        #endpreset
        """;

    private static double BulbBy(V p, Func<string, double> u)
    {
        V z = p;
        double r = z.Length, dr = 1, power = u("Power");
        for (int i = 0; r < u("Bailout") && i < u("Iterations"); i++)
        {
            double ph = Math.Atan2(z.Y, z.X) * power, zr = Math.Pow(r, power);
            dr = power * Math.Pow(r, power - 1) * dr + 1;
            if (u("Other") != 0)
            {
                double th = Math.Asin(z.Z / r) * power;
                z = new V(Math.Cos(th) * Math.Cos(ph), Math.Cos(th) * Math.Sin(ph), Math.Sin(th)) * zr;
            }
            else
            {
                double th = Math.Acos(z.Z / r) * power;
                z = new V(Math.Sin(th) * Math.Cos(ph), Math.Sin(th) * Math.Sin(ph), Math.Cos(th)) * zr;
            }
            z = z + (u("Julia") != 0 ? new V(u("JuliaC.0"), u("JuliaC.1"), u("JuliaC.2")) : p);
            r = z.Length;
            z = z.Turn(new V(u("TurnAxis.0"), u("TurnAxis.1"), u("TurnAxis.2")), u("TurnAngle"));
        }
        return 0.5 * Math.Log(r) * r / dr;
    }

    // Folds and two turns; the distance once, after the loop.
    private const string Kifs = """
        #define providesInit
        #include "MathUtils.frag"
        #include "DE-Raytracer.frag"
        uniform float Scale; slider[0.00,2,4.00]
        uniform vec3 Offset; slider[(0,0,0),(1,0.2,0),(1,1,1)]
        uniform int Iterations; slider[0,11,30]
        uniform int ColorIterations; slider[0,3,30]
        uniform float Angle1; slider[-180,20,180]
        uniform vec3 Rot1; slider[(-1,-1,-1),(1,0.3,1),(1,1,1)]
        uniform float Angle2; slider[-180,-13,180]
        uniform vec3 Rot2; slider[(-1,-1,-1),(0,1,1),(1,1,1)]
        mat3 A; mat3 B;
        void init() {
          A = rotationMatrix3(normalize(Rot1), Angle1);
          B = rotationMatrix3(normalize(Rot2), Angle2);
        }
        float DE(vec3 z) {
          float r; int n = 0;
          while (n < Iterations) {
            z *= A;
            if (z.x + z.y < 0.0) z.xy = -z.yx;
            if (z.x + z.z < 0.0) z.xz = -z.zx;
            if (z.x - z.y < 0.0) z.xy = z.yx;
            if (z.x - z.z < 0.0) z.xz = z.zx;
            z = B*z;
            z = z*Scale - Offset*(Scale - 1.0);
            r = dot(z, z);
            if (n < ColorIterations) orbitTrap = min(orbitTrap, abs(vec4(z, r)));
            n++;
          }
          return length(z)*pow(Scale, -float(n));
        }
        """;

    private static double KifsBy(V p, Func<string, double> u)
    {
        V U(string n) => new(u(n + ".0"), u(n + ".1"), u(n + ".2"));
        V z = p;
        double s = 1;
        for (int n = 0; n < u("Iterations"); n++)
        {
            z = z.Turn(U("Rot1"), u("Angle1"));
            if (z.X + z.Y < 0) z = new V(-z.Y, -z.X, z.Z);
            if (z.X + z.Z < 0) z = new V(-z.Z, z.Y, -z.X);
            if (z.X - z.Y < 0) z = new V(z.Y, z.X, z.Z);
            if (z.X - z.Z < 0) z = new V(z.Z, z.Y, z.X);
            z = z.Turn(U("Rot2"), -u("Angle2"));   // M*v turns the other way
            z = z * u("Scale") - U("Offset") * (u("Scale") - 1);
            s *= u("Scale");
        }
        return z.Length / s;
    }

    // A box with a vec4: xyz the point, w its derivative; values worked out before the loop; the test on
    // a length from the middle of the pass.
    private const string Box = """
        #define providesInit
        #include "MathUtils.frag"
        #include "DE-Raytracer.frag"
        uniform int Iterations; slider[0,12,300]
        uniform float MinRad2; slider[0,0.25,2.0]
        uniform float Scale; slider[-3.0,3.0,5.0]
        uniform vec3 TurnAxis; slider[(0,0,0),(1,1,0),(1,1,1)]
        uniform float TurnAngle; slider[0.00,0,180]
        mat3 turn;
        vec4 grow = vec4(Scale, Scale, Scale, abs(Scale)) / MinRad2;
        float less1 = abs(Scale - 1.0);
        float tail = pow(abs(Scale), float(1 - Iterations));
        void init() { turn = rotationMatrix3(normalize(TurnAxis), TurnAngle); }
        float DE(vec3 pos) {
          vec4 p = vec4(pos, 1), p0 = p;
          for (int i = 0; i < Iterations; i++) {
            p.xyz *= turn;
            p.xyz = clamp(p.xyz, -1.0, 1.0)*2.0 - p.xyz;
            float r2 = dot(p.xyz, p.xyz);
            orbitTrap = min(orbitTrap, abs(vec4(p.xyz, r2)));
            p *= clamp(max(MinRad2/r2, MinRad2), 0.0, 1.0);
            p = p*grow + p0;
            if (r2 > 1000.0) break;
          }
          return (length(p.xyz) - less1)/p.w - tail;
        }
        #preset Default
        #endpreset
        #preset Turned
        Scale = -2
        TurnAngle = 12
        #endpreset
        """;

    private static double BoxBy(V p, Func<string, double> u)
    {
        V z = p;
        double w = 1, min2 = u("MinRad2"), scale = u("Scale");
        for (int i = 0; i < u("Iterations"); i++)
        {
            z = z.Turn(new V(u("TurnAxis.0"), u("TurnAxis.1"), u("TurnAxis.2")), u("TurnAngle")).Map(x => 2 * Math.Clamp(x, -1, 1) - x);
            double r2 = z.Dot(z), k = Math.Clamp(Math.Max(min2 / r2, min2), 0, 1) / min2;
            z = z * (k * scale) + p;
            w = w * k * Math.Abs(scale) + 1;
            if (r2 > 1000) break;
        }
        return (z.Length - Math.Abs(scale - 1)) / w - Math.Pow(Math.Abs(scale), 1 - u("Iterations"));
    }

    // Constants worked out by the script, a break in the middle of the count, a reserved name (t).
    private const string Dodeca = """
        #include "DE-Raytracer.frag"
        uniform int Iterations; slider[0,13,30]
        uniform float Bailout; slider[0,3,14]
        uniform float Scale; slider[0.00,2.3,4.00]
        uniform vec3 Offset; slider[(0,0,0),(1,1,1),(1,1,1)]
        const float Phi = 0.5*(1.0 + sqrt(5.0));
        const vec3 n1 = normalize(vec3(-Phi, Phi - 1.0, 1.0));
        const vec3 n2 = normalize(vec3(1.0, -Phi, Phi + 1.0));
        float limit2 = pow(10.0, Bailout);
        float DE(vec3 z) {
          float t; int n = 0;
          while (n < Iterations) {
            z = abs(z);
            t = dot(z, n1); if (t > 0.0) { z -= 2.0*t*n1; }
            z -= 2.0*max(0.0, dot(z, n2))*n2;
            z = z*Scale - Offset*(Scale - 1.0);
            t = dot(z, z);
            if (t > limit2) break;
            n++;
          }
          return length(z)*pow(Scale, float(-n - 1));
        }
        """;

    private static double DodecaBy(V p, Func<string, double> u)
    {
        double phi = (1 + Math.Sqrt(5)) / 2;
        V n1 = new(-phi, phi - 1, 1), n2 = new(1, -phi, phi + 1), z = p;
        n1 = n1 * (1 / n1.Length); n2 = n2 * (1 / n2.Length);
        int n = 0;
        for (; n < u("Iterations"); n++)
        {
            z = z.Map(Math.Abs);
            z = z - n1 * (2 * Math.Max(0, z.Dot(n1)));
            z = z - n2 * (2 * Math.Max(0, z.Dot(n2)));
            z = z * u("Scale") - new V(u("Offset.0"), u("Offset.1"), u("Offset.2")) * (u("Scale") - 1);
            if (z.Dot(z) > Math.Pow(10, u("Bailout"))) break;
        }
        return z.Length * Math.Pow(u("Scale"), -n - 1);
    }

    // Starts at another point than the sample with another derivative; a loop of a fixed count inside;
    // vec2; the smallest distance found by "if", scaled at the end.
    private const string Folds = """
        #define TIMES 2
        uniform int Iterations; slider[0,12,30]
        uniform float Scale; slider[0,1.8,4]
        uniform vec3 C; slider[(-2,-2,-2),(0.5,0.4,0.6),(2,2,2)]
        uniform bool Alt; checkbox[false]
        float DE(vec3 pos) {
          vec3 q = pos*2.0; float s = 2.0; float best = 1000.0;
          for (int n = 0; n < Iterations; ++n) {
            for (int k = 0; k < TIMES; k++) { if (q.x < q.y) q.xy = q.yx; if (q.y < q.z) q.yz = q.zy; }
            vec2 u = q.xy*cos(0.3) + vec2(-q.y, q.x)*sin(0.3);
            q.xy = u;
            q = Alt ? abs(q) - C : abs(q - C) - 0.25*C;
            q *= Scale; s *= Scale;
            float d = (length(q) - 1.0)/s;
            if (d < best) best = d;
          }
          return best*0.9;
        }
        #preset Default
        #endpreset
        #preset The other
        Alt = true
        #endpreset
        """;

    private static double FoldsBy(V p, Func<string, double> u)
    {
        V q = p * 2, c = new(u("C.0"), u("C.1"), u("C.2"));
        double s = 2, best = 1000, a = Math.Cos(0.3), b = Math.Sin(0.3);
        for (int n = 0; n < u("Iterations"); n++)
        {
            for (int k = 0; k < 2; k++)
            {
                if (q.X < q.Y) q = new V(q.Y, q.X, q.Z);
                if (q.Y < q.Z) q = new V(q.X, q.Z, q.Y);
            }
            q = new V(q.X * a - q.Y * b, q.Y * a + q.X * b, q.Z);
            q = u("Alt") != 0 ? q.Map(Math.Abs) - c : (q - c).Map(Math.Abs) - c * 0.25;
            q = q * u("Scale"); s *= u("Scale");
            best = Math.Min(best, (q.Length - 1) / s);
        }
        return 0.9 * best;
    }

    // The distance is taken before the point moves on: from the start of each pass.
    private const string Before = """
        uniform int Iterations; slider[0,10,30]
        uniform float Scale; slider[0,2.2,4]
        float DE(vec3 pos) {
          vec3 z = pos; float dr = 1.0; float d = 1e10;
          for (int i = 0; i < Iterations; i++) {
            d = min(d, (max(abs(z.x), max(abs(z.y), abs(z.z))) - 0.3)/dr);
            z = abs(z)*Scale - vec3(0.9, 1.0, 0.8);
            dr *= Scale;
          }
          return d;
        }
        """;

    private static double BeforeBy(V p, Func<string, double> u)
    {
        V z = p;
        double dr = 1, d = 1e10;
        for (int i = 0; i < u("Iterations"); i++)
        {
            d = Math.Min(d, (Math.Max(Math.Abs(z.X), Math.Max(Math.Abs(z.Y), Math.Abs(z.Z))) - 0.3) / dr);
            z = z.Map(Math.Abs) * u("Scale") - new V(0.9, 1.0, 0.8);
            dr *= u("Scale");
        }
        return d;
    }

    // The point itself only in the derivative and the distance, not in the step.
    private const string PointAside = """
        uniform int Iterations; slider[0,6,30]
        uniform float R; slider[0,1.5,4]
        float DE(vec3 pos) {
          vec3 z = pos; float dr = 1.0;
          for (int i = 0; i < Iterations; i++) { z = abs(z)*2.0 - vec3(1.0); dr = dr*2.0; }
          return max(length(z)/dr, length(pos) - R);
        }
        """;

    private static double PointAsideBy(V p, Func<string, double> u)
    {
        V z = p;
        for (int i = 0; i < u("Iterations"); i++) z = z.Map(Math.Abs) * 2 - new V(1, 1, 1);
        return Math.Max(z.Length / Math.Pow(2, u("Iterations")), p.Length - u("R"));
    }

    // A pseudo-Kleinian type: the loop also ends when the point no longer moves, which needs the point
    // of the pass before; a function of the script measures the shape. Spaces, tabs and "1." as people write.
    private const string Klein = """
        #group PK
        uniform int Iterations; slider[0,10,50]
        uniform float Size; slider[0,1,2]
        uniform vec3 CSize; slider[(0,0,0),(0.92,0.9,0.95),(2,2,2)]
        uniform vec3 C; slider[(-2,-2,-2),(0.02,0,-0.01),(2,2,2)]
        uniform float Thick; slider[0,0.01,2]
        float Thing(vec3 p) { float rxy = length(p.xy); return max(-(length(p.xy)*p.z-0.1)/sqrt(dot(p,p)+0.01), rxy - 0.92); }
        float DE(vec3 p) {
        	float f = 1.; vec3 ap = p + 1.;
        	for (int i = 0; i < Iterations && ap != p; i++) {
        		ap = p;
        		p = 2.*clamp(p, -CSize, CSize) - p;
        		float k = max(Size/dot(p, p), 1.);
        		p *= k; f *= k; p += C;
        	}
        	return abs(0.5*Thing(p)/f - Thick);
        }
        """;

    private static double KleinBy(V p, Func<string, double> u)
    {
        double f = 1;
        for (int i = 0; i < u("Iterations"); i++)
        {
            p = new V(2 * Math.Clamp(p.X, -u("CSize.0"), u("CSize.0")) - p.X, 2 * Math.Clamp(p.Y, -u("CSize.1"), u("CSize.1")) - p.Y, 2 * Math.Clamp(p.Z, -u("CSize.2"), u("CSize.2")) - p.Z);
            double k = Math.Max(u("Size") / p.Dot(p), 1);
            p = p * k + new V(u("C.0"), u("C.1"), u("C.2"));
            f *= k;
        }
        double xy = Math.Sqrt(p.X * p.X + p.Y * p.Y);
        return Math.Abs(0.5 * Math.Max(-(xy * p.Z - 0.1) / Math.Sqrt(p.Dot(p) + 0.01), xy - 0.92) / f - u("Thick"));
    }

    private static readonly Dictionary<string, (string Text, Func<V, Func<string, double>, double> By)> Scripts = new()
    {
        ["octahedron"] = (Octahedron, OctahedronBy), ["bulb"] = (Bulb, BulbBy), ["kifs"] = (Kifs, KifsBy), ["box"] = (Box, BoxBy),
        ["dodeca"] = (Dodeca, DodecaBy), ["folds"] = (Folds, FoldsBy), ["before"] = (Before, BeforeBy), ["aside"] = (PointAside, PointAsideBy), ["klein"] = (Klein, KleinBy),
    };

    // ── helpers ───────────────────────────────────────────────────────────

    private static FragmentariumFile Parse(string text)
    {
        Assert.True(FragmentariumFile.TryParse(text, out var f, out string? err), err);
        return f!;
    }

    private static (FractalParameters P, FragImportReport R) Import(string text, string? preset = null, FractalParameters? onto = null)
    {
        var p = onto ?? new FractalParameters();
        Assert.True(FragmentariumImport.TryApply(Parse(text), preset, p, out var r, out string? err), err);
        return (p, r!);
    }

    private static UserBulbCalculator Calc(FractalParameters p)
    {
        var c = new UserBulbCalculator(16, 16) { FractalParameters = p };
        c.Compile(p.UserBulbSource!);
        Assert.True(c.IsCompiled && string.IsNullOrEmpty(c.LastError), $"{c.LastError}\n{p.UserBulbSource}\n--\n{p.UserBulbDeBody}\n--\n{p.UserBulbDistanceBody}");
        return c;
    }

    /// <summary>A control's value in the preset (or its default), "Name" or "Name.component".</summary>
    private static Func<string, double> Values(string text, string? preset)
    {
        var f = Parse(text);
        var values = preset == null ? f.DefaultPreset?.Values : f.Preset(preset)!.Values;
        return n =>
        {
            int dot = n.IndexOf('.');
            var u = f.Uniform(dot < 0 ? n : n[..dot])!;
            var v = values != null && values.TryGetValue(u.Name, out string? s) ? FragmentariumFile.ParseValue(u.Kind, s)! : u.Default;
            return v[dot < 0 ? 0 : int.Parse(n[(dot + 1)..])];
        };
    }

    private static V[] Points(double size, int n = 300)
    {
        var r = new Random(2231);
        double One() => size * (2 * r.NextDouble() - 1);
        return Enumerable.Range(0, n).Select(_ => new V(One(), One(), One())).ToArray();
    }

    // ── the translated bulb is the script ─────────────────────────────────

    [Theory]
    [InlineData("octahedron", "Default", 1.5, 300)]
    [InlineData("octahedron", "Odd", 3, 300)]
    [InlineData("bulb", null, 1.2, 300)]
    [InlineData("bulb", "Latitude", 1.2, 300)]
    [InlineData("kifs", null, 1.5, 300)]
    [InlineData("box", null, 6, 250)]        // the rest: one more or one fewer pass far out, see the next test
    [InlineData("box", "Turned", 6, 250)]
    [InlineData("dodeca", null, 2, 300)]
    [InlineData("folds", null, 1.2, 300)]
    [InlineData("folds", "The other", 1.2, 300)]
    [InlineData("before", null, 1.5, 300)]
    [InlineData("aside", null, 2.5, 300)]
    [InlineData("klein", null, 1.5, 300)]
    public void The_Bulb_Has_The_Scripts_Distance(string script, string? preset, double size, int atLeast)
    {
        var (text, by) = Scripts[script];
        var (p, r) = Import(text, preset);
        Assert.True(r.Translated, r.Refusal);
        Assert.Equal(script is "bulb" or "kifs" or "box" or "dodeca" or "aside" or "klein", p.UserBulbNonEscDistanceAtEnd);
        output.WriteLine($"{p.UserBulbSource}\n-- dr\n{p.UserBulbDeBody}\n-- distance\n{p.UserBulbDistanceBody}\n{r.Items.Single(i => i.Name == "DE")}");
        var calc = Calc(p);
        var u = Values(text, preset);
        int same = 0;
        double worst = 0;
        foreach (var q in Points(size))
        {
            double want = by(q, u), got = calc.SampleDE(q.X, q.Y, q.Z) / p.UserBulbNonEscDEMultiplier;
            double off = Math.Abs(got - want) / Math.Max(1e-6, Math.Abs(want));
            if (off < 1e-6) same++;
            worst = Math.Max(worst, off);
        }
        output.WriteLine($"{same} of 300 the same, largest relative difference {worst:g3}");
        Assert.True(same >= atLeast, $"{same} of 300");
        Assert.True(worst < 0.1, $"{worst:g3}");
    }

    [Fact]
    public void A_Polar_Bulb_Is_The_Scripts_In_Both_Julia_Settings()
    {
        foreach (string preset in new[] { "Latitude", "A Julia set" })
        {
            var (p, r) = Import(Bulb, preset);
            Assert.True(r.Translated, r.Refusal);
            bool on = preset == "A Julia set";
            Assert.Equal((on, 0.3, -0.4, 0.2), (p.UserBulbJuliaMode, p.UserBulbJuliaCX, p.UserBulbJuliaCY, p.UserBulbJuliaCZ));
            Assert.DoesNotContain(p.UserBulbParams, q => q.Name.StartsWith("Julia"));
            // FF's own switch and constant now do what the script's did.
            foreach (bool julia in new[] { on, !on })
            {
                p.UserBulbJuliaMode = julia;
                p.UserBulbJuliaCX = 0.1;
                var u = Values(Bulb, preset);
                var calc = Calc(p);
                foreach (var q in Points(1.1))
                {
                    double want = BulbBy(q, n => n == "Julia" ? julia ? 1 : 0 : n == "JuliaC.0" ? 0.1 : u(n));
                    Assert.Equal(want, calc.SampleDE(q.X, q.Y, q.Z), 1e-6 * Math.Max(1e-3, Math.Abs(want)));
                }
            }
        }
    }

    /// <summary>The controls go on working: the texts use them by name, so another value gives what the
    /// script gives for that value.</summary>
    [Fact]
    public void A_Slider_Does_What_It_Did_In_The_Script()
    {
        var (p, _) = Import(Kifs);
        Assert.Equal(new[] { "Angle1", "Angle2", "OffsetX", "OffsetY", "OffsetZ", "Rot1X", "Rot1Y", "Rot1Z", "Rot2X", "Rot2Y", "Rot2Z", "Scale" },
            p.UserBulbParams.Select(q => q.Name).OrderBy(n => n, StringComparer.Ordinal));
        var u = Values(Kifs, null);
        foreach (var param in p.UserBulbParams)
        {
            double old = param.Value;
            param.Value = old + 0.25;
            string name = param.Name[^1] is 'X' or 'Y' or 'Z' ? $"{param.Name[..^1]}.{param.Name[^1] - 'X'}" : param.Name;
            var calc = Calc(p);
            foreach (var q in Points(1.5, 40))
            {
                double want = KifsBy(q, n => n == name ? u(n) + 0.25 : u(n));
                Assert.Equal(want, calc.SampleDE(q.X, q.Y, q.Z), 1e-6 * Math.Max(1e-3, want));
            }
            param.Value = old;
        }
        // FF's iterations are the loop's.
        p.UserBulbIterations = 7;
        foreach (var q in Points(1.5, 40)) Assert.Equal(KifsBy(q, n => n == "Iterations" ? 7 : u(n)), Calc(p).SampleDE(q.X, q.Y, q.Z), 9);
    }

    [Fact]
    public void A_Mesh_Export_Gets_The_Same_Field()
    {
        var (p, _) = Import(Bulb, "Latitude");
        var calc = Calc(p);
        var export = calc.MakeExportSampler(p.UserBulbIterations, 1e-5)!;
        foreach (var q in Points(1.2, 50)) Assert.Equal(calc.SampleDE(q.X, q.Y, q.Z), export(q.X, q.Y, q.Z));
    }

    // ── what the import sets and says ─────────────────────────────────────

    [Fact]
    public void The_Import_Replaces_The_Bulb_And_Reports_Every_Control()
    {
        var old = new FractalParameters
        {
            UserBulbSource = "z^8 + c", UserBulbName = "Mine", UserBulbDEMode = UserBulbDEModeKind.Analytic, UserBulbAxisMode = UserBulbAxisModeKind.Quat,
            UserBulbKifsScale = 3, UserBulbJuliaMode = true, UserBulbNonEscDEMultiplier = 0.3,
        };
        old.UserBulbParams.Add(new UserBulbParam { Name = "Mine", Value = 3 });
        old.UserBulbChain.Add(new UserBulbChainStep { OutputName = "s0", Source = "z" });
        var (p, r) = Import(Kifs, onto: old);
        Assert.Equal((null, UserBulbDEModeKind.NonEscaping, UserBulbAxisModeKind.Vec3, 0.0, false), (p.UserBulbName, p.UserBulbDEMode, p.UserBulbAxisMode, p.UserBulbKifsScale, p.UserBulbJuliaMode));
        Assert.Empty(p.UserBulbChain);
        Assert.DoesNotContain(p.UserBulbParams, q => q.Name == "Mine");
        Assert.Equal((11, 0.0, 0.0, true), (p.UserBulbIterations, p.UserBulbNonEscBailout, p.UserBulbNonEscStabilityLimit, p.UserBulbNonEscDistanceAtEnd));
        Assert.Equal(1, p.UserBulbNonEscDEMultiplier);                      // the raytracer's own FudgeFactor
        string Item(string n) => r.Items.Single(i => i.Name == n).ToString();
        Assert.Contains("applied", Item("DE"));
        Assert.Contains("at all 200", Item("DE"));
        Assert.Contains("FF's colour theme", Item("orbitTrap"));
        Assert.Contains("not imported (the distance does not use it)", Item("ColorIterations"));
        Assert.Contains("parameter as Scale", Item("Scale"));
        Assert.Contains(": applied as DE multiplier", Item("FudgeFactor"));
        Assert.DoesNotContain("non-escaping", Item("FudgeFactor"));
        Assert.Equal(r.Items.Count, r.Items.Select(i => i.Name).Distinct().Count());
        Assert.All(p.UserBulbParams, q => Assert.True((p.UserBulbSource + p.UserBulbDeBody + p.UserBulbDistanceBody).Contains(q.Name), q.Name));
    }

    [Fact]
    public void The_Author_Stays_With_The_Code()
    {
        string path = Path.Combine(Path.GetTempPath(), "ff2231-" + Guid.NewGuid().ToString("N") + ".frag");
        File.WriteAllText(path, Octahedron);
        try
        {
            Assert.True(FragmentariumFile.TryReadFile(path, out var f, out _));
            var p = new FractalParameters();
            Assert.True(FragmentariumImport.TryApply(f!, null, p, out _, out _));
            Assert.StartsWith($"// Translated from the Fragmentarium script {Path.GetFileName(path)}.\n// Amazing Octahedron, formula by Pupukuusikko\n", p.UserBulbSource);
            Assert.Equal((0.5, false), (p.UserBulbNonEscDEMultiplier, p.UserBulbNonEscDistanceAtEnd));
            Calc(p);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Limits_Taken_From_A_Control_Are_Named()
    {
        var (p, r) = Import(Bulb);
        Assert.Equal(5, p.UserBulbNonEscBailout, 9);
        Assert.Contains("applied as |z| max 5", r.Items.Single(i => i.Name == "Bailout").ToString());
        Assert.DoesNotContain(p.UserBulbParams, q => q.Name == "Bailout");
        Assert.Contains("applied as Julia mode", r.Items.Single(i => i.Name == "Julia").ToString());
        // In the text and in the limit: both, and it says so.
        (p, r) = Import(Dodeca);
        Assert.Equal(Math.Pow(10, 1.5), p.UserBulbNonEscBailout, 9);
        Assert.Contains("also set |z| max 31.622777", r.Items.Single(i => i.Name == "Bailout").ToString());
        Assert.Contains(p.UserBulbParams, q => q.Name == "Bailout");
        // The count under another name, and with one pass more.
        (p, r) = Import("uniform int Depth; slider[0,6,30]\nfloat DE(vec3 p) { float dr = 1.0; for (int i = 0; i <= Depth; i++) { p = abs(p)*2.0 - vec3(1.0); dr *= 2.0; } return length(p)/dr; }");
        Assert.Equal(7, p.UserBulbIterations);
        Assert.Contains("applied as iterations 7", r.Items.Single(i => i.Name == "Depth").ToString());
        (p, r) = Import(Kifs.Replace("n < Iterations", "n <= Iterations"));
        Assert.Equal(12, p.UserBulbIterations);
        Assert.Contains("12 steps for the script's loop", r.Items.Single(i => i.Name == "Iterations").ToString());
        (p, r) = Import(Kifs.Replace("[0,11,30]", "[0,90,300]"));
        Assert.Equal(64, p.UserBulbIterations);
        Assert.Contains("at most 64", r.Items.Single(i => i.Name == "DE").ToString());
    }

    [Fact]
    public void The_Cull_Sphere_Holds_The_Whole_Shape()
    {
        var (p, r) = Import(Box);
        // The box of scale 3 is 8 wide, so its corners are sqrt(3) * 4 = 6.93 out.
        Assert.InRange(p.UserBulbCullRadius, 6.9, 12);
        Assert.Contains(r.Notes, n => n.StartsWith("Cull radius"));
        Assert.Equal(new FractalParameters().UserBulbCullRadius, Import(Bulb).P.UserBulbCullRadius);   // inside the usual one
        (p, _) = Import(Box.Replace("#preset Default", "#preset Default\nBoundingSphere = 5"));
        Assert.Equal(5, p.UserBulbCullRadius);                               // the script's own wins
    }

    [Fact]
    public void Controls_Only_Leaves_The_Equation()
    {
        var p = new FractalParameters { UserBulbSource = "z^3 + c", UserBulbName = "Mine", UserBulbJuliaMode = true };
        Assert.True(FragmentariumImport.TryApply(Parse(Bulb), null, p, out var r, out _, translate: false));
        Assert.Equal(("z^3 + c", "Mine", true, UserBulbDEModeKind.Auto), (p.UserBulbSource, p.UserBulbName, p.UserBulbJuliaMode, p.UserBulbDEMode));
        Assert.False(r!.Translated);
        Assert.Null(r.Refusal);
        Assert.DoesNotContain(r.Items, i => i.Name is "DE" or "orbitTrap");
        Assert.Contains(p.UserBulbParams, q => q.Name == "ColorIterations");
    }

    // ── refusals ──────────────────────────────────────────────────────────

    private const string Head = "uniform int Iterations; slider[0,8,30]\nuniform float Scale; slider[0,2,4]\nuniform bool Julia; checkbox[true]\nuniform vec3 JC; slider[(0,0,0),(0,0,0),(1,1,1)]\nuniform float Loose;\n";
    private const string Loop = "for (int i = 0; i < Iterations; i++) ";

    [Theory]
    [InlineData("vec3 color(vec3 p) { return p; }", "no distance function")]
    [InlineData("float DE(vec3 p) { return length(p) - Scale; }", "no loop")]
    [InlineData("float DE(vec3 p) { vec3 w = p; " + Loop + "{ w = w*0.5 + p; p = abs(p)*2.0 - w; } return length(p); }", "more than one point: 'p', 'w'")]
    [InlineData("float DE(vec3 p) { vec4 q = vec4(p, 0.0); float dr = 1.0; " + Loop + "{ dr = 2.0*length(q)*dr; q = vec4(q.x*q.x - dot(q.yzw, q.yzw), 2.0*q.x*q.yzw) + vec4(0.1, 0.2, 0.3, 0.4); } return length(q)/dr; }", "a point and one number: 'q.w', 'dr'")]
    [InlineData("float DE(vec3 p) { vec4 q = vec4(p, 0.0); " + Loop + "q = vec4(q.x*q.x - dot(q.yzw, q.yzw), 2.0*q.x*q.yzw) + vec4(0.1, 0.2, 0.3, 0.4); return length(q); }", "the next point depends on 'q.w'")]
    [InlineData("float DE(vec3 p) { float a = 1.0, b = 1.0; " + Loop + "{ p = abs(p)*2.0 - vec3(1.0); a = a*2.0 + p.x; b = b*3.0 + p.y; } return length(p)/(a + b); }", "a point and one number: 'a', 'b'")]
    [InlineData("float DE(vec3 p) { " + Loop + "p = twist(p); return length(p); }", "'twist'")]
    [InlineData("float DE(vec3 p) { " + Loop + "p = abs(p)*Loose; return length(p); }", "'Loose' is a uniform without a control")]
    [InlineData("float DE(vec3 p) { " + Loop + "p = abs(p)*Missing; return length(p); }", "'Missing' is not declared")]
    [InlineData("uniform sampler2D tex;\nfloat DE(vec3 p) { " + Loop + "p = texture2D(tex, p.xy).xyz; return length(p); }", "line ")]
    [InlineData("float DE(vec3 p) { do { p = abs(p)*2.0; } while (length(p) < 4.0); return length(p); }", "the statement 'do'")]
    [InlineData("float DE(vec3 p) { while (length(p) < 4.0) p = abs(p)*2.0 + vec3(1.0); return length(p); }", "no limit on the number")]
    [InlineData("float DE(vec3 p) { " + Loop + "p = abs(p)*2.0; " + Loop + "p = p*2.0; return length(p); }", "second loop")]
    [InlineData("float DE(vec3 p) { " + Loop + "{ for (int k = 0; k < i; k++) p = p.yzx; p = abs(p)*2.0; } return length(p); }", "loop inside the loop")]
    [InlineData("float DE(vec3 p) { float a[3]; " + Loop + "p = abs(p)*2.0; return length(p) + a[0]; }", "line ")]
    [InlineData("float DE(vec3 p) { vec3 z = p; " + Loop + "z = abs(z)*2.0 + (Julia ? JC : p) + p; return length(z); }", "Julia mode")]
    [InlineData("float DE(vec3 p) { float d = 9.0; " + Loop + "{ p = abs(p)*2.0; d = min(d, length(p)); } return sin(d); }", "running minimum 'd'")]
    [InlineData("float DE(vec3 p) { float d = 9.0; " + Loop + "{ p = abs(p)*2.0; d = min(d, length(p)); } return 1.0 - d; }", "running minimum 'd'")]
    [InlineData("float DE(vec3 p) { float d = 9.0; " + Loop + "{ p = abs(p)*2.0; d = min(d, length(p)); } return d*(Scale - 5.0); }", "running minimum 'd'")]
    [InlineData("float DE(vec3 p) { " + Loop + "p = abs(p)*2.0; return length(p) + ; }", "line ")]
    public void Code_That_Cannot_Be_Translated_Is_Refused_By_Name(string code, string says)
    {
        var p = new FractalParameters { UserBulbSource = "z^3 + c", UserBulbName = "Mine" };
        var (_, r) = Import(Head + code, onto: p);
        output.WriteLine(r.Refusal ?? "translated");
        Assert.False(r.Translated);
        Assert.Contains(says, r.Refusal);
        Assert.Contains(r.Refusal!, r.Items.Single(i => i.Name == "DE").Note);
        Assert.Equal(("z^3 + c", "Mine", UserBulbDEModeKind.Auto, null), (p.UserBulbSource, p.UserBulbName, p.UserBulbDEMode, p.UserBulbDistanceBody));
    }

    /// <summary>The one number need not be a derivative.</summary>
    [Fact]
    public void Any_One_Number_May_Go_From_Pass_To_Pass()
    {
        // A running maximum.
        var (p, r) = Import(Head + "float DE(vec3 p) { float d = 0.0; " + Loop + "{ p = abs(p)*1.1 - vec3(0.4); d = max(d, length(p)); } return d; }");
        Assert.True(r.Translated, r.Refusal);
        var calc = Calc(p);
        foreach (var q in Points(2, 50))
        {
            V z = q;
            double d = 0;
            for (int i = 0; i < 8; i++) { z = z.Map(Math.Abs) * 1.1 - new V(0.4, 0.4, 0.4); d = Math.Max(d, z.Length); }
            Assert.Equal(d, calc.SampleDE(q.X, q.Y, q.Z), 1e-9 * d);
        }
        // A scale the step itself needs: it is Scale to the pass number there.
        (p, r) = Import(Head + "float DE(vec3 p) { float s = 1.0; " + Loop + "{ p = abs(p) - vec3(0.7, 0.6, 0.5)/s; s *= Scale; } return length(p)*s; }");
        Assert.True(r.Translated, r.Refusal);
        calc = Calc(p);
        foreach (var q in Points(2, 50))
        {
            V z = q;
            for (int i = 0; i < 8; i++) z = z.Map(Math.Abs) - new V(0.7, 0.6, 0.5) * Math.Pow(2, -i);
            Assert.Equal(z.Length * 256, calc.SampleDE(q.X, q.Y, q.Z), 1e-6);
        }
    }

    /// <summary>A minimum that starts low enough to matter, a count tested in the middle of a pass,
    /// a comparison that is no minimum.</summary>
    [Theory]
    [InlineData("float d = 0.3; " + Loop + "{ p = abs(p)*2.0 - vec3(1.0); dr *= 2.0; d = min(d, length(p)/dr); } return d;", 0.3, 1.0)]
    [InlineData("float d = 1e9; for (int i = 0; i < 30; i++) { p = abs(p)*2.0 - vec3(1.0); dr *= 2.0; d = min(d, length(p)/dr); if (i >= Iterations - 1) break; } return d;", 1e9, 1.0)]
    [InlineData("float d = 1e9; " + Loop + "{ p = abs(p)*2.0 - vec3(1.0); dr *= 2.0; float x = length(p)/dr; if (x < d) d = 0.5*x; } return d;", 1e9, 0.5)]
    [InlineData("float d = 1e9; " + Loop + "{ p = p.xy == p.xy && p.xy != vec2(p.x + 1.0, p.y) && p != p.zxy ? abs(p)*2.0 - vec3(1.0) : vec3(9.0); dr *= 2.0; d = min(d, length(p)/dr); } return d;", 1e9, 1.0)]
    public void Other_Ways_To_Write_The_Loop(string body, double first, double factor)
    {
        var (p, r) = Import(Head + "float DE(vec3 p) { float dr = 1.0; " + body + " }");
        Assert.True(r.Translated, r.Refusal);
        Assert.Equal(8, p.UserBulbIterations);
        var calc = Calc(p);
        foreach (var q in Points(1.5, 60))
        {
            V z = q;
            double d = first;
            for (int i = 1; i <= 8; i++)
            {
                z = z.Map(Math.Abs) * 2 - new V(1, 1, 1);
                double x = z.Length / Math.Pow(2, i);
                if (x < d) d = factor * x;
            }
            Assert.Equal(d, calc.SampleDE(q.X, q.Y, q.Z), 1e-9);
        }
    }

    /// <summary>What the distance or the next pass needs from inside a pass is worked out again from the
    /// point: turned back when the pass ends with a turn, and with its own first value.</summary>
    [Fact]
    public void Values_From_Inside_A_Pass_Are_Worked_Out_Again()
    {
        var (p, r) = Import(Head + "mat3 m = rotationMatrix3(vec3(0.0, 0.0, 1.0), 25.0);\nfloat DE(vec3 p) { float x = 0.0; float dr = 1.0; "
            + Loop + "{ p = abs(p)*2.0 - vec3(1.0, 0.7, 0.4); x = max(p.x, p.y); p *= m; dr *= 2.0; } return x/dr; }");
        Assert.True(r.Translated, r.Refusal);
        var calc = Calc(p);
        foreach (var q in Points(1.5, 60))
        {
            V z = q;
            double x = 0;
            for (int i = 0; i < 8; i++) { z = z.Map(Math.Abs) * 2 - new V(1, 0.7, 0.4); x = Math.Max(z.X, z.Y); z = z.Turn(new V(0, 0, 1), 25); }
            Assert.Equal(x / 256, calc.SampleDE(q.X, q.Y, q.Z), 1e-9);
        }

        (p, r) = Import(Head + "float DE(vec3 p) { float r = 5.0; float dr = 1.0; "
            + Loop + "{ float k = r > 2.0 ? 0.6 : 1.7; p = abs(p)*k - vec3(0.3, 0.2, 0.1); dr *= k; r = length(p); } return r/dr; }");
        Assert.True(r.Translated, r.Refusal);
        calc = Calc(p);
        foreach (var q in Points(1.5, 60))
        {
            V z = q;
            double l = 5, dr = 1;
            for (int i = 0; i < 8; i++) { double k = l > 2 ? 0.6 : 1.7; z = z.Map(Math.Abs) * k - new V(0.3, 0.2, 0.1); dr *= k; l = z.Length; }
            Assert.Equal(l / dr, calc.SampleDE(q.X, q.Y, q.Z), 1e-9 * Math.Max(1, l / dr));
        }
    }

    /// <summary>Broken and hostile text ends in a refusal, never in an exception or a hang.</summary>
    [Fact]
    public void Damaged_Scripts_Are_Refused_Not_Thrown()
    {
        var rnd = new Random(5);
        int translated = 0, refused = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var (name, (text, _)) in Scripts)
        {
            int de = text.IndexOf("float DE(", StringComparison.Ordinal), end = text.IndexOf("#preset", StringComparison.Ordinal);
            if (end < 0) end = text.Length;
            for (int k = 0; k < 40; k++)
            {
                int at = rnd.Next(de, end), len = rnd.Next(1, 12);
                string t = (k % 4) switch
                {
                    0 => text.Remove(at, Math.Min(len, end - at)),
                    1 => text.Insert(at, text.Substring(rnd.Next(de, end - 12), len)),
                    2 => text[..at],
                    _ => text.Remove(at, 1).Insert(at, "(){};=*+-.,<>!&|?:1x"[rnd.Next(20)].ToString()),
                };
                if (!FragmentariumFile.TryParse(t, out var f, out _)) continue;
                var p = new FractalParameters();
                Assert.True(FragmentariumImport.TryApply(f!, null, p, out var r, out _), name);
                if (!r!.Translated) { Assert.False(string.IsNullOrEmpty(r.Refusal)); refused++; continue; }
                translated++;
                Calc(p);   // what it does write is always good text
            }
        }
        string deep = Head + "float DE(vec3 p) { return " + new string('(', 100_000) + "1.0" + new string(')', 100_000) + "; }";
        Assert.False(Import(deep).R.Translated);
        Assert.False(Import("uniform int Iterations; slider[0,8,30]\nfloat f(float x) { return f(x) + 1.0; }\nfloat DE(vec3 p) { " + Loop + "p *= f(2.0); return length(p); }").R.Translated);
        Assert.False(Import("uniform int N; slider[0,1000000000,1000000000]\nfloat DE(vec3 p) { for (int i = 0; i < N; i++) p = abs(p); return length(p); }").R.Translated);
        output.WriteLine($"{translated} translated, {refused} refused in {clock.ElapsedMilliseconds} ms");
        Assert.True(translated > 10 && refused > 100);
    }

    // ── the language and the runner ───────────────────────────────────────

    [Theory]
    [InlineData("vec(asin(z.x), acos(z.y), atan(z.z))")]
    [InlineData("vec(atan2(z.y, z.x), atan2(-z.y, -abs(z.x)), atan2(1, z.z))")]
    [InlineData("asin(z*0.5) + acos(z*0.5)*atan(z)")]
    [InlineData("vec(asin(2), acos(-2), 1) + z")]
    public void Inverse_Trigonometry_Is_The_Same_Interpreted_And_Compiled(string source)
    {
        var expr = SandboxBulbExpression.Parse(source + " + c");
        var p = new FractalParameters { UserBulbSource = source + " + c" };
        var env = new SbxVal3[expr.EnvSize];
        foreach (var q in Points(0.9, 60))
        {
            Vec3 z = new(q.X, q.Y, q.Z), by = expr.EvalStep(z, z, 0, env, new double[] { 0 });
            double x = q.X, y = q.Y;
            var want = source switch
            {
                "vec(asin(z.x), acos(z.y), atan(z.z))" => new V(Math.Asin(x), Math.Acos(y), Math.Atan(q.Z)),
                "vec(atan2(z.y, z.x), atan2(-z.y, -abs(z.x)), atan2(1, z.z))" => new V(Math.Atan2(y, x), Math.Atan2(-y, -Math.Abs(x)), Math.Atan2(1, q.Z)),
                "asin(z*0.5) + acos(z*0.5)*atan(z)" => q.Map(v => Math.Asin(v * 0.5) + Math.Acos(v * 0.5) * Math.Atan(v)),
                _ => new V(double.NaN, double.NaN, 1 + q.Z),
            } + q;
            Assert.Equal((want.X, want.Y, want.Z), (by.X, by.Y, by.Z));
        }
        if (source.Contains("(2)")) return;
        var calc = Calc(p);
        Assert.True(calc.IsTypedCompiled, calc.TypedFallbackReason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("3*dr")]
    public void At_The_End_Only_The_Last_Step_Counts(string? drBody)
    {
        double De(string body, bool atEnd, double bailout = 0, int iterations = 5, string step = "2*z")
        {
            var p = new FractalParameters
            {
                UserBulbSource = step, UserBulbDEMode = UserBulbDEModeKind.NonEscaping, UserBulbIterations = iterations, UserBulbDeBody = drBody,
                UserBulbDistanceBody = body, UserBulbNonEscDEMultiplier = 0.5, UserBulbNonEscBailout = bailout, UserBulbNonEscStabilityLimit = 0,
                UserBulbNonEscDistanceAtEnd = atEnd,
            };
            return Calc(p).SampleDE(0.5, 0, 0) / 0.5;
        }
        Assert.Equal((0.0, 4.0), (De("n", false), De("n", true)));                      // the smallest is the first, the last is 4
        Assert.Equal(16, De("z.x", true));                                              // 0.5 doubled five times
        Assert.Equal(8, De("zPre.x", true));
        Assert.Equal(2, De("n", true, bailout: 3));                                     // 1, 2, 4: stops after the third
        Assert.Equal(-7, De("-7", true));
        Assert.Equal(1e20, De("log(-1)", true));                                        // no distance: nothing there
        // A step that overflows is not the last one: the one before it is.
        // 0.5, 5.2, 1e78, overflow.
        Assert.Equal(1, De("n", true, iterations: 60, step: "vec(exp(exp(z.x)), 0, 0)"));
        Assert.Equal(1 / De("dr", true), De("", true), 12);                             // no distance body: 1 / dr
    }

    // ── the editor and the command line ───────────────────────────────────

    private static void WithFile(string text, Action<string> run)
    {
        string path = Path.Combine(Path.GetTempPath(), "ff2231-" + Guid.NewGuid().ToString("N") + ".frag");
        File.WriteAllText(path, text);
        try { run(path); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_Editor_Shows_The_Translation_And_Keeps_What_The_User_Changes() => WithFile(Folds, path =>
    {
        var p = new FractalParameters();
        p.UserBulbChain.Add(new UserBulbChainStep { OutputName = "s0", Source = "z" });
        var vm = new UserBulbViewModel(p);
        var seen = new List<string?>();
        vm.PropertyChanged += (_, e) => seen.Add(e.PropertyName);
        int compiles = 0;
        vm.CompileRequested += (_, _) => compiles++;
        Assert.True(vm.ImportFragFile(path));
        Assert.Equal(1, compiles);
        Assert.StartsWith("// Translated from", vm.Source);
        Assert.Equal((p.UserBulbSource, p.UserBulbDeBody, p.UserBulbDistanceBody), (vm.Source, vm.DeBody, vm.DistanceBody));
        Assert.Equal((int)UserBulbDEModeKind.NonEscaping, vm.DEModeIndex);
        Assert.False(vm.NonEscDistanceAtEnd);                                 // the smallest of the passes
        Assert.Empty(vm.Chain);
        Assert.Null(vm.SelectedSavedName);
        foreach (string n in new[] { "Source", "DeBody", "DistanceBody", "DEModeIndex", "NonEscDistanceAtEnd", "SelectedSavedName" }) Assert.Contains(n, seen);
        Assert.Contains("Scale", vm.ParamRows.Select(q => q.Name));
        Assert.Equal("DE", vm.FragReport.First(i => !i.IsMissing).Name);    // above the camera and the rest

        // Another preset: translated again. After an edit, only its values.
        vm.SelectedFragPreset = "The other";
        Assert.Equal(1, vm.ParamRows.Single(q => q.Name == "Alt").Value);
        vm.DistanceBody = "best_ = 1; return length(z)/dr + Mine";
        p.UserBulbParams.Add(new UserBulbParam { Name = "Mine", Value = 4 });
        string source = vm.Source, distance = vm.DistanceBody;
        vm.ImportFragFile(path);                                              // a new import starts afresh
        Assert.NotEqual(distance, vm.DistanceBody);
        vm.DistanceBody = distance;
        p.UserBulbParams.Add(new UserBulbParam { Name = "Mine", Value = 4 });
        p.UserBulbParams.Single(q => q.Name == "Scale").Value = 3;
        string? preset = vm.SelectedFragPreset;
        vm.SelectedFragPreset = null;                                         // nothing chosen: nothing happens
        Assert.Equal(3, p.UserBulbParams.Single(q => q.Name == "Scale").Value);
        Assert.Equal((source, distance), (vm.Source, vm.DistanceBody));
        Assert.Equal(preset, vm.SelectedFragPreset);

        // Controls only.
        var q2 = new FractalParameters { UserBulbSource = "z^5 + c" };
        vm = new UserBulbViewModel(q2);
        Assert.True(vm.ImportFragFile(path, translate: false));
        Assert.Equal(("z^5 + c", UserBulbDEModeKind.Auto), (vm.Source, q2.UserBulbDEMode));
        Assert.DoesNotContain(vm.FragReport, i => i.Name == "DE");
    });

    [Fact]
    public void Another_Preset_Leaves_An_Edited_Equation() => WithFile(Octahedron, path =>
    {
        var p = new FractalParameters();
        var vm = new UserBulbViewModel(p);
        Assert.True(vm.ImportFragFile(path));
        string dr = vm.DeBody;
        vm.SelectedFragPreset = "Odd";
        Assert.DoesNotContain(vm.FragNotes, n => n.Contains("You changed"));
        Assert.Equal((12, -1.4), (vm.Iterations, vm.ParamRows.Single(q => q.Name == "Scale").Value));
        vm.Source = vm.Source + " // mine";
        p.UserBulbParams.Add(new UserBulbParam { Name = "Extra", Value = 4 });
        vm.SelectedFragPreset = "Default";
        Assert.EndsWith(" // mine", vm.Source);
        Assert.Equal((vm.Source, dr), (p.UserBulbSource, p.UserBulbDeBody));
        Assert.Contains("You changed", vm.FragNotes[0]);
        Assert.Equal((30, 1.0), (vm.Iterations, vm.ParamRows.Single(q => q.Name == "Scale").Value));
        Assert.Contains("Extra", vm.ParamRows.Select(q => q.Name));
    });

    [Fact]
    public void The_Command_Line_Needs_An_Equation_Only_When_The_Script_Gives_None() => WithFile(Kifs, path =>
    {
        BatchOptions Read(params string[] more)
        {
            Assert.True(BatchOptions.TryParse(new[] { "--fractal", "UserBulb", "--frag-import", path, "--out", "o.png" }.Concat(more).ToArray(), 0, out var o, out string? err), err);
            return o;
        }
        Assert.True(BatchOptions.ResolveFrag(Read(), out var r, out string? error), error);
        Assert.True(r!.Translated);
        var own = Read("--equation-source", "z^2 + c");
        Assert.True(BatchOptions.ResolveFrag(own, out r, out error), error);
        Assert.False(r!.Translated || own.TranslateFrag);
        File.WriteAllText(path, Head + "float DE(vec3 p) { return length(p) - Scale; }");
        Assert.False(BatchOptions.ResolveFrag(Read(), out _, out error));
        Assert.Contains("no loop", error);
        Assert.Contains("--equation-source", error);
        Assert.True(BatchOptions.ResolveFrag(Read("--equation", "x"), out _, out error), error);
    });

    /// <summary>A region and the command line the app writes carry the translated bulb.</summary>
    [Fact]
    public void The_Settings_Come_Back_From_Key_Values()
    {
        var (p, _) = Import(Kifs);
        var pairs = RegionFractalParams.CommandKeyValues(FractalType.UserBulb, p);
        string onOneLine = UserCodeSource.Encode(p.UserBulbSource!);
        Assert.DoesNotContain("\n", onOneLine);
        var q = new FractalParameters { UserBulbSource = UserCodeSource.Decode(onOneLine) };
        Assert.Equal(p.UserBulbSource, q.UserBulbSource);
        RegionFractalParams.FromKeyValues(pairs, FractalType.UserBulb, out string? err)!.ApplyTo(q);
        Assert.Null(err);
        Assert.True(q.UserBulbNonEscDistanceAtEnd);
        var (a, b) = (Calc(p), Calc(q));
        foreach (var x in Points(1.5, 40)) Assert.Equal(a.SampleDE(x.X, x.Y, x.Z), b.SampleDE(x.X, x.Y, x.Z));
    }
}
