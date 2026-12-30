#if GAIA_SMOKE
using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.System;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private bool VisibleInComposer(FrameworkElement control)
    {
        var point = control.TransformToVisual(ComposerViewport).TransformPoint(default);
        return point.Y >= -1 && point.Y + control.ActualHeight <= ComposerViewport.ViewportHeight + 1 &&
            point.X >= -1 && point.X + control.ActualWidth <= ComposerViewport.ViewportWidth + 1;
    }

    internal async Task VerifyQuestionLayoutAsync()
    {
        var log = Path.Combine(AppContext.BaseDirectory, "question-layout.txt");
        await File.WriteAllTextAsync(log, "WinUI question layout with isolated loopback HTTP fixture\n");
        using var fixture = new ToolsFixture { WithQuestions = true, WithApprovals = true };
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1200, 820));
        AppWindow.Show(false);
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();
        try
        {
            var scale = Frame.XamlRoot.RasterizationScale;
            await VerifyReplyRowAsync(fixture, scale);
            var path = "src/" + string.Concat(Enumerable.Repeat("ReconciliationEvents", 8)) + ".cs";
            var explanation = "The same calendar is used in the regular view and the condensed weekly view. " +
                "The event title and room number share a line when they fit.";
            var prompt = $"Which layout should I use in the weekly view?\n\n{explanation}\n\n" +
                $"Check the file below.\n{path}\n\nShould I preserve the room number when the title wraps?";
            var suggestion = "Keep the title on the first line and move the location to the next line.";
            var question = new CodePendingQuestion("wide", prompt, [suggestion, path, "Hide the room number"]);
            await VerifyTallerReplacementAsync(fixture, question, log);
            var pending = fixture.Update = fixture.AskPermission("layout") with { Question = question };

            await ResizeQuestionAsync(scale, 360, 480);
            Accept(pending);
            UpdateControls();
            await AwaitVoiceAsync(() => ViewQuestion.IsLoaded && ViewQuestion.Visibility == Visibility.Visible, "Approval");
            InvokeButton(ViewQuestion);
            await AwaitVoiceAsync(() => JumpToReply.Visibility == Visibility.Visible, "Long question");
            await CaptureAsync("question-long-top", ElementTheme.Dark);
            CheckQuestionText(log, prompt);
            Ensure(ComposerViewport.VerticalOffset < 1 && ComposerViewport.ScrollableHeight > 100);
            Ensure(VisibleInComposer(ViewApproval) && VisibleInComposer(JumpToReply));
            Ensure(ApprovalCard.Visibility == Visibility.Collapsed && !ApproveTools.IsEnabled);

            await VerifyLongQuestionChoicesAsync(pending, suggestion);

            ComposerViewport.ChangeView(null, 0, null, true);
            await Task.Delay(150);
            InvokeButton(JumpToReply);
            await AwaitVoiceAsync(() => VisibleInComposer(SendAnswer), "Go to reply");
            ComposerViewport.ChangeView(null, 0, null, true);
            await Task.Delay(150);
            InvokeButton(ViewApproval);
            await AwaitVoiceAsync(() => ApprovalCard.Visibility == Visibility.Visible, "View approval");
            Ensure(AgentAnswer.Text == suggestion && !SendAnswer.IsEnabled);
            InvokeButton(ViewQuestion);
            await AwaitVoiceAsync(() => QuestionCard.Visibility == Visibility.Visible, "Return to question");
            await Task.Delay(150);
            Ensure(ComposerViewport.VerticalOffset < 1 && AgentAnswer.Text == suggestion);
            Ensure(fixture.Replies == 0 && fixture.Decisions.Count == 0);

            await ResizeQuestionAsync(scale, 420, 365);
            await CaptureAsync("question-short-height", ElementTheme.Light);
            CheckQuestionText(log, prompt);
            Ensure(ComposerViewport.ViewportHeight >= 210 && Conversation.ActualHeight > 45);
            InvokeButton(JumpToReply);
            await AwaitVoiceAsync(() => VisibleInComposer(SendAnswer), "Reply in a short window");
            await CaptureAsync("question-short-reply", ElementTheme.Light);
            CheckReplyRow();
            AgentAnswer.Text = string.Join(Environment.NewLine, Enumerable.Repeat(suggestion, 5));
            AgentAnswer.SelectionStart = AgentAnswer.Text.Length;
            await CaptureAsync("question-multiline-reply", ElementTheme.Light);
            CheckReplyRow();

            await VerifyQuestionReplacementAsync(fixture, pending, prompt, suggestion, scale, log);
            await VerifyLongGroupLayoutAsync(fixture, pending, prompt, path, suggestion, scale, log);
            await ResizeQuestionAsync(scale, 1280, 860);

            await VerifyQuestionGroupAsync(fixture, active: false);
        }
        finally
        {
            await DisconnectAsync();
        }
    }

    private async Task VerifyReplyRowAsync(ToolsFixture fixture, double scale)
    {
        await ResizeQuestionAsync(scale, 490, 610);
        fixture.Update = detail! with
        {
            Version = detail.Version + 1,
            State = "running",
            Attempt = "reply-layout",
            Review = null,
            Message = null,
            Question = new("filters", "Should the calendar keep your current event filters after you reopen the app, " +
                "or should the default view show all of your upcoming events?", ["Keep current filters", "Show all upcoming events"])
        };
        Accept(fixture.Update);
        UpdateControls();
        await CaptureAsync("question-compact", ElementTheme.Dark);
        CheckReplyRow();
        Ensure(!SendAnswer.IsEnabled && ResponseHint.Text.Contains("follow-up"));

        AgentAnswer.Focus(FocusState.Keyboard);
        AgentAnswer.Text = "Keep my filters and add a reset option.";
        await CaptureAsync("question-custom-reply", ElementTheme.Dark);
        Ensure(ReplyFocusRing.Visibility == Visibility.Visible);
        CheckReplyRow();
        Ensure(SendAnswer.IsEnabled && replies.All(button => button.Tag as string != AgentAnswer.Text));
        Ensure(fixture.Replies == 0 && fixture.Decisions.Count == 0);
    }

    private async Task VerifyTallerReplacementAsync(ToolsFixture fixture, CodePendingQuestion question, string log)
    {
        // The jump button is not available until the replacement has been laid out.
        Ensure(JumpToReply.Visibility == Visibility.Collapsed && AgentAnswer.FocusState != FocusState.Unfocused);
        fixture.Update = detail! with
        {
            Version = detail.Version + 1,
            Question = question with { Id = "taller" }
        };
        Accept(fixture.Update);
        UpdateControls();
        await CaptureAsync("question-taller-replacement", ElementTheme.Dark);
        CheckQuestionText(log, question.Text);
        Ensure(AgentAnswer.Text.Length == 0 && ComposerViewport.VerticalOffset < 1);
        Ensure(JumpToReply.Visibility == Visibility.Visible && VisibleInComposer(JumpToReply));
    }

    private void CheckReplyRow()
    {
        Ensure(VisibleInComposer(AgentAnswer) && VisibleInComposer(SkipQuestion) && VisibleInComposer(SendAnswer));
        Ensure(VisibleInComposer(ResponseHint) && !ResponseHint.IsTextTrimmed);
        Ensure(AutomationProperties.GetHelpText(AgentAnswer) == ResponseHint.Text);
        var skip = SkipQuestion.TransformToVisual(ReplyInput).TransformPoint(default);
        var send = SendAnswer.TransformToVisual(ReplyInput).TransformPoint(default);
        var note = ResponseHint.TransformToVisual(ReplyInput).TransformPoint(default);
        var answer = AgentAnswer.TransformToVisual(ReplyInput).TransformPoint(default);
        var width = QuestionEditor.ActualWidth - QuestionEditor.Padding.Left - QuestionEditor.Padding.Right;
        Ensure(Math.Abs(ReplyInput.ActualWidth - width) < 1);
        Ensure(skip.X >= answer.X + AgentAnswer.ActualWidth && send.X >= skip.X + SkipQuestion.ActualWidth);
        Ensure(Math.Abs(skip.Y + SkipQuestion.ActualHeight - send.Y - SendAnswer.ActualHeight) < 1);
        Ensure(note.Y >= ReplyInput.ActualHeight);
    }

    private async Task VerifyLongQuestionChoicesAsync(CodeSession pending, string suggestion)
    {
        var buttons = Descendants<Button>(AnswerOptions).ToArray();
        Ensure(buttons.Length == 3);
        foreach (var button in buttons)
        {
            var label = (TextBlock)button.Content;
            Ensure(label.Text == (string)button.Tag && !label.IsTextTrimmed && label.ActualHeight > 0);
            Ensure(button.ActualWidth <= AnswerOptions.ActualWidth + 1);
            Ensure(label.ActualHeight <= button.ActualHeight);
            Ensure(label.ActualWidth <= button.ActualWidth);
        }
        Ensure(((TextBlock)buttons[1].Content).ActualHeight > 60);
        var optionsY = AnswerOptions.TransformToVisual(ComposerViewport).TransformPoint(default).Y;
        Ensure(optionsY >= AgentQuestion.TransformToVisual(ComposerViewport).TransformPoint(default).Y + AgentQuestion.ActualHeight);
        ComposerViewport.ChangeView(null, optionsY - 6, null, true);
        await CaptureAsync("question-long-choices", ElementTheme.Dark);
        Ensure(VisibleInComposer(buttons[0]));

        InvokeButton(buttons[0]);
        await CaptureAsync("question-long-reply", ElementTheme.Dark);
        Ensure(AgentAnswer.Text == suggestion && SendAnswer.IsEnabled);
        Ensure(VisibleInComposer(AgentAnswer) && VisibleInComposer(SkipQuestion) && VisibleInComposer(SendAnswer));
        var offset = ComposerViewport.VerticalOffset;
        Accept(pending);
        await Task.Delay(150);
        Ensure(Math.Abs(offset - ComposerViewport.VerticalOffset) <= 2 && AgentAnswer.Text == suggestion);
    }

    private async Task VerifyQuestionReplacementAsync(ToolsFixture fixture, CodeSession pending, string prompt,
        string suggestion, double scale, string log)
    {
        var replacement = new CodePendingQuestion("replacement", $"One last detail.\n{prompt}", ["Keep both"]);
        for (var pass = 0; pass < 4; pass++)
        {
            var temporary = replacement with { Id = $"next-{pass}" };
            fixture.Update = pending with { Question = temporary, Approval = null, Version = pending.Version + pass + 1 };
            Accept(fixture.Update);
            UpdateControls();
            await Task.Delay(220);
            await File.AppendAllTextAsync(log, $"Switch {pass}: prompt {displayedQuestion?.Id}, answer {AgentAnswer.Text.Length} " +
                $"characters, focus {JumpToReply.FocusState}/{AgentAnswer.FocusState}, scroll {ComposerViewport.VerticalOffset:F0}\n");
            Ensure(ComposerViewport.VerticalOffset < 1 && AgentAnswer.Text.Length == 0);

            InvokeButton(JumpToReply);
            AgentAnswer.Text = suggestion;
            await AwaitVoiceAsync(() => VisibleInComposer(SendAnswer), "Focus before new question");
        }

        fixture.Update = pending with { Question = replacement, Approval = null, Version = pending.Version + 5 };
        Accept(fixture.Update);
        UpdateControls();
        await CaptureAsync("question-replaced", ElementTheme.Light);
        CheckQuestionText(log, replacement.Text);
        Ensure(ComposerViewport.VerticalOffset < 1 && AgentAnswer.Text.Length == 0);

        await ResizeQuestionAsync(scale, 1280, 860);
        await CaptureAsync("question-wide", ElementTheme.Light);
        CheckQuestionText(log, replacement.Text);
        Ensure(JumpToReply.Visibility == Visibility.Collapsed && VisibleInComposer(AgentAnswer));
        Ensure(fixture.Replies == 0 && fixture.Decisions.Count == 0);
    }

    private async Task VerifyLongGroupLayoutAsync(ToolsFixture fixture, CodeSession pending,
        string prompt, string path, string suggestion, double scale, string log)
    {
        CodeQuestionItem[] choices =
        [
            new("location", prompt, [path, suggestion]),
            new("zone", "Which time zone should I use?", ["Local", "UTC"]),
            new("theme", "Which theme should I test?", ["Light", "Dark"]),
            new("wrap", "Should long labels wrap to a new line?", ["Yes", "No"]),
            new("summary", "How much detail belongs in the test report?", [BriefAnswer, "Detailed"])
        ];
        var groupPrompt = new CodePendingQuestion("review-layout", "Calendar layout", []) { Items = choices };
        var groupTask = fixture.Update = pending with { Question = groupPrompt, Approval = null, Version = pending.Version + 6 };
        await ResizeQuestionAsync(scale, 360, 480);
        Accept(groupTask);
        await CaptureAsync("group-long-top", ElementTheme.Dark);
        CheckQuestionText(log, prompt);
        InvokeButton(JumpToReply);
        await AwaitVoiceAsync(() => VisibleInComposer(AgentAnswer), "Long group keyboard entry");
        var draft = new string('m', 4000);
        AgentAnswer.Text = draft;
        await AwaitVoiceAsync(() => group?.Text == draft, "Maximum length draft");
        Ensure(HandleGroupNavigation(VirtualKey.PageDown, control: true));
        Ensure(AgentAnswer.Text == "" && QuestionPosition.Text == "2 of 5");
        AgentAnswer.Text = "Use the viewer’s local time zone.";
        await AwaitVoiceAsync(() => NextPending.IsEnabled, "Local preference");
        var updated = choices.ToArray();
        updated[1] = choices[1] with { Options = ["Local time", "UTC", "Pacific time"] };
        fixture.Update = groupTask with { Question = groupPrompt with { Items = updated } };
        await ReadStatusAsync(connection!, detail!);
        await AwaitVoiceAsync(() => Descendants<Button>(AnswerOptions).Count() == 3, "Updated suggestions");
        Ensure(AgentAnswer.Text == "Use the viewer’s local time zone.");

        for (var pass = 0; pass < 4; pass++)
        {
            Ensure(HandleGroupNavigation(VirtualKey.PageUp, control: true));
            await Task.Delay(250);
            CheckQuestionText(log, prompt);
            Ensure(AgentAnswer.Text == draft && ComposerViewport.VerticalOffset < 2);
            Ensure(HandleGroupNavigation(VirtualKey.PageDown, control: true));
            Ensure(AgentAnswer.Text == "Use the viewer’s local time zone.");
        }

        InvokeButton(NextPending);
        Ensure(QuestionPosition.Text == "3 of 5");
        InvokeButton(SkipItem);
        Ensure(QuestionPosition.Text == "4 of 5");
        AgentAnswer.Text = "Yes";
        await AwaitVoiceAsync(() => NextPending.IsEnabled, "Fourth answer");
        InvokeButton(NextPending);
        AgentAnswer.Text = BriefAnswer;
        await AwaitVoiceAsync(() => ReviewAnswers.IsEnabled, "Fifth answer");
        await ResizeQuestionAsync(scale, 420, 365);
        InvokeButton(ReviewAnswers);
        await CaptureAsync("group-long-review", ElementTheme.Light);
        Ensure(ComposerViewport.VerticalOffset < 2 && ComposerViewport.ScrollableWidth < 1);
        Ensure(GroupReview.Items.Count == 5 && JumpToReply.Visibility == Visibility.Visible);
        InvokeButton(JumpToReply);
        await AwaitVoiceAsync(() => VisibleInComposer(SubmitAnswers), "Jump to submit");
        await CaptureAsync("group-long-submit", ElementTheme.Light);
        Ensure(!HandleGroupNavigation(VirtualKey.PageDown, control: true));
        Ensure(HandleGroupNavigation(VirtualKey.Escape, control: false));
        Ensure(AgentAnswer.Text == BriefAnswer && AgentAnswer.SelectionStart == AgentAnswer.Text.Length);
        Ensure(!ReviewingAnswers && fixture.GroupReplies == 0);
    }

    private async Task ResizeQuestionAsync(double scale, int width, int height)
    {
        AppWindow.ResizeClient(new((int)(width * scale), (int)(height * scale)));
        await Task.Delay(250);
        Workspace.IsPaneOpen = false;
        paneOpen = false;
        LayoutPanes();
        await Task.Delay(150);
    }

    private void CheckQuestionText(string log, string expected)
    {
        var measured = new TextBlock
        {
            Text = expected,
            FontSize = AgentQuestion.FontSize,
            FontFamily = AgentQuestion.FontFamily,
            TextWrapping = TextWrapping.Wrap
        };
        measured.Measure(new Size(AgentQuestion.ActualWidth, double.PositiveInfinity));
        File.AppendAllText(log,
            $"{Frame.ActualWidth:F0}x{Frame.ActualHeight:F0}, {expected.Length} characters, " +
            $"prompt {AgentQuestion.ActualHeight:F0}/{measured.DesiredSize.Height:F0} dp, " +
            $"scroll {ComposerViewport.VerticalOffset:F0}/{ComposerViewport.ScrollableHeight:F0}, " +
            $"horizontal overflow {ComposerViewport.ScrollableWidth:F0} dp\n");
        Ensure(AgentQuestion.Text == expected && !AgentQuestion.IsTextTrimmed);
        Ensure(AgentQuestion.ActualHeight + 1 >= measured.DesiredSize.Height);
        Ensure(ComposerViewport.ScrollableWidth == 0 && QuestionCard.ActualWidth <= Thread.ActualWidth);
    }
}
#endif
