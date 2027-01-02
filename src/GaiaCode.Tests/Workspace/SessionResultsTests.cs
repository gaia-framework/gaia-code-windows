using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Workspace;

public sealed class SessionResultsTests
{
    private static readonly CodeSession Blocked = new("blocked", "Task", "Calendar", "main", "host", "model",
        "blocked", 5, DateTimeOffset.UnixEpoch);
    private static readonly CodeSession Running = Blocked with { Id = "running", State = "running" };
    private static readonly CodeSession Ready = Blocked with { Id = "ready", State = "review" };

    [Fact]
    public void ArchiveRestoreAndReloadRecomputeEveryCountInTheSameScope()
    {
        var navigator = new Navigator();
        CodeSession[] tasks = [Blocked, Running, Ready];
        void Check(int current, int attention, int active, int review, int archived)
        {
            var results = navigator.Results(tasks, "", null, archive: true);
            Assert.Equal((current, attention, active, review, archived),
                (results.Current.Length, results.Attention.Length, results.Active.Length,
                    results.Review.Length, results.Archived.Length));
        }

        Check(3, 1, 1, 1, 0);
        CodeProjects snapshot = new([new("p", "Team", false)], [new("blocked", true, "p", 5)], 1);
        navigator.Load(snapshot);
        Check(2, 0, 1, 1, 1);
        Assert.Empty(navigator.Results(tasks, "", "", true).Current);
        Assert.Equal(Blocked, Assert.Single(navigator.Results(tasks, "TEAM", "p", true).Archived).Session);
        Assert.Empty(navigator.Results(tasks, "#ready", null, true).Archived);
        navigator = new Navigator();
        navigator.Load(snapshot);
        Check(2, 0, 1, 1, 1);
        navigator.Load(new([], [], 2));
        Check(3, 1, 1, 1, 0);
        navigator.Load(new([], [new("ready", false, null, 5)], 3));
        Check(2, 1, 1, 0, 1);
        navigator.Load(new([], [], 4));
        Check(3, 1, 1, 1, 0);
    }

    [Fact]
    public void LatestVersionWinsBeforeSearchingAndActiveWorkIsNeverArchived()
    {
        var navigator = new Navigator();
        navigator.Load(new([], [new("blocked", false, null, 5), new("running", false, null, 5)], 1));
        CodeSession[] tasks = [Blocked, Running, Blocked with { Version = 6, Title = "Updated" }, Blocked];
        var results = navigator.Results(tasks, "", null, true);
        Assert.Equal(2, results.Current.Length);
        Assert.Empty(results.Archived);
        Assert.Equal(6, Assert.Single(results.Attention).Session.Version);
        Assert.Equal(Running, Assert.Single(results.Active).Session);
        Assert.Single(navigator.Results(tasks, "Task", null, true).Current);
        Assert.Single(navigator.Results([Blocked], "", null, false).Current);
        Assert.Empty(navigator.Results([Blocked], "", null, true).Attention);
    }

    [Fact]
    public void ClearingOneFailureRetainsHistoryAndNeverSuppressesAnotherAlert()
    {
        var navigator = new Navigator();
        navigator.Load(new([], [new("ready", false, null) { AcknowledgedFailureId = "a" }], 1));
        var failed = Ready with { AttentionReason = "failure", Failure = new("a", "verification", "failed", false, "rev") };
        var acknowledged = navigator.Results([failed], "", null, true);
        Assert.Empty(acknowledged.Attention);
        var row = Assert.Single(acknowledged.Review);
        Assert.True(row.Acknowledged);
        Assert.Contains("Checks failed", row.SidebarLabel);
        Assert.Equal("\uE7BA", row.ActivityIcon);
        Assert.Equal("failure", Assert.Single(acknowledged.Current).Session.Attention());

        CodeSession[] otherAlerts =
        [
            failed with { Failure = failed.Failure with { Id = "b" } },
            failed with { State = "blocked" },
            failed with { Question = new("q", "Confirm?", []) },
            failed with { State = "running", Approval = new("a", "Review", failed.UpdatedAt, [new("read", "Details")]) }
        ];
        foreach (var task in otherAlerts)
            Assert.Equal(task, Assert.Single(navigator.Results([task], "", null, true).Attention).Session);

        navigator.Load(new([], [], 2));
        Assert.Single(navigator.Results([failed], "", null, true).Attention);
    }
}
