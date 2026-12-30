// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Client/CertificateReport.cs
// #2505 — what a connection's certificate file says about itself: until when it is valid, for whom, and
// whether it can be opened at all. Read from the file the connection names; nothing is sent. The password
// is used for the read only, and no key is stored on this computer by it.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace FracturingFog.Client;

public enum CertificateState { NotSet, Missing, NeedsPassword, Unreadable, NotYetValid, Valid, ExpiresSoon, Expired }

public sealed record CertificateReport(CertificateState State, string Path)
{
    /// <summary>From this many days before the end the certificate is reported as ending soon.</summary>
    public const int SoonDays = 30;

    public string Subject { get; init; } = "";
    public string Issuer { get; init; } = "";
    public DateTime NotBefore { get; init; }
    public DateTime NotAfter { get; init; }
    public string Thumbprint { get; init; } = "";
    /// <summary>Whole days left, rounded down; negative once it has expired.</summary>
    public int DaysLeft { get; init; }

    public string FileName => string.IsNullOrWhiteSpace(Path) ? "" : System.IO.Path.GetFileName(Path);

    /// <summary>The certificate was read, so the dates and names are its own.</summary>
    public bool IsRead => State is CertificateState.NotYetValid or CertificateState.Valid or CertificateState.ExpiresSoon or CertificateState.Expired;

    /// <summary>Something to look at before the next render.</summary>
    public bool NeedsAttention => State is CertificateState.Missing or CertificateState.Unreadable
        or CertificateState.NotYetValid or CertificateState.ExpiresSoon or CertificateState.Expired;

    /// <summary>The state in words: "valid · 340 days".</summary>
    public string Words => State switch
    {
        CertificateState.NotSet        => "not chosen",
        CertificateState.Missing       => "file not found",
        CertificateState.NeedsPassword => "needs its password",
        CertificateState.Unreadable    => "cannot be opened (wrong password, or not a .pfx file)",
        CertificateState.NotYetValid   => "not valid before " + Day(NotBefore),
        CertificateState.ExpiresSoon   => "expires " + InDays(DaysLeft),
        CertificateState.Expired       => "expired on " + Day(NotAfter),
        _                              => "valid · " + Days(DaysLeft),
    };

    private static string Day(DateTime t) => t.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    private static string Days(int n) => n == 1 ? "1 day" : n + " days";
    private static string InDays(int n) => n == 0 ? "today" : "in " + Days(n);

    /// <summary>Reads the certificate file. Never throws.</summary>
    /// <param name="password">The file's password; null when it is not known (locked vault, none typed).</param>
    public static CertificateReport Read(string? path, string? password, DateTime? now = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return new(CertificateState.NotSet, "");
        if (!File.Exists(path)) return new(CertificateState.Missing, path);
        try
        {
            using var cert = Load(path, password);
            DateTime t = now ?? DateTime.Now;
            var state = t < cert.NotBefore ? CertificateState.NotYetValid
                : t >= cert.NotAfter ? CertificateState.Expired
                : cert.NotAfter - t < TimeSpan.FromDays(SoonDays) ? CertificateState.ExpiresSoon
                : CertificateState.Valid;
            return new(state, path)
            {
                Subject = cert.Subject,
                Issuer = cert.Issuer,
                NotBefore = cert.NotBefore,
                NotAfter = cert.NotAfter,
                Thumbprint = cert.Thumbprint,
                DaysLeft = (int)Math.Floor((cert.NotAfter - t).TotalDays),
            };
        }
        catch (CryptographicException)
        {
            return new(string.IsNullOrEmpty(password) ? CertificateState.NeedsPassword : CertificateState.Unreadable, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new(CertificateState.Unreadable, path);
        }
    }

    private static X509Certificate2 Load(string path, string? password)
    {
        // The key stays in memory: a look at the dates must not leave a key file behind. macOS cannot do that.
        var flags = OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;
        return X509CertificateLoader.LoadPkcs12FromFile(path, password, flags);
    }
}
