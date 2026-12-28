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
        Assert.Equal(old.Id, groups.First().Session.Id);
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

    [Fact]
    public void FileTreeKeepsCaseAndIgnoresMalformedRoots()
    {
        var tree = FolderItem.Build(["src/a", "src/A", "tests/sub/f", "src/../x", "/outside", "README"]);
        Assert.Equal(3, tree.Length);
        Assert.Equal(2, tree[0].Children.Length);
        Assert.Equal("tests/sub/f", tree[1].Children[0].Children[0].Path);
        Assert.Equal("README", tree[2].Path);
    }
}
