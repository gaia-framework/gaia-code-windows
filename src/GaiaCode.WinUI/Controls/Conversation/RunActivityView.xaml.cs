using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaCode.Controls;

public sealed partial class RunActivityView : UserControl
{
    private RunActivityViewModel? run;
    private DispatcherTimer? clock;
    private bool updatesOpen;
    private bool choseDisclosure;
    private ContentDialog? inspector;
    internal Func<CodeRunEntry, CancellationToken, Task<CodeRunDetail>>? Fetch { get; set; }
    public bool ShowToolsByDefault { get; set; }

    internal bool HasResponseActions
    {
        get => this.RunMenu.Visibility != Visibility.Visible;
        set => this.RunMenu.Visibility = Show(!value);
    }

    internal Action<Button>? BindFile { get; set; }
    internal Func<DataPackage, ClipboardContentOptions, bool> Copy { get; set; } = Clipboard.SetContentWithOptions;
    internal Action<CodeRunEntry>? Open { get; set; }

    public RunActivityView()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs args) => Refresh();

    private void Changed(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (ActivityButton != null) Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        StopClock();
        inspector?.Hide();
        agentDialog?.Hide();
        CloseDetails();
        Updates.ItemsSource = null;
        Markers.ItemsSource = null;
    }

    private void CloseDetails()
    {
        if (run == null) return;
        foreach (var row in run.Updates.SelectMany(update => update.Tools)) row.Close();
    }

    private void Refresh()
    {
        var next = DataContext as RunActivityViewModel;
        if (run?.Id != next?.Id)
        {
            CloseDetails();
            choseDisclosure = false;
            inspector?.Hide();
            agentDialog?.Hide();
        }

        run = next;
        RefreshAgents(next?.Agents);
        if (!choseDisclosure)
            updatesOpen = ShowToolsByDefault && next?.Timeline.Any(step => !step.IsMessage || step.IsClarification) is true;
        Visibility = Show(next != null);
        if (next == null)
        {
            StopClock();
            Latest.Text = "";
            Updates.ItemsSource = Markers.ItemsSource = null;
            return;
        }

        Running.Visibility = Show(next.Running);
        StatusIcon.Visibility = Show(!next.Running);
        StatusIcon.Glyph = next.Status switch
        {
            "failed" => "\uE7BA",
            "stopped" => "\uE71A",
            _ => "\uE73E"
        };
        Latest.Text = next.Latest;
        ToolTipService.SetToolTip(Latest, next.Latest);
        Omitted.Text = next.Omitted;
        Omitted.Visibility = Show(next.Omitted.Length > 0);
        if (!ReferenceEquals(Markers.ItemsSource, next.Compactions))
            Markers.ItemsSource = next.Compactions;
        UpdateDisclosure();
        if (next.Running && IsLoaded)
        {
            Running.IsActive = true;
            if (clock != null) return;
            clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            clock.Tick += Tick;
            clock.Start();
        }
        else StopClock();
    }

    private void StopClock()
    {
        Running.IsActive = false;
        if (clock == null) return;
        clock.Stop();
        clock.Tick -= Tick;
        clock = null;
    }

    private void Tick(object? sender, object args) => UpdateTime();

    private void UpdateTime()
    {
        if (run == null) return;
        Heading.Text = run.Heading(DateTimeOffset.UtcNow);
        var action = updatesOpen ? "Hide updates" : "Show updates";
        AutomationProperties.SetName(ActivityButton,
            ActivityButton.IsTabStop ? $"{Heading.Text}, {action}" : Heading.Text);
    }

    private void ToggleActivity(object sender, RoutedEventArgs args)
    {
        updatesOpen = !updatesOpen;
        choseDisclosure = true;
        if (!updatesOpen) CloseDetails();
        UpdateDisclosure();
    }

    private void ToggleTools(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: RunUpdate step } && run?.Timeline.Contains(step) == true)
            step.Toggle();
    }

    private async void ToggleTool(object sender, RoutedEventArgs args)
    {
        if (Fetch != null && sender is Button { DataContext: ToolActivity row }) await row.ToggleAsync(Fetch);
    }

    private void FileLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: ToolActivity { HasPath: true } } button)
            BindFile?.Invoke(button);
    }

    private void OpenToolFile(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: ToolActivity { HasPath: true } row }) Open?.Invoke(row.Entry);
    }

    private void CaptureChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        var border = (Border)sender;
        border.Child = null;
        if (args.NewValue is not ToolCapture capture) return;
        var content = new StackPanel { Spacing = 4, Padding = new Thickness(6) };
        void CopyAction(string name, string label, string text)
        {
            var copy = new Button
            {
                Name = name,
                Content = label,
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                HorizontalAlignment = HorizontalAlignment.Right,
                FontSize = 12,
                Tag = text
            };
            copy.Click += CopyText;
            content.Children.Add(copy);
        }
        if (capture.Files.Length > 0)
        {
            var patch = new ChangesView { MaxHeight = 320 };
            patch.LoadFiles(capture.Files, null, inline: true);
            content.Children.Add(patch);
            if (!string.IsNullOrEmpty(capture.Patch))
                CopyAction("CopyPatch", "Copy patch", capture.Patch);
        }
        if (!string.IsNullOrEmpty(capture.Output))
        {
            content.Children.Add(new ScrollViewer
            {
                MaxHeight = 260,
                Content = new TextBlock
                {
                    FontFamily = new FontFamily("Consolas"), FontSize = 13, Text = capture.Output,
                    TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new Thickness(6, 6, 6, 0)
                }
            });
            CopyAction("CopyOutput", "Copy output", capture.Output);
        }
        if (capture.Notice.Length > 0)
            content.Children.Add(new TextBlock { Text = capture.Notice, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        border.Child = content;
    }

    private async void CopyText(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string text } button || !button.IsEnabled) return;
        var data = new DataPackage();
        data.SetText(text);
        var copied = false;
        try
        {
            copied = Copy(data, new ClipboardContentOptions
            {
                IsAllowedInHistory = false,
                IsRoamable = false
            });
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Clipboard contention uses the same failure icon as a rejected copy.
        }
        var original = button.Content;
        button.IsEnabled = false;
        button.Content = new FontIcon { Glyph = copied ? "\uE73E" : "\uE7BA", FontSize = 14 };
        await Task.Delay(1400);
        button.Content = original;
        button.IsEnabled = true;
    }

    private void ToggleReasoning(object sender, RoutedEventArgs args)
    {
        if (run == null) return;
        bool expand = !updatesOpen || !run.Reasoning.All(step => step.ReasoningExpanded);
        updatesOpen = true;
        choseDisclosure = true;
        foreach (var step in run.Reasoning) step.ReasoningExpanded = expand;
        UpdateDisclosure();
    }

    private void ToggleSummaryClick(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: RunUpdate { IsReasoning: true } step }) return;
        step.ReasoningExpanded = !step.ReasoningExpanded;
        UpdateDisclosure();
    }

    private void UpdateDisclosure()
    {
        if (run == null) return;
        var expandable = run.Timeline.Length != 0 || run.Omitted.Length != 0;
        ActivityButton.IsTabStop = ActivityButton.IsHitTestVisible = expandable;
        AutomationProperties.SetItemStatus(ActivityButton, expandable ? State(updatesOpen) : "");
        ActivityChevron.Visibility = Show(expandable);
        ActivityChevron.Glyph = updatesOpen ? "\uE70D" : "\uE76C";
        UpdateGroup.Visibility = Show(expandable && updatesOpen);
        var timeline = updatesOpen ? run.Timeline : null;
        if (!ReferenceEquals(Updates.ItemsSource, timeline))
            Updates.ItemsSource = timeline;
        Markers.Visibility = Show(!updatesOpen && run.Compactions.Length > 0);
        Latest.Visibility = Show(!updatesOpen && run.Latest.Length != 0);
        UpdateTime();

        int count = run.Reasoning.Length;
        int visible = updatesOpen ? run.Reasoning.Count(step => step.ReasoningExpanded) : 0;
        ReasoningButton.Visibility = Show(count > 0);
        DescribeReasoning(ReasoningButton, ReasoningLabel, ReasoningChevron, count, visible, updatesOpen);
    }

    private static string State(bool expanded) => expanded ? "Expanded" : "Collapsed";

    private static void DescribeReasoning(
        Button button, TextBlock label, FontIcon chevron, int count, int visible, bool hasTimeline = false)
    {
        bool expanded = count > 0 && visible == count;
        string action = expanded ? "Hide" : "Show";
        string scope = hasTimeline && count > 1 ? " all" : "";
        var countLabel = count > 1 ? $" ({count})" : "";
        label.Text = $"Reasoning{countLabel}";
        var description = count == 1 ? "One reasoning summary for this run" : $"{count} reasoning summaries for this run";
        var command = $"{action}{scope} reasoning";
        AutomationProperties.SetName(button, $"{command} · {description}");
        AutomationProperties.SetItemStatus(button, visible > 0 && !expanded ? $"{visible} of {count} expanded" : State(expanded));
        ToolTipService.SetToolTip(button, $"{command} · {description}");
        chevron.Glyph = expanded ? "\uE70D" : "\uE76C";
    }

    private void AddInspectorReasoning(StackPanel fields, RunUpdate[] summaries)
    {
        if (summaries.Length == 0) return;

        var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var chevron = new FontIcon { FontSize = 12 };
        AutomationProperties.SetAccessibilityView(chevron, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(label);
        header.Children.Add(chevron);
        var button = new Button
        {
            Name = "InspectReasoning",
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Padding = new Thickness(4),
            Content = header
        };
        var rows = new ItemsControl
        {
            ItemTemplate = (DataTemplate)Resources["SummaryTemplate"],
            Visibility = Visibility.Collapsed
        };
        DescribeReasoning(button, label, chevron, summaries.Length, 0);
        button.Click += (_, _) =>
        {
            bool expand = rows.ItemsSource == null;
            rows.ItemsSource = expand ? summaries : null;
            rows.Visibility = Show(expand);
            DescribeReasoning(button, label, chevron, summaries.Length, expand ? summaries.Length : 0);
        };
        fields.Children.Add(button);
        fields.Children.Add(rows);
    }

    internal async void Inspect(object sender, RoutedEventArgs args)
    {
        if (run == null || inspector != null || !IsLoaded) return;

        var fields = new StackPanel { Spacing = 12 };
        AddInspectorReasoning(fields, run.Reasoning);
        foreach (var item in run.Details(DateTimeOffset.UtcNow))
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = new(2, GridUnitType.Star) });
            row.Children.Add(new TextBlock
            {
                Text = item.Label,
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"]
            });
            var value = new TextBlock { Text = item.Value, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            fields.Children.Add(row);
        }
        inspector = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Run details",
            Content = new ScrollViewer { Content = fields, MaxHeight = 420, Padding = new Thickness(0, 0, 12, 0) },
            CloseButtonText = "Close"
        };
        try { await inspector.ShowAsync(); }
        finally { inspector = null; }
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
