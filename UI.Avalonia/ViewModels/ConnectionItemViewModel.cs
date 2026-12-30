// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ConnectionItemViewModel.cs
// #2505 — one saved server connection in the Remote section: its fields as edited on screen, the state of
// its certificates and the last connection test. A saved certificate password is not read back into a
// field: it stays sealed, and the field only takes a new one.

using System;
using System.Globalization;

using FracturingFog.Client;
using FracturingFog.Server.Protocol;
using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class ConnectionItemViewModel : ViewModelBase
{
    /// <summary>The saved connection; null for one that has never been saved.</summary>
    public ClientConnectionEntry? Entry { get; private set; }

    public ConnectionItemViewModel(ClientConnectionEntry? entry)
    {
        Entry = entry;
        Reload();
    }

    /// <summary>The fields as saved: what Discard goes back to.</summary>
    public void Reload()
    {
        var e = Entry ?? new ClientConnectionEntry { Host = "127.0.0.1" };
        Name = e.Name; Host = e.Host; Port = e.Port;
        ClientCertPath = e.ClientCertPath; ServerCaCertPath = e.ServerCaCertPath;
        Remark = e.Remark ?? "";
        Seal = e.SealedPfxPassword;
        NewPassword = "";
        Problem = "";
    }

    /// <summary>Takes the saved form over after a save.</summary>
    public void Saved(ClientConnectionEntry entry) { Entry = entry; Reload(); }

    // ── Fields ────────────────────────────────────────────────────────────

    private string _name = "", _host = "", _clientCert = "", _serverCa = "", _remark = "", _newPassword = "";
    private int _port;
    private SealedBlob? _seal;

    public string Name { get => _name; set => Edit(ref _name, value ?? ""); }
    public string Host { get => _host; set => Edit(ref _host, value ?? ""); }
    public int Port { get => _port; set => Edit(ref _port, value); }
    public string ClientCertPath { get => _clientCert; set => Edit(ref _clientCert, value ?? ""); }
    public string ServerCaCertPath { get => _serverCa; set => Edit(ref _serverCa, value ?? ""); }
    public string Remark { get => _remark; set => Edit(ref _remark, value ?? ""); }

    /// <summary>A password typed now for the client certificate; empty keeps the saved one.</summary>
    public string NewPassword { get => _newPassword; set => Edit(ref _newPassword, value ?? ""); }

    /// <summary>The sealed password these fields use (saved, or copied by Duplicate).</summary>
    public SealedBlob? Seal { get => _seal; set => Edit(ref _seal, value); }

    private void Edit<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        this.RaisePropertyChanged(name);
        foreach (string p in new[] { nameof(IsEdited), nameof(Title), nameof(Address), nameof(HasSavedPassword), nameof(PasswordHint) })
            this.RaisePropertyChanged(p);
        // The last test was about the old address or certificates.
        if (name is not (nameof(Name) or nameof(Remark)) && (Status != null || Failure.Length > 0)) SetResult(null);
    }

    public bool IsNew => Entry == null;

    /// <summary>The fields differ from what is saved.</summary>
    public bool IsEdited => Entry is not { } e
        || Name != e.Name || Host != e.Host || Port != e.Port || ClientCertPath != e.ClientCertPath
        || ServerCaCertPath != e.ServerCaCertPath || Remark != (e.Remark ?? "")
        || NewPassword.Length > 0 || !ReferenceEquals(Seal, e.SealedPfxPassword);

    public string Title => string.IsNullOrWhiteSpace(Name) ? "New connection" : Name;
    public string Address => $"{Host}:{Port.ToString(CultureInfo.InvariantCulture)}";
    public bool HasSavedPassword => Seal != null;
    public string PasswordHint => HasSavedPassword ? "saved in the vault; type here only to change it" : "only if the file has one";

    private string _problem = "";
    /// <summary>Why saving or testing did not start.</summary>
    public string Problem
    {
        get => _problem;
        set { this.RaiseAndSetIfChanged(ref _problem, value); this.RaisePropertyChanged(nameof(HasProblem)); }
    }
    public bool HasProblem => _problem.Length > 0;

    // ── Certificates ──────────────────────────────────────────────────────

    public CertificateLineViewModel ClientCert { get; } = new();
    public CertificateLineViewModel ServerCa { get; } = new();

    internal int CertRead;   // the latest read wins

    internal void SetCertificates(CertificateReport client, CertificateReport ca)
    {
        ClientCert.Set(client, "not chosen");
        ServerCa.Set(ca, "not chosen: this computer's own trusted certificates decide");
        RaiseState();
    }

    // ── State ─────────────────────────────────────────────────────────────

    public ServerStatusDto? Status { get; private set; }
    public string Failure { get; private set; } = "";
    public bool HasFailure => Failure.Length > 0;
    private double _roundTrip;
    private DateTime _asked;

    private bool _isTesting;
    public bool IsTesting { get => _isTesting; set { this.RaiseAndSetIfChanged(ref _isTesting, value); RaiseState(); } }

    /// <summary>The outcome of a test; null forgets the last one.</summary>
    public void SetResult(ConnectionCheckResult? r)
    {
        Status = r?.Status;
        Failure = r?.Problem ?? "";
        _roundTrip = r?.RoundTripMs ?? 0;
        _asked = DateTime.Now;
        RaiseState();
    }

    private void RaiseState()
    {
        foreach (string p in new[] { nameof(StateKind), nameof(StateText), nameof(Status), nameof(HasStatus), nameof(Failure), nameof(HasFailure),
                     nameof(JobsRunning), nameof(JobsDone), nameof(JobsFailed), nameof(RunningFor), nameof(LongestJob), nameof(AskedAt), nameof(ServerError), nameof(HasServerError) })
            this.RaisePropertyChanged(p);
    }

    public DotKind StateKind => IsTesting ? DotKind.Busy
        : HasFailure || ClientCert.Report.NeedsAttention || ServerCa.Report.NeedsAttention ? DotKind.Attention
        : Status != null ? DotKind.Good : DotKind.Idle;

    public string StateText
    {
        get
        {
            if (IsTesting) return "Testing…";
            string link = HasFailure ? "Test failed" : Status != null ? "Connected · " + Ms(_roundTrip) : "";
            string cert = ClientCert.Report.NeedsAttention ? "client certificate " + Short(ClientCert.Report)
                : ServerCa.Report.NeedsAttention ? "server CA " + Short(ServerCa.Report) : "";
            if (link.Length == 0) return cert.Length == 0 ? "Not tested" : char.ToUpperInvariant(cert[0]) + cert[1..];
            return cert.Length == 0 ? link : link + " · " + cert;
        }
    }

    private static string Short(CertificateReport r) => r.State == CertificateState.Unreadable ? "cannot be opened" : r.Words;

    internal static string Ms(double ms) => ms < 1 ? "under 1 ms" : ms.ToString("0", CultureInfo.InvariantCulture) + " ms";

    // ── What the server reports (server.status) ───────────────────────────

    public bool HasStatus => Status != null;
    public string JobsRunning => N(Status?.InFlight);
    public string JobsDone => N(Status?.Completed);
    public string JobsFailed => N(Status?.Failed);
    public string RunningFor => Status is { } s ? Span(s.UptimeSeconds) : "";
    public string LongestJob => Status is { } s ? Span(s.MaxMinutes * 60L) : "";
    public string AskedAt => Status is null ? "" : "as of " + _asked.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
        + (Status.AllowOverride ? "; a request may ask for a longer time" : "");
    public string ServerError => Status is { LastErrorMessage: { Length: > 0 } m } s ? $"Its last error: {m}" + (s.LastErrorCode is { Length: > 0 } c ? $" ({c})" : "") : "";
    public bool HasServerError => ServerError.Length > 0;

    private static string N(long? v) => v is { } n ? n.ToString("#,0", CultureInfo.InvariantCulture) : "";

    /// <summary>"45 s", "12 min", "3 h 5 min", "2 d 4 h".</summary>
    internal static string Span(long seconds)
    {
        if (seconds < 60) return seconds + " s";
        long min = seconds / 60;
        if (min < 60) return min + " min";
        long h = min / 60;
        if (h < 48) return min % 60 == 0 ? h + " h" : $"{h} h {min % 60} min";
        return h % 24 == 0 ? h / 24 + " d" : $"{h / 24} d {h % 24} h";
    }
}

/// <summary>One certificate file of a connection: the file's name, its state, and details on request.</summary>
public sealed class CertificateLineViewModel : ViewModelBase
{
    public CertificateReport Report { get; private set; } = new(CertificateState.NotSet, "");
    private string _notSet = "not chosen";

    internal void Set(CertificateReport r, string notSet)
    {
        Report = r;
        _notSet = notSet;
        foreach (string p in new[] { nameof(Report), nameof(FileName), nameof(Kind), nameof(Words), nameof(Details) }) this.RaisePropertyChanged(p);
    }

    public string FileName => Report.State == CertificateState.NotSet ? "none" : Report.FileName;
    public DotKind Kind => Report.NeedsAttention ? DotKind.Attention : Report.State == CertificateState.Valid ? DotKind.Good : DotKind.Idle;
    public string Words => Report.State == CertificateState.NotSet ? _notSet : Report.Words;

    public string Details => Report.State == CertificateState.NotSet ? "No file chosen."
        : !Report.IsRead ? Report.Path
        : string.Create(CultureInfo.InvariantCulture,
            $"{Report.Path}\nFor: {Report.Subject}\nSigned by: {Report.Issuer}\nValid from {Report.NotBefore:yyyy-MM-dd} to {Report.NotAfter:yyyy-MM-dd}\nThumbprint: {Report.Thumbprint}");
}
