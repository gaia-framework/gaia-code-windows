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
    private bool reasoningOpen;
    private ContentDialog? inspector;
    internal Func<CodeRunEntry, CancellationToken, Task<CodeRunDetail>>? Fetch { get; set; }
    public bool ShowToolsByDefault { get; set; }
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
        CloseDetails();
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
            reasoningOpen = false;
            inspector?.Hide();
        }

        run = next;
        if (!choseDisclosure)
            updatesOpen = ShowToolsByDefault && next?.Updates.Any(step => !step.IsMessage) == true;
        Visibility = Show(next != null);
        if (next == null)
        {
            StopClock();
            Latest.Text = "";
            Updates.ItemsSource = Reasoning.ItemsSource = Markers.ItemsSource = null;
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
        Markers.Visibility = Show(next.Compactions.Length > 0);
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
        if (sender is Button { DataContext: RunUpdate step }) step.Toggle();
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
        catch (System.Runtime.InteropServices.COMException) { }
        var original = button.Content;
        button.IsEnabled = false;
        button.Content = new FontIcon { Glyph = copied ? "\uE73E" : "\uE7BA", FontSize = 14 };
        await Task.Delay(1400);
        button.Content = original;
        button.IsEnabled = true;
    }

    private void ToggleReasoning(object sender, RoutedEventArgs args)
    {
        reasoningOpen = !reasoningOpen;
        UpdateDisclosure();
    }

    private void UpdateDisclosure()
    {
        if (run == null) return;
        var expandable = run.Updates.Length != 0 || run.Omitted.Length != 0;
        ActivityButton.IsTabStop = ActivityButton.IsHitTestVisible = expandable;
        ActivityChevron.Visibility = Show(expandable);
        ActivityChevron.Glyph = updatesOpen ? "\uE70D" : "\uE76C";
        UpdateGroup.Visibility = Show(expandable && updatesOpen);
        Updates.ItemsSource = updatesOpen ? run.Updates : null;
        Latest.Visibility = Show(!updatesOpen && run.Latest.Length != 0);
        UpdateTime();

        var count = run.Reasoning.Length;
        ReasoningButton.Visibility = Show(count > 0);
        var countLabel = count > 1 ? $" ({count})" : "";
        ReasoningLabel.Text = (reasoningOpen ? "Hide reasoning" : "Show reasoning") + countLabel;
        var description = count == 1 ? "One reasoning summary for this run" : $"{count} reasoning summaries for this run";
        AutomationProperties.SetName(ReasoningButton, $"{ReasoningLabel.Text} · {description}");
        ToolTipService.SetToolTip(ReasoningButton, description);
        ReasoningChevron.Glyph = reasoningOpen ? "\uE70D" : "\uE76C";
        ReasoningGroup.Visibility = Show(count > 0 && reasoningOpen);
        Reasoning.ItemsSource = reasoningOpen ? run.Reasoning : null;
    }

    internal async void Inspect(object sender, RoutedEventArgs args)
    {
        if (run == null || inspector != null || !IsLoaded) return;

        var fields = new StackPanel { Spacing = 12 };
        foreach (var item in run.Details(DateTimeOffset.UtcNow))
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new() { Width = new(120) });
            row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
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
            Title = "Run details",
            Content = new ScrollViewer { Content = fields, MaxHeight = 420, MinWidth = 280 },
            CloseButtonText = "Close"
        };
        try { await inspector.ShowAsync(); }
        finally { inspector = null; }
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
