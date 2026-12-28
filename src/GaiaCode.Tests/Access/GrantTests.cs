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
        Assert.Equal(["--code-config", Sample.Config, "--code-revoke", "example"], (command with { Revoke = true }).Arguments());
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
            using (File.Create(executable)) { }
            var request = Sample with
            {
                Executable = executable,
                Config = Path.Combine(root.FullName, "config.json"),
                Repository = repo.FullName,
                Worktrees = trees.FullName
            };
            Assert.Null(request.Validate());
            Assert.NotNull((request with { Config = Path.Combine(repo.FullName, "secret.json") }).Validate());
            Assert.NotNull((request with { Worktrees = repo.FullName }).Validate());
            Assert.NotNull((request with { Handle = "--code-revoke" }).Validate());
            Assert.NotNull((request with { Branch = "--help" }).Validate());
            Assert.NotNull((request with { Branch = "qa/review..test" }).Validate());
            Assert.NotNull((request with { Branch = "fix/bad.lock" }).Validate());
            Assert.NotNull((request with { Handle = "bad.name" }).Validate());
            Assert.NotNull((request with { Handle = new string('a', 64) }).Validate());
            Assert.NotNull((request with { Check = "node --test", Image = "node:latest" }).Validate());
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
