#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Audio;
using GaiaCode.Controls;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Diagnostics;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string CallProviderName = "Northwind";
    private const string CedarVoice = "cedar";
    private const string SessionIdProperty = "sessionId";
    private const string VoicePrompt = "What changed on phones?";
    private const string AssistantSpeaker = "assistant";
    private const string TranscriptEvent = "transcript";
    private const string PreviousCallId = "previous";
    private const string StartCallButton = "StartCall";
    private const string CallTextInput = "TextInput";
    private const string TranscriptList = "Transcript";
    private const string ListenButton = "Listen";
    private const string UnsentDraft = "Do not send my draft.";
    private const string VoiceAnswer = "The calendar now fits narrow screens.";

    // Provider tests use only silence or a fixed phrase synthesized on this PC.
    // The sink counts PCM bytes without routing provider audio to the speakers.
    private sealed class SilentCallDevice(bool fixture = true, byte[]? sample = null, IVoiceAudio? output = null) : IVoiceAudio
    {
        public bool Recording { get; private set; }

        public bool RouteChanged { get; set; }

        public bool InputDropped { get; set; }

        public bool PlaybackOpened { get; private set; }

        public int Played { get; private set; }

        public int Frames { get; private set; }

        public int Received { get; private set; }

        public bool HeardSpeech { get; private set; }

        public int Interrupted { get; private set; }

        public bool Disposed { get; private set; }

        public bool PlaybackFinished { get; private set; }

        public long LastOutput { get; private set; }

        private int sampleStart = 11;
        private byte[]? lastFixtureFrame;

        public bool FrameCleared => lastFixtureFrame == null || lastFixtureFrame.All(value => value == 0);

        public ContinuousCapture? Capture { get; init; }

        public void OpenPlayback()
        {
            Ensure(!Disposed);
            PlaybackOpened = true;
        }

        public void QueueSpeech(byte[] bytes)
        {
            Ensure(!fixture && Recording && !Disposed);
            sample = bytes;
            sampleStart = Frames + 2;
        }

        public void SetMicrophone(bool enabled)
        {
            Ensure(!Disposed);
            Recording = enabled;
        }

        public byte[]? TakeFrame()
        {
            Ensure(!Disposed && Recording);
            if (Capture != null)
            {
                Ensure(FrameCleared);
                lastFixtureFrame = Capture.Take();
                if (lastFixtureFrame != null)
                    Frames++;

                return lastFixtureFrame;
            }

            Frames++;
            var frame = new byte[4800];
            if (fixture)
            {
                // Mark only loopback requests. Production clients must clear
                // the previous frame once its exchange is complete.
                Ensure(FrameCleared);
                frame[^1] = 1;
                lastFixtureFrame = frame;
            }

            int offset = (Frames - sampleStart) * frame.Length;
            if (sample != null && offset >= 0 && offset < sample.Length)
                sample.AsSpan(offset, Math.Min(frame.Length, sample.Length - offset)).CopyTo(frame);

            return frame;
        }

        public void Play(byte[] pcm)
        {
            if (fixture)
                Ensure(pcm.Length == 4800 && pcm.All(value => value == 0));

            output?.Play(pcm);
            Received += pcm.Length;
            LastOutput = Environment.TickCount64;
            HeardSpeech |= pcm.Any(value => value != 0);
            Played++;
        }

        public void Clear() => Interrupted++;

        public Task FinishPlaybackAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Ensure(!Recording && !Disposed);
            PlaybackFinished = true;
            return output?.FinishPlaybackAsync(token) ?? Task.CompletedTask;
        }

        public void Dispose()
        {
            output?.Dispose();
            Recording = false;
            Disposed = true;
        }
    }

    private sealed partial class ToolsFixture
    {
        private readonly List<CodeVoiceMessage> messages = [];
        private int nextSequence;
        private bool creating;

        public int VoiceSequence => Volatile.Read(ref nextSequence);

        public bool Delegated { get; private set; }

        public void InterruptNextStatusRead() => FailStatusRead = true;

        public int Frames { get; private set; }

        public int CallsEnded { get; private set; }

        public int Clips { get; private set; }

        public List<(int Turn, int Part)> ReadParts { get; } = [];

        public bool WithVoice { get; init; }

        public bool FailHistoryOnce { get; set; }

        public bool EndWithAudio { get; set; }

        public bool OutputUnavailable { get; set; }

        public void PrepareVoice()
        {
            var start = DateTimeOffset.UtcNow.AddMinutes(-2);
            var report = new CodeRunActivity("result", start, CompletedStatus,
                [new("progress", "Checking the layout on phones.", start.AddSeconds(4))], start.AddSeconds(46));
            Update = task with
            {
                History =
                [
                    new("How does the calendar look on phones?", "The weekdays overlap on narrow screens.", ReviewModelName)
                        { Activity = report with { Id = "prior" } },
                    new(task.Title, task.Message!, ReviewModelName) { Activity = report }
                ]
            };
        }

        private static byte[] Silence(int bytes = 24000)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write("RIFF"u8);
            writer.Write(bytes + 36);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(24000);
            writer.Write(48000);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(bytes);
            writer.Write(new byte[bytes]);
            return stream.ToArray();
        }

        private object SpeechReply(string endpoint, JsonElement body)
        {
            switch (endpoint)
            {
                case "speech":
                    return new CodeSpeechCatalog(
                        [new(CallProviderName, "a", "Reader", [new("oak", "Oak"), new("ash", "Ash")]),
                         new("Contoso", "a", "Reader Plus", [new("rain", "Rain")]),
                         new("Contoso", "b", "Reader Mini", [new("sea", "Sea")])],
                        [new(CallProviderName, "live", "Realtime", [new("marin", "Marin"), new(CedarVoice, "Cedar")], TextInput: true),
                         new(CallProviderName, "voice", "Voice only", [new(CedarVoice, "Cedar")])],
                        "Calendar team");
                case "read":
                    Ensure(body.GetProperty(SessionIdProperty).GetString() == "demo");
                    ReadParts.Add((body.GetProperty("turn").GetInt32(), body.GetProperty("part").GetInt32()));
                    return new CodeSpeechAudio(Silence(), "audio/wav", 2);
                case "start":
                    Ensure(body.GetProperty("delegate").GetBoolean());
                    creating = body.TryGetProperty("newTask", out var options);
                    if (creating)
                    {
                        Ensure(!body.TryGetProperty(SessionIdProperty, out _));
                        Ensure(options.GetProperty("targetId").GetString() == "managed");
                        Ensure(options.GetProperty("model").GetString() == CompactModel);
                        Ensure(!options.TryGetProperty("permissions", out _));
                    }
                    else
                        Ensure(body.GetProperty(SessionIdProperty).GetString() == "demo");
                    nextSequence = 0;
                    return new { id = "qa-call" };
                case "exchange":
                    return ExchangeAudio(body);
                case "stop":
                    CallsEnded++;
                    return new { closed = true };
                case "history":
                    return SpeechHistory();
                case "replay":
                    Ensure(body.GetProperty(SessionIdProperty).GetString() == "demo");
                    Ensure(body.GetProperty("id").GetString() == "two");
                    Clips++;
                    return new CodeSpeechAudio(Silence(Clips == 1 ? 144000 : 24000), "audio/wav", 1);
                default:
                    throw new InvalidOperationException(endpoint);
            }
        }

        private CodeVoiceExchange ExchangeAudio(JsonElement body)
        {
            Ensure(body.GetProperty("id").GetString() == "qa-call");
            Ensure(body.GetProperty("sequence").GetInt32() == nextSequence++);
            if (body.TryGetProperty("pcm", out var pcm))
            {
                var sample = pcm.GetBytesFromBase64();
                Ensure(sample.Length == 4800 && sample[^1] == 1);
                Frames++;
                if (EndWithAudio)
                {
                    EndWithAudio = false;
                    return new CodeVoiceExchange(false, true, [new("audio", new byte[4800])]);
                }
                if (messages.Count == 0)
                {
                    messages.Add(new("one", "user", VoicePrompt, DateTimeOffset.UtcNow, CallId: "current"));
                    messages.Add(new("two", AssistantSpeaker, VoiceAnswer, DateTimeOffset.UtcNow, true, "current", "speech"));
                    return new CodeVoiceExchange(true, false,
                    [
                        new(TranscriptEvent, Id: "one", Speaker: "user", Text: messages[0].Text),
                        new("audio", new byte[4800]),
                        new(TranscriptEvent, Id: "two", Speaker: AssistantSpeaker, Text: messages[1].Text, Clip: true)
                    ]);
                }
            }
            if (body.TryGetProperty("text", out var text))
            {
                if (creating)
                {
                    Ensure(!Delegated && text.GetString() == "Code task, check the calendar.");
                    Delegated = true;
                    return new CodeVoiceExchange(true, false,
                        [new(TranscriptEvent, Id: "four", Speaker: "user", Text: text.GetString())], "demo");
                }
                messages.Add(new("three", "user", text.GetString()!, DateTimeOffset.UtcNow, CallId: "current"));
                return new CodeVoiceExchange(true, false, [new("interrupted"),
                    new(TranscriptEvent, Id: "three", Speaker: "user", Text: messages[2].Text)]);
            }

            return new CodeVoiceExchange(true, false, []);
        }

        private object SpeechHistory()
        {
            if (FailHistoryOnce)
            {
                FailHistoryOnce = false;
                return new { messages = (string?)null };
            }
            if (CallsEnded < 14)
                return new { messages };

            var earlier = DateTimeOffset.UtcNow.AddHours(-1);
            CodeVoiceMessage[] history =
            [
                new("previous-user", "user",
                    "Run the calendar tests and check the weekly event layout on tablets and desktops.",
                    earlier, CallId: PreviousCallId),
                new("previous-receipt", AssistantSpeaker, "Code · All tests passed.", earlier.AddSeconds(2),
                    CallId: PreviousCallId, Kind: "status"),
                new("previous-update", AssistantSpeaker, "Code · Ready for review.", earlier.AddSeconds(3),
                    CallId: PreviousCallId, Kind: "status"),
                new("previous-reply", AssistantSpeaker, "All tests passed", earlier.AddSeconds(4),
                    true, PreviousCallId, "speech"),
                .. messages
            ];
            return new { messages = history };
        }
    }

    private static async Task AwaitVoiceAsync(Func<bool> condition, string step, int seconds = 8)
    {
        for (int attempt = 0; attempt < seconds * 20; attempt++)
        {
            if (condition())
                return;
            await Task.Delay(50);
        }
        throw new TimeoutException(step);
    }

    private static async Task<byte[]> TestSpeechAsync(
        string phrase = "Please say only these four words. Windows voice test complete.")
    {
        using var speech = new Windows.Media.SpeechSynthesis.SpeechSynthesizer();
        var voice = Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices
            .FirstOrDefault(item => item.DisplayName.Contains("Zira", StringComparison.OrdinalIgnoreCase));
        if (voice != null) speech.Voice = voice;

        using var audio = await speech.SynthesizeTextToStreamAsync(phrase);
        using var source = audio.AsStreamForRead();
        using var wave = new WaveFileReader(source);
        Ensure(wave.WaveFormat.Channels == 1);
        var resampled = new WdlResamplingSampleProvider(wave.ToSampleProvider(), 24000);
        var pcm = new SampleToWaveProvider16(resampled);
        using var stream = new MemoryStream();
        var buffer = new byte[4800];
        int count;
        while ((count = pcm.Read(buffer, 0, buffer.Length)) > 0)
            await stream.WriteAsync(buffer.AsMemory(0, count));
        Ensure(stream.Length is > 0 and < 480000);
        return stream.ToArray();
    }

    // Opt-in loopback QA only. A synthetic session and a memory-only sink keep physical devices out of this check.
    private async Task<string> VerifyProviderCallAsync(string sessionId, string model)
    {
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1260, 900));
        AppWindow.Show(false);
        await catalogLoad!;
        Ensure(hasCatalog && detail?.Id == sessionId);
        var provider = catalog.Calls.Single(item => item.Model == model);
        speech.Call.Provider = speech.Call.Providers.Single(item => item.Id == provider.Provider);
        speech.Call.Model = provider;
        var api = connection!.Speech;
        var prior = (await api.GetHistoryAsync(sessionId)).Select(item => item.Id).ToHashSet();
        var sample = provider.TextInput ? null : await TestSpeechAsync();
        var device = new SilentCallDevice(fixture: false, sample);
        voiceDevice = () => device;
        paneOpen = false;
        LayoutPanes();
        await CaptureAsync("voice-provider-task", ElementTheme.Dark);
        InvokeButton(VoiceButton);
        await AwaitVoiceAsync(() => callPanel?.FindName(StartCallButton) is Button { IsLoaded: true, IsEnabled: true }
            && callPanel.FindName("Consent") is Border { Visibility: Visibility.Visible }, "Inline setup");
        var panel = callPanel!;
        InvokeButton((Button)panel.FindName(StartCallButton));
        try
        {
            await SendProviderInputAsync(panel, device, sample);
            var transcript = (ListView)panel.FindName(TranscriptList);
            bool ReceivedReply() => transcript.Items.OfType<TranscriptLine>().Any(line => !prior.Contains(line.Id) && line.HasClip);
            await AwaitVoiceAsync(() => ReceivedReply() || !panel.Active, "Assistant clip", 35);
            Ensure(panel.Active && ReceivedReply() && device.HeardSpeech && device.Received > 0);
            bool ReceivedInput() => transcript.Items.OfType<TranscriptLine>().Any(line =>
                !prior.Contains(line.Id) && line.Message.Speaker == "user");
            await AwaitVoiceAsync(() => ReceivedInput() || !panel.Active, "User transcript", 15);
            Ensure(ReceivedInput());
            await RenderProofAsync("voice-provider-live", Frame);
        }
        finally
        {
            if (panel.Active)
                InvokeButton(EndCall);
            await AwaitVoiceAsync(() => !panel.Active && !busy, "Hang up");
        }

        Ensure(device.Disposed && !device.Recording && CallStrip.Visibility == Visibility.Collapsed);
        var messages = await api.GetHistoryAsync(sessionId);
        var recorded = messages.Last(item => item.Clip && !prior.Contains(item.Id));
        Ensure(messages.Any(item => item.Speaker == "user" && !prior.Contains(item.Id) && item.CallId == recorded.CallId));
        var replay = await api.ReplayAsync(sessionId, recorded.Id);
        Ensure(replay.MimeType == "audio/wav" && replay.Audio.Length > 44 && replay.Audio.AsSpan(0, 4).SequenceEqual("RIFF"u8));
        await RenderProofAsync("voice-provider-saved", Frame);
        var input = sample == null ? "typed" : "synthetic speech";
        return $", inline {model}, {device.Frames} frames, muted, {input}, {device.Received} PCM bytes received, " +
            $"hang-up, both speaker transcripts, grouped={recorded.CallId != null}, {replay.Audio.Length} WAV replay bytes, synthetic device released";
    }

    private async Task SendProviderInputAsync(VoicePanel panel, SilentCallDevice device, byte[]? sample)
    {
        await AwaitVoiceAsync(() => device.Frames >= 3 || !panel.Active, "Provider ready", 25);
        Ensure(panel.Ready && device.Recording && MuteCall.IsEnabled && EndCall.IsEnabled);
        if (sample == null)
        {
            InvokeButton(MuteCall);
            Ensure(!device.Recording);
            InvokeButton(TypeInCall);
            await AwaitVoiceAsync(() => ((Grid)panel.FindName(CallTextInput)).Visibility == Visibility.Visible, "Input");
            ((TextBox)panel.FindName("Message")).Text = "Say just the words 'Windows voice test complete'.";
            var send = (Button)panel.FindName("Send");
            await AwaitVoiceAsync(() => send.IsEnabled, "Send");
            InvokeButton(send);
        }
        else
        {
            Ensure(TypeInCall.Visibility == Visibility.Collapsed);
            await AwaitVoiceAsync(() => device.Frames > 18 + sample.Length / 4800 || !panel.Active, "Synthetic speech", 24);
            Ensure(panel.Active);
            InvokeButton(MuteCall);
            Ensure(!device.Recording);
        }
    }

    private async Task VerifyInlineActionsAsync(ToolsFixture fixture)
    {
        var original = detail!;
        var start = DateTimeOffset.UtcNow.AddSeconds(-20);
        var activity = new CodeRunActivity("voice-turn", start, "running",
            [new("progress", "Checking the calendar layout on phones.", start.AddSeconds(3))]);
        fixture.Update = original with
        {
            State = "running",
            Attempt = "voice-turn",
            Version = original.Version + 1,
            Review = null,
            Message = null,
            History = [new(original.Title, "", original.Model) { Activity = activity }],
            Question = new("using-voice", "How much space should separate days?", [NarrowSpacing, WideSpacing])
        };
        await ReadStatusAsync(connection!, original);
        Ensure(QuestionCard.Visibility == Visibility.Visible && CallStrip.Visibility == Visibility.Visible);
        AgentAnswer.Text = WideSpacing;
        await AwaitVoiceAsync(() => SendAnswer.IsEnabled, "Question while calling");
        await RenderProofAsync("voice-question", Frame);

        // An approval may retain the pending question or omit it until the decision arrives.
        // Neither snapshot should lose the draft or leave a second send action enabled.
        var waiting = detail!;
        var request = new CodeToolApproval("pause", "Check the mobile layout?", start,
            [new("Run checks", "Check narrow widths.", "npm test -- layout.test.js")]);
        Accept(waiting with { Approval = request });
        Ensure(ApprovalCard.Visibility == Visibility.Visible && QuestionCard.Visibility == Visibility.Collapsed);
        Ensure(!SendAnswer.IsEnabled && !SkipQuestion.IsEnabled && AgentAnswer.Text == WideSpacing);
        Ensure(ViewQuestion.Visibility == Visibility.Visible);
        ApprovalReview.IsExpanded = true;
        await RenderProofAsync("voice-pending-approval", Frame);
        InvokeButton(ViewQuestion);
        await AwaitVoiceAsync(() => QuestionCard.Visibility == Visibility.Visible, "Switch to pending question");
        Ensure(ViewApproval.Visibility == Visibility.Visible && !ApprovalReview.IsExpanded);
        Ensure(ApprovalCard.Visibility == Visibility.Collapsed && !ApproveTools.IsEnabled && !RejectTools.IsEnabled);
        Ensure(SendAnswer.IsEnabled && AgentAnswer.Text == WideSpacing);
        Accept(waiting with { Approval = request });
        Ensure(QuestionCard.Visibility == Visibility.Visible);
        await RenderProofAsync("voice-pending-question", Frame);

        await VerifyCompactCallApprovalAsync(fixture);
        Accept(waiting with { Approval = request, Question = null });
        Ensure(QuestionCard.Visibility == Visibility.Collapsed && AgentAnswer.Text == WideSpacing);
        Accept(waiting);
        Ensure(QuestionCard.Visibility == Visibility.Visible && AgentAnswer.Text == WideSpacing);
        Ensure(SendAnswer.IsEnabled && fixture.Replies == 0);
        InvokeButton(SendAnswer);
        await AwaitVoiceAsync(() => !busy && fixture.Replies == 1 && detail?.Question == null, "Reply while calling");
        fixture.AskPermission("during-call");
        await ReadStatusAsync(connection!, detail!);
        ApprovalReview.IsExpanded = true;
        await AwaitVoiceAsync(() => ApprovalCard.Visibility == Visibility.Visible && RejectTools.IsEnabled, "Review while calling");
        await RenderProofAsync("voice-approval", Frame);
        InvokeButton(RejectTools);
        await AwaitVoiceAsync(() => !busy && fixture.Decisions is ["reject"] && detail?.Approval == null, "Decline while calling");
        Ensure(callPanel?.Active == true && EndCall.IsEnabled);
        await VerifyQuestionGroupAsync(fixture, active: true);
        fixture.Update = original with { Version = detail!.Version + 1 };
        await ReadStatusAsync(connection!, detail);
        FocusVoice();
    }

    private async Task VerifyCompactCallApprovalAsync(ToolsFixture fixture)
    {
        var originalSize = AppWindow.Size;
        var sidebar = Workspace.IsPaneOpen;
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(410 * scale), (int)(640 * scale)));
        await Task.Delay(260);
        Workspace.IsPaneOpen = false;
        LayoutPanes();
        await CaptureAsync("voice-pending-question-compact", ElementTheme.Dark);
        Ensure(QuestionCard.ActualWidth <= Thread.ActualWidth && AgentAnswer.Text == WideSpacing);
        Ensure(Conversation.ActualHeight > 80 && CallStrip.Visibility == Visibility.Visible);
        var voiceBottom = VoiceHost.TransformToVisual(Conversation).TransformPoint(default).Y + VoiceHost.ActualHeight;
        Ensure(voiceBottom <= Conversation.ViewportHeight + 12);
        InvokeButton(ViewApproval);
        await AwaitVoiceAsync(() => ApprovalCard.Visibility == Visibility.Visible, "Return to tool approval");
        Ensure(!ApprovalReview.IsExpanded && fixture.Decisions.Count == 0);
        await RenderProofAsync("voice-pending-approval-compact", Frame);
        Ensure(ApprovalCard.ActualWidth <= Thread.ActualWidth && ViewQuestion.IsEnabled);
        AppWindow.Resize(originalSize);
        await Task.Delay(260);
        Workspace.IsPaneOpen = sidebar;
        Frame.RequestedTheme = ElementTheme.Light;
        LayoutPanes();
    }

    private static void VerifyMicrophoneBuffer()
    {
        var samples = new MicrophoneBuffer();
        var pcm = new byte[MicrophoneBuffer.Capacity + 4800];
        for (int i = 0; i < pcm.Length; i++)
            pcm[i] = (byte)(i % 251);
        for (int offset = 0; offset < 24_000; offset += 4800)
            samples.Append(pcm.AsSpan(offset, 4800));

        Ensure(samples.Take().AsSpan().SequenceEqual(pcm.AsSpan(0, 24_000)));
        Ensure(samples.Take() == null);

        // Two retries can take more than one packet. Catch up in order.
        samples.Append(pcm.AsSpan(0, 23_000));
        samples.Append(pcm.AsSpan(23_000, 5800));
        Ensure(!samples.Overrun);
        Ensure(samples.Take().AsSpan().SequenceEqual(pcm.AsSpan(0, 24_000)));
        Ensure(samples.Take().AsSpan().SequenceEqual(pcm.AsSpan(24_000, 4800)));
        Ensure(samples.Take() == null);

        // Hold the full 18.6 s exchange budget plus callback jitter and keep
        // capturing while the backlog drains. Exercise both sides of the ring.
        int captured = 19 * 48_000;
        int delivered = 0;
        samples.Append(pcm.AsSpan(0, captured));
        while (delivered < captured)
        {
            int length = Math.Min(captured - delivered, 24_000);
            Ensure(!samples.Overrun && samples.Take().AsSpan().SequenceEqual(pcm.AsSpan(delivered, length)));
            delivered += length;
            if (captured < pcm.Length)
            {
                samples.Append(pcm.AsSpan(captured, 4800));
                captured += 4800;
            }
        }

        Ensure(samples.Take() == null);

        // A longer stall keeps only the newest audio, even for one oversized callback.
        for (int offset = 0; offset < pcm.Length; offset += 4800)
            samples.Append(pcm.AsSpan(offset, 4800));

        Ensure(samples.Overrun);
        for (int offset = 4800; offset < pcm.Length; offset += 24_000)
            Ensure(samples.Take().AsSpan().SequenceEqual(pcm.AsSpan(offset, 24_000)));

        Ensure(!samples.Overrun && samples.Take() == null);
        samples.Append(pcm);
        Ensure(samples.Overrun);
        Ensure(samples.Take().AsSpan().SequenceEqual(pcm.AsSpan(4800, 24_000)));
        samples.Clear();
        Ensure(!samples.Overrun && samples.Take() == null);
    }

    internal async Task VerifySpeechAsync(bool simulatedPlayback)
    {
        VerifyMicrophoneBuffer();
        using var fixture = new ToolsFixture { WithVoice = true, WithApprovals = true };
        fixture.PrepareVoice();
        var endpoint = fixture.Start();
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1420, 920));
        AppWindow.Show(false);
        // This offscreen fixture uses synthetic audio. Exercise deactivation explicitly below
        // so desktop focus changes cannot interrupt an unrelated scripted utterance.
        Activated -= OnWindowActivated;
        var devices = new SpeechTestDevices(fixture);
        voiceDevice = devices.Open;
        copyPage = (_, options) => devices.CopiedLocally = !options.IsAllowedInHistory && !options.IsRoamable;
        await GuardedAsync(() => ConnectAsync(endpoint, "fixture"));
        timer.Stop();
        try
        {
            await VerifySpokenAnswersAsync(fixture, devices);
            await VerifySpeechSettingsAsync();
            var samples = Path.Combine(AppContext.BaseDirectory, "voice-memory.csv");
            await File.WriteAllTextAsync(samples, "cycle,managedBytes,privateBytes,handles,activeDevices\n");
            await VerifyLiveCallAsync(fixture, devices);
            await VerifyRepeatedCallsAsync(fixture, devices, samples);
            await VerifyCallOnLeavingTaskAsync(fixture, devices);
            await VerifyVoiceHistoryRecoveryAsync(endpoint);
            await VerifyCallPickerAsync();
            await VerifyVoiceDraftAsync(fixture);
            await VerifyAudioOnlyCallAsync(fixture, devices);
            await VerifyVoiceDelegationAsync(fixture, devices, simulatedPlayback);
            await VerifyVoiceDeviceFailureAsync(fixture, devices);
            if (!simulatedPlayback)
            {
                // Exercise the physical speaker adapter with silence, without creating any input device.
                using var speaker = new WindowsVoiceAudio();
                speaker.Play(new byte[4800]);
                await speaker.FinishPlaybackAsync(CancellationToken.None);
                speaker.Clear();
            }
        }
        finally
        {
            await DisconnectAsync();
        }
    }

    private sealed class SpeechTestDevices(ToolsFixture fixture)
    {
        public SilentCallDevice? Microphone { get; private set; }
        public bool CopiedLocally { get; set; }

        public SilentCallDevice Open()
        {
            if (fixture.OutputUnavailable) throw new InvalidOperationException("No output available");
            Microphone = new SilentCallDevice();
            return Microphone;
        }
    }

    private async Task VerifySpokenAnswersAsync(ToolsFixture fixture, SpeechTestDevices devices)
    {
        await catalogLoad!;
        paneOpen = false;
        LayoutPanes();
        await CaptureAsync("voice-answer", ElementTheme.Dark);
        Ensure(VoiceButton.Visibility == Visibility.Visible && !string.IsNullOrEmpty(SummaryActions.Answer));
        var previous = actionBars.Single(item => item.DataContext is ConversationTurn);
        Ensure(previous.Activity != null && previous.Index == 0 && SummaryActions.Index == 1);
        Ensure(((Button)CurrentRun.FindName("RunMenu")).Visibility == Visibility.Collapsed);
        InvokeButton((Button)SummaryActions.FindName("CopyAnswer"));
        Ensure(devices.CopiedLocally);
        var earlierPlay = (Button)previous.FindName(ListenButton);
        InvokeButton(earlierPlay);
        await AwaitVoiceAsync(() => fixture.ReadParts.Count == 2 && playback.Owner == null, "Read both parts");
        Ensure(fixture.ReadParts.SequenceEqual(new[] { (0, 0), (0, 1) }));
        var listen = (Button)SummaryActions.FindName(ListenButton);
        InvokeButton(listen);
        await AwaitVoiceAsync(() => fixture.ReadParts.Count == 3, "Read selected turn");
        await RenderProofAsync("voice-reading", Frame, popup: true);
        InvokeButton(listen);
        Ensure(playback.Owner == null && fixture.ReadParts[2] == (1, 0));
        await CaptureDialogAsync("voice-inspector", await ChooseInspectAsync(CurrentRun));
    }

    private async Task VerifySpeechSettingsAsync()
    {
        await CaptureDialogAsync("voice-settings", () => InvokeButton(SettingsButton), fill: dialog =>
        {
            var settings = (SpeechSettingsPanel)dialog.Content;
            ComboBox Select(string name) => (ComboBox)settings.FindName(name);
            Ensure(Select("CodingModel").Items.Count == 4);
            Select("CodingModel").SelectedItem = CompactModel;
            Ensure(Select("CallProvider") is { Items.Count: 1, Visibility: Visibility.Visible, ActualHeight: > 0 });
            Ensure(Select("ReadProvider").Items.Count == 2 && Select("ReadModel").Items.Count == 1);
            Select("ReadProvider").SelectedIndex = 1;
            Ensure(Select("ReadModel").Items.Count == 2);
            Ensure(Select("ReadVoice").SelectedItem is CodeVoice { Id: "rain" });
            ((ComboBox)settings.FindName("ThemePicker")).SelectedIndex = 1;
            ((ComboBox)settings.FindName("ReadModel")).SelectedIndex = 1;
            ((ComboBox)settings.FindName("CallVoice")).SelectedIndex = 1;
        });
        await AwaitVoiceAsync(() => speech.Call.Choice?.Voice == CedarVoice, "Save voice settings");
        Ensure(speech.Read.Choice?.Voice == "sea" && Frame.RequestedTheme == ElementTheme.Light);
        Ensure(speech.CodingModel == CompactModel && detail?.Model == ReviewModelName);
        await CaptureDialogAsync("voice-settings", () => InvokeButton(SettingsButton));
    }

    private async Task<VoicePanel> PrepareCallAsync()
    {
        await AwaitVoiceAsync(() => !busy, "Ready for voice");
        InvokeButton(VoiceButton);
        await AwaitVoiceAsync(() => callPanel?.FindName(StartCallButton) is Button { IsLoaded: true, IsEnabled: true }
            && callPanel.FindName("Consent") is Border { Visibility: Visibility.Visible }, "Inline setup");
        return callPanel!;
    }

    private async Task VerifyLiveCallAsync(ToolsFixture fixture, SpeechTestDevices devices)
    {
        var panel = await PrepareCallAsync();
        Button Control(string name) => (Button)panel.FindName(name);
        Ensure(devices.Microphone == null);
        await RenderProofAsync("voice-panel", Frame);
        InvokeButton(Control(StartCallButton));
        await AwaitVoiceAsync(() => devices.Microphone?.Played == 1, "Spoken reply");
        Ensure(((Grid)panel.FindName(CallTextInput)).Visibility == Visibility.Collapsed);
        Ensure(CallStrip.Visibility == Visibility.Visible && MuteCall.IsEnabled && EndCall.IsEnabled);
        Ensure(ComposerViewport.Visibility == Visibility.Visible && Prompt.IsEnabled);
        await RenderProofAsync("voice-live", Frame);
        InvokeButton(VoiceCommands);
        await AwaitVoiceAsync(() => VoiceCommandsFlyout.IsOpen, "Voice help");
        Ensure(VoiceGroupHelp.Visibility == Visibility.Visible);
        // RenderTargetBitmap omits the system popup backdrop when capturing the flyout content.
        var help = (ScrollViewer)VoiceCommandsFlyout.Content;
        help.Background = new SolidColorBrush(help.ActualTheme == ElementTheme.Light
            ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
        await RenderProofAsync("voice-commands", help, popup: true);
        help.ClearValue(Microsoft.UI.Xaml.Controls.Control.BackgroundProperty);
        VoiceCommandsFlyout.Hide();
        await AwaitVoiceAsync(() => !VoiceCommandsFlyout.IsOpen, "Voice commands dismissed");
        var liveActions = Descendants<ReplyActions>(panel).Single(row => row.DataContext is TranscriptLine { HasClip: true });
        Ensure(liveActions.Visibility == Visibility.Visible);
        Ensure(((Button)liveActions.FindName(ListenButton)).Visibility == Visibility.Collapsed);
        Ensure(((Button)liveActions.FindName("Draft")).Visibility == Visibility.Collapsed);
        devices.CopiedLocally = false;
        InvokeButton((Button)liveActions.FindName("CopyAnswer"));
        Ensure(devices.CopiedLocally && liveActions.Answer == VoiceAnswer);
        var microphone = devices.Microphone!;
        microphone.InputDropped = true;
        var gapHint = (TextBlock)panel.FindName("DeviceHint");
        await AwaitVoiceAsync(() => gapHint.Text.Contains("Check the transcript"), "Missing audio warning");
        microphone.InputDropped = false;
        Ensure(gapHint.Visibility == Visibility.Visible && panel.Active && panel.Ready && !panel.AudioPaused);
        await RenderProofAsync("voice-capture-gap", Frame);
        await VerifyAudioRouteAsync(panel, microphone, fixture);
        Ensure(gapHint.Visibility == Visibility.Collapsed);
        var resumed = devices.Microphone;
        Ensure(!ReferenceEquals(microphone, resumed));
        Ensure(resumed is { PlaybackOpened: true, Recording: false });

        InvokeButton(MuteCall);
        await AwaitVoiceAsync(() => resumed is { Recording: true, Frames: > 0 }, "Capture after route change");
        InvokeButton(MuteCall);
        Ensure(resumed is { Recording: false });
        InvokeButton(TypeInCall);
        await AwaitVoiceAsync(() => ((Grid)panel.FindName(CallTextInput)).Visibility == Visibility.Visible, "Type in call");
        ((TextBox)panel.FindName("Message")).Text = "Also check landscape.";
        await AwaitVoiceAsync(() => Control("Send").IsEnabled, "Typed message");
        InvokeButton(Control("Send"));
        await AwaitVoiceAsync(() => resumed?.Interrupted == 1, "Interrupt");
        await RenderProofAsync("voice-typed", Frame);
        InvokeButton(MuteCall);
        Ensure(resumed is { Recording: true });
        await VerifyInlineActionsAsync(fixture);
        InvokeButton(EndCall);
        await AwaitVoiceAsync(() => !panel.Active && !busy && Control(StartCallButton).IsEnabled, "Hang up");
        Ensure(resumed is { Disposed: true } && fixture.CallsEnded == 1);
        Ensure(CallStrip.Visibility == Visibility.Collapsed);
        await VerifySavedCallAsync(panel, fixture, devices);
    }

    private async Task VerifySavedCallAsync(VoicePanel panel, ToolsFixture fixture, SpeechTestDevices devices)
    {
        var disclosure = (Button)panel.FindName("Details");
        Ensure(AutomationProperties.GetName(disclosure) == "Call history");
        Ensure(AutomationProperties.GetItemStatus(disclosure) == "Collapsed");
        await RenderProofAsync("voice-saved-compact", Frame);
        InvokeButton(disclosure);
        await RenderProofAsync("voice-saved", Frame);
        var savedLines = (ListView)panel.FindName(TranscriptList);
        var scroller = Descendants<ScrollViewer>(savedLines).First();
        Ensure(scroller.ScrollableHeight < 1);
        var clipActions = Descendants<ReplyActions>(panel).Single(row => row.DataContext is TranscriptLine { HasClip: true });
        var replay = (Button)clipActions.FindName(ListenButton);
        Ensure(AutomationProperties.GetName(replay) == "Play original recording");
        Ensure(replay.Content is FontIcon { Glyph: "\uE767" });
        Ensure(((Button)clipActions.FindName("Options")).Visibility == Visibility.Collapsed);
        devices.CopiedLocally = false;
        InvokeButton((Button)clipActions.FindName("CopyAnswer"));
        Ensure(devices.CopiedLocally && clipActions.Answer == VoiceAnswer);
        int readCount = fixture.ReadParts.Count;
        InvokeButton(replay);
        await AwaitVoiceAsync(() => fixture.Clips == 1 && ReferenceEquals(playback.Owner, clipActions), "Play recording");
        Ensure(AutomationProperties.GetName(replay) == "Stop original recording");
        Ensure(replay.Content is FontIcon { Glyph: "\uE71A" });
        await RenderProofAsync("voice-playing", Frame);
        InvokeButton(replay);
        Ensure(playback.Owner == null && replay.Content is FontIcon { Glyph: "\uE767" });
        InvokeButton(replay);
        await AwaitVoiceAsync(() => fixture.Clips == 2 && playback.Owner == null, "Replay completed");
        Ensure(fixture.ReadParts.Count == readCount);
        InvokeButton(replay);
        await AwaitVoiceAsync(() => fixture.Clips == 3, "Play before collapse");
        InvokeButton(disclosure);
        await AwaitVoiceAsync(() => playback.Owner == null, "Stop replay on collapse");
    }

    private async Task VerifyRepeatedCallsAsync(ToolsFixture fixture, SpeechTestDevices devices, string samples)
    {
        for (int index = 1; index <= 12; index++)
        {
            int before = fixture.Frames;
            var panel = await PrepareCallAsync();
            InvokeButton((Button)panel.FindName(StartCallButton));
            await AwaitVoiceAsync(() => fixture.Frames > before, "Audio frame");
            InvokeButton(EndCall);
            await AwaitVoiceAsync(() => !panel.Active && !busy && ((Button)panel.FindName(StartCallButton)).IsEnabled, "End repeated call");
            Ensure(devices.Microphone is { Disposed: true });
            if (index % 4 != 0)
                continue;

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var process = Process.GetCurrentProcess();
            await File.AppendAllTextAsync(samples,
                $"{index},{GC.GetTotalMemory(false)},{process.PrivateMemorySize64},{process.HandleCount},0\n");
        }
    }

    private async Task VerifyCallOnLeavingTaskAsync(ToolsFixture fixture, SpeechTestDevices devices)
    {
        // Leaving a live task releases capture immediately. An in-flight final server
        // response must not restore that task into the fresh composer.
        var panel = await PrepareCallAsync();
        InvokeButton((Button)panel.FindName(StartCallButton));
        await AwaitVoiceAsync(() => devices.Microphone is { Recording: true }, "Capture before leaving current task");
        ResetWorkspace();
        Render();
        Ensure(devices.Microphone is { Recording: false, Disposed: true } && callPanel == null);
        await AwaitVoiceAsync(() => fixture.CallsEnded == 14 && !panel.Active, "Release old call");
        Ensure(detail == null && CallStrip.Visibility == Visibility.Collapsed);
        await DisconnectAsync();
        fixture.FailHistoryOnce = true;
    }

    private async Task VerifyVoiceHistoryRecoveryAsync(Uri endpoint)
    {
        await GuardedAsync(() => ConnectAsync(endpoint, "fixture"));
        timer.Stop();
        await catalogLoad!;
        await AwaitVoiceAsync(() => callPanel?.FindName("RetryHistory") is Button { Visibility: Visibility.Visible },
            "Offer retry after invalid history");
        InvokeButton((Button)callPanel!.FindName("RetryHistory"));
        await AwaitVoiceAsync(() => callPanel.FindName(TranscriptList) is ListView { Items.Count: 3 }, "Restored after retry");
        InvokeButton((Button)callPanel.FindName("Details"));
        Ensure(speech.Call.Choice?.Voice == CedarVoice && speech.Read.Choice?.Voice == "sea");
        Ensure(speech.Call.Choice?.Provider == CallProviderName && speech.Read.Choice?.Provider == "Contoso");
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(490 * scale), (int)(655 * scale)));
        await Task.Delay(250);
        Workspace.IsPaneOpen = false;
        paneOpen = false;
        LayoutPanes();
        Prompt.Text = "Keep my draft.";
        await CaptureAsync("voice-narrow", ElementTheme.Dark);
        Frame.RequestedTheme = (ElementTheme)speech.Theme;
        await CaptureDialogAsync("voice-settings-compact", () => InvokeButton(SettingsButton), inspect: async dialog =>
        {
            var settings = (SpeechSettingsPanel)dialog.Content;
            var scroll = (ScrollViewer)settings.FindName("SettingsScroll");
            scroll.ChangeView(null, scroll.ScrollableHeight, null, disableAnimation: true);
            await RenderProofAsync("voice-settings-compact-calls", dialog);
            var selection = (ComboBox)settings.FindName("CallVoice");
            var top = selection.TransformToVisual(dialog).TransformPoint(default).Y;
            Ensure(top >= 0 && top + selection.ActualHeight <= dialog.ActualHeight);
        });
        Frame.RequestedTheme = ElementTheme.Dark;

        var expired = new SpeechSettings(catalog, speech.Selected with { Call = new(CallProviderName, "live", "expired") });
        var expiredPanel = new SpeechSettingsPanel(endpoint.AbsoluteUri, catalog, expired, "On this PC", []);
        var missing = (TextBlock)expiredPanel.FindName("CallUnavailable");
        Ensure(missing.Visibility == Visibility.Visible && missing.Text.Contains("saved voice"));
        ((ComboBox)expiredPanel.FindName("CallVoice")).SelectedIndex = 1;
        Ensure(missing.Visibility == Visibility.Collapsed && expired.Call.Choice?.Voice == CedarVoice);
    }

    private async Task VerifyCallPickerAsync()
    {
        Ensure(callPanel?.FindName("Details") is Button history &&
            AutomationProperties.GetName(history) == "Call history" &&
            AutomationProperties.GetItemStatus(history) == "Collapsed");
        ShowInlineVoice(VoiceHistory, new RoutedEventArgs());
        await RenderProofAsync("voice-history", Frame);
        var savedCalls = (ComboBox)callPanel!.FindName("CallPicker");
        var lines = (ListView)callPanel.FindName(TranscriptList);
        Ensure(savedCalls is { Items.Count: 2, SelectedIndex: 0 });
        Ensure(!Descendants<TextBlock>(savedCalls).Any(block =>
            block.Text == VoicePrompt && block.Visibility == Visibility.Visible));
        savedCalls.IsDropDownOpen = true;
        await AwaitVoiceAsync(() => savedCalls.ContainerFromIndex(0) is ComboBoxItem { IsLoaded: true }, "Browse calls");
        var choice = (ComboBoxItem)savedCalls.ContainerFromIndex(0);
        Ensure(Descendants<TextBlock>(choice).Any(block =>
            block.Text == VoicePrompt && block.Visibility == Visibility.Visible));
        var previousChoice = (ComboBoxItem)savedCalls.ContainerFromIndex(1);
        var title = Descendants<TextBlock>(previousChoice).Single(block => block.Text.StartsWith("Run the calendar tests"));
        var picker = VisualTreeHelper.GetOpenPopupsForXamlRoot(Frame.XamlRoot)
            .Select(popup => popup.Child).OfType<FrameworkElement>()
            .First(root => Descendants<ComboBoxItem>(root).Contains(choice));
        var options = Descendants<FrameworkElement>(picker).Last(element =>
            element.ActualWidth is > 200 and < 600 && element.ActualHeight is > 60 and < 250 &&
            Descendants<ComboBoxItem>(element).Contains(choice));
        await RenderProofAsync("voice-call-picker", options, true);
        await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "voice-preview.txt"),
            $"Preview {title.ActualWidth} x {title.ActualHeight}, visible {title.Visibility}, trimmed {title.IsTextTrimmed}.");
        Ensure(title.Visibility == Visibility.Visible && title.ActualHeight > 20 && !title.IsTextTrimmed);
        savedCalls.IsDropDownOpen = false;
        savedCalls.SelectedIndex = 1;
        await AwaitVoiceAsync(() => lines.Items.Count == 3 && lines.Items[0] is TranscriptLine { Id: "previous-user" }, "Separate older call");
        Ensure(lines.Items.Count == 3);
        Ensure(lines.Items[1] is TranscriptLine { Author: "Task status", Id: "previous-reply", HasClip: true });
        Ensure(lines.Items[2] is TranscriptLine { Author: "Task status", Id: "previous-update", HasClip: false });
        await RenderProofAsync("voice-status", Frame);
        var matched = Descendants<ReplyActions>(callPanel).Single(row => row.DataContext is TranscriptLine { Id: "previous-reply" });
        Ensure(((Button)matched.FindName(ListenButton)).Visibility == Visibility.Visible);
        savedCalls.SelectedIndex = 0;
        await AwaitVoiceAsync(() => lines.Items.Count == 3 && lines.Items[0] is TranscriptLine { Id: "one" }, "Return to saved call");
        await Task.Delay(150);
    }

    private async Task VerifyVoiceDraftAsync(ToolsFixture fixture)
    {
        var rows = Descendants<ReplyActions>(callPanel!).ToArray();
        var first = rows.First(item => item.DataContext is TranscriptLine { Id: "one" });
        Ensure(((Button)first.FindName(ListenButton)).Visibility == Visibility.Collapsed);
        var restored = rows.Single(item => item.DataContext is TranscriptLine { HasClip: true });
        var original = (Button)restored.FindName(ListenButton);
        InvokeButton(original);
        await AwaitVoiceAsync(() => fixture.Clips == 4 && ReferenceEquals(playback.Owner, restored), "Play saved audio after reconnect");
        InvokeButton((Button)first.FindName("Draft"));
        await AwaitVoiceAsync(() => Prompt.Text.Contains(VoicePrompt), "Add voice transcript to draft");
        Ensure(Prompt.Text.Contains("Keep my draft.") && Prompt.Text.Contains(VoicePrompt));
    }

    private async Task VerifyAudioOnlyCallAsync(ToolsFixture fixture, SpeechTestDevices devices)
    {
        speech.Call.Model = speech.Call.Models.Single(model => !model.TextInput);
        var panel = await PrepareCallAsync();
        Ensure(playback.Owner == null);
        InvokeButton((Button)callPanel!.FindName(StartCallButton));
        await AwaitVoiceAsync(() => devices.Microphone is { Recording: true }, "Reconnect");
        Ensure(((Grid)callPanel.FindName(CallTextInput)).Visibility == Visibility.Collapsed);
        Ensure(MuteCall.IsEnabled && EndCall.IsEnabled);
        foreach (var button in new[] { MuteCall, EndCall })
        {
            var origin = button.TransformToVisual(Frame).TransformPoint(new Windows.Foundation.Point());
            Ensure(origin.X >= 0 && origin.X + button.ActualWidth <= Frame.ActualWidth);
        }
        InvokeButton(MuteCall);
        Ensure(devices.Microphone is { Recording: false });
        await VerifyAudioRouteAsync(panel, devices.Microphone!, fixture);
        Ensure(devices.Microphone is { PlaybackOpened: true, Recording: false });

        InvokeButton(MuteCall);
        Ensure(devices.Microphone is { Recording: true });
        await RenderProofAsync("voice-mic-only", Frame);
        SetForeground(false);
        await AwaitVoiceAsync(() => !panel.Active && fixture.CallsEnded == 15, "Deactivate");
        Ensure(devices.Microphone is { Recording: false, Disposed: true });
    }

    private async Task VerifyVoiceDelegationAsync(ToolsFixture fixture, SpeechTestDevices devices, bool simulatedPlayback)
    {
        await AwaitVoiceAsync(() => !busy, "Finish status refresh");
        speech.Call.Model = speech.Call.Models.Single(model => model.TextInput);
        speech.Call.Voice = speech.Call.Voices.Single(item => item.Id == CedarVoice);
        ResetWorkspace();
        Render();
        Ensure(ActiveModel == CompactModel);
        Prompt.Text = UnsentDraft;
        await CaptureAsync("voice-new-task", ElementTheme.Light);
        var panel = await PrepareCallAsync();
        await RenderProofAsync("voice-new-confirm", Frame);
        InvokeButton((Button)callPanel!.FindName(StartCallButton));
        await AwaitVoiceAsync(() => devices.Microphone is { Recording: true }, "New task call");
        InvokeButton(TypeInCall);
        await AwaitVoiceAsync(() => ((Grid)panel.FindName(CallTextInput)).Visibility == Visibility.Visible, "Text for new task");
        ((TextBox)callPanel.FindName("Message")).Text = "Code task, check the calendar.";
        await AwaitVoiceAsync(() => ((Button)callPanel.FindName("Send")).IsEnabled, "New request ready");
        await RenderProofAsync("voice-compact-type", Frame);
        if (simulatedPlayback)
            fixture.InterruptNextStatusRead();
        InvokeButton((Button)callPanel.FindName("Send"));
        await AwaitVoiceAsync(() => callPanel.SessionId == "demo", "Delegated task ID");
        if (simulatedPlayback)
        {
            await AwaitVoiceAsync(() => !busy, "First delegated task read");
            Ensure(!requiresRefresh && detail == null && retryRead.Pending && panel.Active);
            Ensure(Prompt.Text == UnsentDraft && fixture.Delegated);
            await AwaitVoiceAsync(() => retryRead.Due(Environment.TickCount64), "Deferred task read");
            await PollAsync();
        }
        await AwaitVoiceAsync(() => detail?.Id == "demo" && !busy && callPanel.Active, "Open task during call");
        Ensure(Prompt.Text == UnsentDraft && EndCall.IsEnabled && Prompt.IsEnabled);
        await RenderProofAsync("voice-delegating", Frame);
        InvokeButton(EndCall);
        await AwaitVoiceAsync(() => detail?.Id == "demo" && !busy && !panel.Active, "Open created task");
        Ensure(fixture.Delegated && fixture.CallsEnded == 16 && Prompt.Text == UnsentDraft);
        Ensure(Conversation.Visibility == Visibility.Visible && Thread.Visibility == Visibility.Visible);
        await CaptureAsync("voice-delegated", ElementTheme.Light);
    }

    private async Task VerifyVoiceDeviceFailureAsync(ToolsFixture fixture, SpeechTestDevices devices)
    {
        fixture.EndWithAudio = true;
        var panel = await PrepareCallAsync();
        InvokeButton((Button)panel.FindName(StartCallButton));
        await AwaitVoiceAsync(() => !panel.Active && !busy && devices.Microphone?.PlaybackFinished == true, "Drain remote audio");
        Ensure(devices.Microphone is { Disposed: true, Played: 1, Recording: false });
        voiceDevice = () => throw new UnauthorizedAccessException("Synthetic denial");
        panel = await PrepareCallAsync();
        await RenderProofAsync("voice-before-denial", Frame);
        InvokeButton((Button)panel.FindName(StartCallButton));
        await AwaitVoiceAsync(() => !panel.Active && !busy && fixture.CallsEnded == 17, "Denied device closed");
        Ensure(((TextBlock)panel.FindName("Notice")).Text.Contains("microphone"));
        await RenderProofAsync("voice-denied", Frame);
    }

    private async Task VerifyAudioRouteAsync(VoicePanel panel, SilentCallDevice device, ToolsFixture fixture)
    {
        bool muted = panel.Muted;
        int ended = fixture.CallsEnded;
        device.RouteChanged = true;
        await AwaitVoiceAsync(() => panel.AudioPaused && device.Disposed, "Pause on output change");
        Ensure(!device.Recording && panel.Ready && panel.Muted && panel.Active);
        Ensure(ResumeAudioLabel.Visibility == Visibility.Visible && EndCall.IsEnabled);
        Ensure(AutomationProperties.GetName(MuteCall) == "Resume audio with microphone off");
        int frames = fixture.Frames;
        int sequence = fixture.VoiceSequence;
        await RenderProofAsync(muted ? "voice-handoff-muted" : "voice-handoff", Frame);
        Ensure(!CallLabel.IsTextTrimmed);

        // Bluetooth devices can briefly disappear during a profile switch.
        // A failed reopen must leave the user in the same call with no capture.
        fixture.OutputUnavailable = true;
        try
        {
            InvokeButton(MuteCall);
            Ensure(panel.AudioPaused && panel.Muted && panel.Ready);
        }
        finally
        {
            fixture.OutputUnavailable = false;
        }

        await AwaitVoiceAsync(() => fixture.VoiceSequence >= sequence + 5, "Exchange while paused");
        Ensure(fixture.Frames == frames && fixture.CallsEnded == ended);
        InvokeButton(MuteCall);
        Ensure(!panel.AudioPaused && panel.Muted && panel.Ready);
        Ensure(ResumeAudioLabel.Visibility == Visibility.Collapsed && AutomationProperties.GetName(MuteCall) == "Unmute");
    }
}
#endif
