using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

public sealed partial class LinkedTasksView
{
    private void RenderGroup()
    {
        GroupPanel.Visibility = model.OffersGroups ? Visibility.Visible : Visibility.Collapsed;
        if (!model.OffersGroups) return;

        GroupPanel.IsEnabled = !model.HasPending;
        var saved = model.GroupSaved;
        var rows = model.GroupRows;
        var choices = model.GroupChoices(ProjectId);
        GroupPanel.Header = saved ? $"Saved check group ({rows.Length})" : "Check a group of tasks";
        GroupHelp.Text = saved
            ? "Resume uses the original requests for unchanged reviews only. Forgetting the group leaves running checks active."
            : "Select 2–8 reviews. Checks run in pairs. No files or instructions are shared.";
        GroupPicker.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
        GroupResults.Visibility = RefreshGroup.Visibility = ForgetGroup.Visibility =
            saved ? Visibility.Visible : Visibility.Collapsed;
        GroupResults.ItemsSource = rows;
        if (saved) GroupPicker.ItemsSource = null;
        else if (GroupPicker.ItemsSource is not LinkedChoice[] previous || !previous.SequenceEqual(choices))
            GroupPicker.ItemsSource = choices;

        GroupStatus.Text = model.GroupMessage;
        if (!saved && choices.Length < 2) GroupStatus.Text = "Choose a project with at least two active reviews.";
        if (!model.AllowsChecks) GroupStatus.Text = "Your current access does not allow running checks.";
        GroupStatus.Visibility = GroupStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        RefreshGroup.IsEnabled = rows.All(row => row.CanOpen);
        UpdateGroupButton();
    }

    private void GroupSelected(object sender, SelectionChangedEventArgs args)
    {
        if (updating || working || model.GroupSaved) return;
        if (GroupPicker.SelectedItems.Count > 8)
        {
            foreach (var item in args.AddedItems.ToArray())
                if (GroupPicker.SelectedItems.Count > 8) GroupPicker.SelectedItems.Remove(item);
            GroupStatus.Text = "Select up to eight tasks.";
            GroupStatus.Visibility = Visibility.Visible;
        }
        else GroupStatus.Visibility = Visibility.Collapsed;
        UpdateGroupButton();
    }

    private void UpdateGroupButton()
    {
        int count = GroupPicker.SelectedItems.Count;
        RunGroup.Content = model.GroupSaved ? "Resume unchanged checks" : $"Run selected checks ({count})";
        RunGroup.IsEnabled = model.AllowsChecks &&
            (model.GroupSaved ? model.GroupRows.All(row => row.CanOpen) : count is >= 2 and <= 8);
    }

    private async void RunSelected(object sender, RoutedEventArgs args)
    {
        if (working || !RunGroup.IsEnabled) return;
        if (model.GroupSaved) await RunAsync(model.ResumeGroupAsync);
        else
        {
            var selected = GroupPicker.SelectedItems.OfType<LinkedChoice>().Select(row => row.Id).ToArray();
            await RunAsync(token => model.StartGroupAsync(selected, token));
        }
    }

    private async void ReadGroup(object sender, RoutedEventArgs args) => await RunAsync(model.RefreshGroupAsync);
    private async void ClearGroup(object sender, RoutedEventArgs args) => await RunAsync(model.ForgetGroupAsync);

    private void OpenGroupTask(object sender, RoutedEventArgs args)
    {
        if (!working && sender is Button { Tag: string id } && model.GroupRows.Any(row => row.Id == id && row.CanOpen))
            Finish(id);
    }
}
