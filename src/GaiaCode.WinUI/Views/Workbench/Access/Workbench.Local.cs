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
        access?.Targets is { } targets && targets.Any(item => item.Local && item.Id == id);

    private bool CanVerifyWorktree => ViewModel.CanVerifyWorktree(access);

    private bool stale;
    private bool agentOffline;

    private async void CheckLocal(object sender, RoutedEventArgs args)
        => await GuardedAsync(VerifyLocalAsync);

    private void ResetLocalStatus()
    {
        stale = agentOffline = false;
        Recovered();
        WorkspaceWarning.IsOpen = false;
        CheckWorkspace.Content = "Verify worktree";
    }

    private void SetWorkspaceStatus(bool? current)
    {
        stale = current is not true;
        agentOffline = current == null;
        if (agentOffline) retryRead.Fail(Environment.TickCount64);
        else Recovered();
        WorkspaceWarning.Title = current == null ? "Local Agent unavailable" : "The worktree has changed";
        WorkspaceWarning.Message = current switch
        {
            null => "Showing the last review. Retrying automatically. Check the paired device if the agent stays offline.",
            false when access.CanRetryCheck(detail) =>
                "The files no longer match the saved revision. Refresh the task or verify the worktree again before retrying.",
            _ => "This review no longer matches the files. Rerun checks and review the updated changes before committing."
        };
        WorkspaceWarning.IsOpen = stale;
        CheckWorkspace.Content = stale ? "Verify again" : $"Verified {DateTime.Now:t}";
        UpdateControls();
    }

    private async Task VerifyLocalAsync()
    {
        if (!CanVerifyWorktree || connection is not { } peer || detail is not { } snapshot) return;
        bool? current;
        try
        {
            current = await peer.IsWorktreeCurrentAsync(snapshot);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            current = null;
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            current = false;
        }
        if (!closed && connection == peer && ReferenceEquals(detail, snapshot) && CanVerifyWorktree)
            SetWorkspaceStatus(current);
    }

    private static string DescribeBranch(CodeTarget target, CodeRepositoryStatus snapshot, string? model, string? workspace,
        string? branchName)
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
        return $"{target.Name} · {target.Host}\nBase branch  {target.Branch} · {model ?? "Default model"}\n" +
               $"Task branch  {branchName ?? "Automatic (gaia/…)"}{edits}\n\n" +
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
