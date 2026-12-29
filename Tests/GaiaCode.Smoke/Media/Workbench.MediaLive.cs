#if GAIA_SMOKE
using System.Security.Cryptography;
using Gaia.Sdk.Code;
using GaiaCode.Services.Media;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    internal async Task<string> VerifyLiveMediaAsync(string pipe)
    {
        var endpoint = new Uri(Environment.GetEnvironmentVariable("GAIA_SMOKE_ENDPOINT")!);
        var fixtures = Environment.GetEnvironmentVariable("GAIA_SMOKE_MEDIA_DIRECTORY")!;
        var model = Environment.GetEnvironmentVariable("GAIA_SMOKE_MEDIA_MODEL")!;
        if (!endpoint.IsLoopback || !Path.IsPathFullyQualified(fixtures))
            throw new InvalidDataException();

        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1170, 900));
        AppWindow.Show(false);
        Activated -= OnWindowActivated;
        try
        {
            var code = await ReadFixturePairAsync(pipe);
            await GuardedAsync(() => ConnectAsync(endpoint, code));
            timer.Stop();
            Ensure(access?.CanCreate == true && connection != null);
            ResetWorkspace();
            Render();
            UpdateControls();

            Target.SelectedItem = access!.Targets!.Single(item => item.Id == "interactive" && !item.Local);
            ModelPicker.SelectedItem = model;
            Ensure(ActiveModel == model && Attach.IsEnabled);
            await SimulateBitmapPasteAsync(Path.Combine(fixtures, "sample.png"));
            await AwaitVoiceAsync(() => Descendants<Image>(SelectedMedia).Any(), "Pasted image");

            var modalities = access.MediaFor(model);
            var fileCount = await AttachLiveMediaAsync(fixtures, modalities.Contains("audio"), modalities.Contains("video"));

            Prompt.Text = "Name the single color filling the attached still image." +
                (modalities.Contains("video") ? " Name the color filling the video separately." : "") +
                (modalities.Contains("audio") ? " Is there speech or a tone in the attached audio?" : "") +
                " Do not edit or run anything. Report the answers briefly.";
            var originals = ViewModel.Attachments.Items;
            await Task.Delay(200);
            Ensure(Send.IsEnabled && originals.Length == fileCount + 1);
            await CaptureAsync("media-live-draft", ElementTheme.Dark);
            InvokeButton(Send);
            await AwaitVoiceAsync(() => !busy && (detail != null || Feedback.IsOpen), "Send media", 45);
            Ensure(detail != null && !ViewModel.Attachments.HasItems);
            await AwaitVoiceAsync(() => Descendants<Image>(LatestAttachments).Any(), "Active thumbnail", 12);
            string id = detail!.Id;
            await PollMediaTaskAsync(id);

            await CaptureAsync("media-live-result", ElementTheme.Light);
            Ensure(detail.State == "review" && !string.IsNullOrWhiteSpace(detail.History?[^1].Summary));
            ResetWorkspace();
            Render();
            await GuardedAsync(() => OpenAsync(id));
            await AwaitVoiceAsync(() => Descendants<Image>(LatestAttachments).Any(), "Restored thumbnail");
            var restored = detail.History![^1];
            Ensure(restored.Attachments?.Length == originals.Length);
            foreach (var original in originals)
            {
                var match = restored.Attachments!.Single(item => item.Id == original.File.Id);
                Ensure(match == original.File);
                await using var source = await original.OpenRead(default);
                await using var received = new MemoryStream();
                await connection!.Sessions.DownloadAttachmentAsync(id, match, received);
                received.Position = 0;
                var digest = await SHA256.HashDataAsync(source);
                var receivedDigest = await SHA256.HashDataAsync(received);
                Ensure(digest.SequenceEqual(receivedDigest));
            }

            await CaptureAsync("media-live-restored", ElementTheme.Dark);
            return $"{model} · {originals.Length} verified files · {restored.Summary}";
        }
        finally
        {
            await DisconnectAsync();
        }
    }
    private async Task<int> AttachLiveMediaAsync(string fixtures, bool audio, bool video)
    {
        var files = new List<IStorageItem>();
        if (audio)
            files.Add(await StorageFile.GetFileFromPathAsync(Path.Combine(fixtures, "sample.wav")));
        if (video)
            files.Add(await StorageFile.GetFileFromPathAsync(Path.Combine(fixtures, "sample.mp4")));
        if (files.Count != 0)
            await SelectAttachmentsAsync(() => AttachmentSources.FromFilesAsync(files));
        return files.Count;
    }

    private async Task PollMediaTaskAsync(string id)
    {
        for (int attempt = 0; attempt < 100 && detail?.InProgress is true; attempt++)
        {
            await Task.Delay(900);
            var snapshot = await connection!.Sessions.GetAsync(id);
            Accept(snapshot);
            if (snapshot.Approval is { Tools: [{ Name: "code_workspace", Detail: "action: \"report\"" }] } request)
            {
                // Authorize only the isolated fixture's final report. Never approve a different tool.
                ApprovalReview.IsExpanded = true;
                await Task.Delay(260);
                await CaptureAsync("media-live-approval", ElementTheme.Dark);
                InvokeButton(ApproveTools);
                await AwaitVoiceAsync(() => !busy && detail?.Approval?.Id != request.Id, "Report approval");
            }
            else if (snapshot.Approval != null)
            {
                break;
            }
            if (snapshot.Question != null) break;
        }
    }
}
#endif
