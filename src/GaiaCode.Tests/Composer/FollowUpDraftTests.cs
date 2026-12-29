using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Composer;

public sealed class FollowUpDraftTests
{
    [Fact]
    public void ReusePreservesTheOriginalPromptAndDraft()
    {
        const string prompt = "Review **only** this file.\r\n  Keep indent.  ";
        Assert.Equal(prompt, FollowUpDraft.Append("  \n", prompt, false));
        Assert.Equal("Existing.  \n\n" + prompt, FollowUpDraft.Append("Existing.  ", prompt, false));
    }

    [Fact]
    public void QuoteIncludesBlankLinesAndLeavesTheCaretOutsideTheBlock()
    {
        const string source = "Summary\r\n\r\n  Indented\r> Nested\n";
        const string quote = "> Summary\n> \n>   Indented\n> > Nested\n> \n\n";
        Assert.Equal(quote, FollowUpDraft.Append("", source, true));
        Assert.Equal("Draft\n\n" + quote, FollowUpDraft.Append("Draft", source, true));
    }

    [Fact]
    public void LimitIncludesQuotePrefixesSeparatorsAndBothUtf16Surrogates()
    {
        var prior = new string('A', 3992);
        Assert.Equal(4000, FollowUpDraft.Append(prior, "🙂", true)!.Length);
        Assert.Null(FollowUpDraft.Append(prior + "A", "🙂", true));
        Assert.Null(FollowUpDraft.Append("", new string('X', 4001), false));
        Assert.Null(FollowUpDraft.Append("Draft", " \n\t", true));
    }
}
