using System.Collections.ObjectModel;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Workspace;

public sealed class NavigatorTests
{
    [Fact]
    public void RecentFeedIncludesPinnedAndAssignedWorkExactlyOnceInRecencyOrder()
    {
        var nav = new Navigator();
        var old = new CodeSession("old", "Older", "Repo", "develop", "host", "test", "stopped", 1, DateTimeOffset.UnixEpoch);
        var recent = old with { Id = "new", Title = "Recent", UpdatedAt = DateTimeOffset.UtcNow };
        var other = recent with { Id = "other", UpdatedAt = recent.UpdatedAt.AddHours(-1) };
        nav.Load(new([new("p", "Platform", true)], [new("old", true, "p"), new("other", false, "p")], 1));
        var rows = nav.Filter([old, recent, other], "", null).ToArray();
        Assert.Equal([recent, other, old], rows.Select(row => row.Session));
        Assert.True(rows[2].Pinned);
        Assert.Contains("Platform", rows[2].Details);
        Assert.Equal([other, old], nav.Filter([old, recent, other], "", "p").Select(row => row.Session));
        Assert.Equal(old, Assert.Single(nav.Filter([recent, old], "", "")).Session);
        Assert.Equal(old, Assert.Single(nav.Filter([recent, old], "PLAT", "p")).Session);
        nav.Load(null);
        Assert.Empty(nav.Filter([recent, old], "", ""));
        Assert.Equal(recent, nav.Filter([recent, old], "", null).First().Session);
    }

    [Fact]
    public void RefreshOnlyReplacesChangedRowsAndRejectsReorderingBeforeUpdating()
    {
        var session = new CodeSession("first", "Task", "Repo", "main", "host", "model", "running",
            1, DateTimeOffset.UnixEpoch);
        var pinned = new SessionRow(session, true, null);
        var other = new SessionRow(session with { Id = "other" }, false, null);
        ObservableCollection<SessionRow> rows = [pinned, other];
        var finished = other with { Session = other.Session with { State = "review" } };
        var raised = 0;
        rows.CollectionChanged += (_, _) => raised++;

        Assert.True(SessionFeed.TryRefresh(rows, [pinned, finished]));
        Assert.Same(pinned, rows[0]);
        Assert.Same(finished, rows[1]);
        Assert.True(SessionFeed.TryRefresh(rows, [pinned, finished]));
        Assert.False(SessionFeed.TryRefresh(rows, [finished, pinned]));
        Assert.False(SessionFeed.TryRefresh(rows, [pinned]));
        Assert.Equal(1, raised);
    }

    [Fact]
    public void KeepOrderRefreshesPinsInPlaceAndRejectsMembershipChanges()
    {
        var item = new CodeSession("item", "Task", "Repo", "main", "host", "model", "running",
            1, DateTimeOffset.UnixEpoch);
        var first = new SessionRow(item, false, null);
        var next = new SessionRow(item with { Id = "next" }, false, null);
        var updated = next with { Pinned = true, Session = next.Session with { Version = 2 } };

        var ordered = SessionFeed.KeepOrder([first, next], [updated, first]);
        Assert.Equal(first, ordered[0]);
        Assert.Equal(updated, ordered[1]);

        SessionRow[] replacement = [first, next with { Session = item with { Id = "another" } }];
        Assert.Same(replacement, SessionFeed.KeepOrder([first, next], replacement));
    }

    [Fact]
    public void SameRepositoryAndLongSharedPrefixShowBranchesAndRetainFullDetails()
    {
        var navigator = new Navigator();
        const string prompt = "Create a new workspace file called result.txt containing only ";
        var first = new CodeSession("a", prompt + "one", "Calendar",
            "gaia/17341234-0abf-4f61-b16e-262bfdcc51a1", "host", "model", "running", 1, DateTimeOffset.UtcNow);
        var second = first with { Id = "b", Title = prompt + "two", Branch = "gaia/b1234567-0abf-4f61-b16e-262bfdcc51a1" };
        var other = first with { Id = "c", Repository = "Other" };
        var list = Navigator.DistinguishTitles(navigator.Filter([first, second, other], "", null));

        Assert.Equal("gaia/17341234", list[0].SidebarStamp);
        Assert.Equal("gaia/b1234567", list[1].SidebarStamp);
        Assert.Equal(list[2].Updated, list[2].SidebarStamp);
        Assert.Contains(first.Title, list[0].Details);
        Assert.Contains(first.Branch, list[0].Details);
        Assert.Contains(list[0].Status, list[0].Details);
        Assert.Null(Assert.Single(Navigator.DistinguishTitles(navigator.Filter([first, second], "only two", null))).Reference);
    }

    [Fact]
    public void DuplicateTitlesOnOneBranchKeepDistinctLabelsAcrossReordering()
    {
        var navigator = new Navigator();
        var first = new CodeSession("a-12345678", "Repeat", "Calendar", "main", "host", "model", "running",
            1, DateTimeOffset.UtcNow);
        var second = first with { Id = "b-12345678" };
        var list = Navigator.DistinguishTitles(navigator.Filter([first, second], "", null));
        var reversed = Navigator.DistinguishTitles(navigator.Filter([second, first], "", null));

        Assert.NotEqual(list[0].SidebarStamp, list[1].SidebarStamp);
        Assert.Equal(list[0].SidebarStamp, reversed[1].SidebarStamp);
        Assert.Contains(list[0].SidebarStamp, list[0].Details);
    }

    [Fact]
    public void SearchFindsShortSessionReferencesWithinProjectAndArchiveScopes()
    {
        var navigator = new Navigator();
        var first = new CodeSession("task-acbd1234", "Repeat", "Calendar", "main", "host", "model", "running",
            1, DateTimeOffset.UtcNow);
        var second = first with { Id = "task-567890ab" };
        navigator.Load(new([new("p", "Work", false)], [new(first.Id, true, "p")], 1));
        var rows = Navigator.DistinguishTitles(navigator.Filter([first, second], "", null));

        Assert.Equal("#acbd1234", rows[0].Reference);
        Assert.Equal(first, Assert.Single(navigator.Filter([first, second], " #ACBD1234 ", "p")).Session);
        Assert.Empty(navigator.Filter([first, second], "#567890ab", "p"));
        Assert.Empty(navigator.Filter([first, second], "#acbd1234", null, true));
        Assert.Equal(2, navigator.Filter([first, second], "#task", null).Count());
        Assert.Empty(navigator.Filter([first, second], "#", null));
    }

    [Fact]
    public void AttentionIncludesBlockedSessionsValidRequestsAndLateQuestions()
    {
        var task = new CodeSession("s", "Working", "Calendar", "main", "host", "model", "running",
            1, DateTimeOffset.UtcNow);
        var question = task with { Question = new("q", "Keep all seven days?", []) };
        var approval = task with { Approval = new("gate", "Read a file", task.UpdatedAt, [new("read", "Check dates")]) };
        var sessions = new[] { task, question, approval, question with { State = "review" },
            task with { State = "blocked" }, approval with { State = "stopped" }, question with { State = "failed" } };

        var rows = new Navigator().Filter(sessions.Select((item, index) => item with { Id = $"s{index}" }), "", null);
        Assert.Equal([false, true, true, true, true, false, true], rows.Select(row => row.NeedsAttention));
        Assert.Equal("failure", sessions[^1].Attention());
    }

    [Fact]
    public void SearchTrimsInputAndPreservesPhrasesAcrossFields()
    {
        var nav = new Navigator();
        var task = new CodeSession("s", "Review", "Calendar", "develop", "Laptop", "test", "running", 1, DateTimeOffset.UnixEpoch);
        nav.Load(new([new("p", "Team", false)], [new("s", false, "p")], 1));
        foreach (var query in new[] { "  ", "tEaM", "review", "  CALENDAR ", "DEVELOP", "LAPTOP", "running", "test", " Team review ", "develop Laptop" })
            Assert.Same(task, Assert.Single(nav.Filter([task], query, null)).Session);

        Assert.Empty(nav.Filter([task], "Laptop develop", null));
        Assert.Empty(nav.Filter([task], "other", null));
    }

    [Fact]
    public void FinishedSessionsUseTheCompletionLabelAndKeepReviewSearches()
    {
        var nav = new Navigator();
        var done = new CodeSession("s", "Task", "Calendar", "develop", "Laptop", "test", "review", 2, DateTimeOffset.UtcNow);
        var row = Assert.Single(nav.Filter([done], "completed", null));
        Assert.Equal("Calendar · Completed", row.SidebarLabel);
        Assert.Equal("Completed", row.Activity);
        Assert.Contains("Completed", row.Details);
        Assert.Equal("Completed · Calendar", (row with { Reference = "#2" }).SidebarLabel);
        Assert.Same(done, Assert.Single(nav.Filter([done], "develop Laptop completed", null)).Session);
        Assert.Same(done, Assert.Single(nav.Filter([done], "Laptop review", null)).Session);
        Assert.Empty(nav.Filter([done with { State = "stopped" }], "completed", null));
    }

    [Fact]
    public void ArchiveIsVersionBoundAndSupportsPinnedAndProjectFilters()
    {
        var nav = new Navigator();
        var old = new CodeSession("s", "Task", "Repo", "develop", "host", "test", "review", 2, DateTimeOffset.UtcNow);
        nav.Load(new([new("p", "Workspace", false)], [new("s", true, "p", 2)], 3));
        Assert.Empty(nav.Filter([old], "", null));
        Assert.Empty(nav.Filter([old], "", ""));
        Assert.Empty(nav.Filter([old], "", "p"));
        Assert.Single(nav.Filter([old], "Task", "p", true));
        Assert.Single(nav.Filter([old], "", null, null));
        var updated = old with { Version = 3 };
        Assert.Single(nav.Filter([updated], "", null));
        Assert.Empty(nav.Filter([updated], "", null, true));
    }
}
