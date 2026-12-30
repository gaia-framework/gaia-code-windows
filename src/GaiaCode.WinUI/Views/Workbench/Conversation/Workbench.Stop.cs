using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Services;
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private CodeSession? pendingStop;

    private async void StopTask(object sender, RoutedEventArgs args)
    {
        if (!Stop.IsEnabled || pendingStop != null || access?.CanCreate is not true ||
            connection is not { } peer || detail is not { CanStop: true } session)
            return;

        // Cancel only the wait for guidance. Its POST may already have succeeded.
        // Never transfer a Stop click to the next queued turn.
        if (steeringPost.IsPending && steeringSubmission is { } submission)
        {
            Stop.IsEnabled = false;
            await Task.WhenAll(steeringPost.CancelAsync(), submission);
            if (closed || connection != peer || pendingStop != null || detail is not { CanStop: true } current ||
                current.Id != session.Id || current.Attempt != session.Attempt)
                return;
            session = current;
        }

        await GuardedAsync(() => RequestStopAsync(peer, session), submitting: true);
    }

    private async Task RequestStopAsync(CodeConnection peer, CodeSession session)
    {
        bool Current() => !closed && connection == peer && ReferenceEquals(detail, session);

        if (!Current()) return;
        pendingStop = session;
        UpdateStopNotice();
        ApprovalCard.Visibility = QuestionCard.Visibility = Visibility.Collapsed;
        LayoutPanes();

        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var receipt = await peer.Sessions.StopAttemptAsync(session.Id, Guid.NewGuid(),
                session.Version, session.Attempt, limit.Token);
            if (!Current()) return;
            if (receipt.Version >= session.Version && receipt.State is "stopping" or "stopped" &&
                (session.Attempt == null || receipt.Attempt == session.Attempt))
            {
                Accept(receipt);
                return;
            }
        }
        catch (Exception error) when (CanCheckMutation(error))
        {
            // A lost response may have followed a successful write. Only read back from here.
        }
        catch
        {
            ClearStop();
            throw;
        }

        if (!Current()) return;
        await ReadStopReceiptAsync(peer, session, Current);
    }

    private async Task ReadStopReceiptAsync(CodeConnection peer, CodeSession session, Func<bool> currentRequest)
    {
        StopNoticeText.Text = "Checking stop status…";
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var current = await peer.Sessions.GetAsync(session.Id, limit.Token);
            if (currentRequest() && current.Version >= session.Version)
                Accept(current);
        }
        catch (Exception error) when (CanCheckMutation(error))
        {
            // Normal status polling continues after an outage. Keep decisions disabled until then.
            if (currentRequest()) Warn(Offline);
        }
        catch
        {
            ClearStop();
            throw;
        }
    }

    private static bool CanCheckMutation(Exception error) => error switch
    {
        GaiaApiException api => RetryableStatus(api.StatusCode),
        HttpRequestException http => http.StatusCode == null || RetryableStatus(http.StatusCode.Value),
        OperationCanceledException or IOException or InvalidDataException or JsonException => true,
        _ => false
    };

    private static bool RetryableStatus(HttpStatusCode status) =>
        status is HttpStatusCode.Conflict or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests ||
        (int)status >= 500;

    private void ReconcileStop(CodeSession snapshot)
    {
        if (pendingStop is not { } prior) return;
        pendingStop = null;
        if (prior.Id != snapshot.Id || !snapshot.CanStop) return;

        Warn(prior.Attempt != snapshot.Attempt
            ? "Another run is now active. The stop request did not apply to it."
            : "This run is still active. Select Stop again to retry.");
    }

    private void ClearStop()
    {
        pendingStop = null;
        UpdateStopNotice();
        RenderAgentQuestion();
        RenderApproval();
    }

    private void UpdateStopNotice()
    {
        var visible = pendingStop != null || detail?.State == "stopping";
        PendingActivity.Visibility = Show(!visible && ViewModel.Conversation.PendingActivity.Length > 0);
        StopNotice.Visibility = Show(visible);
        StopSpinner.IsActive = visible;
        StopNoticeText.Text = visible ? "Stopping task…" : "";
    }
}
