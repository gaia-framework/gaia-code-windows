#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public bool WithAgents { get; init; }
    }

    private void SetUpAgentTask()
    {
        timer.Stop();
        ResetWorkspace();
        Render();
        UpdateControls();
        Ensure(AgentOptions.Visibility == Visibility.Visible && DelegationPicker.SelectedIndex == 0);
        Ensure(RequestedDelegation == null && DelegationPicker.Items.Count == 3);
    }

    private async Task ChooseDelegationAsync(string mode)
    {
        await AwaitVoiceAsync(() => Permissions.IsLoaded && Permissions.IsEnabled &&
            Permissions.Visibility == Visibility.Visible && Permissions.ActualWidth > 0, "Task options");
        await Task.Delay(120);
        InvokeButton(Permissions);
        await Task.Delay(340);
        Ensure(DelegationPicker.IsLoaded);
        DelegationPicker.SelectedItem = DelegationPicker.Items.Cast<DelegationMode>().Single(choice => choice.Id == mode);
        await Task.Delay(140);
        Ensure(RequestedDelegation == mode);
        await RenderProofAsync("agents-options-" + mode, PermissionSheet, true);
        PermissionFlyout.Hide();
        await Task.Delay(220);
    }

    private async Task InspectAgentsAsync(string name, Func<ContentDialog, Task>? inspect = null)
    {
        var button = (Button)CurrentRun.FindName("AgentButton");
        Ensure(button.IsLoaded && button.Visibility == Visibility.Visible);
        await CaptureDialogAsync(name, () => InvokeButton(button), inspect: inspect);
        await Task.Delay(250);
    }

    internal async Task VerifyAgentsAsync()
    {
        using var fixture = new ToolsFixture { WithAgents = true, WithEffort = true };
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1080, 910));
        AppWindow.Show(false);
        Activated -= OnWindowActivated;
        try
        {
            await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
            SetUpAgentTask();
            Prompt.Text = "Review the calendar update with two specialists.";
            await ChooseDelegationAsync("standard");
            await ChooseDelegationAsync("team");

            var now = DateTimeOffset.UtcNow;
            var context = new CodeRunContext(14000, 48000, 8000, 40000, "measured", now);
            var running = new CodeRunAgent("calendar", "Calendar logic", "Check how dates near midnight are grouped.",
                "Review", "running", now, Team: "Calendar", Context: context);
            var finished = new CodeRunAgent("layout", "Layout review", "Inspect the phone layout at small widths.",
                "Compact", "completed", now.AddSeconds(-6), "All labels fit at **360 pixels**.", "Calendar");
            var activity = new CodeRunActivity("agents-ui", now.AddSeconds(-34), "running",
                [new("progress", "Reviewing the results with the team.", now.AddSeconds(-4))])
            {
                Agents = [running, finished]
            };
            var session = ViewModel.Sessions.First() with
            {
                Title = Prompt.Text,
                State = "running",
                Attempt = activity.Id,
                Delegation = "team",
                Version = 20,
                History = [new(Prompt.Text, "", "Review") { Activity = activity }]
            };
            Prompt.Text = "";
            Accept(session);
            paneOpen = false;
            LayoutPanes();
            Ensure(DelegationPicker.Visibility == Visibility.Collapsed && RequestedDelegation == null);
            await Task.Delay(300);
            await CaptureAsync("agents-running", ElementTheme.Dark);
            await InspectAgentsAsync("agents-wide", async dialog =>
            {
                var list = Descendants<ListView>(dialog).Single(item => item.Name == "Agents");
                Ensure(list.Items.Count == 2 && list.Items[0] is Specialist { Active: true, HasContext: true });
                Ensure(Descendants<ReplyText>(dialog).Any(report => report.Text.Contains("**360 pixels**")));
                var complete = running with
                {
                    Status = "completed",
                    Summary = "The new tests cover time zone changes at midnight."
                };
                var end = activity with
                {
                    Status = "completed",
                    FinishedAt = DateTimeOffset.UtcNow,
                    Agents = [complete, finished]
                };
                Accept(session with
                {
                    Version = session.Version + 1,
                    State = "review",
                    History = [new(session.Title, "The checks passed.", "Review") { Activity = end }]
                });

                await AwaitVoiceAsync(() => list.Items.Cast<Specialist>().All(agent => !agent.Active), "Agent refresh");
                await RenderProofAsync("agents-finished", dialog);
            });

            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 395, 740));
            Frame.RequestedTheme = ElementTheme.Light;
            await Task.Delay(300);
            await InspectAgentsAsync("agents-compact");
            SetUpAgentTask();
            access = access! with { DelegationModes = null };
            UpdatePermissions();
            Ensure(AgentOptions.Visibility == Visibility.Collapsed && RequestedDelegation == null);
        }
        finally
        {
            await DisconnectAsync();
        }
    }

    internal async Task<string> VerifyLiveAgentsAsync(string pipe, string mode)
    {
        var endpoint = new Uri(Environment.GetEnvironmentVariable("GAIA_SMOKE_ENDPOINT")!);
        if (!endpoint.IsLoopback || mode is not ("standard" or "team"))
            throw new InvalidDataException();

        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1180, 960));
        AppWindow.Show(false);
        Activated -= OnWindowActivated;
        try
        {
            var code = await ReadFixturePairAsync(pipe);
            await GuardedAsync(() => ConnectAsync(endpoint, code));
            SetUpAgentTask();
            Target.SelectedItem = access!.Targets!.Single(item => item.Id == "interactive" && !item.Local);
            ModelPicker.SelectedItem = Environment.GetEnvironmentVariable("GAIA_SMOKE_AGENT_MODEL") ?? "openai/gpt-5.4-mini";
            await ChooseDelegationAsync(mode);
            AutoApprove.IsChecked = true;
            Prompt.Text = (mode == "team"
                ? "Use team_plan and team_assign to assign two ready tasks in the agent team. Use team_read and accept results via team_decide. "
                : "Use subagent_spawn twice with only name and task, then subagent_wait to collect their reports. ") +
                "One worker named Dates should compute 12+27. Another named Times should compute 12*27. " +
                "No repository work or commands are needed. You must actually delegate and wait for both, " +
                "then use code_workspace report to state both results and which worker produced each.";
            await Task.Delay(200);
            Ensure(Send.IsEnabled && RequestedDelegation == mode);
            InvokeButton(Send);
            await AwaitVoiceAsync(() => !busy && (detail != null || Feedback.IsOpen), "Start task with agents", 40);
            Ensure(detail?.Delegation == mode);
            var id = detail!.Id;
            var captured = false;
            for (int attempt = 0; attempt < 105 && detail.InProgress; attempt++)
            {
                await Task.Delay(900);
                var snapshot = await connection!.Sessions.GetAsync(id);
                Accept(snapshot);
                if (!captured && snapshot.History?[^1].Activity?.Agents?.Length > 0)
                {
                    await CaptureAsync("agents-live-running", ElementTheme.Dark);
                    captured = true;
                }

                if (snapshot.Approval is { Tools: [{ Name: "code_workspace", Detail: "action: \"report\"" }] } request)
                {
                    ApprovalReview.IsExpanded = true;
                    await Task.Delay(260);
                    InvokeButton(ApproveTools);
                    await AwaitVoiceAsync(() => !busy && detail?.Approval?.Id != request.Id, "Report approval");
                }
                else if (snapshot.Approval != null || snapshot.Question != null)
                {
                    break;
                }
            }

            await CaptureAsync("agents-live-result", ElementTheme.Light);
            Ensure(detail.State == "review" && detail.History?[^1].Activity?.Agents is { Length: 2 } specialists &&
                specialists.All(item => item.Status == "completed"));
            ResetWorkspace();
            Render();
            await GuardedAsync(() => OpenAsync(id));
            await Task.Delay(300);
            await InspectAgentsAsync("agents-live-restored");
            return detail!.History![^1].Summary;
        }
        finally
        {
            await DisconnectAsync();
        }
    }
}
#endif
