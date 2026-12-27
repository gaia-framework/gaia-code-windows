using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

/// <summary>Creates media controls only for turns with attachments. Recycled rows release their readers.</summary>
public sealed class AttachmentStrip : UserControl
{
    internal CodeAttachment[]? Files { get; private set; }

    private CodeConnection? peer;
    private string? session;
    private PromptAttachment[]? local;
    private CodeAttachment[] visible = [];
    private CancellationTokenSource? viewing;
    private ScrollViewer? list;

    public AttachmentStrip()
    {
        Visibility = Visibility.Collapsed;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        IsTabStop = false;
        Unloaded += (_, _) => Release();
    }

    internal event Action<Guid>? RemoveRequested;

    internal void Connect(CodeConnection? connection, string? sessionId, CodeAttachment[]? files)
    {
        if (connection != peer || session != sessionId)
            Release();
        else if (ReferenceEquals(Files, files))
            return;

        peer = connection;
        session = sessionId;
        Files = files;
        Refresh();
    }

    internal void Draft(PromptAttachment[] selected)
    {
        if (ReferenceEquals(local, selected)) return;
        local = selected;
        Refresh();
        if (list != null)
            DispatcherQueue.TryEnqueue(() => list?.ChangeView(list.ScrollableWidth, null, null, true));
    }

    private void Release()
    {
        viewing?.Cancel();
        viewing?.Dispose();
        viewing = null;
        visible = [];
        peer = null;
        Files = null;
        session = null;
        local = null;
        list = null;
        Content = null;
        Visibility = Visibility.Collapsed;
    }

    private void Refresh()
    {
        var available = local ?? (peer != null && session != null && Files is { Length: > 0 }
            ? Files.Take(CodeAttachment.CountLimit).Where(file => file?.Valid == true)
                .Select(file => AttachmentPreview.Archived(peer, session, file)).ToArray()
            : []);
        if (visible.Length == available.Length && visible.SequenceEqual(available.Select(item => item.File)))
            return;

        viewing?.Cancel();
        viewing?.Dispose();
        viewing = null;
        visible = available.Select(item => item.File).ToArray();
        Content = null;
        list = null;
        Visibility = Visibility.Collapsed;
        if (available.Length == 0) return;

        viewing = new();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var item in available)
            row.Children.Add(Card(item, local != null, viewing.Token));

        list = new ScrollViewer
        {
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsTabStop = false,
            Content = row
        };
        Content = list;
        Visibility = Visibility.Visible;
    }

    private Grid Card(PromptAttachment item, bool editable, CancellationToken token)
    {
        var file = item.File;
        var image = file.Kind == "image";
        var icon = new FontIcon
        {
            FontSize = 19,
            Glyph = file.Kind switch { "image" => "\uEB9F", "audio" => "\uE8D6", _ => "\uE714" }
        };
        var thumbnail = new Grid
        {
            Width = image ? editable ? 78 : 116 : 36,
            Height = editable ? 58 : 88,
            CornerRadius = new CornerRadius(7),
            Children = { icon }
        };
        var trigger = new Button
        {
            Padding = new Thickness(2),
            CornerRadius = new CornerRadius(9),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };

        string size = file.Size >= 1_048_576
            ? $"{file.Size / 1048576.0:0.#} MB" : $"{Math.Ceiling(file.Size / 1024.0):N0} KB";
        string label = $"{file.Name} · {size}";
        AutomationProperties.SetName(trigger, $"Preview {file.Kind} · {label}");
        ToolTipService.SetToolTip(trigger, label);
        trigger.Click += async (_, _) =>
        {
            if (!token.IsCancellationRequested && XamlRoot != null)
                await AttachmentPreview.ShowAsync(item, XamlRoot, token);
        };

        if (image)
        {
            trigger.Content = thumbnail;
            _ = AttachmentPreview.DisplayThumbnailAsync(item, thumbnail, token);
        }
        else
        {
            trigger.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children =
                {
                    thumbnail,
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, editable ? 27 : 8, 0),
                        Children =
                        {
                            new TextBlock { Text = file.Name, MaxWidth = 116, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock { Text = size, Opacity = 0.8, FontSize = 12 }
                        }
                    }
                }
            };
        }

        var card = new Grid { Children = { trigger } };
        if (!editable) return card;

        var remove = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(3),
            Style = (Style)Application.Current.Resources["RemoveAttachment"],
            Content = new FontIcon { Glyph = "\uE711", FontSize = 11 }
        };
        AutomationProperties.SetName(remove, $"Remove {file.Name}");
        ToolTipService.SetToolTip(remove, "Remove attachment");
        remove.Click += (_, _) => RemoveRequested?.Invoke(file.Id);
        card.Children.Add(remove);
        return card;
    }
}
