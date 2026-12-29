using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Speech;

public sealed class CallTranscriptTests
{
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
}
