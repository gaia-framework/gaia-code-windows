using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests;

public sealed class ReasoningChoiceTests
{
    private static readonly CodeCapabilities Access = new(true, 1, true, true, [],
        Model: "QA", Models: ["QA", "small", "simple"], TurnModels: true)
    {
        ReasoningEfforts = new() { ["QA"] = ["medium", "xhigh"], ["small"] = ["low"] }
    };

    private static readonly CodeSession Task = new("a", "Task", "Calendar", "main", "Managed", "QA",
        "review", 3, DateTimeOffset.UnixEpoch) { ReasoningEffort = "medium" };

    [Fact]
    public void NewTaskAndSingleModelServersCanChooseWithoutAModelPicker()
    {
        var access = Access with { Models = ["QA"] };
        Assert.False(access.CanChooseModel(null));
        var choice = new ReasoningChoice();
        choice.Refresh(access, null, "QA");
        Assert.Equal(["Auto", "Medium", "Extra high"], choice.Options.Select(item => item.Label));
        Assert.False(choice.ForRequest(access, "QA").Specified);
        choice.Choose(choice.Options.Last());
        Assert.Equal("xhigh", choice.ForRequest(access, "QA").Level);
        choice.Refresh(null, null, null);
        choice.Refresh(access, null, "QA");
        Assert.Null(choice.Current!.Value);
    }

    [Fact]
    public void DraftFollowsTheModelAcrossRefreshWithoutLeakingIntoOtherTasks()
    {
        var choice = new ReasoningChoice();
        choice.Refresh(Access, Task, "QA");
        Assert.Equal("medium", choice.Current!.Value);
        var high = choice.Options.Last();
        choice.Choose(high);
        choice.Refresh(Access, Task with { Version = 4 }, "QA");
        Assert.Same(high, choice.Current);
        choice.Refresh(Access, Task, "small");
        choice.Choose(high);
        Assert.False(choice.ForRequest(Access, "small").Specified);
        choice.Refresh(Access, Task, "simple");
        Assert.Empty(choice.Options);
        choice.Refresh(Access, Task, "QA");
        Assert.Equal("xhigh", choice.Current!.Value);
        choice.Refresh(Access, Task with { Id = "b" }, "QA");
        Assert.Equal("medium", choice.Current!.Value);
        choice.Choose(choice.Options[0]);
        Assert.Equal(CodeReasoning.Automatic, choice.ForRequest(Access, "QA"));
    }

    [Fact]
    public void RemovedCapabilitiesAndQueuedTurnsHideThePicker()
    {
        var choice = new ReasoningChoice();
        var running = Task with { State = "running", Attempt = "one" };
        choice.Refresh(Access, running, "QA");
        choice.Choose(choice.Options.Last());
        var smaller = Access with { ReasoningEfforts = new() { ["QA"] = ["low"] } };
        choice.Refresh(smaller, running, "QA");
        Assert.Equal(CodeReasoning.Automatic, choice.ForRequest(smaller, "QA"));
        var queued = running with { QueuedPrompt = "Test", QueuedReasoningEffort = "xhigh" };
        choice.Refresh(Access, queued, "QA");
        Assert.Empty(choice.Options);
        Assert.Contains("Extra high", new ConversationViewModel(queued).QueuedLabel);
    }

    [Fact]
    public void SessionInspectionUsesTheHistoricalEffort()
    {
        var now = DateTimeOffset.UtcNow;
        var turn = new CodeTurn("Review", "Done", "QA")
        {
            ReasoningEffort = "xhigh",
            Activity = new("run", now, "completed", [], now)
        };
        var details = RunActivityViewModel.FromTurn(turn)!.Details(now);
        Assert.Contains(new RunDetail("Reasoning effort", "Extra high"), details);
    }

    [Theory]
    [InlineData(0, "0%")]
    [InlineData(1, "<1%")]
    [InlineData(999, ">99%")]
    [InlineData(1000, "100%")]
    public void SmallMeasurementsNeverImplyEmptyOrFull(long used, string label)
    {
        var context = new CodeRunContext(used, 1100, 100, 1000, "measured", DateTimeOffset.UtcNow);
        Assert.Equal(label, ContextUsage.From(context)?.Label);
    }

    [Fact]
    public void InterruptedRenewalBacksOffAndNeverRefreshesExpiredAccess()
    {
        var now = DateTimeOffset.UtcNow;
        var expiry = now.AddMinutes(1);
        var pairing = new PairingRenewal();
        pairing.Schedule(now, expiry, true);
        Assert.True(pairing.TryBegin(now.AddSeconds(30), expiry, true, true));
        pairing.Interrupted(now.AddSeconds(30), expiry);
        Assert.False(pairing.TryBegin(now.AddSeconds(33), expiry, true, true));
        Assert.True(pairing.TryBegin(now.AddSeconds(35), expiry, true, true));
        pairing.Interrupted(now.AddSeconds(35), expiry);
        Assert.False(pairing.TryBegin(now.AddSeconds(42), expiry, true, true));
        Assert.False(pairing.TryBegin(now.AddSeconds(46), expiry, false, true));
        Assert.True(pairing.TryBegin(now.AddSeconds(46), expiry, true, true));
        pairing.Interrupted(now.AddSeconds(46), expiry);
        Assert.False(pairing.TryBegin(expiry, expiry, true, true));
    }
}
