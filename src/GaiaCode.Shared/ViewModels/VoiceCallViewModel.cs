using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Services;
using System.Collections.ObjectModel;
using System.Net;

namespace GaiaCode.ViewModels;

public sealed record TranscriptLine(CodeVoiceMessage Message, string? FoldedStatus = null)
{
    public string Id => Message.Id;

    public string Text => Message.Text;

    public string Author => Receipt || FoldedStatus != null ? "Task status" :
        Message.Speaker == "assistant" ? "Voice assistant" : "You";

    private const string LegacyPrefix = "Code · ";

    public bool Receipt => Message.Speaker == "assistant" && (Message.Kind == "status" ||
        Message.Kind == null && Text.StartsWith(LegacyPrefix, StringComparison.Ordinal));

    public string DisplayText => FoldedStatus ?? (Receipt && Text.StartsWith(LegacyPrefix, StringComparison.Ordinal)
        ? Text[LegacyPrefix.Length..] : Text);

    internal DateTimeOffset? FoldedAt { get; init; }

    public DateTimeOffset At => FoldedAt ?? Message.At;

    public string Time => At.ToLocalTime().ToString("t");

    public string Byline => $"{Author} · {Time}";

    public bool HasClip => Message.Clip && Message.Speaker == "assistant";

    private static string SpokenText(string value)
    {
        var text = string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');

        // Realtime models sometimes put quotation marks around the entire status
        // they read. Preserve any quotes inside the message and in the transcript.
        if (text.Length >= 2 && (text[0], text[^1]) is ('"', '"') or ('“', '”'))
            text = text[1..^1].Trim().TrimEnd('.');

        return text;
    }

    public bool MatchesReceipt(TranscriptLine other) =>
        Receipt != other.Receipt && Message.Speaker == other.Message.Speaker && Message.CallId == other.Message.CallId &&
        (Message.At - other.Message.At).Duration() <= TimeSpan.FromSeconds(30) &&
        string.Equals(SpokenText(DisplayText), SpokenText(other.DisplayText), StringComparison.Ordinal);
}

public sealed record SavedCall(string? CallId, TranscriptLine[] Messages)
{
    public string Label => CallId == null ? "Earlier call history" : Messages[0].At.ToLocalTime().ToString("G");

    public string Preview
    {
        get
        {
            var first = Messages.FirstOrDefault(line => line.Message.Speaker == "user") ?? Messages[0];
            var text = first.DisplayText.AsSpan().Trim();
            var end = text.IndexOfAny('\r', '\n');
            return (end < 0 ? text : text[..end]).TrimEnd().ToString();
        }
    }
}

/// <summary>Pair spoken updates with their task status within one user turn of one call.</summary>
public sealed class CallTranscript
{
    private readonly List<CodeVoiceMessage> messages = [];
    private readonly Dictionary<(string? CallId, string Id), int> indices = [];

    public ObservableCollection<TranscriptLine> Lines { get; } = [];

    public SavedCall[] SavedCalls() => Lines.GroupBy(line => line.Message.CallId)
        .Select(group => new SavedCall(group.Key, group.ToArray()))
        .Reverse()
        .OrderByDescending(call => call.Messages[0].At)
        .ToArray();

    public void Clear()
    {
        Lines.Clear();
        messages.Clear();
        indices.Clear();
    }

    public void Add(CodeVoiceMessage message)
    {
        var key = (message.CallId, message.Id);
        if (indices.TryGetValue(key, out int index))
        {
            var current = messages[index];
            if (current == message || current.Clip && !message.Clip)
                return;

            messages[index] = message;
            Reconcile(index);
            return;
        }

        // A provider can finalize the user's transcript after delivering its reply.
        // Keep equal timestamps in arrival order and avoid rebuilding rows for normal appends.
        int position = messages.Count;
        while (position > 0 && messages[position - 1].CallId == message.CallId &&
            messages[position - 1].At > message.At)
            position--;

        if (position == messages.Count)
        {
            indices.Add(key, position);
            messages.Add(message);
            Append(Lines, new(message));
            return;
        }

        messages.Insert(position, message);
        for (int i = position; i < messages.Count; i++)
            indices[(messages[i].CallId, messages[i].Id)] = i;

        Reconcile(position);
    }

    // A late user utterance can split a previously matched pair. Keep the originals
    // and update only changed rows, so unrelated replay controls retain their state.
    private void Reconcile(int changed)
    {
        // A status can never fold across a user turn. Most late events are
        // clips for the current reply, so start after the last unaffected
        // user row instead of replaying hours of earlier conversation.
        int first = 0;
        int offset = Lines.Count;
        while (offset > 0)
        {
            var prior = Lines[offset - 1].Message;
            if (prior.Speaker == "user" && indices.TryGetValue((prior.CallId, prior.Id), out int index) && index < changed)
            {
                first = index + 1;
                break;
            }

            offset--;
        }

        var rows = new List<TranscriptLine>(messages.Count - first);
        for (int i = first; i < messages.Count; i++)
            Append(rows, new(messages[i]));

        for (int i = 0; i < rows.Count; i++)
        {
            if (offset + i >= Lines.Count)
                Lines.Add(rows[i]);
            else if (Lines[offset + i] != rows[i])
                Lines[offset + i] = rows[i];
        }

        while (Lines.Count > offset + rows.Count)
            Lines.RemoveAt(Lines.Count - 1);
    }

    private static void Append(IList<TranscriptLine> rows, TranscriptLine line)
    {
        if (line.Message.Speaker == "assistant")
        {
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                var prior = rows[i];
                if (prior.Message.CallId != line.Message.CallId || prior.Message.Speaker != "assistant" ||
                    line.At - prior.At > TimeSpan.FromSeconds(30))
                    break;

                if (prior.FoldedStatus == null && !(prior.HasClip && line.HasClip) && prior.MatchesReceipt(line))
                {
                    var receipt = line.Receipt ? line : prior;
                    var spoken = line.Receipt ? prior : line;
                    rows[i] = (spoken.HasClip ? spoken : receipt) with
                    {
                        FoldedStatus = receipt.DisplayText,
                        FoldedAt = prior.At
                    };
                    return;
                }

                // Only other status lines can intervene. Legacy entries without a
                // call ID remain eligible for adjacent matching only.
                if (line.Message.CallId == null || !prior.Receipt && prior.FoldedStatus == null)
                    break;
            }
        }

        rows.Add(line);
    }
}

/// <summary>One call belongs to one selected task. Only the exchange loop consumes live input.</summary>
public sealed partial class VoiceCallViewModel(
    CodeSpeechClient api, string? sessionId, CodeVoiceTask? task, CodeSpeechSelection? selected,
    Func<IVoiceAudio> openAudio, bool textInput = false) : ObservableObject
{
    public bool CanType => textInput && Ready && !Sending;

    public bool RetryHistory { get; private set; }

    public bool HistoryUnavailable { get; private set; }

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

    public async Task LoadAsync(CancellationToken token, int direction = 0)
    {
        if (SessionId == null || direction < 0 && !CanLoadEarlier || direction > 0 && !CanLoadLater)
            return;

        int version = ++historyVersion;
        try
        {
            var target = direction < 0 ? before : direction > 0 ? newerPages.Peek() : null;
            var page = await api.GetHistoryPageAsync(SessionId, target, token);
            if (version != historyVersion || token.IsCancellationRequested || Active)
                return;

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
            transcript.Clear();
            foreach (var message in page.Messages)
                transcript.Add(message);
            History = transcript.SavedCalls();
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception error) when (selected == null && direction == 0 && Messages.Count == 0 &&
            error is GaiaApiException { StatusCode: HttpStatusCode.NotFound } or
                HttpRequestException { StatusCode: HttpStatusCode.NotFound })
        {
            // A disabled speech service still supplies the signed-in account in its empty catalog.
            // Servers without current call models can retain transcripts, so check the archive first.
            if (version != historyVersion) return;
            HistoryUnavailable = true;
            RetryHistory = false;
        }
        catch (Exception)
        {
            if (version == historyVersion)
                RetryHistory = true;
        }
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
        string? id = null;
        bool closed = false;
        try
        {
            // Obtain the server ID before activating the microphone. Keep teardown possible if the panel
            // closes while the start request is in flight.
            using var startLimit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            id = SessionId is { } existing
                ? await api.StartTaskCallAsync(existing, selected!, startLimit.Token)
                : await api.StartTaskCallAsync(task!, selected!, startLimit.Token);
            token.ThrowIfCancellationRequested();
            audio = openAudio();
            int sequence = 0;
            long hintUntil = 0;
            while (!token.IsCancellationRequested)
            {
                long began = Environment.TickCount64;
                if (audio?.RouteChanged == true)
                    PauseAudio();

                string? text = Ready ? pendingText : null;
                byte[]? pcm = text == null && Ready && !Muted ? audio?.TakeFrame() : null;
                if (pcm != null && audio?.InputDropped == true)
                {
                    CaptureHint = "Some microphone audio was lost. Check the transcript before repeating a request.";
                    hintUntil = began + 12_000;
                }
                else if (hintUntil != 0 && began >= hintUntil)
                {
                    CaptureHint = "";
                    hintUntil = 0;
                }

                var reply = await ExchangeAsync(id, sequence, pcm, text, token);
                sequence++;
                token.ThrowIfCancellationRequested();

                if (audio?.RouteChanged == true)
                    PauseAudio();

                if (reply.SessionId is { } assigned)
                {
                    if (SessionId != null && SessionId != assigned)
                    {
                        Notice = "The task changed unexpectedly. Reopen the call from its original session.";
                        return;
                    }

                    if (SessionId == null)
                    {
                        SessionId = assigned;
                        SessionStarted?.Invoke();
                    }
                }

                if (text != null)
                {
                    pendingText = null;
                    Sending = false;
                }

                closed = reply.Closed;
                bool providerFailed = false;
                foreach (var item in reply.Events)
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

                // A final reply can share a batch with a provider failure. Stop capture
                // immediately, but allow already received speech to finish playing.
                if (closed || providerFailed)
                {
                    Ready = false;
                    Muted = true;
                    if (audio != null)
                    {
                        audio.SetMicrophone(false);
                        Status = "Finishing playback…";
                        await audio.FinishPlaybackAsync(token);
                    }

                    break;
                }

                if (Ready && !reply.Ready)
                {
                    Notice = "The voice connection was interrupted. Start a new call to reconnect.";
                    break;
                }
                if (!Ready && reply.Ready)
                {
                    if (audio != null)
                    {
                        audio.SetMicrophone(true);
                        Muted = false;
                        Status = "Listening";
                    }

                    Ready = true;
                }

                int pace = !Ready || Muted ? 200 : 100;
                int delay = (int)Math.Clamp(pace - (Environment.TickCount64 - began), 0, pace);
                if (delay > 0)
                    await Task.Delay(delay, token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Notice = error switch
            {
                CaptureInterruptedException =>
                    "The microphone changed before the server confirmed receipt. Check the transcript before restarting the call.",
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
            if (id != null && !closed)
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

            call = null;
            Active = false;
            Status = "Call ended";
        }
    }

    private sealed class CaptureInterruptedException : Exception { }

    public static string ProviderNotice(string? message)
    {
        // Keep raw provider diagnostics out of the conversation.
        const string outOfCredit = "The voice provider is out of prepaid credits. Choose another provider in Speech settings.";
        return message == outOfCredit
            ? outOfCredit
            : "The voice provider could not continue this call. Try again or select another model.";
    }

    private static bool Recoverable(Exception error)
    {
        static bool Temporary(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout or
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

        return error switch
        {
            GaiaApiException apiError => apiError.Retryable != false && apiError.Uncertain != true &&
                Temporary(apiError.StatusCode),
            HttpIOException io => io.HttpRequestError is HttpRequestError.ResponseEnded or HttpRequestError.ConnectionError,
            HttpRequestException transport => transport.StatusCode == null || Temporary(transport.StatusCode.Value),
            OperationCanceledException => true,
            _ => false
        };
    }

    private async Task<CodeVoiceExchange> ExchangeAsync(string id, int sequence, byte[]? pcm, string? text,
        CancellationToken token)
    {
        var generation = captureGeneration;
        try
        {
            // The server retains the last reply by sequence and frame. Retry only this exchange,
            // never start, hang-up or a separate task request. Keep below the 30 s inactivity lease.
            for (int attempt = 0; ; attempt++)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(VoiceExchangeTiming.AttemptTimeout);
                try
                {
                    token.ThrowIfCancellationRequested();
                    // A rapid mute and unmute can restore the same device. Never replay its old
                    // samples. An ambiguous sequence cannot safely be replaced with silence.
                    if (pcm != null && (generation != captureGeneration || Muted || audio?.RouteChanged != false))
                        throw new CaptureInterruptedException();

                    return await api.ExchangeAsync(id, sequence, pcm, text, limit.Token);
                }
                catch (Exception error) when (attempt < VoiceExchangeTiming.RetryDelays.Count &&
                    !token.IsCancellationRequested && Recoverable(error))
                {
                    // Keep a single quick retry invisible. Surface longer disruptions.
                    if (attempt > 0 || error is OperationCanceledException)
                        Retrying = true;

                    await Task.Delay(VoiceExchangeTiming.RetryDelays[attempt], token);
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
