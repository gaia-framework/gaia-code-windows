using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly ReadRetry retryRead = new();
    private string pairedEndpoint = "";
    private const string Offline = "Connection interrupted. Retrying automatically…";

    // Never persist source, tokens or prompts. Only release a draft after the same
    // server has authorized this exact private session on a fresh pairing.
    private sealed record Resume(string Endpoint, string Id, string? Target, string Prompt, string? Model,
        string Comment, string? Revision, CodeFile? File, string? Source, CodeMergePreview? Merge);
    private Resume? resume;

    private async void RenewClick(object sender, RoutedEventArgs args)
    {
        if (connection != null && !busy)
            await GuardedAsync(ExpireAsync);
    }

    private async Task ExpireAsync()
    {
        if (connection == null) return;
        // A second outage can interrupt reauthorization after the session opens
        // but before the editor loads. Keep the original, complete draft.
        if (resume == null && detail != null)
            resume = new(pairedEndpoint, detail.Id, detail.TargetId, Prompt.Text,
                ModelPicker.SelectedItem as string, Comment.Text, detail.Review?.Revision,
                dirty ? opened : null, dirty ? Source.Text : null, dirty ? mergeDraft : null);
        Workspace.Visibility = Visibility.Collapsed;
        ClearShell();
        await DisconnectAsync();
        PairHeader.Text = "Pair again";
        Forget.Visibility = Show(resume != null);
        Endpoint.Text = pairedEndpoint;
        Warn(resume == null ? "Enter a new one-time code to continue." :
            "Enter a new one-time code for this server. Access to your previous session will be checked before restoring drafts.");
        Ticket.Focus(FocusState.Programmatic);
    }

    private async Task ResumeAsync(Resume prior)
    {
        await OpenAsync(prior.Id);
        if (detail == null || detail.Id != prior.Id || detail.TargetId != prior.Target) return;
        if (access?.CanChooseModel(detail) == true && prior.Model != null && access.SelectModel(prior.Model) == prior.Model)
            ModelPicker.SelectedItem = prior.Model;
        if (Send.Visibility == Visibility.Visible) Prompt.Text = prior.Prompt;
        if (detail.Review?.Revision == prior.Revision && access?.Allows(detail, "comment") == true)
            Comment.Text = prior.Comment;
        if (prior.File == null || prior.Source == null || !Interactive) return;
        View.SelectedItem = FilesTab;
        DisplayPanel();
        await LoadFilesAsync();
        if (await RestoreFileAsync(prior.File.Path))
        {
            if (opened?.Revision == prior.File.Revision && opened.Content == prior.File.Content)
            {
                mergeDraft = prior.Merge;
                Source.Text = prior.Source;
                MeasureEdit();
                return;
            }
        }
        // Never overwrite a newer revision even if the old filename is still present.
        await new ContentDialog
        {
            XamlRoot = Frame.XamlRoot,
            Title = "File changed while disconnected",
            Content = new TextBox
            {
                Header = "Copy your unsaved edits before closing",
                Text = prior.Source,
                IsReadOnly = true,
                AcceptsReturn = true,
                MaxHeight = 320
            },
            CloseButtonText = "Close"
        }.ShowAsync();
    }

    private async void Poll(object? sender, object args)
    {
        if (busy || polling || connection is not { } peer || closed || sending) return;
        var left = peer.ExpiresAt - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero)
        {
            await GuardedAsync(ExpireAsync);
            return;
        }
        Renewal.IsOpen = left <= TimeSpan.FromMinutes(2);
        if (Renewal.IsOpen) Renewal.Message = $"Pair again before {peer.ExpiresAt.LocalDateTime:t} to keep working.";
        if (retryRead.Pending && !retryRead.Due(Environment.TickCount64)) return;
        if (detail == null || !(detail.InProgress || agentOffline)) return;

        polling = true;
        try { await ReadStatusAsync(peer, detail); }
        finally { polling = false; }
    }

    private async Task ReadStatusAsync(CodeConnection peer, CodeSession current)
    {
        bool Relevant() => !closed && !busy && connection == peer && ReferenceEquals(current, detail);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (current.InProgress)
            {
                var next = await peer.Sessions.GetAsync(current.Id, limit.Token);
                if (!Relevant()) return;
                Recovered();
                if (next.Version > current.Version)
                {
                    Accept(next);
                    if (HasLocalWorktree && access?.WorktreeStatus == true)
                    {
                        stale = agentOffline = true;
                        CheckWorkspace.Content = "Verifying…";
                        UpdateControls();
                        await ReadStatusAsync(peer, next);
                        if (agentOffline && ReferenceEquals(detail, next)) SetWorkspaceStatus(null);
                    }
                    else UpdateControls();
                }
            }
            else if (agentOffline)
            {
                var fresh = await peer.IsWorktreeCurrentAsync(current, limit.Token);
                if (!Relevant()) return;
                Recovered();
                SetWorkspaceStatus(fresh);
            }
        }
        catch (ObjectDisposedException) when (!Relevant()) { }
        catch (Exception error) when (error is GaiaApiException or HttpRequestException or JsonException or
            OperationCanceledException or InvalidDataException)
        {
            if (!Relevant()) return;
            if (error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized } or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
                await GuardedAsync(ExpireAsync);
            else if (error is GaiaApiException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.NotFound })
            {
                await GuardedAsync(DisconnectAsync);
                Warn("Access to this workspace is no longer available.");
            }
            else if (agentOffline && error is GaiaApiException { StatusCode: HttpStatusCode.Conflict })
                SetWorkspaceStatus(false);
            else
            {
                retryRead.Fail(Environment.TickCount64);
                if (!agentOffline && !Feedback.IsOpen) Warn(Offline);
            }
        }
    }

    private void Recovered()
    {
        retryRead.Reset();
        if (Feedback.Message == Offline) Feedback.IsOpen = false;
    }
}
