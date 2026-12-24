using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests;

public sealed class WorkbenchViewModelTests
{
    private static CodeSession Session => new("id", "Initial request", "Calendar", "develop", "QA",
        "default", "review", 5, DateTimeOffset.UnixEpoch, Message: "Done",
        Review: new("rev", "private diff", false, [new("Calendar tests", "passed", "ok")]),
        Comments: [new("Check this", "rev", "calendar.cs", 3)],
        History: [new("Earlier", "Completed"), new("Latest", "Done")],
        QueuedPrompt: "Continue", QueuedModel: "second");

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
        Assert.Equal("Queued · second\nContinue", conversation.Queued);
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
    public void MissingResultsOnNewRevisionDoNotRetainThePreviousFailure()
    {
        var model = new WorkbenchViewModel();
        model.Accept(Session with { Review = new("old", "", false, [new("unit", "failed", "old failure")]) });
        Assert.Equal("Checks failed", model.Conversation.Checks.Heading);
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
        Assert.Equal("Checks incomplete", pending.Heading);
        Assert.False(pending.HasOutput);
        Assert.Contains("no final result", pending.Guidance(true, false));
        var partial = new ReviewChecks(Session.Review! with { Truncated = true });
        Assert.Equal("Checks passed", partial.Heading);
        Assert.Contains("diff is incomplete", partial.Guidance(true, false));
        Assert.Contains("saved review", partial.Guidance(true, true));
        Assert.DoesNotContain("passed", partial.Guidance(true, true));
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
