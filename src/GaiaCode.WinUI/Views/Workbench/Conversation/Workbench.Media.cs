using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Controls;
using GaiaCode.Services.Media;
using GaiaCode.Models;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly WorkbenchOperation uploading = new();
    private bool choosingMedia;
    private string[] kinds = [];
    private CodeCapabilities? mediaCapabilities;
    private string? mediaModel;
    private bool cachedMediaAvailable;

    private void ConnectAttachments(object sender, RoutedEventArgs args)
    {
        var strip = (AttachmentStrip)sender;
        CodeAttachment[]? files;
        if (strip == LatestAttachments)
            files = ViewModel.Conversation.Attachments;
        else if (strip == QueuedAttachments)
            files = detail?.QueuedAttachments;
        else
            files = (strip.DataContext as ConversationTurn)?.Attachments;
        strip.Connect(connection, detail?.Id, files);
    }

    private void RebindAttachments(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender.IsLoaded)
            ((AttachmentStrip)sender).Connect(connection, detail?.Id, (args.NewValue as ConversationTurn)?.Attachments);
    }

    private void ConnectDraftMedia(object sender, RoutedEventArgs args)
        => SelectedMedia.Draft(ViewModel.Attachments.Items, kinds);

    private bool UpdateAttachments()
    {
        if (Attach == null || MediaHint == null || SelectedMedia == null) return true;

        var media = ViewModel.Attachments;
        var canCompose = access?.CanCreate is true && (detail == null || detail.CanContinue || detail.CanQueue);
        UpdateMediaFormats();

        var offered = canCompose && WorkspaceMedia && access?.MediaInputs?.Count > 0;
        Attach.Visibility = Show(offered);
        Attach.IsEnabled = offered && Prompt.IsEnabled && !choosingMedia && kinds.Length != 0;
        var wasEmpty = SelectedMedia.Visibility == Visibility.Collapsed;
        SelectedMedia.Draft(media.Items, kinds);
        if (wasEmpty == media.HasItems) UpdateComposerLimit();
        SelectedMedia.IsEnabled = !busy && !choosingMedia;
        var reason = media.Unsupported(kinds);
        var queue = media.HasItems && CanSteer;
        MediaHint.Visibility = Show(reason != null || queue);
        MediaHint.Text = reason ?? (queue, detail?.CanQueue) switch
        {
            (true, true) => "Attachments go with the queued follow-up. Remove them to steer the active task.",
            (true, _) => "Your attachments are saved here until you can send a follow-up.",
            _ => ""
        };
        UpdatePromptHint(CanSteer && !media.HasItems);
        return reason == null && !choosingMedia;
    }

    private void UpdateMediaFormats()
    {
        if (ReferenceEquals(mediaCapabilities, access) && mediaModel == ActiveModel && cachedMediaAvailable == WorkspaceMedia) return;
        mediaCapabilities = access;
        mediaModel = ActiveModel;
        cachedMediaAvailable = WorkspaceMedia;
        kinds = WorkspaceMedia ? access?.MediaFor(mediaModel) ?? [] : [];
        string hint = kinds.Length == 0 ? "Choose a model with media support." : $"Attach {string.Join(", ", kinds)}";
        if (kinds.Contains("image")) hint += " or paste an image (Ctrl+V)";
        ToolTipService.SetToolTip(Attach, hint);
        AutomationProperties.SetName(Attach, hint);
    }

    private void UpdatePromptHint(bool steer)
    {
        Steer.Visibility = Show(steer);
        var (placeholder, accessibleName) = (detail?.CanQueue, steer) switch
        {
            (null, _) when ChatWithoutRepository => ("Ask a question or plan a change…", "Start chat"),
            (null, _) => ("Describe a task…", "Task"),
            (true, true) => ("Steer this task or queue a follow-up…", "Task guidance or follow-up"),
            (false, true) => ("Steer this task…", "Task guidance or follow-up"),
            (true, false) => ("Queue a follow-up…", "Follow-up"),
            (false, false) => ("Request a follow-up…", "Follow-up")
        };
        if (Prompt.PlaceholderText != placeholder)
        {
            Prompt.PlaceholderText = placeholder;
            AutomationProperties.SetName(Prompt, accessibleName);
        }
    }

    private void RemoveAttachment(Guid id)
    {
        if (busy || choosingMedia) return;
        ViewModel.Attachments.Remove(id);
        UpdateSubmitButtons();
        Prompt.Focus(FocusState.Programmatic);
    }

    private async void ChooseMedia(object sender, RoutedEventArgs args)
    {
        if (!Attach.IsEnabled) return;
        await SelectAttachmentsAsync(() => AttachmentSources.PickAsync(this, kinds));
    }

    private void PasteMedia(object sender, TextControlPasteEventArgs args)
        => args.Handled = TryPasteMedia();

    // TextBox can ignore a clipboard that contains only a bitmap. Inspect explicit paste
    // gestures before the text editor handles them, leaving plain text paste untouched.
    private bool TryPasteMedia()
    {
        if (!Prompt.IsEnabled || busy || choosingMedia || access?.MediaInputs?.Count is not > 0) return false;

        try
        {
            return TryPasteMedia(Clipboard.GetContent());
        }
        catch (Exception error) when (AttachmentPreview.Unavailable(error))
        {
            return false;
        }
    }

    private bool TryPasteMedia(DataPackageView clipboard)
    {
        if (!clipboard.Contains(StandardDataFormats.Bitmap) && !clipboard.Contains(StandardDataFormats.StorageItems))
            return false;

        if (Attach.Visibility != Visibility.Visible || !Attach.IsEnabled)
        {
            Warn("Choose a model with media support before attaching files to a new task or follow-up.");
            return true;
        }

        _ = SelectAttachmentsAsync(() => AttachmentSources.PasteAsync(clipboard));
        return true;
    }

    private async Task SelectAttachmentsAsync(Func<Task<PromptAttachment[]>> select)
    {
        var peer = connection;
        var task = detail?.Id;
        choosingMedia = true;
        UpdateSubmitButtons();
        try
        {
            var selected = await select();
            if (closed || connection != peer || task != detail?.Id || selected.Length == 0) return;
            ViewModel.Attachments.Add(selected);
            Prompt.Focus(FocusState.Programmatic);
        }
        catch (Exception error) when (AttachmentPreview.Unavailable(error))
        {
            if (!closed && peer == connection && task == detail?.Id)
                Warn(error is InvalidDataException ? error.Message : "Couldn’t read the file. Choose a supported image, audio or video file.");
        }
        finally
        {
            choosingMedia = false;
            if (!closed) UpdateSubmitButtons();
        }
    }

    private void CancelUpload(object sender, RoutedEventArgs args) => uploading.Cancel();

    private async Task<bool> UploadAttachmentsAsync()
    {
        if (connection is not { } peer) return false;
        using var source = uploading.Start();
        UploadProgress.Value = 0;
        UploadPanel.Visibility = Visibility.Visible;
        var count = ViewModel.Attachments.Items.Length;
        UploadLabel.Text = count == 1 ? "Uploading attachment…" : $"Uploading {count} attachments…";
        var progress = new Progress<int>(percentage =>
        {
            if (!closed && source.IsCurrent) UploadProgress.Value = percentage;
        });

        try
        {
            await ViewModel.Attachments.UploadAsync(peer.Sessions, progress, source.Token);
            return !closed && peer == connection && !source.Token.IsCancellationRequested;
        }
        catch (Exception error) when (AttachmentPreview.Unavailable(error))
        {
            if (error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                throw;
            if (closed || peer != connection) return false;
            Warn(UploadFailure(error, source.Token.IsCancellationRequested));
            return false;
        }
        finally
        {
            if (source.Finish() && !closed) UploadPanel.Visibility = Visibility.Collapsed;
        }
    }

    private static string UploadFailure(Exception error, bool cancelled) => error switch
    {
        OperationCanceledException when cancelled => "Upload cancelled. Your message and attachments are still here.",
        InvalidDataException => error.Message,
        GaiaApiException { StatusCode: HttpStatusCode.RequestEntityTooLarge } => "Choose a smaller file.",
        GaiaApiException { StatusCode: HttpStatusCode.BadRequest or HttpStatusCode.Conflict } =>
            "The file could not be accepted. Check its format, then remove and reattach it.",
        _ => "Upload interrupted. Your draft is safe. Check the connection and send again."
    };
}
