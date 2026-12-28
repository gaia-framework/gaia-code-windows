#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async Task VerifyWorkflowAsync()
    {
        Ensure(pairedEndpoint == "http://127.0.0.1:24902/api/v1" && access?.Workflows == true);
        var api = connection!.Sessions;
        var routines = await api.RoutinesAsync();
        string[] ordered = ["storefront-check", "catalog-check", "metrics-check", "downstream"];
        Ensure(routines.Length == 4 && routines.All(row => row.Kind == "checks" && ordered.Contains(row.Id)));
        Ensure((await api.WorkflowAsync())?.State != "running");
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1120, 910));
        AppWindow.Show(false);
        var task = ManageWorkflowsAsync(access!, routines);
        async Task<ContentDialog> Dialog(ContentDialog? prior = null)
        {
            for (int i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                if (task.IsCompleted) await task;
                var next = VisualTreeHelper.GetOpenPopupsForXamlRoot(Frame.XamlRoot)
                    .Select(popup => popup.Child).OfType<ContentDialog>().FirstOrDefault(item => item != prior);
                if (next != null)
                {
                    await Task.Delay(200);
                    return next;
                }
            }
            throw new TimeoutException("Expected workflow dialog.");
        }
        static WorkflowView ViewFor(ContentDialog dialog) =>
            (WorkflowView)((StackPanel)((ScrollViewer)dialog.Content).Content).Children[0];
        static async Task Click(ContentDialog dialog, string name)
        {
            var control = LinkedButtons(dialog).Single(button => button.Name == name);
            var peer = new ButtonAutomationPeer(control);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(100);
        }
        async Task Plan(ContentDialog dialog)
        {
            var view = ViewFor(dialog);
            if (((Button)view.FindName("NewPlan")).Visibility == Visibility.Visible)
                await Click(dialog, "NewPlan");
            var picker = (ComboBox)view.FindName("Routine");
            Ensure(!picker.Items.Cast<CodeRoutine>().Any(row => row.Id == "downstream"));
            foreach (var id in ordered)
            {
                picker.SelectedItem = picker.Items.Cast<CodeRoutine>().Single(row => row.Id == id);
                await Click(dialog, "Add");
            }
            Ensure(dialog.IsPrimaryButtonEnabled);
        }

        var first = await Dialog();
        await Plan(first);
        await CaptureAsync("workflow-plan", ElementTheme.Light, first);
        await Click(first, "PrimaryButton");
        var running = await Dialog(first);
        var plan = await api.WorkflowAsync();
        Ensure(plan != null && plan.Steps[^1].After.SequenceEqual(new[] { "metrics-check" }));
        for (int i = 0; i < 80 && plan!.State == "running"; i++)
        {
            await Task.Delay(500);
            plan = await api.WorkflowAsync();
        }
        Ensure(plan!.State == "complete" &&
            plan.Steps.Select(row => row.State).SequenceEqual(new[] { "passed", "passed", "failed", "blocked" }));
        Ensure(plan.Steps[^1].TaskId == null);
        await Click(running, "PrimaryButton");
        var finished = await Dialog(running);
        await CaptureAsync("workflow-results", ElementTheme.Dark, finished);
        await Plan(finished);
        await Click(finished, "PrimaryButton");
        var active = await Dialog(finished);
        await Click(active, "SecondaryButton");
        var confirm = await Dialog(active);
        await Click(confirm, "PrimaryButton");
        var cancelled = await Dialog(confirm);
        Ensure((await api.WorkflowAsync())?.State == "cancelled");
        await CaptureAsync("workflow-cancelled", ElementTheme.Dark, cancelled);
        cancelled.Hide();
        await task;
    }
}
#endif
