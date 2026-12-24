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
        model.Accept(Session);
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
