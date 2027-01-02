// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/FileLocations.cs
// #71 — the folder of each kind of file that had no setting of its own. The choices are in
// file-locations.json in the data folder, which the window, --batch, --server, --master and --worker all
// read, so they use the same places.
//
// A chosen folder that is missing or cannot be written to is not made and not forgotten (it may be on a
// drive that is not plugged in): the usual place is used instead, and Notice says so once. Nothing is
// moved when a choice changes.
//
// Places with a setting of their own are not here: the data folder (AppDataPaths), the server's
// certificates, logs and work files (server-config.json), the folder of an Output profile, ffmpeg.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FracturingFog.Abstractions
{
    public enum FileKind { Pictures, Videos, Audio, Models, Exports, Reports, WorkFiles, ShaderCache, Calculators }

    public sealed class FileLocations
    {
        private static FileLocations? s_current;
        private static string? s_currentRoot;
        private static readonly object s_gate = new();

        /// <summary>Those of the data folder in use.</summary>
        public static FileLocations Current
        {
            get
            {
                lock (s_gate)
                {
                    string root = AppDataPaths.Root;
                    if (s_current == null || s_currentRoot != root)
                        (s_current, s_currentRoot) = (new FileLocations(Path.Combine(root, "file-locations.json")), root);
                    return s_current;
                }
            }
        }

        /// <summary>Gets the words when a chosen folder cannot be used; the console unless a window takes them.</summary>
        public static Action<string> Notice { get; set; } = text => Console.Error.WriteLine("[file locations] " + text);

        /// <summary>A choice changed.</summary>
        public static event Action<FileKind>? Changed;

        private readonly string _file;
        private readonly object _lock = new();
        private readonly Dictionary<FileKind, string> _chosen = new();
        private readonly HashSet<string> _told = new();
        // The shader cache asks for its folder at every shader: look at the disk now and then only.
        private readonly Dictionary<FileKind, (string Path, long At, string? Problem)> _looked = new();

        public FileLocations(string file)
        {
            _file = file;
            try
            {
                if (!File.Exists(file)) return;
                var read = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(file));
                foreach (var (name, path) in read ?? new())
                    if (Enum.TryParse<FileKind>(name, ignoreCase: true, out var kind) && Enum.IsDefined(kind) && !string.IsNullOrWhiteSpace(path))
                        _chosen[kind] = path.Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }

        /// <summary>The folder the user chose, usable or not; null for the usual place.</summary>
        public string? Chosen(FileKind kind) { lock (_lock) return _chosen.TryGetValue(kind, out var p) ? p : null; }

        /// <summary>Chooses a folder, or the usual place with null. Throws when it cannot be saved.</summary>
        public void Choose(FileKind kind, string? folder)
        {
            string? path = string.IsNullOrWhiteSpace(folder) ? null : Path.GetFullPath(folder.Trim());
            lock (_lock)
            {
                var next = new Dictionary<FileKind, string>(_chosen);
                if (path == null) next.Remove(kind); else next[kind] = path;
                AtomicFile.WriteAllText(_file, JsonSerializer.Serialize(next.OrderBy(e => e.Key).ToDictionary(e => e.Key.ToString(), e => e.Value),
                    new JsonSerializerOptions { WriteIndented = true }));
                _chosen.Clear();
                foreach (var (k, v) in next) _chosen[k] = v;
                _looked.Remove(kind);
                _told.RemoveWhere(t => t.StartsWith(kind + "|", StringComparison.Ordinal));
            }
            Changed?.Invoke(kind);
        }

        /// <summary>The folder to use now: the chosen one where it can be used, otherwise the usual one.
        /// Empty for a kind whose save window simply opens where it was last.</summary>
        public string Folder(FileKind kind) => Usable(kind) ?? Usual(kind);

        /// <summary>The chosen folder when it can be used; null otherwise.</summary>
        public string? Usable(FileKind kind)
        {
            if (Chosen(kind) is not { } path) return null;
            string? problem;
            bool tell;
            lock (_lock)
            {
                long now = Environment.TickCount64;
                if (!_looked.TryGetValue(kind, out var l) || l.Path != path || now - l.At > 10_000)
                    _looked[kind] = l = (path, now, Check(path));
                problem = l.Problem;
                tell = problem != null && _told.Add(kind + "|" + path);
            }
            if (problem == null) return path;
            if (tell) Notice(Words(kind, problem, path));
            return null;
        }

        private static string Words(FileKind kind, string problem, string path)
            => $"{Name(kind)}: {problem} {path}. {(Usual(kind) is { Length: > 0 } u ? "Used instead: " + u : "The save window opens where it was last.")}";

        /// <summary>The words for every chosen folder that cannot be used now.</summary>
        public IReadOnlyList<string> Problems()
            => Enum.GetValues<FileKind>().Where(k => Chosen(k) is { } p && Check(p) != null).Select(k => Words(k, Check(Chosen(k)!) ?? "", Chosen(k)!)).ToList();

        /// <summary>Why a folder cannot be used, in words; null when it can.</summary>
        public static string? Check(string folder)
        {
            if (!Directory.Exists(folder)) return "This folder is not there:";
            string probe = Path.Combine(folder, ".ff-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return "Nothing can be written to this folder:";
            }
        }

        public static string Name(FileKind kind) => kind switch
        {
            FileKind.Pictures => "Pictures",
            FileKind.Videos => "Videos",
            FileKind.Audio => "Audio recordings",
            FileKind.Models => "3D models",
            FileKind.Exports => "Exports and scripts",
            FileKind.Reports => "Test and benchmark reports",
            FileKind.WorkFiles => "Work files",
            FileKind.ShaderCache => "Shader cache",
            _ => "Generated calculators",
        };

        /// <summary>The place without a choice; empty where the save window opens where it was last.</summary>
        public static string Usual(FileKind kind) => kind switch
        {
            FileKind.Videos => Home("FracturingFog", Environment.SpecialFolder.MyVideos),
            FileKind.Audio => Home("FracturingFog", Environment.SpecialFolder.MyMusic),
            FileKind.Reports => Home("Fracturing Fog Reports"),
            FileKind.WorkFiles => Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
            FileKind.ShaderCache => Path.Combine(AppDataPaths.Root, "ShaderCache"),
            FileKind.Calculators => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FracturingFog", "UserCalculators"),
            _ => "",
        };

        // The user's own folder of that name, or Documents, or the temporary folder.
        private static string Home(string name, params Environment.SpecialFolder[] first)
        {
            foreach (var f in first.Append(Environment.SpecialFolder.MyDocuments))
                if (Environment.GetFolderPath(f) is { Length: > 0 } p) return Path.Combine(p, name);
            return Path.Combine(Path.GetTempPath(), name);
        }

        /// <summary>A path below the work files' folder.</summary>
        public static string Work(params string[] below) => Path.Combine([Current.Folder(FileKind.WorkFiles), .. below]);

        /// <summary>The kind of a file that is about to be saved, from its name.</summary>
        public static FileKind KindOf(string? fileName) => Path.GetExtension(fileName ?? "").ToLowerInvariant() switch
        {
            ".png" or ".jpg" or ".jpeg" or ".tif" or ".tiff" or ".bmp" or ".webp" or ".exr" or ".ico" or ".svg" or ".html" or ".cast" or ".ans" => FileKind.Pictures,
            ".mp4" or ".mov" or ".mkv" or ".webm" or ".avi" or ".gif" or ".apng" => FileKind.Videos,
            ".wav" or ".flac" or ".mp3" => FileKind.Audio,
            ".stl" or ".3mf" or ".glb" or ".gltf" or ".obj" or ".ply" => FileKind.Models,
            _ => FileKind.Exports,
        };
    }
}
