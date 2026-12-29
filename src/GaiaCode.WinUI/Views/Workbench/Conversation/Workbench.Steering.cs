using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Models;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly HashSet<Button> steeringActions = [];
    private SteeringRequest? pendingSteer;
    private readonly WorkbenchOperation steeringPost = new();
    private Task? steeringSubmission;
    private const string SteeringUnconfirmed = "Delivery is unconfirmed. Refresh before retrying. Your draft is unchanged.";
    private const string SteeringChanged = "The task changed before delivery was confirmed. Review your draft before sending it again.";
    private bool awaitingSteerReceipt;

    private bool CanSteer => access?.CanSteer(detail) is true;

    private async void SubmitSteer(object sender, RoutedEventArgs args)
    {
        if (connection is not { } peer || access is not { } capabilities || detail is not { } session ||
            !CanSteer || ViewModel.Attachments.HasItems || !CanInsertFollowUp || string.IsNullOrWhiteSpace(Prompt.Text))
            return;

        if (Prompt.Text.Trim().Length > 4000)
        {
            Warn("Shorten your guidance to 4,000 characters. Your draft is unchanged.");
            return;
        }

        var request = SteeringRequest.Prepare(session, Prompt.Text, pendingSteer);
        steeringSubmission = GuardedAsync(() => PostSteerAsync(peer, capabilities, session, request), submitting: true);
        await steeringSubmission;
        steeringSubmission = null;
    }

    private async Task PostSteerAsync(CodeConnection peer, CodeCapabilities capabilities, CodeSession session,
        SteeringRequest request)
    {
        if (connection != peer || detail?.Id != request.Session || detail.Attempt != request.Attempt || !CanSteer)
            return;

        pendingSteer = request;
        CodeSession updated;
        try
        {
            using var limit = steeringPost.Start(TimeSpan.FromSeconds(6));
            Stop.IsEnabled = session.CanStop && pendingStop == null;
            updated = await peer.Sessions.SteerAsync(capabilities, session, request.Key, request.Prompt, limit.Token);
        }
        catch (Exception error) when (error is GaiaApiException { StatusCode: HttpStatusCode.Conflict }
            or HttpRequestException { StatusCode: HttpStatusCode.Conflict })
        {
            Warn("The task changed. Your guidance is still in the draft. Refresh to review the latest turn.");
            requiresRefresh = true;
            return;
        }
        catch (Exception error) when (CanCheckMutation(error))
        {
            if (!closed && connection == peer && pendingSteer == request)
                AwaitSteeringReceipt();
            return;
        }

        if (closed || connection != peer || detail?.Id != session.Id) return;
        ConfirmSteer(updated, request);
    }

    private void ConfirmSteer(CodeSession updated, SteeringRequest request)
    {
        if (detail == null) return;
        if (updated.Version >= detail.Version)
            Accept(updated);

        if (!request.Confirmed(detail))
        {
            if (pendingSteer == request) AwaitSteeringReceipt();
            else Warn(SteeringChanged);
            return;
        }

        ReturnToLatest();
    }

    // Block only the composer. Stop and status reads must still work if the POST was lost.
    private void AwaitSteeringReceipt()
    {
        awaitingSteerReceipt = true;
        Warn(SteeringUnconfirmed);
    }

    private void ReconcileSteer(CodeSession snapshot)
    {
        if (pendingSteer is not { } request)
            return;

        var confirmed = request.Confirmed(snapshot);
        if (!confirmed && request.Session == snapshot.Id && request.Attempt == snapshot.Attempt)
            return;

        pendingSteer = null;
        if (confirmed && Prompt.Text.Trim() == request.Prompt)
            Prompt.Text = "";
        if (!awaitingSteerReceipt) return;
        awaitingSteerReceipt = false;
        if (Feedback.Message != SteeringUnconfirmed) return;
        if (confirmed) Feedback.IsOpen = false;
        else Warn(SteeringChanged);
    }

    private void ConnectSteeringAction(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        steeringActions.Add(button);
        UpdateSteeringAction(button);
    }

    private void ReleaseSteeringAction(object sender, RoutedEventArgs args)
        => steeringActions.Remove((Button)sender);

    private void RebindSteeringAction(FrameworkElement sender, DataContextChangedEventArgs args)
        => UpdateSteeringAction((Button)sender);

    private void UpdateSteeringAction(Button button)
    {
        button.Visibility = Show(OffersFollowUp && button.DataContext is SteeringMessage { CanReuse: true });
        button.IsEnabled = CanInsertFollowUp;
    }

    private void ReuseSteering(object sender, RoutedEventArgs args)
    {
        if (!CanInsertFollowUp || sender is not Button { DataContext: SteeringMessage { CanReuse: true } item } button ||
            !steeringActions.Contains(button) || detail is not { } session)
            return;

        if (ViewModel.Conversation.Steering.Contains(item) ||
            turns.Rows.Any(row => turns.Contains(session.Id, row) && row.Steering.Contains(item)))
            InsertFollowUp(item.Prompt, quote: false);
    }
}
