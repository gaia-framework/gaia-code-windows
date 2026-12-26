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

    // Prompts remain in memory. File contents are recovered separately after a fresh authorized read.
    private sealed record Resume(string Endpoint, EditorScope Scope, string Id, string? Target,
        string Prompt, string? Model, string Comment, string? Revision, CodeFile? File, EditorDraft? Fallback,
        string? QuestionId, string Answer);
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
        if (resume == null && detail != null && AccountScope is { } scope)
        {
            EditorDraft? fallback = null;
            if (dirty && CurrentDraft is { } file && opened != null)
            {
                savingDraft?.Cancel();
                if (!await PersistDraftAsync(file, debounce: false))
                    fallback = file.Capture(opened, EditedText(), mergeDraft?.MergeRevision, DateTimeOffset.UtcNow);
            }

            resume = new(pairedEndpoint, scope, detail.Id, detail.TargetId, Prompt.Text,
                ModelPicker.SelectedItem as string, Comment.Text, detail.Review?.Revision, dirty ? opened : null, fallback,
                displayedQuestion?.Id, AgentAnswer.Text);
        }

        Workspace.Visibility = Visibility.Collapsed;
        ClearShell();
        await DisconnectAsync(preserveDrafts: true);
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
        if (displayedQuestion is { } question && question.Id == prior.QuestionId) AgentAnswer.Text = prior.Answer;
        if (detail.Review?.Revision == prior.Revision && access?.Allows(detail, "comment") == true)
            Comment.Text = prior.Comment;
        if (prior.File == null || !Interactive) return;
        View.SelectedItem = FilesTab;
        DisplayPanel();
        await LoadFilesAsync();
        await RestoreFileAsync(prior.File.Path);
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
        if (detail == null || !(ShouldPollSession(detail) || agentOffline)) return;

        polling = true;
        try { await ReadStatusAsync(peer, detail); }
        finally { polling = false; }
    }

    private bool ShouldPollSession(CodeSession session) =>
        session.InProgress || (!agentOffline && !dirty && session.State == "review" &&
            (displayedQuestion != null || session.Compaction?.State == "compacting"));

    private async Task ReadStatusAsync(CodeConnection peer, CodeSession current)
    {
        bool Relevant() => !closed && !busy && connection == peer && ReferenceEquals(current, detail);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (ShouldPollSession(current))
            {
                var next = await peer.Sessions.GetAsync(current.Id, limit.Token);
                if (!Relevant() || dirty) return;
                Recovered();
                if (next.Version > current.Version)
                {
                    if (current.State == "review" && next.State != "review") ResetFiles();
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
