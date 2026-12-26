#if GAIA_SMOKE
using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    internal async Task VerifyQuestionLayoutAsync()
    {
        var log = Path.Combine(AppContext.BaseDirectory, "question-layout.txt");
        File.WriteAllText(log, "WinUI question layout with isolated loopback HTTP fixture\n");
        using var fixture = new ToolsFixture { WithQuestions = true, WithApprovals = true };
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1200, 820));
        AppWindow.Show(false);
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();
        try
        {
            var scale = Frame.XamlRoot.RasterizationScale;
            var request = fixture.AskPermission("layout");
            var path = "src/" + string.Concat(Enumerable.Repeat("ReconciliationEvents", 8)) + ".cs";
            var explanation = "The same calendar is used in the regular view and the condensed weekly view. " +
                "The event title and room number share a line when they fit.";
            var prompt = $"Which layout should I use in the weekly view?\n\n{explanation}\n\n" +
                $"Check the file below.\n{path}\n\nShould I preserve the room number when the title wraps?";
            var suggestion = "Keep the title on the first line and move the location to the next line.";
            var question = new CodePendingQuestion("wide", prompt, [suggestion, path, "Hide the room number"]);
            var pending = fixture.Update = request with { Question = question };

            await ResizeAsync(360, 480);
            Accept(pending);
            UpdateControls();
            await AwaitVoiceAsync(() => ViewQuestion.IsLoaded && ViewQuestion.Visibility == Visibility.Visible, "Approval");
            InvokeButton(ViewQuestion);
            await AwaitVoiceAsync(() => JumpToReply.Visibility == Visibility.Visible, "Long question");
            await CaptureAsync("question-long-top", ElementTheme.Dark);
            CheckText(prompt);
            Ensure(ComposerViewport.VerticalOffset < 1 && ComposerViewport.ScrollableHeight > 100);
            Ensure(VisibleInComposer(ViewApproval) && VisibleInComposer(JumpToReply));
            Ensure(ApprovalCard.Visibility == Visibility.Collapsed && !ApproveTools.IsEnabled);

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

            await ResizeAsync(420, 365);
            await CaptureAsync("question-short-height", ElementTheme.Light);
            CheckText(prompt);
            InvokeButton(JumpToReply);
            await AwaitVoiceAsync(() => VisibleInComposer(SendAnswer), "Reply in a short window");
            await CaptureAsync("question-short-reply", ElementTheme.Light);
            Ensure(VisibleInComposer(SkipQuestion));

            var replacement = new CodePendingQuestion("replacement", $"One last detail.\n{prompt}", ["Keep both"]);
            Accept(fixture.Update = pending with { Question = replacement, Approval = null, Version = request.Version + 1 });
            UpdateControls();
            await CaptureAsync("question-replaced", ElementTheme.Light);
            CheckText(replacement.Text);
            Ensure(ComposerViewport.VerticalOffset < 1 && AgentAnswer.Text.Length == 0);

            await ResizeAsync(1280, 860);
            await CaptureAsync("question-wide", ElementTheme.Light);
            CheckText(replacement.Text);
            Ensure(JumpToReply.Visibility == Visibility.Collapsed && VisibleInComposer(AgentAnswer));
            Ensure(fixture.Replies == 0 && fixture.Decisions.Count == 0);

            await VerifyQuestionGroupAsync(fixture, active: false);

            async Task ResizeAsync(int width, int height)
            {
                AppWindow.ResizeClient(new((int)(width * scale), (int)(height * scale)));
                await Task.Delay(250);
                Workspace.IsPaneOpen = false;
                paneOpen = false;
                LayoutPanes();
                await Task.Delay(150);
            }
        }
        finally
        {
            await DisconnectAsync();
        }

        bool VisibleInComposer(FrameworkElement control)
        {
            var point = control.TransformToVisual(ComposerViewport).TransformPoint(default);
            return point.Y >= -1 && point.Y + control.ActualHeight <= ComposerViewport.ViewportHeight + 1 &&
                point.X >= -1 && point.X + control.ActualWidth <= ComposerViewport.ViewportWidth + 1;
        }

        void CheckText(string expected)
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
}
#endif
