using System.Collections.ObjectModel;
using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string StaleSessions = "Other sessions may be out of date. Refresh to try again now.";
    private readonly WorkbenchOperation sidebarRead = new();
    private long nextSidebarRead;
    private ObservableCollection<SessionRow> visibleRows = [];

    private void Filter(object sender, TextChangedEventArgs args) => FilterSessions();

    private void ChooseActive(object sender, RoutedEventArgs args)
    {
        AttentionOnly.IsChecked = false;
        Archived.IsChecked = false;
        FilterSessions();
    }

    private void ChooseAttention(object sender, RoutedEventArgs args)
    {
        ActiveOnly.IsChecked = false;
        Archived.IsChecked = false;
        FilterSessions();
    }

    private void ChooseArchive(object sender, RoutedEventArgs args) => FilterSessions();

    private void FilterSessions(bool revealSelection = true)
    {
        if (Sessions == null) return;

        var archived = Archived.IsChecked.GetValueOrDefault();
        if (archived) ActiveOnly.IsChecked = AttentionOnly.IsChecked = false;
        bool? scope = access != null && access.Archive ? archived : null;
        var matches = navigator.Filter(sessions, Search.Text, CurrentProject?.Id, scope).ToArray();
        UpdateSessionFilter(ActiveOnly, "Active", matches.Count(row => row.Session.InProgress));
        UpdateSessionFilter(AttentionOnly, "Needs you", matches.Count(row => row.NeedsAttention));
        var active = ActiveOnly.IsChecked.GetValueOrDefault();
        var attention = AttentionOnly.IsChecked.GetValueOrDefault();
        IEnumerable<SessionRow> filtered = matches;
        if (active) filtered = matches.Where(row => row.Session.InProgress);
        if (attention) filtered = matches.Where(row => row.NeedsAttention);
        if (!active && !attention && !archived && CurrentProject?.Id != "" && string.IsNullOrWhiteSpace(Search.Text))
            filtered = Navigator.GroupConversations(matches, detail?.Id);

        var items = Navigator.DistinguishTitles(filtered);
        if (!revealSelection)
            items = SessionFeed.KeepOrder(visibleRows, items);

        UpdateSessionHeading(items.Length, active, attention, archived);
        DisplaySessions(items, revealSelection);
    }

    private static void UpdateSessionFilter(ToggleButton button, string label, int count)
    {
        button.Visibility = Show(button.IsChecked.GetValueOrDefault() || count > 0);
        button.Content = $"{label} · {count}";
        AutomationProperties.SetName(button, $"{label}, {count} sessions");
    }

    private void UpdateSessionHeading(int count, bool active, bool attention, bool archived)
    {
        var searching = !string.IsNullOrWhiteSpace(Search.Text);
        SessionHeading.Text = count switch
        {
            0 when searching => "No matches",
            0 when active => "No active sessions",
            0 when attention => "No sessions need you",
            0 when archived => "No archived sessions",
            0 when CurrentProject?.Id == "" => "No pinned sessions",
            0 when CurrentProject?.Id != null => "No sessions in this project",
            0 => "No sessions yet",
            _ when searching => $"Search results · {count}",
            _ when archived => $"Archived · {count}",
            _ when active || attention => "Filtered sessions",
            _ when CurrentProject?.Id == "" => $"Pinned · {count}",
            _ => $"Recent · {count}"
        };
    }

    private void DisplaySessions(SessionRow[] items, bool revealSelection)
    {
        if (!SessionFeed.TryRefresh(visibleRows, items))
        {
            visibleRows = new ObservableCollection<SessionRow>(items);
            Sessions.ItemsSource = visibleRows;
        }

        // WinUI selection requires the exact bound object, even for equal records.
        var match = visibleRows.FirstOrDefault(row => row.Session.Id == detail?.Id);
        if (!ReferenceEquals(Sessions.SelectedItem, match)) Sessions.SelectedItem = match;
        if (revealSelection && match != null && !closed) Sessions.ScrollIntoView(match);
    }

    private void ScheduleSidebarRead(int sessionCount)
    {
        // Slow down on large workspaces where one refresh spans many pages.
        nextSidebarRead = Environment.TickCount64 + (sessionCount > 500 ? 60_000 : 15_000);
    }

    // Read one paginated summary list, independent of the open task's detail poll.
    // Never start a timer or download a conversation for each running task.
    private async Task RefreshActiveSessionsAsync(CodeConnection peer)
    {
        if (sidebarRead.IsPending || Environment.TickCount64 < nextSidebarRead ||
            !sessions.Any(session => session.InProgress && session.Id != detail?.Id))
            return;

        using var request = sidebarRead.Start(TimeSpan.FromSeconds(10));
        bool Relevant() => request.IsCurrent && !closed && peer == connection && !busy && !sending;
        try
        {
            var updates = await peer.Sessions.ListAsync(request.Token);
            if (!Relevant()) return;

            ScheduleSidebarRead(updates.Length);
            if (Feedback.Message == StaleSessions) Feedback.IsOpen = false;
            if (ViewModel.UpdateBackgroundSessions(updates)) FilterSessions(revealSelection: false);
        }
        catch (ObjectDisposedException) when (!Relevant())
        {
            // The workspace was disconnected during the read.
        }
        catch (Exception error) when (error is GaiaApiException or HttpRequestException or
            JsonException or OperationCanceledException or InvalidDataException)
        {
            if (Relevant()) await HandleSidebarErrorAsync(error);
        }
    }

    private async Task HandleSidebarErrorAsync(Exception error)
    {
        nextSidebarRead = Environment.TickCount64 + 60_000;
        if (error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
            or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
            await HandleStatusErrorAsync(error);
        else if (!Feedback.IsOpen)
            Warn(StaleSessions);
    }
}
