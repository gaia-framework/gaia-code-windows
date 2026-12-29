using Gaia.Sdk.Code;
using GaiaCode.Models;
using Xunit;

namespace GaiaCode.Tests.Editor;

public sealed class FilePageTests
{
    [Fact]
    public async Task NewPeersOnlyFetchOnePageAndReuseCursorsForBack()
    {
        List<string?> requests = [];
        Task<CodeTree> Fetch(string q, string? cursor, CancellationToken token)
        {
            requests.Add(cursor);
            Assert.Equal("dir", q);
            return Task.FromResult(cursor switch
            {
                null => new CodeTree(["dir/one"]) { Next = "opaque+1" },
                "opaque+1" => new CodeTree(["dir/two"]) { Next = "opaque+2" },
                _ => new CodeTree(["dir/three"])
            });
        }
        var first = await new FilePage().LoadAsync("dir", 0, Fetch);
        var next = await first.LoadAsync("dir", 1, Fetch);
        var last = await next.LoadAsync("dir", 1, Fetch);
        Assert.False(last.HasNext);
        Assert.Equal("Page 3 · 1 file", last.Summary);
        var back = await last.LoadAsync("dir", -1, Fetch);
        Assert.Equal("dir/two", Assert.Single(back.Files));
        Assert.Equal([null, "opaque+1", "opaque+2", "opaque+1"], requests);
        await Assert.ThrowsAsync<ArgumentException>(() => back.LoadAsync("other", 1, Fetch));
        await Assert.ThrowsAsync<InvalidDataException>(() => last.LoadAsync("dir", -1,
            (_, _, _) => Task.FromResult(new CodeTree(["dir"]) { Next = "opaque+1" })));
    }

    [Fact]
    public async Task LargeLegacyListingUsesBoundedLocalPagesAndCaseInsensitiveSearch()
    {
        var paths = Enumerable.Range(0, 100_000).Select(n => $"docs/a/{n:D6}.md")
            .Append("source/deep/feature/Photo + Color.cs").ToArray();
        int calls = 0;
        Task<CodeTree> Fetch(string query, string? cursor, CancellationToken token)
        {
            calls++;
            return Task.FromResult(new CodeTree(paths));
        }
        var first = await new FilePage().LoadAsync("", 0, Fetch);
        Assert.Equal(250, first.Files.Length);
        Assert.Single(first.Roots);
        var second = await first.LoadAsync("", 1, Fetch);
        Assert.Equal("docs/a/000250.md", second.Files[0]);
        var found = await second.LoadAsync("PHOTO + color", 0, Fetch);
        Assert.Equal(paths.Last(), Assert.Single(found.Files));
        Assert.Empty(found.Roots);
        var hit = Assert.Single(found.Matches);
        Assert.Equal("Photo + Color.cs", hit.Name);
        Assert.Equal("source/deep/feature", hit.Folder);
        Assert.Equal("Repository root", new FileMatch("README.md").Folder);
        Assert.False(found.HasNext || found.HasPrevious);
        Assert.Equal("No matching paths", (await found.LoadAsync("none", 0, Fetch)).Summary);
        Assert.Equal(1, calls);

        var partial = await new FilePage().LoadAsync("DOCS", 0, Fetch);
        var later = await partial.LoadAsync("DOCS", 1, Fetch);
        Assert.Equal("docs/a/000250.md", later.Files[0]);
        Assert.Equal(2, calls);
        var canceled = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => partial.LoadAsync("", 0, Fetch, canceled));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void FileTreeKeepsCaseAndIgnoresMalformedRoots()
    {
        var tree = FolderItem.Build(["src/a", "src/A", "tests/sub/f", "src/../x", "/outside", "README"]);
        Assert.Equal(3, tree.Length);
        Assert.Equal(2, tree[0].Children.Length);
        Assert.Equal("tests/sub/f", tree[1].Children[0].Children[0].Path);
        Assert.Equal("README", tree[2].Path);
    }
}
