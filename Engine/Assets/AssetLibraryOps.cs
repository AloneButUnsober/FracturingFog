// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2070 — Library operations that need the Engine stores: "used by" (which
// scenes, slideshows and workspaces name an asset), rename with those
// references updated, and cached region thumbnails.
//
// References are found by walking each container's JSON: a string value equal
// to the asset's name (case-insensitive) under a property whose name mentions
// the asset kind ("Region", "Theme", "Lighting", "Watermark", "Animation"),
// including string arrays under such a property. Containers are read through
// their own stores, so nothing here knows their schemas. Plain JSON tree walk,
// no outside method.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using FracturingFog.Abstractions;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Abstractions.Assets;
using FracturingFog.Models;

using SkiaSharp;

namespace FracturingFog.Assets
{
    /// <summary>One container that names an asset.</summary>
    public readonly record struct AssetReference(AssetKind ContainerKind, string ContainerName);

    /// <summary>Used-by, rename with references, region thumbnails (#2070).</summary>
    public static class AssetLibraryOps
    {
        /// <summary>Property-name words that mark a reference to each kind.</summary>
        public static string[] KeywordsFor(AssetKind kind) => kind switch
        {
            AssetKind.Region => new[] { "region" },
            AssetKind.ColorTheme => new[] { "theme", "palette" },
            AssetKind.LightingFx => new[] { "lighting" },
            AssetKind.Watermark => new[] { "watermark" },
            AssetKind.Animation => new[] { "animation" },
            _ => Array.Empty<string>(),
        };

        /// <summary>True for kinds that scenes / slideshows / workspaces can name.</summary>
        public static bool CanBeReferenced(AssetKind kind) => KeywordsFor(kind).Length > 0;

        // ── Containers ───────────────────────────────────────────────────────

        private static IEnumerable<(AssetKind Kind, string Name, string Json)> Containers()
        {
            var opts = SceneLibrary.BuildJsonOptions();
            foreach (var s in SceneLibrary.Instance.Scenes)
            {
                string? j = null;
                try { j = JsonSerializer.Serialize(s, opts); } catch { }
                if (j != null) yield return (AssetKind.Scene, s.Name, j);
            }
            foreach (var c in SlideshowConfigLibrary.Load().Configs)
            {
                string? j = null;
                try { j = JsonSerializer.Serialize(c); } catch { }
                if (j != null) yield return (AssetKind.SlideshowConfig, c.Name, j);
            }
            foreach (var w in WorkspaceLayoutLibrary.Load().Layouts)
            {
                string? j = null;
                try { j = JsonSerializer.Serialize(w); } catch { }
                if (j != null) yield return (AssetKind.Workspace, w.Name, j);
            }
        }

        /// <summary>Scenes, slideshows and workspaces that name <paramref name="name"/> as a <paramref name="kind"/>.</summary>
        public static IReadOnlyList<AssetReference> UsedBy(AssetKind kind, string name)
        {
            var words = KeywordsFor(kind);
            if (words.Length == 0 || string.IsNullOrWhiteSpace(name)) return Array.Empty<AssetReference>();
            var result = new List<AssetReference>();
            foreach (var (ck, cn, json) in Containers())
            {
                try
                {
                    var node = JsonNode.Parse(json);
                    if (node != null && Walk(node, null, words, name, null) > 0) result.Add(new AssetReference(ck, cn));
                }
                catch { }
            }
            return result;
        }

        /// <summary>
        /// Count (and, with <paramref name="replaceWith"/>, replace) string values equal
        /// to <paramref name="name"/> under keyword-named properties.
        /// </summary>
        public static int Walk(JsonNode node, string? key, string[] words, string name, string? replaceWith)
        {
            int hits = 0;
            switch (node)
            {
                case JsonObject o:
                    foreach (var kv in o.ToList())
                    {
                        if (kv.Value is JsonValue v && KeyMatches(kv.Key, words) && v.TryGetValue<string>(out var str)
                            && str.Equals(name, StringComparison.OrdinalIgnoreCase))
                        {
                            hits++;
                            if (replaceWith != null) o[kv.Key] = replaceWith;
                        }
                        else if (kv.Value != null && kv.Value is not JsonValue) hits += Walk(kv.Value, kv.Key, words, name, replaceWith);
                    }
                    break;
                case JsonArray a:
                    for (int i = 0; i < a.Count; i++)
                    {
                        var item = a[i];
                        if (item is JsonValue v && key != null && KeyMatches(key, words) && v.TryGetValue<string>(out var str)
                            && str.Equals(name, StringComparison.OrdinalIgnoreCase))
                        {
                            hits++;
                            if (replaceWith != null) a[i] = replaceWith;
                        }
                        else if (item != null && item is not JsonValue) hits += Walk(item, key, words, name, replaceWith);
                    }
                    break;
            }
            return hits;
        }

        private static bool KeyMatches(string key, string[] words)
        {
            foreach (var w in words)
                if (key.Contains(w, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ── Rename ───────────────────────────────────────────────────────────

        /// <summary>
        /// Rename an asset and point the scenes, slideshows and workspaces that
        /// name it at the new name. Batch scripts that name the old name are not
        /// rewritten (they are outside the library). Returns false when the
        /// source refuses the rename (blank, taken, built-in).
        /// </summary>
        public static bool Rename(IAssetSource source, string oldName, string newName)
        {
            if (!source.Rename(oldName, newName)) return false;
            RenameReferences(source.Kind, oldName, newName);
            return true;
        }

        /// <summary>The new name in the scenes, slideshows and workspaces that use the old one.</summary>
        public static void RenameReferences(AssetKind kind, string oldName, string newName)
        {
            var words = KeywordsFor(kind);
            if (words.Length == 0) return;
            newName = newName.Trim();

            var opts = SceneLibrary.BuildJsonOptions();
            foreach (var s in SceneLibrary.Instance.Scenes.ToList())
            {
                var updated = Retarget(JsonSerializer.Serialize(s, opts), words, oldName, newName);
                if (updated == null) continue;
                try
                {
                    var scene = JsonSerializer.Deserialize<SceneData>(updated, opts);
                    if (scene != null) SceneLibrary.Instance.ReplaceOrAdd(scene);
                }
                catch { }
            }

            var shows = SlideshowConfigLibrary.Load();
            bool showsDirty = false;
            for (int i = 0; i < shows.Configs.Count; i++)
            {
                var updated = Retarget(JsonSerializer.Serialize(shows.Configs[i]), words, oldName, newName);
                if (updated == null) continue;
                try { var c = JsonSerializer.Deserialize<SlideshowConfig>(updated); if (c != null) { shows.Configs[i] = c; showsDirty = true; } } catch { }
            }
            if (showsDirty) SlideshowConfigLibrary.Save(shows);

            var spaces = WorkspaceLayoutLibrary.Load();
            bool spacesDirty = false;
            for (int i = 0; i < spaces.Layouts.Count; i++)
            {
                var updated = Retarget(JsonSerializer.Serialize(spaces.Layouts[i]), words, oldName, newName);
                if (updated == null) continue;
                try { var w = JsonSerializer.Deserialize<WorkspaceLayout>(updated); if (w != null) { spaces.Layouts[i] = w; spacesDirty = true; } } catch { }
            }
            if (spacesDirty) WorkspaceLayoutLibrary.Save(spaces);
        }

        private static string? Retarget(string json, string[] words, string oldName, string newName)
        {
            try
            {
                var node = JsonNode.Parse(json);
                if (node == null || Walk(node, null, words, oldName, newName) == 0) return null;
                return node.ToJsonString();
            }
            catch { return null; }
        }
    }

    /// <summary>
    /// #2070: a cached small render per region, stored beside the region library
    /// (<data root>/thumbnails/regions/). The file name is a hash of the region's
    /// JSON, so a changed region renders afresh; stale files are harmless.
    /// </summary>
    public static class RegionThumbnails
    {
        public const int Width = 192, Height = 120;

        /// <summary>The one theme thumbnails are drawn with (regions carry none).</summary>
        public static string ThemeName { get; set; } = "MS Standard Blue (GradientLinear)";

        private static string Dir => Path.Combine(AppDataPaths.Root, "thumbnails", "regions");
        private static readonly System.Threading.SemaphoreSlim Gate = new(2, 2);

        // #2111 — regions whose picture was given up after a long render, by content: not tried again this session.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> s_tooSlow = new();

        /// <summary>#2111 — a failed render at least this long is not tried again this session.</summary>
        public static TimeSpan SlowFailure { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>Cache key for a region (its content).</summary>
        public static string KeyOf(FractalRegion region)
            => AssetStamps.HashOf(new { region, ThemeName, Width, Height })[..24];

        /// <summary>The PNG for <paramref name="region"/>: from the cache, else rendered and cached. Null when it cannot be rendered.</summary>
        public static byte[]? Get(FractalRegion region, Func<FractalRegion, int, int, uint[]?> render)
        {
            string key = KeyOf(region);
            if (s_tooSlow.ContainsKey(key)) return null;
            string path = Path.Combine(Dir, key + ".png");
            try { if (File.Exists(path)) return File.ReadAllBytes(path); } catch { }
            uint[]? px;
            Gate.Wait();   // at most two renders at once (a list scrolls many into view)
            try
            {
                try { if (File.Exists(path)) return File.ReadAllBytes(path); } catch { }
                var clock = System.Diagnostics.Stopwatch.StartNew();
                try { px = render(region, Width, Height); } catch { px = null; }
                if (px == null && clock.Elapsed >= SlowFailure) s_tooSlow[key] = true;
            }
            finally { Gate.Release(); }
            if (px == null || px.Length < Width * Height) return null;
            var png = Encode(px, Width, Height);
            if (png == null) return null;
            try { Directory.CreateDirectory(Dir); File.WriteAllBytes(path, png); } catch { }
            return png;
        }

        internal static byte[]? Encode(uint[] argb, int w, int h)
        {
            try
            {
                using var bmp = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
                var bytes = new byte[w * h * 4];
                Buffer.BlockCopy(argb, 0, bytes, 0, bytes.Length);
                System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
                using var img = SKImage.FromBitmap(bmp);
                using var data = img.Encode(SKEncodedImageFormat.Png, 90);
                return data?.ToArray();
            }
            catch { return null; }
        }
    }
}
