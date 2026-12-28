using GaiaCode.Services;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly HashSet<Button> promptActions = [];

    private bool OffersFollowUp => access?.CanCreate == true &&
        (detail is { CanContinue: true } or { CanQueue: true } || CanSteer);

    private bool CanInsertFollowUp => !closed && connection != null && OffersFollowUp &&
        !busy && !dirty && !requiresRefresh && pendingStop == null &&
        Prompt.IsEnabled && Prompt.Visibility == Visibility.Visible;

    private void ConnectPrompt(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        promptActions.Add(button);
        UpdateReuseAction(button);
    }

    private void ReleasePrompt(object sender, RoutedEventArgs args) => promptActions.Remove((Button)sender);

    private void UpdateReuseAction(Button button)
    {
        // The header may contain a session title when no actual prompt is available.
        button.Visibility = Show(OffersFollowUp && (button != ReuseLatest ||
            !string.IsNullOrWhiteSpace(detail?.History?.LastOrDefault()?.Prompt)));
        button.IsEnabled = CanInsertFollowUp;
    }

    private void UpdateQuoteAction(ReplyActions bar)
    {
        bool final = (bar != TurnActions && bar != SummaryActions) || detail?.InProgress == false;
        bool available = OffersFollowUp && final && !string.IsNullOrWhiteSpace(bar.Answer);
        bar.SetQuoteAction(available ? QuoteReply : null, CanInsertFollowUp);
    }

    private void RefreshFollowUpActions()
    {
        foreach (var button in promptActions)
            UpdateReuseAction(button);

        foreach (var bar in actionBars)
            UpdateQuoteAction(bar);

        foreach (var button in steeringActions)
            UpdateSteeringAction(button);
    }

    private void ReusePrompt(object sender, RoutedEventArgs args)
    {
        if (!CanInsertFollowUp || detail is not { } session ||
            sender is not Button button || !promptActions.Contains(button))
            return;

        if (button == ReuseLatest)
        {
            if (session.History?.LastOrDefault()?.Prompt is { } prompt && TitleText.Text == prompt)
                InsertFollowUp(prompt, quote: false);
        }
        else if (button.DataContext is ConversationTurn turn && turns.Contains(session.Id, turn))
        {
            InsertFollowUp(turn.Prompt, quote: false);
        }
    }

    private void QuoteReply(ReplyActions bar)
    {
        if (!CanInsertFollowUp || detail is not { } session || !actionBars.Contains(bar))
            return;

        bool current = bar == TurnActions || bar == SummaryActions;
        bool matches = current
            ? !session.InProgress && bar.Index == turns.LatestIndex &&
                session.History?.LastOrDefault()?.Summary == bar.Answer
            : bar.DataContext is ConversationTurn turn && turns.Contains(session.Id, turn) &&
                turn.Index == bar.Index && turn.Summary == bar.Answer;
        if (matches)
            InsertFollowUp(bar.Answer, quote: true);
    }

    private void InsertFollowUp(string message, bool quote)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        if (FollowUpDraft.Append(Prompt.Text, message, quote) is not { } next)
        {
            Warn("This would exceed the 4,000-character follow-up limit. Your draft is unchanged.");
            return;
        }

        Prompt.Text = next;
        OpenComposer(Prompt, new RoutedEventArgs());
        Prompt.Select(Prompt.Text.Length, 0);
    }
}
