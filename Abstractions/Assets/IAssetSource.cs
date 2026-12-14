// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Assets/IAssetSource.cs
//
// Asset Manager (Animation Roadmap Sub-goal A) core contract. One top-level
// "everything I've saved" view enumerates every saved asset across every type
// through these adapters. See Docs/Technical/AssetManager-DevPlan.md.
//
// UI-free by design: this is the data side only. Routing a row to its type's
// editor ("Open") is a UI concern and lives in the Avalonia shell (A2) via a
// router keyed on AssetKind — not on this interface, so the contract stays in
// Abstractions and is unit-testable without a UI.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace FracturingFog.Abstractions.Assets
{
    /// <summary>Every saved-asset type the Asset Manager surfaces. Ordering
    /// matches the left-hand type tree in the dev-plan design sketch.</summary>
    public enum AssetKind
    {
        Region = 0,
        ColorTheme = 1,
        Animation = 2,
        UserEquation = 3,
        SandboxEquation = 4,
        UserBulb = 5,
        SlideshowConfig = 6,
        Watermark = 7,
        Scene = 8,
        Workspace = 9,
        LightingFx = 10,
        /// <summary>#2255 — saved user systems (Physics Lab), plus the built-in examples.</summary>
        UserSystem = 11,
    }

    /// <summary>One row in the Asset Manager's middle list. <paramref name="SizeOnDisk"/>
    /// is an approximation (serialized byte length of the single entry) since
    /// the underlying stores pack many assets into one JSON file — there is no
    /// per-asset file to stat. <paramref name="CreatedAt"/> / <paramref name="UpdatedAt"/>
    /// come from <see cref="AssetStamps"/> (#2070): stamped when the asset's store
    /// saves; null for assets that predate the stamps until they are saved again.
    ///
    /// <paramref name="ThumbnailBytes"/> is an eagerly-rendered PNG the source
    /// produced during Enumerate (cheap swatches, e.g. data-driven colour-theme
    /// gradients). <paramref name="ThumbnailFactory"/> is the lazy alternative:
    /// a closure the UI invokes on first display when the render is too costly
    /// to run for every row up front (built-in colour themes rasterise a strip
    /// from their <c>IColorMap</c> only when scrolled into view). At most one of
    /// the two is set. <paramref name="ReadOnly"/> flags assets that ship with
    /// the app rather than the user's library — surfaced (not user-deletable /
    /// exportable the same way; e.g. built-in colour themes are C# classes with
    /// no JSON entry to remove or serialize). <paramref name="Group"/> (#2255) is an optional
    /// heading within the kind (Systems: Pendulums, Oscillators, …); the Library lists by it.</summary>
    public sealed record AssetDescriptor(
        string Name,
        AssetKind Kind,
        DateTime? CreatedAt,
        long SizeOnDisk,
        byte[]? ThumbnailBytes,
        bool ReadOnly = false,
        Func<byte[]?>? ThumbnailFactory = null,
        DateTime? UpdatedAt = null,
        string? Group = null);

    /// <summary>Outcome of importing one asset entry from a bundle (A3 import).</summary>
    public enum AssetImportStatus
    {
        /// <summary>JSON was blank / unparseable / carried no name.</summary>
        Failed = 0,
        /// <summary>New asset added.</summary>
        Added = 1,
        /// <summary>Existing same-name asset overwritten (import ran with overwrite).</summary>
        Replaced = 2,
        /// <summary>Same-name asset already existed and overwrite was off — left untouched.</summary>
        SkippedExists = 3,
    }

    /// <summary>Per-entry import result: the outcome plus the asset name (when known,
    /// for the summary the UI shows).</summary>
    public readonly record struct AssetImportResult(AssetImportStatus Status, string? Name)
    {
        public static readonly AssetImportResult Fail = new(AssetImportStatus.Failed, null);
    }

    /// <summary>Thin adapter over one library singleton. Most singletons already
    /// enumerate by name, so adapters are trivial wrappers.</summary>
    public interface IAssetSource
    {
        /// <summary>Which asset type this source enumerates.</summary>
        AssetKind Kind { get; }

        /// <summary>Human-readable heading for the type tree (e.g. "Colour themes").</summary>
        string DisplayName { get; }

        /// <summary>Snapshot of the source's current saved assets. Callers must
        /// not assume live-updating — re-call after a save event.</summary>
        IEnumerable<AssetDescriptor> Enumerate();

        /// <summary>Delete the named asset through the source's own remove path
        /// (which persists). Returns true when an asset was removed.</summary>
        bool Delete(string name);

        /// <summary>Serialize the named asset to standalone JSON for the bulk
        /// export bundle (A3). Returns null when the asset no longer exists or
        /// can't be serialized.</summary>
        string? ExportJson(string name);

        /// <summary>Import one asset from standalone JSON (the inverse of
        /// <see cref="ExportJson"/>, for the A3 bundle import). The entry's own
        /// Name (not the bundle filename) keys the store. When an asset of that
        /// name already exists, <paramref name="overwrite"/> decides between
        /// replace and skip. Persists through the store's own save path.</summary>
        AssetImportResult ImportJson(string json, bool overwrite);

        /// <summary>#2070 — copy the named asset as "Name (copy)" ("(copy 2)", …).
        /// Returns the new name, or null when the asset cannot be exported
        /// (built-ins with no JSON entry) or imported. Works for every source
        /// through <see cref="ExportJson"/> / <see cref="ImportJson"/>.</summary>
        string? Duplicate(string name)
        {
            var json = ExportJson(name);
            if (json == null) return null;
            string copy = AssetNames.CopyName(name, Enumerate().Select(d => d.Name));
            var renamed = AssetNames.WithName(json, copy);
            if (renamed == null) return null;
            return ImportJson(renamed, overwrite: false).Status == AssetImportStatus.Added ? copy : null;
        }

        /// <summary>#2070 — rename the named asset. False when the new name is
        /// blank or taken by another asset, or the asset cannot be exported.
        /// Keeps its Created stamp. References from scenes, slideshows and
        /// workspaces are updated by <c>AssetLibraryOps.Rename</c> (Engine), which
        /// the Library calls instead of this.</summary>
        bool Rename(string oldName, string newName)
        {
            newName = newName?.Trim() ?? "";
            if (newName.Length == 0 || string.Equals(oldName, newName, StringComparison.Ordinal)) return false;
            bool caseOnly = string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && Enumerate().Any(d => d.Name.Equals(newName, StringComparison.OrdinalIgnoreCase))) return false;
            var json = ExportJson(oldName);
            var renamed = json == null ? null : AssetNames.WithName(json, newName);
            if (renamed == null) return false;
            var stamp = AssetStamps.Get(Kind, oldName);
            if (caseOnly)
            {
                // Same entry under a new spelling: the stores match names case-insensitively.
                if (ImportJson(renamed, overwrite: true).Status != AssetImportStatus.Replaced) return false;
            }
            else
            {
                if (ImportJson(renamed, overwrite: false).Status != AssetImportStatus.Added) return false;
                if (!Delete(oldName)) { Delete(newName); return false; }
            }
            AssetStamps.Renamed(Kind, oldName, newName, stamp);
            return true;
        }
    }

    /// <summary>#2070 — naming helpers for Duplicate / Rename.</summary>
    public static class AssetNames
    {
        /// <summary>"Name (copy)", then "Name (copy 2)", … — the first not in <paramref name="taken"/> (case-insensitive).</summary>
        public static string CopyName(string name, IEnumerable<string> taken)
        {
            var set = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
            string baseName = name;
            var m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*) \(copy(?: \d+)?\)$");
            if (m.Success) baseName = m.Groups[1].Value;
            string candidate = baseName + " (copy)";
            for (int i = 2; set.Contains(candidate); i++) candidate = $"{baseName} (copy {i})";
            return candidate;
        }

        /// <summary>The JSON with its top-level Name (any casing) set to <paramref name="name"/>, or null when it has none.</summary>
        public static string? WithName(string json, string name)
        {
            try
            {
                if (JsonNode.Parse(json) is not JsonObject obj) return null;
                string? key = obj.Select(kv => kv.Key).FirstOrDefault(k => k.Equals("Name", StringComparison.OrdinalIgnoreCase));
                if (key == null) return null;
                obj[key] = name;
                return obj.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            }
            catch { return null; }
        }
    }
}
