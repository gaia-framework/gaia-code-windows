using AngleSharp.Html.Parser;
using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Editor;

public class DocumentPreviewTests
{
    [Fact]
    public async Task RootHtmlCanReadRootStylesThroughTheWorkspaceOnly()
    {
        const string source = """
            <link rel="stylesheet" href="/style.css?v=1">
            <link rel="stylesheet" href="//cdn.test/remote.css">
            <link rel="stylesheet" href="/%2e%2e/outside.css">
            <link rel="stylesheet" href="/%2f%2fcdn.test/bypass.css">
            <link rel="stylesheet" href="/C:/windows.css">
            <div id="root"></div><script type="module" src="/main.tsx"></script>
            """;
        var fetched = new List<string>();
        Task<string?> Read(string path)
        {
            fetched.Add(path);
            return Task.FromResult<string?>("body{background:#fff}");
        }

        var preview = await DocumentPreview.RenderAsync("index.html", source, true, Read, default);
        Assert.Equal(["style.css"], fetched);
        Assert.Contains("background:#fff", preview.Html);
        Assert.Contains("Choose Run app", preview.Html);
        Assert.DoesNotContain("main.tsx", preview.Html);
        fetched.Clear();
        await DocumentPreview.RenderAsync("docs/index.html", source, true, Read, default);
        Assert.Empty(fetched);
    }

    [Fact]
    public async Task ScriptOnlyPagesExplainHowToRunTheAppWithoutExecutingTheSource()
    {
        var preview = await DocumentPreview.RenderAsync("index.html",
            "<div id='root'></div><script type='module' src='src/main.js'></script>", true,
            _ => Task.FromResult<string?>(null), default);
        Assert.Contains("Choose Run app", preview.Html);
        Assert.DoesNotContain("main.js", preview.Html);
    }

    [Theory]
    [InlineData("Guide.MD")]
    [InlineData("guide.markdown")]
    [InlineData("guide.mdown")]
    [InlineData("docs/guide.mkd")]
    [InlineData("guides/demo.MDX")]
    public async Task RendersMarkdownFromSupportedPathsWithoutExecutingComponents(string path)
    {
        Assert.True(DocumentPreview.Supports(path));
        var preview = await DocumentPreview.RenderAsync(path,
            "# Setup\n\n**Instructions**\n\n<InstallButton />\n\n<script>doWork()</script>", false,
            _ => throw new InvalidOperationException(), default);
        var parser = new HtmlParser();
        var document = await parser.ParseDocumentAsync(preview.Html);
        Assert.Equal("Setup", document.QuerySelector("h1")!.TextContent);
        Assert.Equal("Instructions", document.QuerySelector("strong")!.TextContent);
        Assert.Null(document.QuerySelector("script"));
        if (path.EndsWith(".mdx", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Null(document.QuerySelector("installbutton"));
            Assert.Contains("<InstallButton />", document.Body!.TextContent);
        }
    }

    [Fact]
    public async Task RendersGfmAndOnlyMapsRepositoryLinks()
    {
        const string source = """
            # Checks

            | Step | Result |
            | ---- | ------ |
            | Run  | **Passed** |

            - [x] ~~Pending~~

            ```csharp
            Console.WriteLine(1);
            ```

            [Guide](../manual/read%20me.md#heading) [External](https://example.org/)
            """;
        var preview = await DocumentPreview.RenderAsync("docs/checks.md", source, true,
            _ => throw new InvalidOperationException(), default);
        var parser = new HtmlParser();
        var page = await parser.ParseDocumentAsync(preview.Html);
        Assert.NotNull(page.QuerySelector("table tbody td strong"));
        Assert.NotNull(page.QuerySelector("input[disabled][checked]"));
        Assert.NotNull(page.QuerySelector("del"));
        Assert.NotNull(page.QuerySelector("pre code"));
        var link = Assert.Single(preview.Links);
        Assert.Equal(new DocumentLink("manual/read me.md", "heading"), link.Value);
        Assert.Equal(link.Key, Assert.Single(page.QuerySelectorAll("a[href]")).GetAttribute("href"));
    }

    [Fact]
    public async Task PreservesStylesWithoutActiveMarkupOrExternalNavigation()
    {
        const string source = """
            <meta http-equiv="refresh" content="0;url=https://example.org">
            <base href="https://example.org/"><link rel="stylesheet" href="ui.css">
            <script>window.alert('example')</script>
            <h1 onclick="action()" style="color: blue">Hello</h1>
            <form action="/submit"><input name="message"><button>Send</button></form>
            <iframe src="https://example.org/"></iframe>
            <img src="https://example.org/logo.png" alt="Logo">
            """;
        var preview = await DocumentPreview.RenderAsync("docs/home.html", source, false, path =>
        {
            Assert.Equal("docs/ui.css", path);
            return Task.FromResult<string?>("h1{padding:1em}");
        }, default);
        var parser = new HtmlParser();
        var page = await parser.ParseDocumentAsync(preview.Html);
        Assert.Null(page.QuerySelector("script,iframe,link,base,[src],[onclick],[action],input,meta[http-equiv=refresh]"));
        Assert.Equal("h1{padding:1em}", page.QuerySelector("style")!.TextContent);
        Assert.Equal("color: blue", page.QuerySelector("h1")!.GetAttribute("style"));
        var csp = page.QuerySelector("meta[http-equiv=Content-Security-Policy]")!.GetAttribute("content");
        Assert.Equal(DocumentPreview.Policy, csp);
        Assert.Contains("default-src 'none'", csp);
    }

    [Fact]
    public async Task HeadingsHaveUniqueIdsAndLinksPreserveTheirFragments()
    {
        const string source = """
            # Test results

            [Results](#test-results) · [Again](guide.md#test-results-1) · [External](https://example.org/#s)

            ## Test results

            [Guide](report.html#step%202)
            """;
        var preview = await DocumentPreview.RenderAsync("docs/guide.md", source, true,
            _ => throw new InvalidOperationException(), default);
        var page = await new HtmlParser().ParseDocumentAsync(preview.Html);
        Assert.Equal("test-results", page.QuerySelector("h1")?.Id);
        Assert.Equal("test-results-1", page.QuerySelector("h2")?.Id);
        Assert.Equal(["#test-results", "#test-results-1"], page.QuerySelectorAll("a[href^='#']")
            .Select(link => link.GetAttribute("href")!).ToArray());
        Assert.Equal(new DocumentLink("docs/report.html", "step 2"), Assert.Single(preview.Links).Value);
    }

    [Fact]
    public async Task ResolvesLocalHtmlFragmentsWithoutPromotingOtherUrlsToLinks()
    {
        const string source = """
            <a href="#chapter%202">Go</a><section id="chapter 2">Details</section>
            <a href="../docs/guide.md?view=preview#heading">Guide</a>
            <a href="https://example.org/#chapter">External</a>
            <a href="#status%0A">Malformed</a>
            """;
        var preview = await DocumentPreview.RenderAsync("docs/report.html", source, true,
            _ => throw new InvalidOperationException(), default);
        var page = await new HtmlParser().ParseDocumentAsync(preview.Html);
        Assert.Equal("chapter 2", page.QuerySelector("section")?.Id);
        Assert.Equal("#chapter%202", page.QuerySelector("a")?.GetAttribute("href"));
        Assert.Equal(2, page.QuerySelectorAll("a[href]").Length);
        Assert.Equal(new DocumentLink("docs/guide.md", "heading"), Assert.Single(preview.Links).Value);
    }

    [Fact]
    public async Task RendersLargeMarkdownTableWithoutTruncatingTheFinalRow()
    {
        var source = "# Results\n\n| Result | Detail | Status |\n| --- | --- | --- |\n" +
            string.Concat(Enumerable.Repeat("| **OK** | ~~old~~ | é |\n", 8400)) + "| Final | 8401 | Done |\n";
        var preview = await DocumentPreview.RenderAsync("large.md", source, true,
            _ => throw new InvalidOperationException(), default);
        Assert.Contains("<td>Final</td>", preview.Html);
        Assert.Contains("<td>8401</td>", preview.Html);
        Assert.Equal(1, preview.Html.AsSpan().Count("<thead>"));
        Assert.DoesNotContain("gaia-table-", preview.Html);
    }

    [Fact]
    public async Task PreservesLargeFencedPipeExamplesAsCode()
    {
        var sample = "| Left | Right |\r\n| --- | --- |\r\n" +
            string.Concat(Enumerable.Repeat("| 1 | 2 |\r\n", 900));
        var preview = await DocumentPreview.RenderAsync("guide.md", $"```markdown\r\n{sample}```", true,
            _ => throw new InvalidOperationException(), default);
        var page = await new HtmlParser().ParseDocumentAsync(preview.Html);
        Assert.Null(page.QuerySelector("table"));
        Assert.Equal(sample.ReplaceLineEndings("\n"), page.QuerySelector("pre code")!.TextContent);
    }

    [Fact]
    public async Task WorkspaceLinkKeysAreScopedToOnePreview()
    {
        var first = await DocumentPreview.RenderAsync("file.md", "[One](one.md)", true,
            _ => throw new InvalidOperationException(), default);
        var next = await DocumentPreview.RenderAsync("file.md", "[Two](two.md)", true,
            _ => throw new InvalidOperationException(), default);
        Assert.False(next.Links.ContainsKey(Assert.Single(first.Links).Key));
    }

    [Fact]
    public async Task RepeatedStylesheetIsFetchedAndInlinedOnlyOnce()
    {
        var source = string.Concat(Enumerable.Repeat("<link rel='stylesheet' href='theme.css'>", 80));
        int reads = 0;
        var preview = await DocumentPreview.RenderAsync("index.html", source, false, _ =>
        {
            reads++;
            return Task.FromResult<string?>("body{margin:0}");
        }, default);
        Assert.Equal(1, reads);
        var page = await new HtmlParser().ParseDocumentAsync(preview.Html);
        Assert.Single(page.QuerySelectorAll("style"));
    }

    [Fact]
    public async Task SwitchingDocumentsCancelsRemainingStyleReads()
    {
        const string source = """
            <link rel="stylesheet" href="one.css">
            <link rel="stylesheet" href="two.css">
            """;
        using var pending = new CancellationTokenSource();
        var reads = new List<string>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DocumentPreview.RenderAsync("docs/report.html", source, true, path =>
            {
                reads.Add(path);
                pending.Cancel();
                return Task.FromResult<string?>("body{margin:0}");
            }, pending.Token));
        Assert.Equal(["docs/one.css"], reads);
    }

    [Fact]
    public async Task LimitsLocalStylesheetLoadsAndBytes()
    {
        var paths = new List<string>();
        var source = string.Join("", Enumerable.Range(0, 9).Select(i => $"<link rel='stylesheet' href='{i}.css'>"));
        var preview = await DocumentPreview.RenderAsync("index.htm", source, true, path =>
        {
            paths.Add(path);
            return Task.FromResult<string?>(new string(' ', 96 * 1024) + "/* " + path + " */");
        }, default);
        Assert.Equal(4, paths.Count);
        Assert.Contains("1.css", preview.Html);
        Assert.DoesNotContain("2.css", preview.Html);
    }

    [Theory]
    [InlineData("../../outside")]
    [InlineData("/absolute/file")]
    [InlineData("//example.org/style.css")]
    [InlineData("file:///outside")]
    [InlineData("https://example.org/")]
    [InlineData("%2e%2e/%2E%2E/outside")]
    [InlineData("C:%5Coutside")]
    [InlineData("data:text/plain,hello")]
    [InlineData("#fragment")]
    public void RejectsNonRepositoryTargets(string href)
    {
        Assert.Null(DocumentPreview.RelativeFile("docs/index.html", href));
    }
}
