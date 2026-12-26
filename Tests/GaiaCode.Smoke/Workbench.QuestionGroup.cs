#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public int GroupReplies { get; private set; }

        private CodeSession GroupReply(JsonElement payload)
        {
            Ensure(++GroupReplies == 1);
            var answers = payload.GetProperty("answers");
            Ensure(answers.GetArrayLength() == 3 && payload.EnumerateObject().Count() == 2);
            Ensure(answers[0].GetProperty("id").GetString() == "spacing" &&
                answers[0].GetProperty("answer").GetString() == "Use 12 pixels");
            Ensure(answers[1].GetProperty("id").GetString() == "location" &&
                answers[1].GetProperty("skip").GetBoolean() && !answers[1].TryGetProperty("answer", out _));
            Ensure(answers[2].GetProperty("id").GetString() == "days" &&
                answers[2].GetProperty("answer").GetString() == "Weekdays only");
            var questions = CurrentSession.Question!.Items!;
            var history = CurrentSession.History![^1];
            return Update = CurrentSession with
            {
                Question = null,
                Version = CurrentSession.Version + 1,
                History = [history with
                {
                    Clarifications = questions.Select((item, index) =>
                        new CodeClarification(item.Text, answers[index].TryGetProperty("answer", out var answer)
                            ? answer.GetString() : null)).ToArray()
                }]
            };
        }
    }

    private async Task VerifyQuestionGroupAsync(ToolsFixture fixture, bool active)
    {
        string prefix = active ? "voice-group" : "group";
        var originalSize = AppWindow.Size;
        var scale = Frame.XamlRoot.RasterizationScale;
        var sidebar = Workspace.IsPaneOpen;
        var decisions = fixture.Decisions.Count;
        var request = fixture.AskPermission("group-actions");
        CodeQuestionItem[] items =
        [
            new("spacing", "How much space should separate days?", ["Use 8 pixels", "Use 12 pixels"]),
            new("location", "Where should the meeting location appear if the event title wraps to another line?",
                ["Move it to a new line", "Hide it"]),
            new("days", "Which days should I show?", ["All days", "Weekdays only"])
        ];
        var question = new CodePendingQuestion("weekly-layout", "Calendar preferences", []) { Items = items };
        var pending = fixture.Update = request with
        {
            Question = question,
            History = [new("Improve the calendar layout", "")]
        };

        await ReadStatusAsync(connection!, detail!);
        Ensure(ApprovalCard.Visibility == Visibility.Visible);
        InvokeButton(ViewQuestion);
        await AwaitVoiceAsync(() => QuestionNavigation.Visibility == Visibility.Visible, "Group opened");
        Ensure(QuestionPosition.Text == "1 of 3" && !PreviousQuestion.IsEnabled);
        Ensure(SubmitAnswers.Visibility == Visibility.Collapsed && !SendAnswer.IsEnabled);
        InvokeButton(Descendants<Button>(AnswerOptions).Single(b => b.Tag as string == "Use 12 pixels"));
        await AwaitVoiceAsync(() => NextPending.IsEnabled, "Draft chosen");
        await CaptureAsync(prefix + "-first", ElementTheme.Light);
        InvokeButton(NextQuestion);
        Ensure(AgentAnswer.Text == "" && QuestionPosition.Text == "2 of 3");
        AgentAnswer.Text = "Place it under the title";
        await AwaitVoiceAsync(() => NextPending.IsEnabled, "Independent second draft");
        if (!active)
        {
            // Exercise the real per-user draft store. Re-open through the SDK and a fresh
            // view model, with no in-memory copy retained in the previous group.
            Ensure(await MayLeaveAsync());
            Ensure(GroupFile != null && await drafts.ReadAsync(GroupFile, DateTimeOffset.UtcNow) != null);
            ResetWorkspace();
            Render();
            Ensure(group == null && windowGroups.Count == 0);
            await OpenAsync(request.Id);
            Ensure(ApprovalCard.Visibility == Visibility.Visible);
            InvokeButton(ViewQuestion);
            Ensure(AgentAnswer.Text == "Place it under the title" && QuestionPosition.Text == "2 of 3");
        }
        InvokeButton(ViewApproval);
        Ensure(ApprovalCard.Visibility == Visibility.Visible && !SubmitAnswers.IsEnabled);
        InvokeButton(ViewQuestion);
        Ensure(AgentAnswer.Text == "Place it under the title" && QuestionPosition.Text == "2 of 3");
        AppWindow.ResizeClient(new((int)(360 * scale), (int)(552 * scale)));
        await Task.Delay(260);
        Workspace.IsPaneOpen = false;
        LayoutPanes();
        await CaptureAsync(prefix + "-second", ElementTheme.Dark);
        Ensure(ComposerViewport.ScrollableWidth < 1 && !QuestionPosition.IsTextTrimmed);
        Ensure(NextQuestion.TransformToVisual(ViewApproval).TransformPoint(default).X + NextQuestion.ActualWidth <= 0);
        Ensure(AgentQuestion.Text == items[1].Text && !AgentQuestion.IsTextTrimmed);
        InvokeButton(SkipItem);
        Ensure(QuestionPosition.Text == "3 of 3" && AgentAnswer.Text == "");
        InvokeButton(PreviousQuestion);
        InvokeButton(SkipItem);
        Ensure(AgentAnswer.Text == "Place it under the title");
        InvokeButton(SkipItem);

        // Voice can draft an unanswered item in a poll at the same session version.
        // A different voice choice for an edited item must not destroy local input.
        fixture.Update = pending with
        {
            Question = question with
            {
                Items = [items[0] with { Draft = "Use 8 pixels" }, items[1], items[2] with { Draft = "Weekdays only" }]
            }
        };
        await ReadStatusAsync(connection!, detail!);
        Ensure(AgentAnswer.Text == "Weekdays only" && ReviewAnswers.IsEnabled && !NextQuestion.IsEnabled);
        await CaptureAsync(prefix + "-ready", ElementTheme.Dark);
        InvokeButton(PreviousQuestion);
        InvokeButton(PreviousQuestion);
        Ensure(AgentAnswer.Text == "Use 12 pixels" && UseVoiceDraft.Visibility == Visibility.Visible);
        await CaptureAsync(prefix + "-conflict", ElementTheme.Light);
        InvokeButton(UseVoiceDraft);
        Ensure(AgentAnswer.Text == "Use 8 pixels");
        InvokeButton(ReviewAnswers);
        await AwaitVoiceAsync(() => Descendants<Button>(GroupReview).Count() == 3, "Review list");
        Ensure(SubmitAnswers.IsEnabled && !SendAnswer.IsEnabled && AgentAnswer.IsReadOnly);
        InvokeButton(Descendants<Button>(GroupReview).First());
        Ensure(QuestionPosition.Text == "1 of 3" && AgentAnswer.Text == "Use 8 pixels" && !SubmitAnswers.IsEnabled);
        AgentAnswer.Text = "Use 12 pixels";
        await AwaitVoiceAsync(() => group?.Text == "Use 12 pixels", "Edit answer");
        InvokeButton(ReviewAnswers);
        Ensure(GroupReview.Items[0] is QuestionReviewRow { Answer: "Use 12 pixels" });
        Ensure(GroupReview.Items[1] is QuestionReviewRow { Answer: null });
        Ensure(GroupReview.Items[2] is QuestionReviewRow { Answer: "Weekdays only" });
        if (active)
            await VerifyReviewScrollAsync();
        await CaptureAsync(prefix + "-review", ElementTheme.Dark);
        Ensure(ComposerViewport.ScrollableWidth < 1 && SubmitAnswers.IsEnabled);
        Ensure(fixture.GroupReplies == 0 && fixture.Decisions.Count == decisions);
        InvokeButton(SubmitAnswers);
        await AwaitVoiceAsync(() => !busy && fixture.GroupReplies == 1 && detail?.Question == null, "Submit all");
        Ensure(fixture.Decisions.Count == decisions && ApprovalCard.Visibility == Visibility.Visible);
        Ensure(CurrentReplies.Items.Count == 3 && !SubmitAnswers.IsEnabled);
        if (!active)
            Ensure(await drafts.ReadAsync(GroupFile!, DateTimeOffset.UtcNow) == null);
        if (active) Ensure(callPanel?.Active == true && EndCall.IsEnabled);
        AppWindow.Resize(originalSize);
        await Task.Delay(260);
        Workspace.IsPaneOpen = sidebar;
        LayoutPanes();
        await CaptureAsync(prefix + "-submitted", ElementTheme.Light);
    }

    private async Task VerifyReviewScrollAsync()
    {
        var list = (ListView)callPanel!.FindName("Transcript");
        var rows = (System.Collections.ObjectModel.ObservableCollection<TranscriptLine>)list.ItemsSource;
        var prior = rows.Count;
        try
        {
            for (var n = 0; n < 6; n++)
                rows.Add(new(new("conflict-" + n, "assistant", "Preparing the calendar layout.", DateTimeOffset.UtcNow)));

            rows.Add(new(new("review", "assistant", "Code · Voice drafts. 1. Use 8 pixels. 2. Skipped. " +
                "3. Weekdays only. Say Code submit answers to send voice drafts.", DateTimeOffset.UtcNow, Kind: "status")));
            await Task.Delay(650);
            var latest = (FrameworkElement)list.ContainerFromItem(rows[^1]);
            Ensure(latest.TransformToVisual(list).TransformPoint(default).Y + latest.ActualHeight <= list.ActualHeight + 2);
        }
        finally
        {
            while (rows.Count > prior) rows.RemoveAt(rows.Count - 1);
        }
    }
}
#endif
