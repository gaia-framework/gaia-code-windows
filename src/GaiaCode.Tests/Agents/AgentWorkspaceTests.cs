using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Agents;

public sealed class AgentWorkspaceTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch.AddDays(1);
    private static readonly Specialist Member = new(new("worker", "Layout", "Review mobile", "Code", "running", At));

    [Fact]
    public void PermissionRequiresAnAdvertisedModeAndSeparateLocalConsent()
    {
        var target = new CodeTarget("a", "A", "main", "Managed");
        var access = new CodeCapabilities(true, 1, true, true, [target])
        {
            AgentEdits = true,
            DelegationModes = ["team"]
        };
        Assert.True(DelegationMode.CanEdit(access, target, "team"));
        var local = target with { Local = true };
        Assert.False(DelegationMode.CanEdit(access, local, "team"));
        Assert.True(DelegationMode.CanEdit(access with { LocalAgentEdits = true }, local, "team"));
        Assert.False(DelegationMode.CanEdit(access with { LocalAgentEdits = true, AgentEdits = false }, local, "team"));
        Assert.False(DelegationMode.CanEdit(access with { LocalAgentEdits = true }, local, "standard"));
        Assert.False(DelegationMode.CanEdit(access with { AgentEdits = false }, target, "team"));
        Assert.False(DelegationMode.CanEdit(access, target, null));
        Assert.False(DelegationMode.CanEdit(access, target, "standard"));
        Assert.False(DelegationMode.CanEdit(access, null, "team"));
    }

    [Theory]
    [InlineData(true, false, false, "shared")]
    [InlineData(true, true, true, "shared")]
    [InlineData(false, false, false, null)]
    [InlineData(false, true, true, null)]
    public void WorkspaceDefaultsDependOnServerCapabilities(bool shared, bool local, bool localEdits, string? expected)
    {
        var target = new CodeTarget("a", "A", "main", "Managed") { Local = local };
        var access = new CodeCapabilities(true, 1, true, true, [target])
        {
            AgentEdits = true,
            LocalAgentEdits = localEdits,
            SharedAgentEdits = shared,
            DelegationModes = ["standard"]
        };
        var choices = AgentWorkspaceChoice.Choices(access, target, "standard");
        Assert.Equal(expected, choices.First().Id);
        Assert.Contains(choices, item => item.Id == null);
        Assert.Contains(choices, item => item.Id == "isolated");
        Assert.Empty(AgentWorkspaceChoice.Choices(access, target, null));
        Assert.Empty(AgentWorkspaceChoice.Choices(access with { AgentEdits = false }, target, "standard"));
        Assert.Empty(AgentWorkspaceChoice.Choices(access with { LocalAgentEdits = false },
            target with { Local = true }, "standard"));
    }

    [Fact]
    public void OverviewSummarizesOnlyFilesThatCanBeInspected()
    {
        var agent = Member.Agent with
        {
            Team = "Calendar",
            Changes = [new("src/a.js", 12, 3), new("src/b.js", 9, 1), new(" ", 18, 13), new("bad", -1, 2)]
        };
        var detail = new Specialist(agent);
        Assert.Equal("Calendar · Code · 2 files +21 −4", detail.AgentMetadata);
        Assert.Contains(detail.AgentMetadata, detail.AccessibleName);
        Assert.Equal("Code", Member.AgentMetadata);
    }

    [Fact]
    public void SharedWorkspacesDoNotOfferDraftImports()
    {
        var agent = new Specialist(Member.Agent with { Workspace = "shared", Integration = "applied" });
        Assert.Equal("Shared workspace", agent.Workspace);
        Assert.DoesNotContain("import", agent.WorkspaceDescription);
    }

    [Theory]
    [InlineData("pending", "Awaiting import")]
    [InlineData("conflict", "Import conflict")]
    [InlineData("applied", "Imported by the lead")]
    [InlineData("discarded", "Changes discarded")]
    public void WorkspaceStateAndFileCountsAreSeparateFromRunStatus(string outcome, string expected)
    {
        var agent = Member.Agent with
        {
            Workspace = "isolated",
            Integration = outcome,
            Changes = [new("src/main.js", 3, 1)]
        };
        var detail = new Specialist(agent);
        Assert.Equal(expected, detail.Workspace);
        Assert.Equal("Running", detail.Status);
        Assert.Equal("+3", Assert.Single(detail.Files).Added);
        Assert.True(AgentGroup.SameAgent(agent, agent with { Changes = [new("src/main.js", 3, 1)] }));
        Assert.False(AgentGroup.SameAgent(agent, agent with { Changes = [new("src/main.js", 4, 1)] }));
    }
}
