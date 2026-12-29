using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Review;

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
        var model = new ReviewViewModel();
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
        var model = new ReviewViewModel();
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
        var model = new ReviewViewModel();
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
}
