#if GAIA_SMOKE
using System.Diagnostics;
using System.Text.Json;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public CodeSession[]? SessionLoad { get; set; }
        public int ListReads { get; private set; }
        public int SessionReads { get; private set; }

        private object LoadedSessionReply(string endpoint)
        {
            if (endpoint == "sessions")
            {
                ListReads++;
                return new CodeSessionList(SessionLoad!);
            }

            SessionReads++;
            return SessionLoad!.Single(item => item.Id == endpoint);
        }
    }

    internal async Task<string> VerifyConcurrentSessionsAsync()
    {
        using var fixture = new ToolsFixture { WithQuestions = true, DisabledSpeech = true };
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1320, 860));
        AppWindow.Show(false);

        var elapsed = new List<double>();
        foreach (var count in new[] { 5, 15, 20 })
        {
            var load = Enumerable.Range(1, count).Select(index => new CodeSession(
                $"layout-{index}", $"Review the calendar layout on mobile at {index * 80 + 240} px", "Calendar",
                $"gaia/{index:x8}-8c5f-41aa-811a-ab53f623e79a", "Managed", CalendarModel, "running", 1,
                DateTimeOffset.UtcNow.AddMinutes(-index), TargetId: "managed", Attempt: $"run-{index}")).ToArray();
            fixture.SessionLoad = [.. load, new("finished", "Previous layout", "Calendar",
                "gaia/previous", "Managed", CalendarModel, "review", 1, DateTimeOffset.UtcNow.AddDays(-1))];
            if (connection == null)
            {
                await GuardedAsync(() => ConnectAsync(fixture.Start(), FixtureToken));
                timer.Stop();
                await AwaitVoiceAsync(() => callPanel?.HistoryDisabledByServer is true, "Detect disabled voice history");
            }
            else
            {
                ViewModel.ReplaceSessions(await connection.Sessions.ListAsync());
                FilterSessions();
                await OpenAsync(load[0].Id);
            }

            await CheckActiveListAsync(fixture, load, elapsed);
        }

        Ensure(fixture.ArchiveRequests == 1 && callPanel == null && VoiceHistory.Visibility == Visibility.Collapsed);
        await DisconnectAsync();
        await VerifyLegacyArchiveAsync(fixture.SessionLoad!);
        Ensure(!sidebarRead.IsPending && visibleRows.Count == 0);
        elapsed.Sort();
        return $"PASS WinUI 5, 15 and 20 concurrent fixture tasks, {elapsed.Count} batched updates, " +
            $"summary list p95 {elapsed[(int)(elapsed.Count * 0.95)]:F1} ms, max {elapsed[^1]:F1} ms";
    }

    private async Task VerifyLegacyArchiveAsync(CodeSession[] tasks)
    {
        using var legacy = new ToolsFixture { WithQuestions = true, LegacyArchive = true, SessionLoad = tasks };
        await GuardedAsync(() => ConnectAsync(legacy.Start(), FixtureToken));
        timer.Stop();
        await AwaitVoiceAsync(() => callPanel?.HistoryUnavailable is true, "First task has no archive");
        await OpenAsync(tasks.First(task => task.Id != detail!.Id).Id);
        await AwaitVoiceAsync(() => callPanel?.FindName("Transcript") is ListView { Items.Count: 1 },
            "Load a saved call despite an empty catalog and an earlier task's 404");
        Ensure(legacy.ArchiveRequests == 2 && VoiceHistory.Visibility == Visibility.Visible);
        await DisconnectAsync();
    }

    private async Task CheckActiveListAsync(ToolsFixture fixture, CodeSession[] load, List<double> elapsed)
    {
        var peer = connection!;
        Ensure(ActiveOnly.Visibility == Visibility.Visible && visibleRows.Count == load.Length + 1);
        ActiveOnly.IsChecked = true;
        ChooseActive(ActiveOnly, new RoutedEventArgs());
        Ensure(visibleRows.Count == load.Length && visibleRows.All(row => row.Session.InProgress));

        Ensure(visibleRows.Select(row => row.SidebarStamp).Distinct().Count() == load.Length);
        Ensure(visibleRows.All(row => row.SidebarStamp == row.Branch[..13] && row.Details.Contains(row.Title)));
        await AwaitVoiceAsync(() => Search.IsLoaded && Search.ActualWidth > 0, "Load session search");
        Search.Text = load[0].Title;
        await AwaitVoiceAsync(() => visibleRows.Count == 1 && visibleRows[0].Session.Id == load[0].Id,
            "Filter active sessions");
        Ensure(visibleRows[0].Reference == null);
        Search.Text = "";
        await AwaitVoiceAsync(() => visibleRows.Count == load.Length, "Clear search");

        await OpenAsync(load[^1].Id);
        Ensure(PendingActivity.Visibility == Visibility.Visible && PendingActivity.Text == "Working…");
        Ensure(Prompt.Visibility == Visibility.Visible && Prompt.IsEnabled);
        await Task.Delay(150);
        var viewport = Descendants<ScrollViewer>(Sessions).First();
        if (load.Length == 20)
        {
            Ensure(viewport.ScrollableHeight > 0);
            viewport.ChangeView(null, 0, null, true);
            await Task.Delay(150);
        }

        var selected = detail;
        var source = Sessions.ItemsSource;
        var detailReads = fixture.SessionReads;
        var listReads = fixture.ListReads;
        const string draft = "Preserve this draft during refresh";
        Prompt.Text = draft;
        for (var pass = 0; pass < 10; pass++)
        {
            var updated = await Task.WhenAll(load.Select((session, index) => InspectFixtureAsync(session, index, pass)));
            fixture.SessionLoad = [.. updated, fixture.SessionLoad![^1]];
            nextSidebarRead = 0;
            var start = Stopwatch.GetTimestamp();
            await Task.WhenAll(RefreshActiveSessionsAsync(peer), RefreshActiveSessionsAsync(peer));
            await RefreshActiveSessionsAsync(peer);
            elapsed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            listReads++;
            Ensure(fixture.ListReads == listReads && fixture.SessionReads == detailReads);
            Ensure(ReferenceEquals(source, Sessions.ItemsSource));
            Ensure(Prompt.Text == draft && ReferenceEquals(selected, detail));
            Ensure(Sessions.SelectedItem is SessionRow row && row.Session.Id == selected!.Id);
            Ensure(visibleRows.All(row => row.Session.Id == selected!.Id || row.Session.Version == pass + 2));
        }

        if (load.Length == 20)
        {
            await Task.Delay(150);
            Ensure(viewport.VerticalOffset < 2);
            Ensure(visibleRows[0].Session.Id == load[0].Id);
            await CaptureActiveListAsync();
        }

        Prompt.Text = "";
        Archived.IsChecked = true;
        ChooseArchive(Archived, new RoutedEventArgs());
        Ensure(ActiveOnly.IsChecked is false && visibleRows.Count == 0);
        Accept(selected! with { Version = 12 });
        Ensure(Archived.IsChecked is true && visibleRows.Count == 0);
        ActiveOnly.IsChecked = true;
        ChooseActive(ActiveOnly, new RoutedEventArgs());
        Ensure(Archived.IsChecked is false && visibleRows.Count == load.Length);

        fixture.SessionLoad = [.. fixture.SessionLoad!.Select(session => session with { State = "review", Version = 20 })];
        nextSidebarRead = 0;
        await RefreshActiveSessionsAsync(peer);
        Ensure(visibleRows.Count == 1 && visibleRows[0].Session.Id == selected!.Id);
        await OpenAsync(selected!.Id);
        Ensure(visibleRows.Count == 0 && ActiveOnly.Visibility == Visibility.Visible);
        Ensure(PendingActivity.Visibility == Visibility.Collapsed);
        ActiveOnly.IsChecked = false;
        ChooseActive(ActiveOnly, new RoutedEventArgs());
        Ensure(visibleRows.Count == load.Length + 1 && ActiveOnly.Visibility == Visibility.Collapsed);
    }

    private static async Task<CodeSession> InspectFixtureAsync(CodeSession session, int index, int pass)
    {
        await using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "calendar.json"));
        using var snapshot = await JsonDocument.ParseAsync(file).ConfigureAwait(false);
        Ensure(snapshot.RootElement.GetProperty("repository").GetString() == session.Repository);
        // All run updates land out of their original recency order.
        var at = DateTimeOffset.UtcNow.AddSeconds(index - 30);
        return session with { Version = pass + 2, UpdatedAt = at };
    }

    private async Task CaptureActiveListAsync()
    {
        await CaptureAsync("sessions-active", ElementTheme.Dark);
        await VerifySidebarFiltersAsync();
        var scale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(420 * scale), (int)(680 * scale)));
        await Task.Delay(250);
        Workspace.IsPaneOpen = true;
        await CaptureAsync("sessions-compact", ElementTheme.Light);
        await VerifyShortSidebarAsync(scale);
    }

    private async Task VerifyShortSidebarAsync(double scale)
    {
        var previous = navigator.Projects;
        navigator.Load(new([new("team", "Team calendar", true), new("plan", "Plan", false),
            new("mobile", "Mobile", false), new("web", "Web", false), new("desktop", "Desktop", false)], [], 3));
        RefreshProjects();
        AppWindow.ResizeClient(new((int)(840 * scale), (int)(412 * scale)));
        await AwaitVoiceAsync(() => SidebarViewport.ActualHeight < 380, "Resize the sidebar");
        Workspace.IsPaneOpen = true;
        await AwaitVoiceAsync(() => Workspace.IsPaneOpen && Project.Items.Count == 5 && SidebarViewport.ScrollableHeight > 0 &&
            Sessions.ActualHeight >= 140, "Keep recent sessions reachable below project filters");
        SidebarViewport.ChangeView(null, SidebarViewport.ScrollableHeight, null, true);
        await Task.Delay(250);
        Ensure(Workspace.IsPaneOpen && SidebarViewport.VerticalOffset > 0);
        await CaptureAsync("sessions-short", ElementTheme.Light);
        navigator.Load(previous);
        RefreshProjects();
    }

    private async Task VerifySidebarFiltersAsync()
    {
        var selected = detail;
        SessionFilter.SelectedIndex = 1;
        Ensure(CurrentProject?.Id == "" && visibleRows.Count == 0);
        await CaptureAsync("sessions-pinned", ElementTheme.Dark);
        Project.SelectedIndex = 0;
        Ensure(SessionFilter.SelectedIndex == -1 && CurrentProject?.Id == "team");
        await CaptureAsync("sessions-project", ElementTheme.Light);
        SessionFilter.SelectedIndex = 0;
        Ensure(Project.SelectedIndex == -1 && visibleRows.Count == 20 && ReferenceEquals(selected, detail));
        await VerifySessionSearchAsync();
    }

    private async Task VerifySessionSearchAsync()
    {
        var previous = navigator.Projects;
        var original = sessions.ToArray();
        var selected = detail!;
        var task = original.First(item => item.Id != selected.Id);
        var waiting = task with { Question = new("q", "Show weekends?", []), Version = task.Version + 1 };
        ViewModel.ReplaceSessions([waiting, .. original.Where(item => item.Id != task.Id)]);
        navigator.Load(new([new("team", "Team calendar", true)], [new(task.Id, true, "team")], 2));
        RefreshProjects();
        AttentionOnly.IsChecked = true;
        ChooseAttention(AttentionOnly, new RoutedEventArgs());
        Ensure(visibleRows.Single().Session.Id == task.Id && ActiveOnly.IsChecked is false);
        Ensure(Sessions.SelectedItem == null && ReferenceEquals(selected, detail));
        await CaptureAsync("sessions-needs-you", ElementTheme.Dark);

        Project.SelectedIndex = 0;
        ToggleProjectList(ToggleProjects, new RoutedEventArgs());
        Ensure(ProjectTitle.Text == "Team calendar");
        Search.Text = $"#{task.Id}";
        await AwaitVoiceAsync(() => SessionHeading.Text == "Search results · 1", "Search for a session by ID");
        Ensure(visibleRows.Single().Pinned);
        Search.Text = "missing";
        await AwaitVoiceAsync(() => visibleRows.Count == 0, "Hide the selected session");
        Ensure(AttentionOnly.Visibility == Visibility.Visible);
        Search.Text = "team calendar";
        await AwaitVoiceAsync(() => visibleRows.Count == 1, "Search by project");
        await CaptureAsync("sessions-project-search", ElementTheme.Light);
        Search.Text = "";
        await AwaitVoiceAsync(() => SessionHeading.Text == "Filtered sessions", "Return to project");
        Ensure(CurrentProject?.Id == "team" && ReferenceEquals(selected, detail));
        ToggleProjectList(ToggleProjects, new RoutedEventArgs());
        Ensure(ProjectTitle.Text == "Projects");
        SelectAllSessions();
        Ensure(Sessions.SelectedItem is SessionRow row && row.Session.Id == selected.Id);

        navigator.Load(previous);
        ViewModel.ReplaceSessions(original);
        RefreshProjects();
        ActiveOnly.IsChecked = true;
        ChooseActive(ActiveOnly, new RoutedEventArgs());
    }
}
#endif
