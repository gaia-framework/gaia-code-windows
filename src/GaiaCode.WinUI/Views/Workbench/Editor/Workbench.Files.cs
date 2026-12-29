using Gaia.Sdk.Code;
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
    private readonly WorkbenchOperation listing = new();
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
        listing.Reset();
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

    private bool CanBrowseFiles => Interactive && !busy && CanSwitchFile && !requiresRefresh;

    private void UpdateFileControls(bool available)
    {
        FileQuery.IsEnabled = RetryFiles.IsEnabled = available;
        var ready = available && !listing.IsPending && !listFailed;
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
        using var pending = listing.Replace(out var cancellation);
        var guarded = busy;
        var query = FileQuery.Text;
        var prior = page;
        BeginFileSearch(query);
        bool Current() => !closed && pending.IsCurrent && connection == peer && session.Id == detail?.Id;
        try
        {
            await cancellation;
            if (!Current()) return;
            if (debounce) await Task.Delay(250, pending.Token);
            var result = await prior.LoadAsync(query, move, (term, cursor, ct) =>
                peer.TreePageAsync(session.Id, term, cursor, FilePage.Size, ct), pending.Token);
            if (!Current()) return;
            DisplayFilePage(result, query, session);
        }
        catch (OperationCanceledException) when (pending.Token.IsCancellationRequested)
        {
            // The next search owns the file list and its status.
        }
        catch (Exception ex) when (FileReadFailure(ex))
        {
            if (!Current()) return;
            if (guarded && FileAccessDenied(ex)) throw;
            await HandleFileReadErrorAsync(ex, move, session.Id, query);
        }
        finally
        {
            if (pending.Finish() && !closed)
                UpdateFileControls(CanBrowseFiles);
        }
    }

    private void BeginFileSearch(string query)
    {
        if (Paths.ItemsSource == null) FilePanel.IsPaneOpen = true;
        listFailed = false;
        FilePageLabel.Text = query.Length == 0 ? "Loading files…" : "Searching…";
        UpdateFileControls(CanBrowseFiles);
    }

    private static bool FileReadFailure(Exception error) =>
        error is HttpRequestException or JsonException or OperationCanceledException or
            GaiaApiException or InvalidDataException or ArgumentException or ObjectDisposedException;

    private static bool FileAccessDenied(Exception error) =>
        error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound };

    private async Task HandleFileReadErrorAsync(Exception error, int move, string session, string query)
    {
        if (error is GaiaApiException { StatusCode: HttpStatusCode.Conflict } && move != 0)
            await ReloadChangedFilesAsync(session, query);
        else if (FileAccessDenied(error))
            await HandleFileAccessErrorAsync(error);
        else
        {
            listFailed = true;
            FilePageLabel.Text = "Couldn’t load files.";
        }
    }

    private void DisplayFilePage(FilePage result, string query, CodeSession session)
    {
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

    private async Task ReloadChangedFilesAsync(string session, string query)
    {
        if (busy)
        {
            listFailed = true;
            FilePageLabel.Text = "Files changed. Reload files.";
            return;
        }
        await LoadFilesAsync();
        if (!closed && detail?.Id == session && !listFailed && FileQuery.Text == query)
            FilePageLabel.Text = $"Files changed · {page.Summary}";
    }

    private async Task HandleFileAccessErrorAsync(Exception ex)
    {
        if (busy)
        {
            // A different action owns the session now. Do not throw into the
            // search event or disconnect while that action is awaiting a reply.
            requiresRefresh = listFailed = true;
            FilePageLabel.Text = "Check access. Refresh the workspace.";
            return;
        }
        await GuardedAsync(() => Task.FromException(ex));
    }

    private void PathInvoked(object sender, ItemClickEventArgs args)
    {
        if (busy || !CanSwitchFile || listing.IsPending || args.ClickedItem is not FileMatch match) return;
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
