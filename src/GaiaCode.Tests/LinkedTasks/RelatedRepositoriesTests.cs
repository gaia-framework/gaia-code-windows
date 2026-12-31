using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Xunit;

namespace GaiaCode.Tests.LinkedTasks;

public sealed class RelatedRepositoriesTests
{
    private static readonly CodeSession Parent = new("parent", "Update both", "Calendar", "main", "Managed Docker",
        "model", "review", 3, DateTimeOffset.UnixEpoch);

    private static readonly CodeRelatedTask Task = new("child", "widgets", "Widgets", "Studio", "feature/cards",
        2, "running", true, PullRequest: "https://github.com/sample/widgets/pull/31");

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(16)]
    public void ConversationGroupsOnlyVisibleChildren(int size)
    {
        var rows = Enumerable.Range(1, size - 1).Select(i => new SessionRow(Parent with
        {
            Id = $"child-{i}", ParentTaskId = Parent.Id, Repository = $"Widgets-{i}"
        }, false, null)).ToArray();
        var root = new SessionRow(Parent, false, null);
        var grouped = Assert.Single(Navigator.GroupConversations([root, .. rows], null));
        Assert.Equal($"{size} repositories · Completed", grouped.SidebarLabel);
        Assert.Equal(size - 1, Navigator.GroupConversations(rows, null).Count());
        Assert.Equal(2, Navigator.GroupConversations([root, .. rows], "child-1").Count());
        var failure = rows[0] with { Session = rows[0].Session with { State = "failed" } };
        Assert.Contains(failure, Navigator.GroupConversations([root, failure], null));
    }

    [Fact]
    public void ResponseLinksRequireACanonicalGitHubDestinationAndAnExactVisibleLabel()
    {
        const string url = "https://github.com/example/calendar-api/pull/42";
        const string label = "example/calendar-api #42";
        Assert.Equal(url, PublicationAction.MarkdownPullRequest(url, label)?.AbsoluteUri);
        Assert.Null(PublicationAction.MarkdownPullRequest(url, "example/calendar-api #43"));
        Assert.Null(PublicationAction.MarkdownPullRequest(url, "example/other #42"));
        Assert.Null(PublicationAction.MarkdownPullRequest(url + "?x", label));
        Assert.Null(PublicationAction.MarkdownPullRequest("https://github.com.evil.test/example/calendar-api/pull/42", label));
    }

    [Fact]
    public void RefreshCanUpdateChildTasksWithoutChangingTheParentVersion()
    {
        var workbench = new WorkbenchViewModel();
        workbench.Accept(Parent);
        Assert.False(workbench.Related.Visible);
        workbench.Accept(Parent with { RelatedTasks = [Task] });
        Assert.Equal("1 needs attention · 1 active · 1 pull request", workbench.Related.Progress);
        var other = Task with { Id = "other", NeedsInput = false, Checks = ["failed"], PullRequest = null };
        workbench.Accept(Parent with { RelatedTasks = [Task, other] });
        Assert.Equal("3 repositories", workbench.Related.Title);
        Assert.Equal("2 need attention · 2 active · 1 pull request", workbench.Related.Progress);
        Assert.Equal(["Completed", "Needs you", "Checks failed"], workbench.Related.Rows.Select(row => row.Status));
        Assert.Equal("PR #31 · Draft", workbench.Related.Rows[1].PullRequestTitle);
        Assert.Null(Assert.Single(workbench.Sessions).RelatedTasks);
        workbench.Accept(Parent with { RelatedTasks = [Task with { State = "review", NeedsInput = false }] });
        Assert.Equal("Completed", Assert.Single(workbench.Related.Rows, row => !row.IsCurrent).Status);
        workbench.ClearSelection();
        Assert.False(workbench.Related.Visible);
    }

    [Fact]
    public void TheSelectedRepositoryShowsItsReviewAndIsSearchableWithItsChildren()
    {
        var parent = Parent with
        {
            TargetId = "calendar", Github = true, Destination = "github.com/sample/calendar",
            PullRequest = "https://github.com/sample/calendar/pull/8", PullRequestReady = true,
            Review = new("r1", "", false, [new("Build", "passed", "")], [new("x", "M")]),
            RelatedTasks = Enumerable.Range(1, 15).Select(number => Task with
            {
                Id = $"child-{number}", TargetId = $"repo-{number}", Repository = $"Repository {number}",
                PullRequest = null
            }).ToArray()
        };
        var group = new RelatedRepositories(parent);
        Assert.True(group.Searchable);
        var primary = Assert.Single(group.Rows, item => item.IsCurrent);
        Assert.Equal("PR #8 · Ready for review", primary.PullRequestTitle);
        Assert.Equal("Completed · 1 changed file · Checks passed", primary.Summary);
        Assert.True(primary.HasChecks);
        Assert.Equal(parent.PullRequest, primary.VerifiedLink(parent)?.AbsoluteUri);
        Assert.Equal(primary, Assert.Single(group.Find("docker")));
        Assert.Equal(primary, Assert.Single(group.Find("#8")));
        Assert.Equal(15, group.Find("feature/cards").Length);
        Assert.Empty(group.Find("missing repository"));
        Assert.Equal(16, group.Find("").Length);
    }

    [Fact]
    public void StaleWorktreeOnlyInvalidatesTheSelectedRepository()
    {
        var model = new WorkbenchViewModel();
        model.Accept(Parent with
        {
            Review = new("r1", "", false, [new("Tests", "passed", "")]),
            RelatedTasks = [Task with { State = "review", NeedsInput = false, Checks = ["passed"] }]
        });
        model.SetPrimaryWorktreeStale(true);
        Assert.Equal("1 needs attention · 1 pull request", model.Related.Progress);
        Assert.Equal("Verify worktree", model.Related.Rows[0].Summary);
        Assert.True(model.Related.Rows[0].HasChecks);
        Assert.Equal("Completed · Checks passed", model.Related.Rows[1].Summary);
        model.SetPrimaryWorktreeStale(false);
        Assert.Equal("Completed · Checks passed", model.Related.Rows[0].Summary);
        Assert.Equal("1 pull request", model.Related.Progress);
    }

    [Fact]
    public void PartialReviewsNeedAttentionAndNeverClaimAnExactFileCount()
    {
        var group = new RelatedRepositories(Parent with
        {
            RelatedTasks = [Task with { State = "review", NeedsInput = false, ChangedFiles = 2, Truncated = true,
                Checks = ["incomplete"], PullRequest = null }]
        });
        Assert.Equal("1 needs attention", group.Progress);
        Assert.Equal("Checks incomplete · Incomplete diff", group.Rows[1].Summary);
    }

    [Fact]
    public void ChildLinksNeedAnExactFreshAuthorizedSessionAndDestination()
    {
        var invalid = Task with { Id = "invalid", PullRequest = "https://example.org/other" };
        var tasks = new RelatedRepositories(Parent with
        {
            RelatedTasks = [Task, Task, Task with { Id = "parent" }, Task with { Id = "../bad" }, invalid]
        });
        Assert.Equal(3, tasks.Rows.Length);
        Assert.False(tasks.Rows[2].HasPullRequest);
        var row = tasks.Rows[1];
        var child = Parent with
        {
            Id = Task.Id, TargetId = Task.TargetId, Github = true,
            PullRequest = Task.PullRequest, Destination = "github.com/sample/widgets"
        };
        Assert.Equal(child.PullRequest, row.VerifiedLink(child)?.AbsoluteUri);
        Assert.Null(row.VerifiedLink(child with { TargetId = "different" }));
        Assert.Null(row.VerifiedLink(child with { Version = 1 }));
        Assert.Null(row.VerifiedLink(child with { PullRequest = "https://github.com/sample/widgets/pull/32" }));
        Assert.Null(row.VerifiedLink(child with { Destination = "github.com/sample/other" }));
    }
}
