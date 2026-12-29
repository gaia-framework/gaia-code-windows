using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async Task ManageWorkflowsAsync(CodeCapabilities approved, CodeRoutine[] available)
    {
        if (connection is not { } peer) return;
        var api = peer.Sessions;
        var current = await api.WorkflowAsync();
        while (!closed && peer == connection)
        {
            var plan = new WorkflowPlan(approved, available);
            var (decision, selected) = await ShowWorkflowAsync(approved, plan, current);
            if (!await ContinueWorkflowAsync(peer, selected) || decision == ContentDialogResult.None) return;
            if (current is { State: "running" })
                current = await UpdateRunningWorkflowAsync(peer, current, decision);
            else if (decision == ContentDialogResult.Primary && plan.CanStart)
                current = await api.StartWorkflowAsync(plan.RequestId, plan.Steps);
            else
                return;
        }
    }

    private async Task<(ContentDialogResult Decision, string? Selected)> ShowWorkflowAsync(
        CodeCapabilities approved, WorkflowPlan plan, CodeWorkflow? current)
    {
        var active = current?.State == "running";
        var content = new StackPanel();
        var dialog = ReadDialog("Routine workflow", content);
        string? selected = null;
        void Edit(bool ready)
        {
            dialog.PrimaryButtonText = "Start workflow";
            dialog.IsPrimaryButtonEnabled = ready;
        }
        content.Children.Add(new WorkflowView(approved, plan, current, id =>
        {
            selected = id;
            dialog.Hide();
        }, Edit));
        if (active)
        {
            dialog.PrimaryButtonText = "Refresh";
            dialog.SecondaryButtonText = "Cancel pending";
        }

        var decision = await dialog.ShowAsync();
        return (decision, selected);
    }

    private async Task<CodeWorkflow?> UpdateRunningWorkflowAsync(
        CodeConnection peer, CodeWorkflow current, ContentDialogResult decision)
    {
        if (decision != ContentDialogResult.Secondary) return await peer.Sessions.WorkflowAsync();
        if (!await ConfirmAsync("Cancel pending steps?", "Tasks already started will continue.", "Cancel pending"))
            return current;
        return await peer.Sessions.CancelWorkflowAsync(current.Id);
    }

    private async Task<bool> ContinueWorkflowAsync(CodeConnection peer, string? selected)
    {
        if (closed || peer != connection) return false;
        if (peer.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            await ExpireAsync();
            return false;
        }
        if (selected == null) return true;
        if (await MayLeaveAsync()) await OpenAsync(selected);
        return false;
    }
}
