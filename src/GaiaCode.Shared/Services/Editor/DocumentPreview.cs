using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using System.Text;

namespace GaiaCode.Services;

public sealed record DocumentLink(string Path, string? Fragment);

public sealed record DocumentPreview(string Html, IReadOnlyDictionary<string, DocumentLink> Links)
{
    private const string Style = "style";
    private const string AriaLabel = "aria-label";

    public const string Policy = "default-src 'none'; script-src 'none'; style-src 'unsafe-inline'; " +
        "form-action 'none'; base-uri 'none'; object-src 'none'; frame-src 'none'; " +
        "connect-src 'none'; worker-src 'none'";

    public static bool IsHtml(string path) => Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm";

    public static bool Supports(string path) => IsHtml(path) ||
        Path.GetExtension(path).ToLowerInvariant() is ".md" or ".mdown" or ".markdown" or ".mkd" or ".mdx";

    public static string? RelativeFile(string path, string? href)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;

        var relative = href.Trim();
        var separator = relative.IndexOfAny(['#', '?']);
        var link = Uri.UnescapeDataString(separator < 0 ? relative : relative[..separator]);
        if (link.Length == 0 || link[0] == '/' || link.IndexOfAny([':', '\\', '?', '#', '%']) >= 0 ||
            link.Any(char.IsControl))
            return null;

        return ResolveRelativePath(path, link);
    }

    private static string? ResolveRelativePath(string path, string link)
    {
        var parts = path.Split('/').SkipLast(1).ToList();
        foreach (var part in link.Split('/'))
        {
            if (part is "." or "") continue;
            if (part == "..")
            {
                if (parts.Count == 0) return null;
                parts.RemoveAt(parts.Count - 1);
            }
            else
            {
                if (part != part.Trim() || part.EndsWith('.')) return null;
                parts.Add(part);
            }
        }

        return parts.Count == 0 ? null : string.Join('/', parts);
    }

    private static DocumentLink? ResolveLink(string path, string? href)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        href = href.Trim();
        var parts = href.Split('#', 2);
        var target = href.StartsWith('#') ? path : RelativeFile(path, parts[0]);
        if (target == null) return null;
        string? fragment = parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : null;
        if (fragment?.Any(char.IsControl) == true) return null;
        return new DocumentLink(target, fragment);
    }

    private sealed record Source(IDocument Page, Dictionary<string, IElement> Sheets);

    private static Source Parse(string path, string text, CancellationToken token)
    {
        // Bare AngleSharp parser, without a browsing context, loaders or a script engine.
        // MDX is text only. JSX components, expressions and imports are never evaluated.
        var parser = new HtmlParser(new HtmlParserOptions { IsScripting = false });
        var markdown = !IsHtml(path);
        var page = parser.ParseDocument(markdown ? MarkdownRenderer.Render(path, text, token) : text);
        token.ThrowIfCancellationRequested();
        var hasScripts = !markdown && page.QuerySelector("script") != null;

        foreach (var node in page.QuerySelectorAll("script,base,meta,iframe,frame,frameset,embed,object,template," +
            "noscript,portal,svg,math,video,audio,source,track,applet,textarea,select,canvas"))
            node.Remove();

        if (markdown)
            foreach (var style in page.QuerySelectorAll(Style)) style.Remove();

        if (hasScripts && page.Body is { } body && string.IsNullOrWhiteSpace(body.TextContent) &&
            body.QuerySelector("img,button,input,hr") == null)
        {
            var note = page.CreateElement("p");
            note.TextContent = "This page needs JavaScript. Choose Run app if your workspace supports it.";
            note.SetAttribute(Style, "font: 15px/1.5 system-ui; padding: 24px; text-align: center");
            body.AppendChild(note);
        }

        return new Source(page, CollectStyleSheets(page, path, markdown, token));
    }

    private static Dictionary<string, IElement> CollectStyleSheets(IDocument page, string path, bool markdown,
        CancellationToken token)
    {
        var sheets = new Dictionary<string, IElement>(StringComparer.Ordinal);
        foreach (var node in page.QuerySelectorAll("link"))
        {
            token.ThrowIfCancellationRequested();
            var href = node.GetAttribute("href")?.Trim();
            // A root-level HTML entry has an unambiguous project root. Keep protocol-relative
            // and encoded absolute URLs outside the same bounded workspace reader.
            if (!markdown && !path.Contains('/') && href?.StartsWith('/') == true &&
                !href.StartsWith("//", StringComparison.Ordinal))
                href = href[1..];
            var sheet = RelativeFile(path, href);
            if (!markdown && string.Equals(node.GetAttribute("rel"), "stylesheet", StringComparison.OrdinalIgnoreCase) &&
                sheet != null && sheet.EndsWith(".css", StringComparison.OrdinalIgnoreCase) &&
                (sheets.Count < 4 || sheets.ContainsKey(sheet)))
            {
                // Preserve the last declaration's cascade position without multiplying a large stylesheet.
                if (sheets.TryGetValue(sheet, out var earlier)) earlier.Remove();
                sheets[sheet] = node;
            }
            else node.Remove();
        }
        return sheets;
    }

    public static async Task<DocumentPreview> RenderAsync(string path, string text, bool dark,
        Func<string, Task<string?>> readStyle, CancellationToken token)
    {
        // Keep DOM traversal and serialization away from the dispatcher. Only the authorized
        // stylesheet reads below may use the calling thread's editor and session state.
        var source = await Task.Run(() => Parse(path, text, token), token);
        try
        {
            int budget = 256 * 1024;
            var styles = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pathToSheet in source.Sheets.Keys)
            {
                token.ThrowIfCancellationRequested();
                if (budget == 0) break;
                var css = await readStyle(pathToSheet);
                if (css == null) continue;
                var size = Encoding.UTF8.GetByteCount(css);
                if (size > budget) continue;
                budget -= size;
                styles[pathToSheet] = css;
            }

            return await Task.Run(() => Compose(source, styles, path, dark, token), token);
        }
        finally { source.Page.Dispose(); }
    }

    private static DocumentPreview Compose(Source source, Dictionary<string, string> styles, string path,
        bool dark, CancellationToken token)
    {
        var page = source.Page;
        var markdown = !IsHtml(path);
        var links = new Dictionary<string, DocumentLink>();
        var linkBase = $"https://workspace.invalid/open/{Guid.NewGuid():N}/";
        ApplyStyles(source, styles);

        foreach (var element in page.QuerySelectorAll("*"))
        {
            token.ThrowIfCancellationRequested();
            var target = element.LocalName == "a" ? ResolveLink(path, element.GetAttribute("href")) : null;
            SanitizeElement(element, markdown);

            if (target is not null && target.Path == path && target.Fragment != null)
            {
                // A fragment link scrolls the existing page, retaining the active draft and focus.
                element.SetAttribute("href", "#" + Uri.EscapeDataString(target.Fragment));
            }
            else if (target != null)
            {
                string key = linkBase + links.Count;
                links.Add(key, target);
                element.SetAttribute("href", key);
                element.SetAttribute("title", target.Path);
            }
        }

        if (markdown) FormatMarkdown(page);

        token.ThrowIfCancellationRequested();
        var color = dark ? "dark" : "light";
        var defaults = markdown ? $"<style>:root{{color-scheme:{color}}}{MarkdownStyle}</style>" : "";
        var html = "<!doctype html><html><head><meta charset=\"utf-8\">" +
            $"<meta http-equiv=\"Content-Security-Policy\" content=\"{Policy}\">" +
            "<meta name=\"referrer\" content=\"no-referrer\">" + defaults + (page.Head?.InnerHtml ?? "") + "</head>" +
            (page.Body?.OuterHtml ?? "<body></body>") + "</html>";
        return new DocumentPreview(html, links);
    }

    private static void ApplyStyles(Source source, Dictionary<string, string> styles)
    {
        foreach (var (sheet, link) in source.Sheets)
        {
            if (styles.TryGetValue(sheet, out var css))
            {
                var style = source.Page.CreateElement(Style);
                style.TextContent = css.Replace("<", "\\3c ", StringComparison.Ordinal);
                link.Before(style);
            }
            link.Remove();
        }
    }

    private static void SanitizeElement(IElement element, bool markdown)
    {
        var removed = element.Attributes.Select(attribute => attribute.Name)
            .Where(name => !AllowedAttribute(name, element.LocalName, markdown)).ToArray();
        foreach (var name in removed) element.RemoveAttribute(name);
        if (element.LocalName == "input" && element.GetAttribute("type") != "checkbox")
            element.Remove();
        if (element.LocalName is "button" or "input") element.SetAttribute("disabled", "");
        if (markdown && element.LocalName == "input")
            element.SetAttribute(AriaLabel, element.HasAttribute("checked") ? "Completed task" : "Pending task");
    }

    // No document-defined URLs, handlers, form bindings, focus or navigation targets.
    private static bool AllowedAttribute(string name, string element, bool markdown) =>
        name is "class" or "id" or "title" or "alt" or "lang" or "dir" or "role" or
            "width" or "height" or "align" or "colspan" or "rowspan" or "start" or
            "checked" or "type" or "open" or "disabled" or "datetime" or AriaLabel ||
        name == Style && (!markdown || element is "td" or "th");

    private static void FormatMarkdown(IDocument page)
    {
        foreach (var table in page.QuerySelectorAll("table"))
        {
            var scroll = page.CreateElement("div");
            scroll.ClassName = "table-scroll";
            scroll.SetAttribute("tabindex", "0");
            scroll.SetAttribute("role", "group");
            scroll.SetAttribute(AriaLabel, "Markdown table");
            table.Before(scroll);
            scroll.AppendChild(table);
        }
        foreach (var code in page.QuerySelectorAll("pre"))
        {
            code.SetAttribute("tabindex", "0");
            code.SetAttribute(AriaLabel, "Code block");
        }
    }

    private const string MarkdownStyle = """
        html {
          background: light-dark(#fafafa, #202020);
          color: light-dark(#24262a, #f2f3f4);
          scroll-padding-top: 14px;
        }
        body {
          font: 15px/1.58 "Segoe UI Variable", "Segoe UI", sans-serif;
          padding: 0 clamp(12px, 3vw, 28px) 36px;
          max-width: 900px;
          margin: 0 auto;
          overflow-wrap: anywhere;
        }
        h1, h2, h3, h4, h5, h6 {
          font-weight: 600;
          line-height: 1.28;
          margin: 1.4em 0 .65em;
          letter-spacing: -.02em;
        }
        h1 { font-size: 1.68em }
        h2 { font-size: 1.36em }
        h3 { font-size: 1.16em }
        body > :first-child { margin-top: 12px }
        a[href] { color: light-dark(#005d9e, #79d1fe); text-underline-offset: 3px }
        a:not([href]) { text-decoration: underline dotted; opacity: .85 }
        :focus-visible { outline: 2px solid light-dark(#0067b0, #79d1fe); outline-offset: 2px }
        :target { text-decoration: underline light-dark(#005d9e, #79d1fe); text-underline-offset: 4px }
        blockquote { margin: 1em 0; padding: 0 14px; border-left: 3px solid #81889277 }
        ul, ol { padding-left: 1.7em }
        li { margin: .25em 0 }
        hr { border: 0; border-top: 1px solid #81889266 }
        code, pre {
          font: .92em/1.55 "Cascadia Mono", Consolas, monospace;
          background: #80889020;
          border-radius: 5px;
        }
        code { padding: 1px 5px }
        pre { overflow: auto; padding: 12px; border: 1px solid #81889238; tab-size: 4 }
        pre code { background: none; padding: 0; font: inherit }
        .table-scroll { overflow: auto; max-width: 100%; margin: 16px 0 }
        table { width: 100%; border-collapse: collapse; font-size: .95em }
        td, th {
          border-bottom: 1px solid #81889244;
          padding: 8px 12px;
          text-align: left;
          vertical-align: top;
          min-width: 5em;
          overflow-wrap: normal;
        }
        th { font-weight: 600; background: #80889015 }
        li:has(>input[type=checkbox]), li:has(>p>input[type=checkbox]) { list-style: none }
        input[type=checkbox] {
          margin: 0 .5em 0 -1.55em;
          vertical-align: middle;
          accent-color: light-dark(#0067b0, #79d1fe);
        }
        img { max-width: 100%; height: auto }
        @media (max-width: 480px) {
          body { padding: 0 12px 24px; font-size: 14px }
          td, th { padding: 7px 9px }
          pre { padding: 10px }
        }
        """;
}
