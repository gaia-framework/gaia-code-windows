using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.Review;

public sealed class PublicationActionTests
{
    private static readonly CodeCapabilities Capabilities = new(true, 1, true, true,
        [new("calendar", "Calendar", "main", "Managed Docker")], ["push", "draft", "ready", "merge"]);

    private static readonly CodeSession Reviewed = new("id", "Layout", "Calendar", "feature/layout", "Managed Docker",
        "model", "review", 1, DateTimeOffset.UnixEpoch, TargetId: "calendar", Github: true,
        Destination: "github.com/example/calendar", CommitSha: "commit", CommitRevision: "revision",
        Review: new("revision", "", false, [new("Layout", "passed", "")]))
    { GithubActions = ["push", "draft", "ready", "merge"] };

    [Fact]
    public void PairedGitHubRequiresBothGrantsAndTheExactPassingReview()
    {
        Assert.Null(PublicationAction.For(Capabilities with { Actions = ["draft"] }, Reviewed));
        Assert.Null(PublicationAction.For(Capabilities, Reviewed with { GithubActions = null }));
        Assert.Null(PublicationAction.For(Capabilities, Reviewed with { GithubActions = [] }));
        Assert.Null(PublicationAction.For(Capabilities, Reviewed with { CommitRevision = "stale" }));
        Assert.Null(PublicationAction.For(Capabilities, Reviewed with { Destination = "" }));
        Assert.Null(PublicationAction.For(Capabilities, Reviewed with { State = "running" }));
        Assert.Null(PublicationAction.For(Capabilities, Reviewed with { Review = Reviewed.Review! with { Truncated = true } }));
        Assert.Null(PublicationAction.For(Capabilities, Reviewed with { Review = Reviewed.Review! with { Checks = [] } }));
        var failed = Reviewed.Review! with { Checks = [new("Layout", "failed", "")] };
        Assert.Null(PublicationAction.For(Capabilities, Reviewed with { Review = failed }));
    }

    [Fact]
    public void LocalAndManagedRequireTheSameReviewedAndPushedHead()
    {
        var local = Capabilities with { Targets = [new("calendar", "Calendar", "main", "Laptop", Local: true)] };
        foreach (var grants in new[] { local, Capabilities })
        {
            var task = Reviewed with { Host = grants.Targets![0].Host };
            Assert.Equal("push", PublicationAction.For(grants, task)?.Action);
            var pushed = task with { Pushed = task.CommitSha };
            Assert.Equal("draft", PublicationAction.For(grants, pushed)?.Action);
            var draft = pushed with { PullRequest = "https://github.com/example/calendar/pull/1" };
            Assert.Equal("ready", PublicationAction.For(grants, draft)?.Action);
            var ready = draft with { PullRequestReady = true };
            var merge = Assert.IsType<PublicationAction>(PublicationAction.For(grants, ready));
            Assert.Equal("merge", merge.Action);
            Assert.Contains("main", merge.Details);
            Assert.Contains(ready.PullRequest, merge.Details);
            Assert.Contains(task.Host, merge.Details);
            Assert.Null(PublicationAction.For(grants, ready with { MergedSha = "merged" }));
            Assert.Null(PublicationAction.For(grants, ready with { Pushed = "previous", GithubActions = ["merge"] }));
        }
    }

    [Fact]
    public void ComposerRequiresAReviewedGitHubPushAtTheDisplayedCommit()
    {
        var published = Reviewed with
        {
            Pushed = Reviewed.CommitSha,
            PullRequest = "https://github.com/example/calendar/pull/12",
            GithubActions = []
        };
        Assert.Equal(published.Pushed, PublicationAction.ComposerHead(published));
        Assert.Equal(published.Pushed, PublicationAction.ComposerHead(published with { Host = "Studio PC", PullRequestReady = true }));
        Assert.Null(PublicationAction.ComposerHead(null));
        Assert.Null(PublicationAction.ComposerHead(published with { Github = false }));
        Assert.Null(PublicationAction.ComposerHead(published with { State = "running", Attempt = "active" }));
        Assert.Null(PublicationAction.ComposerHead(published with { State = "failed" }));
        Assert.Null(PublicationAction.ComposerHead(published with { State = "stopped" }));
        Assert.Equal(published.Pushed, PublicationAction.ComposerHead(published with { PullRequest = null }));
        Assert.Null(PublicationAction.ComposerHead(published with { Pushed = "previous" }));
        Assert.Null(PublicationAction.ComposerHead(published with { Pushed = null, CommitSha = null }));
        Assert.Null(PublicationAction.ComposerHead(published with { Pushed = " ", CommitSha = " " }));
    }

    [Fact]
    public void ConfirmationAvoidsRepeatingTheSameReviewCommitAndDestination()
    {
        var task = Reviewed with
        {
            CommitSha = "revision",
            Destination = "github.com/example/calendar / feature/layout → main"
        };
        var push = Assert.IsType<PublicationAction>(PublicationAction.For(Capabilities, task));
        Assert.Equal(2, push.Details.Split("revision").Length);
        Assert.Equal(2, push.Details.Split("feature/layout").Length);
        Assert.Contains("github.com/example/calendar", push.Details);
    }

    [Theory]
    [InlineData("https://github.com/example/calendar/pull/12", true)]
    [InlineData("https://github.com/example/elsewhere/pull/12", false)]
    [InlineData("https://github.com/example/calendar/pull/12?next=private", false)]
    [InlineData("https://github.com@example.org/example/calendar/pull/12", false)]
    [InlineData("https://github.com/example/calendar/pull/12/files", false)]
    [InlineData("http://github.com/example/calendar/pull/12", false)]
    public void OnlyCanonicalLinksForTheExpectedGitHubRepositoryAreClickable(string link, bool valid)
    {
        var task = Reviewed with
        {
            Destination = "github.com/example/calendar / feature/layout → main",
            PullRequest = link
        };
        Assert.Equal(valid, PublicationAction.PullRequestLink(task) != null);
    }

    [Fact]
    public void PullRequestSummaryUsesOnlyTheVerifiedNumberAndPublishedHead()
    {
        Assert.Null(PullRequestSummary.For(Reviewed));
        var request = Reviewed with
        {
            Pushed = "0123456789abcdef",
            PullRequest = "https://github.com/example/calendar/pull/12"
        };
        var draft = Assert.IsType<PullRequestSummary>(PullRequestSummary.For(request));
        Assert.Equal("PR #12  ·  Draft, pushed commit 01234567", draft.Label);
        var ready = request with { PullRequestReady = true, Pushed = "short" };
        Assert.Equal("PR #12  ·  Ready for review", PullRequestSummary.For(ready)?.Label);
        var wrongRepo = ready with { Destination = "github.com/example/other", Pushed = Reviewed.CommitSha };
        Assert.Null(PullRequestSummary.For(wrongRepo));
        Assert.Null(PublicationAction.For(Capabilities, wrongRepo));
    }

    [Fact]
    public void NonGitHubPushStillWorksWithoutGitHubGrants()
    {
        var legacy = Reviewed with { Github = false, GithubActions = null };
        Assert.Equal("push", PublicationAction.For(Capabilities, legacy)?.Action);
        Assert.Null(PublicationAction.For(Capabilities, legacy with { Pushed = legacy.CommitSha }));
    }
}
