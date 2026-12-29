using GaiaCode.Models;
using Xunit;

namespace GaiaCode.Tests.Editor;

public sealed class OpenDocumentTests
{
    [Fact]
    public void SearchIncludesEveryOpenPathAndKeepsDirtyTabsFirst()
    {
        var files = Enumerable.Range(1, 512)
            .Select(i => new OpenDocument($"src/{i}/README.md", i % 2 == 0))
            .ToArray();
        var results = OpenDocument.Search(files, "");
        Assert.Equal(files.Length, results.Length);
        Assert.All(results.Take(256), file => Assert.True(file.Modified));
        Assert.All(results.Skip(256), file => Assert.False(file.Modified));
        Assert.Equal(files[^1], Assert.Single(OpenDocument.Search(files, " SRC/512/readme ")));
        Assert.Empty(OpenDocument.Search(files, "unknown"));
    }

    [Fact]
    public void SameBasenamesRemainDistinctEvenWithDifferentPathCase()
    {
        var paths = new[] { "Guide.md", "docs/Guide.md", "DOCS/Guide.md" };
        var entries = paths.Select(path => new OpenDocument(path, path == "docs/Guide.md"));
        var results = OpenDocument.Search(entries, "guide.md");
        Assert.Equal("Guide.md  • Unsaved", results[0].Name);
        Assert.Equal("docs", results[0].Folder);
        Assert.Contains(results, entry => entry.Folder == "DOCS");
        Assert.Contains(results, entry => entry.Folder == "Repository root");
    }
}
