using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private RelatedRepositories? shownRepositories;
    private string? repositoryParent;

    private void UpdateRepositoryList()
    {
        var repositories = ViewModel.Related;
        if (shownRepositories == repositories) return;
        shownRepositories = repositories;
        if (!repositories.Searchable || repositoryParent != detail?.Id) RelatedSearch.Text = "";
        repositoryParent = detail?.Id;
        RelatedSearch.Visibility = Show(repositories.Searchable);
        FilterRepositories();
    }

    private void FilterRelated(object sender, TextChangedEventArgs args) => FilterRepositories();

    private void FilterRepositories()
    {
        var matches = ViewModel.Related.Find(RelatedSearch.Text);
        RelatedRows.ItemsSource = matches;
        NoRelatedMatch.Visibility = Show(matches.Length == 0 && ViewModel.Related.Visible);
    }

    private string? VisibleParent() => detail?.ParentTaskId is { Length: > 0 } id && id != detail.Id &&
        sessions.Any(session => session.Id == id) ? id : null;

    private async void OpenParentConversation(object sender, RoutedEventArgs args)
    {
        if (VisibleParent() is not { } id) return;
        await GuardedAsync(async () =>
        {
            if (await MayLeaveAsync() && VisibleParent() == id) await OpenAsync(id);
        });
    }

    private void OpenRepositories(object sender, RoutedEventArgs args)
    {
        if (!ViewModel.Related.Visible || busy || dirty) return;
        OpenPane(sender, args);
        RelatedGroup.IsExpanded = true;
        if (ViewModel.Related.Searchable) RelatedSearch.Focus(FocusState.Programmatic);
        else RelatedGroup.Focus(FocusState.Programmatic);
    }

    private bool CanOpenRelated(RelatedRepositoryRow row) =>
        !closed && !dirty && !requiresRefresh && access is { Available: true, CanReview: true } &&
        ViewModel.Related.Rows.Contains(row);

    private async void OpenRelatedTask(object sender, RoutedEventArgs args) =>
        await OpenRelatedViewAsync(sender, args, false);

    private async void OpenRelatedChecks(object sender, RoutedEventArgs args) =>
        await OpenRelatedViewAsync(sender, args, true);

    private async Task OpenRelatedViewAsync(object sender, RoutedEventArgs args, bool checks)
    {
        if (sender is not FrameworkElement { DataContext: RelatedRepositoryRow row } || !CanOpenRelated(row)) return;
        if (!row.IsCurrent)
        {
            await GuardedAsync(async () =>
            {
                if (await MayLeaveAsync() && CanOpenRelated(row)) await OpenAsync(row.Id);
            });
        }
        if (closed || detail?.Id != row.Id || busy || dirty) return;
        RelatedGroup.IsExpanded = false;
        if (checks && detail.Review?.Checks?.Length > 0) OpenCheckOutput(sender, args);
        else OpenPane(sender, args);
    }

    private async void OpenRelatedPullRequest(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: RelatedRepositoryRow row } ||
            !row.HasPullRequest || !CanOpenRelated(row) || connection is not { } peer) return;
        await GuardedAsync(async () =>
        {
            // Related summaries omit the destination. Fetch the child under this
            // connection and check the exact repository and PR before navigating.
            var child = await peer.Sessions.GetAsync(row.Id);
            if (connection != peer || !CanOpenRelated(row)) return;
            if (row.VerifiedLink(child) is not { } link)
                Warn("The pull request could not be verified. Refresh the related repositories.");
            else if (!await Launcher.LaunchUriAsync(link))
                Warn("Windows could not open the pull request.");
        });
    }
}
