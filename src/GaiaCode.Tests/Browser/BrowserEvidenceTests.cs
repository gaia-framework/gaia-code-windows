using GaiaCode.Models;
using Xunit;

namespace GaiaCode.Tests.Browser;

public sealed class BrowserEvidenceTests
{
    [Fact]
    public void BrowserEvidenceOnlyInterpretsAnIsolatedCapture()
    {
        const string capture = """
            {"title":"Home","url":"file:///work/index.html","width":400,"content":450,"missingAlt":1,"viewport":"phone","jpeg":"/9j/!!!!"}
            """;
        var data = BrowserEvidence.Parse(capture);
        Assert.NotNull(data);
        Assert.Null(data.Jpeg);
        Assert.Equal(50, data.Content - data.Width);
        Assert.Null(BrowserEvidence.Parse(capture.Replace("file:///work", "https://example.com")));
        Assert.Null(BrowserEvidence.Parse(capture.Replace("file:///work", "file:///work/..")));
        Assert.Null(BrowserEvidence.Parse(capture.Replace("phone", "unknown")));
        Assert.Null(BrowserEvidence.Parse("ordinary extension output"));
        Assert.Null(BrowserEvidence.Parse("{invalid"));
    }
}
