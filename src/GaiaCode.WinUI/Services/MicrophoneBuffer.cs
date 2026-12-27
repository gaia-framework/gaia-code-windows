using GaiaCode.Services;

namespace GaiaCode.Audio;

/// <summary>PCM16 mono at 24 kHz. Synchronization belongs to the capture device.</summary>
internal sealed class MicrophoneBuffer
{
    private const int BytesPerSecond = 24_000 * sizeof(short);
    private const int FrameLimit = BytesPerSecond / 2;

    // Keep a bounded ring so draining a retry backlog never shifts the entire
    // queue under the audio callback lock. Only allocate on first capture.
    internal static int Capacity => VoiceExchangeTiming.CaptureSeconds * BytesPerSecond;

    private byte[] samples = [];
    private int head;
    private int count;

    public bool Overrun { get; private set; }

    public void Append(ReadOnlySpan<byte> pcm)
    {
        if (pcm.IsEmpty)
            return;

        if (samples.Length == 0)
            samples = new byte[Capacity];

        Overrun |= pcm.Length > samples.Length - count;
        if (pcm.Length > samples.Length)
            pcm = pcm[^samples.Length..];

        int overflow = count + pcm.Length - samples.Length;
        if (overflow > 0)
        {
            head = (head + overflow) % samples.Length;
            count -= overflow;
        }

        int tail = (head + count) % samples.Length;
        int first = Math.Min(pcm.Length, samples.Length - tail);
        pcm[..first].CopyTo(samples.AsSpan(tail));
        pcm[first..].CopyTo(samples);
        count += pcm.Length;
    }

    public byte[]? Take()
    {
        if (count == 0)
            return null;

        int length = Math.Min(count, FrameLimit);
        var frame = new byte[length];
        int first = Math.Min(length, samples.Length - head);
        var start = samples.AsSpan(head, first);
        var end = samples.AsSpan(0, length - first);
        start.CopyTo(frame);
        end.CopyTo(frame.AsSpan(first));
        start.Clear();
        end.Clear();
        head = (head + length) % samples.Length;
        Overrun = false;
        count -= length;
        return frame;
    }

    public void Clear()
    {
        if (count != 0)
            Array.Clear(samples);

        head = 0;
        count = 0;
        Overrun = false;
    }
}
