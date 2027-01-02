using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Workspace;

public sealed class WorkbenchViewModelTests
{
    private static CodeSession Session => new("id", "Initial request", "Calendar", "develop", "QA",
        "default", "review", 5, DateTimeOffset.UnixEpoch, Message: "Done",
        Review: new("rev", "private diff", false, [new("Calendar tests", "passed", "ok")]),
        Comments: [new("Check this", "rev", "calendar.cs", 3)],
        History: [new("Earlier", "Completed"), new("Latest", "Done")],
        QueuedPrompt: "Continue", QueuedModel: "second");

    [Fact]
    public void OnlyEligibleLocalRetriesCanVerifyWithoutInteractiveAccess()
    {
        var local = new CodeTarget("local", "Calendar", "develop", "Local Agent", Local: true);
        var access = new CodeCapabilities(true, 1, true, true, [local], ["rerun"], WorktreeStatus: true)
            { FailureRecovery = true };
        var model = new WorkbenchViewModel();
        var failed = Session with
        {
            TargetId = local.Id,
            State = "failed",
            Failure = new("attempt", "verification", "incomplete", true, "rev")
        };
        model.Accept(failed);
        Assert.True(model.CanVerifyWorktree(access));
        Assert.False(access.CanEdit(failed));
        Assert.False(model.CanVerifyWorktree(access with { WorktreeStatus = false }));
        Assert.False(model.CanVerifyWorktree(access with { Targets = [local with { Local = false }] }));
        Assert.False(model.CanVerifyWorktree(access with { Targets = [local with { Id = "another" }] }));
        Assert.False(model.CanVerifyWorktree(access with { FailureRecovery = false }));
        Assert.False(model.CanVerifyWorktree(access with { Actions = [] }));
        model.Accept(failed with { AccessMode = "read" });
        Assert.False(model.CanVerifyWorktree(access));
        model.Accept(failed with { Failure = failed.Failure! with { Outcome = "unknown" } });
        Assert.False(model.CanVerifyWorktree(access));

        model.Accept(Session with { TargetId = local.Id });
        Assert.False(model.CanVerifyWorktree(access));
        Assert.True(model.CanVerifyWorktree(access with { Interactive = true, Targets = [local with { Interactive = true }] }));
    }

    [Fact]
    public void AcceptPublishesOneConversationAndKeepsDetailsOutOfNavigation()
    {
        var model = new WorkbenchViewModel();
        var changes = new List<string?>();
        model.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        model.Accept(Session with { DebugEvidence = [new("Before", "rev", "screenshot")] });
        var conversation = model.Conversation;
        Assert.Equal("Earlier", Assert.Single(conversation.History).Prompt);
        Assert.Equal("Latest", conversation.Title);
        Assert.Equal("Done", conversation.Summary);
        Assert.Empty(conversation.TurnSummary);
        Assert.Equal("Continue", conversation.Queued);
        Assert.Equal("Queued follow-up · second", conversation.QueuedLabel);
        Assert.Equal("Calendar tests · passed\nok", conversation.Results);
        Assert.Equal("calendar.cs 3\nCheck this", conversation.Discussion);
        Assert.Single(changes, property => property == nameof(model.Conversation));
        var row = Assert.Single(model.Sessions);
        Assert.Null(row.Message);
        Assert.Null(row.History);
        Assert.Null(row.Comments);
        Assert.Null(row.Review);
        Assert.Null(row.QueuedPrompt);
        Assert.Null(row.DebugEvidence);
        Assert.Single(model.Current!.DebugEvidence!);
    }

    [Fact]
    public void BackgroundReadsOnlyChangeOtherLiveRowsAndKeepPrivateDetailsOutOfNavigation()
    {
        var model = new WorkbenchViewModel();
        var current = Session with { State = "running" };
        var background = current with { Id = "background" };
        var done = Session with { Id = "done" };
        model.ReplaceSessions([current, background, done]);
        model.Accept(current);
        var conversation = model.Conversation;

        Assert.True(model.UpdateBackgroundSessions([
            current with { State = "stopped", Version = 6 },
            background with { State = "review", Version = 6 },
            done with { State = "running", Version = 6 },
            Session with { Id = "removed" }
        ]));

        Assert.Same(current, model.Current);
        Assert.Same(conversation, model.Conversation);
        Assert.Equal(["running", "review", "review"], model.Sessions.Select(session => session.State));
        Assert.Equal([5L, 6L, 5L], model.Sessions.Select(session => session.Version));
        Assert.All(model.Sessions, row =>
        {
            Assert.Null(row.Message);
            Assert.Null(row.History);
            Assert.Null(row.Review);
        });
    }

    [Fact]
    public void DelayedSummaryCannotOverrideNewerStatusOrRefreshAnUnchangedList()
    {
        var model = new WorkbenchViewModel();
        var task = Session with { State = "queued" };
        model.ReplaceSessions([task]);
        var original = model.Sessions;
        Assert.False(model.UpdateBackgroundSessions([task]));
        Assert.False(model.UpdateBackgroundSessions([task with { State = "stopped", Version = 4 }]));
        Assert.Same(original, model.Sessions);

        var running = task with { State = "running", UpdatedAt = task.UpdatedAt.AddSeconds(1) };
        Assert.True(model.UpdateBackgroundSessions([running]));
        Assert.False(model.UpdateBackgroundSessions([task]));
        Assert.Equal("running", Assert.Single(model.Sessions).State);
    }

    [Theory]
    [InlineData("queued", null, "Waiting to start…")]
    [InlineData("running", null, "Working…")]
    [InlineData("stopping", null, "")]
    [InlineData("review", null, "")]
    [InlineData("running", "Checking layout", "")]
    public void PendingActivityOnlyFillsAnEmptyLiveTurn(string state, string? message, string expected)
    {
        var live = Session with { State = state, History = null, Message = message };
        Assert.Equal(expected, new ConversationViewModel(live).PendingActivity);
        Assert.Empty(new ConversationViewModel(live with { History = Session.History }).PendingActivity);
    }

    [Theory]
    [InlineData("Ready for review.")]
    [InlineData("Completed.")]
    [InlineData("READY FOR REVIEW")]
    [InlineData("Workspace checks passed")]
    public void OmitsRedundantReviewStatusAfterAReply(string message)
    {
        var conversation = new ConversationViewModel(Session with { Message = message });
        Assert.Equal("Done", conversation.TurnSummary);
        Assert.Empty(conversation.Summary);
        Assert.Equal("Workspace checks passed", conversation.Checks.Heading);
    }

    [Fact]
    public void KeepsActualRepliesAndDistinctReviewDetails()
    {
        var conversation = new ConversationViewModel(Session with
        {
            Message = "Ready for review",
            History = [new("Status?", "Ready for review")]
        });
        Assert.Equal("Ready for review", conversation.TurnSummary);
        Assert.Empty(conversation.Summary);

        var detail = new ConversationViewModel(Session with { Message = "Ready for review after the migration." });
        Assert.Equal("Ready for review after the migration.", detail.Summary);
    }

    [Fact]
    public void KeepsAnsweredAndSkippedQuestionsWithTheirOriginalTurn()
    {
        var first = Session.History![0] with { Clarifications = [new("Which value?", "42")] };
        var last = Session.History[1] with { Clarifications = [new("Any other changes?")] };
        var model = new WorkbenchViewModel();
        model.Accept(Session with { History = [first, last] });
        Assert.Equal("42", Assert.Single(Assert.Single(model.Conversation.History).Clarifications!).Answer);
        Assert.Null(Assert.Single(model.Conversation.Clarifications).Answer);
        Assert.Null(Assert.Single(model.Sessions).History);
        model.ClearSelection();
        Assert.Empty(model.Conversation.Clarifications);
    }

    [Fact]
    public void SidebarShowsQueueAndKeepsQuestionsProminent()
    {
        var queued = Session with { State = "running" };
        var row = new SessionRow(queued, false, null);
        Assert.StartsWith("Follow-up queued", row.SidebarLabel);
        var question = row with { Session = queued with { Question = new("question", "Use 12 px?", []) } };
        Assert.StartsWith("Question", question.SidebarLabel);
        Assert.Contains("Follow-up queued", question.Details);
        Assert.DoesNotContain("Continue", question.Details);
    }

    [Fact]
    public void VoiceDraftUpdatesKeepTheSidebarAndItsSelectionStable()
    {
        var model = new WorkbenchViewModel();
        static CodeSession WithDraft(string text) => Session with
        {
            State = "running",
            Question = new("q", "Calendar settings", ["Choose a style"])
            {
                Items = [new("a", "Which style?", [], Draft: text), new("b", "Weekends?", [])]
            },
            Checkpoints = ["1", "2"]
        };
        model.Accept(WithDraft("First"));
        var sessions = model.Sessions;
        var row = Assert.Single(sessions);
        Assert.Null(row.Question?.Items);
        Assert.StartsWith("Question", new SessionRow(row, false, null).SidebarLabel);

        model.Accept(WithDraft("Second"));
        Assert.Same(sessions, model.Sessions);
        Assert.Equal("Second", model.Conversation.Question?.Items?[0].Draft);
        model.Accept(WithDraft("Third") with { Question = null });
        Assert.NotSame(sessions, model.Sessions);
        Assert.Null(Assert.Single(model.Sessions).Question);
    }

    [Fact]
    public void RenamingAnotherSessionPreservesTheSelectionAndQuestion()
    {
        var model = new WorkbenchViewModel();
        var waiting = Session with { Question = new("one", "Use local dates?", ["Yes", "No"]) };
        model.Accept(waiting);
        var selected = model.Conversation;
        model.UpdateSummary(Session with { Id = "other", Title = "Release notes" });

        Assert.Same(waiting, model.Current);
        Assert.Same(selected, model.Conversation);
        Assert.Equal("one", selected.Question?.Id);
        Assert.Equal("Release notes", model.Sessions.Single(s => s.Id == "other").Title);
        Assert.StartsWith("Question", new SessionRow(waiting, false, null).SidebarLabel);

        model.Accept(waiting with { Title = "Schedule", Version = 6 });
        Assert.Equal("Latest", model.Conversation.Title);
        Assert.Equal("Schedule", model.Current?.Title);
        Assert.Throws<InvalidDataException>(() => model.UpdateSummary(waiting));
    }

    [Theory]
    [InlineData("compacting", "Compacting context")]
    [InlineData("compacted", "Context automatically compacted")]
    [InlineData("failed", "Context could not be compacted")]
    [InlineData("unknown", "")]
    public void ContextActivityRequiresAnExplicitServerState(string state, string label)
    {
        var selected = new ConversationViewModel(Session with
        {
            Compaction = new(state, DateTimeOffset.UnixEpoch),
            State = "stopping",
            Question = new("one", "Use UTC?", [])
        });
        Assert.Null(selected.Question);
        if (label.Length == 0) Assert.Empty(selected.Compaction);
        else Assert.StartsWith(label, selected.Compaction);
        Assert.Empty(new ConversationViewModel(Session).Compaction);
    }

    [Fact]
    public void MissingResultsOnNewRevisionDoNotRetainThePreviousFailure()
    {
        var model = new WorkbenchViewModel();
        model.Accept(Session with { Review = new("old", "", false, [new("unit", "failed", "old failure")]) });
        Assert.Equal("Workspace checks failed", model.Conversation.Checks.Heading);
        model.Accept(Session with { Version = 6, Review = new("latest", "", false, []) });
        var checks = model.Conversation.Checks;
        Assert.Equal("No test results", checks.Heading);
        Assert.Equal("Revision latest", checks.Detail);
        Assert.Contains("Run checks", checks.Guidance(true, false));
        Assert.DoesNotContain("Run checks", checks.Guidance(false, false));
        Assert.False(checks.HasOutput);
        Assert.Empty(model.Conversation.Results);
        Assert.Equal(CheckOutcome.Missing, new ReviewChecks(null).Outcome);
    }

    [Fact]
    public void MixedResultsPrioritizeFailuresAndKeepUnknownSeparate()
    {
        var checks = new ReviewChecks(new("abc", "", false, [new("unit", "passed", "ok"),
            new("lint", "unknown", ""), new("build", "failed", "compiler error")]));
        Assert.Equal(CheckOutcome.Failed, checks.Outcome);
        Assert.Equal("Revision abc · 1 failed · 1 incomplete · 1 passed", checks.Detail);
        Assert.StartsWith("build · failed\ncompiler error", checks.Output);
        Assert.Contains("lint · incomplete\nNo output was saved.", checks.Output);
        Assert.True(checks.HasOutput);
        Assert.Contains("Rerun checks", checks.Guidance(true, false));
    }

    [Fact]
    public void UnknownIsIncompleteAndPartialDiffDoesNotInventATestFailure()
    {
        var pending = new ReviewChecks(new("abc", "", false, [new("build", "unknown", null)]));
        Assert.Equal("Workspace checks incomplete", pending.Heading);
        Assert.False(pending.HasOutput);
        Assert.Contains("no final result", pending.Guidance(true, false));
        var partial = new ReviewChecks(Session.Review! with { Truncated = true });
        Assert.Equal("Workspace checks passed", partial.Heading);
        Assert.Contains("diff is incomplete", partial.Guidance(true, false));
        Assert.Contains("saved review", partial.Guidance(true, true));
        Assert.DoesNotContain("passed", partial.Guidance(true, true));
    }

    [Fact]
    public void InvalidHistoryCannotReplaceAnOpenTaskOrItsNavigationEntry()
    {
        var model = new WorkbenchViewModel();
        var current = Session;
        model.Accept(current);
        var conversation = model.Conversation;
        var sessions = model.Sessions;
        foreach (var invalid in new[]
        {
            current with { Version = 6, HistoryStart = 5, HistoryTotal = 9 },
            current with { Version = 6, HistoryStart = int.MaxValue },
            current with { Version = 6, History = [null!] },
            current with { Version = 6, HistoryStart = -1, History = Enumerable.Repeat(new CodeTurn("Q", "A"), 41).ToArray() }
        })
        {
            Assert.Throws<InvalidDataException>(() => model.Accept(invalid));
            Assert.Same(current, model.Current);
            Assert.Same(sessions, model.Sessions);
            Assert.Same(conversation, model.Conversation);
        }
    }

    [Fact]
    public void DelayedSessionCannotReplaceNewerDetailOrIndex()
    {
        var model = new WorkbenchViewModel();
        var latest = Session;
        model.Accept(latest);
        var previous = latest with { Version = 4 };
        model.ReplaceSessions([previous]);
        Assert.Throws<InvalidDataException>(() => model.Accept(previous));
        Assert.Same(latest, model.Current);
        model.ReplaceSessions([latest]);
        model.ClearSelection();
        Assert.Throws<InvalidDataException>(() => model.Accept(previous));
        Assert.Null(model.Current);
        Assert.Empty(model.Conversation.Summary);
    }

    [Fact]
    public void DisconnectDropsPrivateReviewAndConversation()
    {
        var model = new WorkbenchViewModel();
        model.Accept(Session);
        model.Review.Replace(Session.Review, "last");
        model.Disconnect();
        Assert.Empty(model.Sessions);
        Assert.Null(model.Current);
        Assert.Null(model.Review.Evidence);
        Assert.Empty(model.Conversation.History);
        Assert.Empty(model.Conversation.Queued);
        Assert.Empty(model.Conversation.Discussion);
        Assert.DoesNotContain("Calendar", model.Conversation.Results);
    }
}
