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
            var active = current?.State == "running";
            var plan = new WorkflowPlan(approved, available);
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
            if (closed || peer != connection) return;
            if (peer.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                await ExpireAsync();
                return;
            }
            if (selected != null)
            {
                if (await MayLeaveAsync()) await OpenAsync(selected);
                return;
            }
            if (decision == ContentDialogResult.None) return;
            if (active && decision == ContentDialogResult.Secondary)
            {
                if (await ConfirmAsync("Cancel pending steps?", "Tasks already started will continue.", "Cancel pending"))
                    current = await api.CancelWorkflowAsync(current!.Id);
                continue;
            }
            if (active)
                current = await api.WorkflowAsync();
            else if (decision == ContentDialogResult.Primary && plan.CanStart)
                current = await api.StartWorkflowAsync(plan.RequestId, plan.Steps);
            else
                return;
        }
    }
}
