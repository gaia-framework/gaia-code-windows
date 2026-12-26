using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private (string Session, string Id)? displayedQuestion;
    private bool composerRequested;
    private readonly HashSet<Button> replies = [];

    private void RenderAgentQuestion()
    {
        var question = access?.Questions == true ? ViewModel.Conversation.Question : null;
        (string Session, string Id)? key = question == null ? null : (detail!.Id, question.Id);
        QuestionCard.Visibility = Show(question != null);
        ResponseHint.Text = detail?.State == "review"
            ? "Your reply starts a follow-up."
            : "You can reply while work continues. A later reply starts a follow-up.";

        // The worker can complete, compact or change its version while the user is typing.
        // Keep the reply tied to this question only, never to the next question.
        if (key != displayedQuestion)
        {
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
    }

    private void UpdateComposerLayout()
    {
        if (ComposerFields == null || CanvasGrid == null) return;
        var compact = !HasSavedPermissions && displayedQuestion != null && !composerRequested && CanvasGrid.ActualHeight is > 0 and < 620 &&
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

        bool ready = displayedQuestion != null && !busy && !requiresRefresh && pendingStop == null;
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
        AgentAnswer.Focus(FocusState.Programmatic);
    }

    private async void RespondToQuestion(object sender, RoutedEventArgs args)
    {
        if (access?.Questions != true || connection is not { } peer || detail is not { Question: { } question } session ||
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
