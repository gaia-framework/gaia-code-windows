using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private Navigator navigator => ViewModel.Navigator;

    private ProjectChoice? CurrentProject => Project.SelectedItem as ProjectChoice;

    private void RefreshProjects()
    {
        ProjectsBar.Visibility = Show(navigator.Projects != null);
        Archived.Visibility = Show(access?.Archive == true && navigator.Projects != null);
        if (Archived.Visibility != Visibility.Visible) Archived.IsChecked = false;
        var selected = CurrentProject?.Id;
        var choices = navigator.Choices;
        Project.ItemsSource = choices;
        Project.SelectedItem = choices.FirstOrDefault(item => item.Id == selected) ?? choices[0];
        RefreshPinButtons();
        FilterSessions();
    }

    private void RefreshPinButtons()
    {
        Pin.Visibility = Move.Visibility = Show(navigator.Projects != null && detail != null);
        Archive.Visibility = Show(access?.Archive == true && navigator.Projects != null && detail is { InProgress: false });
        Archive.Content = detail != null && navigator.IsArchived(detail) ? "Restore" : "Archive";
        var pinned = navigator.Find(detail?.Id)?.Pinned == true;
        PinGlyph.Glyph = pinned ? "\uE77A" : "\uE718";
        ToolTipService.SetToolTip(Pin, pinned ? "Unpin session" : "Pin session");
    }

    private void ChooseProject(object sender, SelectionChangedEventArgs args)
    {
        bool hasProject = !string.IsNullOrEmpty(CurrentProject?.Id);
        RenameProjectButton.IsEnabled = PinProjectButton.IsEnabled = RemoveProjectButton.IsEnabled = hasProject;
        PinProjectButton.Text = CurrentProject?.Pinned == true ? "Unpin project" : "Pin project";

        FilterSessions();
    }

    private void ChooseArchive(object sender, RoutedEventArgs args) => FilterSessions();

    private async void ArchiveCurrent(object sender, RoutedEventArgs args) => await ArchiveCurrentAsync();

    private async Task ArchiveCurrentAsync()
    {
        if (detail is not { InProgress: false } snapshot || access?.Archive != true || dirty || requiresRefresh) return;
        var desired = !navigator.IsArchived(snapshot);
        await UpdateProjectsAsync(async (api, version) =>
        {
            var result = await api.ArchiveSessionAsync(version, snapshot, desired);
            Archived.IsChecked = desired;
            return result;
        });
    }

    private async void CreateProject(object sender, RoutedEventArgs args) => await NameProjectAsync(null);

    private async void RenameProject(object sender, RoutedEventArgs args)
    {
        if (CurrentProject is { Id.Length: > 0 } project) await NameProjectAsync(project);
    }

    private Task NameProjectAsync(ProjectChoice? project) => UpdateProjectsAsync(async (api, version) =>
    {
        var text = new TextBox { Header = "Project name", Text = project?.Title ?? "", MaxLength = 100 };
        var confirm = await ConfirmAsync(project == null ? "Create project" : "Rename project",
            "Organize Code sessions across repositories.", project == null ? "Create" : "Rename", text);
        if (!confirm || string.IsNullOrWhiteSpace(text.Text)) return null;

        return project?.Id == null
            ? await api.CreateProjectAsync(version, text.Text.Trim())
            : await api.RenameProjectAsync(version, project.Id, text.Text.Trim());
    });

    private async void PinProject(object sender, RoutedEventArgs args)
    {
        if (CurrentProject is { Id.Length: > 0 } project)
            await UpdateProjectsAsync(async (api, version) => await api.PinProjectAsync(version, project.Id, !project.Pinned));
    }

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

    private async void PinCurrent(object sender, RoutedEventArgs args)
    {
        if (detail == null) return;
        var id = detail.Id;
        await UpdateProjectsAsync(async (api, version) => await api.PinSessionAsync(version, id, navigator.Find(id)?.Pinned != true));
    }

    private async void MoveCurrent(object sender, RoutedEventArgs args)
    {
        if (detail == null) return;
        var id = detail.Id;
        await UpdateProjectsAsync(async (api, version) =>
        {
            var selected = navigator.Find(id)?.ProjectId;
            var choices = navigator.Choices.Skip(2).Prepend(new ProjectChoice(null, "No project")).ToArray();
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

    private Task UpdateProjectsAsync(Func<CodeConnection, long, Task<CodeProjects?>> change)
        => GuardedAsync(async () =>
        {
            if (navigator.Projects == null || connection == null || access?.Projects != true) return;
            var result = await change(connection, navigator.Projects.Version);
            if (result == null) return;
            navigator.Load(result);
            RefreshProjects();
        });
}
