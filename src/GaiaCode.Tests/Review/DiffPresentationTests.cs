using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Review;

public sealed class DiffPresentationTests
{
    private static CodeDiffLine Old(string value) => new("4", null, "-", value);
    private static CodeDiffLine New(string value) => new(null, "7", "+", value);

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
