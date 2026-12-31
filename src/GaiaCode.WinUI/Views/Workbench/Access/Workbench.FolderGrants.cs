using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async Task<bool> ReviewFolderAsync(LocalGrant command)
    {
        var scan = $"Run this executable only if you trust the publisher.\n\n{command.Executable}\n\n" +
            $"Parent folder\n{command.Repository}\n\nPrivate configuration\n{command.Config}\n\n" +
            "The Local Agent will preview the repositories on this PC. This step does not change grants.";
        if (!await ConfirmAsync("Preview folder access?", scan, "Preview")) return false;
        var preview = await command.InspectFolderAsync();
        if (closed) return true;
        if (preview == null)
        {
            Warn("No valid folder preview was returned. Check the paths and use a Local Agent with folder access support.");
            return true;
        }
        if (!preview.CanApply)
        {
            await ShowFolderReportAsync("No changes available", preview);
            return false;
        }
        var action = command.Revoke ? "Revoke access" : "Grant access";
        var count = preview.ChangeCount == 1 ? "1 repository" : $"{preview.ChangeCount} repositories";
        var title = command.Revoke ? $"Revoke access to {count}?" : $"Grant access to {count}?";
        if (!await ConfirmAsync(title, DescribeFolder(command, preview), action)) return false;
        var result = await command.InspectFolderAsync(preview);
        if (closed) return true;
        if (result == null)
            Warn("The Local Agent did not confirm the changes. Review the folder again before retrying.");
        else
            await ShowFolderReportAsync("Local repository access", result);
        return true;
    }

    private static string DescribeFolder(LocalGrant command, FolderReport preview)
    {
        var check = command.Check.Length > 0 ? $"\n\nShared check\n{command.Check}\n{command.Image}" : "\n\nNo Docker check";
        var explanation = command.Revoke
            ? "Revoke only the grants created through this folder. Individual grants stay in place."
            : "Authorized sessions can read source and change worktrees. Source and check results may reach your model. " +
              "GitHub export stays off for new grants.\n\nWorktrees\n" + command.Worktrees + check;
        return $"{explanation}\n\n{DescribeRepositories(preview)}";
    }

    private static string DescribeRepositories(FolderReport report)
    {
        var rows = report.Repositories.Select(item =>
            $"{Path.GetRelativePath(report.Folder, item.Repository)} · {item.Status}{(item.Owned ? " (folder grant)" : "")}" +
            (item.Branch is { Length: > 0 } ? $" · {item.Branch}" : "") +
            (item.Reason is { Length: > 0 } ? $"\n{item.Reason}" : ""));
        return $"Parent folder\n{report.Folder}\n\n" + (report.Repositories.Length == 0 ? "No repositories found." : string.Join("\n\n", rows));
    }

    private async Task ShowFolderReportAsync(string title, FolderReport report)
    {
        var revoke = report.Operation == "revoke";
        var instructions = revoke ? "Review active tasks, disconnect the Local Agent and refresh your repository list. " +
            "Ask your administrator to retire any manually linked repositories." :
            "Keep this private configuration on this PC. Use a separate file for individual grants.";
        if (!revoke && (report.Applied || report.Repositories.Any(row => row.Owned)))
            instructions += "\n\nIn the Local Agent tray, choose Connect device and select this configuration. " +
                "Review the repositories and choose Register approved repositories only if you trust the server. " +
                "Your server administrator must approve this device. Then refresh the repository list in GAIA Code.";
        var content = new TextBlock
        {
            Text = DescribeRepositories(report) + "\n\n" + instructions,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };
        await ReadDialog(title, content).ShowAsync();
    }
}
