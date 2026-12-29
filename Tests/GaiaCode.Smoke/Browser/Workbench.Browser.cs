#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System.Text.Json;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string PrivateBrowser = "private";
    private const string ChromeBrowser = "chrome";
    private const string ComputerBrowser = "computer";
    private const string HumanController = "human";
    private const string ReleaseControl = "release";
    private const string MainTabTitle = "Calendar";
    private const string AgentController = "agent";
    private const string OpenBrowserButton = "OpenButton";

    private sealed partial class ToolsFixture
    {
        internal bool WithBrowser { get; init; }

        internal bool RejectFirstBrowser { get; set; }

        private CodeBrowserSession? browser;
        private bool waitingForChrome;
        private static readonly CodeBrowserTarget[] destinations =
        [
            new("files", "Workspace", "workspace"),
            new("preview", "Private preview", PrivateBrowser, ["https://preview.example", "https://assets.example"]),
            new("desktop", "Connected Chrome", ChromeBrowser),
            new("screen", "Connected computer", ComputerBrowser)
        ];

        private object BrowserResponse(JsonElement payload)
        {
            var op = payload.GetProperty("op").GetString();
            if (op == "list")
            {
                // The next discovery after Stop sees a desktop still waiting
                // for the user to choose a fresh set of tabs.
                var offers = waitingForChrome ? Array.Empty<CodeBrowserTarget>() : destinations;
                waitingForChrome = false;
                return new CodeBrowserCatalog(offers, browser);
            }

            if (op == "open")
            {
                var target = destinations.Single(x => x.Id == payload.GetProperty("targetId").GetString());
                var address = payload.TryGetProperty("address", out var url) ? url.GetString() : null;
                Ensure(target.AllowsAddress(address));
                browser = new("browser1", 1, target.Id, target.Kind, target.Label, HumanController, address ?? "",
                    payload.GetProperty("width").GetInt32(), payload.GetProperty("height").GetInt32(),
                    ["close", "takeover", ReleaseControl, ClickAction, "text", "key", "scroll", "newTab", "closeTab",
                        "navigate", "resize", "back", "forward", "reload", "selectTab"],
                    [new("main", MainTabTitle, true)], [new("1", "Opened Calendar", DateTimeOffset.UtcNow, "You")],
                    target.Kind != ComputerBrowser, BrowserJpeg);

                if (target.Kind == ChromeBrowser)
                    browser = browser with
                    {
                        Address = "https://preview.example",
                        Actions = ["close", "takeover", ReleaseControl, ClickAction, "text", "key", "scroll", "selectTab"],
                        Tabs = [new("main", MainTabTitle, true), new("next", "Meetings", false)]
                    };

                return browser;
            }

            if (browser == null) throw new InvalidOperationException();
            Ensure(browser.Version == payload.GetProperty("version").GetInt64());
            Ensure(browser.Id == payload.GetProperty("id").GetString() && browser.Allows(op!));
            switch (op)
            {
                case "close":
                    waitingForChrome = browser.Kind == ChromeBrowser;
                    browser = null;
                    return new { closed = true };
                case "resize":
                    browser = browser with
                    {
                        Width = payload.GetProperty("width").GetInt32(),
                        Height = payload.GetProperty("height").GetInt32()
                    };
                    break;
                case "takeover" or ReleaseControl:
                    browser = browser with
                    {
                        Version = browser.Version + 1,
                        Controller = op == ReleaseControl ? AgentController : HumanController
                    };
                    break;
                case "newTab":
                    browser = browser with
                    {
                        Tabs = [new("main", MainTabTitle, false), new("next", "Meetings", true)],
                        Address = payload.GetProperty("address").GetString()!
                    };
                    break;
                case "selectTab":
                    browser = browser with
                    {
                        Tabs = browser.Tabs.Select(tab =>
                            tab with { Active = tab.Id == payload.GetProperty("tabId").GetString() }).ToArray()
                    };
                    break;
                case "closeTab":
                    browser = browser with { Tabs = [new("main", MainTabTitle, true)] };
                    break;
                case "navigate":
                    browser = browser with { Address = payload.GetProperty("address").GetString()! };
                    break;
                case "text":
                    Ensure(payload.GetProperty("text").GetString() == "Schedule");
                    break;
                case "read": return browser;
            }

            return browser = browser with
            {
                Events = [.. browser.Events, new(Guid.NewGuid().ToString(), op!, DateTimeOffset.UtcNow, "You")]
            };
        }
    }

    private T BrowserField<T>(string name) where T : FrameworkElement => (T)BrowserView.FindName(name);

    private async Task UseBrowserButtonAsync(string name, Func<bool> ready)
    {
        var button = BrowserField<Button>(name);
        await AwaitVoiceAsync(() => button.IsEnabled && button.IsLoaded, name + " available");
        InvokeButton(button);
        await AwaitVoiceAsync(() => BrowserView.Model is { Busy: false } && ready(), name, 20);
        if (BrowserView.Model!.NeedsRefresh) throw new InvalidOperationException(name + " rejected");
    }

    private async Task ShowHandoffWarningAsync(string name = "browser-confirm")
    {
        var trigger = BrowserField<Button>("Delegate");
        var panel = (StackPanel)((Flyout)trigger.Flyout).Content;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!panel.IsLoaded) InvokeButton(trigger);
            try
            {
                await AwaitVoiceAsync(() => panel.IsLoaded && panel.ActualWidth > 0, "Handoff warning", 2);
                await RenderProofAsync(name, panel, true);
                if (panel.IsLoaded) return;
            }
            catch (Exception error) when (!panel.IsLoaded && error is ArgumentException or TimeoutException)
            {
                // A competing foreground window can dismiss the popup before capture.
                // Only reopen the warning. Never replay the confirmation.
            }
        }

        throw new InvalidOperationException("Handoff warning did not stay open.");
    }

    private async Task ExerciseBrowserAsync(string file, bool fixture)
    {
        View.SelectedItem = BrowserTab;
        ReopenTools(ResumeTools, new RoutedEventArgs());
        await AwaitVoiceAsync(() => BrowserView.Model is { Busy: false, Targets.Length: > 0 }, "Destinations", 20);
        var model = BrowserView.Model!;
        var picker = BrowserField<ComboBox>("Targets");
        var source = BrowserField<TextBox>("StartAddress");
        var typing = BrowserField<TextBox>("Typing");
        var image = BrowserField<Image>("PageImage");
        Ensure(model.Session == null);
        var site = Environment.GetEnvironmentVariable("GAIA_SMOKE_BROWSER_SITE") == "1";
        var connected = Environment.GetEnvironmentVariable("GAIA_SMOKE_BROWSER_CONNECTED");
        picker.SelectedItem = string.IsNullOrWhiteSpace(connected)
            ? model.Targets.First(item => item.Kind == (site ? PrivateBrowser : "workspace"))
            : model.Targets.Single(item => item.Id == connected && item.Kind is ChromeBrowser or ComputerBrowser);
        if (source.Visibility == Visibility.Visible) source.Text = file;
        await CaptureAsync("browser-start", ElementTheme.Dark);
        var offset = picker.TransformToVisual(BrowserView).TransformPoint(new(0, 0)).X;
        Ensure(offset >= 0 && offset + picker.ActualWidth <= BrowserView.ActualWidth + 1);
        if (fixture) await VerifyBrowserAvailabilityAsync(model, picker, source, file);
        await StartSmokeBrowserAsync(model, image, connected);
        if (fixture)
            await VerifyFixtureBrowserTabsAsync(model, typing);
        else if (site)
            await VerifySiteBrowserAsync(model, file);
        else if (connected == null)
            await VerifyBrowserInputAsync(model, typing);

        await VerifyBrowserHandoffAsync(model, fixture, connected, site);
        await VerifyBrowserVisibilityAsync(model, image, fixture);
        if (!fixture) return;

        foreach (var kind in new[] { PrivateBrowser, ChromeBrowser, ComputerBrowser })
            await VerifyBrowserDestinationAsync(kind, picker, source, image);
    }

    private async Task VerifyBrowserAvailabilityAsync(SharedBrowserViewModel model, ComboBox picker, TextBox source, string file)
    {
        var ready = detail!;
        var open = BrowserField<Button>(OpenBrowserButton);
        var hint = BrowserField<TextBlock>("StartHint");
        Accept(ready with { State = "running", Message = "Checking changes" });
        Ensure(!open.IsEnabled && hint.Visibility == Visibility.Visible && hint.Text.Contains("snapshot"));
        await CaptureAsync("browser-waiting", ElementTheme.Light);
        picker.SelectedItem = model.Targets.Single(item => item.Kind == PrivateBrowser);
        Ensure(open.IsEnabled && hint.Visibility == Visibility.Collapsed);
        picker.SelectedItem = model.Targets.Single(item => item.Kind == "workspace");
        source.Text = file;
        Accept(ready with { Review = null });
        Ensure(!open.IsEnabled && hint.Visibility == Visibility.Visible);
        Accept(ready);
        Ensure(open.IsEnabled && hint.Visibility == Visibility.Collapsed);
        InvokeButton(BrowserField<Button>(OpenBrowserButton));
        await AwaitVoiceAsync(() => model is { NeedsRefresh: true, Busy: false }, "Service unavailable");
        Ensure(!BrowserField<Button>(OpenBrowserButton).IsEnabled);
        await CaptureAsync("browser-recovery", ElementTheme.Light);
        await UseBrowserButtonAsync("CheckState", () => !model.NeedsRefresh);
        Ensure(model.Session == null && source.Text == file);
    }

    private async Task StartSmokeBrowserAsync(SharedBrowserViewModel model, Image image, string? connected)
    {
        await UseBrowserButtonAsync(OpenBrowserButton, () => model.Session != null);
        await AwaitVoiceAsync(() => image.Source != null && !model.Busy, "Page image", 15);
        await CaptureAsync("browser-live", ElementTheme.Dark);
        Ensure(BrowserCard.Visibility == Visibility.Visible);
        if (connected == null) Ensure(model.CanSend(ClickAction));
        if (connected == "chrome-pilot")
        {
            // The synthetic Field notes page has one centered, 720px-wide form.
            var tabSession = model.Session!;
            Ensure(tabSession.Address == "http://127.0.0.1:29845" && tabSession.Width >= 720);
            var x = tabSession.Width / 2 + 245;
            var y = tabSession.Width >= 830 ? 302 : 295;
            Ensure(await model.SendAsync(new(ClickAction, X: x, Y: y)));
            await CaptureAsync("browser-complete", ElementTheme.Dark);
        }
    }

    private async Task VerifyFixtureBrowserTabsAsync(SharedBrowserViewModel model, TextBox typing)
    {
        var ready = detail!;
        Accept(ready with { State = "running", Review = null });
        Ensure(BrowserView.Model == model && model.CanSend(ClickAction) && model.Session != null);
        typing.Text = "Schedule";
        await UseBrowserButtonAsync("TypeButton", () => typing.Text.Length == 0);
        BrowserField<TextBox>("Address").Text = "meetings.html";
        typing.Text = "Do not send to the new tab";
        await UseBrowserButtonAsync("NewTab", () => model.Session?.Tabs.Length == 2);
        Ensure(typing.Text.Length == 0);
        Accept(ready);
        await CloseSecondaryTabAsync(model);
    }

    private async Task CloseSecondaryTabAsync(SharedBrowserViewModel model)
    {
        BrowserField<ComboBox>("Tabs").SelectedIndex = 0;
        await AwaitVoiceAsync(() => model.Session!.Tabs[0].Active && !model.Busy, "Main tab");
        await UseBrowserButtonAsync("CloseTab", () => model.Session?.Tabs.Length == 1);
    }

    private async Task VerifySiteBrowserAsync(SharedBrowserViewModel model, string file)
    {
        BrowserField<TextBox>("Address").Text = file + "#reference";
        foreach (var command in new[] { "Go", "Back", "Forward", "Reload" })
        {
            var current = model.Session!.Events[^1].Id;
            await UseBrowserButtonAsync(command, () => model.Session?.Events[^1].Id != current);
        }
        Ensure(BrowserField<TextBox>("Address").Text == file);
        Ensure(await model.SendAsync(new(ClickAction, X: 10, Y: 10)));
        Ensure(await model.SendAsync(new("scroll", X: 40, Y: 50, DeltaX: 0, DeltaY: 240)));
        await CaptureAsync("browser-scroll", ElementTheme.Dark);
        await UseBrowserButtonAsync("NewTab", () => model.Session?.Tabs.Length == 2);
        await CaptureAsync("browser-private-tabs", ElementTheme.Dark);
        await CloseSecondaryTabAsync(model);
    }

    private async Task VerifyBrowserInputAsync(SharedBrowserViewModel model, TextBox typing)
    {
        await AwaitVoiceAsync(() => model.CanSend("key"), "Ready to focus");
        Ensure(await model.SendAsync(new("key", Key: "Tab")));
        await Task.Delay(350);
        typing.Text = "Bring a spare notebook";
        await Task.Delay(700);
        await UseBrowserButtonAsync("TypeButton", () => typing.Text.Length == 0);
        await CaptureAsync("browser-input", ElementTheme.Dark);
        Ensure(await model.SendAsync(new("key", Key: "Enter")));
        await CaptureAsync("browser-added", ElementTheme.Dark);
    }

    private async Task VerifyBrowserHandoffAsync(SharedBrowserViewModel model, bool fixture, string? connected, bool site)
    {
        if (!fixture && connected == null) Ensure(model.CanSend(ReleaseControl));
        if (model.CanSend(ReleaseControl))
        {
            await ShowHandoffWarningAsync();
            await UseBrowserButtonAsync("ConfirmDelegate", () => model.Session?.Controller == AgentController);
            Ensure(!model.CanSend(ClickAction) && !model.CanSend("text"));
            await CaptureAsync("browser-agent", ElementTheme.Dark);
            if (!fixture && connected == null && Environment.GetEnvironmentVariable("GAIA_SMOKE_BROWSER_LEAD") == "1")
            {
                await VerifyBrowserLeadAsync(site);
                await AwaitVoiceAsync(() => model.Session?.Controller == HumanController, "Return after agent finishes");
            }
            else
                await UseBrowserButtonAsync("TakeOver", () => model.Session?.Controller == HumanController);
        }
    }

    private async Task VerifyBrowserVisibilityAsync(SharedBrowserViewModel model, Image image, bool fixture)
    {
        await UseBrowserButtonAsync("PauseButton", () => model.Paused);
        Ensure(image.Source == null && !model.CanSend(ClickAction));
        await CaptureAsync("browser-pause", ElementTheme.Light);
        await UseBrowserButtonAsync("PauseButton", () => !model.Paused);
        await AwaitVoiceAsync(() => image.Source != null, "Resume browser");
        View.SelectedItem = View.Items[0];
        Ensure(BrowserView.Model == null && image.Source == null);
        InvokeButton(BrowserCard);
        await AwaitVoiceAsync(() => BrowserView.Model is { Busy: false, Session: not null } &&
            image.Source != null, "Resume from activity card", 15);
        if (fixture)
        {
            AppWindow.Hide();
            await AwaitVoiceAsync(() => BrowserView.Model == null && image.Source == null, "Cancel hidden browser");
            AppWindow.Show(false);
            await AwaitVoiceAsync(() => BrowserView.Model is { Busy: false, Session: not null } &&
                image.Source != null, "Resume visible window");
        }

        var original = BrowserView.Model!.Session!.Width;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(480, 760));
        if (BrowserView.Model.CanSend("resize"))
            await AwaitVoiceAsync(() => BrowserView.Model?.Session?.Width < original, "Compact viewport");
        await CaptureAsync("browser-compact", ElementTheme.Light);
        await UseBrowserButtonAsync("StopButton", () => BrowserView.Model?.Session == null);
        Ensure(image.Source == null && BrowserCard.Visibility == Visibility.Collapsed);
    }

    private async Task VerifyBrowserDestinationAsync(string kind, ComboBox picker, TextBox source, Image image)
    {
        picker.SelectedItem = BrowserView.Model!.Targets.Single(item => item.Kind == kind);
        if (kind == PrivateBrowser)
        {
            source.Text = "https://other.example";
            await AwaitVoiceAsync(() => !BrowserField<Button>(OpenBrowserButton).IsEnabled, "Invalid destination");
            BrowserField<ComboBox>("Origins").SelectedIndex = 1;
            await CaptureAsync("browser-private", ElementTheme.Light);
        }
        else
        {
            Ensure(source.Visibility == Visibility.Collapsed);
            if (kind == ChromeBrowser)
                Ensure(BrowserField<TextBlock>("Hint").Text.Contains("background"));
            await CaptureAsync("browser-" + kind, ElementTheme.Dark);
        }

        await UseBrowserButtonAsync(OpenBrowserButton, () => BrowserView.Model?.Session?.Kind == kind);
        var activity = kind == ComputerBrowser ? "Desktop activity" : "Browser activity";
        Ensure(AutomationProperties.GetName(BrowserField<Button>("Activity")) == activity);
        Ensure(AutomationProperties.GetName(image) == (kind == ComputerBrowser ? "Desktop view" : "Browser view"));
        if (kind == ChromeBrowser) await VerifyChromeGroupAsync();
        if (kind == ComputerBrowser)
        {
            Ensure(BrowserField<Button>("Delegate").Visibility == Visibility.Collapsed);
            Ensure(BrowserField<Button>("StopButton").Content as string == "Return control");
        }

        await UseBrowserButtonAsync("StopButton", () => BrowserView.Model?.Session == null);
        if (kind == ChromeBrowser)
        {
            Ensure(!BrowserView.Model.Targets.Any(item => item.Kind == ChromeBrowser));
            Ensure(BrowserView.Model.Notice.Contains("refresh"));
            await VerifyChromeSetupAsync();
        }
    }

    private async Task VerifyChromeSetupAsync()
    {
        var help = BrowserField<Expander>("ChromeHelp");
        var refresh = BrowserField<Button>("FindChrome");
        var copy = BrowserField<CopyTextButton>("CopyExtensions");
        var picker = BrowserField<ComboBox>("Targets");
        // WinUI gives keyboard focus to the expander's header toggle.
        Ensure(picker.SelectedItem == null && BrowserField<Button>(OpenBrowserButton).Visibility == Visibility.Collapsed);
        Ensure(Descendants<ToggleButton>(help).Any(toggle => toggle.IsTabStop));
        Ensure(refresh.IsTabStop && copy.IsTabStop);
        help.IsExpanded = true;
        await AwaitVoiceAsync(() => refresh.IsLoaded && refresh.ActualWidth > 0, "Chrome setup");
        await CaptureAsync("browser-chrome-setup", ElementTheme.Dark);
        var setup = BrowserField<ScrollViewer>("Setup");
        var bottom = refresh.TransformToVisual(setup).TransformPoint(new(0, refresh.ActualHeight));
        Ensure(bottom.Y > 0 && bottom.Y <= setup.ViewportHeight + 1);
        var store = BrowserField<HyperlinkButton>("ChromeStore");
        var listingUrl = store.NavigateUri?.AbsoluteUri;
        Ensure((store.Visibility == Visibility.Visible) == (listingUrl != null));
        Ensure((BrowserField<TextBlock>("ExtensionsAddress").Visibility == Visibility.Visible) == (listingUrl == null));
        Ensure(listingUrl == null || listingUrl.StartsWith("https://chromewebstore.google.com/detail/", StringComparison.Ordinal));
        Ensure(AutomationProperties.GetName(copy) == (listingUrl == null ? "Copy Chrome extensions address" : "Copy Chrome Web Store link"));
        Ensure(BrowserField<TextBlock>("ChromeExample").Text.StartsWith("@chrome youtube.com ", StringComparison.Ordinal));

        // Copy to an in-memory fixture so the desktop clipboard stays untouched.
        var original = copy.Copy;
        var copied = new TaskCompletionSource<DataPackage>(TaskCreationOptions.RunContinuationsAsynchronously);
        copy.Copy = (data, options) =>
        {
            Ensure(!options.IsAllowedInHistory && !options.IsRoamable);
            copied.SetResult(data);
            return true;
        };
        try
        {
            InvokeButton(copy);
            var data = await copied.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Ensure(await data.GetView().GetTextAsync() == (listingUrl ?? "chrome://extensions"));
        }
        finally
        {
            copy.Copy = original;
        }

        var status = BrowserField<TextBlock>("ChromeStatus");
        await UseBrowserButtonAsync("FindChrome", () => status.Visibility == Visibility.Visible);
        Ensure(help.IsExpanded && status.Text.Contains("No Chrome tabs found"));
        Ensure(picker.Visibility == Visibility.Collapsed && BrowserView.Model!.Session == null);
        await CaptureAsync("browser-chrome-waiting", ElementTheme.Light);
        await UseBrowserButtonAsync("FindChrome", () => !help.IsExpanded);
        Ensure(BrowserView.Model!.Session == null && picker.SelectedItem is CodeBrowserTarget { Kind: ChromeBrowser });
        await CaptureAsync("browser-chrome-discovered", ElementTheme.Light);
    }

    private async Task VerifyChromeGroupAsync()
    {
        var tabs = BrowserField<ComboBox>("Tabs");
        var typing = BrowserField<TextBox>("Typing");
        Ensure(tabs.IsEnabled && tabs.Items.Count == 2);
        Ensure(BrowserField<Button>("NewTab").Visibility == Visibility.Collapsed);
        Ensure(BrowserField<Button>("CloseTab").Visibility == Visibility.Collapsed);
        typing.Text = "For the first tab only";
        tabs.SelectedIndex = 1;
        await AwaitVoiceAsync(() => BrowserView.Model?.Session?.Tabs[1].Active == true &&
            !BrowserView.Model.Busy, "Switch shared Chrome tabs");
        Ensure(typing.Text.Length == 0 && BrowserField<TextBlock>("ControlState").Text.Contains("2 shared tabs"));
        await CaptureAsync("browser-chrome-group", ElementTheme.Light);
        await ShowHandoffWarningAsync("browser-chrome-confirm");
        var scope = BrowserField<TextBlock>("HandoffScope").Text;
        Ensure(scope.Contains("2 approved Chrome tabs") && scope.Contains("background"));
        var approvals = BrowserField<TextBlock>("HandoffTabs");
        Ensure(approvals.Visibility == Visibility.Visible && approvals.Text.Contains(MainTabTitle) &&
            approvals.Text.Contains("Meetings"));
        await UseBrowserButtonAsync("ConfirmDelegate", () => BrowserView.Model?.Session?.Controller == AgentController);
        Ensure(!tabs.IsEnabled);
        await UseBrowserButtonAsync("TakeOver", () => BrowserView.Model?.Session?.Controller == HumanController);
        Ensure(tabs.IsEnabled);
    }

    internal async Task VerifySharedBrowserAsync()
    {
        using var fixture = new ToolsFixture
        {
            WithBrowser = true,
            RejectFirstBrowser = true,
            BrowserJpeg = Convert.ToBase64String(await SampleJpegAsync(69))
        };
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1350, 850));
        AppWindow.Show(false);
        Activated -= OnWindowActivated;
        var pipe = Environment.GetEnvironmentVariable("GAIA_SMOKE_PIPE");
        try
        {
            if (pipe == null)
                await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
            else
            {
                var endpoint = new Uri(Environment.GetEnvironmentVariable("GAIA_SMOKE_ENDPOINT")!);
                var task = Environment.GetEnvironmentVariable("GAIA_SMOKE_BROWSER_TASK")!;
                Ensure(endpoint.IsLoopback && Guid.TryParse(task, out _));
                await ConnectAgentFixtureAsync(endpoint, await ReadFixturePairAsync(pipe));
                ResetWorkspace();
                Render();
                await GuardedAsync(() => OpenAsync(task));
                Ensure(detail?.Id == task);
            }

            timer.Stop();
            Ensure(BrowserAvailable && BrowserTab.Visibility == Visibility.Visible);
            Frame.UpdateLayout();
            await Task.Delay(300);
            using var stop = new CancellationTokenSource();
            var recording = RecordBrowserAsync(stop.Token);
            try
            {
                await ExerciseBrowserAsync(Environment.GetEnvironmentVariable("GAIA_SMOKE_BROWSER_FILE") ?? "index.html", pipe == null);
            }
            finally
            {
                await stop.CancelAsync();
                await recording;
            }
        }
        finally
        {
            await DisconnectAsync();
        }
    }

    private async Task VerifyBrowserLeadAsync(bool site)
    {
        var id = detail!.Id;
        Prompt.Text = site
            ? "Use code_browser read on the shared browser. Report the heading. Do not edit the project."
            : "Use code_browser read on the shared browser. Click Complete once, then report the new status. Do not edit the project.";
        await Task.Delay(1000);
        InvokeButton(Send);
        await AwaitVoiceAsync(() => !busy && detail?.InProgress == true, "Start browser task", 20);
        for (int n = 0; n < 48 && detail.InProgress; n++)
        {
            await Task.Delay(900);
            Accept(await connection!.Sessions.GetAsync(id));
            if (detail.Approval != null || detail.Question != null) break;
        }

        await CaptureAsync("browser-result", ElementTheme.Dark);
        Ensure(detail.State == "review");
        if (!site)
            await AwaitVoiceAsync(() => BrowserView.Model?.Session?.Events.Any(item =>
                item.Actor == AgentController && item.Title.Contains("Clicked")) == true, "Agent click");
    }
}
#endif
