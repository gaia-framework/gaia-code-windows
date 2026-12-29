#if GAIA_SMOKE
using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string StartDebugAction = "start";
    private const string BrowserInputAction = "browserInput";
    private const string CaptureAction = "capture";
    private const string ClickAction = "click";

    internal async Task VerifyInputRecoveryAsync()
    {
        using var fixture = new ToolsFixture();
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 560, 720));
        AppWindow.Show(false);
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();
        try
        {
            await VerifyDebuggerInputRecoveryAsync(fixture);

            var first = Convert.ToBase64String(await SampleJpegAsync(172));
            var second = Convert.ToBase64String(await SampleJpegAsync(25));
            fixture.BrowserJpeg = first;
            View.SelectedItem = AppTab;
            DisplayPanel();
            AppAuto.IsChecked = false;
            await ConsoleOperationAsync("open");
            await ConsoleOperationAsync(DebugOperation, debug: Browser.Start(AppEntryPath));

            async Task AwaitFrameAsync(string frame)
            {
                for (var i = 0; i < 60 && renderedCapture != frame; i++) await Task.Delay(50);
                Ensure(renderedCapture == frame && AppFrame.Source != null && !uncertain);
            }

            await AwaitFrameAsync(first);
            Ensure(AppVisible && AppReady);
            AppText.Text = "test text";
            fixture.RejectAfter = BrowserInputAction;
            await TypeInAppAsync();
            Ensure(uncertain && AppText.Text == "" && !shellTimer.IsEnabled);
            Ensure(AppRecovery.Visibility == Visibility.Visible && AppReconnect.IsEnabled);
            Ensure(AppFrame.Source == null && AppPoint(10, 10) == null && !AppSendKey.IsEnabled);
            Ensure(!viewportTimer.IsEnabled && AppInput.Visibility == Visibility.Collapsed);
            await CaptureAsync("workspace-app-recovery", ElementTheme.Light);
            await SendAppKeyAsync("Enter");
            Ensure(fixture.DebugActions[^1] == BrowserInputAction);

            // Even if a reconnect fails while capturing, the original gesture is not retried.
            fixture.RejectAfter = CaptureAction;
            await ConsoleOperationAsync("open");
            Ensure(uncertain && AppFrame.Source == null && AppRecoveryMessage.Text.Contains("Nothing will be resent"));
            fixture.BrowserJpeg = second;
            await ConsoleOperationAsync("open");
            await AwaitFrameAsync(second);
            Ensure(AppRecovery.Visibility == Visibility.Collapsed && AppSendKey.IsEnabled);
            Ensure(fixture.DebugActions.SequenceEqual(
                new[] { StartDebugAction, "next", StartDebugAction, BrowserInputAction, CaptureAction, CaptureAction }));

            var click = new CodeDebugRequest(ClickAction) { X = 20, Y = 20 };
            var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            pendingFrame = frame.Task;
            var waiting = ConsoleOperationAsync(DebugOperation, debug: click);
            Ensure(waitingForFrame);
            await ConsoleOperationAsync(DebugOperation, debug: click);
            fixture.BrowserJpeg = first;
            await ConsoleOperationAsync(DebugOperation, debug: new(CaptureAction), automatic: true);
            frame.SetResult();
            await waiting;
            pendingFrame = null;
            await AwaitFrameAsync(first);
            Ensure(!fixture.DebugActions.Contains(ClickAction) && !waitingForFrame);

            AppText.Text = "pending text";
            frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            pendingFrame = frame.Task;
            var typing = TypeInAppAsync();
            fixture.BrowserJpeg = second;
            await ConsoleOperationAsync(DebugOperation, debug: new(CaptureAction), automatic: true);
            frame.SetResult();
            await typing;
            pendingFrame = null;
            await AwaitFrameAsync(second);
            Ensure(AppText.Text == "pending text" && fixture.DebugActions.Count(action => action == BrowserInputAction) == 1);
            fixture.BrowserJpeg = first;
            fixture.RejectAfter = ClickAction;
            await ConsoleOperationAsync(DebugOperation, debug: click);
            Ensure(uncertain && AppFrame.Source == null);
            await ConsoleOperationAsync("open");
            await AwaitFrameAsync(first);
            Ensure(fixture.DebugActions.Count(action => action == ClickAction) == 1);
            Ensure(fixture.DebugActions[^1] == CaptureAction);
            await ConsoleOperationAsync("close");
            Ensure(shell == null && !uncertain);
        }
        finally
        {
            await DisconnectAsync();
        }
    }

    private async Task VerifyDebuggerInputRecoveryAsync(ToolsFixture fixture)
    {
        Frame.UpdateLayout();
        await Task.Delay(350);
        // The compact layout opens on the conversation until the user requests the tools pane.
        ReopenTools(ResumeTools, new RoutedEventArgs());
        View.SelectedItem = TerminalTab;
        DisplayPanel();
        await ConsoleOperationAsync("open");
        DebuggerToggle.IsChecked = true;
        UpdateTerminal();
        await ConsoleOperationAsync(DebugOperation, debug: new(StartDebugAction, "node", "src/main.js", [2]));
        ShowShell(await connection!.ReadShellAsync(detail!.Id, shell!));
        fixture.RejectAfter = "next";
        await ConsoleOperationAsync(DebugOperation, debug: new("next"));
        Ensure(uncertain && !DebugPanel.IsEnabled && !shellTimer.IsEnabled);
        Ensure(ShellState.Text.Contains("Nothing will be resent"));
        await CaptureAsync("workspace-debugger-recovery", ElementTheme.Dark);
        Ensure(Terminal.Visibility == Visibility.Visible);
        await ConsoleOperationAsync("open");
        Ensure(!uncertain && DebugPanel.IsEnabled && DebugPanel.Model.Paused);
        Ensure(fixture.DebugActions.SequenceEqual(new[] { StartDebugAction, "next" }));
        await ConsoleOperationAsync("close");
    }
}
#endif
