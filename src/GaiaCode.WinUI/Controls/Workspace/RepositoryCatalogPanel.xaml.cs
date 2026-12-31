using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using GaiaCode.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Controls;

internal enum RepositoryChange { Import, Refresh, Remove }

/// <summary>Browse GitHub with the paired account. Only the parent can confirm and submit a change.</summary>
public sealed partial class RepositoryCatalogPanel : UserControl
{
    internal const string CatalogTitle = "GitHub repositories";
    private readonly WorkbenchOperation reads = new();
    private readonly CodeSessionsClient client;
    private readonly CodeCapabilities access;
    private readonly ContentDialog dialog;
    private CodeRepositoryCatalog? listing;
    private bool ready;
    internal RepositoryChange Action { get; private set; }
    internal CodeGitHubRepository? Selection { get; private set; }
    internal bool ShowImported { get; private set; }
    internal string Filter { get; private set; }

    internal RepositoryCatalogPanel(ContentDialog owner, CodeSessionsClient client, CodeCapabilities access,
        string endpoint, bool imported, string filter)
    {
        InitializeComponent();
        this.client = client;
        this.access = access;
        dialog = owner;
        GitHub.NavigateUri = CheckoutSettings.GitHubSettings(endpoint);
        GitHub.Visibility = GitHub.NavigateUri == null ? Visibility.Collapsed : Visibility.Visible;
        ShowImported = imported;
        Tabs.SelectedItem = imported ? Imports : Browse;
        Filter = Search.Text = filter;
        dialog.Opened += async (_, _) => { ready = true; await LoadAsync(1); };
        dialog.Closed += (_, _) => { ready = false; reads.Reset(); };
    }

    private async void ChangePage(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!ready) return;
        ready = false;
        dialog.Title = CatalogTitle;
        ShowImported = sender.SelectedItem == Imports;
        Filter = Search.Text = "";
        ready = true;
        if (ShowImported && listing != null) Display(listing);
        else await LoadAsync(1);
    }

    private async void ReloadClick(object sender, RoutedEventArgs args)
    {
        dialog.Title = CatalogTitle;
        await LoadAsync(1);
    }
    private async void NextClick(object sender, RoutedEventArgs args) => await LoadAsync((listing?.Page ?? 0) + 1);
    private async void PreviousClick(object sender, RoutedEventArgs args) => await LoadAsync((listing?.Page ?? 2) - 1);

    private async void SearchChanged(object sender, TextChangedEventArgs args)
    {
        if (!ready) return;
        dialog.Title = CatalogTitle;
        Filter = Search.Text;
        if (ShowImported && listing != null) Display(listing);
        else await LoadAsync(1, delayed: true);
    }

    private async Task LoadAsync(int page, bool delayed = false)
    {
        if (!ready) return;
        using var read = reads.Replace(out var previous);
        Rows.Children.Clear();
        listing = null;
        Empty.Visibility = Pages.Visibility = Status.Visibility = Visibility.Collapsed;
        CatalogProgress.Visibility = Visibility.Visible;
        try
        {
            await previous;
            if (delayed) await Task.Delay(320, read.Token);
            var data = await client.GitHubRepositoriesAsync(access, ShowImported ? null : Filter, page, read.Token);
            if (read.IsCurrent) Display(data);
        }
        catch (Exception error) when (error is OperationCanceledException or GaiaApiException or HttpRequestException or JsonException)
        {
            if (!read.IsCurrent) return;
            Status.Text = "Couldn’t load repositories. Check the GitHub connection and reload.";
        }
        finally
        {
            if (read.Finish())
            {
                CatalogProgress.Visibility = Visibility.Collapsed;
                Status.Visibility = Visibility.Visible;
            }
        }
    }

    private void Display(CodeRepositoryCatalog data)
    {
        listing = data;
        Rows.Children.Clear();
        Scroller.ChangeView(null, 0, null, true);
        var full = data.Imported.Length >= data.Limit;
        var total = $"{data.Imported.Length} of {data.Limit} imported";
        Status.Text = !data.Connected ? total + " · GitHub disconnected" : total + " · Managed Docker";
        Pages.Visibility = !ShowImported && data.Connected && (data.Page > 1 || data.HasMore) ? Visibility.Visible : Visibility.Collapsed;
        Previous.IsEnabled = data.Page > 1;
        Next.IsEnabled = data.HasMore && data.Page < 1000;
        Page.Text = $"Page {data.Page}";
        PopulateRows(data, full);
        Empty.Text = CatalogNote(data, full);
        Empty.Visibility = Empty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PopulateRows(CodeRepositoryCatalog data, bool full)
    {
        if (ShowImported)
        {
            foreach (var item in data.Imported.Where(item => item.Repository.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase)))
                AddRepository(item, data.Connected, false);
        }
        else if (data.Connected)
        {
            var ids = data.Imported.Select(item => item.RepositoryId).ToHashSet(StringComparer.Ordinal);
            foreach (var item in data.Available)
                AddRepository(item, !full, ids.Contains(item.RepositoryId));
        }

    }

    private string CatalogNote(CodeRepositoryCatalog data, bool full)
    {
        if (!data.Connected) return "Connect GitHub in GAIA Assistant, then reload here. You can still remove imported repositories.";
        if (full && !ShowImported) return "Remove an import before adding another repository.";
        if (Rows.Children.Count > 0) return "";
        if (!string.IsNullOrWhiteSpace(Filter)) return "No matching repositories. Try another name.";
        if (ShowImported) return "No repositories imported yet. Choose From GitHub to add one.";
        return data.Imported.Length > 0 ? "No more repositories to import." :
            "No repositories available. Check which repositories GAIA can access in GitHub settings.";
    }

    private void AddRepository(CodeGitHubRepository item, bool enabled, bool imported)
    {
        var details = $"{(item.Private ? "Private" : "Public")} · {item.Branch}";
        var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 8, 0, 10), BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = Divider.BorderBrush };
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var labels = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(buttons, 1);
        if (item is CodeManagedRepository saved)
        {
            details += $" · {saved.Revision[..8]}";
            ToolTipService.SetToolTip(labels, $"Last updated {saved.UpdatedAt.ToLocalTime():g}");
            buttons.Children.Add(Command(item, RepositoryChange.Refresh, "Refresh", enabled));
            buttons.Children.Add(Command(item, RepositoryChange.Remove, "Remove", true));
        }
        else if (imported) buttons.Children.Add(new TextBlock { Text = "Imported" });
        else buttons.Children.Add(Command(item, RepositoryChange.Import, "Import", enabled));

        labels.Children.Add(new TextBlock { Text = item.Repository, TextWrapping = TextWrapping.Wrap,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        labels.Children.Add(new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap,
            FontSize = 12, Foreground = Status.Foreground });
        row.Children.Add(labels);
        row.Children.Add(buttons);
        Rows.Children.Add(row);
    }

    private Button Command(CodeGitHubRepository source, RepositoryChange action, string caption, bool enabled)
    {
        var button = new Button { Content = caption, IsEnabled = enabled, Tag = source };
        AutomationProperties.SetName(button, $"{caption} {source.Repository}");
        button.Click += (_, _) =>
        {
            if (reads.IsPending || !ready) return;
            Selection = source;
            Action = action;
            dialog.Hide();
        };
        return button;
    }
}
