using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Automation;

public sealed class WorkflowPlanTests
{
    private static readonly CodeCapabilities Access = new(true, 1, true, true,
        [new("pc", "Local", "main", "PC", Local: true), new("remote", "Remote", "main", "Server")],
        ["rerun"], Projects: true, Models: ["one", "two"], TurnModels: true, WorktreeStatus: true);

    [Fact]
    public void WorkflowRequiresApprovedPrerequisitesAndLimitsIndependentSteps()
    {
        var routines = Enumerable.Range(1, 9).Select(i =>
            new CodeRoutine($"r{i}", $"Check {i}", "remote", null, "checks", "", $"revision{i}")).ToArray();
        routines[2] = routines[2] with { RequiresPassing = "r1" };
        var plan = new WorkflowPlan(Access with { Routines = true, Workflows = true }, routines);
        Assert.Throws<InvalidOperationException>(() => plan.Add("r3", []));
        plan.Add("r1", []);
        Assert.False(plan.CanStart);
        plan.Add("r2", []);
        plan.Add("r3", ["r2"]);
        Assert.Equal(new[] { "r1", "r2" }, plan.Steps.Last().After);
        var key = plan.RequestId;
        plan.Undo();
        Assert.NotEqual(key, plan.RequestId);
        Assert.Throws<InvalidOperationException>(() => plan.Add("r3", ["r4"]));
        foreach (int i in Enumerable.Range(3, 6)) plan.Add($"r{i}", []);
        Assert.True(plan.CanStart);
        Assert.Empty(plan.Choices);
        Assert.Throws<InvalidOperationException>(() => plan.Add("r9", []));
    }
}
