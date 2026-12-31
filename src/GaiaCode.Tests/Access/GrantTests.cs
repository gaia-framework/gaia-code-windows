using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Access;

public sealed class GrantTests
{
    private static readonly LocalGrant Sample = new(
        @"C:\Apps\gaia-local-agent.exe", @"C:\Data\private\code.json", "example", false,
        @"D:\My repo", "feature/topic", @"D:\Private worktrees");

    [Fact]
    public void GrantsUseExactArgumentValuesWithoutShellConcatenation()
    {
        var check = "node --test \"a b\"";
        var image = "node@sha256:" + new string('a', 64);
        var command = Sample with { Check = check, Image = image };
        Assert.Equal(["--code-config", Sample.Config, "--code-grant", "example", "--repository", Sample.Repository,
            "--branch", Sample.Branch, "--worktrees", Sample.Worktrees, "--check", check, "--image", image], command.Arguments());
        Assert.DoesNotContain("--check", Sample.Arguments());
        Assert.DoesNotContain("--github-repository", command.Arguments());
        var export = command with { GitHubRepository = "sample/calendar" };
        Assert.Equal(["--github-repository", "sample/calendar"], export.Arguments().TakeLast(2));
        Assert.DoesNotContain("--github-repository", (export with { Revoke = true }).Arguments());
        Assert.Equal(["--code-config", Sample.Config, "--code-revoke", "example"], (command with { Revoke = true }).Arguments());
    }

    [Fact]
    public void ParentFolderRequiresAnExactReviewedPreviewBeforeApplying()
    {
        if (!OperatingSystem.IsWindows()) return;
        var command = Sample with { Folder = true, Handle = "", Branch = "" };
        Assert.Equal(["--code-config", Sample.Config, "--code-folder", Sample.Repository, "--worktrees", Sample.Worktrees],
            command.Arguments());
        var row = new FolderRepository("calendar", "Calendar", @"D:\My repo\calendar", "main", "available", false);
        var preview = new FolderReport(1, command.Repository, "grant", false, new string('a', 64), [row]);
        Assert.True(preview.CanApply);
        Assert.Equal(["--apply", "--expected-preview", preview.PreviewHash], command.FolderArguments(preview).TakeLast(3));
        Assert.Throws<InvalidOperationException>(() => command.FolderArguments(preview with { Folder = @"D:\Another" }));
        Assert.Throws<InvalidOperationException>(() => command.FolderArguments(preview with { Operation = "revoke" }));
        Assert.Throws<InvalidOperationException>(() => command.FolderArguments(preview with { PreviewHash = "bad" }));
        Assert.Throws<InvalidOperationException>(() => command.FolderArguments(preview with { Applied = true }));
        Assert.Throws<InvalidOperationException>(() => command.FolderArguments(preview with { Repositories = [] }));
        var remove = command with { Revoke = true };
        Assert.Equal(["--code-config", Sample.Config, "--code-folder", Sample.Repository, "--revoke"], remove.Arguments());
        var existing = row with { Status = "existing" };
        var revocation = preview with { Operation = "revoke", Repositories = [existing] };
        Assert.False(revocation.CanApply);
        Assert.True((revocation with { Repositories = [existing with { Owned = true }] }).CanApply);
    }

    [Fact]
    public void PrivateConfigAndWorktreesCannotBeNestedUnderRepository()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("gaia-views-");
        var executable = Path.Combine(root.FullName, "test.exe");
        var repo = root.CreateSubdirectory("repository");
        var trees = root.CreateSubdirectory("worktrees");
        try
        {
            File.WriteAllBytes(executable, []);
            var request = Sample with
            {
                Executable = executable,
                Config = Path.Combine(root.FullName, "config.json"),
                Repository = repo.FullName,
                Worktrees = trees.FullName
            };
            Assert.Null(request.Validate());
            var folder = request with { Folder = true, Branch = "", Handle = "" };
            Assert.Null(folder.Validate());
            Assert.NotNull((folder with { GitHubRepository = "sample/calendar" }).Validate());
            Assert.NotNull((folder with { Repository = root.FullName }).Validate());
            Assert.NotNull((folder with { Worktrees = repo.FullName }).Validate());
            Assert.NotNull((request with { Config = Path.Combine(repo.FullName, "secret.json") }).Validate());
            Assert.NotNull((request with { Worktrees = repo.FullName }).Validate());
            Assert.NotNull((request with { Handle = "--code-revoke" }).Validate());
            Assert.NotNull((request with { Branch = "--help" }).Validate());
            Assert.NotNull((request with { Branch = "qa/review..test" }).Validate());
            Assert.NotNull((request with { Branch = "fix/bad.lock" }).Validate());
            Assert.NotNull((request with { Handle = "bad.name" }).Validate());
            Assert.NotNull((request with { Handle = new string('a', 64) }).Validate());
            Assert.NotNull((request with { Check = "node --test", Image = "node:latest" }).Validate());
            Assert.NotNull((request with { GitHubRepository = "sample/calendar" }).Validate());
            var hosted = request with
            {
                GitHubRepository = "sample/calendar",
                Check = "node --test",
                Image = "node@sha256:" + new string('a', 64)
            };
            Assert.Null(hosted.Validate());
            foreach (var bad in new[] { "https://github.com/sample/calendar", "sample/calendar.git", "sample/../other", "--image" })
                Assert.NotNull((hosted with { GitHubRepository = bad }).Validate());
            Assert.NotNull((request with { Revoke = true }).Validate());
        }
        finally
        {
            File.Delete(executable);
            repo.Delete();
            trees.Delete();
            root.Delete();
        }
    }
}
