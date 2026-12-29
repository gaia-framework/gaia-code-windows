using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace GaiaCode.Controls;

internal static class AttachmentPreview
{
    // Bound in-flight reads across all visible messages, including recycled history rows.
    private static readonly SemaphoreSlim ThumbnailSlots = new(2);

    internal static PromptAttachment Archived(CodeConnection peer, string sessionId, CodeAttachment file) =>
        new(file, async token =>
        {
            Stream buffer = file.Kind == "image" ? new MemoryStream(file.Size) : TemporaryMedia();
            try
            {
                const int maxRetries = 5;
                int retry = 0;
                while (true)
                {
                    try
                    {
                        await peer.Sessions.DownloadAttachmentAsync(sessionId, file, buffer, token).ConfigureAwait(false);
                        break;
                    }
                    catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict &&
                        buffer.Length == 0 && retry < maxRetries)
                    {
                        // Turn metadata may arrive before a new attachment is ready. Retry only this read.
                        await Task.Delay(TimeSpan.FromMilliseconds(250 << retry), token).ConfigureAwait(false);
                        retry++;
                    }
                }

                buffer.Position = 0;
                return buffer;
            }
            catch
            {
                await buffer.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        });

    private static Stream TemporaryMedia() => new FileStream(
        Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew,
        FileAccess.ReadWrite, FileShare.None, 65_536, FileOptions.DeleteOnClose | FileOptions.Asynchronous);

    internal static async Task DisplayThumbnailAsync(PromptAttachment item, Grid tile, CancellationToken token)
    {
        try
        {
            await ThumbnailSlots.WaitAsync(token);
            try
            {
                await using var stream = await item.OpenRead(token);
                var bitmap = await DecodeAsync(stream, 296, token);
                if (token.IsCancellationRequested) return;

                tile.Children.Clear();
                tile.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
            }
            finally
            {
                ThumbnailSlots.Release();
            }
        }
        catch (Exception error) when (Unavailable(error))
        {
            // Leave the file icon in place. Opening the tile explicitly will retry and show an error.
        }
    }

    private static async Task<BitmapImage> DecodeAsync(Stream stream, int longestSide, CancellationToken token)
    {
        using var input = stream.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(token);
        input.Seek(0);
        var bitmap = new BitmapImage();
        if (decoder.PixelWidth >= decoder.PixelHeight)
            bitmap.DecodePixelWidth = Math.Min((int)decoder.PixelWidth, longestSide);
        else
            bitmap.DecodePixelHeight = Math.Min((int)decoder.PixelHeight, longestSide);

        await bitmap.SetSourceAsync(input).AsTask(token);
        return bitmap;
    }

    internal static async Task ShowAsync(PromptAttachment item, XamlRoot root, CancellationToken owner)
    {
        using var showing = CancellationTokenSource.CreateLinkedTokenSource(owner);
        var title = new TextBlock { Text = item.File.Name, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTipService.SetToolTip(title, item.File.Name);
        var viewport = new Grid
        {
            Children = { new ProgressRing { IsActive = true, Width = 28, Height = 28 } }
        };

        void Fit(XamlRoot host, XamlRootChangedEventArgs? _)
        {
            title.MaxWidth = viewport.Width = Math.Clamp(host.Size.Width - 96, 160, 470);
            viewport.Height = Math.Clamp(host.Size.Height - 230, 124, item.File.Kind == "audio" ? 140 : 440);
            if (viewport.Children.FirstOrDefault() is ScrollViewer { Content: Image image })
            {
                // Keep the unzoomed image fitted without re-reading the attachment.
                image.Width = viewport.Width;
                image.Height = viewport.Height;
            }
        }

        Fit(root, null);
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            Title = title,
            Content = viewport,
            CloseButtonText = "Close"
        };

        try
        {
            root.Changed += Fit;
            // Cancellation must hide the dialog on its dispatcher. Wait for the actual close
            // before releasing media, even when the owner is already going away.
            var close = dialog.ShowAsync().AsTask(CancellationToken.None);
            using var dismissed = owner.Register(() => viewport.DispatcherQueue.TryEnqueue(dialog.Hide));
            var loading = LoadPreviewAsync(item, viewport, close, showing.Token);
            await close;
            await Task.WhenAll(showing.CancelAsync(), loading);
        }
        catch (Exception error) when (Unavailable(error))
        {
            // The owner window may close or another system dialog may already be open.
        }
        finally
        {
            root.Changed -= Fit;
        }
    }

    private static async Task LoadPreviewAsync(PromptAttachment item, Grid viewport, Task closed,
        CancellationToken token)
    {
        try
        {
            await using var stream = await item.OpenRead(token);
            token.ThrowIfCancellationRequested();
            if (item.File.Kind == "image")
            {
                var image = await DecodeAsync(stream, 3200, token);
                token.ThrowIfCancellationRequested();
                viewport.Children.Clear();
                viewport.Children.Add(new ScrollViewer
                {
                    ZoomMode = ZoomMode.Enabled,
                    HorizontalScrollMode = ScrollMode.Enabled,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    MaxZoomFactor = 8,
                    Content = new Image
                    {
                        Source = image,
                        Width = viewport.Width,
                        Height = viewport.Height,
                        Stretch = Stretch.Uniform
                    }
                });
                return;
            }

            using var input = stream.AsRandomAccessStream();
            using var source = MediaSource.CreateFromStream(input, item.File.MimeType);
            using var playback = new MediaPlayer { AutoPlay = false };
            var player = new MediaPlayerElement
            {
                AreTransportControlsEnabled = true,
                // WinUI's default 296-DIP minimum plus margins clips the time and
                // rightmost playback controls when the window is snapped narrow.
                TransportControls = new MediaTransportControls { MinWidth = 0, Margin = new Thickness(0) }
            };
            playback.MediaFailed += (_, _) => viewport.DispatcherQueue.TryEnqueue(() => ShowFailure(viewport, token));
            playback.Source = source;
            player.SetMediaPlayer(playback);
            viewport.Children.Clear();
            viewport.Children.Add(player);
            try
            {
                await closed;
            }
            finally
            {
                playback.Pause();
                player.SetMediaPlayer(null);
                playback.Source = null;
            }
        }
        catch (Exception error) when (Unavailable(error))
        {
            ShowFailure(viewport, token);
        }
    }

    private static void ShowFailure(Grid viewport, CancellationToken token)
    {
        if (token.IsCancellationRequested) return;
        viewport.Children.Clear();
        viewport.Children.Add(new TextBlock
        {
            Text = "Preview unavailable. Check the file and connection, then open it again.",
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
    }

    internal static bool Unavailable(Exception error) =>
        CaptureImage.IsInvalid(error) || error is HttpRequestException or UnauthorizedAccessException or
            Gaia.Sdk.Core.GaiaApiException or System.Text.Json.JsonException or NotSupportedException or OperationCanceledException;
}
