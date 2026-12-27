using Gaia.Sdk.Code;
using GaiaCode.Services;
using NAudio.Wave;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace GaiaCode.Audio;

/// <summary>The live channel is 24 kHz mono PCM16. No recording is written to disk.</summary>
internal sealed class WindowsVoiceAudio : IVoiceAudio
{
    private readonly WaveFormat format = new(24000, 16, 1);
    private readonly MicrophoneBuffer frames = new();
    private readonly object gate = new();
    private WaveInEvent? input;
    private WaveOutEvent? output;
    private BufferedWaveProvider? buffer;
    private volatile bool deviceLost;

    public void SetMicrophone(bool enabled)
    {
        if (!enabled)
        {
            var active = input;
            lock (gate)
            {
                input = null;
                frames.Clear();
            }
            if (active != null)
            {
                active.DataAvailable -= Receive;
                active.RecordingStopped -= OnStopped;
                active.Dispose();
            }

            return;
        }

        if (input != null)
            return;

        // WaveInEvent otherwise chooses device zero even if Windows has a
        // different preferred microphone. Resolve the default on every open.
        input = new WaveInEvent { DeviceNumber = -1, WaveFormat = format, BufferMilliseconds = 100 };
        input.DataAvailable += Receive;
        input.RecordingStopped += OnStopped;
        try
        {
            input.StartRecording();
        }
        catch
        {
            SetMicrophone(false);
            throw;
        }
    }

    private void OnStopped(object? sender, StoppedEventArgs args)
    {
        if (sender == input || sender == output)
            deviceLost = true;
    }

    private void Receive(object? sender, WaveInEventArgs args)
    {
        var samples = args.Buffer.AsSpan(0, args.BytesRecorded);
        lock (gate)
        {
            if (sender == input && !samples.IsEmpty)
                frames.Append(samples);
            samples.Clear();
        }
    }

    public byte[]? TakeFrame()
    {
        if (deviceLost)
            throw new InvalidOperationException("Audio device disconnected.");

        lock (gate)
            return frames.Take();
    }

    public void Play(byte[] pcm)
    {
        if (deviceLost)
            throw new InvalidOperationException("Audio device disconnected.");

        if (output == null)
        {
            buffer = new BufferedWaveProvider(format) { BufferDuration = TimeSpan.FromSeconds(20) };
            output = new WaveOutEvent { DesiredLatency = 90 };
            output.PlaybackStopped += OnStopped;
            output.Init(buffer);
            output.Play();
        }

        buffer!.AddSamples(pcm, 0, pcm.Length);
    }

    public void Clear() => buffer?.ClearBuffer();

    public async Task FinishPlaybackAsync(CancellationToken token)
    {
        if (buffer is not { } pending || output is not { } speaker)
            return;

        // A provider may close its stream in the same response as the final speech frame.
        // Let the Windows device finish playing the queued audio before releasing it.
        var remaining = pending.BufferedDuration + TimeSpan.FromSeconds(1);
        long deadline = Environment.TickCount64 + (long)remaining.TotalMilliseconds;
        while (pending.BufferedBytes > 0 && !deviceLost && Environment.TickCount64 < deadline)
            await Task.Delay(20, token);

        token.ThrowIfCancellationRequested();
        if (deviceLost || pending.BufferedBytes > 0)
            throw new InvalidOperationException("Audio playback stopped before the last frame.");

        await Task.Delay(speaker.DesiredLatency, token);
    }

    public void Dispose()
    {
        try { SetMicrophone(false); }
        finally
        {
            if (output != null)
            {
                output.PlaybackStopped -= OnStopped;
                output.Dispose();
                output = null;
            }

            buffer = null;
        }
    }

    public static async Task PlayClipAsync(CodeSpeechAudio audio, CancellationToken token)
    {
        using var memory = new MemoryStream(audio.Audio, writable: false);
        using var stream = memory.AsRandomAccessStream();
        using var source = MediaSource.CreateFromStream(stream, audio.MimeType);
        using var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Speech, CommandManager = { IsEnabled = false } };
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Ended(MediaPlayer sender, object args) => completion.TrySetResult();
        void Failed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
            completion.TrySetException(new InvalidDataException("Windows cannot play this clip."));

        player.MediaEnded += Ended;
        player.MediaFailed += Failed;
        try
        {
            token.ThrowIfCancellationRequested();
            player.Source = source;
            player.Play();
            await completion.Task.WaitAsync(token);
        }
        finally
        {
            player.MediaEnded -= Ended;
            player.MediaFailed -= Failed;
            player.Source = null;
        }
    }
}
