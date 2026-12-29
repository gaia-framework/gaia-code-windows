#if GAIA_SMOKE
using System.Text.Json;
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string StoppedStatus = "stopped";

    private sealed partial class ToolsFixture
    {
        public bool DisabledSpeech { get; init; }
        public string? StopCase { get; set; }
        public int StopWrites { get; private set; }
        private bool FailStatusRead { get; set; }

        private (object Body, string Status) StopResponse(JsonElement body)
        {
            var before = CurrentSession;
            Ensure(before.CanStop && before.Attempt == body.GetProperty("attempt").GetString());
            Ensure(before.Version == body.GetProperty("version").GetInt64());
            Ensure(body.GetProperty("requestId").GetGuid() != Guid.Empty);
            StopWrites++;

            if (StopCase is "replacement" or "conflict")
            {
                if (StopCase == "replacement")
                    Update = before with { Version = before.Version + 1, Attempt = "new-job", Approval = null };
                return (new { message = "Run changed." }, "409 Conflict");
            }

            Update = before with
            {
                Version = before.Version + 1,
                State = StopCase == "pending" ? "stopping" : StoppedStatus,
                Approval = null,
                Message = StopCase == "pending" ? null : "Task stopped."
            };
            if (StopCase is "lost" or "offline")
            {
                FailStatusRead = StopCase == "offline";
                return (new { message = "Lost stop response." }, "503 Service Unavailable");
            }
            return (Update, "200 OK");
        }
    }

    internal async Task VerifyStopAsync()
    {
        if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PIPE") is { Length: > 0 } pipe)
        {
            await VerifyRemoteStopAsync(pipe);
            return;
        }

        using var fixture = new ToolsFixture { WithApprovals = true, DisabledSpeech = true };
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1410, 920));
        AppWindow.Show(false);
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();

        try
        {
            const string draft = "Follow up on the narrow layout tests.";
            await VerifyStopLayoutAsync();
            Ensure(callPanel?.HistoryUnavailable == true && VoiceHistory.Visibility == Visibility.Collapsed);
            Prompt.Text = draft;
            await TryStopAsync(fixture, "pending");
            Ensure(detail?.State == "stopping" && StopSpinner.IsActive && !Stop.IsEnabled);
            await CaptureAsync("stop-confirmed-stopping", ElementTheme.Dark);
            fixture.Update = detail! with { Version = detail.Version + 1, State = StoppedStatus, Message = "Task stopped." };
            await ReadStatusAsync(connection!, detail);
            Ensure(detail?.State == StoppedStatus && !StopSpinner.IsActive && Send.IsEnabled);
            await CaptureAsync("stop-confirmed-stopped", ElementTheme.Light);

            await TryStopAsync(fixture, "lost");
            Ensure(detail?.State == StoppedStatus && !Feedback.IsOpen && !StopSpinner.IsActive);
            await TryStopAsync(fixture, "replacement");
            Ensure(detail?.Attempt == "new-job" && Feedback.IsOpen && Feedback.Message.Contains("Another run"));
            await CaptureAsync("stop-new-attempt", ElementTheme.Dark);

            AppWindow.ResizeClient(new(425, 560));
            await Task.Delay(300);
            await TryStopAsync(fixture, "conflict");
            Ensure(detail?.State == "running" && Feedback.IsOpen && Feedback.Message.Contains("still active"));
            Ensure(Stop.IsEnabled && Stop.Visibility == Visibility.Visible);
            await CaptureAsync("stop-retry", ElementTheme.Light);

            await TryStopAsync(fixture, "offline");
            Ensure(pendingStop != null && StopSpinner.IsActive && !Stop.IsEnabled && !ApproveTools.IsEnabled && !Send.IsEnabled);
            await CaptureAsync("stop-offline", ElementTheme.Dark);
            await ReadStatusAsync(connection!, detail!);
            Ensure(pendingStop == null && !Feedback.IsOpen && !StopSpinner.IsActive);
            Ensure(detail?.State == StoppedStatus && !requiresRefresh && fixture.StopWrites == 5);
            Ensure(Prompt.Text == draft && Send.IsEnabled && fixture.Decisions.Count == 0);
            await CaptureAsync("stop-recovered", ElementTheme.Light);
            Ensure(Thread.Visibility == Visibility.Visible && Body.Visibility == Visibility.Collapsed);
        }
        finally { await DisconnectAsync(); }
    }

    private async Task TryStopAsync(ToolsFixture fixture, string mode)
    {
        fixture.StopCase = mode;
        var writes = fixture.StopWrites;
        Accept(fixture.AskPermission(mode));
        UpdateControls();
        await Task.Delay(100);
        Ensure(Stop.IsEnabled && Stop.Visibility == Visibility.Visible);
        InvokeButton(Stop);
        for (var attempt = 0; attempt < 100 && (busy || fixture.StopWrites == writes); attempt++)
            await Task.Delay(60);
        Ensure(!busy && !requiresRefresh && fixture.StopWrites == writes + 1);
    }

    private async Task VerifyStopLayoutAsync()
    {
        var scale = Frame.XamlRoot.RasterizationScale;
        (int Width, int Height)[] sizes =
        [
            (1907, 1031), (1271, 687), (1090, 720), (980, 365),
            (760, 520), (405, 735), (360, 550), (1440, 900)
        ];
        var light = false;
        foreach (var (width, height) in sizes)
        {
            AppWindow.ResizeClient(new((int)(width * scale), (int)(height * scale)));
            await Task.Delay(180);

            await CaptureAsync($"stop-layout-{width}", light ? ElementTheme.Light : ElementTheme.Dark);
            Ensure(Thread.Visibility == Visibility.Visible);
            Ensure(InBounds(Thread, Composer) && InBounds(Thread, Conversation));
            Ensure(InBounds(Composer, Send) && InBounds(Composer, Prompt));
            if (Body.Visibility == Visibility.Visible)
                Ensure(InBounds(Body, View) && InBounds(Body, Review));
            else if (width == 360)
            {
                Ensure(ResumeTools.Visibility == Visibility.Visible);
                InvokeButton(ResumeTools);
                await CaptureAsync("stop-layout-360-open", ElementTheme.Light);
                Ensure(Body.Visibility == Visibility.Visible && InBounds(Body, View));
                View.SelectedItem = ChecksTab;
                View.SelectedItem = View.Items[0];
                LayoutPanes();
                Ensure(Body.Visibility == Visibility.Visible && Review.Visibility == Visibility.Visible);
                ClosePane(View, new RoutedEventArgs());
                Ensure(Thread.Visibility == Visibility.Visible);
            }
            light = !light;
        }

        static bool InBounds(FrameworkElement parent, FrameworkElement child)
        {
            var x = child.TransformToVisual(parent).TransformPoint(default).X;
            return child.ActualWidth > 0 && x >= -1 && x + child.ActualWidth <= parent.ActualWidth + 1;
        }
    }

    private async Task VerifyRemoteStopAsync(string pipe)
    {
        var endpoint = new Uri(Environment.GetEnvironmentVariable("GAIA_SMOKE_ENDPOINT")!);
        var id = Environment.GetEnvironmentVariable("GAIA_SMOKE_STOP_SESSION");
        Ensure(endpoint.IsLoopback && !string.IsNullOrWhiteSpace(id));
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1260, 800));
        AppWindow.Show(false);
        var code = await ReadFixturePairAsync(pipe);
        try
        {
            await GuardedAsync(() => ConnectAsync(endpoint, code));
            if (detail?.Id != id)
                await GuardedAsync(() => OpenAsync(id!));
            Ensure(detail?.Id == id && detail is { State: "running", Attempt.Length: > 0 });
            await CaptureAsync("live-stop-running", ElementTheme.Dark);
            var expected = detail!.Attempt;
            Ensure(Stop.IsEnabled && Stop.Visibility == Visibility.Visible && detail.Id == id);
            InvokeButton(Stop);
            for (int index = 0; index < 200 && (busy || detail?.State != StoppedStatus); index++)
                await Task.Delay(100);
            Ensure(!busy && pendingStop == null && !requiresRefresh && !Feedback.IsOpen);
            Ensure(detail?.Id == id && detail!.Attempt == expected && detail.State == StoppedStatus);
            Ensure(Stop.Visibility == Visibility.Collapsed && !StopSpinner.IsActive);
            await CaptureAsync("live-stop-complete", ElementTheme.Light);
            var fresh = await connection!.Sessions.GetAsync(id!);
            Ensure(fresh.State == StoppedStatus && fresh.Attempt == expected);
        }
        finally { await DisconnectAsync(); }
    }
}
#endif
