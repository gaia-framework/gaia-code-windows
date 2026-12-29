using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Text;

namespace GaiaCode.Services;

internal static class MarkdownRenderer
{
    private static MarkdownPipelineBuilder Syntax() => new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseTaskLists()
        .UseEmphasisExtras()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .UseAutoLinks();

    private static readonly MarkdownPipeline Pipeline = Syntax().Build();
    private static readonly MarkdownPipeline StaticMdx = Syntax().DisableHtml().Build();
    private static readonly MarkdownPipeline Blocks = BlockSyntax();

    private static MarkdownPipeline BlockSyntax()
    {
        var builder = new MarkdownPipelineBuilder();
        builder.InlineParsers.Clear();
        return builder.Build();
    }

    // Large, flat pipe tables can exhaust Markdig's inline depth budget. Parse them in
    // groups with a repeated header and rejoin the rows before rendering. Keep the
    // nesting guard intact for actual nested syntax and leave code fences untouched.
    internal static string Render(string path, string text, CancellationToken token)
    {
        var pipeline = path.EndsWith(".mdx", StringComparison.OrdinalIgnoreCase) ? StaticMdx : Pipeline;
        if (text.AsSpan().Count('|') < 512)
            return Markdown.ToHtml(text, pipeline);

        string marker = $"gaia-table-{Guid.NewGuid():N}";
        var split = new StringBuilder(text.Length);
        var start = 0;
        foreach (var block in Markdown.Parse(text, Blocks))
        {
            token.ThrowIfCancellationRequested();
            if (TableLines(block, text) is not { } lines) continue;
            split.Append(text, start, block.Span.Start - start);
            start = block.Span.End + 1;
            AppendTable(split, lines, marker);
        }
        if (start == 0) return Markdown.ToHtml(text, pipeline);
        split.Append(text, start, text.Length - start);
        var document = Markdown.Parse(split.ToString(), pipeline);
        return RejoinTables(document, marker, token) ? document.ToHtml(pipeline) : Markdown.ToHtml(text, pipeline);
    }

    private static bool RejoinTables(MarkdownDocument document, string marker, CancellationToken token)
    {
        for (int i = 1; i + 1 < document.Count;)
        {
            token.ThrowIfCancellationRequested();
            if (document[i] is not ParagraphBlock { Inline.FirstChild: LiteralInline inline } ||
                inline.Content.ToString() != marker)
            {
                i++;
                continue;
            }
            if (document[i - 1] is not Table first || document[i + 1] is not Table more)
                return false;

            var rows = more.Skip(1).ToArray();
            for (var j = more.Count - 1; j > 0; j--) more.RemoveAt(j);
            foreach (var row in rows) first.Add(row);
            document.RemoveAt(i + 1);
            document.RemoveAt(i);
        }
        return true;
    }

    private static string[]? TableLines(Block block, string text)
    {
        if (block is not ParagraphBlock || block.Span.Length < 512) return null;
        var span = text.AsSpan(block.Span.Start, block.Span.Length);
        if (span.Count('|') < 512) return null;
        var lines = span.ToString().ReplaceLineEndings("\n").Split('\n');
        if (lines.Length < 4 || !lines[0].Contains('|') || !Separator(lines[1]) ||
            lines.Skip(2).Any(line => !line.Contains('|'))) return null;

        // Repeating a disproportionately long header could otherwise amplify a small document.
        if (lines[0].Length + lines[1].Length > 4096) return null;
        return lines;
    }

    private static void AppendTable(StringBuilder split, string[] lines, string marker)
    {
        var header = lines[0] + "\n" + lines[1];
        split.Append(header);
        int pipes = 0;
        foreach (var row in lines.Skip(2))
        {
            if (pipes >= 512)
            {
                split.Append("\n\n").Append(marker).Append("\n\n").Append(header);
                pipes = 0;
            }
            split.Append('\n').Append(row);
            pipes += row.AsSpan().Count('|');
        }
    }

    private static bool Separator(string row)
    {
        var cells = row.Trim().Trim('|').Split('|');
        return cells.Length > 0 && cells.All(cell =>
        {
            var line = cell.Trim().Trim(':');
            return line.Length > 0 && line.All(c => c == '-');
        });
    }
}
