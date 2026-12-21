// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1670 (epic #1667, S3) — the view a restart hands to the next process: one region snapshot
// (the same JSON as a saved region in regions.json), written by the closing process and read
// once, then deleted, by the new one (--restore-view <file>).

using System;
using System.IO;
using System.Text.Json;
using FracturingFog.Abstractions;

namespace FracturingFog.Models
{
    public static class ViewHandoff
    {
        private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

        /// <summary>Writes <paramref name="region"/> to <paramref name="path"/> (atomically).</summary>
        public static void Write(FractalRegion region, string path)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(region, s_json));
        }

        /// <summary>Reads the hand-off and deletes the file. Null when it is missing or
        /// unreadable (the file is deleted either way: a hand-off is used once).</summary>
        public static FractalRegion? TakeFrom(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                return JsonSerializer.Deserialize<FractalRegion>(File.ReadAllText(path), s_json);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[restart] view hand-off not read: {ex.Message}");
                return null;
            }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
                try { if (File.Exists(path + ".bak")) File.Delete(path + ".bak"); } catch { }
            }
        }
    }
}
