using NAudio.Wave;

namespace GaiaCode.Audio;

/// <summary>Bounded PCM playback with a short pre-roll at each speech onset.</summary>
internal sealed class CallPlaybackBuffer(WaveFormat format, TimeProvider? clock = null) : IWaveProvider
{
    private readonly System.Threading.Lock gate = new();
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly BufferedWaveProvider queue = new(format)
    {
        // The service can return up to 30 seconds of queued audio in a single response.
        // Allow one more burst to arrive while the first is playing.
        BufferDuration = TimeSpan.FromSeconds(60),
        ReadFully = false
    };

    private long? firstPacket;
    private bool playing;
    private bool draining;

    public WaveFormat WaveFormat => queue.WaveFormat;

    public TimeSpan BufferedDuration => queue.BufferedDuration;

    public int BufferedBytes => queue.BufferedBytes;

    public void Add(byte[] samples)
    {
        lock (gate)
        {
            if (!playing && firstPacket == null)
                firstPacket = time.GetTimestamp();

            queue.AddSamples(samples, 0, samples.Length);
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        lock (gate)
        {
            // Frame polls arrive 100 ms apart, or 200 ms on mute. Prime just the onset, never
            // each device read. A short single reply must also play without a successor.
            int read = 0;
            if (draining || firstPacket == null || queue.BufferedDuration.TotalMilliseconds >= 300 ||
                time.GetElapsedTime(firstPacket.Value).TotalMilliseconds >= 130)
            {
                firstPacket = null;
                read = queue.Read(buffer, offset, count);
                // A full callback may consume the last queued byte just before
                // more PCM arrives. Re-prime only after a real underrun.
                if (count > 0)
                    playing = read == count;
            }

            buffer.AsSpan(offset + read, count - read).Clear();
            return count;
        }
    }

    public void Drain()
    {
        lock (gate)
            draining = true;
    }

    public void Clear()
    {
        lock (gate)
        {
            firstPacket = null;
            playing = false;
            draining = false;
            queue.ClearBuffer();
        }
    }
}
