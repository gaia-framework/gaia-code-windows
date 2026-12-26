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
                var answer = earlier ? "Earlier call" : "Latest call";
                return new CodeVoicePage([new(answer, "assistant", answer, DateTimeOffset.UtcNow,
                    CallId: answer)], earlier ? null : "prior");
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

    private async Task VerifyRemoteHistoryAsync(string pipe)
    {
        var endpoint = new Uri(Environment.GetEnvironmentVariable("GAIA_SMOKE_ENDPOINT")!);
        Ensure(endpoint.IsLoopback);
        var log = Path.Combine(AppContext.BaseDirectory, "scale-remote.txt");
        File.WriteAllText(log, "WinUI using the disposable real Code backend, no task writes\n");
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
            await LoadPageAsync(false, 49999);
            await CaptureAsync("live-scale-middle", ElementTheme.Light);
            Observe($"Jump to turn 50000, start {turns.Start}, realized {actionBars.Count}");
            Ensure(turns.Start == 49999 && turns.HasEarlier && turns.HasLater);

            var timings = new List<double>();
            var peakControls = 0;
            for (int page = 0; page < 16; page++)
            {
                bool earlier = page < 8;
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
            await LoadPageAsync(false, 0);
            Ensure(turns.Start == 0);
            await CaptureAsync("live-scale-start", ElementTheme.Dark);
            ReturnToLatest();
            await Task.Delay(250);

            var panel = callPanel!;
            panel.Reveal();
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

    internal async Task VerifyScaleAsync()
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PIPE") is { Length: > 0 } pipe)
        {
            await VerifyRemoteHistoryAsync(pipe);
            return;
        }

        var log = Path.Combine(AppContext.BaseDirectory, "scale-results.txt");
        File.WriteAllText(log, "WinUI physical window with local synthetic HTTP server\n");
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
        Ensure(View.OpenCount == 1 && View.SelectedItem == View.Items[0]);

        var plus = Descendants<Button>(View).Single(button => button.Name == "AddButton");
        InvokeButton(plus);
        await Task.Delay(350);
        var menu = VisualTreeHelper.GetOpenPopupsForXamlRoot(Frame.XamlRoot)
            .SelectMany(popup => Descendants<MenuFlyoutPresenter>(popup.Child)).Single();
        await RenderProofAsync("scale-menu", menu, true);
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

        await LoadPageAsync(false, 49999);
        await CaptureAsync("scale-middle", ElementTheme.Dark);
        Observe($"Jump {turns.Start} to {turns.End}, realized {actionBars.Count}, scroll {Conversation.VerticalOffset:F0}");
        Ensure(turns.Start == 49999 && turns.HasEarlier && turns.HasLater);
        Ensure(actionBars.Any(bar => bar.Index == 49999));

        Conversation.ChangeView(null, 700, null, true);
        await Task.Delay(200);
        var visible = actionBars.Where(bar => bar.DataContext is ConversationTurn &&
            bar.TransformToVisual(Conversation).TransformPoint(default).Y is > 0 and < 240).First();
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
        var timings = new List<double>();
        int peak = 0;
        for (int page = 0; page < 20; page++)
        {
            watch.Restart();
            await LoadPageAsync(page < 10);
            Conversation.UpdateLayout();
            timings.Add(watch.Elapsed.TotalMilliseconds);
            peak = Math.Max(peak, actionBars.Count);
            await Task.Delay(60);
            Ensure(turns.Rows.Count <= ConversationWindow.Capacity);
        }

        Observe($"20 pages, median {timings.Order().ElementAt(10):F1} ms, max {timings.Max():F1} ms, peak action bars {peak}, reads {fixture.PageReads}");
        Ensure(peak < 40 && fixture.PageReads >= 22);
        await LoadPageAsync(false, 0);
        Ensure(turns.Start == 0);
        await CaptureAsync("scale-first", ElementTheme.Light);
        ReturnToLatest();
        await Task.Delay(250);
        Ensure(turns.Start == 99960 && SummaryActions.Index == 99999);

        var panel = callPanel!;
        panel.Reveal();
        await Task.Delay(250);
        var earlier = (Button)panel.FindName("Earlier");
        var later = (Button)panel.FindName("Later");
        Ensure(earlier.IsEnabled && !later.IsEnabled);
        InvokeButton(earlier);
        await Task.Delay(250);
        Ensure(!earlier.IsEnabled && later.IsEnabled);
        await CaptureAsync("scale-calls", ElementTheme.Dark);
        InvokeButton(later);
        await Task.Delay(200);
        Ensure(earlier.IsEnabled && !later.IsEnabled);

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
        Observe($"Tray ready {tray?.Ready}");
        Ensure(tray?.Ready == true);
        var icon = tray!;
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.Minimize();
        await Task.Delay(400);
        Observe($"Minimize hidden {!Visible}");
        Ensure(!Visible);
        ((MenuFlyoutItem)icon.FindName("Open")).Command.Execute(null);
        await Task.Delay(350);
        Ensure(Visible && !closed);
        Ensure(PostWindowMessage(WinRT.Interop.WindowNative.GetWindowHandle(this), 0x0010, 0, 0));
        await Task.Delay(350);
        Observe($"Close kept window alive {!closed}");
        Ensure(!closed && !Visible);
        ShowFromTray();
        ConfigureTray(TrayBehavior.Disabled);
        Ensure(tray == null);
        ConfigureTray(TrayBehavior.Close);
        ((MenuFlyoutItem)tray!.FindName("Quit")).Command.Execute(null);
        await Task.Delay(500);
        Observe($"Quit closed {closed}, tray released {tray == null}");
        Ensure(closed && tray == null && connection == null);
    }
}
#endif
