using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private (string Session, string Id)? displayedQuestion;
    private int questionTurn;
    private int priorReplies;
    private bool composerRequested;
    private bool preferQuestion;
    private readonly HashSet<Button> replies = [];

    private void RenderAgentQuestion()
    {
        var question = access?.Questions is true && detail != null ? ViewModel.Conversation.Question : null;
        (string Session, string Id)? key = question == null || detail == null ? null : (detail.Id, question.Id);
        bool reviewing = detail is { State: "running", Approval: not null };
        bool opening = key != displayedQuestion || QuestionCard.Visibility != Visibility.Visible;
        SetQuestionVisibility(key, question, reviewing);

        // Some snapshots omit the pending question during a tool decision.
        // Keep its draft hidden until the same task confirms which question is next.
        if (reviewing && key == null && displayedQuestion?.Session == detail?.Id && !GroupAnsweredOnServer())
        {
            UpdateAnswerControls();
            return;
        }

        // The worker can complete, compact or change its version while the user is typing.
        // Keep the reply tied to this question only, never to the next question.
        bool replacingFocusedReply = key != displayedQuestion && AgentAnswer.FocusState != FocusState.Unfocused;
        if (key != displayedQuestion)
        {
            BeginQuestion(key, question);
        }
        else if (group != null && question != null)
        {
            opening |= MergeQuestion(group, question);
        }

        UpdateAnswerControls();

        // Start with the first line even if a previous answer or approval scrolled to the end.
        // Status refreshes must not move the reader back to the start of the same question.
        if (opening && key != null && QuestionCard.Visibility == Visibility.Visible)
            ScrollToQuestion(replacingFocusedReply);
    }

    private void SetQuestionVisibility((string Session, string Id)? key, CodePendingQuestion? question, bool reviewing)
    {
        if (!reviewing || key != displayedQuestion || !SameApproval(displayedApproval, detail?.Approval))
            preferQuestion = false;

        ViewQuestion.Visibility = ViewApproval.Visibility = CallApproval.Visibility = Show(reviewing && question != null);
        QuestionCard.Visibility = Show(question != null && (!reviewing || preferQuestion));
        if (key != displayedQuestion || QuestionCard.Visibility != Visibility.Visible)
            SetQuestionFolded(false);

        ResponseHint.Text = detail?.State switch
        {
            "review" => "Your reply starts a follow-up.",
            _ when reviewing => "Your reply won’t approve the tool request.",
            _ when question?.Items != null => "Work can continue while you reply.",
            _ => "If the task finishes first, your reply starts a follow-up."
        };
    }

    private void BeginQuestion((string Session, string Id)? key, CodePendingQuestion? question)
    {
        if (group != null && displayedQuestion is { } old && old.Session == detail?.Id)
            _ = EndGroupAsync(GroupFile, old.Session, detail.TargetId);

        // Move focus before clearing the old draft. A focused TextBox scrolls the
        // viewport to its caret on the following layout pass.
        if (key != null && AgentAnswer.FocusState != FocusState.Unfocused &&
            QuestionCard.Visibility == Visibility.Visible && JumpToReply.Visibility == Visibility.Visible)
        {
            ComposerViewport.ChangeView(null, 0, null, true);
            JumpToReply.Focus(FocusState.Programmatic);
        }

        displayedQuestion = key;
        questionTurn = (detail?.HistoryStart ?? 0) + (detail?.History?.Length ?? 0) - 1;
        priorReplies = detail?.History?.LastOrDefault()?.Clarifications?.Length ?? 0;
        composerRequested = false;
        group = QuestionGroup.Open(question);
        if (group == null)
            DisplayPrompt(question?.Text, question?.Options, "");
        else
            ShowGroupPage();

        if (key != null && CanvasGrid.ActualWidth < 950) paneOpen = false;
    }

    private bool MergeQuestion(QuestionGroup current, CodePendingQuestion question)
    {
        var index = current.Index;
        var answer = current.Text;
        var options = current.Current.Options;
        if (!current.Merge(question))
        {
            group = QuestionGroup.Open(question);
            if (group == null)
                DisplayPrompt(question.Text, question.Options, "");
            else
                ShowGroupPage();
            return true;
        }
        if (index != current.Index)
        {
            ShowGroupPage();
            return true;
        }
        if (answer != current.Text)
            AgentAnswer.Text = current.Text;
        if (!SameOptions(options, current.Current.Options))
            DisplayOptions(current.Current.Options);
        return false;
    }

    // A spoken submission can start another turn with a new tool request before
    // our next poll. Only count new replies on the turn that asked this group.
    private bool GroupAnsweredOnServer()
    {
        if (group == null || detail?.History is not { } history) return false;

        int index = questionTurn - (detail.HistoryStart ?? 0);
        return index >= 0 && index < history.Length &&
            group.MatchesReplies(history[index].Clarifications, priorReplies);
    }

    private void DisplayPrompt(string? text, string[]? suggestions, string answer)
    {
        AgentAnswer.Text = answer;
        AgentQuestion.Text = text ?? "";
        DisplayOptions(suggestions);
    }

    private void DisplayOptions(string[]? suggestions)
    {
        var options = (suggestions ?? [])
            .Where(option => !string.IsNullOrWhiteSpace(option))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        AnswerOptions.ItemsSource = options;
        AnswerOptions.Visibility = Show(options.Length > 0);
    }

    private void FitQuestionFocus(UIElement sender, BringIntoViewRequestedEventArgs args)
    {
        // WinUI can finish a previous answer's focus animation after a new
        // prompt replaces it. Keep keyboard and caret scrolling synchronous.
        args.AnimationDesired = false;
        if (JumpToReply.FocusState == FocusState.Unfocused) return;

        // Keep the whole header visible when keyboard focus lands on the jump
        // button. Aligning just the button can cut off the top of the card.
        args.Handled = true;
        if (args.TargetElement == JumpToReply)
            ComposerViewport.ChangeView(null, 0, null, true);
    }

    private void ScrollToQuestion(bool replacingFocusedReply = false)
    {
        var key = displayedQuestion;
        var pageIndex = group?.Index;
        var reviewing = ReviewingAnswers;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (closed || key != displayedQuestion || pageIndex != group?.Index || reviewing != ReviewingAnswers ||
                QuestionCard.Visibility != Visibility.Visible || QuestionEditor.Visibility != Visibility.Visible)
                return;

            ComposerViewport.UpdateLayout();

            // A short prompt had no jump button to focus before clearing the draft.
            // Transfer retained focus once the taller replacement exposes the button.
            if (replacingFocusedReply && AgentAnswer.FocusState != FocusState.Unfocused &&
                JumpToReply.Visibility == Visibility.Visible)
                JumpToReply.Focus(FocusState.Programmatic);

            // The question is the first visible row. Bringing an oversized card
            // into view can leave its first lines above the viewport on Windows.
            ComposerViewport.ChangeView(null, 0, null, true);
        });
    }

    private void FitQuestionActions(object sender, SizeChangedEventArgs args)
    {
        if (JumpToReply == null || ComposerViewport == null || QuestionCard == null) return;

        QuestionPrefix.Visibility = Show(QuestionCard.ActualWidth >= 420);
        JumpToReply.Visibility = Show(ComposerViewport.ActualHeight > 0 &&
            QuestionCard.ActualHeight > ComposerViewport.ActualHeight + 1);
        KeepReplyInView();
    }

    private void ReplyFocused(object sender, RoutedEventArgs args)
    {
        ReplyFocusRing.Visibility = Visibility.Visible;
        KeepReplyInView();
    }

    private void ReplyUnfocused(object sender, RoutedEventArgs args) => this.ReplyFocusRing.Visibility = Visibility.Collapsed;

    private void KeepReplyInView()
    {
        if (AgentAnswer == null || AgentAnswer.FocusState == FocusState.Unfocused || group != null) return;

        var key = displayedQuestion;
        // WinUI brings the text caret into view first. Scroll just enough to include
        // the actions and their note, without pushing the first line off screen.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (closed || key != displayedQuestion || AgentAnswer.FocusState == FocusState.Unfocused || group != null ||
                QuestionEditor.Visibility != Visibility.Visible || QuestionCard.Visibility != Visibility.Visible)
                return;

            var top = ReplyInput.TransformToVisual(ComposerViewport).TransformPoint(default).Y;
            var note = ResponseHint.TransformToVisual(ComposerViewport).TransformPoint(default).Y;
            var delta = Math.Min(top, note + ResponseHint.ActualHeight + 8 - ComposerViewport.ViewportHeight);
            if (delta > 1)
                ComposerViewport.ChangeView(null, ComposerViewport.VerticalOffset + delta, null, true);
        });
    }

    private void FocusReply(object sender, RoutedEventArgs args)
    {
        if (ReviewingAnswers)
        {
            SubmitAnswers.Focus(FocusState.Programmatic);
            SubmitAnswers.StartBringIntoView();
            return;
        }

        if (QuestionCard.Visibility != Visibility.Visible || AgentAnswer.IsReadOnly) return;

        AgentAnswer.Focus(FocusState.Programmatic);
        AgentAnswer.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = false,
            VerticalAlignmentRatio = 0.5
        });
    }

    private void SetQuestionFolded(bool folded)
    {
        if (CallQuestionBar.Visibility == Show(folded)) return;

        QuestionEditor.Visibility = Show(!folded);
        CallQuestionBar.Visibility = Show(folded);
    }

    private void ReturnFromTranscript(object sender, RoutedEventArgs args)
    {
        SetQuestionFolded(false);
        UpdateAnswerControls();
        LayoutPanes();
        FocusQuestionEditor();
    }

    private void SwitchRequest(object sender, RoutedEventArgs args)
    {
        if (busy || detail is not { State: "running", Approval: not null, Question: not null } ||
            access?.Questions is not true)
            return;

        preferQuestion = ReferenceEquals(sender, ViewQuestion);
        RenderAgentQuestion();
        RenderApproval();
        LayoutPanes();
        FocusQuestionEditor();
    }

    private void FocusQuestionEditor()
    {
        ComposerViewport.UpdateLayout();
        ComposerViewport.ChangeView(null, 0, null, true);
        if (ApprovalCard.Visibility == Visibility.Visible)
            ApprovalReview.Focus(FocusState.Programmatic);
        else if (JumpToReply.Visibility == Visibility.Visible)
            JumpToReply.Focus(FocusState.Programmatic);
        else if (ReviewingAnswers)
            FocusReview();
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
        RevealLabel.Text = detail switch
        {
            _ when CanSteer => "Steer or queue a follow-up",
            { CanQueue: true } => "Queue a follow-up",
            _ => "Write a follow-up"
        };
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
        if (group != null && group.Text.ReplaceLineEndings("\n") != AgentAnswer.Text.ReplaceLineEndings("\n"))
        {
            group.Edit(AgentAnswer.Text);
            GroupEdited();
        }

        UpdateAnswerControls();
        foreach (var button in replies) MarkReply(button);
    }

    private void UpdateAnswerControls()
    {
        if (SendAnswer == null || AgentAnswer == null) return;

        bool ready = QuestionCard.Visibility == Visibility.Visible && QuestionEditor.Visibility == Visibility.Visible &&
            displayedQuestion != null &&
            !busy && !requiresRefresh && pendingStop == null;
        bool grouped = detail?.Question?.Items != null;
        SetQuestionNavigation(grouped);

        if (grouped && (group == null || access?.GroupedQuestions is not true))
        {
            ready = false;
            ResponseHint.Text = "Refresh this task to load the full question group.";
        }

        AgentAnswer.IsReadOnly = !ready || ReviewingAnswers;
        AnswerOptions.IsEnabled = ready;
        SkipQuestion.IsEnabled = ready && !grouped && !dirty;
        SendAnswer.IsEnabled = ready && !grouped && !dirty && !stale && !string.IsNullOrWhiteSpace(AgentAnswer.Text);
        UpdateGroupActions(ready && grouped);
        if (CallQuestionBar.Visibility == Visibility.Visible)
        {
            ResumeQuestionLabel.Text = group switch
            {
                _ when ReviewingAnswers => "Review answers",
                null => "View question",
                _ => $"Question {QuestionPosition.Text}"
            };
            AutomationProperties.SetName(ResumeQuestions, ResumeQuestionLabel.Text);
        }
    }

    private void SetQuestionNavigation(bool grouped)
    {
        GroupActions.Visibility = Show(grouped && group != null);
        QuestionNavigation.Visibility = Show(grouped && group != null && !ReviewingAnswers);
        QuestionIcon.Visibility = QuestionLabel.Visibility = Show(!grouped || group == null || ReviewingAnswers);
        QuestionLabel.Text = ReviewingAnswers ? "Review answers" : "Question";
        SkipQuestion.Visibility = SendAnswer.Visibility = Show(!grouped);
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
        if (QuestionCard.Visibility != Visibility.Visible || access?.Questions is not true || connection is not { } peer ||
            detail is not { Question: { } question } session ||
            displayedQuestion != (session.Id, question.Id) || busy || requiresRefresh || pendingStop != null || dirty) return;

        var skip = ReferenceEquals(sender, SkipQuestion);
        var text = AgentAnswer.Text.Trim();
        var grouped = question.Items != null;
        if (grouped != ReferenceEquals(sender, SubmitAnswers)) return;
        CodeQuestionReply[]? answers = null;
        if (grouped)
        {
            if (!access.GroupedQuestions || !ReviewingAnswers || group == null || stale) return;
            answers = group.Collect();
        }
        else if (!skip && (stale || text.Length == 0)) return;

        // A failed write requires an explicit refresh. Never replay a possibly accepted answer.
        await GuardedAsync(() => SubmitResponseAsync(peer, session, answers, skip, text), submitting: true);
    }

    private async Task SubmitResponseAsync(CodeConnection peer, CodeSession session, CodeQuestionReply[]? answers,
        bool skip, string text)
    {
        var result = answers switch
        {
            { } groupAnswers => await peer.Sessions.AnswerQuestionsAsync(session, groupAnswers),
            null when skip => await peer.Sessions.SkipQuestionAsync(session),
            _ => await peer.Sessions.AnswerQuestionAsync(session, text)
        };
        if (closed || peer != connection || detail?.Id != session.Id) return;

        // A confirmed submission resolves the entire group, even if a separate
        // approval is still pending and its snapshots omit the question.
        if (answers != null && result.Question == null)
        {
            _ = EndGroupAsync(GroupFile, session.Id, session.TargetId);
            displayedQuestion = null;
            group = null;
            DisplayPrompt(null, null, "");
        }

        if (session.State == "review" && result.State != "review") ResetFiles();
        Accept(result);
        if (HasLocalWorktree && access?.WorktreeStatus is true) await VerifyLocalAsync();
    }
}
