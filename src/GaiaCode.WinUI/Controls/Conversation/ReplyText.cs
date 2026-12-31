using GaiaCode.Services;
using GaiaCode.ViewModels;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;
using Windows.UI.Text;

namespace GaiaCode.Controls;

/// <summary>Selectable Markdown for answers. Only exact GitHub PR labels can open without confirmation.</summary>
public sealed partial class ReplyText : UserControl
{
    // Unsupported formatting falls back to the original text.
    // Markdig only tracks exact inline spans when precise source locations are enabled.
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml().UsePreciseSourceLocation().Build();

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(ReplyText),
        new PropertyMetadata("", (sender, args) => ((ReplyText)sender).Render(args.NewValue as string ?? "")));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private static TextBlock Body(string text = "") => new()
    {
        Text = text,
        IsTextSelectionEnabled = true,
        TextWrapping = TextWrapping.Wrap,
        FontSize = 15,
        LineHeight = 23
    };

    private void Render(string source)
    {
        if (source.Length == 0)
        {
            Content = null;
            return;
        }

        // Single lines can skip parsing. Plain and styled paragraphs share block spacing.
        // Keep pathological output selectable in full
        // without constructing thousands of native elements on the UI thread.
        if (source.Length > 65536 || source.AsSpan().IndexOfAny("\r\n`*#_~[<".AsSpan()) < 0)
        {
            Content = Body(source);
            return;
        }

        try
        {
            var parsed = Markdown.Parse(source, Pipeline);
            if (parsed.Descendants().Take(513).Count() <= 512)
            {
                var stack = new StackPanel { Spacing = 10 };
                foreach (var block in parsed)
                    stack.Children.Add(RenderBlock(source, block));
                Content = stack;
                return;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Parsing is optional. Preserve the original answer for selection and copy.
        }

        Content = Body(source);
    }

    private static UIElement RenderBlock(string source, Markdig.Syntax.Block block)
    {
        if (block is FencedCodeBlock fence)
            return RenderFence(source, fence);

        if (block is CodeBlock code)
            return RenderCode(code.Lines.ToString(), null, canCopy: false);

        // Single-paragraph bullets often contain filenames or strong labels.
        // Use one selectable block and retain the original source for nested or mixed lists.
        if (block is ListBlock bullets && RenderBullets(source, bullets) is { } list)
            return list;

        if (block is ParagraphBlock or HeadingBlock && block is LeafBlock { Inline: { } fragments })
        {
            var body = Body();
            if (block is HeadingBlock)
                body.FontWeight = FontWeights.SemiBold;
            Append(body.Inlines, source, fragments);
            return body;
        }

        // Markdig can include the paragraph separator in a list block's span.
        // The host panel already supplies spacing between adjacent blocks.
        return Body(source[block.Span.Start..(block.Span.End + 1)].TrimEnd('\r', '\n'));
    }

    private static TextBlock? RenderBullets(string source, ListBlock bullets)
    {
        var body = Body();
        for (var i = 0; i < bullets.Count; i++)
        {
            if (bullets[i] is not ListItemBlock { Count: 1 } item ||
                item[0] is not ParagraphBlock { Inline: { } fragments })
                return null;

            if (i > 0) body.Inlines.Add(new LineBreak());
            body.Inlines.Add(new Run { Text = bullets.IsOrdered ? $"{item.Order}.  " : "•  " });
            Append(body.Inlines, source, fragments);
        }
        return body;
    }

    private static UIElement RenderFence(string source, FencedCodeBlock fence)
    {
        var snippet = ReplySnippet.Extract(source, fence);
        if (snippet == null)
        {
            // The reply may still be arriving. Keep the unfinished fence intact.
            var start = source.AsSpan(0, fence.Span.Start).LastIndexOfAny('\r', '\n') + 1;
            return Body(source[start..]);
        }

        return RenderCode(snippet, fence.Info, canCopy: true);
    }

    private static Border RenderCode(string snippet, string? language, bool canCopy)
    {
        var text = Body(snippet);
        text.FontFamily = new FontFamily("Consolas");
        text.FontSize = 14;
        text.LineHeight = 21;

        var panel = new StackPanel { Spacing = 2 };
        if (canCopy && snippet.Length > 0)
        {
            var header = new Grid { Margin = new Thickness(0, -4, -6, 0) };
            header.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(language) ? "Code" : language,
                Margin = new Thickness(0, 0, 40, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"]
            });

            var copy = CopyTextButton.ForCode(snippet);
            copy.HorizontalAlignment = HorizontalAlignment.Right;
            header.Children.Add(copy);
            panel.Children.Add(header);
        }

        panel.Children.Add(text);
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(26, 128, 128, 128)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            Child = panel
        };
    }

    private static string Label(ContainerInline link) => string.Concat(link.Select(item => item switch
    {
        LiteralInline text => text.Content.ToString(),
        CodeInline code => code.Content,
        ContainerInline nested => Label(nested),
        LineBreakInline => " ",
        _ => item.ToString()
    }));

    private static void AddLink(InlineCollection target, string label, string? url)
    {
        if (string.IsNullOrWhiteSpace(label)) label = url ?? "";
        if (ReplyLink.ForConfirmation(url) is not { } destination)
        {
            var display = string.IsNullOrWhiteSpace(url) || label == url ? label : $"{label} ({url})";
            target.Add(new Run { Text = display });
            return;
        }

        var link = new Hyperlink();
        link.Inlines.Add(new Run { Text = label });
        AutomationProperties.SetName(link, $"{label} · {destination.Host}");
        AutomationProperties.SetHelpText(link, destination.AbsoluteUri);
        link.Click += async (sender, _) => await ConfirmLinkAsync(sender, destination);
        target.Add(link);
    }

    private static async Task ConfirmLinkAsync(Hyperlink link, Uri destination)
    {
        if (link.XamlRoot is not { } root) return;

        try
        {
            var dialog = new ContentDialog
            {
                Title = $"Open {destination.Host} in your browser?",
                Content = new ScrollViewer { Content = Body(destination.AbsoluteUri), MaxHeight = 240 },
                XamlRoot = root,
                PrimaryButtonText = "Open in browser",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && link.XamlRoot == root)
                await Launcher.LaunchUriAsync(destination);
        }
        catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException or
            System.Runtime.InteropServices.COMException or OperationCanceledException)
        {
            // A second dialog or a closing window can interrupt the request. Never retry a launch.
        }
    }

    private static void Append(InlineCollection target, string source, ContainerInline fragments)
    {
        foreach (var item in fragments)
        {
            switch (item)
            {
                case LinkInline { IsImage: false, FirstChild: LiteralInline { NextSibling: null } text } link
                    when PublicationAction.MarkdownPullRequest(link.Url, text.Content.ToString()) is { } destination:
                    var pullRequest = new Hyperlink { NavigateUri = destination };
                    pullRequest.Inlines.Add(new Run { Text = text.Content.ToString() });
                    target.Add(pullRequest);
                    break;
                case LinkInline { IsImage: false } link:
                    AddLink(target, Label(link), link.Url);
                    break;
                case AutolinkInline auto:
                    AddLink(target, auto.Url, auto.Url);
                    break;
                case CodeInline code:
                    target.Add(new Run { Text = code.Content, FontFamily = new FontFamily("Consolas") });
                    break;
                case LiteralInline literal:
                    target.Add(new Run { Text = literal.Content.ToString() });
                    break;
                case LineBreakInline:
                    target.Add(new LineBreak());
                    break;
                case EmphasisInline emphasis:
                    var span = new Span();
                    if (emphasis.DelimiterCount > 1)
                        span.FontWeight = FontWeights.SemiBold;
                    else
                        span.FontStyle = FontStyle.Italic;
                    Append(span.Inlines, source, emphasis);
                    target.Add(span);
                    break;
                default:
                    target.Add(new Run { Text = source[item.Span.Start..(item.Span.End + 1)] });
                    break;
            }
        }
    }
}
