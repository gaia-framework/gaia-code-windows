#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public bool Scale { get; private set; }

        public int PageReads { get; private set; }

        public bool FailPageOnce { get; set; }

        public bool FailOlderMessagesOnce { get; set; }

        public void PrepareLongSession()
        {
            Scale = true;
            var tail = SyntheticPage(99960, 40);
            Update = task with
            {
                HistoryStart = 99960,
                HistoryTotal = 100000,
                History = tail,
                Message = tail[^1].Summary
            };
        }

        private static CodeTurn[] SyntheticPage(int offset, int length) =>
            Enumerable.Range(offset, length).Select(i => new CodeTurn(
                $"Review calendar layout {i + 1:N0}.",
                i % 3 == 0 ? "I checked the narrow layout and updated the time labels. All 12 calendar tests passed." :
                    $"Calendar view {i + 1:N0} passed its layout tests.")).ToArray();

        private object HistoryResponse(string route)
        {
            if (route.StartsWith("/api/v1/code/voice/", StringComparison.Ordinal))
            {
                var earlier = route.Contains("&before=prior", StringComparison.Ordinal);
                var answer = earlier ? "The calendar check started." : "The calendar check passed.";
                var when = DateTimeOffset.UtcNow.AddMinutes(earlier ? -3 : -1);
                var status = new CodeVoiceMessage(answer, "assistant", answer, when, CallId: "calendar");
                if (!earlier) return new CodeVoicePage([status], "prior");
                return new CodeVoicePage([
                    status,
                    new("note", "user", "Review the tablet layout.", when.AddMinutes(1), CallId: "tablet")
                ]);
            }

            Ensure(route.StartsWith("/api/v1/code/sessions/demo/history?", StringComparison.Ordinal));
            var value = int.Parse(route.Split('=')[1]);
            var reverse = route.Contains("?before=", StringComparison.Ordinal);
            int start = reverse ? Math.Max(0, value - 40) : value;
            int length = reverse ? value - start : Math.Min(40, 100000 - start);
            PageReads++;
            return new CodeHistoryPage(start, 100000, SyntheticPage(start, length));
        }
    }

    // Seed a distant page without driving the viewport through 50,000 messages.
    // Only use the application scroll handler after the initial anchor has settled.
    private async Task SeedHistoryAsync(int start)
    {
        var historyPage = await connection!.Sessions.GetHistoryPageAsync(detail!.Id, start: start);
        pausePaging = true;
        turns.Apply(historyPage, false, true);
        UpdateHistory();
        Conversation.UpdateLayout();
        Conversation.ChangeView(null, 0, null, true);
        await Task.Delay(200);
        previousOffset = Conversation.VerticalOffset;
        pausePaging = false;
    }

    private async Task VerifyRemoteHistoryAsync(string pipe)
    {
        var endpoint = new Uri(Environment.GetEnvironmentVariable("GAIA_SMOKE_ENDPOINT")!);
        Ensure(endpoint.IsLoopback);
        var log = Path.Combine(AppContext.BaseDirectory, "scale-remote.txt");
        await File.WriteAllTextAsync(log, "WinUI using the disposable real Code backend, no task writes\n");
        void Observe(string text) => File.AppendAllText(log, $"{text}\n");

        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1430, 920));
        AppWindow.Show(false);
        var code = await ReadFixturePairAsync(pipe);
        var watch = Stopwatch.StartNew();
        try
        {
            await GuardedAsync(() => ConnectAsync(endpoint, code));
            timer.Stop();
            await catalogLoad!;
            Conversation.UpdateLayout();
            Observe($"Pair, open session, load catalog and first layout {watch.ElapsedMilliseconds} ms");
            Ensure(detail != null && turns.Total == 100000 && detail.History?.Length == 40);
            await CaptureAsync("live-scale-latest", ElementTheme.Dark);
            Ensure(SummaryActions.Index == 99999 || TurnActions.Index == 99999);
            await SeedHistoryAsync(49999);
            await CaptureAsync("live-scale-middle", ElementTheme.Light);
            Observe($"Seed to turn 50000, start {turns.Start}, realized {actionBars.Count}");
            Ensure(turns.Start == 49999 && turns.HasEarlier && turns.HasLater);

            var timings = new List<double>();
            var peakControls = 0;
            for (int pageIndex = 0; pageIndex < 16; pageIndex++)
            {
                bool earlier = pageIndex < 8;
                int start = turns.Start;
                int end = turns.End;
                watch.Restart();
                await LoadPageAsync(earlier);
                Conversation.UpdateLayout();
                timings.Add(watch.Elapsed.TotalMilliseconds);
                peakControls = Math.Max(peakControls, actionBars.Count);
                Ensure(earlier ? turns.Start == start - 40 : turns.End == end + 40);
                Ensure(turns.Rows.Count <= 120);
                await Task.Delay(50);
            }

            Observe($"16 real pages. Median {timings.Order().ElementAt(8):F1} ms, max {timings.Max():F1} ms. Peak realized bars {peakControls}.");
            await SeedHistoryAsync(0);
            Ensure(turns.Start == 0);
            await CaptureAsync("live-scale-start", ElementTheme.Dark);
            ReturnToLatest();
            await Task.Delay(250);

            var panel = callPanel!;
            await panel.RevealAsync();
            await Task.Delay(350);
            var earlierButton = (Button)panel.FindName("Earlier");
            var laterButton = (Button)panel.FindName("Later");
            Ensure(earlierButton.IsEnabled && !laterButton.IsEnabled);
            InvokeButton(earlierButton);
            await Task.Delay(350);
            Ensure(earlierButton.IsEnabled && laterButton.IsEnabled);
            await CaptureAsync("live-scale-voice", ElementTheme.Light);
            InvokeButton(laterButton);
            await Task.Delay(350);
            Ensure(earlierButton.IsEnabled && !laterButton.IsEnabled);
            Observe("First turn, return to latest, older voice page, newer voice page passed.");
        }
        finally
        {
            if (connection != null)
                await DisconnectAsync();
        }
    }

    internal bool ScaleClosed => closed;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostWindowMessage(nint window, uint message, nuint wParam, nint lParam);

    internal async Task VerifyScaleAsync(bool historyOnly)
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PIPE") is { Length: > 0 } pipe)
        {
            await VerifyRemoteHistoryAsync(pipe);
            return;
        }

        var log = Path.Combine(AppContext.BaseDirectory, "scale-results.txt");
        await File.WriteAllTextAsync(log, "WinUI physical window with local synthetic HTTP server\n");
        void Observe(string text) => File.AppendAllText(log, $"{text}\n");

        using var fixture = new ToolsFixture();
        fixture.PrepareLongSession();
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1430, 920));
        AppWindow.Show(false);

        var watch = Stopwatch.StartNew();
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();
        await catalogLoad!;
        Conversation.UpdateLayout();
        Observe($"Pair, load and first layout {watch.ElapsedMilliseconds} ms");
        await CaptureAsync("scale-latest", ElementTheme.Dark);
        Observe($"Latest {turns.Start} to {turns.End}, realized {actionBars.Count}, scroll {Conversation.VerticalOffset:F0} of {Conversation.ScrollableHeight:F0}");
        Ensure(turns.Total == 100000 && turns.Start == 99960 && SummaryActions.Index == 99999);
        Ensure(Conversation.ScrollableHeight - Conversation.VerticalOffset <= 12);
        await CheckScaleTabsAsync();

        const string draft = "Keep this follow-up in progress.";
        Prompt.Text = draft;
        await SeedHistoryAsync(49999);
        await CaptureAsync("scale-middle", ElementTheme.Dark);
        Observe($"Seed {turns.Start} to {turns.End}, realized {actionBars.Count}, scroll {Conversation.VerticalOffset:F0}");
        Ensure(turns.Start == 49999 && turns.HasEarlier && turns.HasLater);
        Ensure(actionBars.Any(bar => bar.Index == 49999));

        Conversation.ChangeView(null, 700, null, true);
        await Task.Delay(200);
        var visible = actionBars.First(bar => bar.DataContext is ConversationTurn &&
            bar.TransformToVisual(Conversation).TransformPoint(default).Y is > 0 and < 240);
        var index = visible.Index;
        double y = visible.TransformToVisual(Conversation).TransformPoint(default).Y;
        await LoadPageAsync(true);
        await Task.Delay(300);
        var anchor = actionBars.FirstOrDefault(bar => bar.Index == index);
        var delta = anchor?.TransformToVisual(Conversation).TransformPoint(default).Y - y;
        Observe($"Append earlier page at {index} anchor displacement {delta} dp, scroll {Conversation.VerticalOffset:F0}");
        Ensure(delta.HasValue && Math.Abs(delta.Value) <= 3);
        Ensure(Conversation.ScrollableWidth == 0);

        Conversation.ChangeView(null, 3, null, true);
        await Task.Delay(400);
        Observe($"Automatic earlier page {turns.Start} offset {Conversation.VerticalOffset:F0}");
        Ensure(turns.Start == 49919);
        Ensure(Prompt.Text == draft);

        var end = turns.End;
        fixture.FailPageOnce = true;
        Conversation.ChangeView(null, Conversation.ScrollableHeight - 3, null, true);
        await Task.Delay(400);
        Ensure(turns.End == end && RetryHistoryPage.Visibility == Visibility.Visible);
        InvokeButton(RetryHistoryPage);
        await Task.Delay(400);
        Ensure(turns.End == end + 40 && RetryHistoryPage.Visibility == Visibility.Collapsed);
        Observe($"Automatic newer page and retry after HTTP 503, end {turns.End}");

        end = turns.End;
        Conversation.ChangeView(null, Conversation.ScrollableHeight - 3, null, true);
        await Task.Delay(400);
        Ensure(turns.End == end + 40 && Prompt.Text == draft);
        Observe($"Automatic newer page with preserved draft, end {turns.End}");

        var timings = new List<double>();
        int peak = 0;
        for (int pageIndex = 0; pageIndex < 20; pageIndex++)
        {
            watch.Restart();
            await LoadPageAsync(pageIndex < 10);
            Conversation.UpdateLayout();
            timings.Add(watch.Elapsed.TotalMilliseconds);
            peak = Math.Max(peak, actionBars.Count);
            await Task.Delay(60);
            Ensure(turns.Rows.Count <= ConversationWindow.Capacity);
        }

        Observe($"20 pages, median {timings.Order().ElementAt(10):F1} ms, max {timings.Max():F1} ms, peak action bars {peak}, reads {fixture.PageReads}");
        Ensure(peak < 40 && fixture.PageReads >= 22);
        await SeedHistoryAsync(0);
        Ensure(turns.Start == 0);
        await CaptureAsync("scale-first", ElementTheme.Light);
        ReturnToLatest();
        await Task.Delay(250);
        Ensure(turns.Start == 99960 && SummaryActions.Index == 99999);
        Ensure(Prompt.Text == draft);
        Prompt.Text = "";

        var panel = await CheckScaleCallsAsync(fixture, Observe);

        if (historyOnly)
        {
            await CheckScaleUpdatesAsync(fixture, panel, draft, Observe);
            return;
        }

        await CheckTrayLifecycleAsync(Observe);
    }

    private async Task CheckScaleTabsAsync()
    {
        Ensure(View.OpenCount == 1 && View.SelectedItem == View.Items[0]);

        var plus = Descendants<Button>(View).Single(button => button.Name == "AddButton");
        MenuFlyoutPresenter? FindMenu() => VisualTreeHelper.GetOpenPopupsForXamlRoot(Frame.XamlRoot)
            .SelectMany(popup => Descendants<MenuFlyoutPresenter>(popup.Child))
            .FirstOrDefault(item => item.IsLoaded && item.ActualWidth > 0 && item.ActualHeight > 0);
        InvokeButton(plus);
        await AwaitVoiceAsync(() => FindMenu() != null, "Open panel tabs menu");
        var menu = FindMenu()!;
        try
        {
            await RenderProofAsync("scale-menu", menu, true);
        }
        catch (ArgumentException) when (!menu.IsLoaded)
        {
            // A focus change on the test desktop can dismiss a flyout during capture.
            InvokeButton(plus);
            await AwaitVoiceAsync(() => FindMenu() != null, "Reopen dismissed panel tabs menu");
            menu = FindMenu()!;
            await RenderProofAsync("scale-menu", menu, true);
        }

        var check = Descendants<MenuFlyoutItem>(menu).Single(item => item.Text == "Checks");
        var peer = new MenuFlyoutItemAutomationPeer(check);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await Task.Delay(200);
        Ensure(View.SelectedItem == ChecksTab);

        View.SelectedItem = TerminalTab;
        View.SelectedItem = ChecksTab;
        Ensure(View.OpenCount == 3 && Checks.Visibility == Visibility.Visible);
        await CaptureAsync("scale-tabs", ElementTheme.Light);
        AppWindow.ResizeClient(new(475, 855));
        await CaptureAsync("scale-compact", ElementTheme.Dark);
        AppWindow.ResizeClient(new(1420, 880));
        await Task.Delay(400);
        View.Close(ChecksTab);
        Ensure(View.OpenCount == 2 && View.SelectedItem == View.Items[0]);
        View.Close(TerminalTab);
        View.Close(View.Items[0]);
        Ensure(!paneOpen);
        Ensure(ResumeTools.Visibility == Visibility.Visible);
        InvokeButton(ResumeTools);
        await Task.Delay(220);
        Ensure(paneOpen && Body.Visibility == Visibility.Visible);
    }

    private async Task<VoicePanel> CheckScaleCallsAsync(ToolsFixture fixture, Action<string> log)
    {
        var panel = callPanel!;
        await panel.RevealAsync();
        await Task.Delay(250);
        var earlier = (Button)panel.FindName("Earlier");
        var later = (Button)panel.FindName("Later");
        Ensure(earlier.IsEnabled && !later.IsEnabled);
        fixture.FailOlderMessagesOnce = true;
        InvokeButton(earlier);
        var retry = (Button)panel.FindName("RetryHistory");
        await AwaitVoiceAsync(() => retry.Visibility == Visibility.Visible, "Retry earlier messages");
        InvokeButton(retry);
        await AwaitVoiceAsync(() => !earlier.IsEnabled && later.IsEnabled, "Show earlier messages");
        var calls = (ComboBox)panel.FindName("CallPicker");
        Ensure(calls.Items.Count == 2 && calls.SelectedItem is SavedCall { CallId: "calendar" });
        log("Earlier voice page recovered after HTTP 503 and kept the selected call.");
        await CaptureAsync("scale-calls", ElementTheme.Dark);
        InvokeButton(later);
        await Task.Delay(200);
        Ensure(earlier.IsEnabled && !later.IsEnabled);
        return panel;
    }

    private async Task CheckScaleUpdatesAsync(ToolsFixture fixture, VoicePanel panel, string draft, Action<string> log)
    {
        ReturnToLatest();
        await Task.Delay(250);
        var current = detail!;
        var kept = turns.Rows[^1];
        var next = current with
        {
            History = [.. current.History![1..], new("Check again", "Verified")],
            HistoryStart = 99961,
            HistoryTotal = 100001,
            Version = current.Version + 1,
            Message = "Verified"
        };
        Accept(next);
        await Task.Delay(300);
        Ensure(ReferenceEquals(kept, turns.Rows[^2]) && turns.Start == 99961 && SummaryActions.Index == 100000);
        Ensure(Conversation.ScrollableHeight - Conversation.VerticalOffset <= 12);
        log("New turn retained overlapping row controls and followed the latest answer.");

        Prompt.Text = draft;
        fixture.Update = next with { HistoryTotal = 100002 };
        try
        {
            await OpenAsync(next.Id);
            throw new InvalidOperationException("Invalid history was accepted.");
        }
        catch (InvalidDataException)
        {
            Ensure(ReferenceEquals(next, detail) && ReferenceEquals(kept, turns.Rows[^2]));
            Ensure(Prompt.Text == draft && callPanel == panel);
        }
        log("Rejected invalid history before releasing the workspace, draft or call panel.");
        await DisconnectAsync();
    }

    private async Task CheckTrayLifecycleAsync(Action<string> log)
    {
        await CaptureDialogAsync("scale-preferences", () => InvokeButton(SettingsButton), inspect: async dialog =>
        {
            var editor = (SpeechSettingsPanel)dialog.Content;
            var scroll = (ScrollViewer)editor.FindName("SettingsScroll");
            scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
            await RenderProofAsync("scale-tray-settings", dialog);
        });
        ConfigureTray(TrayBehavior.MinimizeAndClose);
        AppWindow.Changed += PresenterChanged;
        await Task.Delay(250);
        log($"Tray ready {tray?.Ready}");
        Ensure(tray?.Ready == true);
        var icon = tray!;
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.Minimize();
        await Task.Delay(400);
        log($"Minimize hidden {!Visible}");
        Ensure(!Visible);
        ((MenuFlyoutItem)icon.FindName("Open")).Command.Execute(null);
        await Task.Delay(350);
        Ensure(Visible && !closed);
        Ensure(PostWindowMessage(WinRT.Interop.WindowNative.GetWindowHandle(this), 0x0010, 0, 0));
        await Task.Delay(350);
        log($"Close kept window alive {!closed}");
        Ensure(!closed && !Visible);
        ShowFromTray();
        ConfigureTray(TrayBehavior.Disabled);
        Ensure(tray == null);
        ConfigureTray(TrayBehavior.Close);
        ((MenuFlyoutItem)tray!.FindName("Quit")).Command.Execute(null);
        await Task.Delay(500);
        log($"Quit closed {closed}, tray released {tray == null}");
        Ensure(closed && tray == null && connection == null);
    }
}
#endif
