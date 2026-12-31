#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string WeekdaysOnly = "Weekdays only";
    private const string BelowTitle = "Place it under the title";

    private sealed partial class ToolsFixture
    {
        public int GroupReplies { get; private set; }

        private CodeSession GroupReply(JsonElement payload)
        {
            Ensure(++GroupReplies == 1);
            var answers = payload.GetProperty("answers");
            Ensure(answers.GetArrayLength() == 3 && payload.EnumerateObject().Count() == 2);
            Ensure(answers[0].GetProperty("id").GetString() == "spacing" &&
                answers[0].GetProperty(AnswerProperty).GetString() == WideSpacing);
            Ensure(answers[1].GetProperty("id").GetString() == "location" &&
                answers[1].GetProperty("skip").GetBoolean() && !answers[1].TryGetProperty(AnswerProperty, out _));
            Ensure(answers[2].GetProperty("id").GetString() == "days" &&
                answers[2].GetProperty(AnswerProperty).GetString() == WeekdaysOnly);
            var questions = CurrentSession.Question!.Items!;
            var history = CurrentSession.History![^1];
            return Update = CurrentSession with
            {
                Question = null,
                Version = CurrentSession.Version + 1,
                History = [ReplyHistory(history, questions.Select((item, index) =>
                    new CodeClarification(item.Text, answers[index].TryGetProperty(AnswerProperty, out var answer)
                        ? answer.GetString() : null)).ToArray())]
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
            new("spacing", "How much space should separate days?", [NarrowSpacing, WideSpacing]),
            new("location", "Where should the meeting location appear if the event title wraps to another line?",
                ["Move it to a new line", "Hide it"]),
            new("days", "Which days should I show?", ["All days", WeekdaysOnly])
        ];
        var question = new CodePendingQuestion("weekly-layout", "Calendar preferences", []) { Items = items };
        var pending = fixture.Update = request with
        {
            Question = question,
            History = [new("Improve the calendar layout", "")
            {
                Activity = new("group-run", DateTimeOffset.UtcNow, "running", [])
            }]
        };

        await VerifyGroupDraftsAsync(prefix);
        if (!active) await VerifySavedGroupDraftsAsync(request.Id);
        await VerifyCompactGroupAsync(prefix, scale, items[1].Text);
        await VerifyGroupVoiceConflictAsync(fixture, pending, prefix);
        await VerifyGroupReviewAsync();
        await VerifyGroupReviewRefreshAsync(fixture, question);
        if (active)
            await VerifyReviewScrollAsync();

        await CaptureAsync(prefix + "-review", ElementTheme.Dark);
        Ensure(ComposerViewport.ScrollableWidth < 1 && SubmitAnswers.IsEnabled);
        Ensure(ComposerViewport.ScrollableHeight < 1);
        var top = SubmitAnswers.TransformToVisual(ComposerViewport).TransformPoint(default).Y;
        Ensure(top >= -1 && top + SubmitAnswers.ActualHeight <= ComposerViewport.ViewportHeight + 1);
        if (active) await VerifyCallQuestionBarAsync();

        Ensure(fixture.GroupReplies == 0 && fixture.Decisions.Count == decisions);
        InvokeButton(SubmitAnswers);
        await AwaitVoiceAsync(() => !busy && fixture.GroupReplies == 1 && detail?.Question == null, "Submit all");
        Ensure(fixture.Decisions.Count == decisions && ApprovalCard.Visibility == Visibility.Visible);
        Ensure(CurrentReplies.Items.Count == 0 && !SubmitAnswers.IsEnabled);
        Ensure(ViewModel.Conversation.Run?.Timeline.Select(step => step.Response)
            .SequenceEqual([WideSpacing, "Skipped", WeekdaysOnly]) is true);
        if (!active)
            Ensure(await drafts.ReadAsync(GroupFile!, DateTimeOffset.UtcNow) == null);
        if (active) Ensure(callPanel?.Active == true && EndCall.IsEnabled);
        AppWindow.Resize(originalSize);
        await Task.Delay(260);
        Workspace.IsPaneOpen = sidebar;
        LayoutPanes();
        await CaptureAsync(prefix + "-submitted", ElementTheme.Light);
    }

    private async Task VerifyGroupDraftsAsync(string prefix)
    {
        await ReadStatusAsync(connection!, detail!);
        Ensure(ApprovalCard.Visibility == Visibility.Visible);
        InvokeButton(ViewQuestion);
        await AwaitVoiceAsync(() => QuestionNavigation.Visibility == Visibility.Visible, "Group opened");
        Ensure(QuestionPosition.Text == "1 of 3" && !PreviousQuestion.IsEnabled);
        Ensure(SubmitAnswers.Visibility == Visibility.Collapsed && !SendAnswer.IsEnabled);
        InvokeButton(Descendants<Button>(AnswerOptions).Single(b => b.Tag as string == WideSpacing));
        await AwaitVoiceAsync(() => NextPending.IsEnabled, "Draft chosen");
        await CaptureAsync(prefix + "-first", ElementTheme.Light);
        InvokeButton(NextQuestion);
        Ensure(AgentAnswer.Text == "" && QuestionPosition.Text == "2 of 3");
        AgentAnswer.Text = BelowTitle;
        await AwaitVoiceAsync(() => NextPending.IsEnabled, "Independent second draft");
    }

    private async Task VerifySavedGroupDraftsAsync(string id)
    {
        // Exercise the real per-user draft store. Re-open through the SDK and a fresh
        // view model, with no in-memory copy retained in the previous group.
        Ensure(await MayLeaveAsync());
        Ensure(GroupFile != null && await drafts.ReadAsync(GroupFile, DateTimeOffset.UtcNow) != null);
        ResetWorkspace();
        Render();
        Ensure(group == null && windowGroups.Count == 0);
        await OpenAsync(id);
        Ensure(ApprovalCard.Visibility == Visibility.Visible);
        InvokeButton(ViewQuestion);
        Ensure(AgentAnswer.Text == BelowTitle && QuestionPosition.Text == "2 of 3");
    }

    private async Task VerifyCompactGroupAsync(string prefix, double scale, string secondQuestion)
    {
        InvokeButton(ViewApproval);
        Ensure(ApprovalCard.Visibility == Visibility.Visible && !SubmitAnswers.IsEnabled);
        InvokeButton(ViewQuestion);
        Ensure(AgentAnswer.Text == BelowTitle && QuestionPosition.Text == "2 of 3");
        AppWindow.ResizeClient(new((int)(360 * scale), (int)(552 * scale)));
        await Task.Delay(260);
        Workspace.IsPaneOpen = false;
        LayoutPanes();
        await CaptureAsync(prefix + "-second", ElementTheme.Dark);
        Ensure(ComposerViewport.ScrollableWidth < 1 && !QuestionPosition.IsTextTrimmed);
        Ensure(NextQuestion.TransformToVisual(ViewApproval).TransformPoint(default).X + NextQuestion.ActualWidth <= 0);
        Ensure(AgentQuestion.Text == secondQuestion && !AgentQuestion.IsTextTrimmed);
        InvokeButton(SkipItem);
        Ensure(QuestionPosition.Text == "3 of 3" && AgentAnswer.Text == "");
        InvokeButton(PreviousQuestion);
        InvokeButton(SkipItem);
        Ensure(AgentAnswer.Text == BelowTitle);
        InvokeButton(SkipItem);
    }

    private async Task VerifyGroupVoiceConflictAsync(ToolsFixture fixture, CodeSession pending, string prefix)
    {
        var question = pending.Question!;
        var items = question.Items!;
        // Voice can draft an unanswered item in a poll at the same session version.
        // A different voice choice for an edited item must not destroy local input.
        var priorList = Sessions.ItemsSource;
        var priorSelection = Sessions.SelectedItem;
        fixture.Update = pending with
        {
            Question = question with
            {
                Items = [items[0] with { Draft = NarrowSpacing }, items[1], items[2] with { Draft = WeekdaysOnly }]
            }
        };
        await ReadStatusAsync(connection!, detail!);
        Ensure(ReferenceEquals(priorList, Sessions.ItemsSource) && ReferenceEquals(priorSelection, Sessions.SelectedItem));
        Ensure(AgentAnswer.Text == WeekdaysOnly && ReviewAnswers.IsEnabled && !NextQuestion.IsEnabled);
        await CaptureAsync(prefix + "-ready", ElementTheme.Dark);
        InvokeButton(PreviousQuestion);
        InvokeButton(PreviousQuestion);
        Ensure(AgentAnswer.Text == WideSpacing && UseVoiceDraft.Visibility == Visibility.Visible);
        await CaptureAsync(prefix + "-conflict", ElementTheme.Light);
        InvokeButton(UseVoiceDraft);
        Ensure(AgentAnswer.Text == NarrowSpacing);
    }

    private async Task VerifyGroupReviewAsync()
    {
        InvokeButton(ReviewAnswers);
        await AwaitVoiceAsync(() => Descendants<Button>(GroupReview).Count() == 3, "Review list");
        Ensure(SubmitAnswers.IsEnabled && !SendAnswer.IsEnabled && AgentAnswer.IsReadOnly);
        InvokeButton(Descendants<Button>(GroupReview).First());
        Ensure(QuestionPosition.Text == "1 of 3" && AgentAnswer.Text == NarrowSpacing && !SubmitAnswers.IsEnabled);
        Ensure(AgentAnswer.SelectionStart == AgentAnswer.Text.Length);
        Ensure(AgentAnswer.FocusState != FocusState.Unfocused && Prompt.FocusState == FocusState.Unfocused);
        AgentAnswer.Text = WideSpacing;
        await AwaitVoiceAsync(() => group?.Text == WideSpacing, "Edit answer");
        InvokeButton(ReviewAnswers);
        Ensure(GroupReview.Items[0] is QuestionReviewRow { Answer: WideSpacing });
        Ensure(GroupReview.Items[1] is QuestionReviewRow { Answer: null });
        Ensure(GroupReview.Items[2] is QuestionReviewRow { Answer: WeekdaysOnly });
        Ensure(ReviewVoiceHint.Visibility == Visibility.Visible && ReviewVoiceHint.Text.Contains("question 1"));
    }

    private async Task VerifyGroupReviewRefreshAsync(ToolsFixture fixture, CodePendingQuestion question)
    {
        var items = question.Items!;
        var reviewState = fixture.Update ?? throw new InvalidOperationException("Expected a group review.");
        Ensure(Descendants<Button>(GroupReview).ElementAt(1).Focus(FocusState.Keyboard));
        fixture.Update = reviewState with
        {
            Question = question with
            {
                Items = [items[0] with { Draft = NarrowSpacing }, items[1], items[2] with { Draft = "All days" }]
            }
        };
        await ReadStatusAsync(connection!, detail!);
        Ensure(GroupReview.Items[2] is QuestionReviewRow { Answer: "All days" });
        Ensure(Descendants<Button>(GroupReview).ElementAt(1).FocusState != FocusState.Unfocused);
        Ensure(SubmitAnswers.FocusState == FocusState.Unfocused && fixture.GroupReplies == 0);

        fixture.Update = reviewState;
        await ReadStatusAsync(connection!, detail!);
        Ensure(GroupReview.Items[2] is QuestionReviewRow { Answer: WeekdaysOnly });
    }

    private async Task VerifyCallQuestionBarAsync()
    {
        var height = Conversation.ViewportHeight;
        InvokeButton(JumpToVoice);
        await AwaitVoiceAsync(() => CallQuestionBar.Visibility == Visibility.Visible &&
            Conversation.ViewportHeight > height + 180, "Make room for speech");
        Ensure(ResumeQuestionLabel.Text == "Review answers" && !SubmitAnswers.IsEnabled);
        Ensure(CallApproval.Visibility == Visibility.Visible && !ApproveTools.IsEnabled);
        await CaptureAsync("voice-group-transcript", ElementTheme.Dark);
        Ensure(LiveCallInView());
        Ensure(callPanel!.FindName("StatusHint") is TextBlock { Visibility: Visibility.Collapsed });

        InvokeButton(CallApproval);
        Ensure(ApprovalCard.Visibility == Visibility.Visible && CallQuestionBar.Visibility == Visibility.Collapsed);
        InvokeButton(ViewQuestion);
        Ensure(ReviewingAnswers && SubmitAnswers.IsEnabled);

        InvokeButton(JumpToVoice);
        await AwaitVoiceAsync(() => CallQuestionBar.Visibility == Visibility.Visible, "Return bar");
        InvokeButton(ResumeQuestions);
        Ensure(ReviewingAnswers && SubmitAnswers.IsEnabled &&
            GroupReview.Items[0] is QuestionReviewRow { Answer: WideSpacing });
    }

    private async Task VerifyReviewScrollAsync()
    {
        var list = (ListView)callPanel!.FindName(TranscriptList);
        var rows = (System.Collections.ObjectModel.ObservableCollection<TranscriptLine>)list.ItemsSource;
        var prior = rows.Count;
        try
        {
            for (var n = 0; n < 6; n++)
                rows.Add(new(new("conflict-" + n, "assistant", "Preparing the calendar layout.", DateTimeOffset.UtcNow)));

            rows.Add(new(new("review", "assistant", "Code · Voice drafts. 1. Use 8 pixels. 2. Skipped. " +
                "3. Weekdays only. Say Code submit answers to send voice drafts.", DateTimeOffset.UtcNow, Kind: "status")));
            await Task.Delay(650);
            Ensure(LatestSpeechVisible(list));

            // A task can append a turn above a full live transcript without changing
            // the transcript's own height. Its latest receipt must remain visible.
            ScrollToVoice();
            await Task.Delay(200);
            ConversationBody.MinHeight = ConversationBody.ActualHeight + 220;
            await Task.Delay(450);
            Ensure(LiveCallInView());

            // Scrolling back deliberately must take precedence over automatic follow.
            Conversation.ChangeView(null, Conversation.VerticalOffset - 120, null, true);
            await Task.Delay(200);
            Ensure(!LiveCallInView());
            ConversationBody.MinHeight += 120;
            await Task.Delay(450);
            Ensure(!LiveCallInView());
        }
        finally
        {
            ConversationBody.MinHeight = 0;
            while (rows.Count > prior) rows.RemoveAt(rows.Count - 1);
            ScrollToVoice();
        }
    }

    private bool LiveCallInView()
    {
        var bottom = VoiceHost.TransformToVisual(Conversation).TransformPoint(default).Y + VoiceHost.ActualHeight;
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "live-voice-layout.txt"),
            $"{DateTimeOffset.UtcNow:O} · call bottom {bottom:F0}/{Conversation.ViewportHeight:F0} · " +
            $"scroll {Conversation.VerticalOffset:F0}/{Conversation.ScrollableHeight:F0} · " +
            $"reading earlier {readingEarlierCall}, later turns {turns.HasLater}{Environment.NewLine}");
        return bottom > 0 && bottom <= Conversation.ViewportHeight + 12;
    }

    private static bool LatestSpeechVisible(ListView list)
    {
        if (list.Items.Count == 0 || list.ContainerFromItem(list.Items[^1]) is not FrameworkElement latest)
            return false;

        var bottom = latest.TransformToVisual(list).TransformPoint(default).Y + latest.ActualHeight;
        var scroller = Descendants<ScrollViewer>(list).First();
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "live-voice-layout.txt"),
            $"{DateTimeOffset.UtcNow:O} · {list.Items.Count} rows · last bubble {bottom:F0}/{list.ActualHeight:F0} · " +
            $"list scroll {scroller.VerticalOffset:F0}/{scroller.ScrollableHeight:F0}{Environment.NewLine}");
        return bottom > 0 && bottom <= list.ActualHeight + 2;
    }
}
#endif
