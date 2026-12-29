using GaiaCode.Models;
using GaiaCode.Services;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class SharedBrowser : UserControl
{
    private const string ComputerKind = "computer";
    private const string ChromeKind = "chrome";
    private const string PrivateKind = "private";
    private const string WorkspaceKind = "workspace";

    private readonly DispatcherTimer reader = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly DispatcherTimer resize = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private CodeConnection? peer;
    private string? taskId;
    private bool binding;
    private bool confirmingHandoff;
    private string? sessionId;
    private long? currentVersion;
    private string? address;
    private string? tabId;
    private string? imageData;
    private long generation;
    private BrowserViewport? attemptedSize;

    internal SharedBrowserViewModel? Model { get; private set; }

    internal event Action<CodeBrowserActivity?>? ActivityChanged;

    public SharedBrowser()
    {
        InitializeComponent();
        InitializeChromeSetup();
        reader.Tick += ReadFrame;
        resize.Tick += ResizeFrame;
        InitializeKeys();
    }

    internal void Connect(CodeConnection connection, CodeSession task)
    {
        if (connection == peer && task.Id == taskId && Model != null)
        {
            Model.UpdateTask(task);
            return;
        }

        Disconnect();
        peer = connection;
        taskId = task.Id;
        Model = new(new BrowserLink(connection, task.Id));
        Model.UpdateTask(task);
        Model.Changed += Render;
        _ = Model.RefreshAsync();
    }

    internal void Disconnect()
    {
        if (Model == null) return;

        reader.Stop();
        resize.Stop();
        Progress.IsIndeterminate = false;
        Model.Dispose();
        Model = null;
        peer = null;
        taskId = null;
        sessionId = null;
        currentVersion = null;
        ChromeHelp.IsExpanded = false;
        SetChromeStatus("");
        Targets.ItemsSource = Origins.ItemsSource = Tabs.ItemsSource = null;
        Heading.Text = ControlState.Text = ActivityText.Text = Hint.Text = Notice.Text = StartAddress.Text = "";
        ClearPage();
    }

    internal void Close()
    {
        Disconnect();
        reader.Tick -= ReadFrame;
        resize.Tick -= ResizeFrame;
        ActivityChanged = null;
    }

    private void ClearPage()
    {
        DismissPageActions();
        Activity.Flyout.Hide();
        ActivityText.Text = "";
        Tabs.ItemsSource = null;
        ToolTipService.SetToolTip(Tabs, null);
        ClearFrame();
        address = tabId = null;
        Typing.Text = Address.Text = "";
        attemptedSize = null;
    }

    private void ClearFrame()
    {
        generation++;
        imageData = null;
        PageImage.Source = null;
        PageImage.IsHitTestVisible = false;
    }

    private void DismissPageActions()
    {
        confirmingHandoff = false;
        Delegate.Flyout.Hide();
        HandoffTabs.Text = "";
        HandoffTabs.Visibility = Visibility.Collapsed;
        KeyButton.Flyout.Hide();
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void Render()
    {
        if (Model is not { } model) return;

        var page = model.Session;
        if (page?.Id != sessionId)
        {
            sessionId = page?.Id;
            ClearPage();
            ChromeHelp.IsExpanded = false;
            SetChromeStatus("");
        }

        binding = true;
        try
        {
            Setup.Visibility = Show(page == null);
            Viewing.Visibility = Show(page != null);
            Notice.Text = model.Notice;
            NoticeBar.Visibility = Show(model.Notice.Length > 0);
            CheckState.Visibility = Show(model.NeedsRefresh);
            CheckState.IsEnabled = !model.Busy;
            RefreshButton.IsEnabled = !model.Busy;
            RefreshButton.Visibility = Show(page == null && !model.NeedsRefresh);
            Progress.IsIndeterminate = model.Busy;
            Progress.Opacity = model.Busy ? 1 : 0;
            TitleBlock.Visibility = Show(page != null || model.Busy);
            Heading.Text = page?.Label ?? "Browser";
            Activity.Visibility = Show(page?.Events.Length > 0);
            StopButton.Visibility = PauseButton.Visibility = Show(page != null);
            if (page == null)
                RenderSetup(model);
            else
                RenderPage(model, page);
        }
        finally
        {
            binding = false;
        }

        UpdateReader(page != null && !model.Paused && !model.NeedsRefresh);

        if (!model.Busy && !model.NeedsRefresh)
        {
            var fallback = page?.Kind == ComputerKind ? "Open desktop" : "Open browser";
            ActivityChanged?.Invoke(page == null ? null : new(page.Label, page.Controller,
                page.Events.LastOrDefault()?.Title ?? fallback, page.Events.Length));
        }
    }

    private void UpdateReader(bool active)
    {
        if (!active)
            reader.Stop();
        else if (!reader.IsEnabled)
            reader.Start();
    }

    private void RenderSetup(SharedBrowserViewModel model)
    {
        ControlState.Text = model.Busy ? "Connecting…" : "Choose a destination";
        if (Targets.ItemsSource != model.Targets)
        {
            var prior = Targets.SelectedItem as CodeBrowserTarget;
            var previous = StartAddress.Text;
            Targets.ItemsSource = model.Targets;
            // Never silently switch a disappeared desktop to a workspace launch.
            Targets.SelectedItem = prior == null ? model.Targets.FirstOrDefault() :
                model.Targets.FirstOrDefault(item => item.Id == prior.Id && item.Kind == prior.Kind);
            PopulateTarget();
            if (prior != null && Targets.SelectedItem is CodeBrowserTarget target && target.AllowsAddress(previous))
                StartAddress.Text = previous;
        }

        Targets.IsEnabled = Origins.IsEnabled = StartAddress.IsEnabled = !model.Busy && !model.NeedsRefresh;
        Targets.Visibility = Show(model.Targets.Length > 0);
        UpdateSetupHeading(ChromeHelp.IsExpanded);
        FindChrome.IsEnabled = !model.Busy;
        UpdateAddresses();
    }

    private void PopulateTarget()
    {
        var target = Targets.SelectedItem as CodeBrowserTarget;
        var approved = target?.Origins ?? [];
        OpenButton.Visibility = Show(target != null);
        UpdateSetupHeading(ChromeHelp.IsExpanded);
        UpdateSessionLabels(target?.Kind == ComputerKind);
        SetupTitle.Text = target?.Kind switch
        {
            ComputerKind => "Use a private desktop",
            ChromeKind => "Shared Chrome tabs",
            _ => "Open a browser"
        };
        SetupIntro.Text = target?.Kind == ComputerKind ?
            "You’ll take control from the active run. Only you can interact with this desktop." :
            "You control the page until you choose to share it.";
        OpenButton.Content = target?.Kind switch
        {
            ComputerKind => "Take desktop control",
            ChromeKind => "Connect to Chrome",
            _ => "Open browser"
        };
        Origins.Visibility = Show(target?.Kind == PrivateKind && approved.Length > 1);
        Origins.ItemsSource = approved;
        Origins.SelectedIndex = approved.Length > 0 ? 0 : -1;
        StartAddress.Visibility = Show(target?.Kind is WorkspaceKind or PrivateKind);
        StartAddress.Header = target?.Kind == PrivateKind ? "Approved address" : "Saved file";
        StartAddress.Text = target?.Kind == WorkspaceKind ? "index.html" : approved.FirstOrDefault() ?? "";
        var description = target?.Kind switch
        {
            WorkspaceKind => "Enter the path to a saved HTML or script entry.",
            PrivateKind => "Only approved sites are available. Check the address before sharing.",
            ChromeKind => "Check for private content. Tabs stay shared in the background until you choose Stop.",
            ComputerKind => "This shares a connected screen. Close any private windows before opening.",
            _ => "No destinations available. Share tabs in Chrome or check with your server administrator."
        };
        Hint.Text = target switch
        {
            { Hint.Length: > 0, Kind: ChromeKind or ComputerKind } => target.Hint + "\n" + description,
            { Hint.Length: > 0 } => target.Hint,
            _ => description
        };
        UpdateAddresses();
    }

    private void UpdateSessionLabels(bool desktop)
    {
        var title = desktop ? "Desktop activity" : "Browser activity";
        if (this.ActivityTitle.Text == title) return;

        this.ActivityTitle.Text = title;
        AutomationProperties.SetName(this.Activity, title);
        ToolTipService.SetToolTip(this.Activity, title);
        AutomationProperties.SetName(this.PageImage, desktop ? "Desktop view" : "Browser view");
        AutomationProperties.SetName(this.Typing, desktop ? "Text to send to desktop" : "Text to send to page");
        var refresh = desktop ? "Refresh desktop session" : "Refresh browser session";
        AutomationProperties.SetName(this.RefreshButton, refresh);
        ToolTipService.SetToolTip(this.RefreshButton, refresh);
        ToolTipService.SetToolTip(this.CheckState, desktop
            ? "Check the desktop state without repeating the last action"
            : "Check the browser state without repeating the last action");
    }

    private void RenderPage(SharedBrowserViewModel model, CodeBrowserSession page)
    {
        RenderControlState(model, page);
        RenderTabs(model, page);
        RenderNavigation(model, page);

        InputBar.Visibility = Show(page.Actions.Contains("text") || page.Actions.Contains("key"));
        Typing.IsEnabled = page.Allows("text") && !model.Paused && !model.NeedsRefresh;
        KeyButton.IsEnabled = model.CanSend("key");
        UpdateTextButton();
        UpdateAddresses();
        RenderImage(page, model);
        ScheduleResize();
    }

    private void RenderControlState(SharedBrowserViewModel model, CodeBrowserSession page)
    {
        UpdateSessionLabels(page.Kind == ComputerKind);
        var owner = page.Controller == "agent" ? "Agent in control" : "You’re in control";
        if (page.Kind == ChromeKind && page.Tabs.Length > 1) owner += $" · {page.Tabs.Length} shared tabs";
        ControlState.Text = model switch
        {
            { Paused: true } => owner + " · Viewing paused",
            { NeedsRefresh: true } => "Refresh required",
            _ => owner
        };
        StopButton.IsEnabled = model.CanSend("close");
        StopButton.Content = page.Kind == ComputerKind ? "Return control" : "Stop";
        var stop = page.Kind switch
        {
            ComputerKind => "Return desktop control to the original run",
            ChromeKind when page.Tabs.Length > 1 => "Stop sharing all approved Chrome tabs",
            ChromeKind => "Stop sharing this Chrome tab",
            _ => "End the browser for this task"
        };
        ToolTipService.SetToolTip(StopButton, stop);
        AutomationProperties.SetName(StopButton, stop);
        PauseButton.IsEnabled = !model.Busy && !model.NeedsRefresh;
        PauseIcon.Glyph = model.Paused ? "\uE768" : "\uE769";
        var action = model.Paused ? "Resume viewing" : "Pause viewing";
        ToolTipService.SetToolTip(PauseButton, action);
        AutomationProperties.SetName(PauseButton, action);
        TakeOver.Visibility = Show(page.Allows("takeover"));
        TakeOver.IsEnabled = model.CanSend("takeover");
        Delegate.Visibility = Show(page.Allows("release"));
        Delegate.IsEnabled = model.CanSend("release");
    }

    private void RenderTabs(SharedBrowserViewModel model, CodeBrowserSession page)
    {
        ScopeHint.Visibility = Show(page.Tabs.Length == 0);
        ScopeHint.Text = page.Kind switch
        {
            WorkspaceKind => "Saved files · Isolated snapshot",
            PrivateKind => "Private session",
            ChromeKind => "Shared Chrome tab",
            _ => "Private desktop"
        };
        Tabs.Visibility = Show(page.Tabs.Length > 0);
        TabBar.Visibility = Show(page.Tabs.Length > 0 || page.Allows("release") || page.Allows("takeover"));
        if (Tabs.ItemsSource is not CodeBrowserTab[] previous || !previous.SequenceEqual(page.Tabs))
        {
            if (page.Kind == ChromeKind) DismissPageActions();
            Tabs.ItemsSource = page.Tabs;
            var selected = page.Tabs.FirstOrDefault(tab => tab.Active);
            Tabs.SelectedItem = selected;
            ToolTipService.SetToolTip(Tabs, selected?.Title);
        }

        Tabs.IsEnabled = model.CanSend("selectTab");
        CloseTab.Visibility = Show(page.Kind != ChromeKind && page.Actions.Contains("closeTab"));
        CloseTab.IsEnabled = model.CanSend("closeTab") && page.Tabs.Length > 1;
        NewTab.Visibility = Show(page.Kind != ChromeKind && page.Actions.Contains("newTab"));
    }

    private void RenderNavigation(SharedBrowserViewModel model, CodeBrowserSession page)
    {
        Back.Visibility = Show(page.Actions.Contains("back"));
        Forward.Visibility = Show(page.Actions.Contains("forward"));
        Reload.Visibility = Show(page.Actions.Contains("reload"));
        Go.Visibility = Show(page.Actions.Contains("navigate"));
        Back.IsEnabled = model.CanSend("back");
        Forward.IsEnabled = model.CanSend("forward");
        Reload.IsEnabled = model.CanSend("reload");
        Address.IsReadOnly = !model.CanSend("navigate") && !model.CanSend("newTab");
        var activeTab = page.Tabs.FirstOrDefault(tab => tab.Active)?.Id;
        var changedPage = address != page.Address || tabId != activeTab;
        if (changedPage || currentVersion != page.Version)
        {
            DismissPageActions();
            if (changedPage) ClearFrame();
            currentVersion = page.Version;
            tabId = activeTab;
            address = page.Address;
            Address.Text = page.Address;
            Typing.Text = "";
        }
    }

    private void ActivityOpening(object _, object __)
    {
        ActivityText.Text = string.Join("\n\n", (Model?.Session?.Events ?? []).Reverse().Select(entry =>
            $"{entry.At.ToLocalTime():t}  ·  {entry.Actor}\n{entry.Title}"));
    }

    private async void ReadFrame(object? sender, object args)
    {
        if (Model is { } model) await model.PollAsync();
    }

    private void RenderImage(CodeBrowserSession page, SharedBrowserViewModel model)
    {
        if (page.Jpeg is not { Length: > 0 } jpeg)
        {
            ClearFrame();
            Placeholder.Visibility = Visibility.Visible;
            PlaceholderText.Text = model switch
            {
                { NeedsRefresh: true } => "Refresh to resume viewing.",
                { Paused: true } when page.Controller == "agent" => "Viewing paused. The agent can still interact with the page.",
                { Paused: true } when page.Kind == ComputerKind => "Viewing paused. You still have desktop control.",
                { Paused: true } when page.Kind == ChromeKind => "Viewing paused. Chrome is still sharing.",
                { Paused: true } => "Viewing paused. The browser is still open.",
                _ => "Waiting for a frame…"
            };
            return;
        }

        if (imageData == jpeg) return;
        imageData = jpeg;
        var stamp = ++generation;
        PageImage.IsHitTestVisible = false;

        async Task LoadFrameAsync()
        {
            var bitmap = await CaptureImage.DecodeAsync(jpeg, Math.Min(4096, page.Width),
                maxEncodedLength: page.Kind == ComputerKind ? 16_777_216 : 4_000_000);
            if (stamp != generation) return;
            PageImage.Source = bitmap;
            PageImage.IsHitTestVisible = true;
            Placeholder.Visibility = Visibility.Collapsed;
        }

        _ = UiOperation.ObserveAsync(LoadFrameAsync(), () =>
        {
            if (stamp != generation) return;
            PageImage.Source = null;
            Placeholder.Visibility = Visibility.Visible;
            PlaceholderText.Text = "This frame could not be displayed. Waiting for the next frame…";
        });
    }
}
