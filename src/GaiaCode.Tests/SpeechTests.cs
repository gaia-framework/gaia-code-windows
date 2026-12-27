using Gaia.Sdk.Code;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests;

public sealed class SpeechTests
{
    private static readonly CodeSpeechModel[] Models =
    [
        new("one", "model", "One", [new("spring", "Spring"), new("forest", "Forest")], "forest"),
        new("two", "model", "Two", [new("river", "River")])
    ];

    [Fact]
    public void SelectionStaysScopedToEachServerAccountAndDevice()
    {
        string root = Path.Combine(Path.GetTempPath(), $"gaia-speech-{Guid.NewGuid():N}");
        string endpoint = "https://example.test/api/v1";
        var saved = new SpeechPreferences(2, new("one", "model", "spring"), new("two", "model", "river"));
        var store = new SpeechPreferenceStore(root);
        Assert.False(store.Save(endpoint, "", saved));
        Assert.True(store.Save(endpoint, "account-123", saved));
        var file = Directory.GetFiles(root).Single();
        try
        {
            string json = File.ReadAllText(file);
            Assert.DoesNotContain("account-123", json);
            Assert.DoesNotContain("example.test", json);
            Assert.Equal(saved, store.Load(endpoint + "/", "account-123"));
            Assert.Equal(new SpeechPreferences(), store.Load(endpoint, "other"));
            Assert.Equal(new SpeechPreferences(), store.Load("https://other.test/api/v1", "account-123"));
            File.WriteAllText(file, "incomplete");
            Assert.Equal(new SpeechPreferences(), store.Load(endpoint, "account-123"));
        }
        finally
        {
            File.Delete(file);
            Directory.Delete(root);
        }
    }

    [Fact]
    public void InvalidSavedSelectionsRequireAnExplicitChoiceBeforeSendingAudioOrText()
    {
        var picker = new SpeechPicker(Models, new("deleted", "old", "spring"));
        Assert.Null(picker.Choice);
        picker.Provider = picker.Providers[0];
        Assert.Equal(new CodeSpeechSelection("one", "model", "forest"), picker.Choice);
        picker.Provider = picker.Providers[1];
        Assert.Equal("river", picker.Choice?.Voice);
        picker.Voice = Models[0].Voices[0];
        Assert.Null(picker.Choice);
        Assert.Equal("spring", new SpeechPicker(Models, new("one", "model", "spring")).Choice?.Voice);
        Assert.Null(new SpeechPicker(Models, new("one", "model", "river")).Choice);
        Assert.Null(new SpeechPicker([], null).Choice);
    }

    [Fact]
    public void AppearanceAndCodingChangesKeepUnavailableSpeechChoicesForTheNextConnection()
    {
        var saved = new SpeechPreferences(0, new("one", "model", "forest"), new("two", "model", "river"));
        var settings = new SpeechSettings(new([], [Models[0]]), saved) { Theme = 2, CodingModel = "coder" };
        Assert.Null(settings.Call.Choice);
        Assert.Equal(saved with { Theme = 2, CodingModel = "coder" }, settings.Selected);
        var next = new SpeechSettings(new(Models, Models), settings.Selected);
        Assert.Equal("river", next.Call.Choice?.Voice);
        Assert.Equal("coder", next.CodingModel);
    }

    [Fact]
    public void ProvidersFilterModelsAndResetVoicesWithoutChangingTheOtherPicker()
    {
        CodeSpeechModel other = new("one", "mini", "Mini", [new("leaf", "Leaf")]);
        var catalog = new CodeSpeechCatalog([.. Models, other], [Models[0]]);
        var settings = new SpeechSettings(catalog, new());
        var reader = settings.Read;
        Assert.Equal(["one", "two"], reader.Providers.Select(item => item.Id));
        Assert.Equal(["model", "mini"], reader.Models.Select(item => item.Model));
        Assert.Equal("one", Assert.Single(settings.Call.Providers).Id);
        reader.Model = other;
        Assert.Equal("leaf", reader.Choice?.Voice);
        reader.Provider = reader.Providers[1];
        Assert.Equal("two", Assert.Single(reader.Models).Provider);
        Assert.Equal("river", Assert.Single(reader.Voices).Id);
        Assert.Equal(new CodeSpeechSelection("two", "model", "river"), reader.Choice);
        Assert.Equal("forest", settings.Call.Choice?.Voice);
        Assert.Equal(settings.Selected, new SpeechSettings(catalog, settings.Selected).Selected);

        var expired = new SpeechPicker(Models, new("two", "missing", "spring"));
        Assert.Equal("two", expired.Provider?.Id);
        Assert.Null(expired.Choice);
        expired.Model = Models[0];
        Assert.Null(expired.Choice);
    }

    [Fact]
    public void SavedCallPreviewUsesFirstSpokenQuestionAndKeepsTheWholeTranscript()
    {
        var log = new CallTranscript();
        var when = DateTimeOffset.UtcNow;
        const string prompt = "  Check the calendar.  \r\nInclude the weekends.";
        log.Add(new("status", "assistant", "Loading.", when, CallId: "a", Kind: "status"));
        log.Add(new("first", "user", prompt, when.AddSeconds(1), CallId: "a"));
        log.Add(new("last", "user", "Also test phones.", when.AddSeconds(2), CallId: "a"));
        var saved = Assert.Single(log.SavedCalls());
        Assert.Equal("Check the calendar.", saved.Preview);
        Assert.Equal(prompt, saved.Messages[1].Text);
    }

    [Fact]
    public void NeverFoldMatchingStatusAcrossCallsOrTreatSpokenTextAsAStatus()
    {
        var log = new CallTranscript();
        var when = DateTimeOffset.UtcNow;
        log.Add(new("first", "assistant", "Code · Done.", when, CallId: "a", Kind: "status"));
        log.Add(new("second", "assistant", "Done.", when, true, "b", "speech"));
        log.Add(new("third", "assistant", "Code · Done.", when, true, "b", "speech"));
        var calls = log.SavedCalls();
        Assert.Equal(["b", "a"], calls.Select(c => c.CallId));
        Assert.Equal("Voice assistant", calls[0].Messages[0].Author);
        Assert.Equal("Code · Done.", calls[0].Messages[1].DisplayText);
        Assert.Equal("Task status", Assert.Single(calls[1].Messages).Author);
    }

    [Fact]
    public void CoalescesAdjacentLegacyReceiptsAndKeepsRecordedClipsInEitherOrder()
    {
        var log = new CallTranscript();
        var when = DateTimeOffset.UtcNow;
        var receipt = new CodeVoiceMessage("receipt", "assistant", "Code · Tests passed.", when);
        var clip = new CodeVoiceMessage("reply", "assistant", "Tests passed", when.AddSeconds(1), true);
        log.Add(receipt);
        log.Add(clip);
        log.Add(receipt);
        Assert.Equal(clip, Assert.Single(log.Lines).Message);
        log.Clear();
        log.Add(clip);
        log.Add(receipt);
        Assert.Equal(clip, Assert.Single(log.Lines).Message);
        log.Add(receipt with { Id = "later", At = when.AddMinutes(2) });
        log.Add(clip with { Id = "other", Text = "Not all tests passed.", At = when.AddMinutes(2) });
        // The user's original timestamp places it after the receipt and before the reply.
        log.Add(receipt with { Id = "user", Speaker = "user" });
        Assert.Equal(["receipt", "user", "reply", "later", "other"], log.Lines.Select(row => row.Id));
    }

    [Fact]
    public void DelayedRecordingsAttachToTheExactTaskUpdatesInTheirOriginalOrder()
    {
        var log = new CallTranscript();
        var at = DateTimeOffset.UtcNow;
        log.Add(new("one", "assistant", "Code · Task started.", at, false, "call", "status"));
        log.Add(new("two", "assistant", "Code · Task stopped.", at.AddSeconds(1), false, "call", "status"));
        log.Add(new("stop", "assistant", "Task stopped.", at.AddSeconds(2), true, "call", "speech"));
        var delayed = new CodeVoiceMessage("start", "assistant", "Task started", at.AddSeconds(3), false, "call", "speech");
        log.Add(delayed);
        Assert.False(log.Lines[0].HasClip);
        log.Add(delayed with { Clip = true });

        var saved = Assert.Single(log.SavedCalls());
        Assert.Equal(["start", "stop"], saved.Messages.Select(line => line.Id));
        Assert.Equal(["Task started.", "Task stopped."], saved.Messages.Select(line => line.DisplayText));
        Assert.Equal(at, saved.Messages[0].At);
        Assert.All(saved.Messages, row =>
        {
            Assert.True(row.HasClip);
            Assert.Equal("Task status", row.Author);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NeverMatchAcrossUserMessagesEvenWhenTheirTranscriptsArriveLast(bool userArrivesLast)
    {
        var log = new CallTranscript();
        var at = DateTimeOffset.UtcNow;
        var user = new CodeVoiceMessage("user", "user", "What happened?", at.AddSeconds(1), false, "a");
        log.Add(new("one", "assistant", "Code · Task started.", at, false, "a", "status"));
        if (!userArrivesLast)
            log.Add(user);

        log.Add(new("two", "assistant", "Code · Checks running.", at.AddSeconds(2), false, "a", "status"));
        log.Add(new("reply", "assistant", "Task started.", at.AddSeconds(3), true, "a", "speech"));
        if (userArrivesLast)
        {
            Assert.Equal(2, log.Lines.Count);
            log.Add(user);
        }

        Assert.Equal(["one", "user", "two", "reply"], log.Lines.Select(row => row.Id));
        Assert.Equal("Voice assistant", log.Lines[^1].Author);
        Assert.True(log.Lines[^1].HasClip);
    }

    [Fact]
    public void KeepDifferentPhrasesAndCallsDistinctEvenWithMatchingMessageIds()
    {
        var log = new CallTranscript();
        var at = DateTimeOffset.UtcNow;
        log.Add(new("one", "assistant", "Code · I approve purple piano.", at, false, "a", "status"));
        log.Add(new("two", "assistant", "Code · Checks running.", at, false, "a", "status"));
        log.Add(new("reply", "assistant", "I reject red camera.", at, true, "a", "speech"));
        log.Add(new("one", "assistant", "I approve purple piano.", at, true, "b", "speech"));
        Assert.Equal(4, log.Lines.Count);
        Assert.Equal(2, log.SavedCalls().Length);
        Assert.False(log.Lines[0].HasClip);
        Assert.True(log.Lines[^1].HasClip);
    }

    [Fact]
    public void LateUserTranscriptSortsBySpeechTimeAndPreservesFoldedRecordingIdentity()
    {
        var log = new CallTranscript();
        var when = DateTimeOffset.UtcNow;
        var line = new CodeVoiceMessage("reply", "assistant", "Ready", when.AddSeconds(2), false, "one", "speech");
        log.Add(new("status", "assistant", "Code · Ready.", when.AddSeconds(1), CallId: "one", Kind: "status"));
        log.Add(line);
        log.Add(new("late", "user", "Start the task.", when, CallId: "one"));
        log.Add(new("same", "user", "Use the calendar.", when, CallId: "one"));
        log.Add(line with { Clip = true });
        Assert.Equal(["late", "same", "reply"], log.Lines.Select(entry => entry.Id));
        Assert.Equal("Task status", log.Lines[2].Author);
        Assert.True(log.Lines[2].HasClip);
    }

    [Fact]
    public void ExtendedCallsPreservePriorTurnsWhenRecordingsAndLateSpeechArrive()
    {
        const int turns = 10_000;
        var transcript = new CallTranscript();
        var start = DateTimeOffset.UtcNow;

        for (var index = 0; index < turns; index++)
        {
            var at = start.AddSeconds(index * 10);
            transcript.Add(new($"user-{index}", "user", "Did it pass?", at, CallId: "call"));
            transcript.Add(new($"status-{index}", "assistant", "Passed.", at.AddSeconds(1),
                CallId: "call", Kind: "status"));
            var spoken = new CodeVoiceMessage($"audio-{index}", "assistant", "Passed", at.AddSeconds(3),
                CallId: "call", Kind: "speech");
            transcript.Add(spoken);
            transcript.Add(spoken with { Clip = true });
        }

        Assert.Equal(2 * turns, transcript.Lines.Count);
        var first = transcript.Lines[1];
        Assert.True(first.HasClip);
        Assert.Equal("audio-9999", transcript.Lines[^1].Id);

        // The delayed user turn separates the penultimate status and its audio.
        var late = start.AddSeconds((turns - 2) * 10 + 2);
        transcript.Add(new("interruption", "user", "Anything else?", late, CallId: "call"));
        Assert.Same(first, transcript.Lines[1]);
        Assert.Equal(["status-9998", "interruption", "audio-9998", "user-9999", "audio-9999"],
            transcript.Lines.TakeLast(5).Select(line => line.Id));
        Assert.True(transcript.Lines[^1].HasClip);
    }

    [Fact]
    public void QuotedVoiceReviewKeepsTheRecordingOnOneStatusRow()
    {
        var when = DateTimeOffset.UtcNow;
        var transcript = new CallTranscript();
        const string review = "Voice drafts. 1. Local. 2. Skipped. 3. Brief.";
        transcript.Add(new("notice", "assistant", "Code · " + review, when, CallId: "a", Kind: "status"));
        transcript.Add(new("reply", "assistant", $"\"{review}\"", when, true, "a", "speech"));
        var row = Assert.Single(transcript.Lines);
        Assert.Equal(review, row.DisplayText);
        Assert.Equal("reply", row.Id);
        Assert.True(row.HasClip);
    }

    [Fact]
    public void LineBreaksInSpokenReceiptsKeepTheExactStatusWithTheSpokenClip()
    {
        var when = DateTimeOffset.UtcNow;
        var transcript = new CallTranscript();
        transcript.Add(new("notice", "assistant", "Code · Review ready.\n\nTwo tests passed.", when,
            CallId: "a", Kind: "status"));
        transcript.Add(new("reply", "assistant", "Review ready. Two tests passed", when, true, "a", "speech"));
        var row = Assert.Single(transcript.Lines);
        Assert.Equal("Review ready.\n\nTwo tests passed.", row.DisplayText);
        Assert.Equal("reply", row.Id);
        Assert.Equal("Task status", row.Author);
        Assert.True(row.HasClip);
    }

    [Fact]
    public void PreservesLateRecordingWhenMatchingStatusArrivesBeforeAudio()
    {
        var transcript = new CallTranscript();
        var when = DateTimeOffset.UtcNow;
        var receipt = new CodeVoiceMessage("receipt", "assistant", "Code · All checks passed.", when);
        var spoken = new CodeVoiceMessage("spoken", "assistant", "All checks passed", when.AddSeconds(1));
        transcript.Add(receipt);
        transcript.Add(spoken);
        Assert.False(Assert.Single(transcript.Lines).HasClip);
        transcript.Add(spoken with { Clip = true });
        transcript.Add(spoken);
        transcript.Add(receipt);
        var final = Assert.Single(transcript.Lines);
        Assert.Equal("spoken", final.Id);
        Assert.Equal("Task status", final.Author);
        Assert.Equal("All checks passed.", final.DisplayText);
        Assert.True(final.HasClip);
    }

    [Fact]
    public async Task StoppingOrReplacingAReaderDropsLateAudioWithoutStoppingTheNewPlayback()
    {
        var played = new List<byte>();
        var playback = new ClipPlayback((clip, _) =>
        {
            played.Add(clip.Audio[0]);
            return Task.CompletedTask;
        });
        var late = new TaskCompletionSource<CodeSpeechAudio>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = playback.ToggleAsync(new(), (_, _) => late.Task);
        var second = new object();
        var gate = new TaskCompletionSource<CodeSpeechAudio>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = playback.ToggleAsync(second, (_, _) => gate.Task);
        late.SetResult(new([1], "audio/wav", 1));
        await first;
        Assert.Same(second, playback.Owner);
        Assert.Empty(played);
        gate.SetResult(new([2], "audio/wav", 1));
        await reading;
        Assert.Equal([2], played);
        Assert.Null(playback.Owner);
    }

    [Fact]
    public async Task PlaybackReadsOnlyOnePartAtATimeAndStopsOnAnInconsistentPartCount()
    {
        var parts = new List<int>();
        var playback = new ClipPlayback((_, _) => Task.CompletedTask);
        await Assert.ThrowsAsync<InvalidDataException>(() => playback.ToggleAsync(new(), (part, _) =>
        {
            parts.Add(part);
            return Task.FromResult(new CodeSpeechAudio([1], "audio/wav", part == 0 ? 2 : 3));
        }));
        Assert.Equal([0, 1], parts);
        Assert.Null(playback.Owner);
    }
}
