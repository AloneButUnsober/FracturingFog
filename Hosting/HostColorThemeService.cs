// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Hosting/HostColorThemeService.cs
//
// Concrete IColorThemeService for the Avalonia shell. Bridges:
//
//   • ColorPalette.GetPaletteNames()       — combined built-in + user library
//   • FractalRegionLibrary.Instance.All    — region enumeration
//   • DataDrivenColorThemes.Export(map)    — IColorMap → ColorThemeData
//     (then ColorThemeDefAdapter.ToDef    — ColorThemeData → ColorThemeDef)
//   • UserColorThemeLibrary.Instance       — persistence
//
// Lives in the main FracturingFog project so it can reference the heavy
// System.Drawing-based runtime types without dragging them into
// UI.Avalonia. The Avalonia shell receives this as an IColorThemeService
// through the bootstrapper and never touches IColorMap directly.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.ViewState;

namespace FracturingFog.Hosting
{
    /// <inheritdoc/>
    public sealed class HostColorThemeService : IColorThemeService
    {
        private readonly FractalRenderHost? _renderHost;

        // #437 — session-only iteration counts found by RescueRegionIterations,
        // keyed by region name. Never written back to the region store.
        private readonly ConcurrentDictionary<string, int> _rescuedIterations = new(StringComparer.Ordinal);
        // Regions already checked this session (rescued or not), so a healthy
        // region isn't re-probed every time the slideshow comes back to it.
        private readonly ConcurrentDictionary<string, byte> _rescueChecked = new(StringComparer.Ordinal);

        /// <summary>The region's iteration count, with a slideshow rescue applied (#437).</summary>
        private int RegionIterations(FractalRegion region)
            => _rescuedIterations.TryGetValue(region.Name, out int rescued) ? rescued : region.Iterations;

        /// <inheritdoc/>
        public bool RegionReliefLocked { get; set; }

        /// <summary>
        /// Construct a host theme service. Pass the active render host so the
        /// service can push freshly-built IColorMap instances onto it when
        /// <see cref="ApplyTheme"/> fires. The parameterless overload below
        /// remains for the editor-only path (FromImage / save / export) where
        /// no render host exists.
        /// </summary>
        public HostColorThemeService(FractalRenderHost? renderHost = null)
        {
            _renderHost = renderHost;
        }

        /// <summary>
        /// Translate a theme definition into a runtime IColorMap. Used by the
        /// Avalonia shell when a preview pushes a not-yet-saved theme onto
        /// the render host. Returns null if the def is structurally invalid
        /// (e.g. fewer than two stops).
        /// </summary>
        public static IColorMap? BuildColorMap(ColorThemeDef def)
        {
            if (def == null) return null;
            var data = ColorThemeDefAdapter.ToData(def);
            return DataDrivenColorThemes.Create(data);
        }

        public IReadOnlyList<string> EnumerateThemeNames()
        {
            // Force user-library reload so freshly-imported themes appear.
            ColorPalette.LoadUserThemes();
            return ColorPalette.GetPaletteNames();
        }

        public IReadOnlyList<string> EnumerateRegionNames()
        {
            var list = new List<string>();
            foreach (var r in FractalRegionLibrary.Instance.All)
                list.Add(r.Name);
            return list;
        }

        // ── Sort-aware combo enumeration (parity with WinForms Controls.cs) ──

        /// <inheritdoc/>
        public IReadOnlyList<string> EnumerateThemeNames(ThemeSortMode mode, string? kindFilter, bool editableOnly)
            => EnumerateThemeNames(mode, kindFilter, editableOnly, compatFor: null);

        /// <inheritdoc/>
        public IReadOnlyList<string> EnumerateThemeNames(
            ThemeSortMode mode, string? kindFilter, bool editableOnly, FractalType? compatFor)
        {
            // Force user-library reload so freshly-imported themes appear.
            ColorPalette.LoadUserThemes();

            bool Allow(string n) => !editableOnly || IsThemeEditable(n);
            var result = new List<string>();

            switch (mode)
            {
                case ThemeSortMode.All:
                    result.AddRange(CollectAllThemeNames().Where(Allow));
                    break;

                case ThemeSortMode.ByKind:
                    if (Enum.TryParse<ColorPaletteType>(kindFilter, out var k))
                    {
                        var byKind = ColorPalette.GetPalettesByType(k);
                        result.AddRange(byKind.ToImmutableSortedDictionary().Keys.Where(Allow));
                    }
                    break;

                case ThemeSortMode.ByFractalCompat:
                    // Flat list, grouped by kind for readability. Names whose
                    // required calculator data is not supplied by compatFor
                    // are dropped. Falls back to Default grouping when no
                    // compat type is supplied so the combo never goes empty.
                    if (compatFor is FractalType ft)
                    {
                        foreach (var type in Enum.GetValues<ColorPaletteType>())
                        {
                            var palettes = ColorPalette.GetPalettesByType(type);
                            if (palettes.Count == 0) continue;
                            var names = palettes.ToImmutableSortedDictionary().Keys
                                .Where(Allow)
                                .Where(n => ColorPalette.IsCompatible(ColorPalette.GetPaletteByName(n), ft))
                                .ToList();
                            if (names.Count == 0) continue;
                            result.Add($"— {type} —");
                            result.AddRange(names);
                        }
                        if (result.Count > 0) break;
                    }
                    goto default; // fall through to grouped Default

                default: // Default — grouped by kind with "— {kind} —" headers
                    foreach (var type in Enum.GetValues<ColorPaletteType>())
                    {
                        var palettes = ColorPalette.GetPalettesByType(type);
                        if (palettes.Count == 0) continue;
                        var names = palettes.ToImmutableSortedDictionary().Keys.Where(Allow).ToList();
                        if (names.Count == 0) continue;
                        result.Add($"— {type} —");
                        result.AddRange(names);
                    }
                    break;
            }
            return result;
        }

        /// <inheritdoc/>
        public IReadOnlyList<ThemeInfo> EnumerateThemeInfos(FractalType? compatFor)
        {
            ColorPalette.LoadUserThemes();
            var result = new List<ThemeInfo>();
            foreach (var type in Enum.GetValues<ColorPaletteType>())
            {
                foreach (var kv in ColorPalette.GetPalettesByType(type))
                {
                    if (kv.Value.Count == 0) continue;
                    var map = kv.Value[0];
                    bool compat = true;
                    try { if (compatFor is FractalType ft) compat = ColorPalette.IsCompatible(map, ft); }
                    catch { compat = true; }
                    result.Add(new ThemeInfo(kv.Key, type.ToString(),
                        SafeString(() => ColorPalette.GetStaticCategory(map)),
                        SafeString(() => ColorPalette.GetStaticDescription(map)),
                        compat, SampleSwatch(map)));
                }
            }
            result.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return result;
        }

        /// <inheritdoc/>
        public uint[]? SampleWarp(string theme, int samples, int phases)
        {
            try { return ColorPalette.GetPaletteByName(theme) is { } map ? PaletteWarp.Strips(map, samples, phases) : null; }
            catch { return null; }
        }

        /// <inheritdoc/>
        public uint[]? SampleThemeStrip(ColorThemeDef def, int samples)
        {
            try
            {
                var map = BuildColorMap(def);
                return map == null ? null : SampleSwatch(map, Math.Max(2, samples));
            }
            catch { return null; }
        }

        /// <inheritdoc/>
        public uint[]? SampleThemeSquare(ColorThemeDef def, int size)
        {
            try
            {
                if (size < 2 || BuildColorMap(def) is not ITwoChannelColorMap map) return null;
                map.MaxIterations = 500;
                var o = new uint[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        o[y * size + x] = map.ColourAt(x / (double)(size - 1), 1.0 - y / (double)(size - 1)) | 0xFF000000u;
                return o;
            }
            catch { return null; }
        }

        /// <inheritdoc/>
        public string? GetActiveThemeName()
        {
            try { return _renderHost?.ColorMap is IColorMap m ? ColorPalette.GetStaticName(m) : null; }
            catch { return null; }
        }

        private static string SafeString(Func<string> f)
        {
            try { return f() ?? ""; } catch { return ""; }
        }

        /// <summary>#2058 gallery swatch — the Asset Manager strip's sampling
        /// (ColorMapStrip: MaxIterations 500, small distance, tilted normal so 3D
        /// relief themes show shading). Like that strip and the old toolbar
        /// owner-draw, it sets MaxIterations on the shared map; the renderer
        /// re-sets it every frame.</summary>
        internal static uint[]? SampleSwatch(IColorMap map, int samples = 32)
            => FracturingFog.Assets.ColorMapStrip.SampleArgb(map, samples);

        /// <inheritdoc/>
        public IReadOnlyList<string> EnumerateThemeKinds()
            => Enum.GetValues<ColorPaletteType>().Select(t => t.ToString()).ToList();

        /// <inheritdoc/>
        public IReadOnlyList<string> EnumerateRegionNames(RegionSortMode mode, FractalType typeFilter)
        {
            var result = new List<string> { "— select region —" };

            IEnumerable<FractalRegion> source = FractalRegionLibrary.Instance.All;
            IEnumerable<FractalRegion> regions = mode == RegionSortMode.ByFractalType
                ? source.Where(r => r.FractalType == typeFilter)
                        .OrderBy(r => r.IsBuiltIn ? 0 : 1).ThenBy(r => r.Name)
                : source.OrderBy(r => r.IsBuiltIn ? 0 : 1).ThenBy(r => r.Name);

            foreach (var r in regions) result.Add(r.Name);
            return result;
        }

        /// <inheritdoc/>
        public IReadOnlyList<RegionInfo> EnumerateRegionInfos()
            => FractalRegionLibrary.Instance.All.Select(r => new RegionInfo(r.Name, r.FractalType, r.IsBuiltIn)).ToList();

        /// <inheritdoc/>
        public byte[]? GetRegionThumbnailPng(string regionName)
        {
            var render = FracturingFog.Assets.RegionAssetSource.ThumbnailRenderer;
            var region = string.IsNullOrEmpty(regionName) || render == null ? null : ResolveRegion(regionName);
            return region == null ? null : FracturingFog.Assets.RegionThumbnails.Get(region, render!);
        }

        /// <summary>True when a theme round-trips through
        /// <see cref="DataDrivenColorThemes.Export"/> (i.e. it can be opened in
        /// the Color Theme Editor). Mirrors Controls.IsThemeEditable.</summary>
        private static bool IsThemeEditable(string name)
        {
            var map = ColorPalette.GetPaletteByName(name);
            return map != null && DataDrivenColorThemes.Export(map) != null;
        }

        /// <summary>Every theme name across all kinds, flat Ordinal-alphabetical.
        /// Mirrors Controls.CollectAllThemeNames.</summary>
        private static IEnumerable<string> CollectAllThemeNames()
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var type in Enum.GetValues<ColorPaletteType>())
                foreach (var name in ColorPalette.GetPalettesByType(type).Keys)
                    names.Add(name);
            return names;
        }

        public ColorThemeDef? LoadTheme(string themeName)
        {
            if (string.IsNullOrEmpty(themeName)) return null;
            var map = ColorPalette.GetPaletteByName(themeName);
            if (map == null) return null;

            var data = DataDrivenColorThemes.Export(map);
            return data == null ? null : ColorThemeDefAdapter.ToDef(data);
        }

        public bool ThemeExistsInLibrary(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return UserColorThemeLibrary.Instance.Themes
                .Any(t => string.Equals(t.Name, name, StringComparison.Ordinal));
        }

        public void SaveToLibrary(ColorThemeDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            var data = ColorThemeDefAdapter.ToData(def);
            UserColorThemeLibrary.Instance.ReplaceOrAdd(data);
            ColorPalette.RebuildUserPalettes();
        }

        public string SerializeJson(ColorThemeDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            var data = ColorThemeDefAdapter.ToData(def);
            var opts = new JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };
            return JsonSerializer.Serialize(new[] { data }, opts);
        }

        public string GenerateCSharp(ColorThemeDef def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            var data = ColorThemeDefAdapter.ToData(def);
            string className = ColorThemeCsExporter.MakeClassName(def.Name);
            return ColorThemeCsExporter.BuildCSharpSource(data, className);
        }

        /// <inheritdoc/>
        public bool ApplyRegion(string regionName, FractalViewState state)
        {
            if (string.IsNullOrEmpty(regionName) || state == null) return false;
            FractalRegion? region = null;
            foreach (var r in FractalRegionLibrary.Instance.All)
            {
                if (string.Equals(r.Name, regionName, StringComparison.Ordinal))
                {
                    region = r;
                    break;
                }
            }
            // Fallback: the slideshow draws from AllSlideshowRegions, which also
            // includes the random-pool entries that FractalRegionLibrary.All
            // omits. Without this, slideshow picks from that pool resolve to null
            // and the region never changes.
            if (region == null)
            {
                foreach (var r in FractalRegionLibrary.Instance.AllSlideshowRegions)
                {
                    if (string.Equals(r.Name, regionName, StringComparison.Ordinal))
                    {
                        region = r;
                        break;
                    }
                }
            }
            if (region == null) return false;
            return ApplyRegion(region, state);
        }

        /// <summary>Applies <paramref name="region"/> (a library region, or a #1670 restart
        /// hand-off) to <paramref name="state"/>: geometry, type, source-compiled equation,
        /// family params, quality and the region-jump iteration count.</summary>
        public bool ApplyRegion(FractalRegion region, FractalViewState state)
        {
            if (region == null || state == null) return false;
            state.CenterX  = region.CenterX;  state.CenterXLo = region.CenterXLo;
            state.CenterX2 = region.CenterX2; state.CenterX3  = region.CenterX3;
            state.CenterY  = region.CenterY;  state.CenterYLo = region.CenterYLo;
            state.CenterY2 = region.CenterY2; state.CenterY3  = region.CenterY3;
            state.CenterX4 = region.CenterX4; state.CenterX5 = region.CenterX5; state.CenterX6 = region.CenterX6; state.CenterX7 = region.CenterX7;
            state.CenterY4 = region.CenterY4; state.CenterY5 = region.CenterY5; state.CenterY6 = region.CenterY6; state.CenterY7 = region.CenterY7;
            if (region.CentreExact is { } exact) state.SetCenterExact(exact);   // #1832: the exact centre, where the region has one
            region.CopyZoomTo(state);   // #1836: Zoom when > 0, or the log past double
            state.ViewRotationDeg = 0;  // #2223: regions have no turn (a scene shot's 2D track sets it after)
            state.FractalType = region.FractalType;
            // Source-compiled types (UserEquation / Sandbox / UserBulb) carry
            // their equation by name in the region. Pull the live source from the
            // store into FractalParameters + force a recompile so the calculator
            // renders the right equation instead of a blank in-set fill. Mirrors
            // legacy MainForm.LoadRegionFractalParams.
            LoadRegionFractalParams(region, state);
            if (region.QualityPreset != null) state.Quality = region.QualityPreset;
            // Region's saved iter count drives the next render via
            // FractalViewState.PreferredIterations (ApplyView reads it after
            // IterLocked + maxIters arg, before Quality.ComputeIterations
            // fallback). Cleared on the next user pan/zoom by
            // FractalInputController so it only governs the immediate
            // region-jump frame. Mirrors legacy MainForm.ApplyRegion:2980
            // which wrote region.Iterations directly into _calculator.MaxIterations
            // when !_iterLocked. Without this the slideshow cross-fade renders
            // its offscreen source at region.Iterations but the post-commit
            // Trigger drops back to Quality.ComputeIterations — visible iter
            // collapse the moment the fade-in completes.
            int regionIters = RegionIterations(region);   // #437 — slideshow rescue, if any
            state.PreferredIterations = regionIters > 0 ? regionIters : 0;
            // A region jump must NOT toggle the iteration lock — legacy
            // MainForm.ApplyRegion leaves _iterLocked untouched and lets the
            // adaptive (zoom-scaled) iteration count drive the render. Forcing
            // the lock on here was the regression that made every built-in
            // region — and any UserEquation/Sandbox/UserBulb recall — pin the
            // lock checkbox on. The user keeps full control via the checkbox.
            return true;
        }

        /// <summary>
        /// Loads region-specific source-compiled equation parameters
        /// (UserEquation / Sandbox / UserBulb) into the shared FractalParameters
        /// and forces a recompile. The calculators only lazily compile when no
        /// delegate exists yet, so switching between two saved equations needs
        /// an explicit Compile — hence the concrete-host cast. Center/zoom/iter
        /// are owned by ApplyRegion; this only touches the equation slots.
        /// Mirrors legacy MainForm.LoadRegionFractalParams.
        /// </summary>
        private void LoadRegionFractalParams(FractalRegion region, FractalViewState state)
        {
            var p = state.FractalParameters;
            if (p == null) return;
            var host = _renderHost as FractalRenderHost;

            // #27 Phase 0 — stamp user-code provenance before any Compile call.
            // A region loaded from a cross-user import is untrusted, so an inline
            // raw-C# source it carries is refused by the gate. Sources pulled
            // from the local library stores below are the user's own and are
            // re-marked Interactive.
            p.UserCodeOrigin = region.ExternalOrigin
                ? FracturingFog.Security.UserCodeOrigin.ExternalFile
                : FracturingFog.Security.UserCodeOrigin.Interactive;

            if (region.FractalType == FractalType.UserEquation
                && !string.IsNullOrWhiteSpace(region.UserEquationName))
            {
                var entry = UserEquationStore.Instance.GetByName(region.UserEquationName);
                if (entry != null)
                {
                    entry.ApplyTo(p);   // #1088 — source, name, CalcGen flag
                    p.UserCodeOrigin = FracturingFog.Security.UserCodeOrigin.Interactive; // local library = trusted
                    host?.CompileUserEquation(entry.Source);
                }
            }

            if (region.FractalType == FractalType.Sandbox
                && !string.IsNullOrWhiteSpace(region.SandboxName))
            {
                var entry = SandboxEquationStore.Instance.GetByName(region.SandboxName);
                if (entry != null)
                {
                    p.SandboxSource = entry.Source;
                    p.SandboxName = entry.Name;
                    host?.CompileSandbox(entry.Source);
                }
            }

            if (region.FractalType == FractalType.UserBulb)
            {
                string? source = null;
                var entry = !string.IsNullOrWhiteSpace(region.UserBulbName)
                    ? UserBulbStore.Instance.GetByName(region.UserBulbName)
                    : null;
                if (entry != null)
                {
                    source = entry.Source;
                    p.UserBulbSource = entry.Source;
                    p.UserBulbName = entry.Name;
                    p.UserCodeOrigin = FracturingFog.Security.UserCodeOrigin.Interactive; // local library = trusted
                }
                else if (!string.IsNullOrWhiteSpace(region.UserBulbSource))
                {
                    source = region.EffectiveUserBulbSource();   // #1100
                    p.UserBulbSource = source;
                    p.UserBulbName = region.UserBulbName;
                }

                if (region.UserBulbCameraDistance > 0)
                {
                    p.UserBulbCameraDistance = region.UserBulbCameraDistance;
                    p.UserBulbCameraTheta = region.UserBulbCameraTheta;
                    p.UserBulbCameraPhi = region.UserBulbCameraPhi;
                    // #2307 — the region's old light direction is not applied: it never rendered (the
                    // light is Light 1 of Lighting, restored by the region's Lighting snapshot).
                }

                if (!string.IsNullOrWhiteSpace(source))
                    host?.CompileUserBulb(source);
            }

            // #253 — domain warp toggles WITH the region (authoritative, like
            // Relief 3D below): reset it off first, then ApplyTo restores it for
            // a region that saved a warp. So loading any region without a warp
            // block turns the swirl off instead of leaking the prior state.
            p.DomainWarpEnabled = false;

            // Multi-type video roadmap P1 (#91): overlay the snapshotted core
            // per-family params (Julia constant, Newton exponent, Apollonian
            // knobs, …) captured at save time. #960: authoritative — the family's
            // params are reset to defaults first, so a legacy region (null Params)
            // or a field omitted at its default doesn't inherit whatever an
            // animation or the previous region left live. Applied last so it
            // sits alongside the source-compiled types above.
            region.ApplyFamilyParams(p);

            // Relief 3D (2D heightfield / Oblique raymarch). Authoritative on
            // recall so relief toggles WITH the region: a relief region restores
            // its saved view, a plain region turns relief off. Unless the user
            // locked relief ("Lock Relief 3D") — then leave the current state.
            if (!RegionReliefLocked)
                region.ApplyRelief3DAuthoritative(p);
        }

        /// <inheritdoc/>
        public bool ApplyTheme(string themeName)
        {
            if (string.IsNullOrEmpty(themeName) || _renderHost == null) return false;
            var map = ColorPalette.GetPaletteByName(themeName);
            if (map == null) return false;
            // ApplyColorMap recolours the current frame in place (Mandelbrot) or
            // recomputes (alt calculators) so the theme change shows immediately.
            // The old ColorMap + RepaintWithPostFx path re-uploaded the stale
            // buffer, so themes only took effect after the next pan/zoom.
            _renderHost.ApplyColorMap(map);
            return true;
        }

        /// <inheritdoc/>
        public bool TryGetThemeLightingPreset(
            string themeName, out FracturingFog.Rendering.Lighting.LightingFxData lighting)
        {
            lighting = default;
            if (string.IsNullOrEmpty(themeName)) return false;
            // User library is the authoritative source for bundled presets —
            // built-in C# themes don't carry LightingPreset. Case-insensitive
            // match mirrors ColorPalette.GetPaletteByName's lookup contract.
            var data = UserColorThemeLibrary.Instance.Themes.FirstOrDefault(
                t => string.Equals(t.Name, themeName, StringComparison.OrdinalIgnoreCase));
            if (data?.LightingPreset == null) return false;
            lighting = data.LightingPreset.ToFx();
            return true;
        }

        /// <inheritdoc/>
        public bool SaveLightingPresetToTheme(
            string themeName, in FracturingFog.Rendering.Lighting.LightingFxData lighting)
        {
            if (string.IsNullOrEmpty(themeName)) return false;
            var data = UserColorThemeLibrary.Instance.Themes.FirstOrDefault(
                t => string.Equals(t.Name, themeName, StringComparison.OrdinalIgnoreCase));
            // Built-in / algorithmic themes are not in the user library and
            // can't carry a preset — the caller surfaces a friendly hint.
            if (data == null) return false;
            data.LightingPreset = LightingFxPresetData.FromFx(lighting);
            UserColorThemeLibrary.Instance.Save();
            ColorPalette.RebuildUserPalettes();
            return true;
        }

        /// <inheritdoc/>
        public bool ClearLightingPresetOnTheme(string themeName)
        {
            if (string.IsNullOrEmpty(themeName)) return false;
            var data = UserColorThemeLibrary.Instance.Themes.FirstOrDefault(
                t => string.Equals(t.Name, themeName, StringComparison.OrdinalIgnoreCase));
            if (data == null || data.LightingPreset == null) return false;
            data.LightingPreset = null;
            UserColorThemeLibrary.Instance.Save();
            ColorPalette.RebuildUserPalettes();
            return true;
        }

        /// <inheritdoc/>
        public System.Collections.Generic.IReadOnlyList<FracturingFog.Slideshow.RegionWaypoint> GetRegionWaypoints()
        {
            var list = new System.Collections.Generic.List<FracturingFog.Slideshow.RegionWaypoint>();
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            void Add(FractalRegion r)
            {
                if (r == null || string.IsNullOrEmpty(r.Name) || !seen.Add(r.Name)) return;
                list.Add(new FracturingFog.Slideshow.RegionWaypoint(
                    r.Name, r.CenterX, r.CenterY, r.Zoom, r.FractalType));
            }
            foreach (var r in FractalRegionLibrary.Instance.All) Add(r);
            foreach (var r in FractalRegionLibrary.Instance.AllSlideshowRegions) Add(r);
            return list;
        }

        /// <inheritdoc/>
        public bool TryGetRegionLightingOverride(
            string regionName, out FracturingFog.Rendering.Lighting.LightingFxData lighting)
        {
            lighting = default;
            if (string.IsNullOrEmpty(regionName)) return false;
            var region = FractalRegionLibrary.Instance.All.FirstOrDefault(
                r => string.Equals(r.Name, regionName, StringComparison.Ordinal))
                ?? FractalRegionLibrary.Instance.AllSlideshowRegions.FirstOrDefault(
                    r => string.Equals(r.Name, regionName, StringComparison.Ordinal));
            if (region?.LightingOverride == null) return false;
            lighting = region.LightingOverride.ToFx();
            return true;
        }

        /// <inheritdoc/>
        public bool GetRegionLightingIsAuthoritative(string regionName)
        {
            if (string.IsNullOrEmpty(regionName)) return false;
            var region = FractalRegionLibrary.Instance.All.FirstOrDefault(
                r => string.Equals(r.Name, regionName, StringComparison.Ordinal))
                ?? FractalRegionLibrary.Instance.AllSlideshowRegions.FirstOrDefault(
                    r => string.Equals(r.Name, regionName, StringComparison.Ordinal));
            return region?.LightingIsAuthoritative ?? false;
        }

        /// <inheritdoc/>
        public bool ApplyThemeSilent(string themeName)
        {
            if (string.IsNullOrEmpty(themeName) || _renderHost == null) return false;
            var map = ColorPalette.GetPaletteByName(themeName);
            if (map == null) return false;
            // ColorMap setter propagates to every calculator (no upload/present);
            // the next Trigger recomputes with this palette.
            _renderHost.ColorMap = map;
            return true;
        }

        // ── #434 — transient theme-def apply (slideshow randomization) ──────────

        /// <inheritdoc/>
        public bool ApplyThemeDef(ColorThemeDef def)
        {
            if (def == null || _renderHost == null) return false;
            var map = BuildColorMap(def);
            if (map == null) return false;
            _renderHost.ApplyColorMap(map);
            return true;
        }

        /// <inheritdoc/>
        public bool ApplyThemeDefSilent(ColorThemeDef def)
        {
            if (def == null || _renderHost == null) return false;
            var map = BuildColorMap(def);
            if (map == null) return false;
            _renderHost.ColorMap = map;
            return true;
        }

        /// <inheritdoc/>
        /// <inheritdoc/>
        public WatermarkDef? GetRegionEmbeddedWatermark(string regionName)
        {
            if (string.IsNullOrWhiteSpace(regionName)) return null;
            var r = FractalRegionLibrary.Instance.All
                .FirstOrDefault(x => string.Equals(x.Name, regionName, StringComparison.OrdinalIgnoreCase));
            return r?.EmbeddedWatermark?.Clone();
        }

        /// <inheritdoc/>
        public string? GetRegionAnimationName(string regionName)
        {
            if (string.IsNullOrWhiteSpace(regionName)) return null;
            var r = FractalRegionLibrary.Instance.All
                .FirstOrDefault(x => string.Equals(x.Name, regionName, StringComparison.OrdinalIgnoreCase));
            return r?.AnimationName;
        }

        /// <inheritdoc/>
        public bool TryGetRegionCuratedThemeToApply(string regionName, out string themeName)
        {
            themeName = string.Empty;
            if (string.IsNullOrWhiteSpace(regionName)) return false;
            var r = FractalRegionLibrary.Instance.All
                .FirstOrDefault(x => string.Equals(x.Name, regionName, StringComparison.OrdinalIgnoreCase));
            if (r == null || !r.UseCuratedThemesOnly || r.CuratedThemes == null) return false;

            // First curated name that still resolves to a real theme; unknown
            // names (deleted themes) are skipped rather than applied. Legacy
            // names (e.g. the old "Acid Warp Spectrum") are mapped forward so
            // saved regions keep resolving, and the *current* name is returned
            // (the theme combo only holds current names).
            var known = new HashSet<string>(EnumerateThemeNames(), StringComparer.OrdinalIgnoreCase);
            foreach (var raw in r.CuratedThemes)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (known.Contains(raw)) { themeName = raw; return true; }
                var aliased = LegacyNameAliases.Resolve(raw);
                if (aliased != null && known.Contains(aliased)) { themeName = aliased; return true; }
            }
            return false;
        }

        /// <inheritdoc/>
        public bool? GetRegionCycleEnabled(string regionName)
        {
            if (string.IsNullOrWhiteSpace(regionName)) return null;
            var r = FractalRegionLibrary.Instance.All
                .FirstOrDefault(x => string.Equals(x.Name, regionName, StringComparison.OrdinalIgnoreCase));
            return r?.PaletteCycleEnabled;
        }

        /// <inheritdoc/>
        public bool GetRegionAutoStartAnimation(string regionName)
            => FractalRegionLibrary.Instance.All
                .FirstOrDefault(x => string.Equals(x.Name, regionName, StringComparison.OrdinalIgnoreCase))?.AutoStartAnimation ?? true;

        /// <inheritdoc/>
        public uint[]? RenderRegionPicture(string regionName, string themeName, int width, int height, System.Threading.CancellationToken ct)
            => RenderRegionThumbnail(regionName, themeName, null, width, height, ct);

        /// <inheritdoc/>
        public FracturingFog.Abstractions.Animation.AnimationData? GetAnimation(string animationName)
        {
            if (string.IsNullOrWhiteSpace(animationName)) return null;
            return AnimationLibrary.Instance.GetByName(animationName);
        }

        /// <inheritdoc/>
        public IReadOnlyList<string> EnumerateAnimationNames()
        {
            var lib = AnimationLibrary.Instance;
            var list = new List<string>(lib.Animations.Count);
            foreach (var a in lib.Animations) list.Add(a.Name);
            return list;
        }

        /// <inheritdoc/>
        public bool AnimationExistsInLibrary(string animationName)
        {
            if (string.IsNullOrWhiteSpace(animationName)) return false;
            return AnimationLibrary.Instance.GetByName(animationName) != null;
        }

        /// <inheritdoc/>
        public bool SaveAnimation(FracturingFog.Abstractions.Animation.AnimationData animation)
        {
            if (animation == null || string.IsNullOrWhiteSpace(animation.Name)) return false;
            return AnimationLibrary.Instance.ReplaceOrAdd(animation);
        }

        // ── Scene Engine Roadmap Phase S5 — Scene persistence (SceneLibrary) ──

        /// <inheritdoc/>
        public (FractalType Type, bool Relief3D)? GetRegionSceneInfo(string regionName)
        {
            if (string.IsNullOrWhiteSpace(regionName)) return null;
            var r = FractalRegionLibrary.Instance.FindByName(regionName);
            if (r == null) return null;
            return (r.FractalType, r.Relief3D is { Enabled: true, Raymarch: true });
        }

        /// <inheritdoc/>
        public double GetRegionScriptSeconds(string regionName)
        {
            if (string.IsNullOrWhiteSpace(regionName)) return 0;
            var r = FractalRegionLibrary.Instance.FindByName(regionName);
            if (r == null || !FracturingFog.Abstractions.Animation.SceneShotScript.IsScripted(r.FractalType) || r.Params == null) return 0;
            // #2217 — a Math Plane 3D region's script sets the shot length too.
            var p = new FractalParameters();
            r.Params.ApplyTo(p);
            return FracturingFog.Abstractions.Animation.SceneShotScript.ScriptSeconds(r.FractalType, p);
        }

        /// <inheritdoc/>
        public SceneThemePlan? ResolveSceneShotThemes(SceneShot shot)
            => shot == null ? null : SceneThemeResolver.Plan(shot);

        /// <inheritdoc/>
        public IReadOnlyList<string> EnumerateSceneNames()
        {
            var lib = SceneLibrary.Instance;
            var list = new List<string>(lib.Scenes.Count);
            foreach (var s in lib.Scenes) list.Add(s.Name);
            return list;
        }

        /// <inheritdoc/>
        public FracturingFog.Abstractions.Animation.SceneData? GetScene(string sceneName)
        {
            if (string.IsNullOrWhiteSpace(sceneName)) return null;
            return SceneLibrary.Instance.GetByName(sceneName);
        }

        /// <inheritdoc/>
        public bool SceneExistsInLibrary(string sceneName)
        {
            if (string.IsNullOrWhiteSpace(sceneName)) return false;
            return SceneLibrary.Instance.GetByName(sceneName) != null;
        }

        /// <inheritdoc/>
        public bool SaveScene(FracturingFog.Abstractions.Animation.SceneData scene)
        {
            if (scene == null || string.IsNullOrWhiteSpace(scene.Name)) return false;
            return SceneLibrary.Instance.ReplaceOrAdd(scene);
        }

        /// <inheritdoc/>
        public bool DeleteScene(string sceneName)
        {
            if (string.IsNullOrWhiteSpace(sceneName)) return false;
            return SceneLibrary.Instance.Remove(sceneName);
        }

        public bool SaveCurrentAsRegion(string regionName, FractalViewState state, WatermarkDef? embeddedWatermark = null, string? animationName = null, System.Collections.Generic.IReadOnlyList<FracturingFog.Audio.AudioParamBinding>? audioBindings = null,
            System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Explore.MorphPathStep>? morphPath = null)
        {
            if (string.IsNullOrWhiteSpace(regionName) || state == null) return false;

            // Refuse to clobber a built-in. User-defined regions get
            // replace-by-name semantics — last save wins.
            var existing = FractalRegionLibrary.Instance.All
                .FirstOrDefault(r => string.Equals(r.Name, regionName, StringComparison.Ordinal));
            if (existing != null && existing.IsBuiltIn) return false;
            if (existing != null) FractalRegionLibrary.Instance.UserRegions.Remove(existing);

            var region = BuildGeometryFromLiveState(state);
            region.Name = regionName;
            region.Description = "";
            region.EmbeddedWatermark = embeddedWatermark?.Clone();
            region.AnimationName = string.IsNullOrWhiteSpace(animationName) ? null : animationName;
            // #268 — persist audio→param bindings so this region's audio reactivity
            // comes back on recall. Null / empty leaves the region audio-clean.
            region.AudioBindings = (audioBindings != null && audioBindings.Count > 0)
                ? new System.Collections.Generic.List<FracturingFog.Audio.AudioParamBinding>(audioBindings)
                : null;
            // #1438 — the Julia morph path, when the user ticked it: makes the region a Julia morph.
            region.MorphPath = FracturingFog.Abstractions.Explore.MorphPath.IsUsable(morphPath)
                ? FracturingFog.Abstractions.Explore.MorphPath.Clone(morphPath) : null;

            FractalRegionLibrary.Instance.UserRegions.Add(region);
            FractalRegionLibrary.Instance.Save();
            return true;
        }

        /// <inheritdoc/>
        public System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Explore.MorphPathStep>? GetRegionMorphPath(string regionName)
        {
            if (string.IsNullOrWhiteSpace(regionName)) return null;
            var r = FractalRegionLibrary.Instance.FindByName(regionName);
            return r is { IsJuliaMorph: true } ? r.MorphPath : null;
        }

        /// <inheritdoc/>
        public System.Collections.Generic.IReadOnlyList<FracturingFog.Audio.AudioParamBinding>? GetRegionAudioBindings(string regionName)
        {
            if (string.IsNullOrWhiteSpace(regionName)) return null;
            var r = FractalRegionLibrary.Instance.All
                .FirstOrDefault(x => string.Equals(x.Name, regionName, StringComparison.OrdinalIgnoreCase));
            return r?.AudioBindings;
        }

        /// <summary>
        /// Build a fresh user-defined region carrying geometry, quality, fractal
        /// type, per-engine source identity, the Relief 3D snapshot, AND the
        /// Lighting &amp; FX snapshot captured from the <b>live</b>
        /// <paramref name="state"/>. Free-text metadata (Name, Description,
        /// animation, curated themes, watermark) is left at defaults for the
        /// caller to fill. Shared by <see cref="SaveCurrentAsRegion"/> and the
        /// Region Editor's "Capture current view" (Phase R3).
        /// </summary>
        /// <summary>#1670 — the live view as an unnamed region (geometry, type, equation identity,
        /// family params, Relief 3D, Lighting &amp; FX), for the restart hand-off.</summary>
        public FractalRegion CaptureLiveRegion(FractalViewState state)
        {
            var region = BuildGeometryFromLiveState(state);
            region.Name = "(restart hand-off)";
            return region;
        }

        private static FractalRegion BuildGeometryFromLiveState(FractalViewState state)
        {
            var p = state.FractalParameters;
            return new FractalRegion
            {
                CenterX  = state.CenterX,  CenterXLo = state.CenterXLo,
                CenterX2 = state.CenterX2, CenterX3  = state.CenterX3,
                CenterY  = state.CenterY,  CenterYLo = state.CenterYLo,
                CenterY2 = state.CenterY2, CenterY3  = state.CenterY3,
                CenterX4 = state.CenterX4, CenterX5 = state.CenterX5, CenterX6 = state.CenterX6, CenterX7 = state.CenterX7,
                CenterY4 = state.CenterY4, CenterY5 = state.CenterY5, CenterY6 = state.CenterY6, CenterY7 = state.CenterY7,
                // #1832 — the exact centre when the view has one (null otherwise: not written).
                CenterExactX = state.CenterExact?.ToStrings().X,
                CenterExactY = state.CenterExact?.ToStrings().Y,
                CenterExactBits = state.CenterExact?.Precision ?? 0,
                Zoom = state.Zoom,
                ZoomLog10 = FractalRegion.LogFieldFor(state),   // #1836: only past double
                // Capture the live iter count so the saved region renders at
                // the same detail it had on screen — matches legacy MainForm:2248
                // (`Iterations = _calculator?.MaxIterations ?? 512`). Falls back
                // through the same precedence ApplyView uses: lock → preferred
                // (region jump still pinned) → Quality.ComputeIterations.
                // Saving 0 when unlocked lost the live count; the recalled
                // region then re-derived a (typically lower) default from the
                // quality preset.
                Iterations = state.IterLocked
                    ? state.LockedIterations
                    : state.PreferredIterations > 0
                        ? state.PreferredIterations
                        : (state.Quality ?? QualityPreset.Standard).ComputeIterationsLog10(state.ZoomLog10),
                FractalType = state.FractalType,
                QualityPreset = state.Quality ?? QualityPreset.Standard,
                RegionType = RegionType.UserDefined,
                // Source-compiled types carry their equation identity so recall
                // (LoadRegionFractalParams) can reload + recompile. UserEquation
                // and Sandbox reference a saved entry by name; UserBulb embeds
                // its source + camera/light. Without this, recalled equation
                // regions render a blank in-set fill. Mirrors legacy MainForm.
                UserEquationName = state.FractalType == FractalType.UserEquation ? p?.UserEquationName : null,
                SandboxName      = state.FractalType == FractalType.Sandbox      ? p?.SandboxName      : null,
                UserBulbName     = state.FractalType == FractalType.UserBulb     ? p?.UserBulbName     : null,
                UserBulbSource   = state.FractalType == FractalType.UserBulb     ? p?.UserBulbSource   : null,
                UserBulbLanguageVersion = state.FractalType == FractalType.UserBulb && !string.IsNullOrWhiteSpace(p?.UserBulbSource)
                    ? BulbLanguageMigration.CurrentLanguageVersion : null,   // #1100
                UserBulbCameraDistance = state.FractalType == FractalType.UserBulb ? p?.UserBulbCameraDistance ?? 0 : 0,
                UserBulbCameraTheta    = state.FractalType == FractalType.UserBulb ? p?.UserBulbCameraTheta    ?? 0 : 0,
                UserBulbCameraPhi      = state.FractalType == FractalType.UserBulb ? p?.UserBulbCameraPhi      ?? 0 : 0,
                UserBulbLightTheta     = state.FractalType == FractalType.UserBulb ? p?.UserBulbLightTheta     ?? 0 : 0,
                UserBulbLightPhi       = state.FractalType == FractalType.UserBulb ? p?.UserBulbLightPhi       ?? 0 : 0,
                // Multi-type video roadmap P1 (#91): snapshot the core per-family
                // params for zoomable-2D non-Mandelbrot regions so an unattended
                // video-slideshow leg reconstructs the exact look (Julia constant,
                // Newton exponent, etc.). Null for Mandelbrot + default-suffices
                // families. Recall applies it in LoadRegionFractalParams.
                Params = RegionFractalParams.Snapshot(state.FractalType, p),
                // Relief 3D (2D heightfield / Oblique raymarch) snapshot — restores
                // the full relief look on recall (camera, tone curve, isolation,
                // mesh knobs). Null when relief is off, so plain 2D regions stay clean.
                Relief3D = Relief3DSettings.Snapshot(p),
                // Lighting & FX (VL / fog / AO / lights / sky) snapshot. A region
                // is a look snapshot, so — like a saved shot in a 3D app — it
                // captures the scene lighting, not just geometry. Recall restores
                // it (see FractalRegion.ApplyLightingTo / ShellViewModel jump).
                //
                // Gated to contexts where lighting actually renders: a 3D
                // raymarched fractal (state.Is3D) or a 2D fractal shown through
                // Relief 3D. Plain flat-2D bookmarks — where VL / fog / AO are
                // inert — stay lighting-clean (null), so regions.json isn't
                // bloated with a default block that would render nothing.
                LightingOverride = (p != null && (state.Is3D || p.Relief2DEnabled))
                    ? LightingFxPresetData.FromFx(p.Lighting)
                    : null,
            };
        }

        /// <inheritdoc/>
        public bool DeleteRegion(string regionName)
        {
            if (string.IsNullOrEmpty(regionName)) return false;
            var lib = FractalRegionLibrary.Instance;
            var victim = lib.UserRegions.FirstOrDefault(r =>
                string.Equals(r.Name, regionName, StringComparison.Ordinal));
            if (victim == null) return false; // built-ins not deletable
            lib.UserRegions.Remove(victim);
            lib.Save();
            return true;
        }

        /// <inheritdoc/>
        public RegionEditModel? GetRegionForEdit(string regionName)
        {
            if (string.IsNullOrWhiteSpace(regionName)) return null;
            var r = FractalRegionLibrary.Instance.All
                .FirstOrDefault(x => string.Equals(x.Name, regionName, StringComparison.OrdinalIgnoreCase));
            if (r == null) return null;

            return new RegionEditModel
            {
                OriginalName = r.Name,
                IsBuiltIn    = r.IsBuiltIn,
                Name         = r.Name,
                Description  = r.Description ?? string.Empty,
                AnimationName = r.AnimationName,
                // Defensive copy so editor edits don't mutate the live library
                // entry before the user commits.
                CuratedThemes = r.CuratedThemes != null ? new List<string>(r.CuratedThemes) : null,
                UseCuratedThemesOnly = r.UseCuratedThemesOnly,
                LightingIsAuthoritative = r.LightingIsAuthoritative,
                // Reflect the saved toggle, or the type default when the region
                // carries no opinion, so the editor checkbox opens in the state
                // recall would actually use.
                CycleEnabled = r.PaletteCycleEnabled ?? (r.FractalType == FractalType.AcidWarp),
                AutoStartAnimation = r.AutoStartAnimation ?? true,
                KeepLightingOverride  = true,
                KeepEmbeddedWatermark = true,
                FractalTypeName = r.FractalType.ToString(),
                CenterX = r.CenterX,
                CenterY = r.CenterY,
                Zoom    = r.Zoom,
                Iterations = r.Iterations,
                CenterXParts = [r.CenterX, r.CenterXLo, r.CenterX2, r.CenterX3, r.CenterX4, r.CenterX5, r.CenterX6, r.CenterX7],
                CenterYParts = [r.CenterY, r.CenterYLo, r.CenterY2, r.CenterY3, r.CenterY4, r.CenterY5, r.CenterY6, r.CenterY7],
                ZoomLog10 = r.ZoomLog10Value,
                HasLightingOverride  = r.LightingOverride != null,
                HasEmbeddedWatermark = r.EmbeddedWatermark != null,
            };
        }

        /// <inheritdoc/>
        public RegionUpdateResult UpdateRegionMetadata(RegionEditModel edits)
            => UpdateRegionMetadata(edits, null);

        /// <inheritdoc/>
        public RegionUpdateResult UpdateRegionMetadata(RegionEditModel edits, FractalViewState? recaptureGeometryFrom)
        {
            if (edits == null) return RegionUpdateResult.Fail("No edit data.");

            string newName = (edits.Name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(newName))
                return RegionUpdateResult.Fail("Region name cannot be empty.");

            var lib = FractalRegionLibrary.Instance;

            // Resolve the source region we're editing (built-in or user).
            var source = lib.All.FirstOrDefault(x =>
                string.Equals(x.Name, edits.OriginalName, StringComparison.OrdinalIgnoreCase));
            if (source == null)
                return RegionUpdateResult.Fail($"Region \"{edits.OriginalName}\" no longer exists.");

            bool cloned = source.IsBuiltIn || edits.SaveAsCopy;

            // Collision: refuse a name already taken by a *different* region
            // (built-in or user). Editing in place under the same name is fine;
            // a copy needs a name of its own.
            var collision = lib.All.FirstOrDefault(x =>
                string.Equals(x.Name, newName, StringComparison.OrdinalIgnoreCase)
                && (cloned || !string.Equals(x.Name, edits.OriginalName, StringComparison.OrdinalIgnoreCase)));
            if (collision != null)
                return RegionUpdateResult.Fail($"A region named \"{newName}\" already exists.");

            // Geometry source: by default preserve the saved region's geometry
            // + per-engine source fields (metadata-only edit, camera unmoved).
            // Phase R3 "Capture current view" passes the live view state to
            // re-snap geometry instead, so the user can retag metadata and
            // re-frame in a single edit.
            var region = recaptureGeometryFrom != null
                ? BuildGeometryFromLiveState(recaptureGeometryFrom)
                : CloneRegionGeometry(source);
            region.RegionType  = RegionType.UserDefined;
            region.Name        = newName;
            region.Description  = edits.Description ?? string.Empty;
            region.AnimationName = string.IsNullOrWhiteSpace(edits.AnimationName) ? null : edits.AnimationName;
            region.CuratedThemes = (edits.CuratedThemes != null && edits.CuratedThemes.Count > 0)
                ? new List<string>(edits.CuratedThemes)
                : null;
            // Only meaningful when a curated pool exists; drop the flag when the
            // whitelist is empty so a region can't claim "curated only" with none.
            region.UseCuratedThemesOnly = edits.UseCuratedThemesOnly && region.CuratedThemes != null;
            // VLAO audit #295 — persist the authoritative-lighting opt-in.
            region.LightingIsAuthoritative = edits.LightingIsAuthoritative;
            // Persist the Cycle toggle only for Acid Fog regions (the only place
            // the editor surfaces it); other types stay null so recall uses the
            // type default and JSON stays clean.
            region.PaletteCycleEnabled = region.FractalType == FractalType.AcidWarp
                ? edits.CycleEnabled
                : (bool?)null;
            region.AutoStartAnimation = edits.AutoStartAnimation ? null : false;   // #256
            // Keep vs clear the two attached assets. Cloned built-ins carry the
            // source's override/watermark forward when kept.
            region.LightingOverride  = edits.KeepLightingOverride  ? source.LightingOverride : null;
            region.EmbeddedWatermark = edits.KeepEmbeddedWatermark ? source.EmbeddedWatermark?.Clone() : null;

            // #1438 — the saved Julia morph path and the audio drive stay with the region too (the
            // audio drive used to be lost on any edit). Both name things of the fractal type, so a
            // re-capture in another type leaves them behind.
            if (region.FractalType == source.FractalType)
            {
                region.MorphPath = FracturingFog.Abstractions.Explore.MorphPath.Clone(source.MorphPath);
                region.AudioBindings = source.AudioBindings;
            }

            // Replace-by-name for an in-place user edit; pure add for a clone
            // (the built-in stays put). When a user region is renamed the old
            // name is removed too.
            if (!cloned)
            {
                var existing = lib.UserRegions.FirstOrDefault(x =>
                    string.Equals(x.Name, edits.OriginalName, StringComparison.OrdinalIgnoreCase));
                if (existing != null) lib.UserRegions.Remove(existing);
            }

            lib.UserRegions.Add(region);
            lib.Save();
            return RegionUpdateResult.Ok(newName, cloned);
        }

        /// <summary>
        /// Region Editor helper — copy a region's stored geometry, quality,
        /// fractal type, and per-engine source identity into a fresh
        /// user-defined <see cref="FractalRegion"/>. Metadata (Name,
        /// Description, animation, curated themes, lighting/watermark) is left
        /// at defaults for the caller to fill from the edit model.
        /// </summary>
        private static FractalRegion CloneRegionGeometry(FractalRegion src) => new()
        {
            CenterX  = src.CenterX,  CenterXLo = src.CenterXLo,
            CenterX2 = src.CenterX2, CenterX3  = src.CenterX3,
            CenterY  = src.CenterY,  CenterYLo = src.CenterYLo,
            CenterY2 = src.CenterY2, CenterY3  = src.CenterY3,
            CenterX4 = src.CenterX4, CenterX5 = src.CenterX5, CenterX6 = src.CenterX6, CenterX7 = src.CenterX7,
            CenterY4 = src.CenterY4, CenterY5 = src.CenterY5, CenterY6 = src.CenterY6, CenterY7 = src.CenterY7,
            CenterExactX = src.CenterExactX, CenterExactY = src.CenterExactY, CenterExactBits = src.CenterExactBits,   // #1832
            Zoom = src.Zoom,
            ZoomLog10 = src.ZoomLog10,   // #1836
            Iterations = src.Iterations,
            FractalType = src.FractalType,
            QualityPreset = src.QualityPreset,
            RegionType = RegionType.UserDefined,
            UserEquationName = src.UserEquationName,
            SandboxName      = src.SandboxName,
            UserBulbName     = src.UserBulbName,
            UserBulbSource   = src.UserBulbSource,
            UserBulbLanguageVersion = src.UserBulbLanguageVersion,   // #1100
            UserBulbCameraDistance = src.UserBulbCameraDistance,
            UserBulbCameraTheta    = src.UserBulbCameraTheta,
            UserBulbCameraPhi      = src.UserBulbCameraPhi,
            UserBulbLightTheta     = src.UserBulbLightTheta,
            UserBulbLightPhi       = src.UserBulbLightPhi,
            // Preserve the captured snapshots on a metadata-only edit (no
            // recapture) — otherwise renaming/retagging a region silently drops
            // its per-family params and Relief 3D view.
            Params   = src.Params,
            Relief3D = src.Relief3D,
        };

        /// <inheritdoc/>
        public RegionExportResult ExportUserRegionsToFile(string path)
            => ExportRegions(FractalRegionLibrary.Instance.UserRegions, path);

        /// <inheritdoc/>
        public RegionExportResult ExportRegionToFile(string regionName, string path)
        {
            var region = FractalRegionLibrary.Instance.UserRegions
                .FirstOrDefault(r => string.Equals(r.Name, regionName, StringComparison.Ordinal));
            if (region == null) return new RegionExportResult(0, 0, "Only regions you saved can be exported.");
            if (region.FractalType is FractalType.UserEquation or FractalType.UserBulb)
                return new RegionExportResult(0, 0, "A regions file does not carry the text of a User Equation or User Bulb. " +
                    "Export the region and its formula together from the Library instead.");
            return ExportRegions(new[] { region }, path);
        }

        private static RegionExportResult ExportRegions(IEnumerable<FractalRegion> source, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return new RegionExportResult(0, 0, "Empty path.");

            try
            {
                // Skip UserEquation + UserBulb — their source isn't portable
                // via a plain regions JSON (UserEquation references by name
                // only, UserBulb embeds source useless without the surrounding
                // compile pipeline). Matches legacy MainForm.OnExportRegionsClick.
                var userRegions = source
                    .Where(r => r.FractalType != FractalType.UserEquation
                             && r.FractalType != FractalType.UserBulb)
                    .ToList();
                if (userRegions.Count == 0)
                    return new RegionExportResult(0, 0, "No exportable custom regions.");

                var sandboxNames = userRegions
                    .Where(r => r.FractalType == FractalType.Sandbox && !string.IsNullOrWhiteSpace(r.SandboxName))
                    .Select(r => r.SandboxName!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var sandboxEquations = new List<SandboxEquationEntry>();
                foreach (var name in sandboxNames)
                {
                    var entry = SandboxEquationStore.Instance.GetByName(name);
                    if (entry != null)
                        sandboxEquations.Add(new SandboxEquationEntry
                        {
                            Name = entry.Name,
                            Source = entry.Source,
                            Promoted = entry.Promoted,
                            LanguageVersion = entry.LanguageVersion,   // #1088
                        });
                }

                var bundle = new RegionExportBundle
                {
                    Version = 2,
                    Regions = userRegions,
                    SandboxEquations = sandboxEquations,
                };

                var opts = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(path, JsonSerializer.Serialize(bundle, opts));
                return new RegionExportResult(userRegions.Count, sandboxEquations.Count, null);
            }
            catch (Exception ex)
            {
                return new RegionExportResult(0, 0, ex.Message);
            }
        }

        /// <inheritdoc/>
        public RegionImportResult ImportRegionsFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return new RegionImportResult(0, 0, 0, "Empty path.");
            if (!File.Exists(path))
                return new RegionImportResult(0, 0, 0, "File does not exist.");

            List<FractalRegion>? imported;
            List<SandboxEquationEntry>? importedSandbox = null;

            try
            {
                string text = FracturingFog.Abstractions.ImportedJson.ReadFile(path);
                string trimmed = text.TrimStart();
                if (trimmed.StartsWith("{"))
                {
                    var bundle = JsonSerializer.Deserialize<RegionExportBundle>(text);
                    imported = bundle?.Regions;
                    importedSandbox = bundle?.SandboxEquations;
                }
                else
                {
                    imported = JsonSerializer.Deserialize<List<FractalRegion>>(text);
                }
            }
            catch (Exception ex)
            {
                return new RegionImportResult(0, 0, 0, ex.Message);
            }

            if (imported == null || imported.Count == 0)
                return new RegionImportResult(0, 0, 0, "File contains no region entries.");

            int sandboxAdded = 0;
            if (importedSandbox != null && importedSandbox.Count > 0)
            {
                SandboxEquationStore.Instance.Load();
                foreach (var eq in importedSandbox)
                {
                    if (eq == null || string.IsNullOrWhiteSpace(eq.Name)) continue;
                    if (SandboxEquationStore.Instance.GetByName(eq.Name) != null) continue;
                    SandboxEquationStore.Instance.Equations.Add(new SandboxEquationEntry
                    {
                        Name = eq.Name,
                        Source = eq.Source ?? string.Empty,
                        Promoted = eq.Promoted,
                        LanguageVersion = eq.LanguageVersion,   // #1088 — an old bundle is version 1
                    });
                    sandboxAdded++;
                }
                if (sandboxAdded > 0)
                {
                    SandboxEquationStore.Instance.UpgradeLegacyEntries(persist: false);   // #1088
                    SandboxEquationStore.Instance.Save();
                }
            }

            int added = 0, skipped = 0;
            foreach (var region in imported)
            {
                if (string.IsNullOrWhiteSpace(region.Name)) { skipped++; continue; }
                region.RegionType = RegionType.UserDefined;
                // #27 Phase 0 — mark cross-user imports untrusted so applying a
                // raw-C# UserEquation/UserBulb source stamps ExternalFile and the
                // gate refuses it. NB: the flag is runtime-only ([JsonIgnore]);
                // once persisted into the user's own regions.json it is treated
                // as a trusted local region on the next launch. Phases 1-3 remove
                // the raw-C# path entirely and close that reload gap.
                region.ExternalOrigin = true;
                if (FractalRegionLibrary.Instance.FindByName(region.Name) != null)
                {
                    skipped++;
                    continue;
                }
                FractalRegionLibrary.Instance.UserRegions.Add(region);
                added++;
            }

            if (added > 0) FractalRegionLibrary.Instance.Save();
            return new RegionImportResult(added, skipped, sandboxAdded, null);
        }

        /// <inheritdoc/>
        public ThemeExportResult ExportUserThemesToFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return new ThemeExportResult(0, "Empty path.");

            try
            {
                // Force a reload so the export reflects whatever's currently on
                // disk (the user may have imported / edited since launch).
                UserColorThemeLibrary.Instance.Load();
                var themes = UserColorThemeLibrary.Instance.Themes;
                if (themes.Count == 0)
                    return new ThemeExportResult(0, "No user themes to export.");

                // Reuse the library's own serializer options so the file is
                // byte-identical to colorthemes.json (a re-import round-trips).
                string json = JsonSerializer.Serialize(themes, UserColorThemeLibrary.BuildJsonOptions());
                File.WriteAllText(path, json);
                return new ThemeExportResult(themes.Count, null);
            }
            catch (Exception ex)
            {
                return new ThemeExportResult(0, ex.Message);
            }
        }

        /// <inheritdoc/>
        public ThemeImportResult ImportThemesFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return new ThemeImportResult(0, 0, "Empty path.");
            if (!File.Exists(path))
                return new ThemeImportResult(0, 0, "File does not exist.");

            List<ColorThemeData>? imported;
            try
            {
                string text = FracturingFog.Abstractions.ImportedJson.ReadFile(path);
                // Root shape decides: '[' = the library form ExportUserThemesToFile
                // writes, anything else = one bare theme object (what the Asset
                // Manager's per-row export produces). Accepting both means a
                // single-theme export round-trips through this importer.
                if (text.TrimStart().StartsWith("["))
                {
                    imported = JsonSerializer.Deserialize<List<ColorThemeData>>(
                        text, UserColorThemeLibrary.BuildJsonOptions());
                }
                else
                {
                    var one = JsonSerializer.Deserialize<ColorThemeData>(
                        text, UserColorThemeLibrary.BuildJsonOptions());
                    imported = one == null ? null : new List<ColorThemeData> { one };
                }
            }
            catch (Exception ex)
            {
                return new ThemeImportResult(0, 0, ex.Message);
            }

            if (imported == null || imported.Count == 0)
                return new ThemeImportResult(0, 0, "File contains no theme entries.");

            // Merge against the current on-disk library; skip dups by name.
            UserColorThemeLibrary.Instance.Load();
            int added = 0, skipped = 0;
            foreach (var theme in imported)
            {
                if (theme == null || string.IsNullOrWhiteSpace(theme.Name)) { skipped++; continue; }
                if (UserColorThemeLibrary.Instance.Themes
                        .Any(t => t.Name.Equals(theme.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    skipped++;
                    continue;
                }
                theme.Category = "User";
                UserColorThemeLibrary.Instance.Themes.Add(theme);
                added++;
            }

            if (added > 0)
            {
                UserColorThemeLibrary.Instance.Save();
                ColorPalette.RebuildUserPalettes();
            }
            return new ThemeImportResult(added, skipped, null);
        }

        /// <inheritdoc/>
        public bool DeleteTheme(string themeName)
        {
            if (string.IsNullOrWhiteSpace(themeName)) return false;
            // Remove() only touches the user library; built-in/algorithmic
            // themes aren't in it, so it returns false for those (the host
            // surfaces a friendly "built-in cannot be deleted" message).
            return UserColorThemeLibrary.Instance.Remove(themeName);
        }

        /// <inheritdoc/>
        public IReadOnlyList<string> EnumerateSlideshowRegionNames()
        {
            var list = new List<string>();
            foreach (var r in FractalRegionLibrary.Instance.AllSlideshowRegions)
                list.Add(r.Name);
            return list;
        }

        /// <inheritdoc/>
        public double GetRegionZoom(string regionName)
        {
            var r = FindSlideshowRegion(regionName);
            return r?.Zoom ?? 0.0;
        }

        /// <inheritdoc/>
        public string GetRegionFractalTypeName(string regionName)
        {
            var r = FindSlideshowRegion(regionName);
            return r?.FractalType.ToString() ?? string.Empty;
        }

        /// <inheritdoc/>
        public string GetRegionQualityPresetName(string regionName)
        {
            var r = FindSlideshowRegion(regionName);
            return r?.QualityPreset?.Name ?? string.Empty;
        }

        /// <inheritdoc/>
        public IReadOnlyList<string> GetRegionCuratedThemes(string regionName)
        {
            var r = FindSlideshowRegion(regionName);
            return r?.CuratedThemes is { Count: > 0 } c ? c.ToArray() : Array.Empty<string>();
        }

        private static FractalRegion? FindSlideshowRegion(string regionName)
        {
            if (string.IsNullOrEmpty(regionName)) return null;
            foreach (var r in FractalRegionLibrary.Instance.All)
                if (string.Equals(r.Name, regionName, StringComparison.Ordinal))
                    return r;
            foreach (var r in FractalRegionLibrary.Instance.AllSlideshowRegions)
                if (string.Equals(r.Name, regionName, StringComparison.Ordinal))
                    return r;
            return null;
        }

        /// <inheritdoc/>
        public IReadOnlyList<string> EnumerateThemeNamesForZoom(double zoom)
            => ColorPalette.GetPaletteNamesForZoom(zoom);

        /// <inheritdoc/>
        public uint[]? RenderThemeOffscreen(string themeName, int width, int height)
        {
            if (_renderHost == null || string.IsNullOrEmpty(themeName)) return null;
            var map = ColorPalette.GetPaletteByName(themeName);
            if (map == null) return null;
            // Forward the caller's dims so the alt path can resize its
            // buffer to match the slideshow's snapshot — without this the
            // FadeAsync length check fails and the engine hard-cuts.
            return _renderHost.RecolorActiveToBuffer(map, width, height);
        }

        /// <inheritdoc/>
        public uint[]? RenderThemeOffscreenDef(ColorThemeDef def, int width, int height)
        {
            if (_renderHost == null || def == null) return null;
            var map = BuildColorMap(def);
            if (map == null) return null;
            return _renderHost.RecolorActiveToBuffer(map, width, height);
        }

        /// <inheritdoc/>
        public uint[]? RenderRegionOffscreenDef(string regionName, ColorThemeDef def, int width, int height)
        {
            var region = ResolveRegion(regionName);
            if (region == null || def == null || width <= 0 || height <= 0) return null;
            var map = BuildColorMap(def);
            if (map == null) return null;
            return RenderRegionOffscreenWithMap(regionName, region, map, width, height);
        }

        /// <inheritdoc/>
        public uint[]? RenderRegionOffscreen(string regionName, string themeName, int width, int height)
        {
            var region = ResolveRegion(regionName);
            if (region == null || width <= 0 || height <= 0) return null;
            var map = ColorPalette.GetPaletteByName(themeName);
            if (map == null) return null;
            return RenderRegionOffscreenWithMap(regionName, region, map, width, height);
        }

        /// <inheritdoc/>
        public uint[]? RenderRegionThumbnail(string regionName, string? themeName, ColorThemeDef? def, int width, int height)
            => RenderRegionThumbnail(regionName, themeName, def, width, height, System.Threading.CancellationToken.None);

        /// <summary>#2111 — the same, given up (null) when <paramref name="ct"/> is cancelled: a list of pictures
        /// must not wait minutes for one deep region.</summary>
        public uint[]? RenderRegionThumbnail(string regionName, string? themeName, ColorThemeDef? def, int width, int height,
                                             System.Threading.CancellationToken ct)
        {
            var region = ResolveRegion(regionName);
            if (region == null || width <= 0 || height <= 0) return null;
            var map = def != null ? BuildColorMap(def)
                    : themeName != null ? ColorPalette.GetPaletteByName(themeName)
                    : null;
            if (map == null) return null;
            return RenderRegionWithMap(regionName, region, map, width, height, ct);
        }

        // Deeper regions take too long for a picture that follows every edit.
        private const double PreviewMaxZoom = 1e12;

        /// <inheritdoc/>
        public IReadOnlyList<string> ThemePreviewRegions(ColorThemeDef def)
        {
            if (BuildColorMap(def) is not { } map) return Array.Empty<string>();
            var live = _renderHost?.ViewState.FractalType ?? FractalType.Mandelbrot;
            var suits = new Dictionary<FractalType, bool>();
            bool Suits(FractalType t)
            {
                if (!suits.TryGetValue(t, out bool yes))
                    suits[t] = yes = t is not (FractalType.UserEquation or FractalType.Sandbox or FractalType.UserBulb) && ColorPalette.IsCompatible(map, t)
                        // Gate colours: only where there are outcomes to colour.
                        && (def.Kind != ColorThemeKindDef.Categorical || t is FractalType.ChaoticBilliard or FractalType.BilliardRays || TwoChannelThemes.HasOutcomes(t));
                return yes;
            }
            return FractalRegionLibrary.Instance.All.Where(r => r.Zoom <= PreviewMaxZoom && Suits(r.FractalType))
                .OrderBy(r => r.FractalType == live ? 0 : r.FractalType == FractalType.Mandelbrot ? 1 : 2)
                .Select(r => r.Name).ToList();
        }

        /// <inheritdoc/>
        public uint[]? RenderThemePreview(string regionName, ColorThemeDef def, int width, int height, System.Threading.CancellationToken ct)
        {
            var px = RenderRegionThumbnail(regionName, null, def, width, height, ct);
            if (px != null)
                FracturingFog.Imaging.PosterRenderer.ApplyBrightnessContrastGamma(px, px.Length, def.Brightness ?? 0, def.Contrast ?? 0, 0);
            return px;
        }

        // Region off-screen render with a given colour map (region thumbnails,
        // Video Zoom From / To cards #2083).
        private uint[]? RenderRegionWithMap(string regionName, FractalRegion region, IColorMap map, int width, int height,
                                            System.Threading.CancellationToken ct = default)
        {
            // Mandelbrot already renders on a private MandelbrotCalculator.
            if (region.FractalType == FractalType.Mandelbrot)
                return RenderRegionOffscreenWithMap(regionName, region, map, width, height, ct);

            // Source-compiled types compile on the LIVE host (LoadRegionFractalParams)
            // — can't be done in isolation; the caller skips the check.
            if (region.FractalType is FractalType.UserEquation or FractalType.Sandbox or FractalType.UserBulb)
                return null;

            try
            {
                // Scratch params: the live params (globals the region doesn't carry)
                // with the region's family params applied authoritatively — what
                // ApplyRegion would produce, without mutating the live object.
                var p = _renderHost?.ViewState.FractalParameters?.Clone() ?? new FractalParameters();
                p.DomainWarpEnabled = false;
                region.ApplyFamilyParams(p);

                var quality = region.QualityPreset ?? QualityPreset.Standard;
                double zoom = region.Zoom > 0 ? region.Zoom : 1.0;
                var req = new FracturingFog.Imaging.PosterRequest
                {
                    Width = width, Height = height,
                    CenterX = region.CenterX, CenterXLo = region.CenterXLo,
                    CenterX2 = region.CenterX2, CenterX3 = region.CenterX3,
                    CenterY = region.CenterY, CenterYLo = region.CenterYLo,
                    CenterY2 = region.CenterY2, CenterY3 = region.CenterY3,
                    CenterX4 = region.CenterX4, CenterX5 = region.CenterX5, CenterX6 = region.CenterX6, CenterX7 = region.CenterX7,
                    CenterY4 = region.CenterY4, CenterY5 = region.CenterY5, CenterY6 = region.CenterY6, CenterY7 = region.CenterY7,
                    Zoom = zoom,
                    MaxIterations = RegionIterations(region) is > 0 and int ri ? ri : quality.ComputeIterations(zoom),
                    FractalType = region.FractalType,
                    ColorMap = map,
                    Quality = quality,
                    FractalParameters = p,
                };
                // Fresh private calculator (the batch / poster factory) — no live
                // instance, so no cancel / resize / state race with the live view.
                var calc = FracturingFog.Imaging.PosterRenderer.BuildCaptureCalculator(req, width, height);
                if (calc == null) return null;
                calc.Calculate(ct);
                if (ct.IsCancellationRequested) return null;
                var src = calc.ColorBuffer;
                int n = width * height;
                if (src == null || src.Length < n) return null;
                var copy = new uint[n];
                Array.Copy(src, copy, n);
                return copy;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// #2083: thumbnail for a Video Zoom From / To card, with the live colour map.
        /// A region renders with its own type, parameters and iterations; a point
        /// (classic, current view, typed coordinates) renders the live fractal type
        /// and parameters there. Private calculator, like the region thumbnails.
        /// </summary>
        public uint[]? RenderVideoZoomThumbnail(
            FracturingFog.UI.Avalonia.ViewModels.VideoZoomThumbRequest req, int width, int height)
        {
            if (req == null || width <= 0 || height <= 0 || _renderHost == null) return null;
            var map = _renderHost.ActiveAltCalculator?.ColorMap ?? _renderHost.ColorMap;
            if (map == null) return null;
            if (req.RegionName != null)
            {
                var region = ResolveRegion(req.RegionName);
                return region == null ? null : RenderRegionWithMap(req.RegionName, region, map, width, height);
            }
            try
            {
                var vs = _renderHost.ViewState;
                if (vs.FractalType is FractalType.UserEquation or FractalType.Sandbox or FractalType.UserBulb) return null;
                var pt = req.Point;
                double zoom = pt.Zoom > 0 ? pt.Zoom : 1.0;
                var quality = QualityPreset.Standard;
                foreach (var q in QualityPreset.All)
                {
                    if (q.Tier >= QualityTier.Extreme) continue;
                    if (q.ZoomMax >= zoom) { quality = q; break; }
                }
                IFractalCalculator? calc;
                if (vs.FractalType == FractalType.Mandelbrot)
                {
                    // The poster factory has no Mandelbrot entry (it renders on a
                    // private MandelbrotCalculator, like the region thumbnails).
                    var mc = new MandelbrotCalculator(width, height)
                    {
                        CenterX = pt.CXHi, CenterXLo = pt.CXLo, CenterX2 = pt.CX2, CenterX3 = pt.CX3,
                        CenterY = pt.CYHi, CenterYLo = pt.CYLo, CenterY2 = pt.CY2, CenterY3 = pt.CY3,
                        Zoom = zoom,
                        MaxIterations = quality.ComputeIterations(zoom),
                        ColorMap = CategoryThemes.With(map, vs.FractalParameters),   // #2267
                        Quality = quality,
                    };
                    mc.Calculate(System.Threading.CancellationToken.None);
                    return CopyThumb(mc.ColorBuffer, width, height);
                }
                var p = vs.FractalParameters?.Clone() ?? new FractalParameters();
                p.DomainWarpEnabled = false;
                var pr = new FracturingFog.Imaging.PosterRequest
                {
                    Width = width, Height = height,
                    CenterX = pt.CXHi, CenterXLo = pt.CXLo, CenterX2 = pt.CX2, CenterX3 = pt.CX3,
                    CenterY = pt.CYHi, CenterYLo = pt.CYLo, CenterY2 = pt.CY2, CenterY3 = pt.CY3,
                    Zoom = zoom,
                    MaxIterations = quality.ComputeIterations(zoom),
                    FractalType = vs.FractalType,
                    ColorMap = map,
                    Quality = quality,
                    FractalParameters = p,
                };
                calc = FracturingFog.Imaging.PosterRenderer.BuildCaptureCalculator(pr, width, height);
                if (calc == null) return null;
                calc.Calculate(System.Threading.CancellationToken.None);
                return CopyThumb(calc.ColorBuffer, width, height);
            }
            catch
            {
                return null;
            }
        }

        private static uint[]? CopyThumb(uint[]? src, int width, int height)
        {
            int n = width * height;
            if (src == null || src.Length < n) return null;
            var copy = new uint[n];
            Array.Copy(src, copy, n);
            return copy;
        }

        /// <summary>
        /// #2075: renders <paramref name="p"/> for <paramref name="type"/> off-screen (the
        /// Generative form's preset gallery). It uses the live view's centre and zoom when
        /// the live type is the same (else the origin at zoom 1) and the live colour map,
        /// so a thumbnail looks like the render would with that preset; standard quality,
        /// on a private calculator (the poster / batch factory), like the region thumbnails.
        /// </summary>
        public uint[]? RenderParamsThumbnail(FractalType type, FractalParameters p, int width, int height)
        {
            if (width <= 0 || height <= 0 || _renderHost == null) return null;
            if (type is FractalType.UserEquation or FractalType.Sandbox or FractalType.UserBulb) return null;
            var vs = _renderHost.ViewState;
            return vs.FractalType == type && vs.Zoom > 0
                ? RenderSmall(type, p, vs.CenterX, vs.CenterY, vs.Zoom, width, height, System.Threading.CancellationToken.None)
                : RenderSmall(type, p, 0, 0, 1, width, height, System.Threading.CancellationToken.None);
        }

        /// <summary>#2494: a User Equation drawn small at a view of its own, in the colours of the live render, for the
        /// Examples picker.</summary>
        public uint[]? RenderEquationThumbnail(FractalParameters p, double centerX, double centerY, double zoom, int width, int height, System.Threading.CancellationToken ct)
            => RenderSmall(FractalType.UserEquation, p, centerX, centerY, zoom, width, height, ct);

        private uint[]? RenderSmall(FractalType type, FractalParameters p, double centerX, double centerY, double zoom, int width, int height,
            System.Threading.CancellationToken ct)
        {
            if (width <= 0 || height <= 0 || _renderHost == null) return null;
            try
            {
                var map = _renderHost.ActiveAltCalculator?.ColorMap ?? _renderHost.ColorMap;
                if (map == null) return null;
                var quality = QualityPreset.Standard;
                var req = new FracturingFog.Imaging.PosterRequest
                {
                    Width = width, Height = height,
                    CenterX = centerX,
                    CenterY = centerY,
                    Zoom = zoom,
                    MaxIterations = quality.ComputeIterations(zoom),
                    FractalType = type,
                    ColorMap = map,
                    Quality = quality,
                    FractalParameters = p,
                };
                var calc = FracturingFog.Imaging.PosterRenderer.BuildCaptureCalculator(req, width, height);
                if (calc == null) return null;
                calc.Calculate(ct);
                ct.ThrowIfCancellationRequested();
                var src = calc.ColorBuffer;
                int n = width * height;
                if (src == null || src.Length < n) return null;
                var copy = new uint[n];
                Array.Copy(src, copy, n);
                return copy;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// #2193: renders a 2D camera track pose off-screen for the camera path editor's
        /// Zoom path mode (camera view and plane overview). The live view's parameters and
        /// colour map when it shows <paramref name="type"/> (else the type's defaults); the
        /// exact centre past log zoom 100 and the log zoom past double, as the scene export
        /// hands them (#2188); a turned pose renders the square canvas and resamples it
        /// (View2DRotation), as the export does. Quality: the first tier deep enough.
        /// </summary>
        public uint[]? RenderView2DPose(FractalType type, View2DPose pose, int width, int height)
        {
            if (width <= 0 || height <= 0 || _renderHost == null) return null;
            try
            {
                var vs = _renderHost.ViewState;
                bool same = vs.FractalType == type;
                var map = _renderHost.ActiveAltCalculator?.ColorMap ?? _renderHost.ColorMap;
                if (map == null) return null;
                var p = same ? vs.FractalParameters?.Clone() ?? new FractalParameters() : new FractalParameters();
                p.Relief2DEnabled = false;   // a 2D track shot is a flat render
                bool rotated = pose.IsRotated;
                int d = rotated ? FracturingFog.Imaging.View2DRotation.CanvasSize(width, height) : 0;
                int rw = rotated ? d : width, rh = rotated ? d : height;
                double l = rotated ? pose.ZoomLog10 + FracturingFog.Imaging.View2DRotation.CanvasZoomLog10(width, height, d) : pose.ZoomLog10;
                double zoom = FracturingFog.ViewState.ZoomLog.FromLog10(l);
                var quality = FracturingFog.Abstractions.Explore.MinibrotJump.QualityFor(QualityPreset.Standard, zoom);
                var od = pose.Centre.ToDeep();
                var req = new FracturingFog.Imaging.PosterRequest
                {
                    Width = rw, Height = rh,
                    CenterX = od.Re.X0, CenterXLo = od.Re.X1, CenterX2 = od.Re.X2, CenterX3 = od.Re.X3,
                    CenterX4 = od.Re.X4, CenterX5 = od.Re.X5, CenterX6 = od.Re.X6, CenterX7 = od.Re.X7,
                    CenterY = od.Im.X0, CenterYLo = od.Im.X1, CenterY2 = od.Im.X2, CenterY3 = od.Im.X3,
                    CenterY4 = od.Im.X4, CenterY5 = od.Im.X5, CenterY6 = od.Im.X6, CenterY7 = od.Im.X7,
                    Zoom = zoom,
                    CenterExact = l > View2DPose.ExactCentreZoomLog10 ? pose.Centre : null,
                    ZoomLog10 = FracturingFog.ViewState.ZoomLog.BeyondDouble(l) ? l : double.NaN,
                    MaxIterations = quality.ComputeIterationsLog10(l),
                    FractalType = type,
                    ColorMap = map,
                    Quality = quality,
                    FractalParameters = p,
                };
                var px = FracturingFog.Imaging.PosterRenderer.RenderToPixels(req, System.Threading.CancellationToken.None, out int ow, out int oh);
                if (px == null || ow != rw || oh != rh) return null;
                return rotated ? FracturingFog.Imaging.View2DRotation.Resample(px, d, width, height, pose.RotationDeg) : px;
            }
            catch
            {
                return null;
            }
        }

        // #434 — resolve a region by exact name across the main + slideshow libs.
        /// <inheritdoc/>
        public int RescueRegionIterations(string regionName)
        {
            var region = ResolveRegion(regionName);
            // Mandelbrot only: IterationRescue drives a private MandelbrotCalculator.
            if (region == null || region.FractalType != FractalType.Mandelbrot || region.Name == null) return 0;
            if (!_rescueChecked.TryAdd(region.Name, 0)) return 0;   // checked earlier this session
            try
            {
                var quality = region.QualityPreset ?? QualityPreset.Standard;
                int iters = RegionIterations(region) is > 0 and int ri ? ri : quality.ComputeIterations(region.Zoom);
                var probe = new MandelbrotCalculator(96, 54)
                {
                    CenterX = region.CenterX, CenterXLo = region.CenterXLo,
                    CenterX2 = region.CenterX2, CenterX3 = region.CenterX3,
                    CenterY = region.CenterY, CenterYLo = region.CenterYLo,
                    CenterY2 = region.CenterY2, CenterY3 = region.CenterY3,
                    CenterX4 = region.CenterX4, CenterX5 = region.CenterX5, CenterX6 = region.CenterX6, CenterX7 = region.CenterX7,
                    CenterY4 = region.CenterY4, CenterY5 = region.CenterY5, CenterY6 = region.CenterY6, CenterY7 = region.CenterY7,
                    Zoom = region.Zoom,
                    MaxIterations = iters,
                    ColorMap = new HsvPalette(),
                    Quality = quality,
                };
                probe.Calculate(System.Threading.CancellationToken.None);
                if (!IterationRescue.IsAllInSet(probe)) return 0;
                int found = IterationRescue.FindEscapingIterations(probe, IterationRescue.Ceiling, System.Threading.CancellationToken.None);
                if (found <= iters) return 0;
                _rescuedIterations[region.Name] = found;
                return found;
            }
            catch
            {
                return 0;
            }
        }

        private static FractalRegion? ResolveRegion(string regionName)
        {
            if (string.IsNullOrEmpty(regionName)) return null;
            foreach (var r in FractalRegionLibrary.Instance.All)
                if (string.Equals(r.Name, regionName, StringComparison.Ordinal)) return r;
            foreach (var r in FractalRegionLibrary.Instance.AllSlideshowRegions)
                if (string.Equals(r.Name, regionName, StringComparison.Ordinal)) return r;
            return null;
        }

        // #434 — the map-based core shared by the name and def region-render paths.
        private uint[]? RenderRegionOffscreenWithMap(string regionName, FractalRegion region, IColorMap map, int width, int height,
                                                     System.Threading.CancellationToken ct = default)
        {
            if (region == null || map == null || width <= 0 || height <= 0) return null;

            // Non-Mandelbrot: render through the live alt-calculator fleet so
            // the slideshow cross-fade has a real incoming buffer (instead of
            // falling back to fade-to-black or hard cut). ApplyRegion first
            // so source-compiled types (UserEquation / Sandbox / UserBulb) get
            // compiled + FractalParameters populated before Calculate runs.
            if (region.FractalType != FractalType.Mandelbrot)
            {
                if (_renderHost == null) return null;
                ApplyRegion(regionName, _renderHost.ViewState);
                return _renderHost.RenderRegionToBuffer(region, map, width, height);
            }

            var quality = region.QualityPreset ?? QualityPreset.Standard;
            int iters = RegionIterations(region) is > 0 and int ri ? ri : quality.ComputeIterations(region.Zoom);

            var themeParams = new FractalParameters();   // #2267 — the region's theme category colours
            region.ApplyFamilyParams(themeParams);
            try
            {
                var calc = new MandelbrotCalculator(width, height)
                {
                    CenterX = region.CenterX, CenterXLo = region.CenterXLo,
                    CenterX2 = region.CenterX2, CenterX3 = region.CenterX3,
                    CenterY = region.CenterY, CenterYLo = region.CenterYLo,
                    CenterY2 = region.CenterY2, CenterY3 = region.CenterY3,
                    CenterX4 = region.CenterX4, CenterX5 = region.CenterX5, CenterX6 = region.CenterX6, CenterX7 = region.CenterX7,
                    CenterY4 = region.CenterY4, CenterY5 = region.CenterY5, CenterY6 = region.CenterY6, CenterY7 = region.CenterY7,
                    Zoom = region.Zoom,
                    MaxIterations = iters,
                    ColorMap = CategoryThemes.With(map, themeParams),   // #2267
                    Quality = quality,
                };
                calc.Calculate(ct);
                if (ct.IsCancellationRequested) return null;
                var src = calc.ColorBuffer;
                var copy = new uint[src.Length];
                System.Array.Copy(src, copy, src.Length);

                // Relief 3D: the live view applies the heightfield-relief
                // post-pass in FractalRenderHost.UploadProcessedBuffer, but this
                // standalone offscreen render skipped it — so a slideshow
                // cross-fade INTO a relief region blended the FLAT 2D escape-time
                // image and then hard-popped to the 3D relief on commit (and OUT
                // faded away the relief the same way). Reapply the region's saved
                // relief here so the fade carries the same 3D look it commits to.
                // CPU raymarch oracle (no GPU relief kernel on this offscreen
                // path) — one-shot per leg on the engine's background thread.
                var rp = new FractalParameters();
                region.ApplyRelief3DAuthoritative(rp);
                if (rp.Relief2DEnabled
                    && calc is IHeightFieldSource hfs
                    && hfs.SmoothBuffer is { } field && field.Length >= width * height)
                {
                    // #2282 — through the region's height source: this fade frame used the smooth count for every
                    // source, so a region on another one still popped when it was committed.
                    field = FracturingFog.Rendering.Lighting.ReliefHeightField.For(
                        calc, field, (calc as ITrapFieldSource)?.TrapBuffer, width * height, width, height, rp);
                    var reliefDst = new uint[copy.Length];
                    if (rp.Relief2DRaymarch)
                    {
                        // #185 (slice D) — bake the theme ramp so the cross-fade's
                        // relief in-scatter is palette-mapped like the committed
                        // frame. No-op unless VolumePaletteStrength > 0.
                        var rfx = rp.Lighting;
                        FracturingFog.Rendering.Lighting.VolumePaletteBaker.Bake(ref rfx, map);
                        rp.Lighting = rfx;
                        FracturingFog.Rendering.Lighting.HeightfieldRaymarch2D.Render(
                            copy, field, width, height, width, height, rp, reliefDst, out _,
                            // #1255 — same display-res field cap as the committed frame.
                            displayResField: FracturingFog.Rendering.FractalRenderHost.ReliefFieldTracksWindow(region.FractalType, rp));
                    }
                    else
                        FracturingFog.Rendering.Lighting.HeightfieldRelief2D.Apply(
                            copy, reliefDst, field, width, height, rp);
                    return reliefDst;
                }
                return copy;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// On-disk format for region export bundles (Version >= 2). Mirrors
        /// the private nested type in legacy MainForm.cs.
        /// </summary>
        private sealed class RegionExportBundle
        {
            public int Version { get; set; } = 2;
            public List<FractalRegion> Regions { get; set; } = new();
            public List<SandboxEquationEntry> SandboxEquations { get; set; } = new();
        }

        /// <inheritdoc/>
        public string? SerializeThemeJsonByName(string themeName) => ThemeJsonByName(themeName);

        /// <summary>#2506 — <see cref="SerializeThemeJsonByName"/> for the batch, which has no live host.</summary>
        public static string? ThemeJsonByName(string themeName)
        {
            if (string.IsNullOrWhiteSpace(themeName)) return null;
            ColorPalette.LoadUserThemes();
            IColorMap map = ColorPalette.GetPaletteByName(themeName);
            // GetPaletteByName falls back to HsvPalette on miss — only emit
            // the inline payload when the requested name actually matched
            // something. Comparing the resolved map's name to the requested
            // name (case-insensitive) catches that fallback so a client
            // request for an unknown theme does not silently ship "HSV".
            string resolved = ColorPalette.GetStaticName(map);
            if (!string.Equals(resolved, themeName, StringComparison.OrdinalIgnoreCase))
                return null;

            ColorThemeData? data = DataDrivenColorThemes.Export(map);
            if (data == null) return null; // algorithmic theme — server falls back to name lookup
            var opts = new JsonSerializerOptions
            {
                WriteIndented = false,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                Converters = { new FractalTypeJsonConverter(), new JsonStringEnumConverter() },
            };
            return JsonSerializer.Serialize(data, opts);
        }

        /// <inheritdoc/>
        public string? SerializeRegionJsonByName(string regionName)
        {
            if (string.IsNullOrWhiteSpace(regionName)) return null;
            FractalRegion? region = FractalRegionLibrary.Instance.FindByName(regionName);
            if (region == null) return null;

            // Refuse to transport regions whose FractalType is on the server
            // block list — the wire payload would be rejected anyway, and
            // exporting the user's UserBulb source over the network is
            // exactly what the FractalTypeAllowlist guard exists to prevent.
            if (region.FractalType == FractalType.UserEquation ||
                region.FractalType == FractalType.Sandbox ||
                region.FractalType == FractalType.UserBulb)
                return null;

            return SerializeRegionJson(region);
        }

        /// <summary>A region as the server's inline region payload (camelCase, as the wire
        /// carries it). #2200: the live cluster sends the live view this way.</summary>
        public static string SerializeRegionJson(FractalRegion region)
        {
            var opts = new JsonSerializerOptions
            {
                WriteIndented = false,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                Converters = { new FractalTypeJsonConverter(), new JsonStringEnumConverter() },
            };
            return JsonSerializer.Serialize(region, opts);
        }
    }
}
