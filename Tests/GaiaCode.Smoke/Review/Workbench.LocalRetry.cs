using System.Text.Json;
using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public CodeSession? LocalRetry { get; init; }
        public bool? WorktreeCurrent { get; set; }
        public int FreshnessReads { get; private set; }
        public int CheckRequests { get; private set; }

        private (object Body, string Status) LocalRetryResponse(string method, string route, bool authenticated,
            JsonElement payload)
        {
            Ensure(authenticated);
            if (LocalRetry is not { Review: { } review, Failure: { } failure } failed)
                throw new InvalidOperationException("Missing local retry fixture.");
            if (method == "GET" && route.EndsWith("/freshness", StringComparison.Ordinal))
            {
                FreshnessReads++;
                return WorktreeCurrent == null
                    ? (new { message = "Agent offline" }, ServiceUnavailable)
                    : (new { current = WorktreeCurrent.Value, failed.Version }, Success);
            }

            CheckRequests++;
            Ensure(method == "POST" && route.EndsWith("/actions", StringComparison.Ordinal));
            Ensure(WorktreeCurrent is true && payload.GetProperty("action").GetString() == "rerun");
            Ensure(payload.GetProperty("version").GetInt64() == failed.Version);
            Ensure(payload.GetProperty("revision").GetString() == review.Revision);
            Ensure(payload.GetProperty("failureId").GetString() == failure.Id);
            Ensure(!payload.TryGetProperty("prompt", out _));
            return (failed with
            {
                State = "review",
                Version = failed.Version + 1,
                Failure = null,
                Review = review with { Checks = [new("Layout", "passed", "ok")] }
            }, Success);
        }
    }

    internal async Task VerifyLocalRetryAsync()
    {
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 490, 800));
        AppWindow.Show(false);
        Entry.Visibility = Visibility.Collapsed;
        Workspace.Visibility = Visibility.Visible;
        await AwaitVoiceAsync(() => Frame.IsLoaded, "Load the local retry window");
        var target = new CodeTarget("studio", "Calendar", "main", "Local Agent", Local: true);
        var task = new CodeSession("local-retry", "Fix dates", target.Name, "feature/calendar", target.Host,
            "Review", "failed", 5, DateTimeOffset.UtcNow, TargetId: target.Id,
            Review: new("saved", "+test", false, [], [new("test.cs", "A")]))
        {
            Failure = new("attempt", "verification", "incomplete", true, "saved")
        };
        using var fixture = new ToolsFixture { LocalRetry = task, WorktreeCurrent = false };
        using var peer = await CodeConnection.PairAsync(fixture.Start(), FixtureToken);
        connection = peer;
        access = new(true, 1, true, true, [target], ["rerun"], WorktreeStatus: true) { FailureRecovery = true };
        Accept(task);
        Prompt.Text = "Unsent draft";
        Ensure(!Interactive && Worktree.Visibility == Visibility.Collapsed);
        Ensure(WorktreeActions.Visibility == Visibility.Visible && CheckWorkspace.Visibility == Visibility.Visible);
        Ensure(FailurePanel.Visibility == Visibility.Visible && RetryVerification.Visibility == Visibility.Visible);

        await RetryVerificationAsync(task);
        Ensure(fixture.FreshnessReads == 1 && fixture.CheckRequests == 0 && !RetryVerification.IsEnabled);
        Ensure(stale && !agentOffline && WorkspaceWarning.IsOpen);
        fixture.WorktreeCurrent = null;
        await VerifyLocalAsync();
        Ensure(agentOffline && !RetryVerification.IsEnabled && fixture.CheckRequests == 0);

        AppWindow.Resize(new Windows.Graphics.SizeInt32(1200, 820));
        fixture.WorktreeCurrent = true;
        await VerifyLocalAsync();
        Ensure(RetryVerification.IsEnabled && !WorkspaceWarning.IsOpen);
        var reads = fixture.FreshnessReads;
        await RetryVerificationAsync(task);
        Ensure(fixture.FreshnessReads == reads + 1 && fixture.CheckRequests == 1);
        Ensure(detail is { State: "review", Version: 6 } && FailurePanel.Visibility == Visibility.Collapsed);
        Ensure(Prompt.Text == "Unsent draft");
        connection = null;
    }
}
