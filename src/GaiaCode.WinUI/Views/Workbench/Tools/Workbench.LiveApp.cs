using GaiaCode.Models;
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string DebugOperation = "debug";
    private string[] appEntries = [];
    private string? appCapture;
    private string? renderedCapture;
    private Task? pendingFrame;
    private readonly DispatcherTimer viewportTimer = new() { Interval = TimeSpan.FromMilliseconds(240) };
    private BrowserViewport? attemptedViewport;
    private bool measuringApp;
    private bool resizingApp;
    private long lastShellRead;

    private LiveAppViewModel Browser => new(shell);
    private bool AppReady => !closed && !dirty && !busy && !sending && !uncertain && !requiresRefresh &&
        SupportsShell && detail != null && connection != null;
    private bool LiveRefresh => View.SelectedItem == AppTab && AppAuto.IsChecked is true &&
        Browser.Running && !requiresRefresh;
    private bool StartingApp => View.SelectedItem == AppTab && Browser.Open && shell?.Debug?.State == "starting";
    private bool PanelVisible => paneOpen && !closed && Body.Visibility == Visibility.Visible && Visible &&
        AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };
    private bool AppVisible => PanelVisible && View.SelectedItem == AppTab;

    private BrowserViewport? DesiredViewport => BrowserViewport.Fit(AppCanvas.ActualWidth - 2,
        AppCanvas.ActualHeight - 2, AppZoom.SelectedIndex switch
        {
            0 => .67,
            1 => .8,
            3 => 1.25,
            4 => 1.5,
            5 => 2,
            _ => 1
        });

    private void FitAppViewport(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 498;
        AppToolbar.RowSpacing = compact ? 4 : 0;
        Grid.SetRow(AppActions, compact ? 1 : 0);
        Grid.SetColumn(AppActions, compact ? 0 : 2);
        Grid.SetColumnSpan(AppActions, compact ? 3 : 1);
        UpdateAppHeight();
    }

    private void UpdateAppHeight()
    {
        // A legacy browser has a fixed aspect ratio. Let a responsive guest fill the whole pane.
        var width = Math.Max(0, LiveApp.ActualWidth - 2);
        LiveApp.RowDefinitions[3].MaxHeight = uncertain || measuringApp || Browser.Responsive ||
            StartingApp && Browser.SupportsViewport ? double.PositiveInfinity : 2 + Math.Ceiling(width * 720 / 1280);
    }

    private void AppFrameChanged(object sender, SizeChangedEventArgs args) => QueueAppResize(debounce: true);

    private void QueueAppResize(bool debounce = false)
    {
        if (debounce) viewportTimer.Stop();
        if (closed || measuringApp || !AppVisible || !Browser.Responsive || resizingApp || uncertain || requiresRefresh ||
            viewportTimer.IsEnabled || DesiredViewport is not { } target)
            return;

        if (target == Browser.Viewport)
            attemptedViewport = null;
        else if (target != attemptedViewport)
            viewportTimer.Start();
    }

    private async void ApplyAppResize(object? sender, object args)
    {
        viewportTimer.Stop();
        if (!AppVisible || !Browser.Responsive || uncertain || requiresRefresh) return;
        if (!AppReady || pendingFrame != null || reading)
        {
            QueueAppResize();
            return;
        }

        var target = DesiredViewport;
        if (Browser.Resize(target) is not { } resize || attemptedViewport == target) return;
        attemptedViewport = target;
        resizingApp = true;
        try
        {
            pendingFrame = ConsoleOperationAsync(DebugOperation, debug: resize, automatic: true);
            await pendingFrame;
        }
        finally
        {
            pendingFrame = null;
            resizingApp = false;
            QueueAppResize();
        }
    }

    private void InitializeAppKeys()
    {
        viewportTimer.Tick += ApplyAppResize;
        AppZoom.SelectionChanged += ZoomChanged;
        string[] keys = ["Enter", "Tab", "Shift+Tab", "Escape", "Space", "Backspace", "Delete", "ArrowUp",
            "ArrowDown", "ArrowLeft", "ArrowRight", "Home", "End", "PageUp", "PageDown"];

        foreach (var key in keys)
        {
            var item = new MenuFlyoutItem { Text = key };
            item.Click += SendAppKey;
            AppKeys.Items.Add(item);
        }
    }

    private void ZoomChanged(object sender, SelectionChangedEventArgs args) => QueueAppResize(debounce: true);

    private async void SendAppKey(object sender, RoutedEventArgs args)
    {
        if (sender is MenuFlyoutItem key) await SendAppKeyAsync(key.Text);
    }

    private void DisposeAppControls()
    {
        viewportTimer.Stop();
        viewportTimer.Tick -= ApplyAppResize;
        AppZoom.SelectionChanged -= ZoomChanged;
        foreach (var item in AppKeys.Items.OfType<MenuFlyoutItem>()) item.Click -= SendAppKey;
        RenderAppFrame(null);
    }

    private void ResetApp()
    {
        viewportTimer.Stop();
        attemptedViewport = null;
        AppZoom.SelectedIndex = 2;
        appEntries = [];
        appCapture = renderedCapture = null;
        AppFrame.Source = null;
        AppEntry.Text = AppText.Text = "";
        AppEntry.ItemsSource = null;
        AppAuto.IsChecked = true;
    }

    private async Task DiscoverAppEntriesAsync()
    {
        if (!Interactive || connection is not { } peer || detail is not { } session || Browser.Active)
            return;

        void Suggest(IEnumerable<string> paths)
        {
            appEntries = LiveAppViewModel.Entries(paths.Concat(documents.Keys));
            AppEntry.ItemsSource = appEntries;
            if (AppEntry.Text.Length == 0 && AppEntry.FocusState == FocusState.Unfocused)
                AppEntry.Text = appEntries.FirstOrDefault() ?? "";
        }

        Suggest(page.Files);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var result = await peer.TreePageAsync(session.Id, ".html", cancellationToken: timeout.Token);
            if (!closed && connection == peer && session == detail && View.SelectedItem == AppTab)
                Suggest(result.Files);
        }
        catch (Exception error) when (IsTransportError(error))
        {
            // An explicit relative path still works when automatic suggestions are unavailable.
        }
    }

    private void FilterAppEntries(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            sender.ItemsSource = appEntries.Where(path => path.Contains(sender.Text, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (RunApp != null) RunApp.IsEnabled = CanStartApp();
    }

    private void OpenAppEntries(object sender, RoutedEventArgs args)
    {
        AppEntry.ItemsSource = appEntries;
        AppEntry.IsSuggestionListOpen = appEntries.Length > 0;
    }

    private bool CanStartApp() => AppReady && !stale && !Browser.Active && (shell == null || Browser.Available) &&
        LiveAppViewModel.IsHtml(AppEntry.Text);

    private async void RunDocument(object sender, RoutedEventArgs args)
    {
        if (!AppReady || stale || opened is not { } file || !LiveAppViewModel.IsHtml(file.Path)) return;
        AppEntry.Text = file.Path;
        View.SelectedItem = AppTab;
        if (!Browser.Active) await StartAppAsync();
    }

    private async void StartBrowser(object sender, RoutedEventArgs args) => await StartAppAsync();

    private async Task StartAppAsync()
    {
        if (!CanStartApp() || detail is not { } session) return;

        var path = AppEntry.Text;
        AppEntry.IsSuggestionListOpen = false;
        if (shell == null)
            await ConsoleOperationAsync("open");

        // Opening a shell can resume a running debugger. Never replace it or replay a launch.
        if (View.SelectedItem != AppTab || !paneOpen || !CanStartApp() || session != detail ||
            shellSession != session.Id)
            return;

        // Measure the running layout before starting Chromium, including compact toolbars and
        // the input row. This also gives CSS media queries the correct initial dimensions.
        measuringApp = Browser.SupportsViewport;
        UpdateApp();
        LiveApp.UpdateLayout();
        var request = Browser.Start(path, DesiredViewport);
        measuringApp = false;
        if (request == null) return;
        attemptedViewport = null;
        AppAuto.IsChecked = true;
        await ConsoleOperationAsync(DebugOperation, debug: request);
        if (AppReady && View.SelectedItem == AppTab && Browser.Running && string.IsNullOrEmpty(shell?.Debug?.Screenshot))
            await ConsoleOperationAsync(DebugOperation, debug: new("capture"));
    }

    private void UpdateApp()
    {
        if (View.SelectedItem != AppTab || !paneOpen)
        {
            viewportTimer.Stop();
            // Keep only the shell's compressed snapshot while the user works in another pane.
            RenderAppFrame(null);
            if (!Browser.Open && AppText.Text.Length != 0) AppText.Text = "";
            return;
        }
        var model = Browser;
        var debug = shell?.Debug;
        UpdateAppHeight();
        UpdateBrowserControls(model);
        if (!model.Open) AppText.Text = "";
        AppStatus.Text = AppMessage(model);
        RenderAppFrame(!uncertain && model.Open ? debug?.Screenshot : null);
        if (uncertain) viewportTimer.Stop();
        QueueAppResize();
    }

    private void UpdateBrowserControls(LiveAppViewModel model)
    {
        AppRecovery.Visibility = Show(uncertain);
        AppRecoveryMessage.Text = uncertain ? ShellState.Text : "";
        AppReconnect.IsEnabled = !busy && !sending;
        AppReconnect.Content = sending ? "Connecting…" : "Reconnect";
        AppStatus.Visibility = Show(!uncertain);
        AppLaunch.Visibility = Show(!model.Active && !uncertain && !measuringApp);
        AppEntry.IsEnabled = AppReady;
        RunApp.IsEnabled = CanStartApp();
        AppToolbar.Visibility = AppCanvas.Visibility = Show(!uncertain && (model.Open || measuringApp));
        AppHistory.Visibility = AppInput.Visibility = Show(!uncertain && (model.Input || measuringApp));
        UpdateBrowserInput(model);
    }

    private void UpdateBrowserInput(LiveAppViewModel model)
    {
        var debug = shell?.Debug;
        AppSendKey.IsEnabled = AppReady && model.Input;
        AppZoom.Visibility = Show(measuringApp || model.Responsive);
        AppStop.IsEnabled = AppReady;
        ToolTipService.SetToolTip(AppStop, shell?.DebugOnly is true
            ? "Stop the app and end its isolated debugger copy"
            : "Stop the app and keep the shell open");
        AppRefresh.IsEnabled = AppAuto.IsEnabled = AppReady && !StartingApp;
        foreach (var button in AppHistory.Children.OfType<Button>())
            button.IsEnabled = AppReady;
        AppPath.Text = model.Open ? $"Entry · {debug?.Path}" : "";
        ToolTipService.SetToolTip(AppPath, model.Open ? $"Entry file · {debug?.Path}" : null);
        SendAppText.IsEnabled = AppReady && model.Input && CodeDebugRequest.ValidBrowserText(AppText.Text);
        AppText.IsEnabled = !uncertain;
    }

    private string AppMessage(LiveAppViewModel model)
    {
        if (uncertain) return ShellState.Text;
        if (requiresRefresh || stale) return "Refresh this session before running the app.";
        if (model.Active && !model.Open) return $"A debugger is active. Stop it in {TerminalTab.Header} before running an app.";
        if (!model.Open && sending) return "Starting the isolated browser…";
        if (shell == null) return "Run saved HTML with JavaScript in an isolated copy. No external network.";
        if (!model.Available) return "This host has no browser adapter. Static previews are available in Files.";

        return SnapshotStatus(model, shell);
    }

    private string SnapshotStatus(LiveAppViewModel model, CodeShell snapshot)
    {
        var stamp = $"Snapshot {snapshot.Revision[..Math.Min(10, snapshot.Revision.Length)]}";
        if (model.Open)
        {
            if (StartingApp) return $"{stamp} · Starting the isolated browser…";
            if (!model.Running) return $"{stamp} · {snapshot.Debug?.State}. Use {TerminalTab.Header} for debugger controls.";
            return model.Input
                ? $"{stamp} · Click or scroll the page. Use test data only."
                : $"{stamp} · This host supports clicking and capture only.";
        }

        if (snapshot.Debug is { Runtime: "browser", State: "error" })
            return $"App launch failed. Check the entry file and {TerminalTab.Header} output.";
        return $"{stamp} · Reuses this shell copy. End it in {TerminalTab.Header} to load newer edits.";
    }

    private void RenderAppFrame(string? jpeg) =>
        Observe(RenderAppFrameAsync(jpeg), "Couldn’t display the live app preview.");

    private async Task RenderAppFrameAsync(string? jpeg)
    {
        if (jpeg == appCapture)
        {
            if (renderedCapture == jpeg) appCapture = renderedCapture = jpeg;
            return;
        }
        appCapture = jpeg;
        if (string.IsNullOrEmpty(jpeg))
        {
            renderedCapture = null;
            AppFrame.Source = null;
            return;
        }

        try
        {
            var image = await CaptureImage.DecodeAsync(jpeg, Browser.Viewport.Width);
            if (closed || jpeg != appCapture) return;
            AppFrame.Source = image;
            renderedCapture = jpeg;
        }
        catch (Exception error) when (CaptureImage.IsInvalid(error))
        {
            if (closed || jpeg != appCapture) return;
            AppFrame.Source = null;
            renderedCapture = null;
            Warn("Couldn’t load the browser image. Capture another frame.");
        }
    }

    private void ToggleAppRefresh(object sender, RoutedEventArgs args) => UpdateTerminal();

    private async void RefreshApp(object sender, RoutedEventArgs args) =>
        await ConsoleOperationAsync(DebugOperation, debug: new("capture"));

    private async void StopBrowser(object sender, RoutedEventArgs args)
    {
        if (!Browser.Open) return;
        if (shell is not { DebugOnly: true } copy)
        {
            await ConsoleOperationAsync(DebugOperation, debug: new("stop"));
            return;
        }

        // A dedicated debugger copy has no user shell to preserve. Release it so a new run
        // sees the latest edits and Terminal can immediately open a command session.
        var session = detail;
        if (copy.Debug is not { } debug) return;
        var path = debug.Path;
        await ConsoleOperationAsync("close");
        if (shell != null || session != detail || !AppReady || View.SelectedItem != AppTab) return;
        AppEntry.Text = path;
        await DiscoverAppEntriesAsync();
    }

    private async void NavigateApp(object sender, RoutedEventArgs args)
    {
        if (AppReady && AppVisible && Browser.Input && sender is Button { Tag: string operation })
            await ConsoleOperationAsync(DebugOperation, debug: new("browserInput") { Operation = operation });
    }

    private CodeDebugRequest? AppPoint(double x, double y) =>
        AppReady && AppVisible && !resizingApp && !viewportTimer.IsEnabled && Browser.Running &&
            renderedCapture == shell?.Debug?.Screenshot && AppFrame.Source is BitmapImage image
            ? LiveAppViewModel.Click(x, y, AppFrame.ActualWidth, AppFrame.ActualHeight,
                image.PixelWidth, image.PixelHeight, Browser.Viewport)
            : null;

    private async void TapApp(object sender, TappedRoutedEventArgs args)
    {
        var point = args.GetPosition(AppFrame);
        if (AppPoint(point.X, point.Y) is not { } request) return;
        args.Handled = true;
        await ConsoleOperationAsync(DebugOperation, debug: request);
    }

    private async void ScrollApp(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(AppFrame);
        var target = AppPoint(point.Position.X, point.Position.Y);
        if (Browser.Scroll(target, point.Properties.MouseWheelDelta, point.Properties.IsHorizontalMouseWheel) is not { } request)
            return;

        args.Handled = true;
        await ConsoleOperationAsync(DebugOperation, debug: request);
    }

    private void AppTextChanged(object sender, TextChangedEventArgs args)
    {
        if (SendAppText != null)
            SendAppText.IsEnabled = AppReady && Browser.Input && CodeDebugRequest.ValidBrowserText(AppText.Text);
    }

    private async void AppTextKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        if (AppText.Text.Length == 0) await SendAppKeyAsync("Enter");
        else await TypeInAppAsync();
    }

    private async void TypeInApp(object sender, RoutedEventArgs args) => await TypeInAppAsync();

    private async Task TypeInAppAsync()
    {
        var text = AppText.Text;
        if (!AppReady || !AppVisible || !Browser.Input || !CodeDebugRequest.ValidBrowserText(text)) return;
        await ConsoleOperationAsync(DebugOperation, debug: new("browserInput") { Operation = "text", Text = text });
    }

    private async Task SendAppKeyAsync(string key)
    {
        if (AppReady && AppVisible && Browser.Input && CodeDebugRequest.ValidBrowserKey(key))
            await ConsoleOperationAsync(DebugOperation, debug: new("browserInput") { Operation = "key", Key = key });
    }
}
