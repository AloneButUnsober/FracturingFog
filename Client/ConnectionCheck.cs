// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Client/ConnectionCheck.cs
// #2505 — "Test connection": the mutual-TLS connection a render makes, then one server.status call.
// Nothing is rendered.

using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Server.Protocol;

namespace FracturingFog.Client;

/// <param name="Status">What the server said; null when the check failed.</param>
/// <param name="RoundTripMs">The time of the status call alone, without setting the connection up.</param>
/// <param name="Problem">Why it failed, in one sentence; empty when it worked.</param>
public sealed record ConnectionCheckResult(ServerStatusDto? Status, double RoundTripMs, string Problem)
{
    public bool Ok => Status != null;
}

public static class ConnectionCheck
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Connects as a render does and asks for the status. Only a cancel by the caller throws.</summary>
    public static async Task<ConnectionCheckResult> RunAsync(
        FFClientConnection.ConnectOptions opts, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        TimeSpan limit = timeout ?? DefaultTimeout;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limit);
        bool connected = false;
        try
        {
            await using var conn = await FFClientConnection.ConnectAsync(opts, cts.Token).ConfigureAwait(false);
            connected = true;
            var sw = Stopwatch.StartNew();
            var status = await conn.GetStatusAsync(cts.Token).ConfigureAwait(false);
            return new(status, sw.Elapsed.TotalMilliseconds, "");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Failed($"No answer from {opts.Host}:{opts.Port} within {limit.TotalSeconds:0} seconds. Check the address, the port and the firewall.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed(Explain(ex, connected, opts));
        }
    }

    private static ConnectionCheckResult Failed(string why) => new(null, 0, why);

    internal static string Explain(Exception ex, bool connected, FFClientConnection.ConnectOptions opts) => ex switch
    {
        FFServerException s => $"The server answered with an error: {s.Error.Message} ({s.Error.Code}).",
        InvalidOperationException { InnerException: SocketException se } => se.SocketErrorCode switch
        {
            SocketError.ConnectionRefused => $"Nothing listens at {opts.Host}:{opts.Port}. Is the server running, and is this its port?",
            SocketError.HostNotFound or SocketError.NoData => $"There is no computer named {opts.Host} on this network.",
            _ => $"{opts.Host}:{opts.Port} cannot be reached ({se.SocketErrorCode}).",
        },
        AuthenticationException => "The server's certificate was not accepted: it is not signed by the server CA of this connection, or the server refused the client certificate.",
        CryptographicException => "A certificate of this connection cannot be opened: wrong password, or not a .pfx file.",
        // TLS 1.3 tells the client only at the first read that its certificate was refused.
        IOException when connected => "The server closed the connection. It probably does not accept this client certificate.",
        IOException => "The server closed the connection while it was being set up.",
        _ => $"{ex.GetType().Name}: {ex.Message}",
    };
}
