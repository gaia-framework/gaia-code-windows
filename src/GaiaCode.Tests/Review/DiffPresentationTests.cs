using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Review;

public sealed class DiffPresentationTests
{
    private static CodeDiffLine Old(string value) => new("4", null, "-", value);
    private static CodeDiffLine New(string value) => new(null, "7", "+", value);

    [Theory]
    [InlineData("9", "12", "-", "9")]
    [InlineData(null, "12", "+", "12")]
    [InlineData("9", "12", " ", "12")]
    [InlineData("9", null, " ", "9")]
    [InlineData(null, null, "", null)]
    public void UnifiedNumberUsesTheRemovedOrCurrentCoordinate(string? before, string? after, string marker, string? expected)
    {
        var line = new CodeDiffLine(before, after, marker, "    indented");
        Assert.Equal(expected, DiffPresentation.LineNumber(line));
        Assert.Equal((before, after, marker, "    indented"), (line.Before, line.After, line.Marker, line.Text));
    }

    [Fact]
    public void SnapshotAlignsLargeNumbersMarkersAndIndentedSource()
    {
        const string patch = """
            diff --git a/clock.cs b/clock.cs
            @@ -8,2 +100000,2 @@
            -    old
            +    new
                 context
            """;
        var review = new CodeReview("revision", patch, false, [], [new("clock.cs", "M")]);
        var lines = DiffPresentation.FormatSnapshot(review).Split(Environment.NewLine);
        Assert.Equal("clock.cs", lines[0]);
        Assert.Equal("        @@ -8,2 +100000,2 @@", lines[1]);
        Assert.Equal("     8 -    old", lines[2]);
        Assert.Equal("100000 +    new", lines[3]);
        Assert.Equal("100001      context", lines[4]);
        Assert.Equal(patch, review.Diff);
    }

    [Fact]
    public void PairsOnlyWithinOneRunAndPreservesCoordinates()
    {
        var header = new CodeDiffLine(null, null, "", "@@ -4 +7 @@");
        CodeDiffLine[] lines = [Old("one"), Old("two"), New("three"), header, New("four")];
        var pairs = DiffPresentation.Align(lines, new(Split: true)).ToArray();
        Assert.Equal(4, pairs.Length);
        Assert.Same(lines[0], pairs[0].Old);
        Assert.Same(lines[2], pairs[0].New);
        Assert.Null(pairs[1].New);
        Assert.Same(header, pairs[2].New);
        Assert.Null(pairs[3].Old);
    }

    [Fact]
    public void HiddenRowsDoNotChangeSourceOrDiscardAnUnrelatedReplacement()
    {
        CodeDiffLine[] lines = [Old("  x = 3"), New("x=3"), Old("import a"), New("export default b")];
        var pair = Assert.Single(DiffPresentation.Align(lines, new(IgnoreSpacing: true, HideImports: true)));
        Assert.Null(pair.Old);
        Assert.Same(lines[3], pair.New);
        Assert.Equal(2, DiffPresentation.Align(lines, new()).Count());
    }

    [Fact]
    public void WordHighlightsTrackSeveralEditsIncludingSupplementaryCharacters()
    {
        var diff = DiffPresentation.Highlights(new(Old("😀 thread = active"), New("🔴 thread = idle")));
        Assert.Equal([new ChangedSpan(0, 2), new ChangedSpan(12, 6)], diff.Old);
        Assert.Equal([new ChangedSpan(0, 2), new ChangedSpan(12, 4)], diff.New);
    }

    [Fact]
    public void GeneratedContentFallsBackToWholeLineWithoutUnboundedWork()
    {
        var longLine = new string('a', 4097);
        var many = string.Concat(Enumerable.Repeat("a ", 91));
        Assert.Empty(DiffPresentation.Highlights(new(Old("short"), New(longLine))).New);
        Assert.Empty(DiffPresentation.Highlights(new(Old(many), New("short"))).Old);
    }
}
