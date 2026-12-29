// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using FracturingFog.Abstractions;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>How the user left a control, for each window that has one: a small JSON file under the data folder. A file that
/// cannot be read or written costs only the layout.</summary>
internal sealed class SavedLayout<T>(string fileName) where T : class
{
    private Dictionary<string, T>? _all;

    private Dictionary<string, T> All
    {
        get
        {
            if (_all != null) return _all;
            try
            {
                string path = AppDataPaths.Combine(fileName);
                if (File.Exists(path)) _all = JsonSerializer.Deserialize<Dictionary<string, T>>(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
            return _all ??= new();
        }
    }

    public T? Get(string key) => All.GetValueOrDefault(key);

    public void Set(string key, T value)
    {
        All[key] = value;
        try { File.WriteAllText(AppDataPaths.Combine(fileName), JsonSerializer.Serialize(All)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Tests: read the file again.</summary>
    public void Reload() => _all = null;
}
