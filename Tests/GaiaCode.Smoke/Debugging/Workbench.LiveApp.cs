#if GAIA_SMOKE
using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async Task VerifyLiveAppAsync(bool loseClickReply)
    {
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1600, 900));
        AppWindow.Show(false);
        Frame.RequestedTheme = ElementTheme.Dark;
        SetBusy(true);
        View.SelectedItem = FilesTab;
        DisplayPanel();
        await LoadFilesAsync();
        FilePanel.IsPaneOpen = false;
        SetBusy(false);
        await SwitchDocumentAsync("README.md");
        Ensure(opened?.Path == "README.md" && PreviewPage.Visibility == Visibility.Visible && shell == null);
        await PreviewPage.CaptureAsync("app-readme");
        await PreviewPage.ClickGuideLinkAsync();
        for (var i = 0; i < 150 && (opened?.Path != "index.html" || busy); i++)
            await Task.Delay(100);

        Ensure(opened?.Path == "index.html" && PreviewPage.Visibility == Visibility.Visible && shell == null);
        await PreviewPage.CaptureAsync("app-static");
        Ensure(RunFile.Visibility == Visibility.Visible && RunFile.IsEnabled);
        RecordAppUsage("static", 0);

        async Task WaitAsync(Func<bool> check, string step, int attempts = 100)
        {
            for (var i = 0; i < attempts && !check(); i++)
            {
                if (uncertain || shell?.Debug?.State == "error" || !sending && shell != null &&
                    (shell.Debug == null || shell.Debug.State == "running" && !Browser.Input)) break;
                await Task.Delay(100);
            }

            if (!check())
            {
                await CaptureAsync("app-failed-" + step, ElementTheme.Dark);
                throw new InvalidOperationException($"App check failed at {step}. State {shell?.Debug?.State}.");
            }
        }

        bool Ready() => !sending && pendingFrame == null && !viewportTimer.IsEnabled && Browser.Input &&
            (!Browser.Responsive || Browser.Viewport == DesiredViewport) &&
            renderedCapture != null && renderedCapture == shell?.Debug?.Screenshot;

        async Task RequestAsync(CodeDebugRequest request)
        {
            var prior = shell?.Sequence;
            await ConsoleOperationAsync("debug", debug: request);
            await WaitAsync(() => Ready() && shell?.Sequence > prior, request.Operation ?? request.Action);
        }

        CodeDebugRequest Target(double x, double y)
        {
            var viewport = Browser.Viewport;
            var scale = Math.Min(AppFrame.ActualWidth / viewport.Width, AppFrame.ActualHeight / viewport.Height);
            return AppPoint(AppFrame.ActualWidth / 2 + (x - viewport.Width / 2.0) * scale,
                AppFrame.ActualHeight / 2 + (y - viewport.Height / 2.0) * scale)
                ?? throw new InvalidOperationException("No app target.");
        }

        InvokeButton(RunFile);
        await WaitAsync(Ready, "launch", 1400);
        Ensure(AppInput.Visibility == Visibility.Visible && View.SelectedItem == AppTab);
        var start = shell!.Sequence;
        await WaitAsync(() => Ready() && shell?.Sequence > start, "live update");
        AppAuto.IsChecked = false;
        UpdateTerminal();
        await CaptureAsync("app-running", ElementTheme.Dark);
        var splitViewport = Browser.Viewport;
        if (Browser.Responsive)
        {
            Ensure(shell.IdleTimeoutSeconds > 0);
            var now = Environment.TickCount64;
            lastShellRead = now - 61_000;
            await WaitAsync(() => lastShellRead >= now && Ready(), "renew");
        }
        var initial = renderedCapture;
        if (loseClickReply)
        {
            // Send a real click. Keep only the server's acknowledged sequence for the assertion,
            // discarding the response before the UI sees it, as it would after a network outage.
            var click = Target(160, 180);
            var original = shell;
            var accepted = (await connection!.DebugAsync(detail!.Id, original, click)).Sequence;
            await HandleShellErrorAsync(new HttpRequestException("Simulated lost reply."), "debug", click);
            Ensure(uncertain && !shellTimer.IsEnabled && AppFrame.Source == null);
            Ensure(shell?.Sequence == original.Sequence && AppReconnect.IsEnabled);
            await CaptureAsync("app-lost-reply", ElementTheme.Dark);
            InvokeButton(AppReconnect);
            for (var i = 0; i < 250 && sending; i++) await Task.Delay(100);
            await WaitAsync(Ready, "reconnect");
            Ensure(shell!.Id == original.Id && shell.Sequence == accepted + 1);
            Ensure(renderedCapture != initial && !uncertain && AppRecovery.Visibility == Visibility.Collapsed);
            await CaptureAsync("app-recovered", ElementTheme.Dark);
            await ConsoleOperationAsync("close");
            Ensure(shell == null && AppFrame.Source == null && !shellTimer.IsEnabled);
            return;
        }

        await RequestAsync(Target(160, 180));
        Ensure(renderedCapture != initial);
        await RequestAsync(Target(185, 274));
        AppText.Text = "WinUI QA";
        await TypeInAppAsync();
        await WaitAsync(() => Ready() && AppText.Text == "", "type");
        await SendAppKeyAsync("Enter");
        await WaitAsync(Ready, "enter");
        await CaptureAsync("app-saved", ElementTheme.Dark);
        var saved = renderedCapture;
        await RequestAsync(Target(72, 357));
        Ensure(renderedCapture != saved);
        // Live capture is disabled. Verify the first response before any resize can replace it.
        var destination = shell.Sequence;
        await CaptureAsync("app-first-destination", ElementTheme.Dark);
        Ensure(shell.Sequence == destination && renderedCapture == shell.Debug?.Screenshot);
        RecordAppUsage("first-navigation", 0);
        for (var round = 1; round <= 4; round++)
        {
            await RequestAsync(new("browserInput") { Operation = "back" });
            await RequestAsync(new("browserInput") { Operation = "forward" });
            View.SelectedItem = FilesTab;
            Ensure(AppFrame.Source == null && appCapture == null && !shellTimer.IsEnabled && !viewportTimer.IsEnabled);
            View.SelectedItem = TerminalTab;
            Ensure(DebugPanel.Model.Snapshot != null);
            View.SelectedItem = AppTab;
            await WaitAsync(Ready, "return to app");
            Ensure(AppFrame.Source != null && AppText.Text == "");
            RecordAppUsage("app-switch", round);
        }
        ExpandPane(this, new RoutedEventArgs());
        await Task.Delay(350);
        await WaitAsync(Ready, "expand");
        if (Browser.Responsive) Ensure(Browser.Viewport.Width > splitViewport.Width);
        await CaptureAsync("app-details", ElementTheme.Light);

        foreach (var operation in new[] { "back", "forward", "reload", "back" })
            await RequestAsync(new("browserInput") { Operation = operation });
        await RequestAsync(Browser.Scroll(Target(600, 360), -1080, false)!);
        await CaptureAsync("app-scroll", ElementTheme.Light);
        ExpandPane(this, new RoutedEventArgs());
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 500, 760));
        await Task.Delay(350);
        await WaitAsync(Ready, "compact");
        await CaptureAsync("app-narrow", ElementTheme.Dark);
        if (Browser.Responsive)
        {
            var narrowWidth = Browser.Viewport.Width;
            Ensure(narrowWidth < splitViewport.Width);
            AppZoom.SelectedIndex = 3;
            AppZoom.SelectedIndex = 4;
            await WaitAsync(() => Browser.Viewport.Width < narrowWidth && Ready(), "zoom");
            await CaptureAsync("app-zoom", ElementTheme.Dark);
            AppZoom.SelectedIndex = 2;
            await WaitAsync(() => Browser.Viewport.Width == narrowWidth && Ready(), "fit");
        }
        AppAuto.IsChecked = true;
        View.SelectedItem = FilesTab;
        await Task.Delay(1300);
        Ensure(!shellTimer.IsEnabled && shell != null);
        View.SelectedItem = AppTab;
        await Task.Delay(150);
        var dedicated = shell?.DebugOnly == true;
        InvokeButton(AppStop);
        await WaitAsync(() => !Browser.Active && !sending, "stop");
        Ensure(AppFrame.Source == null && (shell == null) == dedicated);
        if (!dedicated) await ConsoleOperationAsync("close");
        Ensure(shell == null);
        RecordAppUsage("first-stop", 0);
        await DiscoverAppEntriesAsync();
        Ensure(appEntries.Contains("index.html"));
        await CaptureAsync("app-entry", ElementTheme.Light);
        AppEntry.Text = "index.html";
        InvokeButton(RunApp);
        await WaitAsync(Ready, "entry", 1000);
        Ensure(shell?.Debug?.Path == "index.html" && shell.DebugOnly == dedicated);
        await CaptureAsync(dedicated ? "app-dedicated" : "app-legacy", ElementTheme.Light);
        await ConsoleOperationAsync("debug", debug: new("stop"));
        await ConsoleOperationAsync("close");
        Ensure(shell == null);
        Ensure(AppFrame.Source == null && !viewportTimer.IsEnabled && !shellTimer.IsEnabled);
        RecordAppUsage("second-stop", 0);
        await ExerciseDocumentLifetimeAsync();
    }

    private async Task ExerciseDocumentLifetimeAsync()
    {
        View.SelectedItem = FilesTab;
        for (var round = 1; round <= 3; round++)
        {
            await SwitchDocumentAsync("README.md");
            var renderer = PreviewPage.RendererForTest;
            Ensure(renderer != null && PreviewPage.Visibility == Visibility.Visible);
            await PreviewPage.CaptureAsync("app-guide");
            await ToggleDocumentAsync();
            Ensure(SourcePanel.Visibility == Visibility.Visible && Source.Text.Contains("Interactive browser QA"));
            await ToggleDocumentAsync();
            await SwitchDocumentAsync("index.html");
            await PreviewPage.CaptureAsync("app-reopened");
            Ensure(!dirty && opened?.Path == "index.html" && documents.Count == 2);
            Ensure(renderer == PreviewPage.RendererForTest);
            RecordAppUsage("open-documents", round);
            await CloseDocumentAsync(documents["README.md"]);
            await CloseDocumentAsync(documents["index.html"]);
            Ensure(PreviewPage.RendererForTest == null && documents.Count == 0 && FileTabs.TabItems.Count == 0);
            Ensure(opened == null && Source.Text == "" && !shellTimer.IsEnabled && !viewportTimer.IsEnabled);
            await Task.Delay(300);
            RecordAppUsage("close-documents", round);
        }

        await OpenAsync(detail!.Id);
        Ensure(PreviewPage.RendererForTest == null && documents.Count == 0 && View.SelectedItem == View.Items[0]);
        await CaptureAsync("app-reentered", ElementTheme.Dark);
        RecordAppUsage("reentered", 0);
    }

    private void RecordAppUsage(string stage, int round)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "app-lifecycle.csv");
        if (stage == "static")
            File.WriteAllText(path, "stage,round,privateBytes,workingSet,managedBytes,handles,webView,bitmap,tabs,shellTimer,resizeTimer,shell\n");
        using var app = System.Diagnostics.Process.GetCurrentProcess();
        File.AppendAllText(path, $"{stage},{round},{app.PrivateMemorySize64},{app.WorkingSet64}," +
            $"{GC.GetTotalMemory(false)},{app.HandleCount},{PreviewPage.RendererForTest != null}," +
            $"{AppFrame.Source != null},{documents.Count},{shellTimer.IsEnabled},{viewportTimer.IsEnabled},{shell != null}\n");
    }
}
#endif
