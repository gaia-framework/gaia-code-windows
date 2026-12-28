using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class SharedBrowser : UserControl
{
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
        Activity.Flyout.Hide();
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
        generation++;
        PageImage.Source = null;
        address = tabId = imageData = null;
        Typing.Text = Address.Text = "";
        attemptedSize = null;
    }

    private void DismissPageActions()
    {
        confirmingHandoff = false;
        Delegate.Flyout.Hide();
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

        if (page == null || model.Paused || model.NeedsRefresh)
            reader.Stop();
        else if (!reader.IsEnabled)
            reader.Start();

        if (!model.Busy && !model.NeedsRefresh)
            ActivityChanged?.Invoke(page == null ? null : new(page.Label, page.Controller,
                page.Events.LastOrDefault()?.Title ?? "Open browser", page.Events.Length));
    }

    private void RenderSetup(SharedBrowserViewModel model)
    {
        ControlState.Text = model.Busy ? "Connecting…" : "Choose a destination";
        var id = (Targets.SelectedItem as CodeBrowserTarget)?.Id;
        if (Targets.ItemsSource != model.Targets)
        {
            var previous = StartAddress.Text;
            Targets.ItemsSource = model.Targets;
            Targets.SelectedItem = model.Targets.FirstOrDefault(item => item.Id == id) ??
                model.Targets.FirstOrDefault();
            PopulateTarget();
            if (!string.IsNullOrEmpty(id) && Targets.SelectedItem is CodeBrowserTarget target &&
                target.Id == id && target.AllowsAddress(previous))
                StartAddress.Text = previous;
        }

        Targets.IsEnabled = Origins.IsEnabled = StartAddress.IsEnabled = !model.Busy && !model.NeedsRefresh;
        UpdateAddresses();
    }

    private void PopulateTarget()
    {
        var target = Targets.SelectedItem as CodeBrowserTarget;
        var approved = target?.Origins ?? [];
        SetupTitle.Text = target?.Kind switch
        {
            "computer" => "Use a private desktop",
            "chrome" => "Connect to Chrome",
            _ => "Open a browser"
        };
        SetupIntro.Text = target?.Kind == "computer" ?
            "You’ll take control from the active run. Only you can interact with this desktop." :
            "You control the page until you choose to share it.";
        OpenButton.Content = target?.Kind switch
        {
            "computer" => "Take desktop control",
            "chrome" => "Connect to Chrome",
            _ => "Open browser"
        };
        Origins.Visibility = Show(target?.Kind == "private" && approved.Length > 1);
        Origins.ItemsSource = approved;
        Origins.SelectedIndex = approved.Length > 0 ? 0 : -1;
        StartAddress.Visibility = Show(target?.Kind is "workspace" or "private");
        StartAddress.Header = target?.Kind == "private" ? "Approved address" : "Saved file";
        StartAddress.Text = target?.Kind == "workspace" ? "index.html" : approved.FirstOrDefault() ?? "";
        var description = target?.Kind switch
        {
            "workspace" => "Enter the path to a saved HTML or script entry.",
            "private" => "Only approved sites are available. Check the address before sharing.",
            "chrome" => "Check for private content first. Approved tabs stay shared in the background until you choose Stop.",
            "computer" => "This shares a connected screen. Close any private windows before opening.",
            _ => Model?.Busy == true ? "" : "No destinations available. Refresh or check with your server administrator."
        };
        Hint.Text = string.IsNullOrEmpty(target?.Hint) ? description :
            target.Kind is "chrome" or "computer" ? target.Hint + "\n" + description : target.Hint;
        UpdateAddresses();
    }

    private void RenderPage(SharedBrowserViewModel model, CodeBrowserSession page)
    {
        if (currentVersion != page.Version)
        {
            currentVersion = page.Version;
            address = null;
        }

        var owner = page.Controller == "agent" ? "Agent in control" : "You’re in control";
        if (page.Kind == "chrome" && page.Tabs.Length > 1) owner += $" · {page.Tabs.Length} shared tabs";
        ControlState.Text = model.Paused ? owner + " · Viewing paused" :
            model.NeedsRefresh ? "Refresh required" : owner;
        StopButton.IsEnabled = model.CanSend("close");
        StopButton.Content = page.Kind == "computer" ? "Return control" : "Stop";
        var stop = page.Kind switch
        {
            "computer" => "Return desktop control to the original run",
            "chrome" when page.Tabs.Length > 1 => "Stop sharing all approved Chrome tabs",
            "chrome" => "Stop sharing this Chrome tab",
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
        ScopeHint.Visibility = Show(page.Tabs.Length == 0);
        ScopeHint.Text = page.Kind switch
        {
            "workspace" => "Saved files · Isolated snapshot",
            "private" => "Private session",
            "chrome" => "Shared Chrome tab",
            _ => "Private desktop"
        };
        Tabs.Visibility = Show(page.Tabs.Length > 0);
        TabBar.Visibility = Show(page.Tabs.Length > 0 || page.Allows("release") || page.Allows("takeover"));
        if (Tabs.ItemsSource is not CodeBrowserTab[] previous || !previous.SequenceEqual(page.Tabs))
        {
            if (page.Kind == "chrome") DismissPageActions();
            Tabs.ItemsSource = page.Tabs;
            Tabs.SelectedItem = page.Tabs.FirstOrDefault(tab => tab.Active);
        }

        Tabs.IsEnabled = model.CanSend("selectTab");
        CloseTab.Visibility = Show(page.Kind != "chrome" && page.Actions.Contains("closeTab"));
        CloseTab.IsEnabled = model.CanSend("closeTab") && page.Tabs.Length > 1;
        NewTab.Visibility = Show(page.Kind != "chrome" && page.Actions.Contains("newTab"));
        Back.Visibility = Show(page.Actions.Contains("back"));
        Forward.Visibility = Show(page.Actions.Contains("forward"));
        Reload.Visibility = Show(page.Actions.Contains("reload"));
        Go.Visibility = Show(page.Actions.Contains("navigate"));
        Back.IsEnabled = model.CanSend("back");
        Forward.IsEnabled = model.CanSend("forward");
        Reload.IsEnabled = model.CanSend("reload");
        Address.IsReadOnly = !model.CanSend("navigate") && !model.CanSend("newTab");
        var activeTab = page.Tabs.FirstOrDefault(tab => tab.Active)?.Id;
        if (address != page.Address || tabId != activeTab)
        {
            DismissPageActions();
            tabId = activeTab;
            address = page.Address;
            Address.Text = page.Address;
            Typing.Text = "";
        }

        InputBar.Visibility = Show(page.Actions.Contains("text") || page.Actions.Contains("key"));
        Typing.IsEnabled = page.Allows("text") && !model.Paused && !model.NeedsRefresh;
        KeyButton.IsEnabled = model.CanSend("key");
        UpdateTextButton();
        UpdateAddresses();
        RenderImage(page, model);
        ScheduleResize();
    }

    private void ActivityOpening(object sender, object args)
    {
        ActivityText.Text = string.Join("\n\n", (Model?.Session?.Events ?? []).Reverse().Select(entry =>
            $"{entry.At.ToLocalTime():t}  ·  {entry.Actor}\n{entry.Title}"));
    }

    private async void ReadFrame(object? sender, object args)
    {
        if (Model is { } model) await model.PollAsync();
    }

    private async void RenderImage(CodeBrowserSession page, SharedBrowserViewModel model)
    {
        if (page.Jpeg is not { Length: > 0 } jpeg)
        {
            generation++;
            imageData = null;
            PageImage.Source = null;
            Placeholder.Visibility = Visibility.Visible;
            PlaceholderText.Text = model.Paused ? "Viewing paused. The browser is still open." :
                model.NeedsRefresh ? "Refresh to resume viewing." : "Waiting for a frame…";
            return;
        }

        if (imageData == jpeg) return;
        imageData = jpeg;
        var stamp = ++generation;
        PageImage.IsHitTestVisible = false;
        try
        {
            var bitmap = await CaptureImage.DecodeAsync(jpeg, Math.Min(4096, page.Width),
                maxEncodedLength: page.Kind == "computer" ? 16_777_216 : 4_000_000);
            if (stamp != generation) return;
            PageImage.Source = bitmap;
            PageImage.IsHitTestVisible = true;
            Placeholder.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (CaptureImage.IsInvalid(ex))
        {
            if (stamp != generation) return;
            PageImage.Source = null;
            Placeholder.Visibility = Visibility.Visible;
            PlaceholderText.Text = "This frame could not be displayed. Waiting for the next frame…";
        }
    }
}
