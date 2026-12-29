#if GAIA_SMOKE
using System.Text.Json;
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.Services.Media;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string VideoKind = "video";

    private sealed partial class ToolsFixture
    {
        public bool WithMedia { get; init; }

        public bool DropUpload { get; set; }

        public int MediaReads { get; private set; }

        public int MediaUploads { get; private set; }

        public int Preparing { get; set; }

        public static byte[] MediaAudio => Silence(242_000);

        private readonly Dictionary<Guid, (CodeAttachment File, byte[] Bytes)> files = [];

        private object MediaReply(string route, JsonElement payload)
        {
            if (route == "/api/v1/code/attachments")
            {
                MediaUploads++;
                var file = payload.Deserialize<CodeAttachment>(JsonSerializerOptions.Web)!;
                Ensure(file.Valid);
                var chunk = payload.GetProperty("data").GetBytesFromBase64();
                var offset = payload.GetProperty("offset").GetInt32();
                if (offset == 0)
                    files[file.Id] = (file, new byte[file.Size]);
                chunk.CopyTo(files[file.Id].Bytes, offset);
                if (DropUpload)
                {
                    DropUpload = false;
                    return new { offset = 0 };
                }

                int end = offset + chunk.Length;
                if (file.Kind == "audio" && end == file.Size)
                    Ensure(files[file.Id].Bytes.SequenceEqual(MediaAudio));

                return new { offset = end, attachment = end == file.Size ? file : null };
            }

            var parts = route.Split("?offset=");
            Ensure(parts[0].StartsWith("/api/v1/code/sessions/demo/attachments/", StringComparison.Ordinal));
            var key = Guid.Parse(parts[0].Split('/')[^1]);
            var original = files[key].Bytes;
            var start = int.Parse(parts[1]);
            var next = Math.Min(start + 196_608, original.Length);
            MediaReads++;
            return new { offset = next, data = original[start..next], done = next == original.Length };
        }

        private CodeSession MediaTurn(string endpoint, JsonElement body)
        {
            var prompt = body.GetProperty("prompt").GetString()!;
            var media = body.GetProperty("attachmentIds").EnumerateArray()
                .Select(id => files[id.GetGuid()].File).ToArray();
            Ensure(media.Length > 0);
            var current = CurrentSession with { Version = CurrentSession.Version + 1 };
            if (endpoint == "queue")
                return Update = current with { QueuedPrompt = prompt, QueuedAttachments = media };

            CodeTurn[] prior = endpoint == "sessions" ? [] : current.History!;
            var turn = new CodeTurn(prompt, "The logo fits the narrow layout.", "Review") { Attachments = media };
            return Update = current with { History = [.. prior, turn], Title = prompt, Message = turn.Summary };
        }
    }

    private static Button MediaButton(AttachmentStrip row, string prefix)
        => Descendants<Button>(row).First(button =>
            AutomationProperties.GetName(button)?.StartsWith(prefix, StringComparison.Ordinal) == true);

    private async Task SimulateBitmapPasteAsync(string? path = null)
    {
        // Use a private data package. Never replace the user's clipboard.
        path ??= Path.Combine(AppContext.BaseDirectory, "Assets", "Gaia.png");
        var file = await StorageFile.GetFileFromPathAsync(path);
        var package = new DataPackage();
        package.SetBitmap(RandomAccessStreamReference.CreateFromFile(file));
        Ensure(TryPasteMedia(package.GetView()));
        await AwaitVoiceAsync(() => !choosingMedia, "Pasted attachment");
    }

    private async Task VerifyMediaPreviewAsync(AttachmentStrip row, string kind)
    {
        var name = (row == SelectedMedia ? "media-draft-" : "media-history-") + kind;
        await AwaitVoiceAsync(() => Descendants<Button>(row).Any(button => button.IsLoaded &&
            AutomationProperties.GetName(button)?.StartsWith("Preview " + kind, StringComparison.Ordinal) == true),
            "Render " + kind + " attachment");
        await CaptureDialogAsync(name, () => InvokeButton(MediaButton(row, "Preview " + kind)),
            inspect: async dialog =>
            {
                if (kind == "image")
                    await AwaitVoiceAsync(() => Descendants<Image>(dialog).Any(img => img.Source != null), "Preview bitmap");
                else
                {
                    await AwaitVoiceAsync(() => Descendants<MediaPlayerElement>(dialog).Any(player =>
                        player.AreTransportControlsEnabled &&
                        player.MediaPlayer?.PlaybackSession.NaturalDuration > TimeSpan.Zero), "Decode " + kind);
                    var player = Descendants<MediaPlayerElement>(dialog).Single().MediaPlayer;
                    player.IsMuted = true;
                    player.Play();
                    await AwaitVoiceAsync(() => player.PlaybackSession.Position > TimeSpan.FromMilliseconds(100) &&
                        (kind != VideoKind || player.PlaybackSession.NaturalVideoWidth > 0), "Play " + kind);
                    player.Pause();
                }

                if (row == SelectedMedia)
                    await CheckCompactPreviewAsync(dialog, kind, name);
            });
        await Task.Delay(300);
    }

    private async Task CheckCompactPreviewAsync(ContentDialog dialog, string kind, string name)
    {
        var viewport = (Grid)dialog.Content;
        var size = AppWindow.ClientSize;
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(390 * scale), (int)(560 * scale)));
        try
        {
            await AwaitVoiceAsync(() => viewport.ActualWidth is > 0 and < 320 &&
                viewport.ActualHeight is > 0 and < 350, "Resize " + kind + " preview");
            await RenderProofAsync(name + "-narrow", dialog);
            if (kind == "image")
                Ensure(Descendants<Image>(viewport).Any(img => Math.Abs(img.ActualWidth - viewport.ActualWidth) < 0.001));
            else
            {
                var controls = Descendants<MediaPlayerElement>(viewport).Single().TransportControls;
                var left = controls.TransformToVisual(viewport).TransformPoint(default).X;
                Ensure(left >= -1 && controls.ActualWidth > 0 &&
                    left + controls.ActualWidth <= viewport.ActualWidth + 1);
            }
        }
        finally
        {
            AppWindow.ResizeClient(size);
        }
    }

    internal async Task VerifyAttachmentsAsync()
    {
        using var fixture = new ToolsFixture { WithEffort = true, WithMedia = true, WithSteering = true };
        var audioPath = Path.Combine(Path.GetTempPath(), $"media-{Guid.NewGuid():N}.wav");
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 925, 850));
        AppWindow.Show(false);
        Activated -= OnWindowActivated;
        try
        {
            await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
            timer.Stop();
            ResetWorkspace();
            Render();
            UpdateControls();
            ModelPicker.SelectedItem = "Review";
            Prompt.Text = "Does the logo fit the narrow layout?";
            Ensure(Attach.IsEnabled);
            var text = new DataPackage();
            text.SetText("Normal text");
            Ensure(!TryPasteMedia(text.GetView()));
            await SimulateBitmapPasteAsync();
            await AwaitVoiceAsync(() => Descendants<Image>(SelectedMedia).Any(), "Pasted thumbnail");
            await File.WriteAllBytesAsync(audioPath, ToolsFixture.MediaAudio);
            var audio = await StorageFile.GetFileFromPathAsync(audioPath);
            await SelectAttachmentsAsync(() => AttachmentSources.FromFilesAsync(new IStorageItem[] { audio }));
            Ensure(ViewModel.Attachments.Items.Length == 2 && Send.IsEnabled);
            await CaptureAsync("media-draft", ElementTheme.Dark);
            await VerifyMediaPreviewAsync(SelectedMedia, "image");
            await VerifyMediaPreviewAsync(SelectedMedia, "audio");
            Ensure(fixture.MediaUploads == 0 && fixture.MediaReads == 0);
            var models = (Button)Generation.FindName("Picker");
            InvokeButton(models);
            await Task.Delay(360);
            await RenderProofAsync("media-models", (FrameworkElement)((Flyout)models.Flyout).Content, true);
            Ensure(Descendants<TextBlock>(ModelPicker).Any(label => label.Text == "Images · Audio · Video"));
            models.Flyout.Hide();
            await Task.Delay(200);

            var thumbnail = Descendants<Image>(SelectedMedia).Single();
            ModelPicker.SelectedItem = "Compact";
            Ensure(!Send.IsEnabled && MediaHint.Visibility == Visibility.Visible);
            Ensure(AutomationProperties.GetHelpText(MediaButton(SelectedMedia, "Preview audio")).Contains("does not support"));
            Ensure(string.IsNullOrEmpty(AutomationProperties.GetHelpText(MediaButton(SelectedMedia, "Preview image"))));
            await CaptureAsync("media-unsupported", ElementTheme.Light);
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 385, 680));
            ModelPicker.SelectedItem = "Basic";
            await Task.Delay(260);
            Ensure(!Send.IsEnabled && MediaHint.Text.Contains("2 marked files"));
            Ensure(AutomationProperties.GetHelpText(MediaButton(SelectedMedia, "Preview image")).Contains("does not support"));
            Ensure(ReferenceEquals(thumbnail, Descendants<Image>(SelectedMedia).Single()));
            await CaptureAsync("media-incompatible-narrow", ElementTheme.Dark);
            Ensure(ComposerViewport.ScrollableHeight < 1 && VisibleInComposer(Send));
            ModelPicker.SelectedItem = "Compact";
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 925, 850));
            await Task.Delay(220);
            InvokeButton(MediaButton(SelectedMedia, "Remove media-"));
            await AwaitVoiceAsync(() => ViewModel.Attachments.Items.Length == 1 && Send.IsEnabled, "Remove incompatible audio");
            ModelPicker.SelectedItem = "Basic";
            Ensure(!Attach.IsEnabled && !Send.IsEnabled);
            ModelPicker.SelectedItem = "Review";
            Ensure(Attach.IsEnabled && Send.IsEnabled);
            await SelectAttachmentsAsync(() => AttachmentSources.FromFilesAsync(new IStorageItem[] { audio }));

            var expected = await AddOptionalVideoAsync();
            await VerifyAttachmentDeliveryAsync(fixture, expected);
        }
        finally
        {
            await DisconnectAsync();
            File.Delete(audioPath);
        }
    }
    private async Task<int> AddOptionalVideoAsync()
    {
        // Optional silent clip for hosts with a system MP4 decoder.
        var videoPath = Environment.GetEnvironmentVariable("GAIA_SMOKE_VIDEO_PATH");
        if (!string.IsNullOrEmpty(videoPath))
        {
            var video = await StorageFile.GetFileFromPathAsync(videoPath);
            await SelectAttachmentsAsync(() => AttachmentSources.FromFilesAsync(new IStorageItem[] { video }));
            Ensure(ViewModel.Attachments.Items[^1].File.Kind == VideoKind);
            await VerifyMediaPreviewAsync(SelectedMedia, VideoKind);
        }
        return string.IsNullOrEmpty(videoPath) ? 2 : 3;
    }

    private async Task VerifyAttachmentDeliveryAsync(ToolsFixture fixture, int expected)
    {
        Ensure(fixture.MediaUploads == 0 && fixture.MediaReads == 0 && ViewModel.Attachments.Items.Length == expected);
        fixture.DropUpload = true;
        InvokeButton(Send);
        await AwaitVoiceAsync(() => !busy && Feedback.IsOpen, "Interrupted upload");
        Ensure(detail == null && Prompt.Text.Length > 0 && ViewModel.Attachments.Items.Length == expected && Send.IsEnabled);
        fixture.Preparing = 2;
        InvokeButton(Send);
        await AwaitVoiceAsync(() => !busy && detail?.History?.Length == 1, "Initial media task");
        Ensure(!ViewModel.Attachments.HasItems && Prompt.Text.Length == 0);
        await AwaitVoiceAsync(() => Descendants<Image>(LatestAttachments).Any(), "Uploaded image");
        Ensure(fixture.Preparing == 0);
        await VerifyMediaPreviewAsync(LatestAttachments, "audio");
        var reads = fixture.MediaReads;
        ResetWorkspace();
        Render();
        UpdateControls();
        Ensure(LatestAttachments.Visibility == Visibility.Collapsed);
        await GuardedAsync(() => OpenAsync("demo"));
        await AwaitVoiceAsync(() => fixture.MediaReads > reads && Descendants<Image>(LatestAttachments).Any(),
            "History image after reopening");

        paneOpen = false;
        LayoutPanes();
        await CaptureAsync("media-history", ElementTheme.Dark);
        if (expected == 3)
            await VerifyMediaPreviewAsync(LatestAttachments, VideoKind);
        Prompt.Text = "Check this smaller version.";
        await SimulateBitmapPasteAsync();
        InvokeButton(Send);
        await AwaitVoiceAsync(() => !busy && detail?.History?.Length == 2, "Follow-up with image");
        await AwaitVoiceAsync(() => Descendants<AttachmentStrip>(History).Any(strip => strip.Files?.Length == expected),
            "Earlier turn media");

        fixture.Update = detail! with
        {
            State = "running",
            Attempt = "media-steer",
            Review = null,
            Steerable = true
        };
        Accept(fixture.Update);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 410, 710));
        Prompt.Text = "Compare spacing after this run.";
        await Task.Delay(200);
        Ensure(Steer.IsEnabled);
        await SimulateBitmapPasteAsync();
        Ensure(Steer.Visibility == Visibility.Collapsed && Send.IsEnabled);
        await CaptureAsync("media-queue", ElementTheme.Light);
        InvokeButton(Send);
        await AwaitVoiceAsync(() => !busy && detail?.QueuedAttachments?.Length == 1, "Queue with image");
        await AwaitVoiceAsync(() => Descendants<Image>(QueuedAttachments).Any(), "Queued thumbnail");
        Ensure(fixture.SteeringCount == 0);
        await CaptureAsync("media-queued", ElementTheme.Dark);
    }
}
#endif
