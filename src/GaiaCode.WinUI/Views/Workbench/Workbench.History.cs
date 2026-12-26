using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly ConversationWindow turns = new();
    private CancellationTokenSource? pageRequest;
    private bool pausePaging;
    private bool pageFailed;
    private double previousOffset;

    private void CancelPage()
    {
        pageRequest?.Cancel();
        pageRequest = null;
        pageFailed = false;
        previousOffset = 0;
    }

    private void UpdateHistory()
    {
        bool latest = !turns.HasLater;
        bool ready = pageRequest == null;
        TurnNavigation.Visibility = Show(turns.Total > ConversationWindow.PageSize);
        TurnLabel.Text = $"Turns {turns.Start + 1:N0}–{(latest ? turns.Total : turns.End):N0} of {turns.Total:N0}";
        History.Visibility = Show(turns.Rows.Count != 0);
        LatestSection.Visibility = VoiceHost.Visibility = Show(latest);
        ReviewDetails.Visibility = Show(latest && detail != null);
        EarlierTurns.Visibility = Show(turns.HasEarlier);
        LaterTurns.Visibility = Show(!latest);
        EarlierTurns.IsEnabled = LaterTurns.IsEnabled = TurnRange.IsEnabled = FirstTurn.IsEnabled = ready;
        EarlierTurns.Content = ready ? "Earlier turns" : "Loading…";
        LaterTurns.Content = ready ? "Later turns" : "Loading…";
    }

    private void ShowLatestTurn(object sender, RoutedEventArgs args) => ReturnToLatest();

    private void ReturnToLatest()
    {
        CancelPage();
        turns.Latest();
        UpdateHistory();
        BringTurnIntoView(TitleText);
    }

    private void BringTurnIntoView(UIElement element)
    {
        Conversation.UpdateLayout();
        element.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = false,
            VerticalAlignmentRatio = 0
        });
    }

    private async void ShowFirstTurn(object sender, RoutedEventArgs args) =>
        await LoadPageAsync(false, 0);

    private async void ShowEarlierTurns(object sender, RoutedEventArgs args) =>
        await LoadPageAsync(true);

    private async void ShowLaterTurns(object sender, RoutedEventArgs args) =>
        await LoadPageAsync(false);

    private void PreparePosition(object sender, object args)
    {
        Position.Maximum = turns.Total;
        Position.Value = turns.Start + 1;
    }

    private void PositionKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != Windows.System.VirtualKey.Enter)
            return;

        args.Handled = true;
        GoToTurn(sender, args);
    }

    private async void GoToTurn(object sender, RoutedEventArgs args)
    {
        if (!int.TryParse(Position.Text, out int position) || position < 1 || position > turns.Total)
            return;

        PositionFlyout.Hide();
        if (position == turns.Total)
            ReturnToLatest();
        else
            await LoadPageAsync(false, position - 1);
    }

    private async void ScrolledHistory(object sender, ScrollViewerViewChangedEventArgs args)
    {
        var offset = Conversation.VerticalOffset;
        var movement = offset - previousOffset;
        previousOffset = offset;
        if (pageRequest != null || pageFailed || pausePaging || closed || detail == null ||
            Thread.Visibility != Visibility.Visible || Conversation.ScrollableHeight < 1)
            return;

        var margin = Conversation.ViewportHeight * 1.25;
        if (movement < 0 && offset <= margin && turns.HasEarlier)
            await LoadPageAsync(true);
        else if (movement > 0 && turns.HasLater && Conversation.ScrollableHeight - offset <= margin)
            await LoadPageAsync(false);
    }

    private async Task LoadPageAsync(bool earlier, int? jump = null)
    {
        if (pageRequest != null || detail is not { } session || closed ||
            jump == null && !(earlier ? turns.HasEarlier : turns.HasLater))
            return;

        int position = jump ?? (earlier ? turns.Start : turns.End);
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        pageRequest = request;
        pageFailed = false;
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
            turns.Apply(page, earlier, jump.HasValue);
            UpdateHistory();
            Conversation.UpdateLayout();
            if (jump.HasValue)
            {
                Conversation.ChangeView(null, 0, null, true);
                BringTurnIntoView(History.GetOrCreateElement(0));
            }
        }
        catch (Exception error) when (error is InvalidDataException or HttpRequestException or JsonException
            or GaiaApiException or OperationCanceledException)
        {
            if (!closed && pageRequest == request)
            {
                pageFailed = true;
                Warn("Couldn’t load these turns. Try again or refresh the conversation.");
            }
        }
        finally
        {
            if (!closed && pageRequest == request)
            {
                pageRequest = null;
                UpdateHistory();
                DispatcherQueue.TryEnqueue(() => pausePaging = false);
            }
        }
    }
}
