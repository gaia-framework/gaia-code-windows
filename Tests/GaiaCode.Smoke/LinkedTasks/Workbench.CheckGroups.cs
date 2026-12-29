#if GAIA_SMOKE
using GaiaCode.Controls;
using GaiaCode.Services;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private static async Task ClickCheckGroupAsync(LinkedTasksView view, LinkedTasksViewModel model, string name)
    {
        var button = (Button)view.FindName(name);
        Ensure(button.Visibility == Visibility.Visible && button.IsEnabled);
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await Task.Delay(200);
        for (int i = 0; i < 300 && model.Busy; i++) await Task.Delay(100);
        Ensure(!model.Busy && !model.Expired && !((InfoBar)view.FindName("Problem")).IsOpen);
    }

    private async Task VerifyCheckGroupsAsync()
    {
        Ensure(pairedEndpoint == "http://127.0.0.1:24861/api/v1" && access?.CheckBatches == true);
        var api = connection!.Sessions;
        var projects = await api.ProjectsAsync();
        Ensure(sessions.Length == 3 && sessions.All(row => row.State == "review" &&
            row.TargetId is "storefront" or "metrics" or "catalog"));
        Ensure(projects.CheckBatch == null || projects.CheckBatch.All(r => sessions.Any(s => s.Id == r.SessionId)));
        var model = new LinkedTasksViewModel(new LinkedTasksClient(api), access!, projects, sessions);
        var view = new LinkedTasksView(model, null);
        Grid.SetRowSpan(view, 3);
        Frame.Children.Add(view);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1060, 840));
        AppWindow.Show(false);
        var groupPanel = (Expander)view.FindName("GroupPanel");
        groupPanel.IsExpanded = true;
        await Task.Delay(450);

        try
        {
            if (model.GroupSaved) await ClickCheckGroupAsync(view, model, "ForgetGroup");
            var picker = (ListView)view.FindName("GroupPicker");
            picker.SelectAll();
            Ensure(picker.SelectedItems.Count == 3);
            await CaptureAsync("check-group-select", ElementTheme.Light, view);
            await ClickCheckGroupAsync(view, model, "RunGroup");
            Ensure(model.GroupSaved && model.GroupRows.All(row => row.Status == "Request accepted"));
            var saved = (await api.ProjectsAsync()).CheckBatch!;
            Ensure(saved.Length == 3);
            for (int i = 0; i < 60; i++)
            {
                if ((await api.ListAsync()).All(row => !row.InProgress)) break;
                await Task.Delay(500);
            }
            await ClickCheckGroupAsync(view, model, "RefreshGroup");
            Ensure(model.GroupRows.Length == 3);
            foreach (var result in model.GroupRows)
            {
                var row = await api.GetAsync(result.Id);
                Ensure(row.Review?.Checks?.Length > 0 && row.State == "review");
                var outcome = row.Review!.Checks!.All(test => test.Status == "passed") ? "passed" : "failed";
                Ensure(result.Status.Contains(outcome, StringComparison.OrdinalIgnoreCase));
            }
            await CaptureAsync("check-group-results", ElementTheme.Dark, view);
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 495, 864));
            await CaptureAsync("check-group-narrow", ElementTheme.Light, view);
            var before = await api.ListAsync();
            await ClickCheckGroupAsync(view, model, "RunGroup");
            Ensure(model.GroupRows.All(row => row.Status.StartsWith("Skipped", StringComparison.Ordinal)));
            Ensure((await api.ProjectsAsync()).CheckBatch!.SequenceEqual(saved));
            Ensure((await api.ListAsync()).All(row => before.Single(s => s.Id == row.Id).Version == row.Version));
            await ClickCheckGroupAsync(view, model, "ForgetGroup");
            Ensure(!model.GroupSaved && (await api.ProjectsAsync()).CheckBatch == null);
        }
        finally
        {
            Frame.Children.Remove(view);
        }
    }
}
#endif
