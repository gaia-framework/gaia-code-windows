#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string PermissionsProperty = "permissions";
    private const string ReviewModelName = "Review";
    private const string ExtraHighEffort = "xhigh";
    private const string CompactModel = "Compact";

    private ListView ModelPicker => Generation.ModelList;
    private ListView ReasoningPicker => Generation.EffortList;

    private sealed partial class ToolsFixture
    {
        public bool WithEffort { get; init; }
        public int Turns { get; private set; }

        private CodeSession RevokeReply(JsonElement body)
        {
            Ensure(body.GetProperty("version").GetInt64() == CurrentSession.Version);
            Ensure(!body.GetProperty(PermissionsProperty).GetProperty("debug").GetBoolean());
            Ensure(!body.GetProperty(PermissionsProperty).GetProperty("autoApprove").GetBoolean());
            return Update = CurrentSession with { Version = CurrentSession.Version + 1, Permissions = null };
        }

        private CodeSession SubmitReasoning(JsonElement body, string route)
        {
            Ensure(body.TryGetProperty("branchName", out var branch) == (route == "sessions"));
            if (route == "sessions") Ensure(branch.GetString() == "feature/landscape");
            Ensure(body.GetProperty("model").GetString() == ReviewModelName);
            Ensure(body.GetProperty("requestId").GetGuid() != Guid.Empty);
            if (Turns == 1)
            {
                Ensure(!body.TryGetProperty(PermissionsProperty, out _));
                Ensure(body.GetProperty("allowDebug").GetBoolean());
            }
            else
            {
                Ensure(!body.TryGetProperty("allowDebug", out _));
                Ensure(body.GetProperty(PermissionsProperty).GetProperty("debug").GetBoolean());
                Ensure(body.GetProperty(PermissionsProperty).GetProperty("autoApprove").GetBoolean());
            }
            var effort = body.GetProperty("reasoningEffort").GetString();
            Ensure(route == "sessions" ? effort == ExtraHighEffort && Turns == 0 : effort == null);
            Turns++;
            return Update = CurrentSession with
            {
                Version = CurrentSession.Version + 1,
                ReasoningEffort = effort,
                Permissions = Turns == 2 ? null : new(true, true),
                History = [new(body.GetProperty("prompt").GetString()!, "Layout checked.", ReviewModelName) { ReasoningEffort = effort }]
            };
        }
    }

    private async Task VerifyReasoningAsync()
    {
        using var fixture = new ToolsFixture { WithEffort = true };
        var endpoint = fixture.Start();
        await GuardedAsync(() => ConnectAsync(endpoint, "fixture"));
        timer.Stop();
        try
        {
            await VerifyReasoningPickerAsync();
            await VerifyReasoningSearchAsync();
            await VerifyReasoningPermissionsAsync();

            // Re-pair before the first submit. A new draft has no session id yet.
            TaskBranch.Text = "feature/landscape";
            await GuardedAsync(ExpireAsync);
            await GuardedAsync(() => ConnectAsync(endpoint, "fixture"));
            timer.Stop();
            Ensure(detail == null && Prompt.Text == "Check the layout in landscape orientation." && AgentDebug.IsChecked == false);
            Ensure(BranchOptions.Visibility == Visibility.Visible && BranchCaption.Text.Contains("feature/landscape"));
            Ensure(ReasoningPicker.SelectedItem is ReasoningOption { Value: ExtraHighEffort });

            await VerifyReasoningSubmissionAsync(fixture);
            Ensure(TaskBranch.Text.Length == 0 && BranchOptions.Visibility == Visibility.Collapsed);
        }
        finally { await DisconnectAsync(); }
    }

    private async Task VerifyReasoningPickerAsync()
    {
        ResetWorkspace();
        Render();
        UpdateControls();
        Prompt.Text = "Check the layout in landscape orientation.";
        Ensure(ReasoningPicker.Items.Count == 5);
        ReasoningPicker.SelectedIndex = 4;
        ModelPicker.SelectedItem = "Basic";
        Ensure(ReasoningPicker.Visibility == Visibility.Collapsed);
        await CaptureAsync("effort-unsupported", ElementTheme.Dark);
        ModelPicker.SelectedItem = CompactModel;
        Ensure(ReasoningPicker.Items.Count == 3 && ReasoningPicker.SelectedIndex == 0);
        ModelPicker.SelectedItem = ReviewModelName;
        Ensure(ReasoningPicker.SelectedItem is ReasoningOption { Value: ExtraHighEffort });
        await GuardedAsync(RefreshWorkspaceAsync);
        Ensure(ReasoningPicker.SelectedItem is ReasoningOption { Value: ExtraHighEffort });
        await CaptureAsync("effort-create", ElementTheme.Dark);
    }

    private async Task VerifyReasoningSearchAsync()
    {
        var modelButton = (Button)Generation.FindName("Picker");
        InvokeButton(modelButton);
        await Task.Delay(300);
        Ensure(ModelPicker.IsLoaded && ReasoningPicker.IsLoaded);
        await RenderProofAsync("effort-model-menu", (FrameworkElement)((Flyout)modelButton.Flyout).Content, true);
        var search = Generation.Filter;
        search.Text = "nothing";
        await Task.Delay(150);
        Ensure(ModelPicker.Items.Count == 0 && Generation.Model == ReviewModelName);
        search.Text = "Com";
        await Task.Delay(200);
        Ensure(ModelPicker.Items.Count == 1 && ModelPicker.Items[0] as string == CompactModel);
        Ensure(Generation.Model == ReviewModelName && ReasoningPicker.SelectedIndex == 4);
        await RenderProofAsync("effort-search", (FrameworkElement)((Flyout)modelButton.Flyout).Content, true);
        search.Text = "";
        await Task.Delay(100);
        modelButton.Flyout.Hide();
        await Task.Delay(200);
    }

    private async Task VerifyReasoningPermissionsAsync()
    {
        Ensure(Permissions.Visibility == Visibility.Visible && AgentDebug.IsChecked == false);
        InvokeButton(Permissions);
        await Task.Delay(300);
        Ensure(AgentDebug.IsLoaded);
        Ensure(AutoDetails.Visibility == Visibility.Visible && AutoScope.Text.Contains("file edits and checks"));
        Ensure(EligibleTools.Text == "Eligible tools: code_workspace, workspace_debug_start");
        await RenderProofAsync("effort-permissions", PermissionSheet, true);
        AgentDebug.IsChecked = true;
        PermissionFlyout.Hide();
        Ensure(PermissionDot.Visibility == Visibility.Visible);
        await CaptureAsync("effort-debug-on", ElementTheme.Light);
    }

    private async Task VerifyReasoningSubmissionAsync(ToolsFixture fixture)
    {
        var now = DateTimeOffset.UtcNow;
        pairing.Schedule(now.AddHours(-1), now.AddSeconds(10), true);
        Ensure(AskRequired.IsChecked == true && DebugOff.IsChecked == true);
        AutoApprove.IsChecked = true;
        SessionDebug.IsChecked = true;
        await SendReasoningDraftAsync(fixture, 1);
        Ensure(fixture.Renewals == 1 && detail?.ReasoningEffort == ExtraHighEffort);
        Ensure(HasSavedPermissions && AutoApprove.IsChecked == true && SessionDebug.IsChecked == true);
        InvokeButton(Permissions);
        await Task.Delay(300);
        await RenderProofAsync("effort-saved", PermissionSheet, true);
        await RevokeReasoningPermissionsAsync();
        Ensure(!HasSavedPermissions && AskRequired.IsChecked == true && DebugOff.IsChecked == true);
        AgentDebug.IsChecked = true;
        ReasoningPicker.SelectedIndex = 0;
        Prompt.Text = "Check again at the model default.";
        await CaptureAsync("effort-reset", ElementTheme.Light);
        await SendReasoningDraftAsync(fixture, 2);
        Ensure(detail?.ReasoningEffort == null && fixture.Turns == 2 && AgentDebug.IsChecked == false);
        fixture.Update = detail! with { State = "running", Attempt = "next", Permissions = new(true, true) };
        Accept(fixture.Update);
        Ensure(HasSavedPermissions && DebugScopes.Visibility == Visibility.Collapsed);
        Ensure(AutoDetails.Visibility == Visibility.Visible && AutoScope.Text.Contains("file edits and checks"));
        InvokeButton(Permissions);
        await Task.Delay(300);
        await RenderProofAsync("effort-running", PermissionSheet, true);
        await RevokeReasoningPermissionsAsync();
        Ensure(!HasSavedPermissions && Permissions.Visibility == Visibility.Collapsed);
        Ensure(AutoDetails.Visibility == Visibility.Collapsed);
    }

    private async Task RevokeReasoningPermissionsAsync()
    {
        InvokeButton(Revoke);
        for (var tick = 0; tick < 60; tick++)
        {
            await Task.Delay(50);
            if (!busy && !HasSavedPermissions) return;
        }
        throw new TimeoutException("Revoke session permissions");
    }

    private async Task SendReasoningDraftAsync(ToolsFixture fixture, int total)
    {
        InvokeButton(Send);
        for (var tick = 0; tick < 60; tick++)
        {
            await Task.Delay(50);
            if (!busy && Prompt.Text == "" && fixture.Turns == total) return;
        }
        throw new TimeoutException("Reasoning submission");
    }
}
#endif
