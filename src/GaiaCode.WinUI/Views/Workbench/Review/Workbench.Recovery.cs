using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using System.Net;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private (string Task, long Version, string Failure, string Revision, Guid Key)? pendingCheck;

    private async Task<CodeProjects> LoadOrganizationAsync(CodeConnection peer)
    {
        while (true)
        {
            try
            {
                return await peer.ProjectsAsync();
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or
                System.Text.Json.JsonException or InvalidDataException ||
                error is GaiaApiException { StatusCode: >= HttpStatusCode.InternalServerError })
            {
                if (closed || !await ConfirmAsync("Couldn’t load the task list",
                    "Refresh the projects and archive before opening this workspace.", "Retry")) throw;
            }
        }
    }

    private string FailureAction(CodeSession session) => session.Acknowledged(navigator.Find(session.Id))
        ? "Undo acknowledgment" : "Acknowledge failure";

    private void RenderRecovery(CodeSession? session)
    {
        var summary = session?.FailureSummary() ?? "";
        FailurePanel.Visibility = Show(summary.Length > 0);
        if (session == null || summary.Length == 0) return;

        FailureSummary.Text = summary;
        var acknowledge = navigator.Projects != null && access.CanAcknowledge(session);
        FailureAcknowledge.Visibility = Show(acknowledge);
        FailureAcknowledge.Content = FailureAction(session);
        AutomationProperties.SetName(FailureAcknowledge, FailureAction(session));
        FailureArchive.Visibility = Archive.Visibility;
        FailureArchive.Content = navigator.IsArchived(session) ? "Restore task" : "Archive task";
        FailureChanges.Visibility = Show(session.Review?.Files?.Length > 0);
        FailureContinue.Visibility = Show(access is { CanCreate: true } && session.CanContinue);
        RetryVerification.Visibility = Show(access.CanRetryCheck(session));
        var advice = "";
        if (acknowledge)
            advice = session.Acknowledged(navigator.Find(session.Id)) ? "Alert cleared. The failure stays in history."
                : "Clear this alert and keep the task in Recent. The failure stays in history.";
        if (session is { ContinuationAllowed: false }) advice += " Reconnect the host or start a new task with a new checkout.";
        if (session.Failure?.Outcome == "incomplete" && !access.CanRetryCheck(session))
            advice += " Retry requires a configured check, write access and a verified revision.";
        FailureAdvice.Text = advice.Trim();
        FailureAdvice.Visibility = Show(FailureAdvice.Text.Length > 0);
    }

    private void UpdateRecoveryControls(bool available)
    {
        FailureAcknowledge.IsEnabled = FailureArchive.IsEnabled = FailureChanges.IsEnabled = available;
        FailureContinue.IsEnabled = available && !awaitingSteerReceipt;
        RetryVerification.IsEnabled = available && !stale && !agentOffline;
    }

    private void ContinueFailure(object sender, RoutedEventArgs args)
    {
        if (access is not { CanCreate: true } || detail is not { CanContinue: true } || !Prompt.IsEnabled) return;
        Prompt.Focus(FocusState.Programmatic);
        Prompt.StartBringIntoView();
    }

    private async void AcknowledgeClick(object sender, RoutedEventArgs args)
    {
        if (detail is { } session) await AcknowledgeAsync(session);
    }

    private async Task AcknowledgeAsync(CodeSession session)
    {
        if (busy || closed || dirty || requiresRefresh) return;
        await GuardedAsync(() => SaveAcknowledgmentAsync(session));
        if (closed || connection == null) return;
        if (detail?.Id == session.Id && FailureAcknowledge.Visibility == Visibility.Visible)
            FailureAcknowledge.Focus(FocusState.Programmatic);
        else
            Search.Focus(FocusState.Programmatic);
    }

    private async Task SaveAcknowledgmentAsync(CodeSession session)
    {
        if (connection is not { } peer || access is not { } current || navigator.Projects is not { } projects ||
            !current.CanAcknowledge(session) || dirty || requiresRefresh) return;

        var acknowledged = !session.Acknowledged(navigator.Find(session.Id));
        try
        {
            var updated = await peer.Sessions.AcknowledgeFailureAsync(current, projects, session, acknowledged);
            if (closed || connection != peer || navigator.Projects != projects) return;
            navigator.Load(updated);
            RefreshProjects();
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            await RefreshConflictAsync(peer);
        }
    }

    private async Task RefreshConflictAsync(CodeConnection peer)
    {
        if (closed || connection != peer) return;
        await RefreshWorkspaceAsync();
        if (connection == peer) Warn("The session changed. Review its current status before trying again.");
    }

    private async void RetryVerificationClick(object sender, RoutedEventArgs args)
    {
        if (detail is not { } task || !access.CanRetryCheck(task)) return;
        await GuardedAsync(async () =>
        {
            if (await ConfirmAsync("Retry check?",
                "Run only the configured check for this revision. It may have side effects. No instructions will be sent.",
                "Retry check")) await RetryVerificationAsync(task);
        }, submitting: true);
    }

    private Guid CheckRequestId(CodeSession task, CodeFailure failure, string revision)
    {
        if (pendingCheck is { } previous && previous.Task == task.Id &&
            previous.Version == task.Version && previous.Failure == failure.Id && previous.Revision == revision)
            return previous.Key;

        var key = Guid.NewGuid();
        pendingCheck = (task.Id, task.Version, failure.Id, revision, key);
        return key;
    }

    private async Task RetryVerificationAsync(CodeSession task)
    {
        if (connection is not { } peer || access is not { } current || !current.CanRetryCheck(task) ||
            detail != task || closed || requiresRefresh || dirty || stale) return;
        await VerifyLocalAsync();
        if (closed || connection != peer || !ReferenceEquals(access, current) || !ReferenceEquals(detail, task) ||
            requiresRefresh || dirty || stale || agentOffline) return;

        if (task.Failure is not { Revision: { } revision } failure) return;
        var key = CheckRequestId(task, failure, revision);
        try
        {
            var result = await peer.Sessions.RetryCheckAsync(key, current, task);
            if (closed || connection != peer || detail != task) return;
            pendingCheck = null;
            Accept(result);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            await RefreshConflictAsync(peer);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException ||
            error is GaiaApiException { StatusCode: >= HttpStatusCode.InternalServerError })
        {
            if (closed || connection != peer) return;
            requiresRefresh = true;
            Warn("The check was not confirmed. Refresh and inspect activity before trying again.");
        }
    }
}
