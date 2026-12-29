using GaiaCode.Controls;
using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async void ManageRepository(object sender, RoutedEventArgs args)
        => await GuardedAsync(ShowRepositoryAccessAsync);

    private async Task ShowRepositoryAccessAsync()
    {
        var form = new RepositoryAccess(this);
        var dialog = GrantDialog(form);
        await ReviewGrantAsync(form, dialog);
    }

    private ContentDialog GrantDialog(RepositoryAccess form)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Frame.XamlRoot,
            Title = "Local repositories",
            Content = new ScrollViewer { Content = form, MaxHeight = Math.Clamp(Frame.ActualHeight - 250, 180, 630) },
            PrimaryButtonText = "Review",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        dialog.PrimaryButtonClick += (_, click) =>
        {
            if (form.Read().Validate() is not { } error) return;
            click.Cancel = true;
            form.ShowIssue(error);
        };
        return dialog;
    }

    private async Task ReviewGrantAsync(RepositoryAccess form, ContentDialog dialog)
    {
        while (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var command = form.Read();
            var action = command.Revoke ? "Revoke" : "Grant access";
            if (!await ConfirmAsync(action + " on this PC?", Explain(command), action)) continue;
            try
            {
                if (!await command.ExecuteAsync())
                {
                    Warn("The Local Agent did not confirm the change. Check the executable version, configuration and grant before retrying.");
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
            {
                Warn("The Local Agent could not confirm the change. Check the selected executable and private folder.");
                return;
            }

            var message = command.Revoke
                ? "The Local Agent revoked this grant. Remove the matching backend target and refresh sessions. Check any running task before continuing."
                : "The Local Agent saved this grant. Ask your administrator to register the handle and key file privately. Start a dedicated paired agent with --code-config and --allow-root for both the repository and worktree folders. Refresh the repository list when it’s online.";
            await new ContentDialog
            {
                XamlRoot = Frame.XamlRoot,
                Title = command.Revoke ? "Grant revoked" : "Local grant saved",
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = "Done"
            }.ShowAsync();
            return;
        }
    }

    private static string Explain(LocalGrant value)
    {
        var files = $"Run this executable only if you trust the publisher.\n\n{value.Executable}\n\n" +
                    $"Private configuration\n{value.Config}\n\nHandle\n{value.Handle}";
        if (value.Revoke) return files + "\n\nThis removes the local repository grant.";
        var test = value.Check.Length == 0 ? "No Docker check" : $"Check\n{value.Check}\n\nImage\n{value.Image}";
        return $"{files}\n\nRepository\n{value.Repository}\n\nBranch\n{value.Branch}\n\nWorktrees\n{value.Worktrees}\n\n{test}\n\n" +
               "Once registered, authorized sessions can read source and change worktrees. Source excerpts and check results may reach the selected model.";
    }
}
