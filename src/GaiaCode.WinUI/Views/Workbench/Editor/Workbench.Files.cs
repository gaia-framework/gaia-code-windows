using GaiaCode.Models;
using System.Net;
using System.Text.Json;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private FilePage page = new();
    private CancellationTokenSource? listing;
    private bool settingPaths;
    private bool listFailed;

    private void UpdateFileBrowser()
    {
        var label = FilePanel.IsPaneOpen ? "Hide file tree" : "Show file tree";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Browse, label);
        ToolTipService.SetToolTip(Browse, label);
        bool covered = FilePanel.IsPaneOpen && FilePanel.DisplayMode == SplitViewDisplayMode.Overlay;
        Source.PlaceholderText = opened == null && !covered ? "Select a file to view its contents." : "";
    }

    private void FitEditorActions(object sender, SizeChangedEventArgs args)
    {
        var stacked = args.NewSize.Width < 500;
        RunFileLabel.Visibility = Show(!stacked);
        Grid.SetColumnSpan(FileStatus, stacked ? 4 : 1);
        Grid.SetRow(Merge, stacked ? 1 : 0);
        Grid.SetRow(Discard, stacked ? 1 : 0);
        Grid.SetRow(Save, stacked ? 1 : 0);
        FileStatus.Margin = new Thickness(0, 0, 0, stacked ? 6 : 0);
    }

    private void ClearListing()
    {
        listing?.Cancel();
        listing = null;
        page = new();
        listFailed = false;
        settingPaths = true;
        try
        {
            FileQuery.Text = "";
            FileTree.RootNodes.Clear();
            FileMatches.ItemsSource = null;
            Paths.ItemsSource = null;
            Paths.PlaceholderText = "Select a workspace file";
            ToolTipService.SetToolTip(Paths, null);
            FilePageLabel.Text = "";
        }
        finally { settingPaths = false; }
    }

    private void UpdateFileControls(bool available)
    {
        FileQuery.IsEnabled = RetryFiles.IsEnabled = available;
        var ready = available && listing == null && !listFailed;
        FileMatches.IsEnabled = FileTree.IsEnabled = Paths.IsEnabled = ready;
        RetryFiles.Visibility = Show(listFailed);
        EarlierFiles.Visibility = LaterFiles.Visibility = Show(!listFailed && (page.HasPrevious || page.HasNext));
        EarlierFiles.IsEnabled = ready && page.HasPrevious;
        LaterFiles.IsEnabled = ready && page.HasNext;
    }

    private async void SearchPaths(object sender, TextChangedEventArgs args)
    {
        if (!busy && !settingPaths && CanSwitchFile && !closed && detail != null)
            await LoadFilesAsync(debounce: true);
    }

    private async void PreviousPaths(object sender, RoutedEventArgs args) => await LoadFilesAsync(-1);
    private async void NextPaths(object sender, RoutedEventArgs args) => await LoadFilesAsync(1);
    private async void RetryPaths(object sender, RoutedEventArgs args) => await LoadFilesAsync();

    private async Task LoadFilesAsync(int move = 0, bool debounce = false)
    {
        if (!Interactive || connection is not { } peer || detail is not { } session || closed) return;
        var previous = listing;
        using var pending = new CancellationTokenSource();
        listing = pending;
        var guarded = busy;
        var query = FileQuery.Text;
        var prior = page;
        var reveal = Paths.ItemsSource == null;
        if (reveal) FilePanel.IsPaneOpen = true;
        listFailed = false;
        FilePageLabel.Text = query.Length == 0 ? "Loading files…" : "Searching…";
        UpdateFileControls(!busy && CanSwitchFile && !requiresRefresh);
        bool Current() => !closed && pending == listing && connection == peer && session.Id == detail?.Id;
        try
        {
            if (previous != null) await previous.CancelAsync();
            if (!Current()) return;
            if (debounce) await Task.Delay(250, pending.Token);
            var result = await prior.LoadAsync(query, move, (term, cursor, ct) =>
                peer.TreePageAsync(session.Id, term, cursor, FilePage.Size, ct), pending.Token);
            if (!Current()) return;
            if (!Interactive || detail?.Version != session.Version)
            {
                listFailed = true;
                FilePageLabel.Text = "Workspace changed. Reload files.";
                return;
            }
            page = result;
            settingPaths = true;
            try
            {
                Paths.ItemsSource = result.Files;
                Paths.SelectedItem = opened != null && result.Files.Contains(opened.Path) ? opened.Path : null;
                FileTree.RootNodes.Clear();
                FileTree.Visibility = Show(query.Length == 0);
                FileMatches.Visibility = Show(query.Length != 0);
                FileMatches.ItemsSource = result.Matches;
                foreach (var item in result.Roots) FileTree.RootNodes.Add(Node(item));
                FilePageLabel.Text = result.Summary;
            }
            finally { settingPaths = false; }
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (GaiaApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict && move != 0)
        {
            if (!Current()) return;
            if (busy)
            {
                listFailed = true;
                FilePageLabel.Text = "Files changed. Reload files.";
                return;
            }
            await LoadFilesAsync();
            if (!closed && detail?.Id == session.Id && !listFailed && FileQuery.Text == query)
                FilePageLabel.Text = $"Files changed · {page.Summary}";
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or
            GaiaApiException or InvalidDataException or ArgumentException or ObjectDisposedException)
        {
            if (!Current()) return;
            if (ex is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound })
            {
                if (guarded) throw;
                if (busy)
                {
                    // A different action owns the session now. Do not throw into the
                    // search event or disconnect while that action is awaiting a reply.
                    requiresRefresh = listFailed = true;
                    FilePageLabel.Text = "Check access. Refresh the workspace.";
                    return;
                }
                await GuardedAsync(() => Task.FromException(ex));
                return;
            }
            listFailed = true;
            FilePageLabel.Text = "Couldn’t load files.";
        }
        finally
        {
            if (listing == pending)
            {
                listing = null;
                if (!closed) UpdateFileControls(Interactive && !busy && CanSwitchFile && !requiresRefresh);
            }
        }
    }

    private void PathInvoked(object sender, ItemClickEventArgs args)
    {
        if (busy || !CanSwitchFile || listing != null || args.ClickedItem is not FileMatch match) return;
        if (FilePanel.DisplayMode == SplitViewDisplayMode.Overlay) FilePanel.IsPaneOpen = false;
        Paths.SelectedItem = match.Path;
    }

    private async Task<bool> RestoreFileAsync(string path, string? fragment = null)
    {
        // A file from another page may still be authorized. Read it by its exact path,
        // preserving any unsaved draft if it has disappeared or its revision changed.
        try
        {
            await ReadFileAsync(path, fragment);
            if (opened?.Path == path && Paths.Items.Contains(path)) Paths.SelectedItem = path;
            if (FilePanel.DisplayMode == SplitViewDisplayMode.Overlay) FilePanel.IsPaneOpen = false;
            return opened?.Path == path;
        }
        catch (GaiaApiException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            FileStatus.Text = opened == null ? "That file is no longer available."
                : "Requested file is no longer available. Previous file kept open.";
            return false;
        }
    }
}
