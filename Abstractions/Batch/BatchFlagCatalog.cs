// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Batch/BatchFlagCatalog.cs
// #993 (CB1 of #64) — machine-readable description of every --batch flag.
//
// BatchOptions.TryParse remains the grammar's authority; this catalog is a
// sidecar that describes each flag as DATA (value kind, range, default, the
// modes it takes effect in, and its implies / requires / conflicts relations)
// so the Command Builder panel can generate option rows and grey out
// incompatible choices, and so `--batch --help` is generated rather than
// hand-maintained. Guard tests (BatchFlagCatalogTests) hold the catalog and
// the parser in lock-step: every parser case is catalogued, every catalogued
// flag parses, enforced ranges match the validator, and every declared
// implication is one the parser actually performs.
//
// Adding a flag: const in BatchFlags → parser case → entry here. The guard
// tests fail until all three agree.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FracturingFog.Imaging;
using FracturingFog.Models;

namespace FracturingFog.Batch
{
    /// <summary>How a flag's value is written on the command line.</summary>
    public enum BatchFlagKind
    {
        /// <summary>Bare flag, no value.</summary>
        Switch,
        Int,
        Double,
        /// <summary>One of <see cref="BatchFlagSpec.Choices"/>.</summary>
        Choice,
        /// <summary>Free text (often a library name — see <see cref="BatchFlagSpec.Source"/>).</summary>
        Text,
        /// <summary>Hex colour, <c>#RRGGBB</c> or <c>#AARRGGBB</c>.</summary>
        Color,
        /// <summary>File or folder path.</summary>
        Path,
        /// <summary>Comma-separated doubles, <see cref="BatchFlagSpec.Arity"/> of them.</summary>
        Vector,
    }

    /// <summary>Batch modes a flag takes effect in. <see cref="Remote"/> is the
    /// <c>--remote</c> overlay: a server can do what the flag asks for (#2506).</summary>
    [Flags]
    public enum BatchModes
    {
        None      = 0,
        Image     = 1 << 0,
        Video     = 1 << 1,
        Slideshow = 1 << 2,
        Scene     = 1 << 3,
        Regrade   = 1 << 4,
        Relight   = 1 << 5,
        Remote    = 1 << 6,

        /// <summary>Modes that build <c>FractalParameters</c> from the flags
        /// (fractal params, relief, lights, fog, glass, ...).</summary>
        FractalRender = Image | Video | Slideshow,
        /// <summary>Animated multi-frame output with a previous frame.</summary>
        Sequence      = Video | Slideshow,
        /// <summary>Every mode that encodes a frame sequence.</summary>
        Encoded       = Video | Slideshow | Scene,
        /// <summary>Every local (non-remote) mode.</summary>
        AllLocal      = Image | Video | Slideshow | Scene | Regrade | Relight,
        All           = AllLocal | Remote,
    }

    /// <summary>Logical grouping, in the order the panel and --help present them.</summary>
    public enum BatchFlagGroup
    {
        Mode,
        Source,
        Output,
        Video,
        Slideshow,
        PostFx,
        Exr,
        Qr,
        FractalParams,
        DomainWarp,
        Relief,
        ReliefCamera,
        Froxel,
        Glass,
        Denoise,
        Relight,
        Volumetric,
        Isolate,
        Lights,
        Stereo,
        Remote,
        Misc,
    }

    /// <summary>Where a Text / Choice value comes from, so the panel can offer a
    /// picker instead of a free-text box.</summary>
    public enum BatchFlagSource
    {
        None,
        FractalType,
        Region,
        Theme,
        Quality,
        SlideshowConfig,
        Scene,
        RemoteConnection,
        RemotePreset,
        LSystemPreset,
        FlamePreset,
        /// <summary>--param keys (region-snapshot property names, #997).</summary>
        ParamKey,
        /// <summary>Saved Lighting &amp; FX presets (#580 / #998).</summary>
        LightingPreset,
        /// <summary>Saved animations (#998).</summary>
        Animation,
        /// <summary>Saved equations of the rendered user-code family (#1249).</summary>
        Equation,
        /// <summary>Audio recipe presets, built-in and saved (#1434).</summary>
        AudioRecipe,
        /// <summary>Saved custom watermarks (Watermark Editor, #2085).</summary>
        Watermark,
        /// <summary>Environment recipes, built-in and saved (#2018).</summary>
        EnvRecipe,
    }

    /// <summary>A flag that only has an effect while another (choice) flag
    /// holds one of <see cref="Values"/> — e.g. a light's position needs a point
    /// or spot light. When that flag is absent its default counts.</summary>
    public sealed record BatchChoiceRequirement(string Flag, string[] Values);

    /// <summary>Description of one batch flag. Relations name other flags by
    /// their canonical spelling.</summary>
    public sealed record BatchFlagSpec
    {
        /// <summary>Canonical spelling (a <see cref="BatchFlags"/> const).</summary>
        public required string Name { get; init; }
        public string[] Aliases { get; init; } = Array.Empty<string>();
        public required BatchFlagKind Kind { get; init; }
        public required BatchFlagGroup Group { get; init; }
        /// <summary>Modes in which the flag has an effect. <see cref="BatchModes.None"/>
        /// = meta flag (e.g. --help), not offered by the panel.</summary>
        public required BatchModes Modes { get; init; }
        public required string Help { get; init; }

        /// <summary>Placeholder shown after the flag in usage text (N, F, NAME, ...).</summary>
        public string? ValueHint { get; init; }
        /// <summary>Display form of the value the parser uses when the flag is absent.</summary>
        public string? Default { get; init; }

        public double? Min { get; init; }
        public double? Max { get; init; }
        /// <summary>The minimum itself is rejected (value must be &gt; Min).</summary>
        public bool MinExclusive { get; init; }
        /// <summary>The parser rejects values outside [Min, Max]. When false the
        /// range is only a UI hint.</summary>
        public bool RangeEnforced { get; init; }
        /// <summary>Mode whose validation enforces the range, when it is not the
        /// flag's first applicable mode (e.g. --motion-blur is checked in scene mode).</summary>
        public BatchMode? RangeMode { get; init; }

        /// <summary>Accepted values for <see cref="BatchFlagKind.Choice"/>.</summary>
        public string[] Choices { get; init; } = Array.Empty<string>();
        /// <summary>Component count for <see cref="BatchFlagKind.Vector"/>.</summary>
        public int Arity { get; init; }
        public BatchFlagSource Source { get; init; }
        /// <summary>A <see cref="BatchFlagKind.Path"/> the batch reads (open
        /// dialog) rather than writes (save dialog).</summary>
        public bool PathIsInput { get; init; }

        /// <summary>Only meaningful for these fractal types (empty = any).</summary>
        public FractalType[] Fractals { get; init; } = Array.Empty<FractalType>();

        /// <summary>Switch flags this flag turns on by itself (the parser sets
        /// them; emitting them too is redundant).</summary>
        public string[] Implies { get; init; } = Array.Empty<string>();
        /// <summary>For a <see cref="BatchFlagKind.Choice"/> flag: switches implied
        /// only when the flag takes a particular value (e.g. a point / spot light
        /// type implies the relief raymarch; directional does not).</summary>
        public IReadOnlyDictionary<string, string[]> ChoiceImplies { get; init; } =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Flags that must also be present for this one to have an effect.</summary>
        public string[] Requires { get; init; } = Array.Empty<string>();
        /// <summary>A value-dependent requirement (see <see cref="BatchChoiceRequirement"/>).</summary>
        public BatchChoiceRequirement? RequiresChoice { get; init; }
        /// <summary>Flags that contradict this one or leave it without effect.
        /// Declared on both sides.</summary>
        public string[] ConflictsWith { get; init; } = Array.Empty<string>();

        /// <summary>Supplying this flag switches the batch into this mode.</summary>
        public BatchMode? SelectsMode { get; init; }

        /// <summary>May be given more than once (<c>--param</c>). The Command panel
        /// holds one value per line.</summary>
        public bool Repeatable { get; init; }
        /// <summary>A representative valid value (help text, panel placeholder,
        /// guard tests) for flags whose value has a shape of its own.</summary>
        public string? Example { get; init; }

        /// <summary>1..3 for a <c>--lightN-*</c> flag, 0 otherwise.</summary>
        public int LightNumber { get; init; }

        /// <summary>#2506 — with <c>--remote</c> only for a still: a server's video frames do without it.</summary>
        public bool RemoteStillOnly { get; init; }

        public bool TakesValue => Kind != BatchFlagKind.Switch;
    }

    public static class BatchFlagCatalog
    {
        private static readonly Lazy<IReadOnlyList<BatchFlagSpec>> s_all = new(Build);
        private static readonly Lazy<Dictionary<string, BatchFlagSpec>> s_byName = new(() =>
        {
            var d = new Dictionary<string, BatchFlagSpec>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in All)
            {
                d.Add(s.Name, s);
                foreach (var a in s.Aliases) d.Add(a, s);
            }
            return d;
        });

        /// <summary>Every flag, in presentation order.</summary>
        public static IReadOnlyList<BatchFlagSpec> All => s_all.Value;

        /// <summary>Look a flag up by canonical spelling or alias (case-insensitive).</summary>
        public static BatchFlagSpec? Find(string flag)
            => s_byName.Value.TryGetValue(flag, out var s) ? s : null;

        public static IEnumerable<BatchFlagSpec> InGroup(BatchFlagGroup group)
            => All.Where(s => s.Group == group);

        public static BatchModes MaskOf(BatchMode mode) => mode switch
        {
            BatchMode.Image     => BatchModes.Image,
            BatchMode.Video     => BatchModes.Video,
            BatchMode.Slideshow => BatchModes.Slideshow,
            BatchMode.Scene     => BatchModes.Scene,
            BatchMode.Regrade   => BatchModes.Regrade,
            BatchMode.Relight   => BatchModes.Relight,
            _                   => BatchModes.None,
        };

        /// <summary>True when <paramref name="spec"/> has an effect in the given
        /// mode (or under <c>--remote</c>).</summary>
        public static bool AppliesIn(BatchFlagSpec spec, BatchMode mode, bool remote = false)
        {
            if (!remote) return (spec.Modes & MaskOf(mode)) != 0;
            if ((spec.Modes & BatchModes.Remote) == 0 || (spec.RemoteStillOnly && mode == BatchMode.Video)) return false;
            return (spec.Modes & BatchModes.AllLocal) == 0 || (spec.Modes & MaskOf(mode)) != 0;
        }

        /// <summary>#2506 — with <c>--render NAME</c> the saved preset is the request: only the connection,
        /// the output and the run's own flags still count.</summary>
        public static bool AppliesWithRenderPreset(BatchFlagSpec spec)
            => spec.Group == BatchFlagGroup.Remote || spec.Name is BatchFlags.Out or BatchFlags.Verbose;

        /// <summary>#2506 — why <paramref name="spec"/> cannot go into a remote request made from the ordinary
        /// flags, or null. A flag of another mode is not the server's fault: it is null, as it is locally.</summary>
        public static string? RemoteRefusal(BatchFlagSpec spec, BatchMode mode)
            => spec.Name == BatchFlags.Help ? null
             : (spec.Modes & BatchModes.Remote) == 0 ? spec.Name
             : spec.RemoteStillOnly && mode == BatchMode.Video ? spec.Name + " (in a video)" : null;

        public static string GroupTitle(BatchFlagGroup g) => g switch
        {
            BatchFlagGroup.Mode          => "Mode",
            BatchFlagGroup.Source        => "Fractal + view source (a --region, or all of --x --y --zoom)",
            BatchFlagGroup.Output        => "Output",
            BatchFlagGroup.Video         => "Video (--mode video; also video-type slideshows and --scene)",
            BatchFlagGroup.Slideshow     => "Slideshow + scene encode (--slideshow NAME / --scene NAME)",
            BatchFlagGroup.PostFx        => "Post-FX (parity with the interactive sliders)",
            BatchFlagGroup.Exr           => "OpenEXR",
            BatchFlagGroup.Qr            => "Fractal QR code (image mode; the image doubles as a scannable QR code)",
            BatchFlagGroup.FractalParams => "Fractal-specific parameters",
            BatchFlagGroup.DomainWarp    => "Domain warp (any fractal)",
            BatchFlagGroup.Relief        => "2D relief (heightfield shading; any relief flag implies --relief)",
            BatchFlagGroup.ReliefCamera  => "Relief raymarch camera",
            BatchFlagGroup.Froxel        => "Froxel volumetrics (relief raymarch)",
            BatchFlagGroup.Glass         => "Refractive glass (relief raymarch)",
            BatchFlagGroup.Denoise       => "Denoise (A-Trous: relief raymarch; OIDN: 3D + relief)",
            BatchFlagGroup.Relight       => "Relight in post (relief raymarch, or --relight-from)",
            BatchFlagGroup.Volumetric    => "Volumetric lighting (3D fractals + relief raymarch)",
            BatchFlagGroup.Isolate       => "Relief isolate masking",
            BatchFlagGroup.Lights        => "Lights (N = 1, 2 or 3; directional fields do not force relief)",
            BatchFlagGroup.Stereo        => "Stereo: side-by-side pairs and autostereograms (3D fractals + relief raymarch)",
            BatchFlagGroup.Remote        => "Remote rendering (a saved connection; the ordinary flags are the request)",
            BatchFlagGroup.Misc          => "Miscellaneous",
            _                            => g.ToString(),
        };

        // ── Usage text ────────────────────────────────────────────────────────

        private const int UsageColumn = 30;
        private const int UsageWidth  = 100;

        /// <summary>The flag reference printed by <c>--batch --help</c>, generated
        /// from the catalog. Light flags are shown once as <c>--lightN-*</c>.</summary>
        public static string FormatUsage()
        {
            var sb = new StringBuilder();
            foreach (BatchFlagGroup g in Enum.GetValues<BatchFlagGroup>())
            {
                var specs = InGroup(g).Where(s => s.LightNumber <= 1).ToList();
                if (specs.Count == 0) continue;
                sb.Append(GroupTitle(g)).Append(':').AppendLine();
                foreach (var s in specs) AppendUsage(sb, s);
                if (g == BatchFlagGroup.Remote) AppendRemoteLimits(sb);
                sb.AppendLine();
            }
            return sb.ToString();
        }

        // #2506 — what a server has no answer for, from the same table the parser refuses by.
        private static void AppendRemoteLimits(StringBuilder sb)
        {
            void Listed(string title, IEnumerable<BatchFlagSpec> specs)
            {
                sb.Append("  ").Append(title).AppendLine();
                foreach (var line in Wrap(string.Join(" ", specs.Where(s => s.LightNumber <= 1)
                             .Select(s => s.LightNumber > 0 ? s.Name.Replace("--light1-", "--lightN-", StringComparison.Ordinal) : s.Name)),
                             UsageWidth - 4))
                    sb.Append("    ").AppendLine(line);
            }
            var local = All.Where(s => s.Modes != BatchModes.None && (s.Modes & BatchModes.Remote) == 0);
            Listed("Not with --remote (the command stops and names them):", local);
            Listed("With --remote for a still only:", All.Where(s => s.RemoteStillOnly
                && (s.Modes & BatchModes.Video) != 0));
        }

        private static void AppendUsage(StringBuilder sb, BatchFlagSpec s)
        {
            string Shown(string n) => s.LightNumber > 0 ? n.Replace("--light1-", "--lightN-", StringComparison.Ordinal) : n;
            var head = new StringBuilder("  ").Append(Shown(s.Name));
            if (s.ValueHint != null) head.Append(' ').Append(s.ValueHint);
            foreach (var a in s.Aliases) head.Append(", ").Append(a);
            AppendWrapped(sb, head.ToString(), Wrap(Describe(s, Shown), UsageWidth - UsageColumn));
        }

        /// <summary>The flag's help sentence followed by its choices, range,
        /// default, implications, needs and fractal filter — the text shown in
        /// --help and as the Command panel's tooltip.</summary>
        public static string Describe(BatchFlagSpec s) => Describe(s, n => n);

        private static string Describe(BatchFlagSpec s, Func<string, string> shown)
        {
            var text = new StringBuilder(s.Help.TrimEnd());
            if (s.Kind == BatchFlagKind.Choice && s.Choices.Length > 0)
                text.Append(" One of: ").Append(string.Join("|", s.Choices)).Append('.');
            if (s.Min.HasValue || s.Max.HasValue)
                text.Append(" Range ").Append(RangeText(s)).Append('.');
            if (s.Default != null && !LightDefaultVaries(s))
                text.Append(" Default ").Append(s.Default).Append('.');
            if (s.Implies.Length > 0)
                text.Append(" Implies ").Append(string.Join(", ", s.Implies.Select(shown))).Append('.');
            if (s.Requires.Length > 0)
                text.Append(" Needs ").Append(string.Join(", ", s.Requires.Select(shown))).Append('.');
            if (s.RequiresChoice is { } rc)
                text.Append(" Needs ").Append(shown(rc.Flag)).Append(' ').Append(string.Join("|", rc.Values)).Append('.');
            if (s.Fractals.Length > 0)
                text.Append(" For --fractal ").Append(string.Join("|", s.Fractals)).Append('.');
            if (s.Example != null)
                text.Append(" Example: ").Append(s.Name).Append(' ').Append(s.Example).Append('.');
            return text.ToString();
        }

        private static void AppendWrapped(StringBuilder sb, string h, List<string> lines)
        {
            if (h.Length >= UsageColumn - 1)
            {
                sb.AppendLine(h);
                foreach (var l in lines) sb.Append(' ', UsageColumn).AppendLine(l);
            }
            else
            {
                for (int i = 0; i < lines.Count; i++)
                    sb.Append(i == 0 ? h.PadRight(UsageColumn) : new string(' ', UsageColumn)).AppendLine(lines[i]);
            }
        }

        // A --lightN-* default that differs between the three slots (e.g. the key
        // light is on, fill / rim are off) is not shown on the shared usage line.
        private static bool LightDefaultVaries(BatchFlagSpec s)
        {
            if (s.LightNumber == 0) return false;
            string field = s.Name.Substring(s.Name.IndexOf('-', 2) + 1);
            return Enumerable.Range(1, 3)
                .Select(n => Find(BatchFlags.LightFlag(n, field))?.Default)
                .Distinct().Count() > 1;
        }

        /// <summary>The flag's range as shown in --help ("0..1", "> 0", ...).</summary>
        public static string RangeText(BatchFlagSpec s)
        {
            string lo = s.Min.HasValue ? s.Min.Value.ToString(CultureInfo.InvariantCulture) : "";
            string hi = s.Max.HasValue ? s.Max.Value.ToString(CultureInfo.InvariantCulture) : "";
            if (s.Min.HasValue && !s.Max.HasValue) return (s.MinExclusive ? "> " : ">= ") + lo;
            if (!s.Min.HasValue) return "<= " + hi;
            return (s.MinExclusive ? "(" + lo + ", " + hi + "]" : lo + ".." + hi);
        }

        private static List<string> Wrap(string text, int width)
        {
            var lines = new List<string>();
            var line = new StringBuilder();
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                // Long '|'-joined choice lists break at the separators.
                foreach (var piece in SplitLong(word, width))
                {
                    if (line.Length > 0 && line.Length + 1 + piece.Length > width)
                    {
                        lines.Add(line.ToString());
                        line.Clear();
                    }
                    if (line.Length > 0 && !line.ToString().EndsWith("|", StringComparison.Ordinal)) line.Append(' ');
                    line.Append(piece);
                }
            }
            if (line.Length > 0) lines.Add(line.ToString());
            return lines;
        }

        private static IEnumerable<string> SplitLong(string word, int width)
        {
            if (word.Length <= width || word.IndexOf('|') < 0) { yield return word; yield break; }
            var parts = word.Split('|');
            for (int i = 0; i < parts.Length; i++)
                yield return i < parts.Length - 1 ? parts[i] + "|" : parts[i];
        }

        // ── Catalog ───────────────────────────────────────────────────────────

        private const BatchModes FR = BatchModes.FractalRender;
        private static readonly string[] ReliefOn = { BatchFlags.Relief };
        // #1409 — the bevel knobs need a QR and only act with --qr-style bevel.
        private static readonly string[] QrNeeds = { BatchFlags.QrPayload };
        private static readonly BatchChoiceRequirement BevelStyle = new(BatchFlags.QrStyle, new[] { "bevel" });
        private static readonly string[] QrReliefNeeds = { BatchFlags.QrRelief };
        private static readonly string[] QrMeshNeeds = { BatchFlags.QrMesh };
        private static readonly string[] RaymarchOn = { BatchFlags.ReliefRaymarch, BatchFlags.Relief };

        private static BatchFlagSpec Sw(string name, BatchFlagGroup g, BatchModes m, string help)
            => new() { Name = name, Kind = BatchFlagKind.Switch, Group = g, Modes = m, Help = help };

        private static BatchFlagSpec Int(string name, BatchFlagGroup g, BatchModes m, string help,
            double? min = null, double? max = null, bool enforced = false, string? def = null)
            => new() { Name = name, Kind = BatchFlagKind.Int, Group = g, Modes = m, Help = help, ValueHint = "N",
                       Min = min, Max = max, RangeEnforced = enforced, Default = def };

        private static BatchFlagSpec Dbl(string name, BatchFlagGroup g, BatchModes m, string help,
            double? min = null, double? max = null, bool enforced = false, string? def = null)
            => new() { Name = name, Kind = BatchFlagKind.Double, Group = g, Modes = m, Help = help, ValueHint = "F",
                       Min = min, Max = max, RangeEnforced = enforced, Default = def };

        private static BatchFlagSpec Txt(string name, BatchFlagGroup g, BatchModes m, string help,
            BatchFlagSource src = BatchFlagSource.None, string hint = "NAME", string? def = null)
            => new() { Name = name, Kind = BatchFlagKind.Text, Group = g, Modes = m, Help = help, ValueHint = hint,
                       Source = src, Default = def };

        private static BatchFlagSpec Pick(string name, BatchFlagGroup g, BatchModes m, string help,
            string[] choices, string? def = null, string hint = "NAME")
            => new() { Name = name, Kind = BatchFlagKind.Choice, Group = g, Modes = m, Help = help, ValueHint = hint,
                       Choices = choices, Default = def };

        private static BatchFlagSpec Col(string name, BatchFlagGroup g, BatchModes m, string help, string? def = null)
            => new() { Name = name, Kind = BatchFlagKind.Color, Group = g, Modes = m, Help = help, ValueHint = "\"#RRGGBB\"",
                       Default = def };

        private static BatchFlagSpec PathFlag(string name, BatchFlagGroup g, BatchModes m, string help, string hint = "PATH")
            => new() { Name = name, Kind = BatchFlagKind.Path, Group = g, Modes = m, Help = help, ValueHint = hint };

        private static IReadOnlyList<BatchFlagSpec> Build()
        {
            const BatchFlagGroup Mode = BatchFlagGroup.Mode, Source = BatchFlagGroup.Source, Output = BatchFlagGroup.Output,
                Video = BatchFlagGroup.Video, Slideshow = BatchFlagGroup.Slideshow,
                PostFx = BatchFlagGroup.PostFx, Exr = BatchFlagGroup.Exr, Qr = BatchFlagGroup.Qr, Fp = BatchFlagGroup.FractalParams,
                Warp = BatchFlagGroup.DomainWarp, Relief = BatchFlagGroup.Relief, Cam = BatchFlagGroup.ReliefCamera,
                Froxel = BatchFlagGroup.Froxel, Glass = BatchFlagGroup.Glass, Denoise = BatchFlagGroup.Denoise,
                Relight = BatchFlagGroup.Relight, Vol = BatchFlagGroup.Volumetric, Iso = BatchFlagGroup.Isolate,
                Remote = BatchFlagGroup.Remote, Misc = BatchFlagGroup.Misc, Stereo = BatchFlagGroup.Stereo;
            const BatchModes ImgVid = BatchModes.Image | BatchModes.Video;
            const BatchModes Sized = BatchModes.Image | BatchModes.Encoded;
            string[] modeExclusive = { BatchFlags.Slideshow, BatchFlags.Scene, BatchFlags.RegradeExr, BatchFlags.RelightFrom };
            string[] Others(string self) => modeExclusive.Where(f => f != self).ToArray();

            var list = new List<BatchFlagSpec>
            {
                // ── Mode ──
                Pick(BatchFlags.Mode, Mode, BatchModes.Image | BatchModes.Encoded,
                    "Batch mode. --slideshow, --scene, --regrade-exr and --relight-from select their own mode.",
                    new[] { "image", "video", "slideshow", "scene" }, "image", "MODE") with { Aliases = new[] { "-m" } },
                Txt(BatchFlags.Slideshow, Mode, BatchModes.Slideshow,
                    "Render a saved SlideshowConfig preset (region/theme/timing) to video.", BatchFlagSource.SlideshowConfig)
                    with { SelectsMode = BatchMode.Slideshow, ConflictsWith = Others(BatchFlags.Slideshow) },
                Txt(BatchFlags.Scene, Mode, BatchModes.Scene,
                    "Render a saved scene (scenes.json) offline, with its shot-attached animations.", BatchFlagSource.Scene)
                    with { SelectsMode = BatchMode.Scene, ConflictsWith = Others(BatchFlags.Scene) },
                PathFlag(BatchFlags.RegradeExr, Mode, BatchModes.Regrade,
                    "Regrade a scene-linear OpenEXR without re-rendering: apply --view-transform + --exposure, write --out.",
                    "IN.exr") with { SelectsMode = BatchMode.Regrade, PathIsInput = true, ConflictsWith = Others(BatchFlags.RegradeExr) },
                PathFlag(BatchFlags.RelightFrom, Mode, BatchModes.Relight,
                    "Relight a saved --aov-exr export of a --relief-raymarch render under the --relight-* gains, write --out.",
                    "IN.exr") with { SelectsMode = BatchMode.Relight, PathIsInput = true, ConflictsWith = Others(BatchFlags.RelightFrom) },

                // ── Source ──
                Txt(BatchFlags.Region, Source, ImgVid, "Load a saved built-in or user region by name.", BatchFlagSource.Region)
                    with { Aliases = new[] { "-r" }, ConflictsWith = new[] { BatchFlags.Kfr, BatchFlags.FragImport } },
                Txt(BatchFlags.Equation, Source, ImgVid,
                    "UserEquation / Sandbox / UserBulb: load the saved equation of that name (a User Equation's escape radius, z0 seed, bailout and interior colouring come with it; a User Bulb's chain and saved settings, #2316).",
                    BatchFlagSource.Equation)
                    with { ConflictsWith = new[] { BatchFlags.EquationSource, BatchFlags.Kfr } },
                Txt(BatchFlags.EquationSource, Source, ImgVid,
                    "UserEquation / Sandbox / UserBulb: the equation text itself, for an unsaved equation. Write newlines as \\n and a backslash as \\\\.",
                    hint: "TEXT")
                    with { ConflictsWith = new[] { BatchFlags.Equation, BatchFlags.Kfr } },
                Pick(BatchFlags.Fractal, Source, ImgVid, "Fractal type.", Enum.GetNames<FractalType>(), "Mandelbrot", "TYPE")
                    with { Aliases = new[] { "-f" }, Source = BatchFlagSource.FractalType },
                Dbl(BatchFlags.X, Source, ImgVid,
                    "Centre real coordinate (with --y and --zoom). A deep centre takes octuple-double limbs "
                    + "Hi|Lo|... (up to 8; quote it for the shell), or a decimal of any length: past "
                    + "octuple-double's digits it is the exact centre (as the Command builder emits past 1e100)."),
                Dbl(BatchFlags.Y, Source, ImgVid, "Centre imaginary coordinate (a number, Hi|Lo|... limbs or a long decimal, as --x)."),
                Dbl(BatchFlags.Zoom, Source, ImgVid,
                    "Zoom. Past 1e100 the view renders in the Unbounded tier; past double's range write it as 1e500.")
                    with { Aliases = new[] { "--z" } },
                Int(BatchFlags.Iter, Source, ImgVid, "Override the iteration count. Without it a Mandelbrot still is raised when it comes out wholly black at its count (#1267), or partly black at the default count (no region count, #1426).", min: 1)
                    with { Aliases = new[] { "--i", "--iterations" } },
                // #1615 — Kalles Fraktaler location (format: Karl Runmo / Claude Heiland-Allen, KF 2+).
                PathFlag(BatchFlags.Kfr, Source, ImgVid,
                    "Take the formula, centre, zoom, turn and iterations from a Kalles Fraktaler location (.kfr). "
                    + "It sets the fractal type and its parameters; a formula that is not one of FF's types becomes a User Equation. "
                    + "A formula FF cannot draw, and a stretched view, are refused by name. "
                    + "The zoom converts for the output size (KF spans the height with 4/zoom, FF the longer side with 3.5/zoom); "
                    + "--x / --y / --zoom / --iter / --view-turn / --param override.",
                    "IN.kfr") with { PathIsInput = true, ConflictsWith = new[] { BatchFlags.Region, BatchFlags.Equation, BatchFlags.EquationSource, BatchFlags.FragImport } },
                // #2230 — Fragmentarium script (format: Mikael Hvidtfeldt Christensen / Syntopia).
                PathFlag(BatchFlags.FragImport, Source, ImgVid,
                    "Take the controls and a preset of a Fragmentarium script (.frag, --fractal UserBulb only): its sliders become the "
                    + "User Bulb's parameters, its camera, light and quality FF's. Its distance function becomes the equation, unless you give one with --equation or "
                    + "--equation-source. The log lists what was applied and what FF has no setting for; --param and the lighting flags override.",
                    "IN.frag") with { PathIsInput = true, ConflictsWith = new[] { BatchFlags.Region, BatchFlags.Kfr } },
                Txt(BatchFlags.FragPreset, Source, ImgVid,
                    "With --frag-import: the script's preset to use. Without it, the preset whose name starts with Default, else the first.",
                    hint: "NAME") with { Requires = new[] { BatchFlags.FragImport } },
                Txt(BatchFlags.Explore, Source, ImgVid,
                    "Auto-explore: beam-search from the start view (region, --x --y --zoom, or the family's home view) "
                    + "for a detail-rich view and render that. Keys: seed, depth (levels), beam, grid, jitter, start "
                    + "(first-level jitter), step (zoom per level), probe (px), minscore, and the interest weights wb / we / wd "
                    + "(boundary / entropy / dimension, 0..1) and dc (preferred dimension, 1..2). Same seed, same view.",
                    hint: "SPEC") with { Example = "seed=1,depth=6,beam=3", ConflictsWith = new[] { BatchFlags.QrSearch } },
                PathFlag(BatchFlags.ExploreRegions, Source, ImgVid,
                    "With --explore: also write the finalist views as a regions JSON (Control Center > Regions > Import).",
                    "OUT.json") with { Requires = new[] { BatchFlags.Explore } },
                Txt(BatchFlags.Theme, Source, ImgVid, "Colour theme name: a built-in, or a saved Colour Theme Editor or ColorGen theme.", BatchFlagSource.Theme, def: BatchDefaults.ThemeName)
                    with { Aliases = new[] { "-t" } },
                Pick(BatchFlags.Quality, Source, ImgVid, "Quality preset.",
                    new[] { "Draft", "Standard", "High", "Ultra", "Extreme", "Unbounded" }, BatchDefaults.QualityName)
                    with { Aliases = new[] { "-q" }, Source = BatchFlagSource.Quality },

                // ── Output ──
                PathFlag(BatchFlags.Out, Output, BatchModes.All,
                    "Output file (image, slideshow, scene) or folder (video). Required.") with { Aliases = new[] { "-o" } },
                Txt(BatchFlags.Name, Output, ImgVid, "Base filename (default derived from region/coords).")
                    with { Aliases = new[] { "-n" } },
                Int(BatchFlags.Width, Output, Sized, "Output width in pixels.", min: 16, enforced: true,
                    def: BatchDefaults.Width.ToString(CultureInfo.InvariantCulture)) with { Aliases = new[] { "-w" } },
                Int(BatchFlags.Height, Output, Sized, "Output height in pixels.", min: 16, enforced: true,
                    def: BatchDefaults.Height.ToString(CultureInfo.InvariantCulture)) with { Aliases = new[] { "-h" } },
                Sw(BatchFlags.NoWatermark, Output, FR,
                    "Turn the region/theme + program watermark OFF (it is on by default).")
                    with { Aliases = new[] { "--watermark" }, ConflictsWith = new[] { BatchFlags.WatermarkName } },
                // #2085 — the Poster form's watermark, framing and rotate.
                Txt(BatchFlags.WatermarkName, Output, BatchModes.Image,
                    "A saved custom watermark (Watermark Editor) in place of the default region/theme line; "
                    + "the program line stays. As the Poster form's Watermark choice.", BatchFlagSource.Watermark)
                    with { ConflictsWith = new[] { BatchFlags.NoWatermark } },
                Pick(BatchFlags.Fit, Output, BatchModes.Image,
                    "When the image's shape differs from the screen the view was framed on (--fit-frame): "
                    + "crop = your zoom as given, parts of the view may be cut; more = keep the whole view, "
                    + "extra fractal fills the rest; bars = exactly the view, bars in the out-of-bounds colour. "
                    + "The Poster form's Fill (crop) / Show more / Fit with bars (#610). No effect without --fit-frame.",
                    PosterFraming.FitTokens, "crop", "MODE"),
                new BatchFlagSpec
                {
                    Name = BatchFlags.FitFrame, Kind = BatchFlagKind.Vector, Arity = 2, Group = Output, Modes = BatchModes.Image,
                    ValueHint = "\"W,H\"", Example = "1920,1080",
                    Help = "The on-screen size in pixels the view (--x --y --zoom or --region) was framed on; "
                           + "--fit more / bars keep that framing.",
                    RequiresChoice = new BatchChoiceRequirement(BatchFlags.Fit, new[] { "more", "bars" }),
                },
                Sw(BatchFlags.Rotate, Output, BatchModes.Image,
                    "Turn the picture 90 degrees clockwise: render --height x --width and rotate it so the file is "
                    + "--width x --height with the view on its side (the Poster form's Turn the picture)."),
                Dbl(BatchFlags.ViewTurn, Output, BatchModes.Image,
                    "Turn the picture clockwise by this many degrees, as the live view's Turn (Control Center > Navigate) "
                    + "or a 2D camera track key: a flat 2D view renders a square canvas at the same pixel size and turns it "
                    + "into the frame. Ignored for 3D and Relief 3D; the 2D math overlay is not drawn on a turned picture.",
                    min: -360, max: 360, enforced: true) with { ValueHint = "DEG", Example = "30" },
                Int(BatchFlags.Dpi, Output, BatchModes.Image,
                    "Pixels per inch stamped into the image so a printer scales it to the poster's size "
                    + "(the Poster form's print quality, e.g. 300). Does not change the pixel size.",
                    min: 1, max: 9600, enforced: true),
                Pick(BatchFlags.Gpu, Output, BatchModes.FractalRender | BatchModes.Scene,
                    "Where the fractal is computed. auto = the GPU when there is one (shallow frames; deep zoom "
                    + "too with FF_GPU_PERTURB=1), as the live view; on = the GPU or an error exit; off = the CPU. "
                    + "off also keeps the physics families on the CPU (#2197), whose GPU otherwise follows the region's GPU render.",
                    new[] { "auto", "on", "off" }, "auto", "MODE"),
                // #1788 (#1665 S4)
                Pick(BatchFlags.GpuDeep, Output, BatchModes.FractalRender | BatchModes.Scene,
                    "GPU deep zoom (perturbation, past zoom 1e4), as the live view's Control Center toggle. "
                    + "auto = FF_GPU_PERTURB, else this device's measured deep route, else off; on / off = the toggle. "
                    + "The fp64 and two-float kernels (FF_GPU_PERTURB_PRECISION=double / fp32x2) agree with the CPU to its own accuracy. The one-float ones (=fp32) keep in / out, but on minibrot and "
                    + "spiral views up to ~13 % of pixels take another iteration count (#2017). "
                    + "Needs a GPU (not with --gpu off).",
                    new[] { "auto", "on", "off" }, "auto", "MODE"),
                Pick(BatchFlags.DeepRouteCalibration, Output, BatchModes.FractalRender | BatchModes.Scene,
                    "The per-device deep-zoom route calibration (#1665): auto = use what this device measured "
                    + "(LA crossover, LA SIMD, GPU deep zoom, GPU LA, fp64 / float-exp; never runs a pass); "
                    + "off = the fixed defaults; force = measure first (about 5-30 s) and store it.",
                    new[] { "auto", "off", "force" }, "auto", "MODE"),
                Pick(BatchFlags.AaSamples, Output, BatchModes.Image,
                    "Supersamples per pixel in place of the quality preset's (#2016): 1 = one sample per pixel "
                    + "(also no temporal AA), 4 / 9 / 16 = a 2x2 / 3x3 / 4x4 grid. Applies at any depth: past 1e100 "
                    + "batch renders in the Unbounded tier, whose default is 2x2. For comparing renderers at 1 spp.",
                    new[] { "1", "4", "9", "16" }, null, "N"),
                Sw(BatchFlags.NoTaa, Output, BatchModes.Image,
                    "Skip the quality preset's temporal anti-aliasing on a still (High / Ultra / Extreme: "
                    + "8 / 16 / 32 samples, as the live view settles): sub-pixel anti-aliasing only, faster."),
                new BatchFlagSpec
                {
                    Name = BatchFlags.MathOverlay, Kind = BatchFlagKind.Text, Group = Output, Modes = BatchModes.Image | BatchModes.Video,
                    ValueHint = "\"RE,IM[,STEPS]\"", Example = "-0.1226,0.7449",
                    Help = "Math overlay on a 2D still: the axes and the orbit of the pinned point under z^2 + c "
                           + "(Mandelbrot: the point is c, from z0 = 0; Julia: the point is z0, with the view's c), "
                           + "with the escape circle and a read-out. STEPS 1-10000, default 50. Other families get "
                           + "the axes only (#1554). A video draws it on every frame with that frame's view (#1746).",
                    ConflictsWith = new[] { BatchFlags.MathOverlay3D },
                },
                new BatchFlagSpec
                {
                    Name = BatchFlags.MathOverlay3D, Kind = BatchFlagKind.Text, Group = Output, Modes = BatchModes.Image | BatchModes.Video,
                    ValueHint = "\"X,Y,Z[,STEPS]\"", Example = "0.4,0.6,0.3",
                    Help = "Math overlay on a 3D still: the axes, the bailout sphere and the orbit of the pinned point "
                           + "(the fractal's own axes, y up) under the fractal's own step (Mandelbulb, Mandelbox, Kifs, "
                           + "quaternions with w dropped; other 3D types get the axes only). Parts behind or inside the "
                           + "fractal are dimmed and dashed. STEPS 1-10000, default 50. 3D fractal types only (#1735). "
                           + "A video draws it on every frame with that frame's camera, so --orbit circles the point (#1746).",
                    ConflictsWith = new[] { BatchFlags.MathOverlay },
                },
                // #1718 — Math Plane 3D mesh export.
                Txt(BatchFlags.MathPlane3DMesh, Output, BatchModes.Image,
                    "Math Plane 3D: also write the scene's visible surfaces (explicit, parametric, implicit), after the "
                    + "map at the current t, as a mesh: .glb / .gltf (Y up, surface colours) or .stl (Z up, geometry). "
                    + "Validated with the mesh checker; a scene without surfaces is an error.", hint: "PATH")
                    with { Example = "scene.glb" },
                Txt(BatchFlags.BasinStats, Output, BatchModes.Image,
                    "Types with outcomes (Newton roots, gates, exits, fates): also measure the view's basin boundaries and write "
                    + "basin entropy, uncertainty exponent, boundary dimension and box-count dimension as .json, with the size, "
                    + "iterations and pixel range they were taken over. Physics types add the Lyapunov exponents and drifts "
                    + "of the launch at the centre of the view. Renders one extra pass.", hint: "PATH")
                    with { Example = "basins.json" },
                // #2265 — the trust overlay.
                Pick(BatchFlags.TrustOverlay, Output, BatchModes.Image,
                    "Mark the pixels the render cannot vouch for on the picture: desaturate = grey, hatch = diagonal lines, "
                    + "marker = a flat colour. A doubt about the whole frame greys or hatches all of it. Drawn after the grade "
                    + "and before the watermark; not on 3D views, Relief 3D or --aov-exr.",
                    new[] { "desaturate", "hatch", "marker" }, hint: "STYLE"),
                Txt(BatchFlags.TrustDoubts, Output, BatchModes.Image,
                    "Which doubts --trust-overlay and --trust-mask look for, a comma list: undecided (no outcome at the time limit), "
                    + "stopped (out of steps, collapsed step, not a number), drift (the conserved quantity moved too far), cap "
                    + "(every iteration used), frame (past the centre's detail limit).", hint: "LIST", def: "all")
                    with { Example = "stopped,drift" },
                Dbl(BatchFlags.TrustDrift, Output, BatchModes.Image,
                    "Relative drift of the conserved quantity above which --trust-overlay and --trust-mask mark a pixel. "
                    + "0 = automatic: 1000 times the integrator's tolerance, as the Drift badge.", min: 0, enforced: true, def: "0"),
                Txt(BatchFlags.TrustColor, Output, BatchModes.Image,
                    "Colour of the hatch and marker styles.", hint: "RRGGBB", def: "FFCC00") with { Example = "0072B2" },
                Txt(BatchFlags.TrustMask, Output, BatchModes.Image,
                    "Also write the doubtful pixels as a .png of the picture's size: white = marked, black = not. Works with or "
                    + "without --trust-overlay.", hint: "PATH")
                    with { Example = "mask.png" },
                // #2235 — the run report and the convergence check.
                Txt(BatchFlags.RunReport, Output, BatchModes.Image,
                    "A .json file on how the picture was made: method, tolerance, device and precision, launches without an outcome "
                    + "and why, and how far the conserved quantities moved. Types that integrate trajectories write NAME.report.json "
                    + "beside the picture without being asked. on = also for other types, off = none, PATH = this file instead.",
                    hint: "on|off|PATH", def: "beside the picture for trajectory types")
                    with { Example = "off" },
                Txt(BatchFlags.ConvergenceCheck, Output, BatchModes.Image,
                    "Types that integrate trajectories: trace launches again at a tighter tolerance and with a second method, print how "
                    + "many change their outcome and whether they lie on a boundary, and add it to the run report. full = every "
                    + "launch (it takes several times the picture's own time), N = an even sample of about N launches.",
                    hint: "full|N")
                    with { Example = "2000" },

                // ── Video ──
                Dbl(BatchFlags.Seconds, Video, BatchModes.Sequence,
                    "Duration in seconds (slideshow: 0..7200, default 60).",
                    0.5, 600, enforced: true, def: "20") with { Aliases = new[] { "--secs" } },
                Int(BatchFlags.Fps, Video, BatchModes.Encoded, "Frames per second.", 1, 240, enforced: true, def: "30"),
                Dbl(BatchFlags.StartZoom, Video, BatchModes.Sequence,
                    "Starting zoom (0.5 = full set; 3D dolly picks its own wide zoom when omitted).",
                    def: "0.5"),   // #1860: no ceiling (the Unbounded tier, #1861)
                Sw(BatchFlags.Reverse, Video, BatchModes.Sequence, "Zoom out from the target back to the full view."),
                Pick(BatchFlags.VideoMotion, Video, BatchModes.Sequence,
                    "How the video moves. auto = per family (2D plane zoom, 3D dolly, Logistic/AcidWarp sweep, else kenburns; "
                    + "a Math Plane or Math Plane 3D scene with a script plays it). "
                    + "sweep on BilliardRays = the rays arrive one after another. "
                    + "loop = seamless Misiurewicz loop at --x/--y (needs --loop-multiplier; video mode). "
                    + "script = play the Math Plane or Math Plane 3D script, frame k at script time k / fps (--seconds defaults to the script's length). "
                    + "juliamorph = fly through the layers of the --region's saved Julia morph path (a slideshow plays only regions with one). "
                    + "A slideshow uses its preset's motion unless this is given.",
                    new[] { "auto", "zoom", "hold", "kenburns", "sweep", "loop", "script", "juliamorph" }, "auto", "MODE"),
                Txt(BatchFlags.LoopMultiplier, Video, BatchModes.Video,
                    "Loop multiplier λ of the Misiurewicz point as MAG,DEG (|λ| > 1, arg λ in degrees; "
                    + "Explore > Find > Snap to spiral reports it). One loop zooms x|λ|^n and turns -n*arg λ.",
                    hint: "MAG,DEG") with { Example = "5.656854,45",
                        RequiresChoice = new BatchChoiceRequirement(BatchFlags.VideoMotion, new[] { "loop" }) },
                Int(BatchFlags.LoopPeriod, Video, BatchModes.Video,
                    "Cycle period p of the Misiurewicz point: the palette turns back p iterations per cycle so colours loop too (0 = off).",
                    min: 0, def: "0") with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.VideoMotion, new[] { "loop" }) },
                Int(BatchFlags.LoopCycles, Video, BatchModes.Video,
                    "Cycles of λ per loop (default: enough to zoom at least x2).", 1, 256, enforced: true)
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.VideoMotion, new[] { "loop" }) },
                Dbl(BatchFlags.Orbit, Video, BatchModes.Sequence, "3D only: sweep the camera azimuth this many degrees.",
                    -3600, 3600, enforced: true, def: "0") with { ValueHint = "DEG" },
                Txt(BatchFlags.Animation, Video, BatchModes.Video,
                    "Play a saved animation across the video (every frame re-renders; use --video-motion hold for an animated still).",
                    BatchFlagSource.Animation),
                PathFlag(BatchFlags.Audio, Video, BatchModes.Sequence,
                    "Audio file that drives the region's audio bindings, an --audio-preset and every --audio-bind "
                    + "across the video, or each slideshow leg's region bindings with the music running across the show "
                    + "(#1688), read at each frame's time; muxed into the output (not a GIF). An uncompressed WAV is read "
                    + "directly; other formats, and the mux, need ffmpeg.", "FILE")
                    with { PathIsInput = true, Example = "music.wav" },
                Txt(BatchFlags.AudioBind, Video, BatchModes.Sequence,
                    "Drive a setting from --audio: PARAM=SIGNAL[,key=value…], keys min, max, gain, bias, curve, invert, "
                    + "mode (position|rate), edge (clamp|wrap|pingpong), attack, release. Replaces the region's binding for "
                    + "the same setting. Repeatable.", hint: "PARAM=SIGNAL")
                    with { Repeatable = true, Example = "DualOrbitWhichPath=BeatPulse,min=0,max=1,release=0.15",
                           Requires = new[] { BatchFlags.Audio } },
                Txt(BatchFlags.AudioPreset, Video, BatchModes.Sequence,
                    "Drive the bindings of an audio recipe preset (built-in or saved in the Recipes picker) from --audio, "
                    + "with any setting it needs (e.g. Acid Warp Morph). Lies over the region's bindings; --audio-bind "
                    + "lies over it. Bindings this fractal can't animate are skipped.", BatchFlagSource.AudioRecipe)
                    with { Example = "Spin with the music", Requires = new[] { BatchFlags.Audio } },
                Sw(BatchFlags.NoDrift, Video, BatchModes.Sequence,
                    "Julia/Phoenix/Glynn zooms: keep the constant fixed (default drifts it gently)."),
                Int(BatchFlags.VideoSeed, Video, BatchModes.Sequence, "Seed for Ken-Burns / drift paths.", def: "0"),
                Pick(BatchFlags.Lossless, Video, BatchModes.Video,
                    "Encode preset. none = built-in WMF H.264 MP4; h264 = lossless MP4; ffv1 = lossless MKV; h264hq = CRF 18 MP4 (ffmpeg).",
                    new[] { "none", "h264", "ffv1", "h264hq" }, "none", "TYPE") with { Aliases = new[] { "-l" } },
                Sw(BatchFlags.KeepFrames, Video, BatchModes.Encoded, "Keep the PNG frame folder after encoding.")
                    with { ConflictsWith = new[] { BatchFlags.NoKeepFrames } },
                Sw(BatchFlags.NoKeepFrames, Video, BatchModes.Encoded, "Delete the PNG frame folder after encoding.")
                    with { ConflictsWith = new[] { BatchFlags.KeepFrames } },
                Int(BatchFlags.MotionBlur, Video, BatchModes.Video | BatchModes.Scene,
                    "Accumulation motion-blur sub-frames per output frame (1 = off; cost is N x per frame).",
                    1, 64, enforced: true, def: "1") with { Aliases = new[] { "--subframes" }, RangeMode = BatchMode.Scene },
                Dbl(BatchFlags.Shutter, Video, BatchModes.Video | BatchModes.Scene,
                    "Open-shutter fraction of the frame interval (0.5 ~ 180 degrees).", 0, 1, enforced: true, def: "0.5")
                    with { MinExclusive = true, RangeMode = BatchMode.Scene },
                Sw(BatchFlags.SceneDebugOverlay, Video, BatchModes.Scene,
                    "Burn the scene debug overlay (scene clock, shot, camera key segment and pose) into every frame."),

                // ── Slideshow ──
                Pick(BatchFlags.Encode, Slideshow, BatchModes.Slideshow | BatchModes.Scene,
                    "Encode preset. h264hq = CRF 18 MP4; h264 = lossless MP4; ffv1 = lossless MKV (all ffmpeg); " +
                    "gif = looping animated GIF (built-in, no ffmpeg, no audio).",
                    new[] { "h264hq", "h264", "ffv1", "gif" }, "h264hq", "TYPE"),
                Sw(BatchFlags.MoreColors, Slideshow, BatchModes.Slideshow,
                    "Colour Focus cadence: 8 themes per region with a shorter dwell (image-type presets).")
                    with { Aliases = new[] { "--more-colours" } },

                // ── Post-FX ──
                Int(BatchFlags.Brightness, PostFx, FR, "Brightness (0 = none).", -100, 100, enforced: true, def: "0"),
                Int(BatchFlags.Contrast, PostFx, FR, "Contrast (0 = none).", -100, 100, enforced: true, def: "0"),
                Int(BatchFlags.Gamma, PostFx, FR, "Image gamma, as the live Gamma slider: 2^(value/100), after brightness and contrast (0 = none).",
                    -100, 100, enforced: true, def: "0"),
                Dbl(BatchFlags.Warp, PostFx, FR,
                    "How far the toolbar's Warp has moved the colours, in turns: a gradient theme turns its palette, "
                    + "other themes their hue. In a sequence, where it starts (0 = none).",
                    0, 1, enforced: true, def: "0"),
                Dbl(BatchFlags.WarpRate, PostFx, BatchModes.Sequence,
                    "Warp in a video, slideshow or scene: turns per second the colours move (the live Warp runs at 0.15; "
                    + "negative = backwards). Every frame is rendered, also in held and Ken-Burns shots.",
                    -5, 5, enforced: true, def: "0"),
                Int(BatchFlags.Adaptive, PostFx, FR, "Adaptive histogram-equalization strength (escape-time types).",
                    0, 100, enforced: true, def: "0") with { Aliases = new[] { "--histogram-eq" } },
                Int(BatchFlags.InteriorAlpha, PostFx, FR,
                    "Interior (in-set) opacity; below 255 the interior turns translucent over the theme background.",
                    0, 255, enforced: true, def: "255"),
                Col(BatchFlags.Flatten, PostFx, FR,
                    "Flatten see-through pixels over this colour, so the file is opaque. For themes with see-through colours, --interior-alpha below 255 and a transparent sky.", "none"),
                Pick(BatchFlags.ViewTransform, PostFx, FR | BatchModes.Regrade, "Output view transform / tonemap.",
                    new[] { "none", "reinhard", "aces", "agx", "filmic" }, "none") with { Aliases = new[] { "--tonemap" } },
                Dbl(BatchFlags.Exposure, PostFx, FR | BatchModes.Regrade, "Exposure in stops before the view transform.",
                    -16, 16, enforced: true, def: "0") with { ValueHint = "EV" },

                // ── EXR ──
                Sw(BatchFlags.AovExr, Exr, BatchModes.Image,
                    "Write a multi-layer AOV OpenEXR (beauty, normal, depth, AO, diffuse, specular, shadow, stepcount). Meaningful for 3D / relief raymarch.")
                    with { ConflictsWith = new[] { BatchFlags.QrPayload } },
                Sw(BatchFlags.ExrZip, Exr, BatchModes.Image | BatchModes.Regrade | BatchModes.Relight,
                    "ZIP-compress .exr output (smaller, lossless, not byte-stable)."),

                // ── Fractal QR code (#1305) ──
                Txt(BatchFlags.QrPayload, Qr, BatchModes.Image,
                    "Composite a scannable QR code of this text (UTF-8) into the image. The saved file is decoded "
                    + "afterwards (full size, small, blurred, JPEG); exit code 8 = saved but does not scan.",
                    hint: "TEXT") with { Example = "https://example.org", ConflictsWith = new[] { BatchFlags.AovExr } },
                Pick(BatchFlags.QrEcc, Qr, BatchModes.Image,
                    "QR error-correction level (share of damage tolerated: L 7%, M 15%, Q 25%, H 30%).",
                    new[] { "L", "M", "Q", "H" }, "H", "LEVEL") with { Requires = new[] { BatchFlags.QrPayload } },
                Pick(BatchFlags.QrStyle, Qr, BatchModes.Image,
                    "dots = only module centres forced; steer = whole modules recoloured into dark/light bands; "
                    + "halftone = 3x3 sub-modules, the fractal's own halftone around a centre cell; "
                    + "bevel = 3D-look raised blocks lit by the theme's 3D lights.",
                    new[] { "steer", "dots", "halftone", "bevel" }, "steer", "STYLE") with { Requires = new[] { BatchFlags.QrPayload } },
                Int(BatchFlags.QrModulePx, Qr, BatchModes.Image,
                    "Pixels per QR module (0 = largest that fits the short side with the 4-module quiet zone).",
                    0, QrCodeOptions.MaxModulePixels, enforced: true, def: "0") with { Requires = new[] { BatchFlags.QrPayload } },
                Dbl(BatchFlags.QrDot, Qr, BatchModes.Image,
                    "Forced centre square as a fraction of the module (dots; steer's strict core).",
                    QrCodeOptions.MinDotFraction, QrCodeOptions.MaxDotFraction, enforced: true,
                    def: QrCodeOptions.DefaultDotFraction.ToString(CultureInfo.InvariantCulture))
                    with { Requires = new[] { BatchFlags.QrPayload } },
                Sw(BatchFlags.QrInvert, Qr, BatchModes.Image,
                    "Light modules on a dark field (not every reader accepts inverted codes).")
                    with { Requires = new[] { BatchFlags.QrPayload } },
                Sw(BatchFlags.QrNoVerify, Qr, BatchModes.Image, "Skip decoding the saved file to check it scans.")
                    with { Requires = new[] { BatchFlags.QrPayload } },
                Int(BatchFlags.QrMask, Qr, BatchModes.Image,
                    "Preferred QR mask pattern (tried first; another is used only if it would not scan). --qr-search reports one.",
                    0, 7, enforced: true) with { Requires = new[] { BatchFlags.QrPayload } },
                Sw(BatchFlags.QrShape, Qr, BatchModes.Image,
                    "Shape the code toward the image (QArt): the data bits a reader never reads are chosen so the "
                    + "code's own modules follow the fractal. Lower --qr-ecc and a larger --qr-version shape more.")
                    with { Requires = new[] { BatchFlags.QrPayload } },
                Int(BatchFlags.QrVersion, Qr, BatchModes.Image,
                    "Smallest QR version (1..40). Above what the payload needs it buys free bits for --qr-shape "
                    + "and makes the modules smaller.", 1, 40, enforced: true, def: "1")
                    with { Requires = new[] { BatchFlags.QrPayload } },
                // #1409 — Bevel style.
                Dbl(BatchFlags.QrBevelHeight, Qr, BatchModes.Image,
                    "Bevel block height as a fraction of the module (taller = longer shadows, harder shading).",
                    QrCodeOptions.MinBevelHeight, QrCodeOptions.MaxBevelHeight, enforced: true,
                    def: QrCodeOptions.DefaultBevelHeight.ToString(CultureInfo.InvariantCulture))
                    with { Requires = QrNeeds, RequiresChoice = BevelStyle },
                Dbl(BatchFlags.QrBevelWidth, Qr, BatchModes.Image,
                    "Width of the bevel's sloped edge as a fraction of the module.",
                    QrCodeOptions.MinBevelWidth, QrCodeOptions.MaxBevelWidth, enforced: true,
                    def: QrCodeOptions.DefaultBevelWidth.ToString(CultureInfo.InvariantCulture))
                    with { Requires = QrNeeds, RequiresChoice = BevelStyle },
                Txt(BatchFlags.QrBevelLight, Qr, BatchModes.Image,
                    "Bevel light: theme = the active 3D theme's key/fill/rim lights (a light from the upper left when "
                    + "the theme has none), or AZ,EL in degrees (azimuth counter-clockwise from east, elevation 1..89).",
                    hint: "theme|AZ,EL") with { Example = "135,30", Requires = QrNeeds, RequiresChoice = BevelStyle },
                Dbl(BatchFlags.QrBevelSpecular, Qr, BatchModes.Image,
                    "Bevel specular highlight strength.", 0, 1, enforced: true,
                    def: QrCodeOptions.DefaultBevelSpecular.ToString(CultureInfo.InvariantCulture))
                    with { Requires = QrNeeds, RequiresChoice = BevelStyle },
                Dbl(BatchFlags.QrBevelShadow, Qr, BatchModes.Image,
                    "Darkness of the shadow the blocks cast on the floor.", 0, 1, enforced: true,
                    def: QrCodeOptions.DefaultBevelShadow.ToString(CultureInfo.InvariantCulture))
                    with { Requires = QrNeeds, RequiresChoice = BevelStyle },
                // #1410 — extrude into the Relief 3D raymarch.
                Sw(BatchFlags.QrRelief, Qr, BatchModes.Image,
                    "Build the QR code into the Relief 3D raymarch as raised blocks (camera tilt, cast shadows, AO and "
                    + "the lights act on it). Needs --relief-raymarch; without it the flat QR is used. Square output only.")
                    with { Requires = new[] { BatchFlags.QrPayload, BatchFlags.ReliefRaymarch } },
                Dbl(BatchFlags.QrReliefHeight, Qr, BatchModes.Image,
                    "Extruded block height in modules.", QrCodeOptions.MinReliefHeight, QrCodeOptions.MaxReliefHeight,
                    enforced: true, def: QrCodeOptions.DefaultReliefHeight.ToString(CultureInfo.InvariantCulture))
                    with { Requires = QrReliefNeeds },
                Dbl(BatchFlags.QrReliefTerrain, Qr, BatchModes.Image,
                    "Share of the fractal's own relief kept under the code (0 = flat plinth, 1 = full terrain).", 0, 1,
                    enforced: true, def: QrCodeOptions.DefaultReliefTerrain.ToString(CultureInfo.InvariantCulture))
                    with { Requires = QrReliefNeeds },
                Dbl(BatchFlags.QrReliefMinElevation, Qr, BatchModes.Image,
                    "Lowest camera elevation (degrees) while the code is extruded; a lower --relief-camera-elevation is "
                    + "raised to it, because a low camera lets blocks hide the modules behind them.",
                    QrCodeOptions.MinReliefElevation, 89, enforced: true,
                    def: QrCodeOptions.DefaultReliefMinElevation.ToString(CultureInfo.InvariantCulture))
                    with { Requires = QrReliefNeeds },
                // #1411 — 3D-printable QR tile.
                Txt(BatchFlags.QrMesh, Qr, BatchModes.Image,
                    "Also write the QR as a 3D-printable tile: .stl (geometry, Z up), .obj (vertex colour) or .3mf "
                    + "(colour, mm). Base plate + raised dark modules, in millimetres. Validated watertight and "
                    + "scan-checked top-down.", hint: "PATH") with { Example = "tile.stl", Requires = QrNeeds },
                Dbl(BatchFlags.QrMeshSize, Qr, BatchModes.Image, "QR tile side in mm (code + quiet zone).",
                    QrCodeOptions.MinMeshSizeMm, QrCodeOptions.MaxMeshSizeMm, enforced: true,
                    def: QrCodeOptions.DefaultMeshSizeMm.ToString(CultureInfo.InvariantCulture)) with { Requires = QrMeshNeeds },
                Dbl(BatchFlags.QrMeshBase, Qr, BatchModes.Image, "QR tile base plate thickness in mm.",
                    QrCodeOptions.MinMeshBaseMm, QrCodeOptions.MaxMeshBaseMm, enforced: true,
                    def: QrCodeOptions.DefaultMeshBaseMm.ToString(CultureInfo.InvariantCulture)) with { Requires = QrMeshNeeds },
                Dbl(BatchFlags.QrMeshHeight, Qr, BatchModes.Image, "How far dark modules stand above the base, in mm.",
                    QrCodeOptions.MinMeshHeightMm, QrCodeOptions.MaxMeshHeightMm, enforced: true,
                    def: QrCodeOptions.DefaultMeshHeightMm.ToString(CultureInfo.InvariantCulture)) with { Requires = QrMeshNeeds },
                Dbl(BatchFlags.QrMeshTerrain, Qr, BatchModes.Image,
                    "Terrain from the fractal's brightness under the code, in mm (0 = flat; a two-material print needs 0).",
                    0, QrCodeOptions.MaxMeshTerrainMm, enforced: true, def: "0") with { Requires = QrMeshNeeds },
                Txt(BatchFlags.QrSearch, Qr, BatchModes.Image,
                    "Search around the view (centre + zoom) and the 8 masks for the framing whose own light/dark "
                    + "pattern best matches the code, then render that. Keys: seed, tries (per level), levels, keep, "
                    + "zmin / zmax (zoom range as factors of the start zoom), probe (px/module). Same seed, same view.",
                    hint: "SPEC") with { Example = "seed=1,tries=24,levels=4",
                        Requires = new[] { BatchFlags.QrPayload }, ConflictsWith = new[] { BatchFlags.Explore } },

                // ── Fractal-specific ──
                Int(BatchFlags.MultibrotExp, Fp, FR, "Multibrot exponent.", def: "3")
                    with { Aliases = new[] { "--multibrot-power" }, Fractals = new[] { FractalType.Multibrot } },
                Dbl(BatchFlags.BulbPower, Fp, FR, "Mandelbulb power.", def: "8")
                    with { Fractals = new[] { FractalType.Mandelbulb } },
                Txt(BatchFlags.LSystemPreset, Fp, FR, "L-System preset name.", BatchFlagSource.LSystemPreset, def: "Hilbert")
                    with { Aliases = new[] { "--lsystem" }, Fractals = new[] { FractalType.LSystem } },
                Int(BatchFlags.LSystemDepth, Fp, FR, "L-System generation depth.", 0, 12, def: "5")
                    with { Fractals = new[] { FractalType.LSystem } },
                Dbl(BatchFlags.PlasmaRoughness, Fp, FR, "Plasma diamond-square roughness (0 smooth, 1 jagged).", 0, 1, def: "0.55")
                    with { Fractals = new[] { FractalType.Plasma } },
                Int(BatchFlags.PlasmaSeed, Fp, FR, "Plasma PRNG seed.", def: "12345")
                    with { Fractals = new[] { FractalType.Plasma } },
                Txt(BatchFlags.FlamePreset, Fp, FR, "Flame preset name.", BatchFlagSource.FlamePreset, def: "Sierpinski Variation")
                    with { Aliases = new[] { "--flame" }, Fractals = new[] { FractalType.Flame } },
                Int(BatchFlags.FlameIter, Fp, FR, "Flame chaos-game sample count.", min: 1, def: "8000000")
                    with { Fractals = new[] { FractalType.Flame } },
                Dbl(BatchFlags.FlameGamma, Fp, FR, "Flame tone-map gamma.", def: "2.2")
                    with { Fractals = new[] { FractalType.Flame } },
                Dbl(BatchFlags.FlameVibrancy, Fp, FR, "Flame highlight saturation.", 0, 1, def: "0.8")
                    with { Fractals = new[] { FractalType.Flame } },
                Int(BatchFlags.AcidPattern, Fp, FR, "Acid Warp static pattern index.",
                    0, FractalParameters.AcidWarpPatternCount - 1, enforced: true, def: "0")
                    with { Fractals = new[] { FractalType.AcidWarp } },
                Dbl(BatchFlags.AcidFrequency, Fp, FR, "Acid Warp pattern frequency.", def: "1")
                    with { Fractals = new[] { FractalType.AcidWarp } },
                Dbl(BatchFlags.AcidWarpStrength, Fp, FR, "Acid Warp spatial warp strength.", def: "0")
                    with { Fractals = new[] { FractalType.AcidWarp } },
                Int(BatchFlags.AcidSeed, Fp, FR, "Acid Warp PRNG seed.", def: "12345")
                    with { Fractals = new[] { FractalType.AcidWarp } },

                Txt(BatchFlags.Param, Fp, ImgVid,
                    "Set any per-family setting by its saved-region key: Julia constant (JuliaCRe / JuliaCIm), dual-orbit knobs, "
                    + "the 3D camera (Cam3DDistance / Cam3DTheta / Cam3DPhi, family from --fractal; each applies on its own, a "
                    + "missing one keeps the current value), and so on. Repeatable. "
                    + "Applied over --region, under the dedicated flags. An enum setting takes its name or its number "
                    + "(KifsFold=Dodecahedron or KifsFold=3). A text value can come from a file: KEY=@path "
                    + "(UTF-8; @@ for a literal @), the way to pass a Math Plane scene with quoted expressions from cmd "
                    + "or Windows PowerShell 5.1.", hint: "KEY=VALUE")
                    with { Repeatable = true, Example = "JuliaCRe=-0.8", Source = BatchFlagSource.ParamKey },

                // ── Domain warp ──
                Sw(BatchFlags.DomainWarp, Warp, FR, "Enable the domain-warp post-fx distortion."),
                Dbl(BatchFlags.DomainWarpStrength, Warp, FR, "Domain-warp strength.", def: "0")
                    with { Implies = new[] { BatchFlags.DomainWarp } },
                Dbl(BatchFlags.DomainWarpFrequency, Warp, FR, "Domain-warp frequency.", def: "1")
                    with { Implies = new[] { BatchFlags.DomainWarp } },

                // ── Relief ──
                Sw(BatchFlags.Relief, Relief, FR, "Enable the 2D heightfield relief post-pass (emboss by default)."),
                Sw(BatchFlags.ReliefRaymarch, Relief, FR, "Use the oblique raymarch path instead of emboss.")
                    with { Implies = ReliefOn, ConflictsWith = new[] { BatchFlags.ReliefAbsolute } },
                Dbl(BatchFlags.ReliefHeight, Relief, FR, "Height exaggeration.", 0, null, enforced: true, def: "1")
                    with { MinExclusive = true, Implies = ReliefOn },
                Dbl(BatchFlags.ReliefDetailGain, Relief, FR, "Raise filament structure vs the slab (1 = off).", 0, 8, enforced: true, def: "1")
                    with { Implies = ReliefOn },
                Int(BatchFlags.ReliefDetailRadius, Relief, FR, "Feature size in px for --relief-detail-gain (0 = auto).", 0, 256, enforced: true, def: "0")
                    with { Implies = ReliefOn },
                Pick(BatchFlags.ReliefHeightSource, Relief, FR,
                    "What the relief height is built from: smooth = iteration count; trap = orbit-trap distance (needs an orbit-trap theme); blend = a mix; distance = distance to the set (the set becomes a raised plateau, filaments ridges); primeterrace = terraces stepping up at each prime escape count, each tilted toward the set.",
                    new[] { "smooth", "trap", "blend", "distance", "primeterrace", "physical" }, def: "smooth", hint: "SOURCE")
                    with { Implies = ReliefOn },
                Dbl(BatchFlags.ReliefHeightBlend, Relief, FR, "Blend source: 0 = all smooth, 1 = all trap.", 0, 1, enforced: true, def: "0.5")
                    with { Implies = ReliefOn, RequiresChoice = new BatchChoiceRequirement(BatchFlags.ReliefHeightSource, new[] { "blend" }) },
                Dbl(BatchFlags.ReliefDistanceFalloff, Relief, FR, "Distance / primeterrace source: how far from the set (fraction of the view) the distance height or terrace ramp falls to about a third.", 0.002, 0.2, enforced: true, def: "0.02")
                    with { Implies = ReliefOn, RequiresChoice = new BatchChoiceRequirement(BatchFlags.ReliefHeightSource, new[] { "distance", "primeterrace" }) },
                Dbl(BatchFlags.ReliefTerraceRamp, Relief, FR, "Primeterrace source: ramp that tilts each tread toward the set, in terrace steps (0 = flat staircase).", 0, 8, enforced: true, def: "1")
                    with { Implies = ReliefOn, RequiresChoice = new BatchChoiceRequirement(BatchFlags.ReliefHeightSource, new[] { "primeterrace" }) },
                Pick(BatchFlags.ReliefPhysicalField, Relief, FR,   // #2282
                    "Physical source: potential = the (effective) potential the bodies move in; time = the time, orbits or Newton iterations to the outcome.",
                    new[] { "potential", "time" }, def: "potential", hint: "FIELD")
                    with { Implies = ReliefOn, RequiresChoice = new BatchChoiceRequirement(BatchFlags.ReliefHeightSource, new[] { "physical" }) },
                Txt(BatchFlags.ReliefPhysicalRange, Relief, FR,
                    "Physical source: the field values drawn at the ground and at full height, in the field's own units (default: the family's own limits, or the values in view).",
                    hint: "MIN,MAX") with { Example = "-3,-1.5", Implies = ReliefOn, RequiresChoice = new BatchChoiceRequirement(BatchFlags.ReliefHeightSource, new[] { "physical" }) },
                Sw(BatchFlags.ReliefPhysicalInvert, Relief, FR, "Physical source: turn the terrain upside down (wells become hills).")
                    with { Implies = ReliefOn, RequiresChoice = new BatchChoiceRequirement(BatchFlags.ReliefHeightSource, new[] { "physical" }) },
                Pick(BatchFlags.ReliefHeightCurve, Relief, FR,
                    "Tone curve on the relief height: log tames spikes most, sqrt less, linear not at all. Raymarch, and the physical source.",
                    new[] { "log", "sqrt", "linear" }, def: "log", hint: "CURVE")
                    with { Implies = ReliefOn },
                Dbl(BatchFlags.ReliefHeightGamma, Relief, FR, "Top-end height contrast, h^gamma (1 = off).", 0.05, 8, enforced: true, def: "1")
                    with { Implies = ReliefOn },
                Dbl(BatchFlags.ReliefStrength, Relief, FR, "Blend of relief vs flat colour.", 0, 1, enforced: true, def: "1")
                    with { Implies = ReliefOn },
                Dbl(BatchFlags.ReliefLightAzimuth, Relief, FR, "Light azimuth in degrees.", 0, 360, enforced: true, def: "135")
                    with { Implies = ReliefOn },
                Dbl(BatchFlags.ReliefLightElevation, Relief, FR, "Light elevation in degrees.", -90, 90, enforced: true, def: "30")
                    with { Implies = ReliefOn },
                Dbl(BatchFlags.ReliefShadow, Relief, FR, "Shadow strength.", 0, 1, enforced: true, def: "0.6")
                    with { Implies = ReliefOn },
                Sw(BatchFlags.ReliefAbsolute, Relief, FR, "Emboss absolute-height mode (emboss path only).")
                    with { Implies = ReliefOn, ConflictsWith = new[] { BatchFlags.ReliefRaymarch } },

                // ── Relief raymarch camera ──
                Dbl(BatchFlags.ReliefCameraAzimuth, Cam, FR, "Camera azimuth in degrees.", 0, 360, enforced: true, def: "0")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch } },
                Dbl(BatchFlags.ReliefCameraElevation, Cam, FR, "Camera elevation in degrees.", -90, 90, enforced: true, def: "45")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch } },
                Dbl(BatchFlags.ReliefCameraFov, Cam, FR, "Camera field of view in degrees.", 1, 179, enforced: true, def: "50")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch }, ConflictsWith = new[] { BatchFlags.ReliefCameraOrtho } },
                Dbl(BatchFlags.ReliefCameraZoom, Cam, FR, "Camera zoom (frame fill; the panel goes to 5, a dive up to 10000).", 0, null, enforced: true, def: "1")
                    with { MinExclusive = true, Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch } },
                new BatchFlagSpec
                {
                    Name = BatchFlags.ReliefCameraTarget, Kind = BatchFlagKind.Vector, Arity = 3, Group = Cam, Modes = FR,
                    ValueHint = "\"X,Y,Z\"", Example = "0.2,0,-0.1",
                    Help = "The point the camera orbits and looks at, from the terrain's centre: x across, y height, "
                           + "z depth (the terrain spans x ±aspect/2, z ±0.5). Default 0,0,0 (#2187).",
                    Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch },
                },
                Dbl(BatchFlags.ReliefCameraRoll, Cam, FR, "Camera roll about the view direction, degrees; positive turns the picture clockwise (#2187).", -360, 360, enforced: true, def: "0")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch } },
                Sw(BatchFlags.ReliefCameraOrtho, Cam, FR, "Orthographic camera (vs perspective).")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch },
                           ConflictsWith = new[] { BatchFlags.ReliefCameraFov, BatchFlags.DofAperture, BatchFlags.DofFocus } },
                Dbl(BatchFlags.ReliefFarDetail, Cam, FR, "Distant-filament detail; lower = more (slower). 1 = off.", 0.15, 1, enforced: true, def: "1")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch } },
                Pick(BatchFlags.ReliefHeightMode, Relief, FR,
                    "How height is normalised: peak = tallest cell in view (re-measured every frame); robust = a high percentile, so lone needles don't flatten the rest; fixed = the stored --relief-height-ref / --relief-height-baseline, so height holds across views.",
                    new[] { "peak", "robust", "fixed" }, def: "peak", hint: "MODE")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch } },
                Dbl(BatchFlags.ReliefHeightRef, Relief, FR, "Fixed mode: the height (tone-curve units, above the baseline) drawn at full relief height. Omit = measured per frame.", 0, null, enforced: true)
                    with { MinExclusive = true, Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch },
                           RequiresChoice = new BatchChoiceRequirement(BatchFlags.ReliefHeightMode, new[] { "fixed" }) },
                Dbl(BatchFlags.ReliefHeightBaseline, Relief, FR, "Fixed mode: the ground level (tone-curve units) subtracted from the height. Omit = measured per frame.", 0, null, enforced: true)
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch },
                           RequiresChoice = new BatchChoiceRequirement(BatchFlags.ReliefHeightMode, new[] { "fixed" }) },
                Sw(BatchFlags.ReliefTrueHeight, Cam, FR, "Trace the relief's real surface (experimental; the default draws the established shaded-plate look). Real iteration-count terrain is spiky.")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch } },
                Dbl(BatchFlags.ReliefTerrainSmoothing, Cam, FR, "Real height: smooth the terrain over this fraction of the view's short axis, so needle walls read as cliffs and mounds (0 = off).", 0, 0.05, enforced: true, def: "0.02")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefTrueHeight } },
                Sw(BatchFlags.ReliefNoCanonicalField, Cam, FR, "Real height: shape the terrain at the output size instead of on one fixed grid (the field floor), so the height varies a little with the output size (the #1035 behaviour).")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefTrueHeight } },
                Sw(BatchFlags.ReliefCpu, Cam, FR, "Trace the relief on the CPU even when the batch has a GPU device (the live view's Ctrl+Shift+G). By default the relief raymarch and froxel fog run on the GPU, as they do live; the two differ by about a level per pixel.")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch } },
                Pick(BatchFlags.ReliefDetailAnchor, Cam, FR,
                    "Where the hit tolerance is measured from: camera = grows with distance, so far filaments sink into the floor; uniform = measured at the nearest terrain and held, so far detail resolves like near detail (slower).",
                    new[] { "camera", "uniform" }, def: "camera", hint: "ANCHOR")
                    with { Implies = ReliefOn, Requires = new[] { BatchFlags.ReliefRaymarch } },
                Dbl(BatchFlags.CameraExposure, Cam, FR, "In-camera exposure in stops (separate from --exposure).", -16, 16, enforced: true, def: "0")
                    with { ValueHint = "EV", Implies = RaymarchOn },
                Dbl(BatchFlags.DofAperture, Cam, FR, "Depth-of-field lens radius (0 = pinhole; perspective camera only).", 0, 1, enforced: true, def: "0")
                    with { Implies = RaymarchOn, ConflictsWith = new[] { BatchFlags.ReliefCameraOrtho } },
                Dbl(BatchFlags.DofFocus, Cam, FR, "Depth-of-field focus distance in world units (0 = auto-focus the centre).", 0, null, enforced: true, def: "0")
                    with { Implies = RaymarchOn, Requires = new[] { BatchFlags.DofAperture }, ConflictsWith = new[] { BatchFlags.ReliefCameraOrtho } },
                Dbl(BatchFlags.ReliefMotionBlur, Cam, BatchModes.Sequence,
                    "Per-pixel vector motion blur strength from the motion AOV (0 = off).", 0, 4, enforced: true, def: "0")
                    with { Implies = RaymarchOn },
                Int(BatchFlags.ReliefMotionBlurSamples, Cam, BatchModes.Sequence,
                    "Vector motion-blur taps (turns the blur on at strength 1 if unset).", 2, 64, enforced: true, def: "8")
                    with { Implies = RaymarchOn },

                // ── Froxel ──
                Sw(BatchFlags.ReliefFroxel, Froxel, FR, "Froxel (frustum-voxel) volumetrics for the fog.")
                    with { Implies = RaymarchOn },
                Pick(BatchFlags.ReliefFroxelQuality, Froxel, FR, "Froxel resolution.",
                    Enum.GetNames<FroxelQuality>(), nameof(FroxelQuality.Balanced), "Q")
                    with { Implies = new[] { BatchFlags.ReliefFroxel, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },
                Sw(BatchFlags.ReliefFroxelTemporal, Froxel, BatchModes.Sequence, "Temporal reprojection: stable animated fog across frames.")
                    with { Implies = new[] { BatchFlags.ReliefFroxel, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },
                Dbl(BatchFlags.ReliefFroxelFeedback, Froxel, BatchModes.Sequence, "Temporal blend weight.", 0, 0.99, enforced: true, def: "0.9")
                    with { Implies = new[] { BatchFlags.ReliefFroxelTemporal, BatchFlags.ReliefFroxel, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },
                Sw(BatchFlags.ReliefFroxelReproject, Froxel, BatchModes.Sequence, "Sub-cell reprojection: keep animated fog anchored under camera motion.")
                    with { Implies = new[] { BatchFlags.ReliefFroxelTemporal, BatchFlags.ReliefFroxel, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },

                // ── Glass ──
                Sw(BatchFlags.Glass, Glass, FR, "Refractive glass at a sensible default (transmission 0.9 unless --transmission is given).")
                    with { Implies = RaymarchOn },
                Dbl(BatchFlags.Transmission, Glass, FR, "Transmission (0 = opaque).", 0, 1, enforced: true, def: "0")
                    with { Implies = new[] { BatchFlags.Glass, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },
                Dbl(BatchFlags.Ior, Glass, FR, "Index of refraction.", 1, 3, enforced: true, def: "1.5")
                    with { Implies = RaymarchOn, Requires = new[] { BatchFlags.Glass } },
                Dbl(BatchFlags.AbsorptionDist, Glass, FR, "Beer-Lambert reference distance for the tint.", 0, null, enforced: true, def: "1")
                    with { MinExclusive = true, Implies = RaymarchOn, Requires = new[] { BatchFlags.Glass } },
                Col(BatchFlags.AbsorptionColor, Glass, FR, "Glass tint.", "#FFFFFF")
                    with { Implies = RaymarchOn, Requires = new[] { BatchFlags.Glass } },
                Sw(BatchFlags.GlassInternalMarch, Glass, FR, "Full two-surface march (real thickness + exit refraction). Turns glass on.")
                    with { Implies = new[] { BatchFlags.Glass, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },
                Int(BatchFlags.GlassInternalBounces, Glass, FR, "Internal-reflection bounce budget.", 1, 6, enforced: true, def: "1")
                    with { Implies = new[] { BatchFlags.GlassInternalMarch, BatchFlags.Glass, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },

                // ── Denoise ──
                Int(BatchFlags.Denoise, Denoise, FR, "Guided A-Trous denoise passes (0 = off).", 0, 8, enforced: true, def: "0")
                    with { Implies = RaymarchOn },
                Sw(BatchFlags.Oidn, Denoise, FR,
                    "Denoise the finished 3D or relief-raymarch frame with Intel Open Image Denoise (replaces --denoise). Needs the OIDN runtime (install it from the app, or set FF_OIDN_DIR); without it the frame renders undenoised and a warning is printed."),
                Pick(BatchFlags.OidnQuality, Denoise, FR,
                    "OIDN speed against quality. Fast takes about half the time and can be slightly less accurate; Default is the library's own choice (the same as High). Turns --oidn on.",
                    Enum.GetNames<OidnQuality>(), nameof(OidnQuality.Default), "Q")
                    with { Implies = new[] { BatchFlags.Oidn } },
                Dbl(BatchFlags.DenoiseColorSigma, Denoise, FR, "Colour edge-stopping sigma.", 0, null, enforced: true, def: "0.1")
                    with { MinExclusive = true, Implies = RaymarchOn, Requires = new[] { BatchFlags.Denoise } },
                Dbl(BatchFlags.DenoiseNormalSigma, Denoise, FR, "Normal edge-stopping sigma.", 0, null, enforced: true, def: "0.3")
                    with { MinExclusive = true, Implies = RaymarchOn, Requires = new[] { BatchFlags.Denoise } },
                Dbl(BatchFlags.DenoiseDepthSigma, Denoise, FR, "Depth edge-stopping sigma.", 0, null, enforced: true, def: "0.2")
                    with { MinExclusive = true, Implies = RaymarchOn, Requires = new[] { BatchFlags.Denoise } },
                Sw(BatchFlags.DenoiseAdaptiveSs, Denoise, FR, "Drop anti-alias supersampling while denoise is on.")
                    with { Implies = RaymarchOn, Requires = new[] { BatchFlags.Denoise } },
                Sw(BatchFlags.DenoiseSimd, Denoise, FR, "Faster SIMD denoise path (float32; not byte-identical to the scalar path).")
                    with { Implies = RaymarchOn, Requires = new[] { BatchFlags.Denoise } },

                // ── Relight ──
                Sw(BatchFlags.Relight, Relight, FR, "Relight in post from the captured lighting passes.")
                    with { Implies = RaymarchOn },
                Dbl(BatchFlags.RelightDiffuse, Relight, FR | BatchModes.Relight, "Diffuse gain.", 0, 8, enforced: true, def: "1")
                    with { Implies = new[] { BatchFlags.Relight, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },
                Dbl(BatchFlags.RelightSpecular, Relight, FR | BatchModes.Relight, "Specular gain.", 0, 8, enforced: true, def: "1")
                    with { Implies = new[] { BatchFlags.Relight, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },
                Dbl(BatchFlags.RelightAo, Relight, FR | BatchModes.Relight, "AO strength.", 0, 4, enforced: true, def: "1")
                    with { Implies = new[] { BatchFlags.Relight, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },
                Dbl(BatchFlags.RelightAmbient, Relight, FR | BatchModes.Relight, "Flat ambient term.", 0, 4, enforced: true, def: "0")
                    with { Implies = new[] { BatchFlags.Relight, BatchFlags.ReliefRaymarch, BatchFlags.Relief } },

                // ── Volumetric ──
                Txt(BatchFlags.LightingPreset, Vol, FR,
                    "Apply a saved Lighting & FX preset (lights, fog, AO, shadows, materials, sky, lens, ...) before the individual lighting flags.",
                    BatchFlagSource.LightingPreset),
                Dbl(BatchFlags.FogDensity, Vol, FR, "Beer-Lambert fog density (0 = off).", 0, 10, enforced: true, def: "0"),
                Dbl(BatchFlags.FogHeightFalloff, Vol, FR, "Ground-hugging falloff (0 = uniform fog).", 0, 10, enforced: true, def: "0"),
                Int(BatchFlags.VolumeSteps, Vol, FR, "In-scatter step count (0 = exponential fog only; 16-48 typical).", 0, 256, enforced: true, def: "0"),
                Dbl(BatchFlags.VolumeAnisotropy, Vol, FR, "Henyey-Greenstein phase g (0 isotropic; > 0 forward god-rays).", -1, 1, enforced: true, def: "0"),
                Col(BatchFlags.FogColor, Vol, FR, "Fog medium tint.", "#FFFFFF"),
                Sw(BatchFlags.FogBackground, Vol, FR,
                    "Fog the background too (3D): empty space around the object gets the surface's fog instead of black. Needs --fog-density."),
                Dbl(BatchFlags.FogBackgroundDistance, Vol, FR,
                    "Depth the background is fogged over, world units (default 12). Turns --fog-background on.", 0.5, 100, enforced: true, def: "12")
                    with { Implies = new[] { BatchFlags.FogBackground } },
                Sw(BatchFlags.Froxel3D, Vol, FR,
                    "Froxel volumetrics on the 3D fractals: the fog fills a camera-frustum volume composited by depth, around the object too (replaces the per-surface fog). Needs --fog-density; CPU trace."),
                Pick(BatchFlags.Froxel3DQuality, Vol, FR, "3D froxel resolution.",
                    Enum.GetNames<FroxelQuality>(), nameof(FroxelQuality.Balanced), "Q")
                    with { Implies = new[] { BatchFlags.Froxel3D } },
                Int(BatchFlags.Froxel3DShadowSteps, Vol, FR,
                    "Shadow the 3D froxel fog by the fractal (light shafts): DE steps per froxel per light (0 = none; 16-32 typical; slow on UserBulb). Turns --froxel-3d on.",
                    0, 128, enforced: true, def: "0")
                    with { Implies = new[] { BatchFlags.Froxel3D } },
                Dbl(BatchFlags.VolumePaletteStrength, Vol, FR, "Cross-fade the fog toward the 3D theme gradient.", 0, 1, enforced: true, def: "0"),
                Int(BatchFlags.FogLightMask, Vol, FR, "Which lights colour the fog (bit n = light n+1). Surfaces stay lit either way.",
                    0, 7, enforced: true, def: "7"),

                // ── Isolate ──
                Sw(BatchFlags.ReliefIsolate, Iso, FR, "Isolate high-relief features (drop flat / low-detail areas).")
                    with { Implies = ReliefOn },
                Sw(BatchFlags.ReliefIsolateNoDetail, Iso, FR, "Turn OFF the default detail-based isolation.")
                    with { Implies = new[] { BatchFlags.ReliefIsolate, BatchFlags.Relief } },
                Dbl(BatchFlags.ReliefIsolateThreshold, Iso, FR, "Detail threshold.", 0, 1, enforced: true, def: "0.6")
                    with { Implies = new[] { BatchFlags.ReliefIsolate, BatchFlags.Relief } },
                Sw(BatchFlags.ReliefIsolateByColor, Iso, FR, "Also isolate by dropping the listed colours.")
                    with { Implies = new[] { BatchFlags.ReliefIsolate, BatchFlags.Relief } },
                Txt(BatchFlags.ReliefIsolateColors, Iso, FR, "Colours to drop, comma-separated hex.", hint: "CSV")
                    with { Implies = new[] { BatchFlags.ReliefIsolateByColor, BatchFlags.ReliefIsolate, BatchFlags.Relief } },
                Dbl(BatchFlags.ReliefIsolateTolerance, Iso, FR, "Colour match tolerance.", 0, 1, enforced: true, def: "0.12")
                    with { Implies = new[] { BatchFlags.ReliefIsolate, BatchFlags.Relief } },

                // ── Stereo (#1012) ──
                Pick(BatchFlags.Stereo, Stereo, ImgVid,
                    "Stereo output. fake = one render + depth-parallax warp; true = two eye renders (3D types; relief uses the warp); autostereogram = a single Magic-Eye image. Side-by-side doubles the width (full layout).",
                    new[] { "off", "fake", "true", "autostereogram" }, def: "off", hint: "MODE"),
                Dbl(BatchFlags.StereoEyeSep, Stereo, ImgVid, "Side-by-side eye separation (world units; a pair with none uses 0.06).", 0, 0.25, enforced: true, def: "0.06")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "fake", "true" }) },
                Dbl(BatchFlags.StereoConvergence, Stereo, ImgVid, "Zero-parallax shift (fraction of eye width). 0 = the scene floats in front of the screen; positive pushes it back.", -0.2, 0.2, enforced: true, def: "0")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "fake", "true" }) },
                Dbl(BatchFlags.StereoMaxDisparity, Stereo, ImgVid, "Depth-parallax comfort cap (fraction of width; 0 = off).", 0, 0.15, enforced: true, def: "0.03")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "fake" }) },
                Dbl(BatchFlags.StereoFov, Stereo, ImgVid, "Field of view the depth-parallax warp assumes (degrees).", 20, 120, enforced: true, def: "60")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "fake" }) },
                Pick(BatchFlags.StereoLayout, Stereo, ImgVid, "full = each eye full width (2W x H); half = each eye squeezed (W x H, anamorphic).",
                    new[] { "full", "half" }, def: "full", hint: "LAYOUT")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "fake", "true" }) },
                Sw(BatchFlags.StereoSwapEyes, Stereo, ImgVid, "Cross-view layout (right eye on the left) for free-viewing cross-eyed.")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "fake", "true" }) },
                Pick(BatchFlags.AutostereoPattern, Stereo, ImgVid, "dots = black/white random dots; theme = dots in the render's colours; texture = a strip of the render tiled.",
                    new[] { "dots", "theme", "texture" }, def: "dots", hint: "PATTERN")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "autostereogram" }) },
                Dbl(BatchFlags.AutostereoEyeSep, Stereo, ImgVid, "Autostereogram eye separation (fraction of the width; the background repeats every half of it).", 0.03, 0.4, enforced: true, def: "0.125")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "autostereogram" }) },
                Dbl(BatchFlags.AutostereoDepth, Stereo, ImgVid, "Autostereogram depth amount (more = deeper, harder to fuse).", 0.05, 0.75, enforced: true, def: "0.33")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "autostereogram" }) },
                Int(BatchFlags.AutostereoSmoothing, Stereo, ImgVid, "Depth smoothing radius (pixels; 0 = off).", 0, 32, enforced: true, def: "3")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "autostereogram" }) },
                Int(BatchFlags.AutostereoLevels, Stereo, ImgVid, "Depth levels (0 = continuous).", 0, 64, enforced: true, def: "6")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "autostereogram" }) },
                Sw(BatchFlags.AutostereoCrossEyed, Stereo, ImgVid, "Encode for cross-eyed viewing (default: wall-eyed).")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "autostereogram" }) },
                Sw(BatchFlags.AutostereoNoGuideDots, Stereo, ImgVid, "Leave out the two convergence guide dots.")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "autostereogram" }) },
                Int(BatchFlags.AutostereoSeed, Stereo, ImgVid, "Random-dot seed (same seed + view = same image).", 0, null, enforced: true, def: "1")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "autostereogram" }) },
                Dbl(BatchFlags.AutostereoTemporal, Stereo, BatchModes.Video, "Video: how much of the previous frames' depth each frame keeps (0 = none; 0.5 halves the shimmer).", 0, 0.9, enforced: true, def: "0.5")
                    with { RequiresChoice = new BatchChoiceRequirement(BatchFlags.Stereo, new[] { "autostereogram" }) },

                // ── Remote ──
                Sw(BatchFlags.Remote, Remote, BatchModes.Remote,
                    "Render on another computer: send this batch to a Fracturing Fog server (--mode image or video). "
                    + "A flag the server cannot do stops the command.")
                    with { Requires = new[] { BatchFlags.Connection } },
                Txt(BatchFlags.Connection, Remote, BatchModes.Remote, "Saved connection name (Control Center > Remote).", BatchFlagSource.RemoteConnection)
                    with { Requires = new[] { BatchFlags.Remote } },
                Txt(BatchFlags.Render, Remote, BatchModes.Remote, "A saved render preset is the whole request; the other render flags are not read.", BatchFlagSource.RemotePreset)
                    with { Requires = new[] { BatchFlags.Remote } },
                Int(BatchFlags.MaxMinutes, Remote, BatchModes.Remote,
                    "The longest time to ask the server for. The server's own limit still holds unless it lets a request go past it.",
                    min: 1, enforced: true) with { Requires = new[] { BatchFlags.Remote } },

                // ── Misc ──
                Txt(BatchFlags.EnvRecipe, Misc, BatchModes.AllLocal,
                    "Apply a named environment recipe (a set of FF_* switches, built-in or saved in Control Center > Environment) to the run; every switch it doesn't name stays at its default unless set in the shell, which wins. The log names the switches applied.",
                    BatchFlagSource.EnvRecipe),
                Sw(BatchFlags.Verbose, Misc, BatchModes.All, "Print extra diagnostics, including where the run's time went (start-up, stores, render, encode).") with { Aliases = new[] { "-v" } },
                Sw(BatchFlags.Help, Misc, BatchModes.None, "Print this reference.") with { Aliases = new[] { "-?" } },
            };

            for (int n = 1; n <= 3; n++) list.AddRange(LightSpecs(n));
            // Keep presentation order grouped (lights were appended last).
            return list.OrderBy(s => (int)s.Group).ThenBy(s => list.IndexOf(s)).Select(ForServer).ToList();
        }

        // #2506 — what a server can do. A remote request is an inline region (the view, the family's
        // parameters, Relief 3D, Lighting & FX), a theme, a size and the video fields: a flag that ends up in
        // one of those can be sent. RemoteRequestTests sends every flag and checks this table against what a
        // server reads back, so a flag added to one of the groups below is caught when it does not arrive.
        private static readonly HashSet<BatchFlagGroup> s_serverGroups = new()
        {
            BatchFlagGroup.FractalParams, BatchFlagGroup.DomainWarp, BatchFlagGroup.Relief, BatchFlagGroup.ReliefCamera,
            BatchFlagGroup.Froxel, BatchFlagGroup.Glass, BatchFlagGroup.Denoise, BatchFlagGroup.Relight,
            BatchFlagGroup.Volumetric, BatchFlagGroup.Isolate, BatchFlagGroup.Lights, BatchFlagGroup.Stereo,
        };
        private static readonly HashSet<string> s_serverFlags = new()
        {
            BatchFlags.Mode, BatchFlags.Region, BatchFlags.Fractal, BatchFlags.X, BatchFlags.Y, BatchFlags.Zoom,
            BatchFlags.Iter, BatchFlags.Kfr, BatchFlags.Theme, BatchFlags.Quality,
            BatchFlags.Name, BatchFlags.Width, BatchFlags.Height, BatchFlags.WatermarkName, BatchFlags.Rotate, BatchFlags.Dpi,
            BatchFlags.Seconds, BatchFlags.Fps, BatchFlags.StartZoom, BatchFlags.Reverse, BatchFlags.Lossless,
        };
        // In those groups, but not part of a region: the flame's iteration count and the Acid Warp seed are not
        // saved with one, and where the raymarch runs is the server's choice.
        private static readonly HashSet<string> s_notInARegion = new()
        {
            BatchFlags.FlameIter, BatchFlags.AcidSeed, BatchFlags.ReliefCpu,
        };
        // The server's video frames are the calculator's: the passes of a finished still are not run on them.
        private static readonly HashSet<BatchFlagGroup> s_serverStillGroups = new()
        {
            BatchFlagGroup.Relief, BatchFlagGroup.ReliefCamera, BatchFlagGroup.Froxel, BatchFlagGroup.Glass,
            BatchFlagGroup.Denoise, BatchFlagGroup.Relight, BatchFlagGroup.Isolate, BatchFlagGroup.Stereo,
        };

        private static BatchFlagSpec ForServer(BatchFlagSpec s)
        {
            bool sent = s_serverFlags.Contains(s.Name)
                        || (s_serverGroups.Contains(s.Group) && (s.Modes & BatchModes.Image) != 0 && !s_notInARegion.Contains(s.Name));
            return sent ? s with { Modes = s.Modes | BatchModes.Remote, RemoteStillOnly = s_serverStillGroups.Contains(s.Group) } : s;
        }

        private static IEnumerable<BatchFlagSpec> LightSpecs(int n)
        {
            const BatchFlagGroup L = BatchFlagGroup.Lights;
            string F(string field) => BatchFlags.LightFlag(n, field);
            yield return Pick(F(BatchFlags.LightFieldType), L, FR,
                "Light type. point/spot add distance falloff and imply --relief-raymarch.",
                new[] { "directional", "point", "spot" }, "directional", "T")
                with
                {
                    LightNumber = n,
                    ChoiceImplies = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["point"] = RaymarchOn,
                        ["spot"]  = RaymarchOn,
                    },
                };
            yield return Dbl(F(BatchFlags.LightFieldIntensity), L, FR, "Brightness (0 = off; light 1 defaults to 1, lights 2-3 to 0).", 0, 4, enforced: true,
                def: n == 1 ? "1" : "0") with { LightNumber = n };
            yield return new BatchFlagSpec
            {
                Name = F(BatchFlags.LightFieldDir), Kind = BatchFlagKind.Vector, Arity = 2, Group = L, Modes = FR, LightNumber = n,
                ValueHint = "\"theta,phi\"", Help = "Aim in radians (directional aim / spot cone axis).",
            };
            yield return new BatchFlagSpec
            {
                Name = F(BatchFlags.LightFieldPos), Kind = BatchFlagKind.Vector, Arity = 3, Group = L, Modes = FR, LightNumber = n,
                ValueHint = "\"x,y,z\"", Help = "World position (point / spot).", Implies = RaymarchOn,
                RequiresChoice = new BatchChoiceRequirement(F(BatchFlags.LightFieldType), new[] { "point", "spot" }),
            };
            yield return Dbl(F(BatchFlags.LightFieldRange), L, FR, "Soft cutoff distance (0 = pure inverse-square).",
                0, 100, enforced: true, def: "0")
                with
                {
                    LightNumber = n, Implies = RaymarchOn,
                    RequiresChoice = new BatchChoiceRequirement(F(BatchFlags.LightFieldType), new[] { "point", "spot" }),
                };
            yield return new BatchFlagSpec
            {
                Name = F(BatchFlags.LightFieldCone), Kind = BatchFlagKind.Vector, Arity = 2, Group = L, Modes = FR, LightNumber = n,
                ValueHint = "\"inner,outer\"", Help = "Spot cone half-angles in degrees, each within the range.",
                Min = 0, Max = 90, Implies = RaymarchOn,
                RequiresChoice = new BatchChoiceRequirement(F(BatchFlags.LightFieldType), new[] { "spot" }),
            };
            // Slot defaults mirror LightingFxData.CreateDefault: white key, cool
            // fill, warm rim (the builder omits a colour equal to its slot default).
            yield return Col(F(BatchFlags.LightFieldColor), L, FR, "Light colour.",
                n switch { 1 => "#FFFFFF", 2 => "#B0C8FF", _ => "#FFC890" }) with { LightNumber = n };
            yield return Dbl(F(BatchFlags.LightFieldArea), L, FR, "Area light: emitter angular radius in degrees (0 = punctual, larger = softer shadows).",
                0, 90, enforced: true, def: "0") with { LightNumber = n };
        }
    }
}
