using Markdig.Syntax;

namespace GaiaCode.Services;

/// <summary>Extracts verbatim source from a complete, top-level Markdown code fence.</summary>
public static class ReplySnippet
{
    public static string? Extract(string source, FencedCodeBlock fence)
    {
        if (fence.ClosingFencedCharCount < fence.OpeningFencedCharCount)
            return null;

        // Markdig's rendered lines normalize line endings and may strip indentation.
        // Its source span includes both delimiters. Omit only their adjacent line breaks.
        var raw = source.AsSpan(fence.Span.Start, fence.Span.Length);
        var first = raw.IndexOfAny('\r', '\n');
        var last = raw.LastIndexOfAny('\r', '\n');
        if (first < 0 || last <= first)
            return "";

        var start = first + (raw[first..].StartsWith("\r\n") ? 2 : 1);
        var end = last > 0 && raw[last] == '\n' && raw[last - 1] == '\r' ? last - 1 : last;
        return start >= end ? "" : raw[start..end].ToString();
    }
}
