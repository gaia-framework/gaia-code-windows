#if GAIA_SMOKE
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    // Dedicated loopback test. Only the disposable, read-only calendar fixture can
    // receive these fixed phrases. The device never opens a microphone or speaker.
    private async Task<string> VerifySpokenGroupAsync(string id)
    {
        const string marker = "For End QA, use the code_workspace askGroup action first.";
        Ensure(detail is { TargetId: "interactive", Question.Items.Length: 3, Approval: null } && detail.Id == id &&
            detail.History?[0].Prompt.StartsWith(marker, StringComparison.Ordinal) == true);
        Ensure(group != null && !group.HasLocalChanges && access?.GroupedQuestions == true);
        await catalogLoad!;
        var provider = catalog.Calls.First(item => item.Model.Contains("openai:gpt-realtime", StringComparison.Ordinal));
        speech.Call.Provider = speech.Call.Providers.Single(item => item.Id == provider.Provider);
        speech.Call.Model = provider;
        var device = new SilentCallDevice(fixture: false);
        voiceDevice = () => device;
        var api = connection!.Speech;
        var prior = (await api.GetHistoryAsync(id)).Select(item => item.Id).ToHashSet();
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1180, 920));
        AppWindow.Show(false);
        paneOpen = false;
        LayoutPanes();
        InvokeButton(VoiceButton);
        await AwaitVoiceAsync(() => callPanel?.FindName(StartCallButton) is Button { IsLoaded: true, IsEnabled: true },
            "Start grouped call");
        var panel = callPanel!;
        var list = (ListView)panel.FindName(TranscriptList);
        var receipt = Path.Combine(AppContext.BaseDirectory, "live-voice-receipts.txt");
        await File.WriteAllTextAsync(receipt, provider.Model + Environment.NewLine);

        Task ExpectAsync(string expected, string? phrase = null) =>
            ExpectGroupSpeechAsync(panel, list, device, receipt, expected, phrase);

        // The general smoke harness disables polling. Use the production timer here
        // so the UI receives voice draft changes through the normal refresh path.
        timer.Start();
        InvokeButton((Button)panel.FindName(StartCallButton));
        try
        {
            var start = group!.Index;
            await ExpectAsync(group.CanSubmit ? "Voice drafts" : $"Question {start + 1} of 3");
            Ensure(panel.Ready && device.Recording && MuteCall.IsEnabled && EndCall.IsEnabled);
            await VerifyGroupSpeechDraftsAsync(start, list, ExpectAsync);
        }
        finally
        {
            timer.Stop();
            if (panel.Active)
                InvokeButton(EndCall);
            await AwaitVoiceAsync(() => !panel.Active && !busy, "Hang up");
        }

        Ensure(device.Disposed && !device.Recording && CallStrip.Visibility == Visibility.Collapsed);
        var messages = await api.GetHistoryAsync(id);
        var transcript = new CallTranscript();
        foreach (var item in messages.Where(item => !prior.Contains(item.Id)))
            transcript.Add(item);

        var recordings = transcript.Lines.Where(line => line is { HasClip: true, FoldedStatus: not null }).ToArray();
        var quoted = recordings.Count(line => line.Text.StartsWith('"') || line.Text.StartsWith('“'));
        await File.AppendAllTextAsync(receipt, $"{recordings.Length} receipts with audio · {quoted} quoted{Environment.NewLine}");
        Ensure(recordings.Length > 0);
        var clip = recordings[^1];
        var replay = await api.ReplayAsync(id, clip.Id);
        Ensure(replay.MimeType == "audio/wav" && replay.Audio.Length > 44 && replay.Audio.AsSpan(0, 4).SequenceEqual("RIFF"u8));
        return $", {provider.Model}, grouped voice drafts, skip, review, explicit submit, " +
            $"{device.Received} PCM bytes, hang-up, {recordings.Length} matching recordings, " +
            $"{replay.Audio.Length} WAV replay bytes, synthetic device released";
    }

    private async Task ExpectGroupSpeechAsync(VoicePanel panel, ListView list, SilentCallDevice device, string receipt,
        string expected, string? phrase)
    {
        var seen = list.Items.OfType<TranscriptLine>().Select(line => line.Id).ToHashSet();
        var previous = device.Received;
        if (phrase != null)
            device.QueueSpeech(await TestSpeechAsync(phrase));

        bool Received() => list.Items.OfType<TranscriptLine>().Any(line => !seen.Contains(line.Id) &&
            line.DisplayText.Contains(expected, StringComparison.OrdinalIgnoreCase));
        await AwaitVoiceAsync(() => !panel.Active || Received() && device.Received > previous &&
            Environment.TickCount64 - device.LastOutput > 800 && !busy, "Spoken " + expected, 35);
        Ensure(panel.Active && Received() && device.HeardSpeech);
        await File.AppendAllTextAsync(receipt, $"{expected} · {device.Received} PCM bytes{Environment.NewLine}");
    }

    private async Task VerifyGroupSpeechDraftsAsync(int start, ListView list, Func<string, string?, Task> expectAsync)
    {
        if (start == 0)
            await expectAsync("Question 2 of 3", "Code answer, local.");
        if (start <= 1)
        {
            await AwaitVoiceAsync(() => group is { Index: 1, Answered: 1 }, "First voice draft");
            await CaptureAsync("live-voice-second", ElementTheme.Dark);
            await expectAsync("Question 3 of 3", "Code skip question.");
        }

        await AwaitVoiceAsync(() => group is { Index: 2, SkippedCount: 1 }, "Spoken skip");
        if (!group!.CanSubmit)
            await expectAsync("Voice drafts", "Code answer, brief.");
        await AwaitVoiceAsync(() => ReviewAnswers.IsEnabled && group?.CanSubmit == true, "Ready to review");
        InvokeButton(ReviewAnswers);
        Ensure(SubmitAnswers.IsEnabled && GroupReview.Items.Count == 3);
        await expectAsync("Voice drafts", "Code review answers.");
        Ensure(detail?.Question != null && group.Answered == 2 && group.SkippedCount == 1);
        await CaptureAsync("live-voice-review", ElementTheme.Light);
        Ensure(LiveCallInView() && LatestSpeechVisible(list));
        await expectAsync("Submitted all 3", "Code submit answers.");
        await AwaitVoiceAsync(() => detail?.Question == null && group == null && !busy, "Voice submission");
        var rows = detail!.History!.SelectMany(turn => turn.Clarifications ?? []).ToArray();
        Ensure(rows.Length == 3 && rows[0].Answer?.Contains("local", StringComparison.OrdinalIgnoreCase) == true &&
            rows[1].Answer == null && rows[2].Answer?.Contains("brief", StringComparison.OrdinalIgnoreCase) == true);
        await CaptureAsync("live-voice-submitted", ElementTheme.Dark);
        Ensure(LiveCallInView() && LatestSpeechVisible(list));
    }
}
#endif
