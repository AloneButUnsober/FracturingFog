// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/FragmentariumImport.cs
//
// #2230 — put a Fragmentarium script's preset (FragmentariumFile) onto a User Bulb: the script's
// own controls become named parameters, the stock camera, raytracer and light controls set FF's
// camera, march and Lighting & FX. The script's distance function becomes the bulb's equation when
// FragmentariumTranslator can translate it (#2231); otherwise the User Bulb keeps the one it has,
// and the report says why. Every value the script or the preset gives ends up in the report, applied or not.
//
// What the stock controls mean was read in Fragmentarium's Examples/Include/3D.frag and
// DE-Raytracer.frag (Mikael Hvidtfeldt Christensen / Syntopia; credited in
// Docs/Resources-Bibliography.md, #fragmentarium-frag-format). No code of theirs is used; the
// conversions below are worked out from those formulas:
//   camera   Dir = Target - Eye, Right = Dir x Up; a ray goes along Dir + FOV (x Right + y Up) with
//            y in -1..1, so FOV = tan(half the vertical angle). FF orbits its target the same way
//            round, and its roll takes up what Up adds.
//   Detail   a ray hits within 10^Detail x (distance travelled). FF's adaptive detail scales its
//            hit distance by the distance from the camera to the surface: the same thing.
//   Fog      fades by 1 - exp(-Fog^4 t^2), FF by 1 - exp(-density t): equal at the target.
//   ShadowSoft  the light reaching a point is ShadowSoft sqrt(d / t), FF's softness k d / t:
//            both reach full light at the same d / t for k = ShadowSoft^2.
//   SpecularExp  the usual conversion of a Blinn-Phong exponent, n = 2 / a^2 - 2 with
//            a = roughness^2 (Brian Karis, "Specular BRDF Reference", 2013). FF's highlight is
//            GGX: a narrower core with a wider skirt than Blinn-Phong's.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using FracturingFog.Rendering.Lighting;

namespace FracturingFog.Models
{
    public enum FragImportStatus
    {
        /// <summary>FF has the same setting.</summary>
        Applied,
        /// <summary>Set to the nearest thing FF has; the note says what differs.</summary>
        Approximate,
        /// <summary>A control of the script, now a named parameter of the User Bulb.</summary>
        Parameter,
        /// <summary>FF has nothing like it, or the value could not be read.</summary>
        NotImported,
    }

    public sealed record FragImportItem(string Name, string Value, FragImportStatus Status, string Target, string Note)
    {
        public string StatusText => Status switch
        {
            FragImportStatus.Applied => "applied",
            FragImportStatus.Approximate => "approximate",
            FragImportStatus.Parameter => "parameter",
            _ => "not imported",
        };

        public override string ToString()
            => $"{Name} = {Value}: {StatusText}{(Target.Length > 0 ? " as " + Target : "")}{(Note.Length > 0 ? " (" + Note + ")" : "")}";
    }

    public sealed class FragImportReport
    {
        public string PresetName { get; init; } = "";
        public List<FragImportItem> Items { get; } = new();
        /// <summary>Script text and lines that are not controls: #info, includes, unread lines.</summary>
        public List<string> Notes { get; } = new();

        /// <summary>#2231 — the script's distance function is the bulb's equation now.</summary>
        public bool Translated { get; internal set; }
        /// <summary>#2231 — why it is not, when a translation was asked for.</summary>
        public string? Refusal { get; internal set; }

        public int Count(FragImportStatus status) => Items.Count(i => i.Status == status);

        public string Summary
            => $"{Count(FragImportStatus.Applied)} applied, {Count(FragImportStatus.Approximate)} approximate, "
             + $"{Count(FragImportStatus.Parameter)} parameters, {Count(FragImportStatus.NotImported)} not imported";
    }

    public static class FragmentariumImport
    {
        // Limits of the User Bulb editor and the Lighting & FX controls, so an imported value can be
        // edited there afterwards.
        public const int MaxIterations = 64, MinSteps = 16, MaxSteps = 512;
        public const double MinEpsilon = 1e-5, MaxEpsilon = 0.1, MinFovDegrees = 5, MaxFog = 2;

        /// <summary>Ambient occlusion samples of Fragmentarium's raytracer (its loop runs 1..5).</summary>
        public const int AoSamples = 5;

        /// <summary>Shadow steps for an imported HardShadow: the raytracer allows its MaxRaySteps,
        /// more than FF's limit.</summary>
        public const int ShadowSteps = 64;

        /// <summary>The elevation kept from straight up / down, where the camera has no "right".</summary>
        private const double PoleMargin = 1e-4;

        // The stock controls and their defaults. A script that includes the file has them all, a
        // preset may leave out those it does not change.
        private static readonly Dictionary<string, (FragUniformKind Kind, string Default)> CameraKeys = new()
        {
            ["FOV"] = (FragUniformKind.Float, "0.4"),
            ["Eye"] = (FragUniformKind.Vec3, "0,0,-10"),
            ["Target"] = (FragUniformKind.Vec3, "0,0,0"),
            ["Up"] = (FragUniformKind.Vec3, "0,1,0"),
        };

        private static readonly Dictionary<string, (FragUniformKind Kind, string Default)> MarchKeys = new()
        {
            ["Detail"] = (FragUniformKind.Float, "-2.3"),
            ["FudgeFactor"] = (FragUniformKind.Float, "1"),
            ["MaxRaySteps"] = (FragUniformKind.Int, "56"),
        };

        private static readonly Dictionary<string, (FragUniformKind Kind, string Default)> LightKeys = new()
        {
            ["AO"] = (FragUniformKind.Color4, "0,0,0,0.7"),
            ["Specular"] = (FragUniformKind.Float, "0.4"),
            ["SpecularExp"] = (FragUniformKind.Float, "16"),
            ["SpotLight"] = (FragUniformKind.Color4, "1,1,1,0.4"),
            ["SpotLightDir"] = (FragUniformKind.Vec2, "0.1,0.1"),
            ["CamLight"] = (FragUniformKind.Color4, "1,1,1,1"),
            ["CamLightMin"] = (FragUniformKind.Float, "0"),
            ["Fog"] = (FragUniformKind.Float, "0"),
            ["HardShadow"] = (FragUniformKind.Float, "0"),
            ["ShadowSoft"] = (FragUniformKind.Float, "2"),
            ["Reflection"] = (FragUniformKind.Float, "0"),
            ["BackgroundColor"] = (FragUniformKind.Color3, "0.6,0.6,0.45"),
        };

        // Read when the preset names them; the lens is off by default.
        private static readonly Dictionary<string, (FragUniformKind Kind, string Default)> LensKeys = new()
        {
            ["Aperture"] = (FragUniformKind.Float, "0"),
            ["FocalPlane"] = (FragUniformKind.Float, "1"),
            ["BoundingSphere"] = (FragUniformKind.Float, "12"),
        };

        private const string ColourNote = "surface colours come from FF's colour theme and colour driver";
        private const string DisplayNote = "picture grading: set it in Lighting & FX";

        /// <summary>Stock controls with no counterpart, and why.</summary>
        private static readonly Dictionary<string, string> NotMapped = new()
        {
            ["BaseColor"] = ColourNote, ["OrbitStrength"] = ColourNote, ["X"] = ColourNote, ["Y"] = ColourNote,
            ["Z"] = ColourNote, ["R"] = ColourNote, ["CycleColors"] = ColourNote, ["Cycles"] = ColourNote,
            ["GradientBackground"] = "the background is one colour",
            ["Glow"] = "FF has no glow by step count", ["GlowMax"] = "FF has no glow by step count",
            ["SpecularMax"] = "FF's highlight has no upper limit",
            ["DetailAO"] = "FF takes its occlusion steps from the hit distance",
            ["Dither"] = "FF does not jitter the first step",
            ["NormalBackStep"] = "FF takes the normal at the hit point",
            ["EquiRectangular"] = "a full-sphere camera; the pinhole camera is used",
            ["EnableFloor"] = "FF's User Bulb has no floor plane", ["FloorNormal"] = "FF's User Bulb has no floor plane",
            ["FloorHeight"] = "FF's User Bulb has no floor plane", ["FloorColor"] = "FF's User Bulb has no floor plane",
            ["Gamma"] = DisplayNote, ["ToneMapping"] = DisplayNote, ["Exposure"] = DisplayNote, ["Brightness"] = DisplayNote,
            ["Contrast"] = DisplayNote, ["Saturation"] = DisplayNote,
            ["GaussianWeight"] = "anti-aliasing is FF's own", ["AntiAliasScale"] = "anti-aliasing is FF's own",
            ["DebugSun"] = "a test view of the light",
        };

        /// <summary>Names a parameter may not have in the bulb language.</summary>
        private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
            { "t", "z", "c", "n", "dr", "de", "offset", "zPre", "pi", "e", "let", "in", "if", "then", "else", "return" };

        /// <summary>The name a control gets as a parameter: its own, or with <c>_</c> after it when
        /// the bulb language uses that name.</summary>
        public static string ParamName(string control) => Reserved.Contains(control) ? control + "_" : control;

        /// <summary>Apply <paramref name="presetName"/> (null = the script's default preset, or the
        /// controls' own defaults when it has none) to <paramref name="p"/>. A control the preset
        /// leaves out takes its default. With <paramref name="translate"/> the script's distance
        /// function becomes the equation, and only the parameters it uses are kept. Without it, or when
        /// it cannot be translated, parameters of the same name are replaced and others stay, as the
        /// equation may use them.</summary>
        public static bool TryApply(FragmentariumFile file, string? presetName, FractalParameters p, out FragImportReport? report, out string? error, bool translate = true)
        {
            report = null;
            error = null;
            FragPreset? preset = presetName == null ? file.DefaultPreset : file.Preset(presetName);
            if (preset == null && presetName != null)
            {
                error = file.Presets.Count == 0
                    ? $"the script has no presets, so no '{presetName}'."
                    : $"no preset '{presetName}'. It has: {string.Join(", ", file.Presets.Select(q => q.Name))}.";
                return false;
            }
            report = new FragImportReport { PresetName = preset?.Name ?? "" };
            new Run(file, preset, p, report).Apply(translate);
            return true;
        }

        private sealed class Run
        {
            private readonly FragmentariumFile _file;
            private readonly IReadOnlyDictionary<string, string> _preset;
            private readonly FractalParameters _p;
            private readonly FragImportReport _report;
            private readonly HashSet<string> _done = new(StringComparer.Ordinal);
            // For the translation: the value of every control, and the parameters of those that have one.
            private readonly Dictionary<string, double[]> _values = new(StringComparer.Ordinal);
            private readonly Dictionary<string, string[]> _names = new(StringComparer.Ordinal);

            public Run(FragmentariumFile file, FragPreset? preset, FractalParameters p, FragImportReport report)
            {
                _file = file;
                _preset = preset?.Values ?? new Dictionary<string, string>();
                _p = p;
                _report = report;
            }

            public void Apply(bool translate)
            {
                double distance = Camera();
                March(distance);
                Lights(distance);
                Parameters();
                if (translate) Translate();
                Rest();
                foreach (string i in _file.Info) _report.Notes.Add("Script says: " + i);
                if (_file.Includes.Count > 0) _report.Notes.Add("Includes (not opened): " + string.Join(", ", _file.Includes));
                foreach (string w in _file.Warnings) _report.Notes.Add("Not read: " + w);
            }

            // ── values ────────────────────────────────────────────────────────

            /// <summary>The value of a stock control: the preset's, the script's own default, or the
            /// include's when <paramref name="stock"/>. Null when none gives one.</summary>
            private double[]? Value(string name, (FragUniformKind Kind, string Default) key, bool stock, out string text)
            {
                var own = _file.Uniform(name);
                var kind = own?.Kind ?? key.Kind;
                bool given = _preset.TryGetValue(name, out string? s);
                if (given && FragmentariumFile.ParseValue(kind, s!) is { } v) { text = s!; if (own != null) _values[name] = v; return Fit(v, key.Kind); }
                string why = given ? $", its default: the preset's '{s}' could not be read" : ", its default";
                if (own != null) { text = Text(own.Default) + why; _values[name] = own.Default; return Fit(own.Default, key.Kind); }
                if (given || stock) { text = key.Default + why; return FragmentariumFile.ParseValue(key.Kind, key.Default); }
                text = "";
                return null;
            }

            // A script may declare a stock control in another shape (a colour without its strength).
            private static double[]? Fit(double[] v, FragUniformKind kind)
            {
                int n = kind switch { FragUniformKind.Vec2 => 2, FragUniformKind.Vec3 or FragUniformKind.Color3 => 3, FragUniformKind.Vec4 or FragUniformKind.Color4 => 4, _ => 1 };
                return v.Length == n ? v : null;
            }

            private void Add(string name, string value, FragImportStatus status, string target, string note = "")
            {
                _done.Add(name);
                _report.Items.Add(new FragImportItem(name, value, status, target, note));
            }

            private static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
            private static string Text(double[] v) => string.Join(",", v.Select(x => x.ToString("R", CultureInfo.InvariantCulture)));

            private static uint Colour(double r, double g, double b)
            {
                static uint B(double v) => (uint)Math.Round(Math.Clamp(v, 0, 1) * 255);
                return 0xFF000000u | (B(r) << 16) | (B(g) << 8) | B(b);
            }

            private static double Limit(double v, double min, double max, ref string note)
            {
                double r = Math.Clamp(v, min, max);
                if (r != v) note = (note.Length > 0 ? note + "; " : "") + $"limited to {N(r)}";
                return r;
            }

            private bool Any(Dictionary<string, (FragUniformKind Kind, string Default)> keys)
                => keys.Keys.Any(k => _preset.ContainsKey(k) || _file.Uniform(k) != null);

            // ── camera ────────────────────────────────────────────────────────

            /// <summary>Set the camera; returns the distance from the eye to its target.</summary>
            private double Camera()
            {
                // Every include that has a camera has these four controls (3D.frag's).
                bool stock = Any(CameraKeys) || _file.HasInclude("3D.frag") || _file.HasInclude("DE-Raytracer.frag")
                    || _file.HasInclude("DE-RaytracerX.frag") || _file.HasInclude("Soft-Raytracer.frag") || _file.HasInclude("Fast-Raytracer.frag");
                if (!stock) return _p.UserBulbCameraDistance;

                var eye = Value("Eye", CameraKeys["Eye"], true, out string eyeText);
                var target = Value("Target", CameraKeys["Target"], true, out string targetText);
                var upHint = Value("Up", CameraKeys["Up"], true, out string upText);
                var fov = Value("FOV", CameraKeys["FOV"], true, out string fovText);
                double dist = _p.UserBulbCameraDistance;

                if (eye != null && target != null)
                {
                    double ox = eye[0] - target[0], oy = eye[1] - target[1], oz = eye[2] - target[2];
                    double d = Math.Sqrt(ox * ox + oy * oy + oz * oz);
                    if (!(d > 1e-12) || !double.IsFinite(d))
                    {
                        Add("Eye", eyeText, FragImportStatus.NotImported, "", "the eye is at the target, so there is no view direction");
                        Add("Target", targetText, FragImportStatus.NotImported, "", "as Eye");
                        if (upHint != null) Add("Up", upText, FragImportStatus.NotImported, "", "as Eye");
                    }
                    else
                    {
                        dist = d;
                        double phi = Math.Acos(Math.Clamp(oy / d, -1, 1)), theta = Math.Atan2(oz, ox);
                        bool pole = phi < PoleMargin || phi > Math.PI - PoleMargin;
                        if (pole) phi = phi < 1 ? PoleMargin : Math.PI - PoleMargin;
                        _p.UserBulbCameraDistance = d;
                        _p.UserBulbCameraTheta = theta;
                        _p.UserBulbCameraPhi = phi;
                        (_p.CameraTargetX, _p.CameraTargetY, _p.CameraTargetZ) = (target[0], target[1], target[2]);
                        Add("Eye", eyeText, FragImportStatus.Applied, "camera distance, theta and phi", pole ? "kept a hair off the vertical axis" : "");
                        Add("Target", targetText, FragImportStatus.Applied, "camera look-at point");

                        double? roll = upHint == null ? null : Roll(theta, phi, upHint);
                        _p.CameraRoll = roll ?? 0;
                        if (upHint != null)
                            Add("Up", upText, roll == null ? FragImportStatus.NotImported : FragImportStatus.Applied, roll == null ? "" : "camera roll",
                                roll == null ? "it points along the view, so it gives no roll" : "");
                    }
                }
                if (fov != null)
                {
                    double deg = 2 * Math.Atan(fov[0]) * 180 / Math.PI;
                    string note = "";
                    if (deg >= MinFovDegrees)
                    {
                        _p.UserBulbFovDegrees = Math.Min(deg, 170);
                        _p.CameraFovDegrees = 0;
                    }
                    else _p.CameraFovDegrees = Limit(deg, 1, 170, ref note);   // the scene pose's own field of view goes lower
                    Add("FOV", fovText, note.Length > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, $"field of view {N(deg)} degrees", note);
                }

                var aperture = Value("Aperture", LensKeys["Aperture"], false, out string apText);
                var focal = Value("FocalPlane", LensKeys["FocalPlane"], false, out string focalText);
                if (aperture != null || focal != null)
                {
                    double a = aperture?[0] ?? 0;
                    var fx = _p.Lighting;
                    string note = "FF blurs the finished picture by depth instead of moving the ray";
                    fx.DofAperture = Limit(a, 0, 0.5, ref note);
                    string fnote = "";
                    if (a > 0) fx.DofFocusDistance = Limit(focal?[0] ?? 1, 0.1, 100, ref fnote);
                    _p.Lighting = fx;
                    if (aperture != null) Add("Aperture", apText, a > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, "depth of field aperture", a > 0 ? note : "");
                    if (focal != null) Add("FocalPlane", focalText, a > 0 ? FragImportStatus.Applied : FragImportStatus.NotImported, a > 0 ? "depth of field focus distance" : "",
                        a > 0 ? fnote : "the lens is off (Aperture 0)");
                }
                return dist;
            }

            /// <summary>The roll that turns FF's upright camera (theta, phi) into the one with
            /// <paramref name="up"/> on top; null when up points along the view.</summary>
            private static double? Roll(double theta, double phi, double[] up)
            {
                // FF's basis at this orbit position: forward to the target, right = forward x Y, up = right x forward.
                double fx = -Math.Sin(phi) * Math.Cos(theta), fy = -Math.Cos(phi), fz = -Math.Sin(phi) * Math.Sin(theta);
                double len = Math.Sqrt(fx * fx + fz * fz);
                double rx = -fz / len, rz = fx / len;
                double ux = -rz * fy, uy = rz * fx - rx * fz, uz = rx * fy;
                // Fragmentarium's right = forward x up (the part of up along the view drops out).
                double qx = fy * up[2] - fz * up[1], qy = fz * up[0] - fx * up[2], qz = fx * up[1] - fy * up[0];
                double size = Math.Sqrt(qx * qx + qy * qy + qz * qz), upSize = Math.Sqrt(up[0] * up[0] + up[1] * up[1] + up[2] * up[2]);
                if (!(size > 1e-6 * upSize)) return null;
                double roll = Math.Atan2(qx * ux + qy * uy + qz * uz, qx * rx + qz * rz);
                return Math.Abs(roll) < 1e-12 ? 0 : roll;
            }

            // ── march ─────────────────────────────────────────────────────────

            private void March(double distance)
            {
                bool stock = _file.HasInclude("DE-Raytracer.frag") || _file.HasInclude("DE-RaytracerX.frag")
                    || _file.HasInclude("Soft-Raytracer.frag") || _file.HasInclude("Fast-Raytracer.frag");

                if (Value("Detail", MarchKeys["Detail"], stock, out string text) is { } detail)
                {
                    double m = Math.Pow(10, Math.Clamp(detail[0], -12, 0));
                    double eps = Math.Clamp(m * distance, MinEpsilon, MaxEpsilon);
                    _p.UserBulbEpsilon = eps;
                    _p.CameraAdaptiveDetail = true;
                    _p.CameraDetailDistance = eps / m;
                    Add("Detail", text, FragImportStatus.Applied, $"epsilon {eps.ToString("G4", CultureInfo.InvariantCulture)} with adaptive detail",
                        "FF measures from the camera to the nearest surface, Fragmentarium along each ray");
                }
                if (Value("MaxRaySteps", MarchKeys["MaxRaySteps"], stock, out text) is { } steps)
                {
                    // The script's count fits its own DE. FF's estimators may take shorter steps, and a ray
                    // that runs out shows the sky in place of the surface; more steps never move a hit.
                    string note = "";
                    int least = new FractalParameters().UserBulbMaxSteps;
                    _p.UserBulbMaxSteps = (int)Limit(Math.Max(steps[0], least), MinSteps, MaxSteps, ref note);
                    if (steps[0] < least)
                        note = $"kept at FF's own {least}: its estimators may take shorter steps than the script's";
                    Add("MaxRaySteps", text, note.Length > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, "max steps", note);
                }
                if (Value("FudgeFactor", MarchKeys["FudgeFactor"], stock, out text) is { } fudge)
                {
                    string note = "used by the non-escaping estimator only; the others have their own margin";
                    _p.UserBulbNonEscDEMultiplier = Limit(fudge[0], 0.01, 4, ref note);
                    Add("FudgeFactor", text, FragImportStatus.Approximate, "DE multiplier", note);
                }
                if (Value("BoundingSphere", LensKeys["BoundingSphere"], false, out text) is { } ball)
                {
                    string note = "";
                    _p.UserBulbCullRadius = Limit(ball[0], 0.1, 50, ref note);
                    Add("BoundingSphere", text, note.Length > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, "cull radius", note);
                }
                // The number of steps of the map itself: nearly every script names it this.
                if (_file.Uniform("Iterations") is { Kind: FragUniformKind.Int } it && Value("Iterations", (FragUniformKind.Int, "8"), false, out text) is { } n)
                {
                    string note = "";
                    _p.UserBulbIterations = (int)Limit(n[0], 2, MaxIterations, ref note);
                    Add("Iterations", text, note.Length > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, "iterations", note);
                }
            }

            // ── light ─────────────────────────────────────────────────────────

            private void Lights(double distance)
            {
                bool stock = _file.HasInclude("DE-Raytracer.frag");
                double[]? V(string name, out string text) => Value(name, LightKeys[name], stock, out text);
                var fx = _p.Lighting;

                if (V("SpotLight", out string text) is { } spot)
                {
                    string note = "";
                    fx.Light1.Type = LightType.Directional;
                    fx.Light1.Intensity = Limit(spot[3], 0, 4, ref note);
                    fx.Light1.Color = Colour(spot[0], spot[1], spot[2]);
                    fx.Light3.Intensity = 0;
                    Add("SpotLight", text, FragImportStatus.Applied, "Light 1 colour and intensity", note);
                }
                if (V("SpotLightDir", out text) is { } dir)
                {
                    double a = dir[0] * Math.PI, b = dir[1] * Math.PI / 2;
                    double x = Math.Sin(a) * Math.Cos(b), y = Math.Sin(b) * Math.Sin(a), z = Math.Cos(a);   // unit length already
                    fx.Light1.Phi = Math.Acos(Math.Clamp(y, -1, 1));
                    fx.Light1.Theta = Math.Atan2(z, x);
                    Add("SpotLightDir", text, FragImportStatus.Applied, "Light 1 direction");
                }
                double ambient = 0;
                if (V("CamLight", out text) is { } cam)
                {
                    string note = "FF's light stays where the imported camera is; it does not follow the camera";
                    fx.Light2.Type = LightType.Directional;
                    fx.Light2.Intensity = Limit(cam[3], 0, 4, ref note);
                    fx.Light2.Color = Colour(cam[0], cam[1], cam[2]);
                    fx.Light2.Theta = _p.UserBulbCameraTheta;
                    fx.Light2.Phi = _p.UserBulbCameraPhi;
                    ambient = cam[3];
                    Add("CamLight", text, FragImportStatus.Approximate, "Light 2, shining from the camera", note);
                }
                if (V("CamLightMin", out text) is { } least)
                {
                    string note = least[0] > 0 ? "FF adds it to the other light; Fragmentarium takes the larger" : "";
                    fx.AmbientStrength = Limit(least[0] * ambient, 0, 1, ref note);
                    Add("CamLightMin", text, least[0] > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, "ambient light", note);
                }
                if (V("AO", out text) is { } ao)
                {
                    string note = "FF's occlusion steps are of another length";
                    if (ao[0] > 0 || ao[1] > 0 || ao[2] > 0) note += "; its colour is always black";
                    fx.AoStrength = Limit(ao[3], 0, 1, ref note);
                    fx.AoSamples = ao[3] > 0 ? AoSamples : 0;
                    _p.UserBulbAOSamples = fx.AoSamples;
                    Add("AO", text, ao[3] > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, "ambient occlusion", ao[3] > 0 ? note : "");
                }
                if (V("Specular", out text) is { } spec)
                {
                    string note = "another highlight model, so its brightness differs";
                    fx.SpecularStrength = Limit(spec[0], 0, 4, ref note);
                    Add("Specular", text, spec[0] > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, "specular strength", spec[0] > 0 ? note : "");
                }
                if (V("SpecularExp", out text) is { } exp)
                {
                    fx.Roughness = Roughness(exp[0]);
                    Add("SpecularExp", text, FragImportStatus.Approximate, $"roughness {N(fx.Roughness)}", "the usual conversion; FF's highlight has a softer edge");
                }
                if (V("HardShadow", out text) is { } hard)
                {
                    fx.ShadowSteps = hard[0] > 0 ? ShadowSteps : 0;
                    fx.ShadowLightMask = 0x1;
                    Add("HardShadow", text, hard[0] is > 0 and < 1 ? FragImportStatus.Approximate : FragImportStatus.Applied, hard[0] > 0 ? "shadows of Light 1" : "shadows off",
                        hard[0] is > 0 and < 1 ? "FF's shadows are always full strength" : "");
                }
                if (V("ShadowSoft", out text) is { } soft)
                {
                    string note = "FF's edge fades in a straight line, Fragmentarium's as a square root";
                    fx.ShadowSoftK = Limit(soft[0] * soft[0], 0.01, 64, ref note);
                    Add("ShadowSoft", text, FragImportStatus.Approximate, $"shadow softness {N(fx.ShadowSoftK)}", note);
                }
                if (V("Fog", out text) is { } fog)
                {
                    string note = $"equal at the target, {N(distance)} away; FF's is stronger nearer and weaker beyond";
                    fx.FogDensity = Limit(Math.Pow(fog[0], 4) * distance, 0, MaxFog, ref note);
                    _p.UserBulbFogDensity = 0;   // the editor's own fog would win over it, and fog the background too
                    Add("Fog", text, fog[0] > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, "fog density", fog[0] > 0 ? note : "");
                }
                if (V("Reflection", out text) is { } refl)
                {
                    string note = "FF's reflection is stronger at grazing angles";
                    fx.ReflectionStrength = Limit(refl[0], 0, 1, ref note);
                    Add("Reflection", text, refl[0] > 0 ? FragImportStatus.Approximate : FragImportStatus.Applied, "reflection strength", refl[0] > 0 ? note : "");
                }
                if (V("BackgroundColor", out text) is { } back)
                {
                    fx.SkyMode = SkyMode.Gradient;
                    fx.BgTopColor = fx.BgBottomColor = Colour(back[0], back[1], back[2]);
                    fx.ShowSkyBackdrop = true;
                    Add("BackgroundColor", text, FragImportStatus.Applied, "both sky colours, shown behind the bulb");
                }
                _p.Lighting = fx;
            }

            /// <summary>Roughness for a Blinn-Phong exponent (Karis 2013, see the top of the file).</summary>
            private static double Roughness(double exponent) => Math.Clamp(Math.Pow(2 / (Math.Max(exponent, 0) + 2), 0.25), 0, 1);

            // ── the script's own controls ─────────────────────────────────────

            private void Parameters()
            {
                var bank = _p.UserBulbParams.ConvertAll(q => q.Clone());
                // Groups together, in the order the script first names them.
                var groups = _file.Uniforms.Select(u => u.Group).Distinct().ToList();
                var taken = new HashSet<string>(StringComparer.Ordinal);
                foreach (var u in _file.Uniforms.OrderBy(u => groups.IndexOf(u.Group)))
                {
                    if (_done.Contains(u.Name)) continue;   // a stock control the script declares itself
                    bool given = _preset.TryGetValue(u.Name, out string? s);
                    var v = given ? FragmentariumFile.ParseValue(u.Kind, s!) : null;
                    string text = v != null ? s! : Text(u.Default) + ", its default";
                    string note = given && v == null ? $"the preset's '{s}' could not be read" : "";
                    v ??= u.Default;
                    _values[u.Name] = v;

                    string[] parts = u.Kind switch
                    {
                        FragUniformKind.Vec2 => new[] { "X", "Y" },
                        FragUniformKind.Vec3 => new[] { "X", "Y", "Z" },
                        FragUniformKind.Vec4 => new[] { "X", "Y", "Z", "W" },
                        FragUniformKind.Color3 => new[] { "R", "G", "B" },
                        FragUniformKind.Color4 => new[] { "R", "G", "B", "W" },
                        _ => new[] { "" },
                    };
                    var names = new List<string>();
                    for (int i = 0; i < parts.Length; i++)
                    {
                        string name = ParamName(u.Name + parts[i]);
                        while (!taken.Add(name)) name += "_";   // a control OffsetX beside a vector Offset
                        double min = Math.Min(Math.Min(u.Min[i], u.Max[i]), v[i]), max = Math.Max(Math.Max(u.Min[i], u.Max[i]), v[i]);
                        // Equal ends mean a direction (the format's own convention).
                        if (u.Min[i] == u.Max[i]) { min = Math.Min(-1, v[i]); max = Math.Max(1, v[i]); }
                        var param = new UserBulbParam { Name = name, Value = v[i], Min = min, Max = max, Group = u.Group };
                        int at = bank.FindIndex(q => q.Name == name);
                        if (at >= 0) bank[at] = param; else bank.Add(param);
                        names.Add(name);
                    }
                    _names[u.Name] = names.ToArray();
                    if (names.Count == 1 && names[0] != u.Name) note = (note.Length > 0 ? note + "; " : "") + (ParamName(u.Name) != u.Name ? $"'{u.Name}' has a meaning of its own in the bulb language" : $"another control already gave '{u.Name}'");
                    if (u.Kind == FragUniformKind.Bool) note = (note.Length > 0 ? note + "; " : "") + "1 = on, 0 = off";
                    Add(u.Name, text, FragImportStatus.Parameter, string.Join(", ", names), $"group {u.Group}" + (note.Length > 0 ? "; " + note : ""));
                }
                _p.UserBulbParams = bank;
            }

            // ── the script's distance function (#2231) ────────────────────────

            private void Translate()
            {
                if (!FragmentariumTranslator.TryTranslate(_file.Code, _names, _values, out var made, out string? refusal))
                {
                    _report.Refusal = refusal;
                    Add("DE", "GLSL code", FragImportStatus.NotImported, "", $"{refusal} The equation is still the one from before");
                    return;
                }
                _report.Translated = true;
                var t = made!;
                _p.UserBulbSource = Header() + t.Step;
                _p.UserBulbName = null;
                _p.UserCodeOrigin = FracturingFog.Security.UserCodeOrigin.ExternalFile;
                _p.UserBulbChain = new List<UserBulbChainStep>();
                _p.UserBulbAxisMode = UserBulbAxisModeKind.Vec3;
                _p.UserBulbDEMode = UserBulbDEModeKind.NonEscaping;
                _p.UserBulbKifsScale = 0;
                _p.UserBulbDeBody = t.DrBody;
                _p.UserBulbDistanceBody = t.DistanceBody;
                _p.UserBulbNonEscDistanceAtEnd = t.AtEnd;
                _p.UserBulbNonEscBailout = t.MaxZ;
                _p.UserBulbNonEscStabilityLimit = 0;
                _p.UserBulbIterations = t.Iterations;

                string agrees = t.Same == t.Points ? $"the same distance as the script at all {t.Points} test points"
                    : $"the same distance as the script at {t.Same} of {t.Points} test points, within 5 % at {t.Close}";
                Add("DE", "GLSL code", t.Same == t.Points && t.Notes.Count == 0 ? FragImportStatus.Applied : FragImportStatus.Approximate,
                    "the equation, dr body and distance body", string.Join("; ", new[] { agrees }.Concat(t.Notes)));

                // The script's own margin belongs to its own distance, which is the one used now.
                Change("FudgeFactor", i => i with { Status = i.Note.Contains("limited", StringComparison.Ordinal) ? i.Status : FragImportStatus.Applied, Note = "" });
                if (!_done.Contains("FudgeFactor")) _p.UserBulbNonEscDEMultiplier = 1;
                Change("Iterations", i => _values["Iterations"][0] == t.Iterations ? i : i with { Status = FragImportStatus.Approximate, Note = $"{t.Iterations} steps for the script's loop at this value" });

                if (!_done.Contains("BoundingSphere") && t.Reach > 0)
                {
                    double needed = Math.Min(50, Math.Ceiling(t.Reach * 11.5) / 10);
                    if (needed > _p.UserBulbCullRadius)
                    {
                        _p.UserBulbCullRadius = needed;
                        _report.Notes.Add($"Cull radius {N(needed)}: " + (double.IsInfinity(t.Reach) ? "the shape goes on to the horizon." : $"the shape reaches {N(Math.Round(t.Reach, 2))} from the origin."));
                    }
                }

                var keep = new HashSet<string>(t.Uses.SelectMany(u => _names[u]), StringComparer.Ordinal);
                _p.UserBulbJuliaMode = false;
                if (t.JuliaSwitch != null)
                {
                    _p.UserBulbJuliaMode = _values[t.JuliaSwitch][0] != 0;
                    var c = _values[t.JuliaConstant!];
                    (_p.UserBulbJuliaCX, _p.UserBulbJuliaCY, _p.UserBulbJuliaCZ, _p.UserBulbJuliaCW) = (c[0], c[1], c[2], 0);
                    Change(t.JuliaSwitch, i => i with { Status = FragImportStatus.Applied, Target = "Julia mode", Note = "" });
                    Change(t.JuliaConstant!, i => i with { Status = FragImportStatus.Applied, Target = "Julia c", Note = "" });
                }
                foreach (string name in _names.Keys)
                {
                    if (name == t.JuliaSwitch || name == t.JuliaConstant) continue;
                    string? sets = t.SetsMaxZ.Contains(name) ? $"|z| max {N(t.MaxZ)}" : t.SetsIterations.Contains(name) ? $"iterations {t.Iterations}" : null;
                    if (t.Uses.Contains(name))
                        { if (sets != null) Change(name, i => i with { Note = $"{i.Note}; it also set {sets} at the import" }); }
                    else if (sets != null)
                        Change(name, i => i with { Status = FragImportStatus.Applied, Target = sets, Note = "" });
                    else
                        Change(name, i => i with { Status = FragImportStatus.NotImported, Target = "", Note = "the distance does not use it" });
                }
                _p.UserBulbParams.RemoveAll(q => !keep.Contains(q.Name));
                if (t.WritesOrbitTrap)
                    Add("orbitTrap", "GLSL code", FragImportStatus.NotImported, "", ColourNote);
            }

            private void Change(string name, Func<FragImportItem, FragImportItem> to)
            {
                int at = _report.Items.FindIndex(i => i.Name == name);
                if (at >= 0) _report.Items[at] = to(_report.Items[at]);
            }

            /// <summary>Where the code comes from, kept with it: the script's own #info lines name its author.</summary>
            private string Header()
            {
                string from = _file.FileName.Length > 0 ? $"the Fragmentarium script {_file.FileName}" : "a Fragmentarium script";
                var lines = new List<string> { $"// Translated from {from}." };
                lines.AddRange(_file.Info.Where(i => i.Trim().Length > 0).Take(8).Select(i => "// " + (i.Length > 200 ? i[..200] : i).Trim()));
                return string.Join("\n", lines) + "\n";
            }

            /// <summary>What the preset gives and nothing above took.</summary>
            private void Rest()
            {
                foreach (var (name, value) in _preset)
                    if (!_done.Contains(name))
                        Add(name, value, FragImportStatus.NotImported, "", NotMapped.GetValueOrDefault(name, "no control of this name is known"));
            }
        }
    }
}
