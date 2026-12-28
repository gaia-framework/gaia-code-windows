using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly ConversationWindow turns = new();
    private CancellationTokenSource? pageRequest;
    private bool pausePaging;
    private bool? failedDirection;
    private double previousOffset;

    private void CancelPage()
    {
        pageRequest?.Cancel();
        pageRequest = null;
        failedDirection = null;
        previousOffset = 0;
        pausePaging = false;
    }

    private void UpdateHistory()
    {
        bool latest = !turns.HasLater;
        History.Visibility = Show(turns.Rows.Count != 0);
        LatestSection.Visibility = VoiceHost.Visibility = Show(latest);
        ReviewDetails.Visibility = Show(latest && detail != null);
        RetryHistoryPage.Visibility = Show(failedDirection != null);
        if (failedDirection is { } earlier)
        {
            RetryHistoryPage.Content = earlier ? "Retry loading older messages" : "Retry loading newer messages";
            RetryHistoryPage.VerticalAlignment = earlier ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        }
    }

    private async void RetryPage(object sender, RoutedEventArgs args)
    {
        if (failedDirection is { } earlier)
            await LoadPageAsync(earlier);
    }

    private void ReturnToLatest()
    {
        CancelPage();
        if (turns.HasLater)
            turns.Latest();
        UpdateHistory();
        ScrollToLatest();
    }

    private void ScrollToLatest()
    {
        if (closed || turns.HasLater || Thread.Visibility != Visibility.Visible) return;
        Conversation.UpdateLayout();
        Conversation.ChangeView(null, Conversation.ScrollableHeight, null, true);

        // The virtualized rows can replace estimated heights during the scroll.
        // Anchor to the footer itself so its last action remains visible.
        ReviewDetails.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = false,
            VerticalAlignmentRatio = 1,
            VerticalOffset = -12
        });
    }

    private async void ScrolledHistory(object sender, ScrollViewerViewChangedEventArgs args)
    {
        var offset = Conversation.VerticalOffset;
        var movement = offset - previousOffset;
        previousOffset = offset;
        if (pageRequest != null || pausePaging || closed || detail == null ||
            Thread.Visibility != Visibility.Visible || Conversation.ScrollableHeight < 1)
            return;

        // The viewport can move down while virtual rows above the call are
        // measured. Only an upward move away from the call suspends following.
        if (callPanel?.Active == true && movement != 0 && !voiceAnchorPending)
        {
            var bottom = VoiceHost.TransformToVisual(Conversation).TransformPoint(default).Y + VoiceHost.ActualHeight;
            if (bottom <= Conversation.ViewportHeight + 12)
                readingEarlierCall = false;
            else if (movement < 0)
                readingEarlierCall = true;
        }

        var margin = Conversation.ViewportHeight * 1.25;
        if (movement < 0 && offset <= margin && turns.HasEarlier && failedDirection != true)
            await LoadPageAsync(true);
        else if (movement > 0 && turns.HasLater && failedDirection != false && Conversation.ScrollableHeight - offset <= margin)
            await LoadPageAsync(false);
    }

    private async Task LoadPageAsync(bool earlier)
    {
        if (pageRequest != null || detail is not { } session || closed ||
            !(earlier ? turns.HasEarlier : turns.HasLater))
            return;

        int position = earlier ? turns.Start : turns.End;
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        pageRequest = request;
        failedDirection = null;
        var peer = connection;
        UpdateHistory();

        try
        {
            var page = ConversationWindow.LocalPage(session, position, earlier);
            if (page == null)
            {
                if (peer == null)
                    throw new InvalidDataException("Pair again to read earlier turns.");

                await RenewIfDueAsync(peer, true);
                page = await peer.Sessions.GetHistoryPageAsync(session.Id,
                    before: earlier ? position : null, start: earlier ? null : position, cancellationToken: request.Token);
            }

            if (closed || pageRequest != request || detail?.Id != session.Id || peer != connection)
                return;

            pausePaging = true;
            turns.Apply(page, earlier);
            UpdateHistory();
            Conversation.UpdateLayout();
        }
        catch (Exception error) when (error is InvalidDataException or HttpRequestException or JsonException
            or GaiaApiException or OperationCanceledException)
        {
            if (!closed && pageRequest == request)
            {
                failedDirection = earlier;
            }
        }
        finally
        {
            if (!closed && pageRequest == request)
            {
                pageRequest = null;
                UpdateHistory();
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (closed || detail?.Id != session.Id || pageRequest != null) return;
                    previousOffset = Conversation.VerticalOffset;
                    pausePaging = false;
                });
            }
        }
    }
}
