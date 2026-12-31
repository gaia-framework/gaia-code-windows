using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Conversation;

public class ReplyLinkTests
{
    [Theory]
    [InlineData("https://example.org")]
    [InlineData("https://docs.example.org/intro?q=a%20b&mode=full#results")]
    [InlineData("https://github.com/example/calendar/blob/main/README.md")]
    public void ConfirmationUsesTheParsedHttpsDestination(string url) =>
        Assert.Equal(new Uri(url), ReplyLink.ForConfirmation(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("docs/local.md")]
    [InlineData("//example.org")]
    [InlineData("file:///calendar.md")]
    [InlineData("gaia-code://session/id")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://example.org")]
    [InlineData("https://reader@example.org")]
    [InlineData("https://example.org\n.more.test")]
    [InlineData("https://example.org\\other")]
    [InlineData("https://example.org/\u202eevil")]
    [InlineData("https://localhost/admin")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://[::1]/")]
    [InlineData("https://github.com/example/calendar/pull/1")]
    [InlineData("https://github.com/example/calendar/pull/1?redirect=x")]
    public void RejectsOtherSchemesAmbiguousUrlsAndUnverifiedPullRequests(string? url) =>
        Assert.Null(ReplyLink.ForConfirmation(url));
}
