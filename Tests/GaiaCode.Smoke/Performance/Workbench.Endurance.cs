#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Audio;
using GaiaCode.ViewModels;
using System.Diagnostics;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public VoiceEndurance? Endurance { get; private set; }

        public Uri StartEndurance(VoiceEndurance run)
        {
            Endurance = run;
            stop.CancelAfter(TimeSpan.FromSeconds(run.Seconds + 35));
            return Start();
        }
    }

    // Simulate the 100 ms device callbacks elapsed since the last poll, including
    // time spent blocked in the HTTP client. Never open the physical microphone.
    private sealed class ContinuousCapture
    {
        private readonly MicrophoneBuffer queue = new();
        private readonly Stopwatch elapsed = new();
        private readonly byte[] packet = new byte[4800];

        public int Packets { get; private set; }

        public static byte Marker(int index) => (byte)(index % 251 + 1);

        public byte[]? Take()
        {
            elapsed.Start();
            long due = elapsed.ElapsedMilliseconds / 100 + 1;
            while (Packets < due)
            {
                packet.AsSpan().Fill(Marker(Packets++));
                queue.Append(packet);
            }

            Ensure(!queue.Overrun);
            return queue.Take();
        }
    }

    private sealed class VoiceEndurance(int seconds)
    {
        private static readonly byte[] Silence = new byte[4800];
        private readonly Stopwatch elapsed = new();
        private CodeVoiceExchange? previous;
        private string? frame;
        private int failures;

        public int Seconds => seconds;
        public int Exchanges { get; private set; }
        public int Replays { get; private set; }
        public int Captured { get; private set; }
        public int Packets { get; private set; }
        public int Outputs { get; private set; }
        public int Texts { get; private set; }
        public int Captions { get; private set; }
        public string? Reject { get; init; }
        public int Rejections { get; private set; }
        public bool? FailedWithFinalAudio { get; init; }

        private bool VerifyVoiceInput(JsonElement body, int sequence)
        {
            bool typed = body.TryGetProperty("text", out var text);
            if (typed)
            {
                Ensure(text.GetString() == "Check progress" && !body.TryGetProperty("pcm", out _));
                Texts++;
            }
            else if (sequence > 0 && body.TryGetProperty("pcm", out var input))
            {
                var pcm = input.GetBytesFromBase64();
                Ensure(pcm.Length is > 0 and <= 24_000 && pcm.Length % Silence.Length == 0);
                for (int offset = 0; offset < pcm.Length; offset += Silence.Length)
                    Ensure(!pcm.AsSpan(offset, Silence.Length).ContainsAnyExcept(ContinuousCapture.Marker(Packets++)));

                Captured++;
            }
            return typed;
        }

        private void QueueVoiceOutput(int sequence, bool typed)
        {
            var done = elapsed.Elapsed.TotalSeconds >= seconds;
            var events = new List<CodeVoiceEvent>();
            if (sequence > 0)
            {
                Outputs++;
                events.Add(new("audio", Silence));
            }

            if (sequence % 30 == 3 || typed)
            {
                Captions++;
                events.Add(new("transcript", Id: $"fixture-{sequence}", Speaker: "assistant", Text: "Checking."));
            }

            previous = new(!done, done, events.ToArray());
            var transientFailure = typed || sequence % 701 == 700;
            failures = sequence switch
            {
                3 => 2,
                _ when transientFailure => 1,
                _ => 0
            };
        }

        private (object, string) RejectExchange(string reason)
        {
            Rejections++;
            return reason switch
            {
                "nonretryable" => (new { retryable = false }, "503 Service Unavailable"),
                "uncertain" => (new { uncertain = true }, "503 Service Unavailable"),
                _ => (new { message = "Rejected." }, reason)
            };
        }

        public async Task<(object, string)> ExchangeAsync(JsonElement body, CancellationToken token)
        {
            elapsed.Start();
            var sequence = body.GetProperty("sequence").GetInt32();
            Ensure(body.GetProperty("id").GetString() == "qa-call");
            if (sequence == 1 && FailedWithFinalAudio is { } closed)
            {
                CodeVoiceEvent[] final = [new("audio", Silence), new("error", Message: "Provider disconnected.")];
                return (new CodeVoiceExchange(false, closed, final), "200 OK");
            }

            if (sequence == 1 && Reject is { } reason)
                return RejectExchange(reason);

            if (sequence == Exchanges - 1)
            {
                Ensure(previous != null && frame == body.GetRawText());
                Replays++;
            }
            else
            {
                Ensure(sequence == Exchanges++);
                frame = body.GetRawText();
                var typed = VerifyVoiceInput(body, sequence);
                QueueVoiceOutput(sequence, typed);
                if (sequence == 100 && seconds >= 60)
                    await Task.Delay(6300, token);
                else if (sequence % 41 == 7)
                    await Task.Delay(160, token);
            }

            if (failures > 0)
            {
                var status = failures-- == 2 ? "503 Service Unavailable" : "504 Gateway Timeout";
                return (new { message = "Response interrupted." }, status);
            }

            return (previous!, "200 OK");
        }
    }

    // The local call exercises WinUI, the paired SDK and the Windows output device.
    // Input is synthetic, all output is silence and the physical microphone is never opened.
    internal static async Task<string> VerifyEnduranceAsync(int seconds)
    {
        Ensure(seconds is >= 5 and <= 1800);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(seconds + 30));
        var token = limit.Token;
        using var fixture = new ToolsFixture { WithVoice = true, WithEffort = true };
        var run = new VoiceEndurance(seconds);
        using var peer = await CodeConnection.PairAsync(fixture.StartEndurance(run), "fixture", token);
        var capture = new ContinuousCapture();
        var device = new SilentCallDevice(output: new WindowsVoiceAudio()) { Capture = capture };
        var model = new VoiceCallViewModel(peer.Speech, "demo", null, new("Northwind", "live", "marin"),
            () => device, textInput: true);
        bool retryShown = false;
        model.PropertyChanged += (_, _) => retryShown |= model.Retrying;
        var duration = Stopwatch.StartNew();
        var log = Path.Combine(AppContext.BaseDirectory, "endurance.txt");
        await File.WriteAllTextAsync(log, "");
        var call = model.RunAsync(token);
        try
        {
            while (!call.IsCompleted && model.Messages.Count == 0)
                await Task.Delay(20, token);

            Ensure(model.Submit("Check progress"));
            while (!call.IsCompleted)
            {
                var progress = $"{duration.Elapsed.TotalSeconds:F1}s, {run.Exchanges} exchanges, " +
                    $"{run.Replays} retries, {device.Played} frames, {model.Messages.Count} captions, " +
                    $"{GC.GetTotalMemory(false) / 1024} KiB managed heap.";
                await File.AppendAllTextAsync(log, progress + Environment.NewLine);
                await Task.WhenAny(call, Task.Delay(30000, token));
                token.ThrowIfCancellationRequested();
            }

            await call;
            Ensure(retryShown && !model.Retrying);
            Ensure(model.Notice == "" && !model.Active && !model.Ready && !model.Sending);
            Ensure(device.Disposed && !device.Recording && device.PlaybackFinished && !device.HeardSpeech);
            Ensure(run.Exchanges > 0 && run.Replays >= 3 && run.Texts == 1 && device.Frames == run.Captured);
            Ensure(device.FrameCleared && run.Packets == capture.Packets && run.Packets > run.Captured);
            Ensure(model.Messages.Count == run.Captions && device.Played == run.Outputs);
            return $"PASS {duration.Elapsed.TotalSeconds:F1}s continuous WinUI loopback. {run.Exchanges} exchanges, " +
                $"{run.Replays} identical retries, {run.Texts} submitted text, " +
                $"{run.Packets} ordered 100 ms synthetic packets in {run.Captured} inputs, " +
                $"{run.Outputs} silent Windows output frames, {run.Captions} unique captions. " +
                "Final audio drained. Capture and playback released. No physical capture or cloud service.";
        }
        finally
        {
            model.Stop();
            await call;
        }
    }
}
#endif
