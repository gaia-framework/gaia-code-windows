using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Composer;

public sealed class TaskBranchSettingsTests
{
    private static readonly CodeTarget Target = new("calendar", "Calendar", "main", "Managed Docker");

    [Theory]
    [InlineData("MAIN")]
    [InlineData("a//b")]
    [InlineData("bad branch")]
    [InlineData("fix/..test")]
    [InlineData("fix/COM1.txt")]
    [InlineData("f.lock")]
    [InlineData("HEAD")]
    [InlineData("refs/heads/main")]
    [InlineData("0123456789012345678901234567890123456789")]
    public void RejectReservedNames(string name) =>
        Assert.NotNull(TaskBranchSettings.For(Target, true, name).Issue);

    [Fact]
    public void AutomaticAndCustomNamesSurviveCapabilityChanges()
    {
        Assert.Null(TaskBranchSettings.For(Target, false, "").Name);
        var custom = TaskBranchSettings.For(Target, true, "feature/issue-147");
        Assert.Null(custom.Issue);
        Assert.Contains("feature/issue-147", custom.Caption);
        var restored = TaskBranchSettings.For(Target, false, custom.Name!);
        Assert.NotNull(restored.Issue);
        Assert.Equal(custom.Name, restored.Name);
    }
}
