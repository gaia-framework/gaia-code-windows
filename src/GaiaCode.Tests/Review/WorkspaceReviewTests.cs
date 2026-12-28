using Gaia.Sdk.Code;
using GaiaCode.Models;
using Xunit;

namespace GaiaCode.Tests.Review;

public sealed class WorkspaceReviewTests
{
    [Fact]
    public void RangeChoicesAreOrderedAndUnique()
    {
        var session = new CodeSession("task", "Title", "repo", "branch", "host", "model", "review", 7,
            DateTimeOffset.UnixEpoch, CommitSha: "commit", Review: new("review", "", false, [], Base: "base"))
        { Checkpoints = ["base", "checkpoint", "commit"] };
        var choices = SavedRevision.For(session);
        Assert.Equal(["base", "checkpoint", "commit", "review"], choices.Select(item => item.Value));
        Assert.StartsWith("Base", choices[0].Caption);
        Assert.StartsWith("Review", choices[^1].Caption);
    }

    [Fact]
    public void ShortLabelsKeepFullRevisionIdentifiersForComparison()
    {
        const string revision = "1234567890abcdef1234567890abcdef12345678";
        var session = new CodeSession("task", "Title", "repo", "branch", "host", "model", "review", 7,
            DateTimeOffset.UnixEpoch, Review: new(revision, "", false, []));

        var saved = Assert.Single(SavedRevision.For(session));
        Assert.Equal("Review · 12345678", saved.Caption);
        Assert.Equal(revision, saved.Value);
    }

    [Theory]
    [InlineData("a\n<<<<<<< Current\nb")]
    [InlineData("a\r||||||| Base\rb")]
    [InlineData("a\r\n>>>>>>> Incoming\r\n")]
    [InlineData("||||||| Base")]
    public void UnresolvedMarkerLinesAreDetectedAcrossNewlineConventions(string text)
    {
        Assert.True(MergeResolution.HasMarkers(text));
        Assert.False(MergeResolution.HasMarkers("Heading\n=======\n"));
        Assert.False(MergeResolution.HasMarkers("const label = '<<<<<<<';\r\n"));
    }

    [Fact]
    public void ConflictPreviewShowsOnlyCompleteRegionsWithTheirOriginalLineNumbers()
    {
        const string region = "<<<<<<< Current\r\nours\r\n=======\r\ntheirs\r\n>>>>>>> Incoming";
        var preview = MergeResolution.Conflicts($"before\n{region}\nbetween\n{region}\nafter");
        Assert.Equal("Line 2\n" + region.ReplaceLineEndings("\n") + "\n\nLine 8\n" +
            region.ReplaceLineEndings("\n"), preview?.ReplaceLineEndings("\n"));
        Assert.Null(MergeResolution.Conflicts("Heading\n=======\n"));
        Assert.Null(MergeResolution.Conflicts("<<<<<<< Current\nincomplete"));
    }
}
