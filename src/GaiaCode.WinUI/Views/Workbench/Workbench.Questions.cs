using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private (string Session, string Id)? displayedQuestion;
    private bool composerRequested;
    private bool preferQuestion;
    private readonly HashSet<Button> replies = [];

    private void RenderAgentQuestion()
    {
        var question = access?.Questions == true ? ViewModel.Conversation.Question : null;
        (string Session, string Id)? key = question == null ? null : (detail!.Id, question.Id);
        bool reviewing = detail is { State: "running", Approval: not null };
        bool opening = key != displayedQuestion || QuestionCard.Visibility != Visibility.Visible;
        if (!reviewing || key != displayedQuestion || !SameApproval(displayedApproval, detail?.Approval))
            preferQuestion = false;

        ViewQuestion.Visibility = ViewApproval.Visibility = Show(reviewing && question != null);
        QuestionCard.Visibility = Show(question != null && (!reviewing || preferQuestion));
        ResponseHint.Text = detail?.State switch
        {
            "review" => "Your reply starts a follow-up.",
            _ when reviewing => "Your reply won’t approve the tool request.",
            _ => "Work can continue while you reply."
        };

        // Some snapshots omit the pending question during a tool decision.
        // Keep its draft hidden until the same task confirms which question is next.
        if (reviewing && key == null && displayedQuestion?.Session == detail?.Id)
        {
            UpdateAnswerControls();
            return;
        }

        // The worker can complete, compact or change its version while the user is typing.
        // Keep the reply tied to this question only, never to the next question.
        if (key != displayedQuestion)
        {
            // Move focus before clearing the old draft. A focused TextBox scrolls the
            // viewport to its caret on the following layout pass.
            if (key != null && AgentAnswer.FocusState != FocusState.Unfocused &&
                QuestionCard.Visibility == Visibility.Visible && JumpToReply.Visibility == Visibility.Visible)
                JumpToReply.Focus(FocusState.Programmatic);

            displayedQuestion = key;
            composerRequested = false;
            AgentAnswer.Text = "";
            AgentQuestion.Text = question?.Text ?? "";
            var options = (question?.Options ?? [])
                .Where(option => !string.IsNullOrWhiteSpace(option))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            AnswerOptions.ItemsSource = options;
            AnswerOptions.Visibility = Show(options.Length > 0);
            if (key != null && CanvasGrid.ActualWidth < 950) paneOpen = false;
        }

        UpdateAnswerControls();

        // Start with the first line even if a previous answer or approval scrolled to the end.
        // Status refreshes must not move the reader back to the start of the same question.
        if (opening && key != null && QuestionCard.Visibility == Visibility.Visible)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (closed || key != displayedQuestion || QuestionCard.Visibility != Visibility.Visible) return;

                ComposerViewport.UpdateLayout();
                QuestionCard.StartBringIntoView(new BringIntoViewOptions
                {
                    AnimationDesired = false,
                    VerticalAlignmentRatio = 0
                });
            });
        }
    }

    private void FitQuestionActions(object sender, SizeChangedEventArgs args)
    {
        if (JumpToReply == null || ComposerViewport == null || QuestionCard == null) return;

        JumpToReply.Visibility = Show(ComposerViewport.ActualHeight > 0 &&
            QuestionCard.ActualHeight > ComposerViewport.ActualHeight + 1);
    }

    private void FocusReply(object sender, RoutedEventArgs args)
    {
        if (QuestionCard.Visibility != Visibility.Visible || AgentAnswer.IsReadOnly) return;

        AgentAnswer.Focus(FocusState.Programmatic);
        AgentAnswer.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = false,
            VerticalAlignmentRatio = 0.5
        });
    }

    private void SwitchRequest(object sender, RoutedEventArgs args)
    {
        if (busy || detail is not { State: "running", Approval: not null, Question: not null } ||
            access?.Questions != true)
            return;

        preferQuestion = ReferenceEquals(sender, ViewQuestion);
        RenderAgentQuestion();
        RenderApproval();
        LayoutPanes();
        ComposerViewport.UpdateLayout();
        ComposerViewport.ChangeView(null, 0, null, true);
        if (!preferQuestion)
            ApprovalReview.Focus(FocusState.Programmatic);
        else if (JumpToReply.Visibility == Visibility.Visible)
            JumpToReply.Focus(FocusState.Programmatic);
        else
            AgentAnswer.Focus(FocusState.Programmatic);
    }

    private void UpdateComposerLayout()
    {
        if (ComposerFields == null || CanvasGrid == null) return;
        var compact = !HasSavedPermissions && QuestionCard.Visibility == Visibility.Visible &&
            !composerRequested && CanvasGrid.ActualHeight is > 0 and < 620 &&
            Prompt.Text.Length == 0 && detail is { CanQueue: true } or { CanContinue: true };
        RevealComposer.Visibility = Show(compact);
        ComposerFields.Visibility = Show(!compact);
        RevealLabel.Text = detail?.CanQueue == true ? "Queue a follow-up" : "Write a follow-up";
    }

    private void OpenComposer(object sender, RoutedEventArgs args)
    {
        composerRequested = true;
        UpdateComposerLayout();
        Prompt.Focus(FocusState.Programmatic);
        Prompt.StartBringIntoView();
    }

    private void ReplyLoaded(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        replies.Add(button);
        MarkReply(button);
    }

    private void ReplyUnloaded(object sender, RoutedEventArgs args) => replies.Remove((Button)sender);

    private void MarkReply(Button button)
    {
        bool chosen = button.Tag is string option && option == AgentAnswer.Text;
        var next = chosen ? (Style)Application.Current.Resources["AccentButtonStyle"] : null;
        if (button.Style != next)
            button.Style = next;
        AutomationProperties.SetItemStatus(button, chosen ? "Selected reply" : "Suggested reply");
    }

    private void AnswerChanged(object sender, TextChangedEventArgs args)
    {
        UpdateAnswerControls();
        foreach (var button in replies) MarkReply(button);
    }

    private void UpdateAnswerControls()
    {
        if (SendAnswer == null || AgentAnswer == null) return;

        bool ready = QuestionCard.Visibility == Visibility.Visible && displayedQuestion != null &&
            !busy && !requiresRefresh && pendingStop == null;
        AgentAnswer.IsReadOnly = !ready;
        AnswerOptions.IsEnabled = ready;
        SkipQuestion.IsEnabled = ready && !dirty;
        SendAnswer.IsEnabled = ready && !dirty && !stale && !string.IsNullOrWhiteSpace(AgentAnswer.Text);
    }

    private void PickReply(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string suggestion } || AgentAnswer.IsReadOnly) return;
        AgentAnswer.Text = suggestion;
        AgentAnswer.SelectionStart = AgentAnswer.Text.Length;
        FocusReply(sender, args);
    }

    private async void RespondToQuestion(object sender, RoutedEventArgs args)
    {
        if (QuestionCard.Visibility != Visibility.Visible || access?.Questions != true || connection is not { } peer ||
            detail is not { Question: { } question } session ||
            displayedQuestion != (session.Id, question.Id) || busy || requiresRefresh || pendingStop != null || dirty) return;

        var skip = ReferenceEquals(sender, SkipQuestion);
        var text = AgentAnswer.Text.Trim();
        if (!skip && (stale || text.Length == 0)) return;

        // A failed write requires an explicit refresh. Never replay a possibly accepted answer.
        await GuardedAsync(async () =>
        {
            var result = skip
                ? await peer.Sessions.SkipQuestionAsync(session)
                : await peer.Sessions.AnswerQuestionAsync(session, text);
            if (closed || peer != connection || detail?.Id != session.Id) return;

            if (session.State == "review" && result.State != "review") ResetFiles();
            Accept(result);
            if (HasLocalWorktree && access.WorktreeStatus) await VerifyLocalAsync();
        }, submitting: true);
    }
}
