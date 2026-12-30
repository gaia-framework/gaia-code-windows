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
    private readonly WorkbenchOperation pageRequest = new();
    private bool pausePaging;
    private bool? failedDirection;
    private double previousOffset;
    private int tailRequest;

    private void CancelPage()
    {
        pageRequest.Reset();
        failedDirection = null;
        previousOffset = 0;
        tailRequest++;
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
        ReviewDetails.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = false,
            VerticalAlignmentRatio = 1,
            VerticalOffset = -12
        });
        Observe(SettleTailAsync(++tailRequest), "Couldn’t reveal the latest message.");
    }

    private async Task SettleTailAsync(int request)
    {
        // Let a late call disclosure and the virtualized rows finish measuring.
        // Any input or task switch cancels this last alignment.
        await Task.Delay(100);
        if (request != tailRequest || closed || turns.HasLater || pageRequest.IsPending ||
            callPanel?.Active is true || Thread.Visibility != Visibility.Visible)
            return;

        Conversation.UpdateLayout();
        Conversation.ChangeView(null, Conversation.ScrollableHeight, null, true);
    }

    private async void ScrolledHistory(object sender, ScrollViewerViewChangedEventArgs args)
    {
        var offset = Conversation.VerticalOffset;
        var movement = offset - previousOffset;
        previousOffset = offset;
        if (pageRequest.IsPending || pausePaging || closed || detail == null ||
            Thread.Visibility != Visibility.Visible || Conversation.ScrollableHeight < 1)
            return;

        // The viewport can move down while virtual rows above the call are
        // measured. Only an upward move away from the call suspends following.
        if (callPanel?.Active is true && movement != 0 && !voiceAnchorPending)
        {
            var bottom = VoiceHost.TransformToVisual(Conversation).TransformPoint(default).Y + VoiceHost.ActualHeight;
            if (bottom <= Conversation.ViewportHeight + 12)
                readingEarlierCall = false;
            else if (movement < 0)
                readingEarlierCall = true;
        }

        var margin = Conversation.ViewportHeight * 1.25;
        if (movement < 0 && offset <= margin && turns.HasEarlier && failedDirection is not true)
            await LoadPageAsync(true);
        else if (movement > 0 && turns.HasLater && failedDirection is not false && Conversation.ScrollableHeight - offset <= margin)
            await LoadPageAsync(false);
    }

    private async Task LoadPageAsync(bool earlier)
    {
        if (pageRequest.IsPending || detail is not { } session || closed ||
            !(earlier ? turns.HasEarlier : turns.HasLater))
            return;

        int position = earlier ? turns.Start : turns.End;
        using var request = pageRequest.Start(TimeSpan.FromSeconds(20));
        failedDirection = null;
        var peer = connection;
        bool Current() => !closed && request.IsCurrent && detail?.Id == session.Id && peer == connection;
        UpdateHistory();

        try
        {
            var history = ConversationWindow.LocalPage(session, position, earlier) ??
                await FetchHistoryAsync(peer, session.Id, position, earlier, request.Token, Current);
            if (history == null || !Current()) return;

            pausePaging = true;
            turns.Apply(history, earlier);
            UpdateHistory();
            Conversation.UpdateLayout();
        }
        catch (Exception error) when (error is InvalidDataException or HttpRequestException or JsonException
            or GaiaApiException or OperationCanceledException)
        {
            if (Current()) failedDirection = earlier;
        }
        finally
        {
            if (request.Finish() && !closed) FinishPaging(session.Id);
        }
    }

    private async Task<CodeHistoryPage?> FetchHistoryAsync(CodeConnection? peer, string session, int position,
        bool earlier, CancellationToken token, Func<bool> current)
    {
        if (peer == null)
            throw new InvalidDataException("Pair again to read earlier turns.");

        await RenewIfDueAsync(peer, true);
        if (!current()) return null;
        return await peer.Sessions.GetHistoryPageAsync(session,
            before: earlier ? position : null, start: earlier ? null : position, cancellationToken: token);
    }

    private void FinishPaging(string session)
    {
        UpdateHistory();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (closed || detail?.Id != session || pageRequest.IsPending) return;
            previousOffset = Conversation.VerticalOffset;
            pausePaging = false;
        });
    }
}
