#if GAIA_SMOKE
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async Task VerifyRevisionActionsAsync()
    {
        var previous = access!;
        access = previous with { Actions = ["rerun", "comment", "commit", "push"] };
        await AwaitVoiceAsync(() => Frame.XamlRoot != null, "Workbench attached");
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(380 * scale), (int)(800 * scale)));
        paneOpen = false;
        LayoutPanes();
        Render();
        UpdateControls();
        await CaptureAsync("revision-actions-narrow", ElementTheme.Dark);

        Ensure(Rerun.Visibility == Visibility.Visible && ToggleComment.Visibility == Visibility.Visible);
        Ensure(Commit.Visibility == Visibility.Visible && Push.Visibility == Visibility.Collapsed);
        RevisionFlyout.ShowAt(RepositoryMenu);
        await Task.Delay(350);
        foreach (var item in ReviewActions.Children.OfType<FrameworkElement>().Where(child => child.Visibility == Visibility.Visible))
        {
            var left = item.TransformToVisual(ReviewActions).TransformPoint(default).X;
            Ensure(left >= 0 && item.ActualWidth > 0 && left + item.ActualWidth <= ReviewActions.ActualWidth);
        }

        ToggleComment.IsChecked = true;
        ToggleReviewComment(ToggleComment, new RoutedEventArgs());
        Comment.Text = "Keep the layout test.";
        await CaptureAsync("revision-editor", ElementTheme.Light);
        Ensure(SendComment.IsEnabled && CommentForm.Visibility == Visibility.Visible);
        ToggleComment.IsChecked = false;
        ToggleReviewComment(ToggleComment, new RoutedEventArgs());
        Ensure(CommentForm.Visibility == Visibility.Collapsed && ToggleComment.Content as string == "Edit note");
        Ensure(Comment.Text == "Keep the layout test.");

        Comment.Text = "";
        access = previous;
        Render();
        UpdateControls();
        Ensure(ToggleComment.Visibility == Visibility.Collapsed && Commit.Visibility == Visibility.Collapsed);
        AppWindow.ResizeClient(new((int)(1380 * scale), (int)(900 * scale)));
        await Task.Delay(250);
    }

    private async Task VerifySidebarAsync()
    {
        var api = connection!;
        var id = detail!.Id;
        var store = await api.ProjectsAsync();
        Ensure(store.Projects.Length == 0 && store.Items.All(item => item.SessionId != id));
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(1440 * scale), (int)(900 * scale)));
        paneOpen = false;
        LayoutPanes();
        await CaptureAsync("sidebar-empty", ElementTheme.Light);
        Ensure(NoProjects.Visibility == Visibility.Visible && SessionFilter.Items.Count == 2);
        store = await api.CreateProjectAsync(store.Version, "Server tools");
        var project = store.Projects.Single().Id;
        try
        {
            store = await api.AssignSessionAsync(store.Version, id, project);
            navigator.Load(store);
            RefreshProjects();
            Ensure(Project.Items.Count == 1 && NoProjects.Visibility == Visibility.Collapsed);
            Project.SelectedIndex = 0;
            await CaptureAsync("sidebar-project", ElementTheme.Dark);
            Ensure(CurrentProject?.Id == project && SessionFilter.SelectedIndex == -1);
            Ensure(visibleRows.Any(row => row.Session.Id == id));

            InvokeButton(ToggleProjects);
            await Task.Delay(200);
            Ensure(ProjectList.Visibility == Visibility.Collapsed && SessionFilter.IsEnabled);
            SessionFilter.SelectedIndex = 1;
            Ensure(CurrentProject?.Id == "" && Project.SelectedIndex == -1 && visibleRows.Count == 0);
            store = await api.PinSessionAsync(store.Version, id, true);
            navigator.Load(store);
            RefreshProjects();
            await CaptureAsync("sidebar-collapsed", ElementTheme.Light);
            Ensure(visibleRows.Single().Pinned && CurrentProject?.Id == "");
            SelectAllSessions();
            Ensure(CurrentProject?.Id == null && SessionFilter.SelectedIndex == 0);
            store = await api.PinSessionAsync(store.Version, id, false);
            store = await api.AssignSessionAsync(store.Version, id, null);
            navigator.Load(store);
            RefreshProjects();
            InvokeButton(ToggleProjects);
            await Task.Delay(200);
            AppWindow.ResizeClient(new((int)(980 * scale), (int)(365 * scale)));
            await CaptureAsync("sidebar-short", ElementTheme.Dark);
            Ensure(ProjectList.Visibility == Visibility.Visible && SidebarViewport.ScrollableHeight > 0);
            SidebarViewport.ChangeView(null, SidebarViewport.ScrollableHeight, null, true);
            await CaptureAsync("sidebar-recent", ElementTheme.Dark);
            var start = Sessions.TransformToVisual(SidebarViewport).TransformPoint(default).Y;
            Ensure(Sessions.ActualHeight > 80 && start >= 0 && start + Sessions.ActualHeight <= SidebarViewport.ActualHeight + 1);
        }
        finally
        {
            store = await api.ProjectsAsync();
            if (store.Items.Any(row => row.SessionId == id && row.Pinned))
                store = await api.PinSessionAsync(store.Version, id, false);
            store = await api.RemoveProjectAsync(store.Version, project);
            navigator.Load(store);
            RefreshProjects();
            AppWindow.ResizeClient(new((int)(1440 * scale), (int)(900 * scale)));
            paneOpen = true;
            LayoutPanes();
        }
    }

    private async Task VerifyResponsivePanesAsync()
    {
        var report = Path.Combine(AppContext.BaseDirectory, "responsive.txt");
        await File.WriteAllTextAsync(report, "");
        bool fits = true;

        async Task Capture(string name, ElementTheme theme = ElementTheme.Dark)
        {
            await CaptureAsync("layout-" + name, theme);
            await File.AppendAllTextAsync(report, $"{name} {Frame.ActualWidth}x{Frame.ActualHeight} " +
                $"scale={Frame.XamlRoot.RasterizationScale} chat={Thread.ActualWidth} panel={Body.ActualWidth}\n");

            void Within(FrameworkElement owner, FrameworkElement item)
            {
                if (owner.Visibility != Visibility.Visible || item.Visibility != Visibility.Visible) return;
                var left = item.TransformToVisual(owner).TransformPoint(default).X;
                var right = left + item.ActualWidth;
                File.AppendAllText(report, $"  {item.Name} {left:0.0}..{right:0.0} / {owner.ActualWidth}\n");
                fits &= item.ActualWidth > 0 && left >= -1 && right <= owner.ActualWidth + 1;
            }

            Within(Thread, Conversation);
            Within(Thread, TitleText);
            Within(Thread, ShowReview);
            Within(Thread, CheckCard);
            Within(Thread, CommentForm);
            if (CommentForm.Visibility == Visibility.Visible) Within(Thread, SendComment);
            if (CheckCard.Visibility == Visibility.Visible)
            {
                Within(CheckCard, ViewOutput);
                Within(Thread, RepositoryMenu);
            }
            Within(Thread, Composer);
            Within(Body, DebugPanel);
            Within(Body, View);
            Within(Body, ShellActions);
            Within(Body, Editor);
            if (Editor.Visibility == Visibility.Visible)
            {
                Within(Body, Save);
                Within(Body, Discard);
                Within(Body, Merge);
            }
            Within(Body, Review);
            Within(Body, Checks);
        }

        void ResizeClient(int width, int height)
        {
            var scale = Frame.XamlRoot.RasterizationScale;
            AppWindow.ResizeClient(new((int)Math.Round(width * scale), (int)Math.Round(height * scale)));
        }

        ResizeClient(1907, 1031);
        await Capture("wide");
        Workspace.IsPaneOpen = false;
        await Capture("wide-no-sidebar", ElementTheme.Light);
        Workspace.IsPaneOpen = true;
        ResizeSplit(-10000);
        await Capture("chat-min");
        ResizeSplit(10000);
        await Capture("panel-min", ElementTheme.Light);
        foreach (var tab in new[] { View.Items[0], ChecksTab, FilesTab, SideTab, TerminalTab })
        {
            View.SelectedItem = tab;
            DisplayPanel();
            await Capture("panel-" + ((string)tab.Header).ToLowerInvariant());
            if (tab == FilesTab)
            {
                Ensure(Save.Visibility == Visibility.Collapsed);
                FilePanel.IsPaneOpen = true;
                Ensure(Source.PlaceholderText.Length == 0);
                Ensure(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Browse) == "Hide file tree");
                FilePanel.IsPaneOpen = false;
                Ensure(Source.PlaceholderText.Length > 0);
                await ReadFileAsync("project/Program.cs");
                FilePanel.IsPaneOpen = false;
                Ensure(opened != null && !dirty && !Save.IsEnabled);
                await Capture("panel-file-open", ElementTheme.Light);
                Ensure(Grid.GetColumnSpan(FileStatus) == 4 && Grid.GetRow(Save) == 1);
                // Each runtime goes through the same empty-editor check in this window.
                ResetFiles();
            }
        }
        ResetSplit();
        ResizeClient(1526, 825);
        await Capture("medium");
        ResizeClient(1271, 687);
        await Capture("small-split", ElementTheme.Light);
        ResizeClient(875, 700);
        await Capture("single-pane");
        paneOpen = false;
        LayoutPanes();
        await Capture("single-chat", ElementTheme.Light);
        ResizeClient(540, 750);
        await Capture("compact-chat");
        paneOpen = true;
        LayoutPanes();
        await Capture("compact-panel", ElementTheme.Light);
        ResizeClient(360, 620);
        await Capture("narrow-panel", ElementTheme.Light);
        View.SelectedItem = SideTab;
        await Task.Delay(200);
        var center = SideTab.TransformToVisual(Frame).TransformPoint(
            new(SideTab.ActualWidth / 2, SideTab.ActualHeight / 2));
        var hit = VisualTreeHelper.FindElementsInHostCoordinates(center, Frame).Contains(SideTab);
        var keyboard = SideTab.Focus(FocusState.Keyboard);
        await File.AppendAllTextAsync(report, $"Ask center {center.X},{center.Y} hit={hit} keyboard={keyboard}\n");
        Ensure(hit && keyboard);
        View.SelectedItem = SideTab;
        await Capture("narrow-ask");
        Ensure(SidePane.Visibility == Visibility.Visible);
        View.SelectedItem = TerminalTab;
        paneOpen = false;
        LayoutPanes();
        await Capture("narrow-chat");
        ResizeClient(980, 470);
        await Capture("short");
        ResizeClient(980, 365);
        await Capture("shorter");
        Ensure(SidebarViewport.ScrollableHeight > 0 && Sessions.ActualHeight > 80);
        SidebarViewport.ChangeView(null, SidebarViewport.ScrollableHeight, null, true);
        await Capture("shorter-scrolled");
        Ensure(SidebarViewport.VerticalOffset > 0);
        var start = Sessions.TransformToVisual(SidebarViewport).TransformPoint(default).Y;
        Ensure(start >= 0 && start + Sessions.ActualHeight <= SidebarViewport.ActualHeight + 1);
        paneOpen = true;
        LayoutPanes();
        ResizeClient(1907, 1031);
        await Capture("restored");
        Ensure(fits);
    }
}
#endif
