using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.ViewModels;
using System.Net;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private bool HasLocalWorktree => Interactive && detail?.TargetId is { } id &&
        access?.Targets?.Any(item => item.Local && item.Id == id) is true;

    private bool stale;
    private bool agentOffline;

    private async void CheckLocal(object sender, RoutedEventArgs args)
        => await GuardedAsync(VerifyLocalAsync);

    private void ResetLocalStatus()
    {
        stale = agentOffline = false;
        Recovered();
        WorkspaceWarning.IsOpen = false;
        CheckWorkspace.Content = "Verify";
    }

    private void SetWorkspaceStatus(bool? current)
    {
        stale = current is not true;
        agentOffline = current == null;
        if (agentOffline) retryRead.Fail(Environment.TickCount64);
        else Recovered();
        WorkspaceWarning.Title = current == null ? "Local Agent unavailable" : "The worktree has changed";
        WorkspaceWarning.Message = current == null
            ? "Showing the last review. Retrying automatically. Check the paired device if the agent stays offline."
            : "This review no longer matches the files. Rerun checks and review the updated changes before committing.";
        WorkspaceWarning.IsOpen = stale;
        CheckWorkspace.Content = stale ? "Retry" : $"Verified {DateTime.Now:t}";
        UpdateControls();
    }

    private async Task VerifyLocalAsync()
    {
        if (connection == null || !HasLocalWorktree || detail == null || access?.WorktreeStatus is not true) return;
        try
        {
            SetWorkspaceStatus(await connection.IsWorktreeCurrentAsync(detail));
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            SetWorkspaceStatus(null);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            SetWorkspaceStatus(false);
        }
    }

    private static string DescribeBranch(CodeTarget target, CodeRepositoryStatus snapshot, string? model, string? workspace)
    {
        var check = snapshot.Check ? "A repository check is configured." : "No repository check is configured.";
        var dirtyPaths = snapshot.Changed switch
        {
            0 => "The original checkout is clean.",
            1 => "1 uncommitted change stays in the original checkout.",
            _ => $"{snapshot.Changed} uncommitted changes stay in the original checkout."
        };
        var examples = snapshot.Paths.Length == 0 ? "" : "\n" + string.Join("\n", snapshot.Paths);
        var edits = workspace == null ? "" : $"\n\n{AgentWorkspaceChoice.From(workspace).Explain(true)}";
        return $"{target.Name} · {target.Host}\n{target.Branch} · {model ?? "Default model"}{edits}\n\n" +
               $"Base commit\n{snapshot.Base}\n\n{dirtyPaths}{examples}\n\n{check}";
    }

    private async void ViewWorktree(object sender, RoutedEventArgs args)
    {
        if (!HasLocalWorktree || connection == null || detail is not { } current) return;
        await GuardedAsync(async () =>
        {
            var location = await connection.WorktreeLocationAsync(current.Id);
            if (closed || current != detail) return;
            var explanation = $"{current.Host}\n{current.Repository} · {current.Branch}\n\n" +
                $"This path is on the agent computer.\n\n{location.Directory}";
            if (!await ConfirmAsync("Worktree location", explanation, "Copy path")) return;
            try
            {
                var data = new DataPackage();
                data.SetText(location.Directory);
                if (!Clipboard.SetContentWithOptions(data, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false }))
                    Warn("The clipboard is unavailable. Try copying the path again.");
            }
            catch (Exception error) when (error is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                Warn("The clipboard is unavailable. Try copying the path again.");
            }
        });
    }
}
