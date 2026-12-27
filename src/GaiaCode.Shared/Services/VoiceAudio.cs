using Gaia.Sdk.Code;

namespace GaiaCode.Services;

public interface IVoiceAudio : IDisposable
{
    /// <summary>True if the active devices stopped or Windows selected new defaults.</summary>
    bool RouteChanged { get; }

    void OpenPlayback();

    void SetMicrophone(bool enabled);

    /// <summary>Transfers ownership of the next PCM frame. The caller clears it after sending.</summary>
    byte[]? TakeFrame();

    void Play(byte[] pcm);

    void Clear();

    Task FinishPlaybackAsync(CancellationToken token);
}

/// <summary>One speaker per workbench. A new play action cancels the previous stream and outstanding HTTP reads.</summary>
public sealed class ClipPlayback(Func<CodeSpeechAudio, CancellationToken, Task> play)
{
    private CancellationTokenSource? current;

    public object? Owner { get; private set; }

    public event Action? Changed;

    public void Stop()
    {
        if (current == null)
            return;

        var previous = current;
        current = null;
        Owner = null;
        previous.Cancel();
        Changed?.Invoke();
    }

    public async Task ToggleAsync(object owner, Func<int, CancellationToken, Task<CodeSpeechAudio>> read)
    {
        bool same = ReferenceEquals(owner, Owner);
        Stop();
        if (same)
            return;

        using var playback = new CancellationTokenSource();
        current = playback;
        Owner = owner;
        Changed?.Invoke();
        try
        {
            int parts = 1;
            for (int part = 0; part < parts; part++)
            {
                playback.Token.ThrowIfCancellationRequested();
                var clip = await read(part, playback.Token);
                playback.Token.ThrowIfCancellationRequested();
                if (part == 0)
                    parts = clip.Parts;
                if (parts <= 0 || clip.Parts != parts)
                    throw new InvalidDataException("Audio changed while playing.");

                await play(clip, playback.Token);
            }
        }
        catch (Exception) when (playback.IsCancellationRequested)
        {
            // Cancellation may surface as an HTTP or Windows media error after the source is disposed.
        }
        finally
        {
            if (ReferenceEquals(playback, current))
            {
                current = null;
                Owner = null;
                Changed?.Invoke();
            }
        }
    }
}
