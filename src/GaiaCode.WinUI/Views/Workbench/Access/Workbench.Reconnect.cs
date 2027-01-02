using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Services;
using GaiaCode.Models;
using GaiaCode.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly ReadRetry retryRead = new();
    private readonly PairingRenewal pairing = new();
    private (CodeConnection Peer, Task Request)? renewing;
    private bool foreground;
    private string pairedEndpoint = "";
    private const string Offline = "Connection interrupted. Retrying automatically…";

    // Prompts remain in memory. File contents are recovered separately after a fresh authorized read.
    private sealed record Resume(string Endpoint, EditorScope Scope, string? Id, string? Target,
        string Prompt, string? Model, ReasoningOption? Effort, string Comment, string? Revision, CodeFile? File, EditorDraft? Fallback,
        string? QuestionId, string Answer, QuestionGroup? Group, SteeringRequest? PendingSteer,
        PromptAttachment[] Attachments, string? Delegation, string? AgentWorkspace, bool? LocalTarget, string? BranchName,
        CodeCheckoutOptions? Checkout = null, string? AttachTarget = null);
    private Resume? resume;

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args) =>
        SetForeground(args.WindowActivationState != WindowActivationState.Deactivated);

    private void SetForeground(bool active)
    {
        foreground = active;
        if (!foreground)
        {
            PauseSpeech();
            return;
        }

        if (connection == null) RetryOnActivation();
        if (connection != null)
        {
            pairing.RecordInput(DateTimeOffset.UtcNow);
            PollWorkspace();
        }
    }

    private void TrackPairingActivity()
    {
        Activated += OnWindowActivated;
        void TrackInput()
        {
            tailRequest++;
            pairing.RecordInput(DateTimeOffset.UtcNow);
        }

        var pointer = new PointerEventHandler((_, _) => TrackInput());
        Frame.AddHandler(UIElement.PointerPressedEvent, pointer, true);
        Frame.AddHandler(UIElement.PointerWheelChangedEvent, pointer, true);
        Frame.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, _) => TrackInput()), true);
    }

    private async Task RenewIfDueAsync(CodeConnection peer, bool active)
    {
        if (registration != null)
        {
            await EnsureTrustedAccessAsync(peer, active);
            return;
        }
        if (renewing is { } pending && pending.Peer == peer)
        {
            await pending.Request;
            return;
        }
        var now = DateTimeOffset.UtcNow;
        if (!pairing.TryBegin(now, peer.ExpiresAt, active, detail is { InProgress: true } || callPanel is { Active: true })) return;
        var request = RefreshTicketAsync(peer);
        renewing = (peer, request);
        try { await request; }
        finally
        {
            if (renewing?.Request == request) renewing = null;
        }
    }

    private async Task RefreshTicketAsync(CodeConnection peer)
    {
        var previous = peer.ExpiresAt;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await peer.RenewAsync(limit.Token);
            if (closed || connection != peer) return;
            pairing.Schedule(DateTimeOffset.UtcNow, peer.ExpiresAt, peer.Renewable && peer.ExpiresAt > previous);
        }
        catch (Exception error) when (error is GaiaApiException or HttpRequestException or JsonException or
            OperationCanceledException or InvalidOperationException)
        {
            if (closed || connection != peer) return;
            if (error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
                or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                throw;

            pairing.Interrupted(DateTimeOffset.UtcNow, peer.ExpiresAt);
        }
    }

    private async Task CheckPairingAsync(CodeConnection peer, bool active)
    {
        try { await RenewIfDueAsync(peer, active); }
        catch (Exception error) when (error is GaiaApiException or HttpRequestException)
        {
            if (!closed && connection == peer) await GuardedAsync(() => Task.FromException(error));
            return;
        }

        if (closed || connection != peer || busy) return;
        if (registration != null && !active) return;
        if (peer.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            await GuardedAsync(ExpireAsync);
            return;
        }
        Renewal.IsOpen = registration == null && !peer.Renewable && peer.ExpiresAt - DateTimeOffset.UtcNow <= TimeSpan.FromMinutes(2);
        if (Renewal.IsOpen)
            Renewal.Message = $"Pair again after {peer.ExpiresAt.LocalDateTime:t} to continue. Your task history is saved.";
    }

    private async void RenewClick(object sender, RoutedEventArgs args)
    {
        if (connection != null && !busy)
            await GuardedAsync(ExpireAsync);
    }

    private bool HasWorkspaceDraft => detail != null || Prompt.Text.Length > 0 ||
        TaskBranch.Text.Length > 0 || ViewModel.Attachments.HasItems;

    private async Task ExpireAsync()
    {
        if (connection == null) return;
        // A second outage can interrupt reauthorization after the session opens
        // but before the editor loads. Keep the original, complete draft.
        if (resume == null && AccountScope is { } scope && HasWorkspaceDraft)
        {
            var fallback = await CaptureUnsavedFileAsync();

            var target = detail != null ? detail.TargetId : (Target.SelectedItem as CodeTarget)?.Id;
            resume = new(pairedEndpoint, scope, detail?.Id, target, Prompt.Text,
                ActiveModel, ViewModel.Reasoning.Current, Comment.Text, detail?.Review?.Revision, dirty ? opened : null, fallback,
                displayedQuestion?.Id, AgentAnswer.Text, group, pendingSteer, ViewModel.Attachments.Items,
                RequestedDelegation, RequestedAgentWorkspace, PermissionTarget?.Local, ChoosingRepository ? TaskBranch.Text : null,
                ChoosingRepository ? Checkout.Value : null, CanAttachRepository ? PermissionTarget?.Id : null);
        }

        Workspace.Visibility = Visibility.Collapsed;
        ClearShell();
        await DisconnectAsync(preserveDrafts: true);
        if (registration != null)
        {
            await RestoreRegistrationAsync();
            return;
        }
        PairHeader.Text = "Reconnect to your workspace";
        Forget.Visibility = Show(resume != null);
        Endpoint.Text = pairedEndpoint;
        Warn(resume == null ? "Enter a new one-time code to continue. Your task history is saved." :
            "Your task history is saved. Reconnect with a fresh code for this account to restore your drafts.");
        Ticket.Focus(FocusState.Programmatic);
    }

    private async Task<EditorDraft?> CaptureUnsavedFileAsync()
    {
        if (!dirty || CurrentDraft is not { } file || await PersistDraftAsync(file, debounce: false)) return null;
        return opened != null && file == CurrentDraft
            ? file.Capture(opened, EditedText(), mergeDraft?.MergeRevision, DateTimeOffset.UtcNow)
            : null;
    }

    private async Task ResumeAsync(Resume prior)
    {
        if (prior.Id != null)
        {
            await OpenAsync(prior.Id);
            if (detail == null || detail.Id != prior.Id || detail.TargetId != prior.Target) return;
        }
        if (prior.Id == null || CanAttachRepository) RestoreRepository(prior);
        RestoreComposer(prior);
        if (detail == null) return;

        RestoreResponses(prior, detail);
        if (prior.File == null || !Interactive) return;
        View.SelectedItem = FilesTab;
        DisplayPanel();
        await LoadFilesAsync();
        await RestoreFileAsync(prior.File.Path);
    }

    private void RestoreRepository(Resume prior)
    {
        var selected = prior.Id == null ? prior.Target : prior.AttachTarget;
        useRepository = prior.Checkout != null || selected != null;
        Target.SelectedItem = access?.Targets?.FirstOrDefault(target => target.Id == selected);
        if (Target.SelectedItem is CodeTarget target && prior.Checkout is { } checkout)
        {
            Checkout.Restore(target, checkout);
            UpdatePermissions();
        }
        TaskBranch.Text = prior.BranchName ?? "";
        Render();
        if (ChoosingRepository && Target.SelectedItem == null) Warn("Choose a repository for your restored draft.");
    }

    private void RestoreComposer(Resume prior)
    {
        if (access?.CanChooseModel(detail) is true && prior.Model != null && access.SelectModel(prior.Model) == prior.Model)
            Generation.ModelList.SelectedItem = prior.Model;
        if (prior.Model == ActiveModel && prior.Effort is { } effort && ViewModel.Reasoning.Options.Contains(effort))
            Generation.EffortList.SelectedItem = ViewModel.Reasoning.Options.Single(item => item == effort);
        ViewModel.Attachments.Add(prior.Attachments);
        if (detail == null && prior.Delegation != null && access?.SupportsDelegation(prior.Delegation) is true)
        {
            DelegationPicker.SelectedItem = DelegationPicker.Items.Cast<DelegationMode>().First(item => item.Id == prior.Delegation);
            var workspace = PermissionTarget?.Id == prior.Target && PermissionTarget?.Local == prior.LocalTarget
                ? prior.AgentWorkspace : null;
            var choices = WorkspacePicker.Items.Cast<AgentWorkspaceChoice>();
            WorkspacePicker.SelectedItem = choices.FirstOrDefault(choice => choice.Id == workspace)
                ?? choices.FirstOrDefault(choice => choice.Id == null);
        }
        Prompt.Text = prior.Prompt;
        UpdateSubmitButtons();
    }

    private void RestoreResponses(Resume prior, CodeSession session)
    {
        pendingSteer = prior.PendingSteer;
        ReconcileSteer(session);

        if (displayedQuestion is { } question && question.Id == prior.QuestionId && session.Question is { } pending)
        {
            if (prior.Group is { } restored && restored.Merge(pending))
            {
                group = restored;
                ShowGroupPage();
            }
            else if (pending.Items == null)
                AgentAnswer.Text = prior.Answer;
        }
        if (session.Review?.Revision == prior.Revision && access?.Allows(session, "comment") is true)
        {
            Comment.Text = prior.Comment;
            ToggleComment.IsChecked = !string.IsNullOrWhiteSpace(prior.Comment);
            UpdateCommentEditor();
        }
    }

    private void Poll(object? sender, object args) => PollWorkspace();

    private void PollWorkspace() => Observe(PollAsync(), "Couldn’t refresh the workspace.");

    private async Task PollAsync()
    {
        if (busy || polling || connection is not { } peer || closed || sending) return;
        polling = true;
        try
        {
            var interactive = foreground && Visible &&
                AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };
            if (!await PreparePollAsync(peer, interactive)) return;
            if (retryRead.Pending && !retryRead.Due(Environment.TickCount64)) return;
            if (interactive && Workspace.IsPaneOpen && !retryRead.Pending)
                Observe(RefreshActiveSessionsAsync(peer), "Couldn’t update other sessions.");
            if (pendingVoiceRead != null && !dirty)
                await RefreshVoiceSessionAsync();
            else if (detail != null && (ShouldPollSession(detail) || agentOffline))
                await ReadStatusAsync(peer, detail);
        }
        finally { polling = false; }
    }

    private async Task<bool> PreparePollAsync(CodeConnection peer, bool interactive)
    {
        if (registration != null)
        {
            if (!interactive || !pairing.RecentInput(DateTimeOffset.UtcNow)) return false;
            await RememberWorkspaceAsync(exiting: false);
            if (closed || busy || sending || connection != peer) return false;
        }
        await CheckPairingAsync(peer, interactive);
        return !closed && !busy && !sending && peer == connection && peer.ExpiresAt > DateTimeOffset.UtcNow;
    }

    private bool ShouldPollSession(CodeSession session) =>
        session.InProgress || callPanel is { Active: true } && !agentOffline && !dirty ||
        (!agentOffline && !dirty && session.State == "review" &&
            (displayedQuestion != null || session.Compaction?.State == "compacting"));

    private async Task ReadStatusAsync(CodeConnection peer, CodeSession current)
    {
        var stopAtRead = pendingStop;
        bool Relevant() => !closed && !busy && connection == peer && ReferenceEquals(current, detail) &&
            ReferenceEquals(stopAtRead, pendingStop);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (ShouldPollSession(current))
            {
                var next = await peer.Sessions.GetAsync(current.Id, limit.Token);
                if (!Relevant() || dirty) return;
                Recovered();
                if (SessionChanged(current, next)) await AcceptPolledSessionAsync(peer, current, next);
            }
            else if (agentOffline)
            {
                var fresh = await peer.IsWorktreeCurrentAsync(current, limit.Token);
                if (!Relevant()) return;
                Recovered();
                SetWorkspaceStatus(fresh);
            }
        }
        catch (ObjectDisposedException) when (!Relevant())
        {
            // The previous pairing closed while the read was in flight.
        }
        catch (Exception error) when (error is GaiaApiException or HttpRequestException or JsonException or
            OperationCanceledException or InvalidDataException)
        {
            if (!Relevant()) return;
            await HandleStatusErrorAsync(error);
        }
    }

    private bool SessionChanged(CodeSession current, CodeSession next) =>
        next.Version > current.Version ||
        next.Version == current.Version && (pendingStop != null || pendingSteer?.Confirmed(next) is true ||
            current.State != next.State || current.Attempt != next.Attempt || current.Steerable != next.Steerable ||
            !(current.Steering ?? []).SequenceEqual(next.Steering ?? []) ||
            !SameApproval(current.Approval, next.Approval) ||
            !SameVoiceDrafts(current.Question, next.Question));

    private async Task AcceptPolledSessionAsync(CodeConnection peer, CodeSession current, CodeSession next)
    {
        if (current.State == "review" && next.State != "review") ResetFiles();
        Accept(next);
        if (CanVerifyWorktree)
        {
            stale = agentOffline = true;
            CheckWorkspace.Content = "Verifying…";
            UpdateControls();
            await ReadStatusAsync(peer, next);
            if (agentOffline && ReferenceEquals(detail, next)) SetWorkspaceStatus(null);
        }
        else UpdateControls();
    }

    private async Task HandleStatusErrorAsync(Exception error)
    {
        if (error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized } or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
            await GuardedAsync(ExpireAsync);
        else if (error is GaiaApiException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.NotFound })
        {
            if (ExplainVerification(error)) return;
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

    private void Recovered()
    {
        retryRead.Reset();
        if (Feedback.Message == Offline) Feedback.IsOpen = false;
    }
}
