using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Review;

public sealed class RebaseViewModelTests
{
    [Fact]
    public void RebaseKeepsCumulativeChoicesOnlyOnTheSameBranchAndSource()
    {
        var first = new CodeRebasePreview("head", "base", "source", 2, false,
            [new("icon", "binary", ["icon.png"]), new("text", "text", ["file.cs"])]);
        var second = first with { Conflicts = [new("name", "rename", ["old", "new"])] };
        var model = new RebaseViewModel(first);
        model.Choose("icon", "task");
        Assert.False(model.Complete);
        Assert.Throws<InvalidDataException>(() => model.Advance(second));
        model.Choose("text", "target");
        Assert.Throws<InvalidDataException>(() => model.Advance(second with { Target = "other" }));
        Assert.Throws<InvalidDataException>(() => model.Advance(first));
        model.Advance(second);
        Assert.False(model.Complete);
        model.Choose("name", "task");
        model.Advance(first with { Ready = true, Conflicts = [] });
        Assert.Equal(3, model.Choices.Length);
        Assert.Contains("icon.png", model.Describe(model.Choices[0]));
        Assert.True(model.Preview.Ready);
    }
}
