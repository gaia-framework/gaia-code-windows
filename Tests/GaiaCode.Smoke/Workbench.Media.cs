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
    private sealed partial class ToolsFixture
    {
        public bool WithMedia { get; init; }

        public bool DropUpload { get; set; }

        public int MediaReads { get; private set; }

        public int Preparing { get; set; }

        public static byte[] MediaAudio => Silence(242_000);

        private readonly Dictionary<Guid, (CodeAttachment File, byte[] Bytes)> files = [];

        private object MediaReply(string route, JsonElement payload)
        {
            if (route == "/api/v1/code/attachments")
            {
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
        await CaptureDialogAsync("media-" + kind, () => InvokeButton(MediaButton(row, "Preview " + kind)),
            inspect: async dialog =>
            {
                if (kind == "image")
                    await AwaitVoiceAsync(() => Descendants<Image>(dialog).Any(img => img.Source != null), "Preview bitmap");
                else
                    await AwaitVoiceAsync(() => Descendants<MediaPlayerElement>(dialog).Any(), "Audio controls");
            });
        await Task.Delay(300);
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
            var models = (Button)Generation.FindName("Picker");
            InvokeButton(models);
            await Task.Delay(360);
            await RenderProofAsync("media-models", (FrameworkElement)((Flyout)models.Flyout).Content, true);
            Ensure(Descendants<TextBlock>(ModelPicker).Any(label => label.Text == "Images · Audio · Video"));
            models.Flyout.Hide();
            await Task.Delay(200);

            ModelPicker.SelectedItem = "Compact";
            Ensure(!Send.IsEnabled && MediaHint.Visibility == Visibility.Visible);
            await CaptureAsync("media-unsupported", ElementTheme.Light);
            InvokeButton(MediaButton(SelectedMedia, "Remove media-"));
            await AwaitVoiceAsync(() => ViewModel.Attachments.Items.Length == 1 && Send.IsEnabled, "Remove incompatible audio");
            ModelPicker.SelectedItem = "Basic";
            Ensure(!Attach.IsEnabled && !Send.IsEnabled);
            ModelPicker.SelectedItem = "Review";
            Ensure(Attach.IsEnabled && Send.IsEnabled);
            await SelectAttachmentsAsync(() => AttachmentSources.FromFilesAsync(new IStorageItem[] { audio }));

            fixture.DropUpload = true;
            InvokeButton(Send);
            await AwaitVoiceAsync(() => !busy && Feedback.IsOpen, "Interrupted upload");
            Ensure(detail == null && Prompt.Text.Length > 0 && ViewModel.Attachments.Items.Length == 2 && Send.IsEnabled);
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
            Prompt.Text = "Check this smaller version.";
            await SimulateBitmapPasteAsync();
            InvokeButton(Send);
            await AwaitVoiceAsync(() => !busy && detail?.History?.Length == 2, "Follow-up with image");
            await AwaitVoiceAsync(() => Descendants<AttachmentStrip>(History).Any(strip => strip.Files?.Length == 2),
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
        finally
        {
            await DisconnectAsync();
            File.Delete(audioPath);
        }
    }
}
#endif
