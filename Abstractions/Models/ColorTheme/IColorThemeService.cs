// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/ColorTheme/IColorThemeService.cs
//
// Bridge between the UI-neutral ColorThemeEditor VM in UI.Avalonia and the
// host's theme registry / user library / JSON+C# serializer (all of which
// currently live in the main FracturingFog WinExe alongside the runtime
// ColorMap classes and the System.Drawing-based code).
//
// The VM speaks only this interface — it never touches ColorPalette,
// DataDrivenColorThemes, UserColorThemeLibrary, or any other host-side
// theme infrastructure directly. The host implements the interface and
// translates between ColorThemeData (System.Drawing) and ColorThemeDef
// (this assembly).

using System.Collections.Generic;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Rendering.Lighting;
using FracturingFog.ViewState;

namespace FracturingFog.Models
{
    /// <summary>Sort/filter mode for a colour-theme combo. Mirrors the WinForms
    /// <c>Controls.ColorComboSortMode</c>. The enum lives in Abstractions (not
    /// the main project's <c>ColorPaletteType</c>) so UI.Avalonia can reference
    /// it; the actual palette-kind names cross the boundary as strings.</summary>
    public enum ThemeSortMode
    {
        /// <summary>Grouped by palette kind with "— {kind} —" headers; alpha within.</summary>
        Default,
        /// <summary>Flat alphabetical across every kind.</summary>
        All,
        /// <summary>Filtered to a single palette kind (see kindFilter), alpha.</summary>
        ByKind,
        /// <summary>Filtered to themes whose required calculator data the active
        /// fractal type supplies — see <c>ColorPalette.IsCompatible</c>. The
        /// compat fractal type is passed alongside in the new
        /// <c>compatFor</c> overload of <see cref="IColorThemeService.EnumerateThemeNames(ThemeSortMode,string?,bool,FractalType?)"/>.
        /// Falls back to the unfiltered grouped list when no compat type is
        /// supplied so callers never see an empty combo.</summary>
        ByFractalCompat,
    }

    /// <summary>Sort/filter mode for a region combo. Mirrors the WinForms
    /// <c>Controls.RegionComboSortMode</c>.</summary>
    public enum RegionSortMode
    {
        /// <summary>Built-ins first (alpha), then user regions (alpha). All fractal types.</summary>
        Default,
        /// <summary>Filtered to a single <see cref="FractalType"/>, built-ins first, alpha.</summary>
        ByFractalType,
    }

    /// <summary>
    /// Host-provided service implementing every theme-registry / serializer
    /// operation the Avalonia ColorThemeEditor needs.
    /// </summary>
    public interface IColorThemeService
    {
        /// <summary>
        /// Display names of every theme available in the host's combined
        /// built-in + user library. Used to populate the editor's Theme
        /// combo box. Order is host's choice (typically library-default).
        /// </summary>
        IReadOnlyList<string> EnumerateThemeNames();

        /// <summary>
        /// Display names of every region available in the host's region
        /// library, in whatever sort order the host currently uses. Used to
        /// populate the editor's Region combo so the user can jump the main
        /// view to an interesting spot before tuning colour.
        /// </summary>
        IReadOnlyList<string> EnumerateRegionNames();

        /// <summary>
        /// Theme names for a colour combo built per <paramref name="mode"/>.
        /// In <see cref="ThemeSortMode.Default"/> the list is grouped by palette
        /// kind with selectable "— {kind} —" header rows (callers must ignore a
        /// selection whose text starts with "—"). <paramref name="kindFilter"/>
        /// is the kind name (from <see cref="EnumerateThemeKinds"/>) used only in
        /// <see cref="ThemeSortMode.ByKind"/>. When <paramref name="editableOnly"/>
        /// is true only themes openable in the editor are listed.
        /// </summary>
        IReadOnlyList<string> EnumerateThemeNames(ThemeSortMode mode, string? kindFilter, bool editableOnly);

        /// <summary>
        /// Compatibility-aware overload. Same semantics as the 3-arg call, but
        /// when <paramref name="mode"/> is
        /// <see cref="ThemeSortMode.ByFractalCompat"/>, the list is filtered to
        /// themes whose required calculator data the
        /// <paramref name="compatFor"/> fractal supplies (e.g. orbit-trap
        /// themes are dropped when compatFor is not Mandelbrot). When
        /// <paramref name="compatFor"/> is null, the call delegates to the
        /// 3-arg overload (back-compat — same result as Default mode).
        /// Default implementation ignores the compat hint so legacy
        /// implementations keep compiling; the host implementation overrides.
        /// </summary>
        IReadOnlyList<string> EnumerateThemeNames(
            ThemeSortMode mode, string? kindFilter, bool editableOnly, FractalType? compatFor)
            => EnumerateThemeNames(mode, kindFilter, editableOnly);

        /// <summary>Display names of every palette kind, in enum order. Used to
        /// build the per-kind entries of the theme combo's right-click sort
        /// menu (the kind enum itself is main-project-only).</summary>
        IReadOnlyList<string> EnumerateThemeKinds();

        /// <summary>#2058 — every theme with its kind, category, description,
        /// compatibility with <paramref name="compatFor"/> (true for all when
        /// null) and a sampled colour swatch, for the gallery picker. Flat,
        /// ordinal-alphabetical. Default: none (hosts without a library).</summary>
        IReadOnlyList<ThemeInfo> EnumerateThemeInfos(FractalType? compatFor) => System.Array.Empty<ThemeInfo>();

        /// <summary>#2514 — what Warp does to a theme's swatch: <paramref name="phases"/> strips of
        /// <paramref name="samples"/> colours (0xAARRGGBB), one after the other, over one turn. Null when it cannot be told.</summary>
        uint[]? SampleWarp(string theme, int samples, int phases) => null;

        /// <summary>#2068 — <paramref name="samples"/> ARGB colours along the
        /// theme's palette (0 → 1), built from <paramref name="def"/> the same
        /// way the renderer builds it (space, curve, transfer, gamma). Drives
        /// the editor's gradient bar and its pixel histogram. Null when the host
        /// cannot build a colour map (the editor then blends the stops itself).</summary>
        uint[]? SampleThemeStrip(ColorThemeDef def, int samples) => null;

        /// <summary>#2266 — the 2D palette of a Bivariate theme as <paramref name="size"/> x
        /// <paramref name="size"/> ARGB colours, top row first (second channel 1), left column first
        /// (first channel 0). Null for another kind, or when the host cannot build the theme.</summary>
        uint[]? SampleThemeSquare(ColorThemeDef def, int size) => null;

        /// <summary>#2058 — name of the colour map the renderer is using now
        /// (also when no theme has been picked this session), or null.</summary>
        string? GetActiveThemeName() => null;

        /// <summary>
        /// Region names for a region combo built per <paramref name="mode"/>.
        /// The list always begins with a selectable "— select region —"
        /// placeholder (callers must ignore a selection starting with "—").
        /// <paramref name="typeFilter"/> applies only in
        /// <see cref="RegionSortMode.ByFractalType"/>.
        /// </summary>
        IReadOnlyList<string> EnumerateRegionNames(RegionSortMode mode, FractalType typeFilter);

        /// <summary>#2111 — every region with its fractal type and whether it ships with the app, for the
        /// Control Center's region cards. Default: none (hosts without a library).</summary>
        IReadOnlyList<RegionInfo> EnumerateRegionInfos() => System.Array.Empty<RegionInfo>();

        /// <summary>#2111 — a small picture of the named region as PNG bytes, from the cache beside the region
        /// library or rendered now (call it off the UI thread). The cache is keyed by the region's content, so an
        /// edited or re-saved region gets a new picture. Null when the region cannot be rendered on its own (the
        /// types compiled from your source text) or takes too long.</summary>
        byte[]? GetRegionThumbnailPng(string regionName) => null;

        /// <summary>#2515 — regions a small picture of <paramref name="def"/> can be made of: types its colours suit
        /// and that render on their own, not too deep. Those of the type on show come first.</summary>
        IReadOnlyList<string> ThemePreviewRegions(ColorThemeDef def) => System.Array.Empty<string>();

        /// <summary>#2515 — the named region in the colours of <paramref name="def"/>, its brightness and contrast
        /// included, without touching the live view. Call it off the UI thread. Null when it cannot be rendered, or when
        /// <paramref name="ct"/> ends it.</summary>
        uint[]? RenderThemePreview(string regionName, ColorThemeDef def, int width, int height, System.Threading.CancellationToken ct) => null;

        /// <summary>
        /// Load a theme by name and return its UI-neutral definition.
        /// Returns null when the theme is a hand-coded class that exposes
        /// no editable parameters (the editor disables Apply / Save / Export
        /// for these).
        /// </summary>
        ColorThemeDef? LoadTheme(string themeName);

        /// <summary>True if a theme with this name already exists in the
        /// user library (used to confirm overwrite on Save).</summary>
        bool ThemeExistsInLibrary(string name);

        /// <summary>Persist the given definition to the user theme library.</summary>
        void SaveToLibrary(ColorThemeDef def);

        /// <summary>Serialize the definition to JSON exactly as the user
        /// library does (so a re-import is byte-identical).</summary>
        string SerializeJson(ColorThemeDef def);

        /// <summary>Generate a concrete-class C# source file equivalent to
        /// this theme (drop-in replacement for the data-driven runtime).</summary>
        string GenerateCSharp(ColorThemeDef def);

        /// <summary>
        /// Resolve <paramref name="regionName"/> through the host region library
        /// and stamp its centre / zoom / fractal type / per-engine parameters
        /// into <paramref name="state"/>. Returns true when the region was
        /// found and applied. The caller is responsible for triggering a render.
        /// </summary>
        bool ApplyRegion(string regionName, FractalViewState state);

        /// <summary>
        /// When true, region recall does NOT change the Relief 3D state — the
        /// user's current relief stays on/off regardless of the region's saved
        /// setting ("Lock Relief 3D"). When false (default), region recall
        /// applies the region's Relief 3D authoritatively: on (with saved knobs)
        /// for a relief region, off for a plain region. Mirrors the UI checkbox.
        /// </summary>
        bool RegionReliefLocked { get; set; }

        /// <summary>
        /// Build the colour map named <paramref name="themeName"/> and push it
        /// onto the host's active render host. Returns true on success.
        /// Implementations need a concrete reference to the render host —
        /// passed in via the host service's constructor at bootstrap time.
        /// </summary>
        bool ApplyTheme(string themeName);

        /// <summary>
        /// Look up the bundled Lighting &amp; FX preset attached to the named
        /// theme. Returns <c>true</c> + the materialised <see cref="LightingFxData"/>
        /// when the theme exists, lives in the user library (built-in C# themes
        /// don't carry presets), and has a non-null <c>LightingPreset</c>.
        /// Returns <c>false</c> on any miss — the caller should leave its
        /// active lighting block untouched. Phase 24.
        /// </summary>
        bool TryGetThemeLightingPreset(string themeName, out LightingFxData lighting);

        /// <summary>
        /// Persist <paramref name="lighting"/> as the bundled Lighting &amp; FX
        /// preset on the named user theme. Returns <c>true</c> when the theme
        /// is in the user library (built-in C# themes are not editable — the
        /// caller should surface a friendly "save as a user theme first"
        /// message in that case). Phase 9b/24b — preset author UI hook.
        /// </summary>
        bool SaveLightingPresetToTheme(string themeName, in LightingFxData lighting);

        /// <summary>
        /// Clear the bundled Lighting &amp; FX preset on the named user
        /// theme. Returns <c>true</c> when a preset was present + removed.
        /// Phase 9b/24b — companion to <see cref="SaveLightingPresetToTheme"/>.
        /// </summary>
        bool ClearLightingPresetOnTheme(string themeName);

        /// <summary>
        /// Look up the per-region Lighting &amp; FX override attached to the
        /// named region. Returns <c>true</c> + the materialised
        /// <see cref="LightingFxData"/> when the region exists and has a
        /// non-null <c>LightingOverride</c>. Returns <c>false</c> on any
        /// miss — the caller should leave its active lighting block alone.
        /// Phase 10b — pairs with <see cref="ApplyRegion"/>: the caller decides
        /// when (and whether) to honour the override based on its lock state.
        /// </summary>
        bool TryGetRegionLightingOverride(string regionName, out LightingFxData lighting);

        /// <summary>
        /// VLAO audit #295 — does the named region want its lighting applied
        /// authoritatively? True when the region's
        /// <c>LightingIsAuthoritative</c> flag is set: on recall a null
        /// <c>LightingOverride</c> should reset lighting to stock defaults
        /// (portability) rather than inheriting the ambient app state. False for
        /// legacy regions and unknown names. Pairs with
        /// <see cref="TryGetRegionLightingOverride"/>: the caller applies the
        /// override when present, else resets to default when this is true.
        /// </summary>
        bool GetRegionLightingIsAuthoritative(string regionName);

        /// <summary>
        /// Persist the current view state as a new user region under the given
        /// name. Returns true on success. Implementations write through to the
        /// host's region library (built-in regions are never overwritten —
        /// the host should pop a friendly error and bail in that case).
        /// </summary>
        /// <param name="morphPath">#1438 — the Julia morph path to keep with the region, or null.</param>
        bool SaveCurrentAsRegion(string regionName, FractalViewState state, WatermarkDef? embeddedWatermark = null, string? animationName = null, System.Collections.Generic.IReadOnlyList<FracturingFog.Audio.AudioParamBinding>? audioBindings = null,
            System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Explore.MorphPathStep>? morphPath = null);

        /// <summary>#1438 — the Julia morph path saved with a region, or null without a usable one.</summary>
        System.Collections.Generic.IReadOnlyList<FracturingFog.Abstractions.Explore.MorphPathStep>? GetRegionMorphPath(string regionName) => null;

        /// <summary>#268 — the named region's saved audio→param modulation
        /// bindings, or null when the region doesn't exist or carries none. Looked
        /// up on region-recall so the shell can hydrate the audio modulation
        /// manager before it re-registers animators.</summary>
        System.Collections.Generic.IReadOnlyList<FracturingFog.Audio.AudioParamBinding>? GetRegionAudioBindings(string regionName);

        /// <summary>Look up the watermark embedded into a saved region, if any.
        /// Returns null when the region doesn't exist or has no embedded
        /// watermark. Used by the shell on region-jump to push
        /// MainViewModel.RegionEmbeddedWatermark so the precedence resolver
        /// picks it up on the next render.</summary>
        WatermarkDef? GetRegionEmbeddedWatermark(string regionName);

        /// <summary>Animation Roadmap Phase 3 — name of the AnimationData
        /// asset attached to the named region, or null when the region
        /// doesn't exist or carries no animation. Looked up on every
        /// region-recall so the shell can populate the shared animation
        /// bus.</summary>
        string? GetRegionAnimationName(string regionName);

        /// <summary>When the named region opted into "use curated theme(s) only",
        /// resolve the first curated theme name that still exists in the library.
        /// Returns true + that name so the shell can apply it on recall; false
        /// (with an empty out) when the region doesn't exist, the flag is off, or
        /// no curated entry resolves — in which case recall leaves the active
        /// theme untouched.</summary>
        bool TryGetRegionCuratedThemeToApply(string regionName, out string themeName);

        /// <summary>Per-region palette-cycling (LUT rotation) preference. Returns
        /// the region's saved toggle, or null when the region doesn't exist or
        /// carries no opinion (legacy). On recall the shell honours a non-null
        /// value over the toolbar Cycle button, falling back to the type default
        /// (cycle on for Acid Fog / <see cref="FractalType.AcidWarp"/>) when null.</summary>
        bool? GetRegionCycleEnabled(string regionName);

        /// <summary>#256 — whether the region's animation starts by itself when the user opens the region.</summary>
        bool GetRegionAutoStartAnimation(string regionName) => true;

        /// <summary>#2496 — a region at its own view as pixels (0xAARRGGBB), in the theme of that name. Null when it
        /// cannot be drawn on its own, or <paramref name="ct"/> ends it.</summary>
        uint[]? RenderRegionPicture(string regionName, string themeName, int width, int height, System.Threading.CancellationToken ct) => null;

        /// <summary>Animation Roadmap Phase 3 — fetch a saved animation
        /// asset by name. Returns null when the library has no entry by
        /// that name. Used by the shared animation bus host to resolve a
        /// region's attached animation into runtime animators.</summary>
        AnimationData? GetAnimation(string animationName);

        /// <summary>Animation Roadmap Phase 3c — display names of every
        /// animation in the library (built-in seed + user). Used by the
        /// Save Region dialog's Animation dropdown and the Animation
        /// Editor's Load combo.</summary>
        IReadOnlyList<string> EnumerateAnimationNames();

        /// <summary>Animation Roadmap Phase 3c — true if an animation with
        /// this name already exists (case-insensitive). Used by the editor
        /// to confirm overwrite before <see cref="SaveAnimation"/>.</summary>
        bool AnimationExistsInLibrary(string animationName);

        /// <summary>Animation Roadmap Phase 3c — persist the given asset to
        /// the user library. Replaces by case-insensitive name. Returns
        /// true on success.</summary>
        bool SaveAnimation(AnimationData animation);

        // ── Scene Engine Roadmap Phase S5 — Scene asset persistence ───────────
        // The Scene Editor VM (UI.Avalonia) reaches SceneLibrary (Engine) only
        // through these, exactly as the Animation Editor reaches AnimationLibrary
        // above. Default implementations are inert (Abstractions can't reference
        // Engine) so any non-host implementer keeps compiling; the host overrides.

        /// <summary>Display names of every scene in the library (built-in demos
        /// + user), for the editor's Load combo and the Asset Manager.</summary>
        IReadOnlyList<string> EnumerateSceneNames() => System.Array.Empty<string>();

        /// <summary>#1052 — the colour-theme schedule for a scene shot (shot theme →
        /// region's first valid curated theme → HSV, with optional rotation), the
        /// same plan the offline exporter renders. Live Preview / Play apply it so
        /// a shot looks the same as its export. Null = unresolvable (no host).</summary>
        SceneThemePlan? ResolveSceneShotThemes(SceneShot shot) => null;

        /// <summary>#1058 / #1049 — what a scene shot needs to know about a region:
        /// its fractal type (which the export renders, whatever the shot says) and
        /// whether it is a Relief 3D raymarch (so its oblique camera can take
        /// camera keys). Null when the region doesn't exist (or no host).</summary>
        (FractalType Type, bool Relief3D)? GetRegionSceneInfo(string regionName) => null;

        /// <summary>#1700 — the length in seconds of a Math Plane region's script (0 when the
        /// region is not Math Plane, has no script, or doesn't exist). A scene shot on it
        /// defaults to this length.</summary>
        double GetRegionScriptSeconds(string regionName) => 0;

        /// <summary>Fetch a saved scene by name (case-insensitive). Null when the
        /// library has no entry by that name.</summary>
        SceneData? GetScene(string sceneName) => null;

        /// <summary>True when a scene with this name already exists
        /// (case-insensitive). Used by the editor to confirm overwrite before
        /// <see cref="SaveScene"/>.</summary>
        bool SceneExistsInLibrary(string sceneName) => false;

        /// <summary>Persist the given scene to the library (insert or replace by
        /// case-insensitive name). Returns true on success.</summary>
        bool SaveScene(SceneData scene) => false;

        /// <summary>Remove the named scene from the library. Returns true when a
        /// scene was actually removed. Built-in demo scenes re-appear on the next
        /// load (the seed re-merges), same as built-in animations.</summary>
        bool DeleteScene(string sceneName) => false;

        /// <summary>
        /// Remove the named region from the user library. Returns true if a
        /// region was actually removed. Built-in regions are never deletable;
        /// implementations should return false rather than throwing on that
        /// path so the caller can surface a friendly message.
        /// </summary>
        bool DeleteRegion(string regionName);

        /// <summary>
        /// Serialize the host's user-defined regions to the given file path as
        /// a JSON bundle. Implementations may exclude region types whose source
        /// isn't portable (UserEquation references by name only; UserBulb
        /// embeds source useless without the surrounding compile pipeline).
        /// The returned <see cref="RegionExportResult"/> carries counts and an
        /// optional error message.
        /// </summary>
        RegionExportResult ExportUserRegionsToFile(string path);

        /// <summary>#2111 — the same bundle with one user region in it (a region card's right-click menu);
        /// <see cref="ImportRegionsFromFile"/> reads it back.</summary>
        RegionExportResult ExportRegionToFile(string regionName, string path)
            => new RegionExportResult(0, 0, "This host cannot export a single region.");

        /// <summary>
        /// Read a regions-bundle JSON file (new bundle format or legacy bare
        /// array) and merge its contents into the user library. Duplicates by
        /// name are skipped. Returns counts and an optional error message.
        /// </summary>
        RegionImportResult ImportRegionsFromFile(string path);

        /// <summary>
        /// Serialize the host's user-defined colour themes to the given file
        /// path as a JSON array (byte-identical to the user library on disk so
        /// a re-import round-trips). Built-in/algorithmic themes are never
        /// exported. The returned <see cref="ThemeExportResult"/> carries the
        /// count and an optional error message.
        /// </summary>
        ThemeExportResult ExportUserThemesToFile(string path);

        /// <summary>
        /// Read a colour-theme JSON array and merge its entries into the user
        /// library. Duplicates by name (case-insensitive) are skipped. Returns
        /// counts and an optional error message.
        /// </summary>
        ThemeImportResult ImportThemesFromFile(string path);

        /// <summary>
        /// Remove the named theme from the user library. Returns true if a
        /// theme was actually removed. Built-in/algorithmic themes are never
        /// deletable; implementations return false rather than throwing on that
        /// path so the caller can surface a friendly message.
        /// </summary>
        bool DeleteTheme(string themeName);

        /// <summary>
        /// Display names of the host's curated slideshow regions (the subset
        /// the WinForms slideshow cycles through). Used by the Avalonia
        /// slideshow engine to pick the next region.
        /// </summary>
        IReadOnlyList<string> EnumerateSlideshowRegionNames();

        /// <summary>Zoom level of the named region (0 when not found). Used to
        /// filter the theme pool to themes recommended at that depth.</summary>
        double GetRegionZoom(string regionName);

        /// <summary>Every saved region reduced to a planner waypoint (name,
        /// centre, zoom, fractal type). Consumed by the "travel to location"
        /// course planner (<see cref="FracturingFog.Slideshow.CoursePlanner"/>).</summary>
        System.Collections.Generic.IReadOnlyList<FracturingFog.Slideshow.RegionWaypoint> GetRegionWaypoints();

        /// <summary>Fractal-type of the named region as a serialized enum name
        /// (e.g. "Mandelbrot"). Returns empty when the region is unknown.
        /// Used by the slideshow engine to apply the
        /// <c>SlideshowConfig.FilterFractalTypes</c> filter.</summary>
        string GetRegionFractalTypeName(string regionName);

        /// <summary>Quality-preset name of the named region (e.g. "Standard").
        /// Returns empty when the region is unknown. Used by the slideshow
        /// engine to apply the <c>SlideshowConfig.FilterQualityPresets</c>
        /// filter.</summary>
        string GetRegionQualityPresetName(string regionName);

        /// <summary>#2082 — the named region's curated theme names (Region editor),
        /// as saved; empty when it has none or is unknown. Read by the slideshow's
        /// "Region's own" theme choice (<c>SlideshowPlaylist.ThemesForRegion</c>).</summary>
        System.Collections.Generic.IReadOnlyList<string> GetRegionCuratedThemes(string regionName)
            => System.Array.Empty<string>();

        /// <summary>Theme names recommended for the given zoom level — themes
        /// whose max-recommended-zoom is below <paramref name="zoom"/> are
        /// excluded so a deep-zoom region doesn't get a washed-out palette.</summary>
        IReadOnlyList<string> EnumerateThemeNamesForZoom(double zoom);

        /// <summary>
        /// Set the active colour map to the named theme WITHOUT recolouring or
        /// presenting the current frame. Used by the slideshow region commit:
        /// the map must be in place before the region recompute so the new frame
        /// renders with the right palette, but presenting here would flash the
        /// outgoing region recoloured. Returns false when the theme is unknown.
        /// </summary>
        bool ApplyThemeSilent(string themeName);

        /// <summary>
        /// Recolour the current frame with the named theme and return the new
        /// BGRA buffer WITHOUT presenting (used as the incoming image for a
        /// slideshow theme cross-fade). The live colour map is updated to the
        /// new theme so the post-fade state is consistent. Returns null when the
        /// active fractal has no cheap recolor path (caller falls back to a hard
        /// cut). <paramref name="width"/>/<paramref name="height"/> are advisory;
        /// the returned buffer matches the live render size.
        /// </summary>
        uint[]? RenderThemeOffscreen(string themeName, int width, int height);

        /// <summary>
        /// Render the named region (with the named theme) to a fresh offscreen
        /// BGRA buffer at <paramref name="width"/>×<paramref name="height"/> —
        /// a full calculation that does NOT disturb the live view. Used as the
        /// incoming image for a slideshow region cross-fade. Returns null for
        /// non-Mandelbrot regions or unresolved names.
        /// </summary>
        uint[]? RenderRegionOffscreen(string regionName, string themeName, int width, int height);

        // ── #434 — transient (unsaved) theme apply for slideshow randomization ──
        // The slideshow generates a random ColorThemeDef per theme-slot
        // (RandomThemeGenerator) that is not in the library, so these mirror the
        // name-based ApplyTheme* / Render*Offscreen but take the def directly and
        // build the runtime colour map from it. Default implementations are inert
        // (Abstractions can't build an IColorMap); the host overrides them.

        /// <summary>Apply a transient theme def to the live view (recolour +
        /// present), the def analogue of <see cref="ApplyTheme(string)"/>.</summary>
        bool ApplyThemeDef(ColorThemeDef def) => false;

        /// <summary>Set the live colour map from a transient theme def without
        /// presenting (the next recompute paints it), the def analogue of
        /// <see cref="ApplyThemeSilent(string)"/>.</summary>
        bool ApplyThemeDefSilent(ColorThemeDef def) => false;

        /// <summary>Recolour the active frame with a transient theme def into a
        /// fresh offscreen buffer, the def analogue of
        /// <see cref="RenderThemeOffscreen(string,int,int)"/>.</summary>
        uint[]? RenderThemeOffscreenDef(ColorThemeDef def, int width, int height) => null;

        /// <summary>Render the named region with a transient theme def to a fresh
        /// offscreen buffer, the def analogue of
        /// <see cref="RenderRegionOffscreen(string,string,int,int)"/>.</summary>
        uint[]? RenderRegionOffscreenDef(string regionName, ColorThemeDef def, int width, int height) => null;

        /// <summary>
        /// #989 — small preview of a region + theme (the slideshow's solid-frame
        /// check) that NEVER touches the live view: no region applied to the live
        /// state, no live calculator borrowed, no colour map swapped — so it is
        /// safe while a region animation keeps rendering. Pass
        /// <paramref name="def"/> for a transient theme, else
        /// <paramref name="themeName"/>. Null when it can't be rendered in
        /// isolation (e.g. source-compiled types that need the live compiler);
        /// callers then skip the check. Default: the offscreen region render.
        /// </summary>
        uint[]? RenderRegionThumbnail(string regionName, string? themeName, ColorThemeDef? def, int width, int height)
            => def != null ? RenderRegionOffscreenDef(regionName, def, width, height)
             : themeName != null ? RenderRegionOffscreen(regionName, themeName, width, height)
             : null;

        /// <summary>
        /// #437 — the slideshow's iteration rescue. When a region renders with every
        /// pixel in-set at its saved (or quality-default) iteration count — so every
        /// theme would show one flat colour — find a count at which pixels escape
        /// and use it for this region for the rest of the session: the offscreen
        /// fade source, the thumbnail probes and <see cref="ApplyRegion"/> all pick
        /// it up. The saved region is not changed. Returns the raised count, or 0
        /// when nothing changed (not solid, can't be checked in isolation, or nothing
        /// escapes up to the ceiling). Default: no rescue.
        /// </summary>
        int RescueRegionIterations(string regionName) => 0;

        /// <summary>
        /// JSON-serialize the named theme into a string suitable for inline
        /// transport over the client/server protocol. Returns null when the
        /// theme is algorithmic / hand-coded with no <see cref="ColorThemeData"/>
        /// equivalent — the FFClient request omits ThemeJson in that case so
        /// the server falls back to name lookup against its own registry.
        /// </summary>
        string? SerializeThemeJsonByName(string themeName);

        /// <summary>
        /// JSON-serialize the named region into a string suitable for inline
        /// transport over the client/server protocol. Returns null for regions
        /// whose FractalType is on the server's block list (UserEquation,
        /// Sandbox, UserBulb) so the FFClient never transports those. Built-in
        /// regions serialize fine — the server may already have them locally
        /// but the inline payload is harmless when the name also resolves.
        /// </summary>
        string? SerializeRegionJsonByName(string regionName);

        /// <summary>
        /// Region Editor (Animation Roadmap Sub-goal B) — snapshot a saved
        /// (or built-in) region's editable metadata plus a read-only echo of
        /// its stored geometry into a <see cref="RegionEditModel"/>. Returns
        /// null when no region resolves by that name. Built-in regions return
        /// with <see cref="RegionEditModel.IsBuiltIn"/> set so the editor
        /// opens in clone-on-save mode.
        /// </summary>
        RegionEditModel? GetRegionForEdit(string regionName);

        /// <summary>
        /// Region Editor (Animation Roadmap Sub-goal B) — write the edited
        /// metadata back onto the existing user region identified by
        /// <see cref="RegionEditModel.OriginalName"/>, <b>preserving that
        /// region's stored geometry</b> (Center / Zoom / Iterations / QD
        /// limbs / per-engine source fields). When the original is a built-in,
        /// a new user-region clone is created instead (the built-in is left
        /// untouched). Refuses a rename that would collide with a
        /// <i>different</i> existing region. The result carries the final
        /// saved name and whether a clone was made.
        /// </summary>
        RegionUpdateResult UpdateRegionMetadata(RegionEditModel edits);

        /// <summary>
        /// Region Editor Phase R3 — same as <see cref="UpdateRegionMetadata(RegionEditModel)"/>
        /// but when <paramref name="recaptureGeometryFrom"/> is non-null the
        /// saved region's geometry (Center / Zoom / Iterations / QD limbs /
        /// per-engine source fields) is <b>re-snapped from the live view</b>
        /// instead of preserved, letting the user retag metadata <i>and</i>
        /// re-frame in one edit. When it is null the call is identical to the
        /// metadata-only overload. The default implementation ignores the live
        /// state (back-compat) so legacy implementations keep compiling; the
        /// host implementation overrides.
        /// </summary>
        RegionUpdateResult UpdateRegionMetadata(RegionEditModel edits, FractalViewState? recaptureGeometryFrom)
            => UpdateRegionMetadata(edits);
    }

    /// <summary>#2111 — a region as a list needs it.</summary>
    /// <param name="Name">Library name.</param>
    /// <param name="Type">The fractal type it opens.</param>
    /// <param name="IsBuiltIn">Ships with the app: cannot be deleted or exported.</param>
    public sealed record RegionInfo(string Name, FractalType Type, bool IsBuiltIn);

    /// <summary>
    /// Region Editor (Animation Roadmap Sub-goal B) — UI-neutral snapshot of a
    /// region's <i>editable</i> metadata plus a read-only echo of its stored
    /// geometry. Mutable because the editor VM binds two-way to it; only the
    /// metadata fields are written back by
    /// <see cref="IColorThemeService.UpdateRegionMetadata"/> — the geometry
    /// echo is display-only and never persisted from here.
    /// </summary>
    public sealed class RegionEditModel
    {
        /// <summary>Name of the saved region being edited — the lookup key.
        /// Stays fixed across the edit even if <see cref="Name"/> changes
        /// (that's how a rename is expressed).</summary>
        public string OriginalName { get; set; } = string.Empty;

        /// <summary>True when the source is a code-defined built-in. Editing a
        /// built-in never mutates it; the update clones into a new user region.</summary>
        public bool IsBuiltIn { get; set; }

        // ── Editable metadata ────────────────────────────────────────────
        /// <summary>New display name (== <see cref="OriginalName"/> unless renamed).</summary>
        public string Name { get; set; } = string.Empty;
        /// <summary>One-line tooltip description.</summary>
        public string Description { get; set; } = string.Empty;
        /// <summary>Attached animation asset name, or null for none.</summary>
        public string? AnimationName { get; set; }
        /// <summary>Curated colour-theme whitelist, or null for "no opinion".</summary>
        public List<string>? CuratedThemes { get; set; }
        /// <summary>When true, recalling the region applies its first valid
        /// curated theme as the active colour theme. Default false = recall
        /// leaves the active theme alone (no regression).</summary>
        public bool UseCuratedThemesOnly { get; set; }
        /// <summary>VLAO audit #295 — when true, recall applies the region's
        /// lighting authoritatively (a null override resets to stock defaults
        /// for portability) instead of inheriting the ambient app lighting.
        /// Default false = legacy behaviour.</summary>
        public bool LightingIsAuthoritative { get; set; }
        /// <summary>Per-region palette-cycling (LUT rotation) toggle — the region
        /// editor's "Cycle" checkbox, emulating the toolbar Cycle button. On
        /// load it reflects the region's saved value (or the type default when
        /// unset); on save it is persisted so recall honours it over the toolbar.
        /// Only surfaced in the editor for Acid Fog regions.</summary>
        public bool CycleEnabled { get; set; }
        /// <summary>#256 — the animation starts by itself when the region is opened.</summary>
        public bool AutoStartAnimation { get; set; } = true;
        /// <summary>#2496 — save as another region: the original stays, also when it is a user region.</summary>
        public bool SaveAsCopy { get; set; }
        /// <summary>Keep the region's existing lighting override on save.
        /// Only meaningful when <see cref="HasLightingOverride"/>; false = clear it.</summary>
        public bool KeepLightingOverride { get; set; } = true;
        /// <summary>Keep the region's existing embedded watermark on save.
        /// Only meaningful when <see cref="HasEmbeddedWatermark"/>; false = clear it.</summary>
        public bool KeepEmbeddedWatermark { get; set; } = true;

        // ── Read-only geometry echo (display only; never written back) ────
        /// <summary>Serialized fractal-type name (e.g. "Mandelbrot").</summary>
        public string FractalTypeName { get; set; } = string.Empty;
        /// <summary>Real part of the stored view centre.</summary>
        public double CenterX { get; set; }
        /// <summary>Imaginary part of the stored view centre.</summary>
        public double CenterY { get; set; }
        /// <summary>Stored zoom factor.</summary>
        public double Zoom { get; set; }
        /// <summary>Stored iteration cap; 0 = from the quality.</summary>
        public int Iterations { get; set; }
        /// <summary>#2496 — all parts of the stored centre, largest first, and log10 of the zoom.</summary>
        public double[] CenterXParts { get; set; } = [];
        /// <summary>See <see cref="CenterXParts"/>.</summary>
        public double[] CenterYParts { get; set; } = [];
        /// <summary>log10 of the stored zoom (right past the range of a double too).</summary>
        public double ZoomLog10 { get; set; }
        /// <summary>True when the region currently carries a lighting override.</summary>
        public bool HasLightingOverride { get; set; }
        /// <summary>True when the region currently carries an embedded watermark.</summary>
        public bool HasEmbeddedWatermark { get; set; }
    }

    /// <summary>Outcome of <see cref="IColorThemeService.UpdateRegionMetadata"/>.</summary>
    public readonly struct RegionUpdateResult
    {
        private RegionUpdateResult(bool success, string? error, string? savedName, bool cloned)
        {
            Success = success;
            ErrorMessage = error;
            SavedName = savedName;
            Cloned = cloned;
        }

        /// <summary>True when the region was written.</summary>
        public bool Success { get; }
        /// <summary>Friendly failure reason; null on success.</summary>
        public string? ErrorMessage { get; }
        /// <summary>Final persisted name (may differ from the original on rename,
        /// or be a fresh clone name when a built-in was edited).</summary>
        public string? SavedName { get; }
        /// <summary>True when a built-in was cloned into a new user region.</summary>
        public bool Cloned { get; }

        /// <summary>Build a success result.</summary>
        public static RegionUpdateResult Ok(string savedName, bool cloned)
            => new(true, null, savedName, cloned);
        /// <summary>Build a failure result.</summary>
        public static RegionUpdateResult Fail(string error)
            => new(false, error, null, false);
    }

    /// <summary>Outcome of <see cref="IColorThemeService.ExportUserRegionsToFile"/>.</summary>
    public readonly struct RegionExportResult
    {
        public RegionExportResult(int regionCount, int sandboxCount, string? error)
        {
            RegionCount = regionCount;
            SandboxEquationCount = sandboxCount;
            ErrorMessage = error;
        }
        public int RegionCount { get; }
        public int SandboxEquationCount { get; }
        public string? ErrorMessage { get; }
        public bool Success => string.IsNullOrEmpty(ErrorMessage);
    }

    /// <summary>Outcome of <see cref="IColorThemeService.ImportRegionsFromFile"/>.</summary>
    public readonly struct RegionImportResult
    {
        public RegionImportResult(int added, int skipped, int sandboxAdded, string? error)
        {
            Added = added;
            Skipped = skipped;
            SandboxEquationsAdded = sandboxAdded;
            ErrorMessage = error;
        }
        public int Added { get; }
        public int Skipped { get; }
        public int SandboxEquationsAdded { get; }
        public string? ErrorMessage { get; }
        public bool Success => string.IsNullOrEmpty(ErrorMessage);
    }

    /// <summary>Outcome of <see cref="IColorThemeService.ExportUserThemesToFile"/>.</summary>
    public readonly struct ThemeExportResult
    {
        public ThemeExportResult(int themeCount, string? error)
        {
            ThemeCount = themeCount;
            ErrorMessage = error;
        }
        public int ThemeCount { get; }
        public string? ErrorMessage { get; }
        public bool Success => string.IsNullOrEmpty(ErrorMessage);
    }

    /// <summary>Outcome of <see cref="IColorThemeService.ImportThemesFromFile"/>.</summary>
    public readonly struct ThemeImportResult
    {
        public ThemeImportResult(int added, int skipped, string? error)
        {
            Added = added;
            Skipped = skipped;
            ErrorMessage = error;
        }
        public int Added { get; }
        public int Skipped { get; }
        public string? ErrorMessage { get; }
        public bool Success => string.IsNullOrEmpty(ErrorMessage);
    }
}
