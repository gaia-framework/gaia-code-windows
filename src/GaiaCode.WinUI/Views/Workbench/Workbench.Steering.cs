using System.Net;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly HashSet<Button> steeringActions = [];
    private SteeringRequest? pendingSteer;

    private bool CanSteer => access?.CanSteer(detail) == true;

    private async void SubmitSteer(object sender, RoutedEventArgs args)
    {
        if (connection is not { } peer || access is not { } capabilities || detail is not { } session ||
            !CanSteer || !CanInsertFollowUp || string.IsNullOrWhiteSpace(Prompt.Text))
            return;

        if (Prompt.Text.Trim().Length > 4000)
        {
            Warn("Shorten your guidance to 4,000 characters. Your draft is unchanged.");
            return;
        }

        var request = SteeringRequest.Prepare(session, Prompt.Text, pendingSteer);
        await GuardedAsync(async () =>
        {
            if (connection != peer || detail?.Id != request.Session || detail.Attempt != request.Attempt || !CanSteer)
                return;

            pendingSteer = request;
            CodeSession updated;
            try
            {
                updated = await peer.Sessions.SteerAsync(capabilities, session, request.Key, request.Prompt);
            }
            catch (Exception error) when (error is GaiaApiException { StatusCode: HttpStatusCode.Conflict }
                or HttpRequestException { StatusCode: HttpStatusCode.Conflict })
            {
                Warn("The task changed. Your guidance is still in the draft. Refresh to review the latest turn.");
                requiresRefresh = true;
                return;
            }

            if (closed || connection != peer || detail?.Id != session.Id)
                return;

            if (updated.Version >= detail.Version)
                Accept(updated);

            if (pendingSteer == request || !request.Confirmed(detail))
            {
                requiresRefresh = true;
                Warn("Delivery is unconfirmed. Refresh before retrying. Your draft is unchanged.");
                return;
            }

            ReturnToLatest();
        }, submitting: true);
    }

    private void ReconcileSteer(CodeSession snapshot)
    {
        if (pendingSteer is not { } request)
            return;

        if (request.Confirmed(snapshot))
        {
            if (Prompt.Text.Trim() == request.Prompt)
                Prompt.Text = "";

            pendingSteer = null;
        }
        else if (request.Session != snapshot.Id || request.Attempt != snapshot.Attempt)
        {
            pendingSteer = null;
        }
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
