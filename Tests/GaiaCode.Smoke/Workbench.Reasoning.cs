#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private ListView ModelPicker => Generation.ModelList;
    private ListView ReasoningPicker => Generation.EffortList;

    private sealed partial class ToolsFixture
    {
        public bool WithEffort { get; init; }
        public int Turns { get; private set; }

        private CodeSession SubmitReasoning(JsonElement body, string route)
        {
            Ensure(body.GetProperty("model").GetString() == "Review");
            Ensure(body.GetProperty("requestId").GetGuid() != Guid.Empty);
            Ensure(route == "sessions" ? !body.TryGetProperty("allowDebug", out _) : body.GetProperty("allowDebug").GetBoolean());
            var effort = body.GetProperty("reasoningEffort").GetString();
            Ensure(route == "sessions" ? effort == "xhigh" && Turns == 0 : effort == null && Turns == 1);
            Turns++;
            return Update = CurrentSession with
            {
                Version = CurrentSession.Version + 1,
                ReasoningEffort = effort,
                History = [new(body.GetProperty("prompt").GetString()!, "Layout checked.", "Review") { ReasoningEffort = effort }]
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
            ResetWorkspace();
            Render();
            UpdateControls();
            Prompt.Text = "Check the layout in landscape orientation.";
            Ensure(ReasoningPicker.Items.Count == 5);
            ReasoningPicker.SelectedIndex = 4;
            ModelPicker.SelectedItem = "Basic";
            Ensure(ReasoningPicker.Visibility == Visibility.Collapsed);
            await CaptureAsync("effort-unsupported", ElementTheme.Dark);
            ModelPicker.SelectedItem = "Compact";
            Ensure(ReasoningPicker.Items.Count == 3 && ReasoningPicker.SelectedIndex == 0);
            ModelPicker.SelectedItem = "Review";
            Ensure(ReasoningPicker.SelectedItem is ReasoningOption { Value: "xhigh" });
            await GuardedAsync(RefreshWorkspaceAsync);
            Ensure(ReasoningPicker.SelectedItem is ReasoningOption { Value: "xhigh" });
            await CaptureAsync("effort-create", ElementTheme.Dark);

            var modelButton = (Button)Generation.FindName("Picker");
            InvokeButton(modelButton);
            await Task.Delay(300);
            Ensure(ModelPicker.IsLoaded && ReasoningPicker.IsLoaded);
            await RenderProofAsync("effort-model-menu", (FrameworkElement)((Flyout)modelButton.Flyout).Content, true);
            modelButton.Flyout.Hide();
            await Task.Delay(200);
            Ensure(Permissions.Visibility == Visibility.Visible && AgentDebug.IsChecked == false);
            InvokeButton(Permissions);
            await Task.Delay(300);
            Ensure(AgentDebug.IsLoaded);
            await RenderProofAsync("effort-permissions", PermissionSheet, true);
            AgentDebug.IsChecked = true;
            PermissionFlyout.Hide();
            Ensure(PermissionDot.Visibility == Visibility.Visible);
            await CaptureAsync("effort-debug-on", ElementTheme.Light);

            // Re-pair before the first submit. A new draft has no session id yet.
            await GuardedAsync(ExpireAsync);
            await GuardedAsync(() => ConnectAsync(endpoint, "fixture"));
            timer.Stop();
            Ensure(detail == null && Prompt.Text == "Check the layout in landscape orientation." && AgentDebug.IsChecked == false);
            Ensure(ReasoningPicker.SelectedItem is ReasoningOption { Value: "xhigh" });

            var now = DateTimeOffset.UtcNow;
            pairing.Schedule(now.AddHours(-1), now.AddSeconds(10), true);
            await SendDraft(1);
            Ensure(fixture.Renewals == 1 && detail?.ReasoningEffort == "xhigh");
            AgentDebug.IsChecked = true;
            ReasoningPicker.SelectedIndex = 0;
            Prompt.Text = "Check again at the model default.";
            await CaptureAsync("effort-reset", ElementTheme.Light);
            await SendDraft(2);
            Ensure(detail?.ReasoningEffort == null && fixture.Turns == 2 && AgentDebug.IsChecked == false);
        }
        finally { await DisconnectAsync(); }

        async Task SendDraft(int total)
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
}
#endif
