using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Services;
using System.Collections.ObjectModel;
using System.Net;

namespace GaiaCode.ViewModels;

/// <summary>One call belongs to one selected task. Only the exchange loop consumes live input.</summary>
public sealed partial class VoiceCallViewModel(
    CodeSpeechClient api, string? sessionId, CodeVoiceTask? task, CodeSpeechSelection? selected,
    Func<IVoiceAudio> openAudio, bool textInput = false) : ObservableObject
{
    public bool CanType => textInput && Ready && !Sending;

    public bool RetryHistory { get; private set; }

    public bool HistoryUnavailable { get; private set; }

    public bool HistoryDisabledByServer { get; private set; }

    private readonly CallTranscript transcript = new();
    private IVoiceAudio? audio;
    private long captureGeneration;
    private CancellationTokenSource? call;
    private string? pendingText;
    private int historyVersion;
    private readonly Stack<string?> newerPages = new();
    private string? cursor;
    private string? before;

    public bool CanLoadEarlier => before != null;

    public bool CanLoadLater => newerPages.Count != 0;

    public ObservableCollection<TranscriptLine> Messages => transcript.Lines;

    public SavedCall[] History { get; private set; } = [];

    public event Action? SessionStarted;

    public bool Available => selected != null && (SessionId != null || task != null);

    public string? SessionId { get; private set; } = sessionId;

    [ObservableProperty]
    public partial bool Active { get; private set; }

    [ObservableProperty]
    public partial bool Ready { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = selected == null
        ? "Voice calls are unavailable on this server. You can still review saved messages."
        : "Ready to start";

    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

    [ObservableProperty]
    public partial bool Muted { get; private set; } = true;

    [ObservableProperty]
    public partial string AudioPauseHint { get; private set; } = "";

    public bool AudioPaused => AudioPauseHint.Length > 0;

    [ObservableProperty]
    public partial bool Retrying { get; private set; }

    [ObservableProperty]
    public partial string CaptureHint { get; private set; } = "";

    [ObservableProperty]
    public partial bool Sending { get; private set; }

    private bool MissingArchive(Exception error, int direction) =>
        direction == 0 && selected == null && Messages.Count == 0 &&
        error is GaiaApiException { StatusCode: HttpStatusCode.NotFound } or
            HttpRequestException { StatusCode: HttpStatusCode.NotFound };

    private bool CanLoadPage(int direction) => direction switch
    {
        < 0 => CanLoadEarlier,
        > 0 => CanLoadLater,
        _ => true
    };

    public async Task LoadAsync(CancellationToken token, int direction = 0)
    {
        if (SessionId == null || !CanLoadPage(direction))
            return;

        int version = ++historyVersion;
        try
        {
            var target = direction switch { < 0 => before, > 0 => newerPages.Peek(), _ => null };
            var page = await api.GetHistoryPageAsync(SessionId, target, token);
            if (version != historyVersion || token.IsCancellationRequested || Active)
                return;

            ShowHistory(page, target, direction);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // The caller closed the transcript. Keep the last complete page.
        }
        catch (Exception error) when (MissingArchive(error, direction))
        {
            // A disabled speech service still supplies the signed-in account in its empty catalog.
            // Servers without current call models can retain transcripts, so check the archive first.
            if (version != historyVersion) return;
            HistoryUnavailable = true;
            // This SDK version omits historyEnabled. Only the explicit server-wide response
            // applies to other sessions. An ordinary 404 can belong to just this task.
            HistoryDisabledByServer = error is GaiaApiException { Message: "Code speech is disabled on this server." };
            RetryHistory = false;
        }
        catch (Exception)
        {
            if (version == historyVersion)
                RetryHistory = true;
        }
    }

    private void ShowHistory(CodeVoicePage page, string? target, int direction)
    {
        if (page.Before != null && (page.Before == target || page.Messages.Length == 0))
            throw new InvalidDataException("The call history did not advance.");

        if (direction < 0)
            newerPages.Push(cursor);
        else if (direction > 0)
            newerPages.Pop();
        else
            newerPages.Clear();

        cursor = target;
        before = page.Before;
        RetryHistory = false;
        HistoryUnavailable = false;
        HistoryDisabledByServer = false;
        transcript.Clear();
        foreach (var message in page.Messages)
            transcript.Add(message);
        History = transcript.SavedCalls();
    }

    public void Stop()
    {
        Ready = false;
        if (Active)
            Status = "Ending call…";
        call?.Cancel();
        ReleaseAudio();
    }

    private void ReleaseAudio()
    {
        captureGeneration++;
        var device = audio;
        audio = null;
        try
        {
            device?.Dispose();
        }
        catch (Exception)
        {
            // A device may disappear during release. Still stop the server-side call.
            Notice = DeviceError;
        }
    }

    public bool Submit(string text)
    {
        if (!CanType || string.IsNullOrWhiteSpace(text) || text.Length > 4000)
            return false;

        pendingText = text.Trim();
        Sending = true;
        return true;
    }

    public void ToggleMute()
    {
        if (!Ready)
            return;

        if (AudioPaused)
        {
            ResumeAudio();
            return;
        }

        if (audio == null)
            return;

        if (audio.RouteChanged)
        {
            PauseAudio();
            return;
        }

        try
        {
            captureGeneration++;
            audio.SetMicrophone(Muted);
            Muted = !Muted;
            Status = Muted ? "Microphone off" : "Listening";
        }
        catch (Exception)
        {
            PauseAudio();
        }
    }

    // A headset can disconnect while a task waits for a reply. Preserve the
    // call and its exchange sequence, without opening a different mic or
    // playing a private conversation aloud on the new default speakers.
    private void PauseAudio()
    {
        ReleaseAudio();
        Muted = true;
        CaptureHint = "";
        AudioPauseHint = "Check your audio devices, then resume. Your microphone will stay off.";
        Status = "Audio paused";
    }

    private void ResumeAudio()
    {
        try
        {
            audio = openAudio();
            audio.OpenPlayback();
            if (audio.RouteChanged)
            {
                PauseAudio();
                return;
            }

            Status = "Microphone off";
            AudioPauseHint = "";
        }
        catch (Exception)
        {
            PauseAudio();
            AudioPauseHint = "Audio is still unavailable. Check your Windows sound output and try again.";
        }
    }

    private void PlayAudio(byte[] samples)
    {
        try
        {
            audio?.Play(samples);
        }
        catch (Exception)
        {
            PauseAudio();
        }
    }

    private const string DeviceError = "Check Windows microphone access and your audio device, then start a new call.";

    public async Task RunAsync(CancellationToken owner)
    {
        if (!Available || Active || owner.IsCancellationRequested)
            return;

        ++historyVersion;
        RetryHistory = false;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(owner);
        var token = source.Token;
        call = source;
        History = [];
        transcript.Clear();
        Active = true;
        Status = "Connecting…";
        Notice = "";
        ServerCall? connection = null;
        try
        {
            // Obtain the server ID before activating the microphone. Keep teardown possible if the panel
            // closes while the start request is in flight.
            using var startLimit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var id = SessionId is { } existing
                ? await api.StartTaskCallAsync(existing, selected!, startLimit.Token)
                : await api.StartTaskCallAsync(task!, selected!, startLimit.Token);
            connection = new ServerCall(id);
            token.ThrowIfCancellationRequested();
            audio = openAudio();
            await ExchangeLoopAsync(connection, token);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // Hang-up interrupts the exchange. The finally block still stops the server call.
        }
        catch (Exception error)
        {
            Notice = error switch
            {
                GaiaApiException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized } =>
                    "Access ended. Pair again before starting a call.",
                GaiaApiException { StatusCode: HttpStatusCode.Conflict } =>
                    "The server ended this call. Open the saved transcript before starting another.",
                GaiaApiException or HttpRequestException or OperationCanceledException =>
                    "Voice connection lost. Check the server and start another call.",
                _ => DeviceError
            };
        }
        finally
        {
            Ready = false;
            AudioPauseHint = "";
            CaptureHint = "";
            Muted = true;
            Sending = false;
            pendingText = null;
            ReleaseAudio();
            if (connection is { Closed: false })
                await StopServerCallAsync(connection.Id);

            call = null;
            Active = false;
            Status = "Call ended";
        }
    }

    // Record server closure before rendering events, even if audio playback later fails.
    private sealed class ServerCall(string id)
    {
        public string Id { get; } = id;
        public bool Closed { get; set; }
    }

    private async Task ExchangeLoopAsync(ServerCall connection, CancellationToken token)
    {
        int sequence = 0;
        long hintUntil = 0;
        while (!token.IsCancellationRequested)
        {
            long began = Environment.TickCount64;
            if (audio?.RouteChanged == true)
                PauseAudio();

            string? text = Ready ? pendingText : null;
            byte[]? pcm = CaptureAudio(text, began, ref hintUntil);
            var reply = await TryExchangeAsync(connection.Id, sequence, pcm, text, token);
            token.ThrowIfCancellationRequested();
            if (reply == null)
            {
                Notice = "The microphone changed before the server confirmed receipt. Check the transcript before restarting the call.";
                break;
            }
            sequence++;

            if (!await ApplyReplyAsync(connection, reply, text, token)) break;

            int pace = !Ready || Muted ? 200 : 100;
            int delay = (int)Math.Clamp(pace - (Environment.TickCount64 - began), 0, pace);
            if (delay > 0)
                await Task.Delay(delay, token);
        }
    }

    private async Task<bool> ApplyReplyAsync(ServerCall connection, CodeVoiceExchange reply, string? text,
        CancellationToken token)
    {
        if (audio?.RouteChanged == true)
            PauseAudio();

        if (!AcceptSession(reply.SessionId)) return false;

        if (text != null)
        {
            pendingText = null;
            Sending = false;
        }

        connection.Closed = reply.Closed;
        bool providerFailed = ProcessEvents(reply.Events);

        // A final reply can share a batch with a provider failure. Stop capture
        // immediately, but allow already received speech to finish playing.
        if (connection.Closed || providerFailed)
        {
            await FinishPlaybackAsync(token);
            return false;
        }

        return UpdateReadiness(reply.Ready);
    }

    private async Task StopServerCallAsync(string id)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            await api.StopAsync(id, limit.Token);
        }
        catch (Exception)
        {
            if (Notice.Length == 0)
                Notice = "Microphone off. The server could not confirm that the call ended.";
        }
    }

    private byte[]? CaptureAudio(string? text, long began, ref long hintUntil)
    {
        byte[]? pcm = text == null && Ready && !Muted ? audio?.TakeFrame() : null;
        if (pcm != null && audio is { InputDropped: true })
        {
            CaptureHint = "Some microphone audio was lost. Check the transcript before repeating a request.";
            hintUntil = began + 12_000;
        }
        else if (hintUntil != 0 && began >= hintUntil)
        {
            CaptureHint = "";
            hintUntil = 0;
        }

        return pcm;
    }

    private bool AcceptSession(string? assigned)
    {
        if (assigned == null) return true;
        if (SessionId != null && SessionId != assigned)
        {
            Notice = "The task changed unexpectedly. Reopen the call from its original session.";
            return false;
        }

        if (SessionId == null)
        {
            SessionId = assigned;
            SessionStarted?.Invoke();
        }

        return true;
    }

    private bool ProcessEvents(CodeVoiceEvent[] events)
    {
        bool providerFailed = false;
        foreach (var item in events)
        {
            switch (item.Type)
            {
                case "audio" when item.Pcm is { Length: > 0 } samples:
                    PlayAudio(samples);
                    break;
                case "interrupted":
                    audio?.Clear();
                    break;
                case "transcript" when item is { Id.Length: > 0, Text: not null, Speaker: "user" or "assistant" }:
                    transcript.Add(new(item.Id, item.Speaker, item.Text, item.At ?? DateTimeOffset.Now,
                        item.Clip, item.CallId, item.Kind));
                    break;
                case "error":
                    providerFailed = true;
                    Notice = ProviderNotice(item.Message);
                    break;
            }
        }

        return providerFailed;
    }

    private async Task FinishPlaybackAsync(CancellationToken token)
    {
        Ready = false;
        Muted = true;
        if (audio == null) return;
        audio.SetMicrophone(false);
        Status = "Finishing playback…";
        await audio.FinishPlaybackAsync(token);
    }

    private bool UpdateReadiness(bool ready)
    {
        if (Ready && !ready)
        {
            Notice = "The voice connection was interrupted. Start a new call to reconnect.";
            return false;
        }
        if (!Ready && ready)
        {
            if (audio != null)
            {
                audio.SetMicrophone(true);
                Muted = false;
                Status = "Listening";
            }

            Ready = true;
        }

        return true;
    }

    public static string ProviderNotice(string? message)
    {
        // Keep raw provider diagnostics out of the conversation.
        const string outOfCredit = "The voice provider is out of prepaid credits. Choose another provider in Speech settings.";
        return message == outOfCredit
            ? outOfCredit
            : "The voice provider could not continue this call. Try again or select another model.";
    }

    private async Task<CodeVoiceExchange?> TryExchangeAsync(string id, int sequence, byte[]? pcm, string? text,
        CancellationToken token)
    {
        var generation = captureGeneration;
        try
        {
            // The server retains the last reply by sequence and frame. Retry only this exchange,
            // never start, hang-up or a separate task request. Keep below the 30 s inactivity lease.
            int attempt = 0;
            while (true)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(VoiceExchangeTiming.AttemptTimeout);
                try
                {
                    token.ThrowIfCancellationRequested();
                    // A rapid mute and unmute can restore the same device. Never replay its old
                    // samples. An ambiguous sequence cannot safely be replaced with silence.
                    if (pcm != null && (generation != captureGeneration || Muted || audio?.RouteChanged != false))
                        return null;

                    return await api.ExchangeAsync(id, sequence, pcm, text, limit.Token);
                }
                catch (Exception error) when (attempt < VoiceExchangeTiming.RetryDelays.Count &&
                    !token.IsCancellationRequested && ReadRetry.TemporaryFailure(error))
                {
                    // Keep a single quick retry invisible. Surface longer disruptions.
                    if (attempt > 0 || error is OperationCanceledException)
                        Retrying = true;

                    await Task.Delay(VoiceExchangeTiming.RetryDelays[attempt], token);
                    attempt++;
                }
            }
        }
        finally
        {
            // Keep the microphone frame through a retry, then release its contents
            // on success, cancellation and transport failures alike.
            if (pcm != null) Array.Clear(pcm);
            Retrying = false;
        }
    }
}
