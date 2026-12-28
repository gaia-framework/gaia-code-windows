using GaiaCode.Controls;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async void LinkedClick(object sender, RoutedEventArgs args)
    {
        if (dirty || requiresRefresh || connection is not { } peer ||
            access is not { Available: true, Projects: true, CanReview: true } capabilities) return;

        await GuardedAsync(async () =>
        {
            var organization = await peer.ProjectsAsync();
            var tasks = await peer.Sessions.ListAsync();
            if (closed || connection != peer) return;
            var model = new LinkedTasksViewModel(new LinkedTasksClient(peer.Sessions), capabilities, organization, tasks);
            var linked = new LinkedTasksView(model, detail?.Id);
            var visible = Frame.Children.Where(child => child.Visibility == Visibility.Visible).ToArray();
            foreach (var child in visible) child.Visibility = Visibility.Collapsed;
            Grid.SetRowSpan(linked, 3);
            Frame.Children.Add(linked);
            var expiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            expiry.Tick += (_, _) =>
            {
                if (closed || connection != peer || peer.ExpiresAt <= DateTimeOffset.UtcNow) linked.Expire();
            };
            string? selected;
            try
            {
                expiry.Start();
                selected = await linked.Completion;
            }
            finally
            {
                expiry.Stop();
                Frame.Children.Remove(linked);
                foreach (var child in visible) child.Visibility = Visibility.Visible;
            }
            if (closed || connection != peer) return;
            if (linked.Unauthorized || peer.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                await ExpireAsync();
                return;
            }
            if (model.NeedsRefresh || selected == detail?.Id && selected != null)
                await RefreshWorkspaceAsync();
            if (selected != null && selected != detail?.Id && connection == peer && await MayLeaveAsync())
                await OpenAsync(selected);
        });
    }
}
