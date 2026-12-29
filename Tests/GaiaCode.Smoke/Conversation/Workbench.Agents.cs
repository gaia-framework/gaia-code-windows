#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string SharedAgentWorkspace = "shared";
    private const string StandardDelegation = "standard";
    private const string IsolatedAgentWorkspace = "isolated";

    private sealed partial class ToolsFixture
    {
        public bool WithAgents { get; init; }

        private static CodeAgentPage AgentResponse(string agent, string route)
        {
            var prefix = $"/api/v1/code/sessions/demo/agents/{agent}?activity=agents-ui";
            var now = DateTimeOffset.UtcNow;
            if (agent == "layout") return new([]);
            if (route == prefix + "&before=initial%2Bpage")
                return new([
                    new("1", "lead", "Check the calendar’s date grouping near midnight.", now.AddSeconds(-32)),
                    new("2", "assistant", "I’ll compare two cases.\n- **Local dates**\n- `UTC` dates", now.AddSeconds(-25))
                ]);

            Ensure(route == prefix);
            return new([
                new("3", "tool", "calendar.test.ts · 12 passed", now.AddSeconds(-10)),
                new("4", "assistant", "The **local date** is preserved across midnight.", now.AddSeconds(-5))
            ], "initial+page");
        }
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

    private async Task ConnectAgentFixtureAsync(Uri endpoint, string code)
    {
        // GuardedAsync converts transport errors into UI messages. Preserve the stage
        // and status for test failures without recording credentials or response data.
        var stage = "Not started";
        await GuardedAsync(async () =>
        {
            try
            {
                await ConnectAsync(endpoint, code);
                stage = "Connected";
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                var status = error switch
                {
                    Gaia.Sdk.Core.GaiaApiException api => api.StatusCode,
                    HttpRequestException http => http.StatusCode,
                    _ => null
                };
                stage = $"{error.GetType().Name} {status} at {error.TargetSite?.DeclaringType?.Name}";
                throw;
            }
        });

        await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "agents-startup.txt"),
            $"{stage}. Paired: {connection != null}. Can create: {access?.CanCreate}. " +
            $"Modes: {access?.DelegationModes?.Length}. Busy: {busy}. Closed: {closed}.");
        Ensure(connection != null && access?.CanCreate == true);
    }

    private async Task ChooseDelegationAsync(string mode, string? workspace = null, bool local = false)
    {
        await AwaitVoiceAsync(() => Permissions.IsLoaded && Permissions.IsEnabled &&
            Permissions.Visibility == Visibility.Visible && Permissions.ActualWidth > 0, "Task options");
        await Task.Delay(120);
        InvokeButton(Permissions);
        await AwaitVoiceAsync(() => DelegationPicker.IsLoaded && PermissionSheet.ActualWidth > 0,
            "Open task options");
        DelegationPicker.SelectedItem = DelegationPicker.Items.Cast<DelegationMode>().Single(choice => choice.Id == mode);
        await Task.Delay(140);
        Ensure(RequestedDelegation == mode);
        if (WorkspacePicker.Visibility == Visibility.Visible)
        {
            Ensure(WorkspacePicker.IsLoaded);
            Ensure(RequestedAgentWorkspace == (access!.SharedAgentEdits ? SharedAgentWorkspace : null));
            WorkspacePicker.SelectedItem = WorkspacePicker.Items.Cast<AgentWorkspaceChoice>()
                .Single(item => item.Id == workspace);
            await Task.Delay(140);
        }
        Ensure(RequestedAgentWorkspace == workspace);
        if (local) Ensure(EditScope.Text == AgentWorkspaceChoice.From(workspace).Explain(true));
        var capture = workspace == SharedAgentWorkspace ? workspace : mode;
        if (local) capture = "local";
        if (Frame.ActualWidth < 350) capture += "-narrow";
        Ensure(PermissionViewport.ScrollableWidth == 0 && PermissionSheet.ActualWidth <= Frame.ActualWidth);
        await RenderProofAsync("agents-options-" + capture, PermissionSheet, true);
        PermissionFlyout.Hide();
        await AwaitVoiceAsync(() => !PermissionSheet.IsLoaded, "Close task options");
    }

    private static async Task<AgentPage> OpenAgentPageAsync(ContentDialog dialog, string name)
    {
        var button = Descendants<Button>(dialog).First(item => item.Name == "OpenSpecialist" &&
            item.DataContext is Specialist worker && worker.Name == name);
        InvokeButton(button);
        await AwaitVoiceAsync(() => Descendants<AgentPage>(dialog).Any(), "Open agent detail");
        var agentPage = Descendants<AgentPage>(dialog).Single();
        await AwaitVoiceAsync(() => ((Button)agentPage.FindName("RefreshMessages")).IsEnabled, "Load public messages");
        await Task.Delay(220);
        return agentPage;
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
            await ChooseDelegationAsync(StandardDelegation);
            await ChooseDelegationAsync("team", IsolatedAgentWorkspace);

            var now = DateTimeOffset.UtcNow;
            var context = new CodeRunContext(14000, 48000, 8000, 40000, "measured", now);
            var running = new CodeRunAgent("calendar", "Calendar logic", "Check how dates near midnight are grouped.",
                "Review", "running", now, Team: "Calendar", Context: context)
            {
                Workspace = IsolatedAgentWorkspace,
                Integration = "pending",
                Changes = [new("src/calendar.ts", 12, 4), new("tests/calendar.test.ts", 9, 0)]
            };
            var finished = new CodeRunAgent("layout", "Layout review", "Inspect the phone layout at small widths.",
                "Compact", CompletedStatus, now.AddSeconds(-6), "All labels fit at **360 pixels**.", "Calendar");
            var activity = new CodeRunActivity("agents-ui", now.AddSeconds(-34), "running",
                [new("progress", "Reviewing the results with the team.", now.AddSeconds(-4))])
            {
                Agents = [running, finished]
            };
            var session = ViewModel.Sessions[0] with
            {
                Title = Prompt.Text,
                State = "running",
                Attempt = activity.Id,
                Delegation = "team",
                AgentEdits = true,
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
                var agentPage = await OpenAgentPageAsync(dialog, running.Name);
                var messages = (ListView)agentPage.FindName("Transcript");
                Ensure(messages.Items.Count == 2);
                await RenderProofAsync("agents-detail", dialog);
                await VerifyContextAsync((ContextButton)agentPage.FindName("Usage"), "agents-context",
                    "Agent context", "35%", 14000, 40000);
                InvokeButton((Button)agentPage.FindName("EarlierMessages"));
                await AwaitVoiceAsync(() => messages.Items.Count == 4, "Earlier messages");
                var order = messages.Items.Cast<AgentLine>().Select(item => item.Message.Id);
                Ensure(order.SequenceEqual(new[] { "1", "2", "3", "4" }));
                messages.ScrollIntoView(messages.Items[^1]);
                await Task.Delay(270);
                await RenderProofAsync("agents-messages", dialog);
                var complete = running with
                {
                    Status = CompletedStatus,
                    Integration = "applied",
                    Summary = "The new tests cover time zone changes at midnight."
                };
                var end = activity with
                {
                    Status = CompletedStatus,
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
                await AwaitVoiceAsync(() => ((TextBlock)agentPage.FindName("Status")).Text.Contains("Imported"), "Agent edits");
                Ensure(messages.Items.Count == 4);
                InvokeButton((Button)agentPage.FindName("BackToAgents"));
                await AwaitVoiceAsync(() => list.IsLoaded && list.ActualWidth > 0, "Return to agents");
                await Task.Delay(260);
                await RenderProofAsync("agents-finished", dialog);
                var old = await OpenAgentPageAsync(dialog, finished.Name);
                Ensure(((ContextButton)old.FindName("Usage")).Visibility == Visibility.Collapsed);
                Ensure(Descendants<ReplyText>(old).Any(report => report.Text.Contains("**360 pixels**")));
                await RenderProofAsync("agents-legacy", dialog);
            });

            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 395, 740));
            Frame.RequestedTheme = ElementTheme.Light;
            await Task.Delay(300);
            await InspectAgentsAsync("agents-compact", async dialog =>
            {
                var agentPage = await OpenAgentPageAsync(dialog, running.Name);
                await RenderProofAsync("agents-detail-compact", dialog);
                await VerifyContextAsync((ContextButton)agentPage.FindName("Usage"), "agents-context-compact",
                    "Agent context", "35%", 14000, 40000);
            });
            SetUpAgentTask();
            var managed = (CodeTarget)Target.SelectedItem;
            var local = managed with { Local = true };
            access = access! with { Targets = [local], LocalAgentEdits = true };
            UpdatePermissions();
            await ChooseDelegationAsync(StandardDelegation, IsolatedAgentWorkspace, local: true);
            access = access with { Targets = [managed], SharedAgentEdits = true };
            UpdatePermissions();
            Ensure(RequestedAgentWorkspace == null && WorkspacePicker.Visibility == Visibility.Collapsed);
            await ChooseDelegationAsync(StandardDelegation, SharedAgentWorkspace);
            access = access with { SharedAgentEdits = false };
            UpdatePermissions();
            Ensure(RequestedAgentWorkspace == null);
            access = access with { SharedAgentEdits = true };
            UpdatePermissions();
            Ensure(RequestedAgentWorkspace == null);
            access = access with { Targets = [local] };
            UpdatePermissions();
            Ensure(RequestedAgentWorkspace == null);
            DelegationPicker.SelectedIndex = 1;
            Ensure(RequestedAgentWorkspace == SharedAgentWorkspace);
            access = access with { LocalAgentEdits = false };
            UpdatePermissions();
            Ensure(RequestedAgentWorkspace == null && WorkspacePicker.Visibility == Visibility.Collapsed);
            access = access with { LocalAgentEdits = true };
            UpdatePermissions();
            Ensure(RequestedAgentWorkspace == null && WorkspacePicker.Visibility == Visibility.Visible);
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 345, 530));
            var delegationOnly = managed with { AgentDebug = false, AutoApproveTools = [] };
            access = access with { Targets = [delegationOnly] };
            UpdatePermissions();
            await Task.Delay(260);
            await ChooseDelegationAsync("team", IsolatedAgentWorkspace);
            Ensure(PermissionsHint.Text.Contains("Follow-ups keep the same settings"));
            access = access with { DelegationModes = null };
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
        if (!endpoint.IsLoopback || mode is not (StandardDelegation or "team"))
            throw new InvalidDataException();

        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1180, 960));
        AppWindow.Show(false);
        Activated -= OnWindowActivated;
        try
        {
            var code = await ReadFixturePairAsync(pipe);
            await ConnectAgentFixtureAsync(endpoint, code);
            var parallel = Environment.GetEnvironmentVariable("GAIA_SMOKE_AGENT_EDITS") == "1";
            var workspace = parallel ? Environment.GetEnvironmentVariable("GAIA_SMOKE_AGENT_WORKSPACE") ?? IsolatedAgentWorkspace : null;
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_AGENT_OPEN") is { Length: > 0 } existing)
            {
                Ensure(Guid.TryParse(existing, out _));
                return await VerifySavedAgentsAsync(existing, mode, workspace);
            }

            SetUpAgentTask();
            Target.SelectedItem = access!.Targets!.Single(item => item.Id == "interactive" && !item.Local);
            ModelPicker.SelectedItem = Environment.GetEnvironmentVariable("GAIA_SMOKE_AGENT_MODEL") ?? "openai/gpt-5.4-mini";
            await ChooseDelegationAsync(mode, workspace);
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_AGENT_OPTIONS_ONLY") == "1")
                return $"Task options only. {AgentWorkspaceChoice.From(workspace).Name}.";

            AutoApprove.IsChecked = true;
            string start = mode == "team"
                ? "Use team_plan and team_assign to assign two ready tasks in the agent team. Use team_read and accept results via team_decide. "
                : "Use subagent_spawn twice with only name and task, then subagent_wait to collect their reports. ";
            var assignment = (workspace, parallel) switch
            {
                (SharedAgentWorkspace, _) => "Orchid must create orchid.txt containing only Purple in the shared task workspace. " +
                    "Rose must create rose.txt containing only Red. Start both before waiting. " +
                    "Only workers should author files. Wait for both results, run code_workspace check and report both changes.",
                (_, true) => "Orchid must use code_agent_draft write with revision new to create orchid.txt containing only Purple. " +
                    "Rose must use code_agent_draft write with revision new to create rose.txt containing only Red. " +
                    "Start both before waiting. Only workers should author files. Wait for both results. " +
                    "Use code_agent_changes with each subagentId and review each diff. Import the accepted files " +
                    "with code_workspace action write, exact path, empty content and exact applyRevision string for revision. " +
                    "Do not write files manually. Run code_workspace check and then report both changes.",
                _ => "One worker named Dates should compute 12+27. Another named Times should compute 12*27. " +
                    "No repository work or commands are needed. You must actually delegate and wait for both, " +
                    "then use code_workspace report to state both results and which worker produced each."
            };
            Prompt.Text = start + assignment;
            await Task.Delay(200);
            Ensure(Send.IsEnabled && RequestedDelegation == mode);
            InvokeButton(Send);
            await AwaitVoiceAsync(() => !busy && (detail != null || Feedback.IsOpen), "Start task with agents", 40);
            Ensure(detail?.Delegation == mode && detail.AgentEdits == parallel);
            var id = detail!.Id;
            await AwaitAgentResultsAsync(id);

            await CaptureAsync("agents-live-result", ElementTheme.Light);
            Ensure(detail.State == "review");
            return await VerifySavedAgentsAsync(id, mode, workspace);
        }
        finally
        {
            await DisconnectAsync();
        }
    }

    private async Task AwaitAgentResultsAsync(string id)
    {
        var captured = false;
        for (int attempt = 0; attempt < 105 && detail?.InProgress is true; attempt++)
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
    }

    private async Task<string> VerifySavedAgentsAsync(string id, string mode, string? workspace)
    {
        ResetWorkspace();
        Render();
        await GuardedAsync(() => OpenAsync(id));
        await Task.Delay(300);
        Ensure(detail?.Id == id && detail.Delegation == mode && AgentWorkspaceChoice.Saved(detail).Id == workspace);
        var workers = detail!.History![^1].Activity!.Agents!;
        Ensure(workers.Length == 2 && workers.All(agent => agent.Status == CompletedStatus));

        if (workspace == SharedAgentWorkspace)
            Ensure(workers.All(agent => agent is { Workspace: SharedAgentWorkspace, Changes.Length: > 0 }));
        else if (workspace == IsolatedAgentWorkspace)
            Ensure(workers.All(agent => agent is { Workspace: IsolatedAgentWorkspace, Integration: "applied", Changes.Length: > 0 }));

        int messages = 0;
        await InspectAgentsAsync("agents-live-restored", async dialog =>
        {
            for (int i = 0; i < workers.Length; i++)
            {
                var agentPage = await OpenAgentPageAsync(dialog, workers[i].Name);
                await RenderProofAsync("agents-live-detail-" + i, dialog);
                var list = (ListView)agentPage.FindName("Transcript");
                var lines = list.Items.Cast<AgentLine>().ToList();
                Ensure(lines.Count > 0 && lines.Any(line => line.Message.Role == "assistant"));
                messages += lines.Count;
                list.ScrollIntoView(list.Items[^1]);
                await Task.Delay(320);
                await RenderProofAsync("agents-live-messages-" + i, dialog);
                InvokeButton((Button)agentPage.FindName("BackToAgents"));
                await Task.Delay(240);
            }
        });
        return $"{workers.Length} workers and {messages} public messages. {AgentWorkspaceChoice.From(workspace).Name}.";
    }
}
#endif
