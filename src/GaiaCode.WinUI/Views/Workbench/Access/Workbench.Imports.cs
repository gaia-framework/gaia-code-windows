using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async void ManageGitHub(object sender, RoutedEventArgs args)
        => await GuardedAsync(ManageImportsAsync);

    private async Task ManageImportsAsync()
    {
        if (dirty)
        {
            Warn("Save or discard the open file before managing repositories.");
            return;
        }
        var imported = false;
        var filter = "";
        var title = RepositoryCatalogPanel.CatalogTitle;
        while (!closed && connection is { } peer && access is { CanManageRepositories: true } capabilities)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Frame.XamlRoot, RequestedTheme = Frame.ActualTheme,
                CornerRadius = new CornerRadius(10), Title = title,
                CloseButtonText = "Done", DefaultButton = ContentDialogButton.Close
            };
            var panel = new RepositoryCatalogPanel(dialog, peer.Sessions, capabilities, pairedEndpoint, imported, filter)
            {
                Width = Math.Clamp(Frame.ActualWidth - 98, 255, 456),
                Height = Math.Clamp(Frame.ActualHeight - 255, 218, 358)
            };
            dialog.Content = panel;
            await dialog.ShowAsync();
            if (closed || connection != peer || panel.Selection is not { } source) return;
            imported = panel.ShowImported;
            filter = panel.Filter;
            title = RepositoryCatalogPanel.CatalogTitle;
            if (!await ApproveRepositoryChangeAsync(panel.Action, source)) continue;
            if (closed || connection != peer || !await ReadyToSubmitAsync(peer)) return;
            title = await ApplyRepositoryAsync(peer.Sessions, capabilities, source, panel.Action);
            if (closed || connection != peer) return;
            await RefreshWorkspaceAsync();
            imported = true;
            filter = "";
        }
    }

    private async Task<bool> ApproveRepositoryChangeAsync(RepositoryChange action, CodeGitHubRepository source)
    {
        if (!await ConfirmRepositoryAsync(action, source)) return false;
        if (action == RepositoryChange.Remove && source is CodeManagedRepository saved && saved.TargetId == detail?.TargetId)
            return await MayLeaveAsync();
        return true;
    }

    private Task<bool> ConfirmRepositoryAsync(RepositoryChange action, CodeGitHubRepository source)
    {
        var label = $"{source.Repository} · {source.Branch}";
        return action switch
        {
            RepositoryChange.Remove => ConfirmAsync("Remove this import?",
                $"{label}\n\nSessions that use this import will become unavailable. The GitHub repository will not be deleted.", "Remove"),
            RepositoryChange.Refresh => ConfirmAsync("Refresh repository?",
                $"{label}\n\nFetch the latest source for new tasks. Current worktrees keep their existing files.", "Refresh"),
            _ => ConfirmAsync("Import into Managed Docker?",
                $"{label}\n\nGAIA will copy this {(source.Private ? "private" : "public")} repository to {ServerName.Text} using your GitHub connection. Choose a starting branch when you create a task.", "Import")
        };
    }

    private static async Task<string> ApplyRepositoryAsync(CodeSessionsClient client, CodeCapabilities capabilities,
        CodeGitHubRepository source, RepositoryChange action)
    {
        try
        {
            switch (action)
            {
                case RepositoryChange.Remove:
                    await client.RemoveRepositoryAsync(capabilities, (CodeManagedRepository)source);
                    return "Import removed";
                case RepositoryChange.Refresh:
                    await client.RefreshRepositoryAsync(capabilities, (CodeManagedRepository)source);
                    return "Repository refreshed";
                default:
                    await client.ImportRepositoryAsync(capabilities, source);
                    return "Repository imported";
            }
        }
        catch (Exception error) when (error is HttpRequestException or GaiaApiException or JsonException or OperationCanceledException)
        {
            // The server may have applied the operation. Re-read the list and require a fresh review for any retry.
            return "Update unconfirmed · check imports";
        }
    }
}
