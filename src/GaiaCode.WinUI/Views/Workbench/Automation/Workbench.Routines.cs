using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private (string Id, string Revision, Guid Key)? lastRoutine;

    private ContentDialog ReadDialog(string title, FrameworkElement content) => new()
    {
        Title = title,
        Content = new ScrollViewer
        {
            Content = content,
            Padding = new Thickness(0, 0, 12, 0),
            MaxHeight = Math.Clamp(Frame.ActualHeight - 210, 130, 500)
        },
        XamlRoot = Frame.XamlRoot,
        RequestedTheme = Frame.ActualTheme,
        DefaultButton = ContentDialogButton.Close,
        CloseButtonText = "Done"
    };

    private async void HostedChecksClick(object sender, RoutedEventArgs args)
    {
        RevisionFlyout.Hide();
        if (detail is not { } selected || access?.CanInspectCi(selected) is not true || connection == null) return;
        await GuardedAsync(async () =>
        {
            var result = await connection.Sessions.HostedChecksAsync(selected);
            if (closed || detail != selected) return;
            var list = new StackPanel { Spacing = 10 };
            void Add(string text) => list.Children.Add(new TextBlock
            { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            if (result.Checks.Length > 0) Add($"Overall status · {result.State}");
            Add($"Pushed commit\n{result.Sha}");
            if (result.Truncated) Add("Only part of the check list is available.");
            if (result.Checks.Length == 0) Add("No checks reported for this commit.");
            foreach (var check in result.Checks) Add($"{check.Name} · {char.ToUpperInvariant(check.Status[0])}{check.Status[1..]}");
            var title = PublicationAction.PullRequestLink(selected) is { } link
                ? $"GitHub checks · PR #{link.Segments[^1]}" : "GitHub checks";
            await ReadDialog(title, list).ShowAsync();
        });
    }

    private async void RoutinesClick(object sender, RoutedEventArgs args)
    {
        if (connection is not { } peer || requiresRefresh || access is not { CanRunRoutines: true } approved) return;
        await GuardedAsync(() => ChooseRoutineAsync(peer, approved));
    }

    private async Task ChooseRoutineAsync(CodeConnection peer, CodeCapabilities approved)
    {
        var result = await peer.Sessions.RoutinesAsync();
        var available = result.Where(item => item.Target(approved) != null).ToArray();
        if (available.Length == 0)
        {
            Warn("No approved routines for your repositories.");
            return;
        }
        var (choice, picked, selection) = await ShowRoutinesAsync(approved, available);
        if (closed || peer != connection) return;
        if (choice == ContentDialogResult.Secondary && approved.Workflows && approved.CanReview)
        {
            await ManageWorkflowsAsync(approved, available);
            return;
        }
        if (picked != null)
        {
            if (picked.Id != detail?.Id && await MayLeaveAsync()) await OpenAsync(picked.Id);
            return;
        }
        if (choice != ContentDialogResult.Primary || selection is not { CanRunNow: true } item ||
            !await MayLeaveAsync()) return;

        await StartRoutineAsync(peer, item);
    }

    private async Task<(ContentDialogResult Choice, CodeRoutineRun? Picked, CodeRoutine? Selection)>
        ShowRoutinesAsync(CodeCapabilities approved, CodeRoutine[] available)
    {
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(4) };
        var picker = new ComboBox
        {
            Header = "Approved routine",
            ItemsSource = available,
            DisplayMemberPath = nameof(CodeRoutine.Name),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var dialog = ReadDialog("Routines", content);
        CodeRoutineRun? picked = null;
        var recent = new StackPanel { Spacing = 6 };
        void ShowRuns(CodeRoutine item)
        {
            recent.Children.Clear();
            if (item.RecentRuns is not { Length: > 0 } history) return;
            recent.Children.Add(new TextBlock { Text = "Recent runs", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
            foreach (var run in history)
            {
                var description = new StackPanel { Spacing = 2 };
                description.Children.Add(new TextBlock
                {
                    Text = run.Heading,
                    TextWrapping = TextWrapping.Wrap
                });
                description.Children.Add(new TextBlock
                {
                    Text = run.CheckSummary,
                    Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                    TextWrapping = TextWrapping.Wrap
                });
                var runPanel = new Grid { ColumnSpacing = 12 };
                runPanel.ColumnDefinitions.Add(new ColumnDefinition());
                runPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var next = new FontIcon { Glyph = "\uE76C", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(next, 1);
                runPanel.Children.Add(description);
                runPanel.Children.Add(next);
                var row = new Button
                {
                    Content = runPanel,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    IsEnabled = approved.CanReview
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, $"Open run · {run.Summary}");
                row.Click += (_, _) =>
                {
                    picked = run;
                    dialog.Hide();
                };
                recent.Children.Add(row);
            }
        }
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not CodeRoutine item) return;
            info.Text = item.Describe(approved);
            dialog.IsPrimaryButtonEnabled = item.CanRunNow;
            ShowRuns(item);
        };
        picker.SelectedIndex = 0;
        content.Children.Add(picker);
        content.Children.Add(info);
        content.Children.Add(new TextBlock
        {
            Text = "Run once in a new session. Manage schedules in GAIA Assistant.",
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(recent);
        dialog.DefaultButton = ContentDialogButton.None;
        dialog.PrimaryButtonText = "Run once";
        if (approved.Workflows && approved.CanReview) dialog.SecondaryButtonText = "Workflows";
        dialog.CloseButtonText = "Cancel";
        var choice = await dialog.ShowAsync();
        return (choice, picked, picker.SelectedItem as CodeRoutine);
    }

    private async Task StartRoutineAsync(CodeConnection peer, CodeRoutine item)
    {
        var id = lastRoutine is { } last && last.Id == item.Id && last.Revision == item.Revision
            ? last.Key : Guid.NewGuid();
        lastRoutine = (item.Id, item.Revision, id);
        var started = await peer.Sessions.RunRoutineAsync(item, id);
        lastRoutine = null;
        await ReleaseShellAsync();
        ResetWorkspace();
        SelectAllSessions();
        Accept(started);
        if (narrow) Workspace.IsPaneOpen = false;
    }
}
