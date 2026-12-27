#if GAIA_SMOKE
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    internal async Task VerifyFollowUpsAsync()
    {
        using var fixture = new ToolsFixture { WithVoice = true };
        fixture.PrepareVoice();
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 850, 920));
        AppWindow.Show(false);
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();
        try
        {
            await catalogLoad!;
            paneOpen = false;
            LayoutPanes();
            await Task.Delay(400);
            var session = detail!;
            var earlier = promptActions.Single(button => button.DataContext is ConversationTurn);
            var row = actionBars.Single(bar => bar.DataContext is ConversationTurn);
            var quote = (Button)row.FindName("Quote");
            Ensure(AutomationProperties.GetName(earlier) == "Reuse prompt");
            Ensure(AutomationProperties.GetName(quote) == "Quote reply");
            Ensure(earlier.Visibility == Visibility.Visible && quote.Visibility == Visibility.Visible);
            InvokeButton(earlier);
            await Task.Delay(100);
            Ensure(Prompt.Text == session.History![0].Prompt);
            InvokeButton(quote);
            await Task.Delay(100);
            Ensure(Prompt.Text.ReplaceLineEndings("\n") ==
                session.History[0].Prompt + "\n\n> " + session.History[0].Summary + "\n\n");
            Ensure(Prompt.FocusState != FocusState.Unfocused && Prompt.SelectionStart == Prompt.Text.Length);
            Ensure(Prompt.SelectionLength == 0 && Send.IsEnabled);
            await CaptureAsync("followup-previous", ElementTheme.Dark);

            SetBusy(true);
            Ensure(!quote.IsEnabled && !earlier.IsEnabled && !ReuseLatest.IsEnabled);
            SetBusy(false);
            Prompt.Text = new string('A', 3999);
            InvokeButton(ReuseLatest);
            await Task.Delay(100);
            Ensure(Prompt.Text.Length == 3999 && Feedback.IsOpen && Feedback.Message.Contains("4,000"));
            Feedback.IsOpen = false;
            Prompt.Text = "";
            InvokeButton(ReuseLatest);
            await Task.Delay(100);
            Ensure(Prompt.Text == session.History[^1].Prompt);
            InvokeButton((Button)SummaryActions.FindName("Quote"));
            await Task.Delay(100);
            Ensure(Prompt.Text.ReplaceLineEndings("\n") == session.History[^1].Prompt +
                "\n\n> " + session.History[^1].Summary + "\n\n");
            Ensure(detail == session);

            Prompt.Text = "";
            var active = session with { State = "running", Attempt = "followup-check", Review = null };
            Accept(active);
            Ensure(active.CanQueue);
            InvokeButton(ReuseLatest);
            await Task.Delay(120);
            Ensure(Send.IsEnabled && QueueIcon.Visibility == Visibility.Visible && active.QueuedPrompt == null);
            await CaptureAsync("followup-queue", ElementTheme.Light);
            Accept(active with { QueuedPrompt = "Already queued" });
            Ensure(ReuseLatest.Visibility == Visibility.Collapsed);
            ResetWorkspace();
            QuoteReply(row);
            ReusePrompt(earlier, new RoutedEventArgs());
            Ensure(Prompt.Text == "");
        }
        finally
        {
            await DisconnectAsync();
        }
    }
}
#endif
