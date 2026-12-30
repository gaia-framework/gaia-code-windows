using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Workspace;

public sealed class NavigatorTests
{
    [Fact]
    public void PinAndSearchAreIndependentOfReviewState()
    {
        var nav = new Navigator();
        var old = new CodeSession("old", "Older", "Repo", "develop", "host", "test", "stopped", 1, DateTimeOffset.UnixEpoch);
        var recent = old with { Id = "new", Title = "Recent", UpdatedAt = DateTimeOffset.UtcNow };
        nav.Load(new([new("p", "Platform", true)], [new("old", true, "p")], 1));
        Assert.Equal(old, nav.Filter([recent, old], "", null).First().Session);
        var other = recent with { Id = "other" };
        var groups = nav.Sections([recent, old, other], "", null, false).ToArray();
        Assert.Equal(["Pinned", "Recent", ""], groups.Select(row => row.Heading));
        Assert.Equal(old.Id, groups[0].Session.Id);
        Assert.Equal(2, groups.Count(row => row.StartsGroup));
        var sections = SessionGroup.FromRows(groups);
        Assert.Equal(["Pinned", "Recent"], sections.Select(group => group.Heading));
        Assert.Equal([1, 2], sections.Select(group => group.Rows.Count));
        Assert.Equal(groups, sections.SelectMany(group => group.Rows));
        Assert.Empty(SessionGroup.FromRows([]));
        Assert.Equal(old, Assert.Single(nav.Filter([recent, old], "", "")).Session);
        Assert.Equal(old, Assert.Single(nav.Filter([recent, old], "PLAT", "p")).Session);
        nav.Load(null);
        Assert.Empty(nav.Filter([recent, old], "", ""));
        Assert.Equal(recent, nav.Filter([recent, old], "", null).First().Session);
    }

    [Fact]
    public void RefreshOnlyReplacesChangedRowsAndRejectsMovedGroupBoundariesBeforeUpdating()
    {
        var session = new CodeSession("first", "Task", "Repo", "main", "host", "model", "running",
            1, DateTimeOffset.UnixEpoch);
        var pinned = new SessionRow(session, true, null) { Heading = "Pinned" };
        var other = new SessionRow(session with { Id = "other" }, false, null) { Heading = "Recent" };
        var groups = SessionGroup.FromRows([pinned, other]);
        var finished = other with { Session = other.Session with { State = "review" } };
        var raised = 0;
        foreach (var group in groups) group.Rows.CollectionChanged += (_, _) => raised++;

        Assert.True(SessionGroup.TryRefresh(groups, [pinned, finished]));
        Assert.Same(pinned, Assert.Single(groups[0].Rows));
        Assert.Same(finished, Assert.Single(groups[1].Rows));
        Assert.True(SessionGroup.TryRefresh(groups, [pinned, finished]));
        Assert.False(SessionGroup.TryRefresh(groups, [finished, pinned]));
        Assert.False(SessionGroup.TryRefresh(groups, [pinned]));
        Assert.Equal(1, raised);
    }

    [Fact]
    public void KeepOrderKeepsTheFirstRowHeadingAndRejectsMembershipChanges()
    {
        var item = new CodeSession("item", "Task", "Repo", "main", "host", "model", "running",
            1, DateTimeOffset.UnixEpoch);
        var first = new SessionRow(item, false, null) { Heading = "Recent" };
        var next = new SessionRow(item with { Id = "next" }, false, null);
        var updated = next with { Heading = first.Heading, Session = next.Session with { Version = 2 } };

        var ordered = SessionGroup.KeepOrder([first, next], [updated, first with { Heading = "" }]);
        Assert.Equal(first, ordered[0]);
        Assert.Equal(updated with { Heading = "" }, ordered[1]);

        SessionRow[] replacement = [first, next with { Pinned = true }];
        Assert.Same(replacement, SessionGroup.KeepOrder([first, next], replacement));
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
        var list = navigator.Sections([first, second, other], "", null, false).ToArray();

        Assert.Equal("gaia/17341234", list[0].SidebarStamp);
        Assert.Equal("gaia/b1234567", list[1].SidebarStamp);
        Assert.Equal(list[2].Updated, list[2].SidebarStamp);
        Assert.Contains(first.Title, list[0].Details);
        Assert.Contains(first.Branch, list[0].Details);
        Assert.Contains(list[0].Status, list[0].Details);
        Assert.Null(Assert.Single(navigator.Sections([first, second], "only two", null, false)).Reference);
    }

    [Fact]
    public void DuplicateTitlesOnOneBranchKeepDistinctLabelsAcrossReordering()
    {
        var navigator = new Navigator();
        var first = new CodeSession("a-12345678", "Repeat", "Calendar", "main", "host", "model", "running",
            1, DateTimeOffset.UtcNow);
        var second = first with { Id = "b-12345678" };
        var list = navigator.Sections([first, second], "", null, false).ToArray();
        var reversed = navigator.Sections([second, first], "", null, false).ToArray();

        Assert.NotEqual(list[0].SidebarStamp, list[1].SidebarStamp);
        Assert.Equal(list[0].SidebarStamp, reversed[1].SidebarStamp);
        Assert.Contains(list[0].SidebarStamp, list[0].Details);
    }

    [Fact]
    public void SearchTrimsInputAndPreservesPhrasesAcrossFields()
    {
        var nav = new Navigator();
        var task = new CodeSession("s", "Review", "Calendar", "develop", "Laptop", "test", "running", 1, DateTimeOffset.UnixEpoch);
        nav.Load(new([new("p", "Team", false)], [new("s", false, "p")], 1));
        foreach (var query in new[] { "  ", "tEaM", "review", "  CALENDAR ", "DEVELOP", "LAPTOP", "running", " Team review ", "develop Laptop" })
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
