using GaiaCode.Models;
using Xunit;

namespace GaiaCode.Tests.Editor;

public sealed class SourceLinesTests
{
    [Fact]
    public void SourceOffsetsHandleWinUiLineEndingsAndSurrogatePairs()
    {
        Assert.Equal([0], SourceLines.Starts(""));
        Assert.Equal([0, 3, 7, 8, 10], SourceLines.Starts("a\r\n😃\r\n\nb\r"));
    }
}
