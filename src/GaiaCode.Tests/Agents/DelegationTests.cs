using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Agents;

public sealed class DelegationTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddMinutes(30);

    [Fact]
    public void DelegationDefaultsToOffAndOnlyExposesAdvertisedModes()
    {
        var code = new CodeCapabilities(true, 1, true, true, []);
        Assert.Empty(DelegationMode.Choices(code, null));
        code = code with { DelegationModes = ["team", "unknown", "team"] };
        var offered = DelegationMode.Choices(code, null);
        Assert.Equal(["Off", "Agent team"], offered.Select(mode => mode.Name));
        Assert.Null(offered[0].Id);
        Assert.Empty(DelegationMode.Choices(code with { CanCreate = false }, null));

        var existing = new CodeSession("session", "Task", "Calendar", "main", "Managed", "Code", "review", 1, Now);
        Assert.Empty(DelegationMode.Choices(code, existing));
        var active = existing with { Delegation = "standard" };
        Assert.Equal("Subagents", Assert.Single(DelegationMode.Choices(code, active)).Name);
    }

    [Fact]
    public void EmptyAndUnrecognizedAssignmentsDoNotCreateAnAgentGroup()
    {
        var unknown = new CodeRunAgent("a", "First", "Layout", "Code", "unknown", Now);

        Assert.Null(AgentGroup.From([]));
        Assert.Null(AgentGroup.From([unknown, unknown with { Status = "running", Id = "" }]));
    }

    [Fact]
    public void DisplayUsesLatestAgentStatusAndNeverBorrowsContextFromAnotherAgent()
    {
        var context = new CodeRunContext(20, 150, 50, 100, "estimated", Now);
        var prior = new CodeRunAgent("a", "First", "Layout", "Code", "running", Now.AddMinutes(-1));
        var done = prior with { Status = "completed", UpdatedAt = Now, Summary = "Labels fit.", Context = context };
        var active = prior with { Id = "b", Name = "Second", Context = context with { UsableTokens = 0 } };
        var group = AgentGroup.From([prior, done, active, done, prior with { Id = "" }]);
        Assert.Equal("2 agents · 1 active", group!.Heading);
        Assert.Collection(group.Members, item =>
        {
            Assert.True(item.Active);
            Assert.False(item.HasContext);
            Assert.False(item.HasSummary);
        }, item =>
        {
            Assert.False(item.Active);
            Assert.True(item.HasSummary);
            Assert.Equal("≈20%", item.Usage?.Label);
            Assert.Equal(context, item.Usage?.Snapshot);
        });
    }

    [Fact]
    public void LiveContextDoesNotReorderActiveWorkersAndStopsAreLabeled()
    {
        var first = new CodeRunAgent("a", "Reader", "Check layouts", "Code", "running", Now);
        var second = first with { Id = "b", UpdatedAt = Now.AddMinutes(1) };

        Assert.Equal(["a", "b"], AgentGroup.From([first, second])!.Members.Select(worker => worker.Agent.Id));
        var stopped = first with { Status = "stopped" };
        Assert.Equal("1 agent · Stopped", AgentGroup.From([stopped])!.Heading);
        Assert.Equal("2 agents · 1 active · 1 stopped", AgentGroup.From([stopped, second])!.Heading);
    }

    [Fact]
    public void UpdatingAnAgentRefreshesItsSheetWithoutRebuildingTheTimeline()
    {
        var specialist = new CodeRunAgent("id", "Reader", "Compare layouts", "Code", "queued", Now);
        var run = new CodeRunActivity("parent", Now, "running", [new("progress", "Reviewing", Now)])
        {
            Agents = [specialist]
        };
        var turn = new CodeTurn("Review", "") { Activity = run };
        var current = RunActivityViewModel.FromTurn(turn)!;
        var refreshed = turn with { Activity = run with { Agents = [specialist with { }] } };
        Assert.Same(current, RunActivityViewModel.FromTurn(refreshed, current));

        var changed = turn with { Activity = run with { Agents = [specialist with { Status = "failed" }] } };
        var updated = RunActivityViewModel.FromTurn(changed, current)!;
        Assert.NotSame(current, updated);
        Assert.Same(current.Timeline, updated.Timeline);
        Assert.Equal("Failed", Assert.Single(updated.Agents!.Members).Status);
        Assert.Null(updated.Context);
        Assert.Null(RunActivityViewModel.FromTurn(turn with { Activity = run with { Agents = [] } }, updated)!.Agents);
    }
}
