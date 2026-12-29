using Gaia.Sdk.Code;
using GaiaCode.Models;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Conversation;

public sealed class SteeringTests
{
    private static readonly CodeSession Active = new("demo", "Task", "Calendar", "main", "Managed",
        "Review", "running", 1, DateTimeOffset.UtcNow, Attempt: "first", QueuedPrompt: "A later follow-up")
    {
        Steerable = true
    };

    [Fact]
    public void GuidanceRetriesDoNotChangeTheAttemptOrDuplicateAnAcceptedDirection()
    {
        var request = SteeringRequest.Prepare(Active, "  Read only.  ", null);
        Assert.Same(request, SteeringRequest.Prepare(Active with { Version = 4 }, "Read only.", request));
        Assert.NotEqual(request.Key, SteeringRequest.Prepare(Active with { Attempt = "next" }, request.Prompt, request).Key);
        Assert.NotEqual(request.Key, SteeringRequest.Prepare(Active with { Id = "other" }, request.Prompt, request).Key);
        Assert.NotEqual(request.Key, SteeringRequest.Prepare(Active, "Different", request).Key);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SteeringRequest.Prepare(Active, new string('A', 4001), request));

        var receipt = new CodeSteeringNote(request.Key.ToString(), "Read only.", "pending", DateTimeOffset.UtcNow);
        var confirmed = Active with { Steering = [receipt] };
        Assert.True(request.Confirmed(confirmed));
        Assert.False(request.Confirmed(Active));
        Assert.False(request.Confirmed(confirmed with { Id = "other" }));
        Assert.False(request.Confirmed(confirmed with { Steering = [receipt with { Prompt = "other" }] }));
        Assert.True(request.Confirmed(Active with
        {
            Attempt = "second",
            History = [new("Task", "Done") { Steering = [receipt with { Status = "applied" }] }, new("Next", "")]
        }));
    }

    [Fact]
    public void AStatusReadNeedsTheMatchingReceiptEvenIfAnotherRequestHasIdenticalText()
    {
        var request = SteeringRequest.Prepare(Active, "Keep labels.", null);
        var other = new CodeSteeringNote(Guid.NewGuid().ToString(), request.Prompt, "applied", DateTimeOffset.UtcNow);
        var progress = Active with { Version = 2, Steering = [other] };
        Assert.False(request.Confirmed(progress));
        Assert.Same(request, SteeringRequest.Prepare(progress, request.Prompt, request));
        var own = other with { Id = request.Key.ToString(), Status = "pending" };
        Assert.True(request.Confirmed(progress with { Steering = [other, own] }));
        Assert.False(request.Confirmed(progress with { Steering = [other, own with { Prompt = "Other" }] }));
    }

    [Fact]
    public void GuidanceFollowsItsTurnAndDoesNotPopulateTheSidebarOrQueue()
    {
        var model = new WorkbenchViewModel();
        var note = new CodeSteeringNote("a", "Read only", "pending", DateTimeOffset.UtcNow);
        model.Accept(Active with
        {
            History = [new("Task", "") { Steering = [note] }],
            Steering = [note]
        });
        Assert.False(Assert.Single(model.Conversation.Steering).CanReuse);
        Assert.Equal(Active.QueuedPrompt, model.Conversation.Queued);
        Assert.Null(Assert.Single(model.Sessions).Steering);

        var next = Active with
        {
            History = [new("Task", "Done") { Steering = [note] }, new("Next", "")],
            Attempt = "second",
            QueuedPrompt = null
        };
        model.Accept(next);
        Assert.Empty(model.Conversation.Steering);
        Assert.False(Assert.Single(Assert.Single(model.Conversation.History).Steering).CanReuse);

        model.Accept(next with
        {
            History = [new("Task", "Done") { Steering = [note with { Status = "undelivered" }] }, new("Next", "")]
        });
        var archived = Assert.Single(Assert.Single(model.Conversation.History).Steering);
        Assert.True(archived.CanReuse);
        Assert.Equal(note.Prompt, archived.Prompt);
        model.Disconnect();
        Assert.Empty(model.Conversation.History);
    }
}
