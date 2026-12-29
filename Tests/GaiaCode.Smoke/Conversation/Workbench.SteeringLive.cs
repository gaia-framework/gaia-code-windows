#if GAIA_SMOKE
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private async Task VerifyRemoteSteeringAsync(string sessionId)
    {
        const string prefix = "For Windows steering QA,";
        Ensure(detail is { TargetId: "interactive", State: "running", Steerable: true } &&
            detail.Id == sessionId && detail.History?[0].Prompt.StartsWith(prefix, StringComparison.Ordinal) == true);

        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1050, 800));
        AppWindow.Show(false);
        paneOpen = false;
        LayoutPanes();
        await Task.Delay(350);
        Ensure(CanSteer);
        Ensure(!busy && !requiresRefresh && !dirty);

        var marker = "ORCHID" + Guid.NewGuid().ToString("N")[..6];
        var guidance = $"Change of plan. Report only the exact word {marker} in the report tool's content field.";
        Prompt.Text = guidance;
        await AwaitVoiceAsync(() => Steer.IsEnabled, "Steer available");
        Ensure(Send.IsEnabled);
        await CaptureAsync("live-steering-options", ElementTheme.Dark);
        InvokeButton(Steer);
        await AwaitVoiceAsync(() => !busy && Prompt.Text.Length == 0, "Guidance accepted");
        Ensure(detail?.Id == sessionId && detail.Steering?.Single().Prompt == guidance);
        await CaptureAsync("live-steering-receipt", ElementTheme.Light);

        for (var poll = 0; poll < 80 && detail!.InProgress; poll++)
        {
            await Task.Delay(750);
            await GuardedAsync(RefreshWorkspaceAsync);
        }

        var saved = await connection!.Sessions.GetAsync(sessionId);
        Ensure(saved.State == "review" && saved.QueuedPrompt == null);
        var turn = saved.History!.Single();
        var note = turn.Steering!.Single();
        Ensure(note.Prompt == guidance && note.Status == "applied");
        Ensure(turn.Summary?.Trim() == marker);
        await CaptureAsync("live-steering-applied", ElementTheme.Dark);
    }
}
#endif
