using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Net;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private Navigator navigator => ViewModel.Navigator;

    private ProjectChoice? CurrentProject => (Project.SelectedItem ?? SessionFilter.SelectedItem) as ProjectChoice;

    private void ToggleProjectList(object sender, RoutedEventArgs args)
    {
        ProjectList.Visibility = Show(ProjectList.Visibility != Visibility.Visible);
        UpdateProjectHeader();
    }

    private void UpdateProjectHeader()
    {
        if (NewSessionProject != null)
        {
            NewSessionProject.Visibility = Show(!string.IsNullOrEmpty(CurrentProject?.Id));
            NewSessionProject.Text = $"New session in {CurrentProject?.Title}";
        }
        bool open = ProjectList.Visibility == Visibility.Visible;
        ProjectChevron.Glyph = open ? "\uE70D" : "\uE76C";
        var scope = !open && CurrentProject is { Id.Length: > 0 } project ? project.Title : null;
        ProjectTitle.Text = scope ?? "Projects";
        var toggle = open ? "Collapse projects" : "Expand projects";
        if (scope != null) toggle += $", filtering by {scope}";
        AutomationProperties.SetName(ToggleProjects, toggle);
        ToolTipService.SetToolTip(ToggleProjects, toggle);
        QuickPinProject.Visibility = ManageProject.Visibility = Show(!string.IsNullOrEmpty(CurrentProject?.Id));
        bool pinned = CurrentProject?.Pinned is true;
        ProjectPinGlyph.Glyph = pinned ? "\uE77A" : "\uE718";
        var action = pinned ? "Unpin project" : "Pin project";
        AutomationProperties.SetName(QuickPinProject, action);
        ToolTipService.SetToolTip(QuickPinProject, action);
    }

    private void RefreshProjects()
    {
        ProjectsBar.Visibility = Show(navigator.Projects != null);
        Archived.Visibility = Show(access is { Archive: true } && navigator.Projects != null);
        if (Archived.Visibility != Visibility.Visible) Archived.IsChecked = false;
        var selected = CurrentProject?.Id;
        SessionFilter.ItemsSource ??= navigator.Filters;
        var choices = navigator.Choices;
        if (Project.ItemsSource is not ProjectChoice[] prior || !prior.SequenceEqual(choices))
            Project.ItemsSource = choices;
        NoProjects.Visibility = Show(choices.Length == 0);
        Project.Visibility = Show(choices.Length != 0);
        if (choices.FirstOrDefault(item => item.Id == selected) is { } choice)
            Project.SelectedItem = choice;
        else
            SessionFilter.SelectedIndex = selected == "" ? 1 : 0;
        UpdateProjectHeader();
        RefreshPinButtons();
        FilterSessions();
    }

    private void FitSessionHeader(object sender, SizeChangedEventArgs args)
    {
        // Both actions remain in the title menu when the shortcuts would crowd the name.
        if (Pin != null && Move != null)
            ShowSessionShortcuts(args.NewSize.Width);
    }

    private void ShowSessionShortcuts(double width)
    {
        Pin.Visibility = Move.Visibility = Show(width >= 480 && navigator.Projects != null && detail != null);
    }

    private void RefreshPinButtons()
    {
        var hasMenu = detail != null && (navigator.Projects != null || access is { RenameSessions: true });
        SessionActions.IsTabStop = SessionActions.IsHitTestVisible = hasMenu;
        SessionChevron.Visibility = Show(hasMenu);
        AutomationProperties.SetName(SessionActions, hasMenu ? $"{ThreadTitle.Text}, session options" : ThreadTitle.Text);
        ShowSessionShortcuts(SessionHeader.ActualWidth);
        Archive.Visibility = Show(access is { Archive: true } && navigator.Projects != null && detail is { InProgress: false });
        Archive.Content = detail != null && navigator.IsArchived(detail) ? "Restore" : "Archive";
        RenderRecovery(detail);
        var pinned = navigator.Find(detail?.Id) is { Pinned: true };
        PinGlyph.Glyph = pinned ? "\uE77A" : "\uE718";
        AutomationProperties.SetName(Pin, pinned ? "Unpin session" : "Pin session");
        ToolTipService.SetToolTip(Pin, pinned ? "Unpin session" : "Pin session");
    }

    private void ChooseProject(object sender, SelectionChangedEventArgs args)
    {
        if (args.AddedItems.Count == 0) return;
        // The two lists form one filter. Collapsing Projects must never hide the global options.
        var other = ReferenceEquals(sender, Project) ? SessionFilter : Project;
        other.SelectedIndex = -1;
        UpdateProjectHeader();
        FilterSessions();
    }

    private void SelectAllSessions()
    {
        ReadyOnly.IsChecked = ActiveOnly.IsChecked = AttentionOnly.IsChecked = Archived.IsChecked = false;
        if (SessionFilter.Items.Count > 0) SessionFilter.SelectedIndex = 0;
        if (Search.Text.Length > 0) Search.Text = "";
        else FilterSessions();
    }

    private async void ArchiveCurrent(object sender, RoutedEventArgs args) => await ArchiveCurrentAsync();

    private async Task ArchiveCurrentAsync()
    {
        if (detail is not { InProgress: false } snapshot || access is not { Archive: true } || dirty || requiresRefresh) return;
        var desired = !navigator.IsArchived(snapshot);
        await UpdateProjectsAsync((api, version) => SetArchivedAsync(api, version, snapshot, desired),
            archive: true);
    }

    private async Task<CodeProjects?> SetArchivedAsync(CodeConnection peer, long version,
        CodeSession session, bool desired)
    {
        try
        {
            var result = await peer.ArchiveSessionAsync(version, session, desired);
            if (!closed && connection == peer) Archived.IsChecked = desired;
            return result;
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            await RefreshConflictAsync(peer);
            return null;
        }
    }

    private async void CreateProject(object sender, RoutedEventArgs args)
    {
        if (navigator.Projects == null || busy) return;
        string? createdId = null;
        await NameProjectAsync(null, id => createdId = id);
        if (closed || createdId == null || navigator.Projects == null) return;
        var created = Project.Items.OfType<ProjectChoice>().FirstOrDefault(item => item.Id == createdId);
        if (created == null) return;
        Archived.IsChecked = false;
        Search.Text = "";
        ProjectList.Visibility = Visibility.Visible;
        Project.SelectedItem = created;
        Project.ScrollIntoView(created);
        UpdateProjectHeader();
    }

    private async void RenameProject(object sender, RoutedEventArgs args)
    {
        if (CurrentProject is { Id.Length: > 0 } project) await NameProjectAsync(project);
    }

    private Task NameProjectAsync(ProjectChoice? project, Action<string>? onCreated = null) => UpdateProjectsAsync(async (api, version) =>
    {
        var text = new TextBox { Header = "Project name", Text = project?.Title ?? "", MaxLength = 100 };
        var confirm = await ConfirmAsync(project == null ? "Create project" : "Rename project",
            "Organize Code sessions across repositories.", project == null ? "Create" : "Rename", text);
        if (!confirm || string.IsNullOrWhiteSpace(text.Text)) return null;

        var name = text.Text.Trim();
        if (project?.Id != null) return await api.RenameProjectAsync(version, project.Id, name);

        if (navigator.Projects is not { } projects) return null;
        var known = projects.Projects.Select(item => item.Id).ToHashSet();
        var result = await api.CreateProjectAsync(version, name);
        var additions = result.Projects.Where(item => !known.Contains(item.Id)).ToArray();
        if (additions.Length == 1) onCreated?.Invoke(additions[0].Id);
        return result;
    });

    private async void PinProject(object sender, RoutedEventArgs args)
    {
        if (CurrentProject is { Id.Length: > 0 } project)
            await PinProjectAsync(project);
    }

    private Task PinProjectAsync(ProjectChoice project) =>
        project.Id is { Length: > 0 } id
            ? UpdateProjectsAsync(async (api, version) => await api.PinProjectAsync(version, id, !project.Pinned))
            : Task.CompletedTask;

    private async void RemoveProject(object sender, RoutedEventArgs args)
    {
        if (CurrentProject is not { Id.Length: > 0 } project) return;

        await UpdateProjectsAsync(async (api, version) =>
        {
            if (!await ConfirmAsync($"Remove {project.Title}?", "This removes the project grouping. Its sessions remain available.", "Remove"))
                return null;
            return await api.RemoveProjectAsync(version, project.Id);
        });
    }

    private void ProjectMenu(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: ProjectChoice { Id.Length: > 0 } project } anchor ||
            busy || requiresRefresh || navigator.Projects == null) return;

        var menu = new MenuFlyout();
        AddAction(menu, project.Pinned ? "Unpin project" : "Pin project", () => PinProjectAsync(project));
        AddAction(menu, "Rename project", () => NameProjectAsync(project));
        ShowMenu(menu, anchor, args);
    }

    private void SessionMenu(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!closed && sender is FrameworkElement { DataContext: SessionRow row } anchor)
            ShowMenu(BuildSessionMenu(row.Session), anchor, args);
    }

    private void CurrentSessionMenu(UIElement sender, ContextRequestedEventArgs args)
    {
        if (detail != null) ShowMenu(BuildSessionMenu(detail), SessionActions, args);
    }

    private void OpenSessionActions(object sender, RoutedEventArgs args)
    {
        if (detail == null) return;
        var menu = BuildSessionMenu(detail);
        if (menu.Items.Count > 0) menu.ShowAt(SessionActions);
    }

    private MenuFlyout BuildSessionMenu(CodeSession session)
    {
        var menu = new MenuFlyout();
        if (busy || requiresRefresh) return menu;

        if (navigator.Projects != null)
        {
            var pinned = navigator.Find(session.Id) is { Pinned: true };
            AddAction(menu, pinned ? "Unpin session" : "Pin session", () => SetSessionPinAsync(session.Id, !pinned));
        }
        if (access is { RenameSessions: true })
            AddAction(menu, "Rename session", () => RenameSessionAsync(session));
        if (navigator.Projects != null)
            AddAction(menu, "Move to project", () => MoveSessionAsync(session.Id));
        if (navigator.Projects != null && access.CanAcknowledge(session))
            AddAction(menu, FailureAction(session), () => AcknowledgeAsync(session));

        return menu;
    }

    private void AddAction(MenuFlyout menu, string title, Func<Task> action)
    {
        var peer = connection;
        var item = new MenuFlyoutItem { Text = title };
        item.Click += async (_, _) =>
        {
            if (!closed && !busy && !requiresRefresh && peer != null && peer == connection)
                await action();
        };
        menu.Items.Add(item);
    }

    private static void ShowMenu(MenuFlyout menu, FrameworkElement anchor, ContextRequestedEventArgs args)
    {
        if (menu.Items.Count == 0) return;

        if (args.TryGetPosition(anchor, out var position)) menu.ShowAt(anchor, position);
        else menu.ShowAt(anchor);
        args.Handled = true;
    }

    private Task RenameSessionAsync(CodeSession session) => GuardedAsync(() => RequestRenameAsync(session));

    private async Task RequestRenameAsync(CodeSession session)
    {
        if (connection is not { } peer || access?.RenameSessions is not true) return;
        var text = new TextBox { Header = "Session name", Text = session.Title, MaxLength = 120 };
        text.Loaded += (_, _) => text.SelectAll();
        if (!await ConfirmAsync("Rename session", "The original instructions and history stay the same.", "Rename", text))
            return;

        var name = text.Text.Trim();
        if (name.Length == 0 || name == session.Title || peer != connection) return;
        var archived = navigator.IsArchived(session);
        var updated = await peer.Sessions.RenameSessionAsync(session, name);
        if (closed || peer != connection) return;

        // Archiving is versioned. Rename advances both the session and its archive marker.
        if (archived)
        {
            var projects = await peer.ProjectsAsync();
            if (closed || peer != connection) return;
            navigator.Load(projects);
        }

        await ApplyRenameAsync(session.Id, updated, access.WorktreeStatus);
        if (archived) RefreshProjects();
    }

    private async Task ApplyRenameAsync(string sessionId, CodeSession updated, bool checkWorktree)
    {
        if (detail?.Id == sessionId)
        {
            Accept(updated);
            if (HasLocalWorktree && checkWorktree) await VerifyLocalAsync();
        }
        else
        {
            ViewModel.UpdateSummary(updated);
            FilterSessions();
        }
    }

    private Task SetSessionPinAsync(string id, bool pinned) =>
        UpdateProjectsAsync(async (api, version) => await api.PinSessionAsync(version, id, pinned));

    private async void PinCurrent(object sender, RoutedEventArgs args)
    {
        if (detail == null) return;
        var id = detail.Id;
        await SetSessionPinAsync(id, navigator.Find(id)?.Pinned is not true);
    }

    private async void MoveCurrent(object sender, RoutedEventArgs args)
    {
        if (detail == null) return;
        await MoveSessionAsync(detail.Id);
    }

    private async Task MoveSessionAsync(string id)
    {
        await UpdateProjectsAsync(async (api, version) =>
        {
            var selected = navigator.Find(id)?.ProjectId;
            var choices = navigator.Choices.Prepend(new ProjectChoice(null, "No project")).ToArray();
            var selector = new ComboBox
            {
                DisplayMemberPath = nameof(ProjectChoice.Title),
                ItemsSource = choices,
                SelectedItem = choices.FirstOrDefault(item => item.Id == selected) ?? choices[0],
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var dialog = new ContentDialog
            {
                XamlRoot = Frame.XamlRoot,
                Title = "Move session",
                Content = selector,
                PrimaryButtonText = "Move",
                CloseButtonText = "Cancel"
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || selector.SelectedItem is not ProjectChoice target)
                return null;
            return await api.AssignSessionAsync(version, id, target.Id);
        });
    }

    private Task UpdateProjectsAsync(Func<CodeConnection, long, Task<CodeProjects?>> change, bool archive = false)
        => GuardedAsync(async () =>
        {
            var allowed = archive ? access?.Archive : access?.Projects;
            if (navigator.Projects is not { } projects || connection is not { } peer || !allowed.GetValueOrDefault()) return;
            var result = await change(peer, projects.Version);
            if (result == null || closed || connection != peer || navigator.Projects != projects) return;
            navigator.Load(result);
            RefreshProjects();
        });
}
