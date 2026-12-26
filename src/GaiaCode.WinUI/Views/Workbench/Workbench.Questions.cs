using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private (string Session, string Id)? displayedQuestion;

    private void RenderAgentQuestion()
    {
        var question = access?.Questions == true ? ViewModel.Conversation.Question : null;
        (string Session, string Id)? key = question == null ? null : (detail!.Id, question.Id);
        QuestionCard.Visibility = Show(question != null);

        // The worker can complete, compact or change its version while the user is typing.
        // Keep the reply tied to this question only, never to the next question.
        if (key != displayedQuestion)
        {
            displayedQuestion = key;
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

    private void AnswerChanged(object sender, TextChangedEventArgs args) => UpdateAnswerControls();

    private void UpdateAnswerControls()
    {
        if (SendAnswer == null || AgentAnswer == null) return;

        bool ready = displayedQuestion != null && !busy && !requiresRefresh;
        AgentAnswer.IsReadOnly = !ready;
        AnswerOptions.IsEnabled = ready;
        SkipQuestion.IsEnabled = ready && !dirty;
        SendAnswer.IsEnabled = ready && !dirty && !stale && !string.IsNullOrWhiteSpace(AgentAnswer.Text);
    }

    private void PickReply(object sender, SelectionChangedEventArgs args)
    {
        if (AnswerOptions.SelectedItem is not string suggestion || AgentAnswer.IsReadOnly) return;
        AgentAnswer.Text = suggestion;
        AgentAnswer.SelectionStart = AgentAnswer.Text.Length;
        AnswerOptions.SelectedIndex = -1;
        AgentAnswer.Focus(FocusState.Programmatic);
    }

    private async void RespondToQuestion(object sender, RoutedEventArgs args)
    {
        if (access?.Questions != true || connection is not { } peer || detail is not { Question: { } question } session ||
            displayedQuestion != (session.Id, question.Id) || busy || requiresRefresh || dirty) return;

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
        });
    }
}
