namespace GaiaCode.Audio;

/// <summary>PCM16 mono at 24 kHz. Synchronization belongs to the capture device.</summary>
internal sealed class MicrophoneBuffer
{
    // Send up to one full exchange after a transport delay, retaining only the newest
    // half-second across longer stalls so the microphone does not fall behind the call.
    private readonly byte[] samples = new byte[24_000];
    private int count;

    public void Append(ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length > samples.Length)
            pcm = pcm[^samples.Length..];

        int overflow = count + pcm.Length - samples.Length;
        if (overflow > 0)
        {
            samples.AsSpan(overflow, count - overflow).CopyTo(samples);
            count -= overflow;
        }

        pcm.CopyTo(samples.AsSpan(count));
        count += pcm.Length;
    }

    public byte[]? Take()
    {
        if (count == 0)
            return null;

        var frame = samples[..count];
        Clear();
        return frame;
    }

    public void Clear()
    {
        samples.AsSpan(0, count).Clear();
        count = 0;
    }
}
