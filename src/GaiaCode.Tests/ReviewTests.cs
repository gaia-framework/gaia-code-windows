using GaiaCode.Models;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests;

public sealed class ReviewTests
{
    [Theory]
    [InlineData("branch", true)]
    [InlineData("last", true)]
    [InlineData("unstaged", true)]
    [InlineData("uncommitted", true)]
    [InlineData("staged", false)]
    [InlineData("committed", false)]
    [InlineData("range", false)]
    public void AnnotationsRequireCurrentRevisionPathAndDisplayedFile(string scope, bool allowed)
    {
        var model = new ReviewModel();
        var current = new CodeReview("r1", """
            diff --git a/date.cs b/date.cs
            --- a/date.cs
            +++ b/date.cs
            @@ -1 +1 @@
            -old
            +new
            """, false, [], [new("date.cs", "M")]);
        model.Replace(current, scope);
        var file = Assert.Single(model.Files);

        Assert.Equal(allowed, model.CanAnnotate(current, file));
        Assert.False(model.CanAnnotate(null, file));
        Assert.False(model.CanAnnotate(current with { Revision = "r2" }, file));
        Assert.False(model.CanAnnotate(current with { Files = [] }, file));
        model.Replace(current, scope);
        Assert.False(model.CanAnnotate(current, file));
    }

    [Fact]
    public void SourceOffsetsHandleWinUiLineEndingsAndSurrogatePairs()
    {
        Assert.Equal([0], SourceLines.Starts(""));
        Assert.Equal([0, 3, 7, 8, 10], SourceLines.Starts("a\r\n😃\r\n\nb\r"));
    }

    [Fact]
    public void HunkRangesDriveIndependentGuttersIncludingHeaderLikeLines()
    {
        const string patch = """
            diff --git a/date.cs b/date.cs
            index 99..00
            --- a/date.cs
            +++ b/date.cs
            @@ -12,2 +12,3 @@
             a
            --- removed
            +++ new
            +insert
            @@ -38 +39 @@
            -old
            +new
            \ No newline at end of file
            """;
        var model = new ReviewModel();
        model.Replace(new("rev", patch, false, [], [new("date.cs", "M")]), "last");
        var file = Assert.Single(model.Files);
        Assert.Equal(3, file.Additions);
        Assert.Equal(2, file.Deletions);
        Assert.Equal("date.cs", file.Label);
        Assert.Equal(("12", "12"), (file.Lines[1].Before, file.Lines[1].After));
        Assert.Equal(("13", null), (file.Lines[2].Before, file.Lines[2].After));
        Assert.Equal((null, "13"), (file.Lines[3].Before, file.Lines[3].After));
        Assert.Equal((null, "14"), (file.Lines[4].Before, file.Lines[4].After));
        Assert.Equal(("38", null), (file.Lines[6].Before, file.Lines[6].After));
        Assert.Equal((null, "39"), (file.Lines[7].Before, file.Lines[7].After));
        Assert.Null(file.Lines.Last().After);
    }

    [Fact]
    public void MatchesRenamesAndNewFilesWithoutAssumingMetadataOrder()
    {
        var model = new ReviewModel();
        model.Replace(new("r2", """
            diff --git a/foo b/bar
            similarity index 100%
            rename from foo
            rename to bar
            diff --git a/a b/a
            @@ -0,0 +1 @@
            +new
            """, true, [], [new("a", "A"), new("bar", "R", "foo"), new("other", "D")]), "branch");
        Assert.Equal("foo → bar", model.Files[0].Label);
        Assert.Equal("1", model.Files[1].Lines.Last().After);
        Assert.Empty(model.Files[2].Lines);
        Assert.Contains("Partial", model.Totals);
        model.Replace(null, "staged");
        Assert.Empty(model.Files);
        Assert.Null(model.Revision);
    }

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
