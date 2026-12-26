// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Globalization;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#1528 — one disk of the billiard table's typed positions. The three texts are applied
/// together: while they break a layout rule the row keeps them, says why, and the layout stays as
/// it was, so a disk can be typed past another one field at a time.</summary>
public sealed class BilliardDiskRow : ViewModelBase
{
    private readonly Func<int, BilliardDisk, string?> _apply;
    private BilliardDisk _disk;
    private string _x = "", _y = "", _r = "", _message = "";

    public BilliardDiskRow(int index, BilliardDisk disk, Func<int, BilliardDisk, string?> apply)
    {
        Index = index;
        _apply = apply;
        Load(disk);
    }

    public int Index { get; }
    public string Label => (Index + 1).ToString(CultureInfo.InvariantCulture);

    public string X { get => _x; set { if (value == null || value == _x) return; this.RaiseAndSetIfChanged(ref _x, value); Apply(); } }
    public string Y { get => _y; set { if (value == null || value == _y) return; this.RaiseAndSetIfChanged(ref _y, value); Apply(); } }
    public string R { get => _r; set { if (value == null || value == _r) return; this.RaiseAndSetIfChanged(ref _r, value); Apply(); } }

    /// <summary>Why the typed values are not in the layout; empty when they are.</summary>
    public string Message
    {
        get => _message;
        private set { this.RaiseAndSetIfChanged(ref _message, value); this.RaisePropertyChanged(nameof(HasMessage)); }
    }
    public bool HasMessage => _message.Length > 0;

    /// <summary>Show the layout's disk. Typed values that were refused stay while the disk is the same.</summary>
    public void Sync(BilliardDisk disk) { if (disk != _disk) Load(disk); }

    private void Load(BilliardDisk disk)
    {
        _disk = disk;
        this.RaiseAndSetIfChanged(ref _x, Text(disk.X), nameof(X));
        this.RaiseAndSetIfChanged(ref _y, Text(disk.Y), nameof(Y));
        this.RaiseAndSetIfChanged(ref _r, Text(disk.R), nameof(R));
        Message = "";
    }

    private void Apply()
    {
        if (!Number(_x, out double x) || !Number(_y, out double y) || !Number(_r, out double r))
        {
            Message = "Not a number.";
            return;
        }
        var disk = new BilliardDisk(x, y, r);
        if (_apply(Index, disk) is { } why) Message = why;
        else Load(disk);
    }

    // Reads back as the same double, but rounding dust (6E-17 from a cosine) is 0.
    private static string Text(double v) => Math.Abs(v) < 1e-12 ? "0" : v.ToString("R", CultureInfo.InvariantCulture);

    private static bool Number(string s, out double v)
        => double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
}
