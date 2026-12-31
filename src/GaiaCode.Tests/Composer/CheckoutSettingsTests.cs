using System.Text.Json;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Composer;

public sealed class CheckoutSettingsTests
{
    private static readonly CodeTarget Managed = new("primary", "Calendar", "main", "Managed Docker")
    {
        AccessModes = ["read", "workspace"],
        BaseBranches = ["main", "develop"],
        RelatedTargetIds = ["api"]
    };

    private static readonly CodeTarget Local = Managed with
    {
        Id = "api", Host = "Studio", Local = true, AccessModes = ["read", "workspace", "full"]
    };

    [Fact]
    public void NeverCarryFullAccessToAnotherConnectionOrHost()
    {
        var options = new CheckoutSettings();
        options.Select(Local);
        options.SetAccess("full");
        Assert.Null(options.Issue(Local, null));
        options.Restore(Local, options.Value);
        Assert.Equal("workspace", options.Value.AccessMode);
        options.SetAccess("full");
        Assert.NotNull(options.Issue(Managed with { AccessModes = Local.AccessModes }, null));
        options.Select(Managed);
        Assert.Equal("workspace", options.Value.AccessMode);
        Assert.Equal(["main"], CheckoutSettings.Branches(Local));
        options.SetBase("develop");
        Assert.Null(options.Issue(Managed, null));
        Assert.NotNull(options.Issue(Local, null));
    }

    [Fact]
    public void CancellingFullAccessKeepsTheSelectedRepositoryScopeAndLiveBranch()
    {
        var options = new CheckoutSettings();
        options.Select(Local);
        options.UpdateBranches(Local, new("main", ["main", "release/next"], false));
        options.SetBase("release/next");
        options.SetRepositories([]);
        options.SetAccess("full");
        options.ResetAccess(Managed);
        Assert.Equal("full", options.Value.AccessMode);
        options.ResetAccess(Local);
        Assert.Equal("workspace", options.Value.AccessMode);
        Assert.Equal("release/next", options.Value.BaseBranch);
        Assert.Contains("release/next", options.StartingBranches(Local));
        Assert.Empty(options.Value.AdditionalTargetIds!);
        options.SetAccess("full");
        options.ResetAccess(Local with { AccessModes = ["read", "full"] });
        Assert.Equal("read", options.Value.AccessMode);
    }

    [Fact]
    public void LiveBranchesReplaceAdvertisedChoicesOnBothHostsWithoutDroppingTheSelection()
    {
        foreach (var target in new[] { Managed, Local })
        {
            var options = new CheckoutSettings();
            options.Select(target);
            Assert.True(options.UpdateBranches(target, new("main", ["release/3", "main", "Release/3", "release/3"], false)));
            Assert.Equal(["main", "release/3", "Release/3"], options.StartingBranches(target));
            options.SetBase("release/3");
            Assert.Null(options.Issue(target, null));
            Assert.True(options.UpdateBranches(target, new("main", ["main"], false)));
            Assert.NotNull(options.Issue(target, null));
            Assert.Equal("release/3", options.Value.BaseBranch);
            Assert.False(options.UpdateBranches(target, new("other", ["release/3"], false)));
            Assert.Equal(CheckoutSettings.Branches(target), options.StartingBranches(target));
            options.Select(target == Local ? Managed : Local);
            Assert.False(options.UpdateBranches(target, new("main", ["release/3"], false)));
            Assert.Null(options.Value.BaseBranch);
        }
    }

    [Fact]
    public void MissingDefaultAndUnavailableDiscoveryKeepOnlyConfiguredStartingBranches()
    {
        var target = JsonSerializer.Deserialize<CodeTarget>(
            """{"Id":"primary","Name":"Calendar","Host":"Managed Docker","AccessModes":["workspace"],"BaseBranches":["develop"]}""");
        Assert.NotNull(target);

        var options = new CheckoutSettings();
        options.Select(Managed);
        Assert.True(options.UpdateBranches(Managed, new("main", ["main", "release/next"], false)));
        options.SetBase("release/next");

        Assert.False(options.UpdateBranches(target, null));
        Assert.Equal(["develop"], options.StartingBranches(target));
        Assert.Empty(options.StartingBranches(target with { Local = true }));
        Assert.Equal("release/next", options.Value.BaseBranch);
        Assert.Equal("Select an available starting branch.", options.Issue(target, null));
    }

    [Fact]
    public void NeverBroadenAnExplicitRestrictionWhenTheCatalogChanges()
    {
        var capabilities = new CodeCapabilities(true, 1, true, true, [Managed, Local]);
        var options = new CheckoutSettings();
        options.Select(Managed);
        Assert.Null(options.Value.AdditionalTargetIds);
        options.SetRepositories(["api"]);
        Assert.Null(options.Issue(Managed, capabilities));
        Assert.NotNull(options.Issue(Managed, capabilities with { Targets = [Managed] }));
        options.SetRepositories([]);
        Assert.Empty(options.Value.AdditionalTargetIds!);
        Assert.Null(options.Issue(Managed, capabilities));
        Assert.NotNull(options.Issue(Managed with { RelatedTargetIds = null }, capabilities));
    }

    [Theory]
    [InlineData("https://studio.example:8100/api/v1?q=secret#part", "https://studio.example:8100/integrations/github")]
    [InlineData("http://127.0.0.1:3150/api/v1", "http://127.0.0.1:3150/integrations/github")]
    [InlineData("http://studio.example/api/v1", null)]
    [InlineData("https://user@studio.example/api/v1", null)]
    [InlineData("file:///private", null)]
    public void SettingsStayOnTrustedAssistantOrigin(string endpoint, string? expected) =>
        Assert.Equal(expected, CheckoutSettings.GitHubSettings(endpoint)?.AbsoluteUri);
}
