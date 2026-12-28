using GaiaCode.Services;
using Markdig;
using Markdig.Syntax;
using Xunit;

namespace GaiaCode.Tests.Conversation;

public class ReplySnippetTests
{
    [Theory]
    [InlineData("~~~sh\nrun\n~~~", "run")]
    [InlineData("```sh\r\nrun\r\n```", "run")]
    [InlineData("~~~\ra\rb\r~~~", "a\rb")]
    [InlineData("  ~~~c#\r\n  one  \r\n\ttwo\n\n  ~~~   ", "  one  \r\n\ttwo\n")]
    [InlineData("~~~~py\n\n  日本語\n~~~\n\n~~~~~", "\n  日本語\n~~~\n")]
    [InlineData("~~~\r\n~~~", "")]
    [InlineData("~~~\n\n~~~", "")]
    [InlineData("~~~\n  \n~~~", "  ")]
    [InlineData("~~~sh\nrun", null)]
    [InlineData("~~~~sh\nrun\n~~~", null)]
    [InlineData("~~~sh\nrun\n```", null)]
    public void PreservesTheExactContentOfCompleteFences(string markdown, string? expected)
    {
        var fence = Assert.Single(Markdown.Parse(markdown).OfType<FencedCodeBlock>());
        Assert.Equal(expected, ReplySnippet.Extract(markdown, fence));
    }

    [Fact]
    public void KeepsMultipleSnippetsSeparateWithoutParsingInlineCode()
    {
        const string answer = "Use `one` here.\n\n~~~sh\none\n~~~\n\nThen\n\n```sh\ntwo\n```\n";
        var blocks = Markdown.Parse(answer).OfType<FencedCodeBlock>();

        Assert.Equal(["one", "two"], blocks.Select(block => ReplySnippet.Extract(answer, block)));
    }
}
