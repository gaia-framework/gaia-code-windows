#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Audio;
using GaiaCode.ViewModels;
using NAudio.Wave;
using System.Diagnostics;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed class PlaybackClock : TimeProvider
    {
        public long Milliseconds { get; set; }

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Milliseconds;
    }

    internal static async Task<string> VerifyVoiceTimingAsync()
    {
        VerifyMicrophoneBuffer();
        VerifyPlaybackBoundaries();

        var elapsed = Stopwatch.StartNew();
        var listening = VerifyPlaybackJitter(100);
        var muted = VerifyPlaybackJitter(200);
        elapsed.Stop();

        string[] terminal = ["401 Unauthorized", "403 Forbidden", "409 Conflict", "410 Gone", "429 Too Many Requests",
            "nonretryable", "uncertain"];
        foreach (var status in terminal)
            await VerifyRejectedExchangeAsync(status, expected: 1);

        await VerifyRejectedExchangeAsync("503 Service Unavailable", expected: 3);
        await VerifyFinalAudioAsync(closed: true);
        await VerifyFinalAudioAsync(closed: false);
        foreach (var interruption in Enum.GetValues<CaptureChange>().Where(value => value != CaptureChange.None))
            await VerifyRejectedExchangeAsync("502 Bad Gateway", expected: 1, interruption);

        return $"PASS Two accelerated hours of PCM in {elapsed.Elapsed.TotalSeconds:F2}s. " +
            $"{listening} listening and {muted} muted packets with jitter, no dropped bytes, inserted gaps or reordering. " +
            "19 s microphone catch-up, bounded overflow, final speech on provider failure, interruption, two 30 s bursts, drain and cleanup. " +
            "No retry on 401/403/409/410/429, uncertainty or explicit refusal. Bounded 503 retry. " +
            "No microphone replay after stop, mute, mute/unmute or device loss during 502 backoff.";
    }

    private static void VerifyPlaybackBoundaries()
    {
        var clock = new PlaybackClock();
        var audio = new CallPlaybackBuffer(new WaveFormat(24000, 16, 1), clock);
        byte[] shortReply = [1, 2, 3, 4];
        var output = new byte[8];
        audio.Add(shortReply);
        audio.Read(output, 0, output.Length);
        Ensure(audio.BufferedBytes == shortReply.Length && output.All(value => value == 0));
        clock.Milliseconds = 130;
        audio.Read(output, 0, output.Length);
        Ensure(output.AsSpan(0, 4).SequenceEqual(shortReply) && audio.BufferedBytes == 0);

        // Consuming exactly the queued samples isn't an underrun. The next
        // packet arriving before the next callback must join the same reply.
        audio.Add(shortReply);
        clock.Milliseconds += 130;
        audio.Read(output, 0, 4);
        Ensure(output.AsSpan(0, 4).SequenceEqual(shortReply) && audio.BufferedBytes == 0);
        audio.Add(shortReply);
        audio.Read(output, 4, 4);
        Ensure(output.AsSpan(4, 4).SequenceEqual(shortReply) && audio.BufferedBytes == 0);

        // Once a callback actually runs dry the next reply gets its normal pre-roll.
        audio.Read(output, 0, output.Length);
        audio.Add(shortReply);
        audio.Read(output, 0, output.Length);
        Ensure(output.All(value => value == 0) && audio.BufferedBytes == 4);
        audio.Clear();

        audio.Add(shortReply);
        audio.Clear();
        clock.Milliseconds += 200;
        audio.Read(output, 0, output.Length);
        Ensure(output.All(value => value == 0));

        // Each exchange may deliver a full 30 s backlog. Never discard the end.
        var burst = new byte[30 * 48000];
        audio.Add(burst);
        audio.Add(burst);
        Ensure(audio.BufferedBytes == 2 * burst.Length);
        audio.Clear();
        audio.Add(shortReply);
        audio.Drain();
        audio.Read(output, 2, 6);
        Ensure(audio.BufferedBytes == 0 && output.AsSpan(2, 4).SequenceEqual(shortReply));
    }

    // Each packet is filled with a different non-zero marker. Verify all payload bytes
    // in order across irregular arrivals and 45 ms device callbacks using a virtual clock.
    private static int VerifyPlaybackJitter(int pollMilliseconds)
    {
        const int duration = 3_600_000;
        const int deviceMilliseconds = 45;
        const int bytesPerMillisecond = 48;
        const int expected = duration * bytesPerMillisecond;
        var clock = new PlaybackClock();
        var audio = new CallPlaybackBuffer(new WaveFormat(24000, 16, 1), clock);
        var packet = new byte[pollMilliseconds * bytesPerMillisecond];
        var output = new byte[deviceMilliseconds * bytesPerMillisecond];
        var jitter = new Random(42);
        int arrival = 0;
        int sent = 0;
        int heard = 0;
        static byte Marker(int index) => (byte)(index % 251 + 1);

        for (int time = 0; time <= duration + 500 && heard < expected; time += deviceMilliseconds)
        {
            clock.Milliseconds = time;
            if (sent * pollMilliseconds < duration && time >= arrival)
            {
                packet.AsSpan().Fill(Marker(sent++));
                audio.Add(packet);
                arrival = sent * pollMilliseconds + jitter.Next(0, 55);
            }

            Ensure(audio.Read(output, 0, output.Length) == output.Length);
            if (heard == 0 && output[0] == 0)
                continue;

            var remaining = output.AsSpan();
            while (!remaining.IsEmpty && heard < expected)
            {
                int bytes = Math.Min(remaining.Length, packet.Length - heard % packet.Length);
                Ensure(!remaining[..bytes].ContainsAnyExcept(Marker(heard / packet.Length)));
                heard += bytes;
                remaining = remaining[bytes..];
            }

            Ensure(!remaining.ContainsAnyExcept((byte)0));
        }

        Ensure(heard == expected && audio.BufferedBytes == 0);
        return sent;
    }

    private enum CaptureChange { None, Stop, Mute, MuteAndResume, DeviceLoss }

    private static async Task VerifyFinalAudioAsync(bool closed)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var fixture = new ToolsFixture { WithVoice = true };
        var run = new VoiceEndurance(5) { FailedWithFinalAudio = closed };
        using var peer = await CodeConnection.PairAsync(fixture.StartEndurance(run), "fixture", limit.Token);
        var device = new SilentCallDevice();
        var model = new VoiceCallViewModel(peer.Speech, "demo", null, new("demo", "live", "lake"), () => device);

        await model.RunAsync(limit.Token);

        Ensure(!limit.IsCancellationRequested && !model.Active && !model.Ready && device.Disposed);
        Ensure(device.Played == 1 && device.PlaybackFinished && device.FrameCleared);
        Ensure(model.Notice.Contains("voice provider") && fixture.CallsEnded == (closed ? 0 : 1));
    }

    private static async Task VerifyRejectedExchangeAsync(string status, int expected,
        CaptureChange interruption = CaptureChange.None)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var fixture = new ToolsFixture { WithVoice = true };
        var run = new VoiceEndurance(5) { Reject = status };
        using var peer = await CodeConnection.PairAsync(fixture.StartEndurance(run), "fixture", limit.Token);
        var device = new SilentCallDevice();
        var model = new VoiceCallViewModel(peer.Speech, "demo", null, new("demo", "live", "lake"), () => device);
        var call = model.RunAsync(limit.Token);
        if (interruption != CaptureChange.None)
        {
            while (run.Rejections == 0 && !call.IsCompleted)
                await Task.Delay(10, limit.Token);

            InterruptRejectedExchange(interruption, model, device);
        }

        await call;
        Ensure(!limit.IsCancellationRequested && !model.Active && !model.Ready && device.Disposed);
        Ensure(device.Frames == 1 && device.FrameCleared && run.Rejections == expected && fixture.CallsEnded == 1);
        Ensure(interruption == CaptureChange.Stop ? model.Notice == "" : model.Notice.Length > 0);
        if (interruption is CaptureChange.Mute or CaptureChange.MuteAndResume or CaptureChange.DeviceLoss)
            Ensure(model.Notice.Contains("microphone changed"));
    }

    private static void InterruptRejectedExchange(CaptureChange interruption, VoiceCallViewModel model, SilentCallDevice device)
    {
        if (interruption == CaptureChange.Stop)
            model.Stop();
        else if (interruption == CaptureChange.DeviceLoss)
            device.RouteChanged = true;
        else
        {
            model.ToggleMute();
            if (interruption == CaptureChange.MuteAndResume)
                model.ToggleMute();
        }
    }
}
#endif
