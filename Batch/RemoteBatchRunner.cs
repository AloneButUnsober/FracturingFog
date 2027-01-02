// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Batch/RemoteBatchRunner.cs
// Headless --batch --remote --connection NAME --out PATH path. The request comes
// from the ordinary flags (#2506, RemoteRequestBuilder), or from the saved render
// preset --render names. Unlocks the saved connection with the vault master
// password from the console or, for the Command panel's Run, from standard input,
// drives one FFClientConnection round trip and writes the returned bytes to --out.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Client;
using FracturingFog.Server.Protocol;

namespace FracturingFog.Batch;

public static class RemoteBatchRunner
{
    public static int Run(BatchOptions opts) => Run(opts, ClientConnectionStore.LoadOrCreate());

    /// <summary>With the connections given: a test brings its own and leaves the saved ones alone.</summary>
    internal static int Run(BatchOptions opts, ClientConnectionStore connStore)
    {
        RenderRequestDto req;
        IReadOnlyList<string> notes = Array.Empty<string>();
        if (opts.RemotePreset != null)
        {
            var preset = RenderOptionsStore.LoadOrCreate().FindByName(opts.RemotePreset);
            if (preset == null)
            {
                Console.Error.WriteLine($"batch remote: render preset '{opts.RemotePreset}' not found");
                return 5;
            }
            req = preset.Request;
            if (opts.RemoteMaxMinutes != null) req.RequestedMaxMinutes = opts.RemoteMaxMinutes;
            if (opts.RemoteUnread.Count > 0)
                notes = new[] { $"the render preset is the request, so these were not read: {string.Join(", ", opts.RemoteUnread)}" };
        }
        else
        {
            try
            {
                req = RemoteRequestBuilder.Build(opts, out notes);
                opts.OutputPath = RemoteRequestBuilder.OutputPath(opts, req);
            }
            catch (InvalidOperationException ex)
            {
                Console.Error.WriteLine($"batch remote: {ex.Message}");
                return 2;
            }
        }
        // Sanity: never let a saved preset target a blocked fractal type; the
        // server would refuse anyway but we surface the failure earlier and
        // with a clearer message.
        if (string.Equals(req.FractalType, "UserEquation", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(req.FractalType, "Sandbox", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(req.FractalType, "UserBulb", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine($"batch remote: fractal type '{req.FractalType}' is not permitted for remote rendering");
            return 7;
        }

        var entry = connStore.Entries.FirstOrDefault(
            e => string.Equals(e.Name, opts.RemoteConnection, StringComparison.OrdinalIgnoreCase));
        if (entry == null)
        {
            Console.Error.WriteLine($"batch remote: connection '{opts.RemoteConnection}' not found");
            return 5;
        }

        string? pfxPassword = null;
        if (entry.SealedPfxPassword != null)
        {
            string master = PromptPasswordOnStdin($"Master password (vault for '{entry.Name}'): ");
            try { pfxPassword = connStore.UnlockPfxPassword(entry, master); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"batch remote: vault unlock failed: {ex.Message}");
                return 6;
            }
        }

        Console.WriteLine($"batch remote → {entry.Host}:{entry.Port}");
        if (opts.RemotePreset != null) Console.WriteLine($"  preset : {opts.RemotePreset}");
        else
        {
            Console.WriteLine($"  fractal: {req.FractalType}  region: {opts.RegionName ?? "(manual)"}");
            Console.WriteLine($"  theme  : {req.ThemeName}    quality: {req.QualityName}");
        }
        Console.WriteLine($"  mode   : {req.Mode}");
        Console.WriteLine($"  size   : {req.Width}x{req.Height}");
        Console.WriteLine($"  out    : {opts.OutputPath}");
        foreach (string note in notes) Console.WriteLine($"  note   : {note}");

        try
        {
            return RunAsync(opts, entry, pfxPassword, req).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"batch remote failed: {ex.GetType().Name}: {ex.Message}");
            if (opts.Verbose) Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }

    private static async Task<int> RunAsync(BatchOptions opts, ClientConnectionEntry entry,
        string? pfxPassword, RenderRequestDto req)
    {
        await using var conn = await FFClientConnection.ConnectAsync(new FFClientConnection.ConnectOptions
        {
            Host = entry.Host,
            Port = entry.Port,
            ClientCertPath = entry.ClientCertPath,
            ClientCertPassword = pfxPassword,
            ServerCaCertPath = string.IsNullOrEmpty(entry.ServerCaCertPath) ? null : entry.ServerCaCertPath,
        }, CancellationToken.None).ConfigureAwait(false);

        // CLI path always asks for inline bytes — the user gave a local --out.
        req.ReturnMode = "inline";

        RenderResponseDto resp = string.Equals(req.Mode, "video", StringComparison.OrdinalIgnoreCase)
            ? await conn.RenderVideoAsync(req, CancellationToken.None).ConfigureAwait(false)
            : await conn.RenderImageAsync(req, CancellationToken.None).ConfigureAwait(false);

        string? b64 = string.Equals(req.Mode, "video", StringComparison.OrdinalIgnoreCase)
            ? resp.Mp4BytesBase64
            : resp.PngBytesBase64;
        if (string.IsNullOrEmpty(b64))
        {
            Console.Error.WriteLine("batch remote: server returned no bytes");
            return 1;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(opts.OutputPath))!);
        byte[] bytes = Convert.FromBase64String(b64);
        // Atomic write so a crash mid-flush does not leave the user's
        // chosen output file truncated. Sibling .tmp + rename keeps an
        // existing output unmodified until the new bytes are durable.
        string tmp = opts.OutputPath + ".tmp";
        await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
        File.Move(tmp, opts.OutputPath, overwrite: true);
        Console.WriteLine($"saved {bytes.Length:N0} bytes → {opts.OutputPath}  ({resp.ElapsedMs} ms)");
        return 0;
    }

    private static string PromptPasswordOnStdin(string prompt)
    {
        // Redirected input (the Command panel's Run, a CI pipeline, "echo pw | FracturingFog"):
        // one line, and nothing is shown. ReadKey would throw here.
        if (Console.IsInputRedirected)
        {
            Console.WriteLine("Reading the master password from standard input.");
            using var input = Console.OpenStandardInput();
            return ReadPasswordLine(input, Console.InputEncoding);
        }
        Console.Write(prompt);

        var sb = new System.Text.StringBuilder();
        while (true)
        {
            ConsoleKeyInfo k;
            try { k = Console.ReadKey(intercept: true); }
            catch (InvalidOperationException)
            {
                // Late fallback if Console.IsInputRedirected returned
                // false but ReadKey still rejects (terminal-less host).
                Console.WriteLine();
                return Console.ReadLine() ?? sb.ToString();
            }
            if (k.Key == ConsoleKey.Enter) { Console.WriteLine(); break; }
            if (k.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0) sb.Length--;
                continue;
            }
            if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
        }
        return sb.ToString();
    }

    /// <summary>The first line of <paramref name="input"/>: UTF-8 (the app's Run writes it so), else, where
    /// the bytes are not UTF-8, the console's own encoding (a pipe from cmd).</summary>
    internal static string ReadPasswordLine(Stream input, System.Text.Encoding fallback)
    {
        var bytes = new List<byte>();
        for (int b = input.ReadByte(); b >= 0 && b != '\n'; b = input.ReadByte()) bytes.Add((byte)b);
        if (bytes.Count > 0 && bytes[^1] == '\r') bytes.RemoveAt(bytes.Count - 1);
        var raw = bytes.ToArray();
        try { return new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetString(raw).TrimStart('\uFEFF'); }
        catch (System.Text.DecoderFallbackException) { return fallback.GetString(raw); }
    }
}
