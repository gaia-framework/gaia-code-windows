using Gaia.Sdk.Code;
using GaiaCode.Services;
using NAudio.Wave;
using Windows.Media.Core;
using Windows.Media.Devices;
using Windows.Media.Playback;

namespace GaiaCode.Audio;

/// <summary>The live channel is 24 kHz mono PCM16. No recording is written to disk.</summary>
internal sealed class WindowsVoiceAudio : IVoiceAudio
{
    private readonly WaveFormat format = new(24000, 16, 1);
    private readonly MicrophoneBuffer frames = new();
    private readonly System.Threading.Lock gate = new();
    private WaveInEvent? input;
    private WaveOutEvent? output;
    private CallPlaybackBuffer? buffer;
    private volatile bool routeChanged;

    public bool RouteChanged => routeChanged;

    public bool InputDropped { get; private set; }

    internal WindowsVoiceAudio()
    {
        MediaDevice.DefaultAudioCaptureDeviceChanged += CaptureChanged;
        try
        {
            MediaDevice.DefaultAudioRenderDeviceChanged += RenderChanged;
        }
        catch
        {
            MediaDevice.DefaultAudioCaptureDeviceChanged -= CaptureChanged;
            throw;
        }
    }

    private void CaptureChanged(object sender, DefaultAudioCaptureDeviceChangedEventArgs args)
    {
        if (args.Role == AudioDeviceRole.Default)
            PauseRoute();
    }

    private void RenderChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs args)
    {
        if (args.Role == AudioDeviceRole.Default)
            PauseRoute();
    }

    private void PauseRoute()
    {
        // A notification can arrive while an HTTP exchange is still in flight.
        // Discard queued sound immediately. The UI loop owns device disposal.
        lock (gate)
        {
            routeChanged = true;
            frames.Clear();
            buffer?.Clear();
        }
    }

    public void SetMicrophone(bool enabled)
    {
        if (!enabled)
        {
            WaveInEvent? active;
            lock (gate)
            {
                active = input;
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

        if (input != null || routeChanged)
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
        if (sender != null && (sender == input || sender == output))
            PauseRoute();
    }

    private void Receive(object? sender, WaveInEventArgs args)
    {
        var samples = args.Buffer.AsSpan(0, args.BytesRecorded);
        lock (gate)
        {
            if (!routeChanged && sender == input && !samples.IsEmpty)
                frames.Append(samples);

            samples.Clear();
        }
    }

    public byte[]? TakeFrame()
    {
        lock (gate)
        {
            InputDropped = frames.Overrun;
            return routeChanged ? null : frames.Take();
        }
    }

    public void OpenPlayback()
    {
        if (output != null || routeChanged)
            return;

        buffer = new CallPlaybackBuffer(format);
        output = new WaveOutEvent { DeviceNumber = -1, DesiredLatency = 90 };
        output.PlaybackStopped += OnStopped;
        output.Init(buffer);
        output.Play();
    }

    public void Play(byte[] pcm)
    {
        OpenPlayback();
        lock (gate)
        {
            if (!routeChanged)
                buffer!.Add(pcm);
        }
    }

    public void Clear() => buffer?.Clear();

    public async Task FinishPlaybackAsync(CancellationToken token)
    {
        if (buffer is not { } pending || output is not { } speaker)
            return;

        // A provider may close its stream in the same response as the final speech frame.
        // Let the Windows device finish playing the queued audio before releasing it.
        pending.Drain();
        var remaining = pending.BufferedDuration + TimeSpan.FromSeconds(1);
        long deadline = Environment.TickCount64 + (long)remaining.TotalMilliseconds;
        while (pending.BufferedBytes > 0 && !routeChanged && Environment.TickCount64 < deadline)
            await Task.Delay(20, token);

        token.ThrowIfCancellationRequested();
        if (routeChanged || pending.BufferedBytes > 0)
            throw new InvalidOperationException("Audio playback stopped before the last frame.");

        await Task.Delay(speaker.DesiredLatency, token);
    }

    public void Dispose()
    {
        MediaDevice.DefaultAudioCaptureDeviceChanged -= CaptureChanged;
        MediaDevice.DefaultAudioRenderDeviceChanged -= RenderChanged;
        try
        {
            SetMicrophone(false);
        }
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
