// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Services/FileLocationStart.cs
// #71 — where a save window opens: the folder chosen for that kind of file, or, without a choice, where
// the system opened it last.

using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Platform.Storage;

using FracturingFog.Abstractions;

namespace FracturingFog.UI.Avalonia.Services;

public static class FileLocationStart
{
    public static async Task<IStorageFolder?> ForAsync(TopLevel top, string? fileName)
        => FileLocations.Current.Usable(FileLocations.KindOf(fileName)) is { } path
            ? await top.StorageProvider.TryGetFolderFromPathAsync(path)
            : null;
}
