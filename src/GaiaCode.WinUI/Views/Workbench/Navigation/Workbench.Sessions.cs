using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string StaleSessions = "Other sessions may be out of date. Refresh to try again now.";
    private readonly WorkbenchOperation sidebarRead = new();
    private long nextSidebarRead;
    private SessionRow[] visibleRows = [];
    private List<SessionGroup> visibleGroups = [];

    private void Filter(object sender, TextChangedEventArgs args) => FilterSessions();

    private void ChooseActive(object sender, RoutedEventArgs args)
    {
        Archived.IsChecked = false;
        FilterSessions();
    }

    private void ChooseArchive(object sender, RoutedEventArgs args) => FilterSessions();

    private void FilterSessions(bool revealSelection = true)
    {
        if (Sessions == null) return;

        var archived = Archived.IsChecked.GetValueOrDefault();
        if (archived) ActiveOnly.IsChecked = false;
        bool? scope = access != null && access.Archive ? archived : null;
        var matches = navigator.Filter(sessions, Search.Text, CurrentProject?.Id, scope).ToArray();
        var active = matches.Count(row => row.Session.InProgress);
        var filter = ActiveOnly.IsChecked.GetValueOrDefault();
        ActiveOnly.Visibility = Show(filter || active != 0);
        ActiveOnly.Content = $"Active · {active}";
        AutomationProperties.SetName(ActiveOnly, $"Show active sessions, {active} available");

        // Filter before grouping so a hidden first row never removes a section label.
        var items = navigator.Sections(filter ? matches.Where(row => row.Session.InProgress) : matches).ToArray();
        if (!revealSelection)
            items = SessionGroup.KeepOrder(visibleRows, items);

        SessionHeading.Text = items.Length switch
        {
            0 when Search.Text.Length > 0 => "No matches",
            0 when filter => "None active",
            0 when archived => "No archived sessions",
            0 when CurrentProject?.Id == "" => "No pinned sessions",
            0 => "No sessions yet",
            _ when archived => $"{items.Length} archived",
            1 => "1 session",
            _ => $"{items.Length} sessions"
        };
        DisplaySessions(items, revealSelection);
    }

    private void DisplaySessions(SessionRow[] items, bool revealSelection)
    {
        if (!SessionGroup.TryRefresh(visibleGroups, items))
        {
            visibleGroups = SessionGroup.FromRows(items);
            var source = new CollectionViewSource
            {
                IsSourceGrouped = true,
                ItemsPath = new PropertyPath(nameof(SessionGroup.Rows)),
                Source = visibleGroups
            };
            Sessions.ItemsSource = source.View;
        }

        visibleRows = items;

        // WinUI selection requires the exact bound object, even for equal records.
        var match = visibleGroups.SelectMany(group => group.Rows).FirstOrDefault(row => row.Session.Id == detail?.Id);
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
