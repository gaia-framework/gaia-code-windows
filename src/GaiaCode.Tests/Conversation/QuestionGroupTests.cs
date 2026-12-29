using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Conversation;

public sealed class QuestionGroupTests
{
    private static readonly CodePendingQuestion Request = new("calendar", "Display", [])
    {
        Items =
        [
            new("days", "Which days?", ["All", "Weekdays"]),
            new("zone", "Which zone?", ["Local", "UTC"]),
            new("format", "Which format?", [])
        ]
    };

    [Fact]
    public void AVoiceSubmissionMatchesOnlyNewRepliesForTheCompleteGroup()
    {
        var group = QuestionGroup.Open(Request)!;
        var rows = Request.Items!.Select(item => new CodeClarification(item.Text)).ToArray();
        Assert.False(group.MatchesReplies(null, 0));
        Assert.False(group.MatchesReplies(rows[..2], 0));
        Assert.False(group.MatchesReplies(rows, rows.Length));
        Assert.False(group.MatchesReplies(rows.Reverse().ToArray(), 0));
        Assert.True(group.MatchesReplies(rows, 0));
        Assert.True(group.MatchesReplies([new("Earlier question"), .. rows], 1));
    }

    [Fact]
    public void ReviewLetsMeEditADraftWithoutChangingOtherAnswersOrSkips()
    {
        var group = QuestionGroup.Open(Request)!;
        group.Edit("All");
        group.Advance();
        group.ToggleSkip();
        group.Edit("Brief");
        var rows = group.Review();
        Assert.Equal("Which zone?", rows[1].Question);
        Assert.Null(rows[1].Answer);
        group.Move(rows[0].Index - group.Index);
        group.Edit("Weekdays");
        Assert.True(group.CanSubmit);
        Assert.Equal("Weekdays", group.Review()[0].Answer);
        Assert.Null(group.Review()[1].Answer);
        Assert.Equal("Brief", group.Review()[2].Answer);
    }

    [Fact]
    public void ReviewIdentifiesOnlyRepliesThatDifferFromTheVoiceCall()
    {
        var group = QuestionGroup.Open(Request)!;
        group.Edit("Weekdays");
        group.Advance();
        group.Edit("UTC");
        group.Advance();
        group.ToggleSkip();
        var items = Request.Items!;
        Assert.True(group.Merge(Request with
        {
            Items =
            [
                items[0] with { Draft = "All" },
                items[1] with { Draft = "UTC" },
                items[2] with { Draft = "Brief" }
            ]
        }));

        var rows = group.Review();
        Assert.Equal("1. Which days?", rows[0].Title);
        Assert.True(rows[0].VoiceConflict);
        Assert.Equal("Weekdays", rows[0].Answer);
        Assert.False(rows[1].VoiceConflict);
        Assert.True(rows[2].VoiceConflict);
        Assert.Null(rows[2].Answer);
        group.UseVoice();
        Assert.False(group.Review()[2].VoiceConflict);
        Assert.Equal("Brief", group.Review()[2].Answer);
    }

    [Fact]
    public void DismissedItemsRetainTheirDraftUntilTheGroupIsSent()
    {
        var group = QuestionGroup.Open(Request)!;
        Assert.Equal(0, group.Index);
        group.Edit("Weekdays");
        group.Advance();
        group.Edit("Use local");
        group.ToggleSkip();
        Assert.Equal(2, group.Index);
        Assert.False(group.CanSubmit);
        Assert.Throws<InvalidOperationException>(() => group.Collect());
        group.Edit(" 24 hour ");
        Assert.True(group.CanSubmit);
        Assert.Equal(1, group.SkippedCount);
        Assert.Equal(2, group.Answered);
        group.Move(-1);
        Assert.True(group.Skipped);
        Assert.Equal("", group.Text);
        Assert.Equal(new CodeQuestionReply("zone", Skip: true), group.Collect()[1]);
        group.ToggleSkip();
        Assert.Equal("Use local", group.Text);
        Assert.True(group.CanSubmit);
        Assert.Equal("Weekdays", group.Collect()[0].Answer);
        Assert.Equal("24 hour", group.Collect()[2].Answer);
        group.Edit("   ");
        Assert.False(group.CanSubmit);
        group.Move(1);
        group.Advance();
        Assert.Equal(1, group.Index);
    }

    [Fact]
    public void VoiceAdvancesUntilUserNavigatesAndNeverOverwritesTheirDraft()
    {
        var group = QuestionGroup.Open(Request)!;
        var items = Request.Items!;
        var voice = Request with
        {
            Items = [items[0] with { Draft = "All" }, items[1] with { Skipped = true }, items[2]]
        };
        Assert.True(group.Merge(voice));
        Assert.Equal(2, group.Index);
        Assert.False(group.HasLocalChanges);
        group.Edit("My own format");
        var revised = voice with { Items = [.. voice.Items![..2], items[2] with { Draft = "12 hour" }] };
        Assert.True(group.Merge(revised));
        Assert.True(group.CanUseVoice);
        Assert.Equal("My own format", group.Text);
        group.Move(-1);
        Assert.True(group.Skipped);
        Assert.True(group.Merge(revised));
        Assert.Equal(1, group.Index);
        group.Move(1);
        group.UseVoice();
        Assert.Equal("12 hour", group.Text);
        Assert.Equal("12 hour", group.Collect()[2].Answer);
        Assert.False(group.HasLocalChanges);
        group.Edit("");
        Assert.True(group.Merge(revised));
        Assert.Equal("", group.Text);
        Assert.False(group.CanSubmit);
    }

    [Fact]
    public void RestoreOnlyLocalEditsForTheExactSessionGroup()
    {
        var group = QuestionGroup.Open(Request)!;
        group.Edit("All");
        group.Move(1);
        group.Edit("Local");
        group.ToggleSkip();
        var scope = EditorScope.Create("https://test.example/api/v1", new string('b', 64))!;
        var file = scope.Questions("task", "target")!;
        Assert.NotEqual(file.Key, scope.Questions("task-2", "target")!.Key);
        Assert.NotEqual(file.Key, scope.Questions("task", "other")!.Key);
        Assert.NotEqual(file.Key, scope.File("task", "target", "questions")!.Key);
        var snapshot = group.Capture(file, DateTimeOffset.UtcNow);
        var restored = QuestionGroup.Open(Request with
        {
            Items = [.. Request.Items![..2], Request.Items[2] with { Draft = "12 hours" }]
        })!;
        Assert.True(restored.Restore(snapshot));
        Assert.Equal(2, restored.Index);
        Assert.Equal("12 hours", restored.Text);
        Assert.Equal("All", restored.Collect()[0].Answer);
        restored.Move(-1);
        Assert.True(restored.Skipped);
        restored.ToggleSkip();
        Assert.Equal("Local", restored.Text);
        Assert.False(restored.Restore(snapshot));
        Assert.False(QuestionGroup.Open(Request with { Id = "next" })!.Restore(snapshot));
        Assert.False(QuestionGroup.Open(Request with { Items = [Request.Items[0], Request.Items[1]] })!.Restore(snapshot));
    }

    [Fact]
    public void IgnoreOtherQuestionsAndRejectStaleOrInvalidItems()
    {
        var items = Request.Items!;
        var duplicate = Request with { Items = [items[0], items[0]] };
        Assert.Null(QuestionGroup.Open(Request with { Items = null }));
        Assert.Null(QuestionGroup.Open(Request with { Items = [items[0]] }));
        Assert.Null(QuestionGroup.Open(Request with { Items = [items[0], items[1] with { Text = " " }] }));
        Assert.Null(QuestionGroup.Open(duplicate));
        var group = QuestionGroup.Open(Request)!;
        group.Edit("My answer");
        Assert.False(group.Merge(Request with { Id = "replacement" }));
        Assert.False(group.Merge(Request with { Items = [items[1], items[0], items[2]] }));
        Assert.False(group.Merge(Request with { Items = [items[0], items[1] with { Text = "Changed" }, items[2]] }));
        Assert.Equal("My answer", group.Text);
        Assert.False(group.CanSubmit);
    }
}
