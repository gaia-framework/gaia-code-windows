#if GAIA_SMOKE
using System.Text.Json;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public bool WithSteering { get; init; }

        public bool LoseSteeringReceipt { get; set; }

        public TaskCompletionSource? HoldSteeringReceipt { get; set; }

        public int SteeringCount { get; private set; }

        private CodeSession SteeringReply(JsonElement body)
        {
            var current = CurrentSession;
            Ensure(body.EnumerateObject().Count() == 3);
            Ensure(body.GetProperty("attempt").GetString() == current.Attempt);
            var key = body.GetProperty("requestId").GetGuid();
            var prompt = body.GetProperty("prompt").GetString()!;
            SteeringCount++;
            return Update = current with
            {
                Version = current.Version + 1,
                Steering = [.. current.Steering ?? [], new(key.ToString(), prompt, "pending", DateTimeOffset.UtcNow)]
            };
        }
    }

    internal async Task VerifyFollowUpsAsync()
    {
        using var fixture = new ToolsFixture { WithVoice = true, WithSteering = true };
        fixture.PrepareVoice();
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 850, 920));
        AppWindow.Show(false);
        // Resizing an off-screen window can activate it. Control read timing explicitly
        // so the lost-receipt test can examine the draft before the next refresh.
        Activated -= OnWindowActivated;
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
            Ensure(Steer.Visibility == Visibility.Collapsed);
            await VerifySteeringAsync(fixture, active);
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

    private async Task VerifySteeringAsync(ToolsFixture fixture, CodeSession active)
    {
        var historyTurns = active.History!.ToArray();
        var activity = historyTurns[^1].Activity! with
        {
            Id = active.Attempt!,
            Status = "running",
            FinishedAt = null
        };
        historyTurns[^1] = historyTurns[^1] with { Summary = "", Activity = activity };
        var current = active with { Steerable = true, History = historyTurns, Message = null };
        fixture.Update = current;
        Accept(current);
        await VerifySteerLayoutAsync();
        await VerifyQueuedSteerAsync(fixture, current);
        await VerifyLostSteerAsync(fixture);
        await VerifyStalledSteerAsync(fixture);
        await VerifySteerReuseAsync(fixture, active);
        await VerifyStopDuringSteerAsync(fixture, current);
    }

    private async Task VerifySteerLayoutAsync()
    {
        Prompt.Text = "Focus on tablet widths.";
        await Task.Delay(100);
        Ensure(Steer.IsEnabled && Send.IsEnabled && QueueLabel.Visibility == Visibility.Visible);
        await CaptureAsync("steering-options", ElementTheme.Light);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 380, 710));
        await Task.Delay(260);
        Ensure(Steer.Visibility == Visibility.Visible && Send.Visibility == Visibility.Visible);
        Ensure(SteerLabel.ActualWidth > 0 && QueueLabel.ActualWidth > 0);
        Ensure(!SteerLabel.IsTextTrimmed && !QueueLabel.IsTextTrimmed);
        Ensure(Steer.ActualWidth >= 32 && Send.ActualWidth >= 32 && Stop.ActualWidth >= 32);
        await CaptureAsync("steering-compact", ElementTheme.Dark);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 850, 920));
        await Task.Delay(250);
    }

    private async Task VerifyQueuedSteerAsync(ToolsFixture fixture, CodeSession current)
    {
        fixture.Update = current with { QueuedPrompt = "Check the dark theme afterwards." };
        Accept(fixture.Update);
        Ensure(Steer.IsEnabled && Prompt.Visibility == Visibility.Visible && Send.Visibility == Visibility.Collapsed);
        Ensure(Queued.Visibility == Visibility.Visible && fixture.SteeringCount == 0);
        InvokeButton(Steer);
        for (int index = 0; index < 60 && (busy || fixture.SteeringCount == 0); index++)
            await Task.Delay(50);

        Ensure(!busy && !requiresRefresh && fixture.SteeringCount == 1 && Prompt.Text == "");
        Ensure(detail?.QueuedPrompt == fixture.Update.QueuedPrompt && CurrentSteering.Items.Count == 1);
        Ensure(CurrentSteering.Visibility == Visibility.Visible);
        await CaptureAsync("steering-pending", ElementTheme.Dark);
    }

    private async Task VerifyLostSteerAsync(ToolsFixture fixture)
    {
        const string second = "Keep the compact view.";
        fixture.LoseSteeringReceipt = true;
        Prompt.Text = second;
        await Task.Delay(100);
        Ensure(Steer.IsEnabled && CanInsertFollowUp);
        InvokeButton(Steer);
        for (int index = 0; index < 60 && (busy || fixture.SteeringCount < 2); index++)
            await Task.Delay(50);

        Ensure(!busy);
        Ensure(fixture.SteeringCount == 2);
        Ensure(awaitingSteerReceipt && !requiresRefresh && Stop.IsEnabled && Refresh.IsEnabled);
        Ensure(Prompt.Text == second && !Prompt.IsEnabled && !Steer.IsEnabled && !Send.IsEnabled);
        Ensure(Feedback.IsOpen && Feedback.Message == SteeringUnconfirmed);
        await ReadStatusAsync(connection!, detail!);
        Ensure(!awaitingSteerReceipt && pendingSteer == null && !Feedback.IsOpen);
        Ensure(Prompt.IsEnabled && Prompt.Text == "" && fixture.SteeringCount == 2);
    }

    private async Task VerifyStalledSteerAsync(ToolsFixture fixture)
    {
        // Never send the next receipt. The client must release its busy state on its own.
        const string third = "Preserve the existing labels.";
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.HoldSteeringReceipt = held;
        try
        {
            Prompt.Text = third;
            await Task.Delay(100);
            InvokeButton(Steer);
            for (int index = 0; index < 170 && (busy || fixture.SteeringCount < 3); index++)
                await Task.Delay(50);
            Ensure(!busy && awaitingSteerReceipt && Stop.IsEnabled && Refresh.IsEnabled);
            Ensure(fixture.SteeringCount == 3 && Prompt.Text == third && !Steer.IsEnabled);
        }
        finally
        {
            held.TrySetResult();
        }

        // A late steering receipt must not dismiss another action's refresh requirement.
        requiresRefresh = true;
        const string unrelated = "Another change needs review.";
        Warn(unrelated);
        await ReadStatusAsync(connection!, detail!);
        Ensure(!awaitingSteerReceipt && pendingSteer == null && Prompt.Text == "");
        Ensure(requiresRefresh && !Prompt.IsEnabled && Feedback.IsOpen && Feedback.Message == unrelated);
        await GuardedAsync(RefreshWorkspaceAsync);
        Ensure(!requiresRefresh && Prompt.IsEnabled && fixture.SteeringCount == 3);
    }

    private async Task VerifySteerReuseAsync(ToolsFixture fixture, CodeSession active)
    {
        var applied = detail!.Steering![0];
        var note = detail.Steering[^1];
        fixture.Update = active with
        {
            Version = detail.Version + 1,
            Steering = [applied with { Status = "applied" }, note with { Status = "undelivered" }],
            State = "review"
        };
        Accept(fixture.Update);
        Prompt.Text = "Existing draft";
        await Task.Delay(180);
        var reuse = steeringActions.Single(button => button.Visibility == Visibility.Visible);
        InvokeButton(reuse);
        await Task.Delay(100);
        Ensure(Prompt.Text.ReplaceLineEndings("\n") == "Existing draft\n\n" + note.Prompt);
        Ensure(Steer.Visibility == Visibility.Collapsed && fixture.SteeringCount == 3);
        await CaptureAsync("steering-reuse", ElementTheme.Light);
    }

    private async Task VerifyStopDuringSteerAsync(ToolsFixture fixture, CodeSession current)
    {
        // Stop remains usable even when the server does not return a steering receipt.
        fixture.StopCase = StoppedStatus;
        fixture.Update = current with { Version = detail!.Version + 1 };
        var prior = fixture.Update;
        Accept(prior);
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.HoldSteeringReceipt = stalled;
        Prompt.Text = "A delayed request";
        InvokeButton(Steer);
        try
        {
            for (int index = 0; index < 40 && fixture.HoldSteeringReceipt != null; index++)
                await Task.Delay(50);
            Ensure(busy && Stop.IsEnabled && fixture.SteeringCount == 4);
            fixture.Update = prior;
            InvokeButton(Stop);
        }
        finally
        {
            stalled.TrySetResult();
        }

        for (int index = 0; index < 60 && detail?.State != StoppedStatus; index++)
            await Task.Delay(50);
        Ensure(fixture.StopWrites == 1 && detail?.State == StoppedStatus && !busy);
    }
}
#endif
