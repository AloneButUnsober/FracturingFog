// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// WavWriter.cs (#773)
//
// Writes a 16-bit PCM RIFF WAVE file as the samples arrive. Layout as in
// WavPcm.cs, from the same sources: Microsoft's WAVEFORMATEX reference and
// P. Kabal, "Wave File Specifications" (McGill MMSP Lab). See
// Docs/Resources-Bibliography.md#wave-file-format.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace FracturingFog.Audio
{
    /// <summary>
    /// Streaming writer for a 16-bit PCM WAVE file. The sizes in the header are
    /// brought up to date every few seconds, so a file cut short by a crash still
    /// opens. Not thread-safe.
    /// </summary>
    public sealed class WavWriter : IDisposable
    {
        /// <summary>The most sample bytes one file takes. <see cref="WavPcm"/> reads a file
        /// into one array, which holds just under 2 GiB. About three hours of 48 kHz stereo.</summary>
        public const long DefaultMaxDataBytes = 2_000_000_000;

        private const int HeaderBytes = 44;

        private readonly FileStream _file;
        private readonly long _maxData;
        private readonly long _headerEvery;
        private long _data, _headerAt;
        private byte[] _buf = new byte[16384];
        private bool _disposed;

        public int SampleRate { get; }
        public int Channels { get; }

        /// <summary>Whole frames (one sample per channel) written so far.</summary>
        public long Frames => _data / (2 * Channels);

        public TimeSpan Duration => TimeSpan.FromSeconds((double)Frames / SampleRate);

        /// <summary>Create <paramref name="path"/>. An existing file is never replaced (throws <see cref="IOException"/>).</summary>
        public WavWriter(string path, int sampleRate, int channels, long maxDataBytes = DefaultMaxDataBytes)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
            SampleRate = sampleRate;
            Channels = channels;
            _maxData = Math.Max(0, maxDataBytes) / (2 * channels) * (2 * channels);
            _headerEvery = 5L * sampleRate * channels * 2;
            _file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 16);
            _file.Write(Header());
        }

        /// <summary>Append interleaved samples in [-1, 1] (values outside are clipped, a
        /// broken last frame is dropped). False when the file is full: the part that fits
        /// is written.</summary>
        public bool Write(ReadOnlySpan<float> samples)
        {
            int n = samples.Length / Channels * Channels;
            int fits = (int)Math.Min(n, (_maxData - _data) / 2);
            for (int at = 0; at < fits;)
            {
                int count = Math.Min(fits - at, _buf.Length / 2);
                for (int i = 0; i < count; i++)
                {
                    float v = samples[at + i];
                    // A NaN from a driver becomes silence.
                    int s = float.IsNaN(v) ? 0 : (int)Math.Clamp(MathF.Round(v * 32768f), -32768f, 32767f);
                    BinaryPrimitives.WriteInt16LittleEndian(_buf.AsSpan(i * 2), (short)s);
                }
                _file.Write(_buf, 0, count * 2);
                _data += count * 2;
                at += count;
            }
            RefreshHeader();
            return fits == n;
        }

        /// <summary>Append <paramref name="frames"/> frames of silence. False when the file is full.</summary>
        public bool WriteSilence(long frames)
        {
            long want = Math.Max(0, frames) * 2 * Channels;
            long left = Math.Min(want, _maxData - _data);
            bool all = left == want;
            Array.Clear(_buf);
            while (left > 0)
            {
                int n = (int)Math.Min(left, _buf.Length);
                _file.Write(_buf, 0, n);
                _data += n;
                left -= n;
            }
            RefreshHeader();
            return all;
        }

        private void RefreshHeader()
        {
            if (_data - _headerAt < _headerEvery) return;
            PatchHeader();
        }

        private void PatchHeader()
        {
            _file.Position = 0;
            _file.Write(Header());
            _file.Position = HeaderBytes + _data;
            _file.Flush();
            _headerAt = _data;
        }

        private byte[] Header()
        {
            var h = new byte[HeaderBytes];
            Encoding.ASCII.GetBytes("RIFF", h);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), (uint)(HeaderBytes - 8 + _data));
            Encoding.ASCII.GetBytes("WAVEfmt ", h.AsSpan(8));
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(16), 16);
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(20), WavPcm.FormatPcm);
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(22), (ushort)Channels);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(24), (uint)SampleRate);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(28), (uint)(SampleRate * Channels * 2));
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(32), (ushort)(Channels * 2));
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(34), 16);
            Encoding.ASCII.GetBytes("data", h.AsSpan(36));
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(40), (uint)_data);
            return h;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { PatchHeader(); }
            finally { _file.Dispose(); }
        }
    }
}
