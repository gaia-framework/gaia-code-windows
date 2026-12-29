#if GAIA_SMOKE
using Gaia.Sdk.Code;
using GaiaCode.Controls;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string CompletedStatus = "completed";

    private async Task VerifyContextAsync(ContextButton control, string name, string label,
        string percentLabel, int used, int limit)
    {
        var trigger = (Button)control.FindName("Trigger");
        var ring = (ProgressRing)control.FindName("ContextRing");
        Ensure(Math.Abs(trigger.ActualWidth - 34) < 0.001 && Math.Abs(ring.ActualWidth - 18) < 0.001);
        Ensure(!Descendants<TextBlock>(trigger).Any(block => block.Text.Contains('%')));
        Ensure(AutomationProperties.GetName(trigger).Contains(percentLabel));
        Ensure(ToolTipService.GetToolTip(trigger)?.ToString() == label);

        InvokeButton(trigger);
        var flyout = (Flyout)trigger.Flyout;
        var viewport = (ScrollViewer)flyout.Content;
        var sheet = (StackPanel)viewport.Content;
        await AwaitVoiceAsync(() => sheet.IsLoaded && sheet.ActualWidth > 0, "Display context");
        var meter = (ProgressBar)sheet.FindName("InputMeter");
        var heading = (TextBlock)sheet.FindName("ContextHeading");
        var percent = (TextBlock)sheet.FindName("ContextPercent");
        var measurement = (TextBlock)sheet.FindName("ContextMeasured");
        Ensure(heading.Text == label && percent.Text == percentLabel &&
            Math.Abs(meter.Value - used) < 0.001 && Math.Abs(meter.Maximum - limit) < 0.001);
        Ensure(measurement.Text.StartsWith(percentLabel.StartsWith('≈') ? "Estimated" : "Measured"));
        Ensure(sheet.ActualWidth <= Frame.ActualWidth && viewport.ScrollableWidth == 0);
        var titleStart = heading.TransformToVisual(sheet).TransformPoint(default).X;
        var percentStart = percent.TransformToVisual(sheet).TransformPoint(default).X;
        Ensure(titleStart + heading.ActualWidth < percentStart && percentStart + percent.ActualWidth <= sheet.ActualWidth);
        await RenderProofAsync(name, sheet, true);
        flyout.Hide();
        await Task.Delay(180);
    }

    private const string EditId = "5af35358-3e18-405f-b970-0120a1d00b78";
    private const string CheckId = "f24dd860-34bd-4290-93d4-5f8e8e2a858b";
    private const string CapturedOutput = "✓ 12 layout tests passed\n✓ 3 phone sizes · 390px, 412px and 430px";
    private const string CapturedPatch = """
        ===================================================================
        --- a/src/main.js
        +++ b/src/main.js
        @@ -12,4 +12,5 @@
         function calendar(width) {
        -  const gap = 4;
        +  const compact = width < 480;
        +  const gap = compact ? 8 : 12;
           return layout(week, gap);
         }
        """;

    private sealed partial class ToolsFixture
    {
        public bool WithTools { get; init; }
        public int DetailReads { get; private set; }
        public int Renewals { get; private set; }
    }

    private async Task VerifyToolActivityAsync()
    {
        using var fixture = new ToolsFixture { WithTools = true };
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();
        try
        {
            var peer = connection!;
            var start = DateTimeOffset.UtcNow.AddMinutes(-2);
            var expiry = peer.ExpiresAt;
            Ensure(peer.Renewable);
            await Task.Delay(TimeSpan.FromMilliseconds(2200));
            await CheckPairingAsync(peer, false);
            Ensure(fixture.Renewals == 0);
            await CheckPairingAsync(peer, true);
            if (expiry > DateTimeOffset.UtcNow)
                await Task.Delay(expiry - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(100));
            await CheckPairingAsync(peer, true);
            Ensure(fixture.Renewals == 1 && peer.ExpiresAt > expiry && !peer.Renewable && !Renewal.IsOpen);
            Ensure(DateTimeOffset.UtcNow > expiry && (await peer.Sessions.GetAsync("demo")).Id == "demo");

            var tools = new CodeRunActivity("wide", start, CompletedStatus,
            [
                new("progress", "I checked the calendar grid and adjusted the spacing for smaller screens.", start),
                new("tool", "Edited src/main.js", start.AddSeconds(18))
                {
                    Id = EditId, Operation = "edit", Path = "src/main.js", Additions = 2, Deletions = 1,
                    State = CompletedStatus, HasDetail = true
                },
                new("tool", "Edited tests/layout.test.js", start.AddSeconds(41))
                {
                    Id = Guid.NewGuid().ToString(), Operation = "edit", Path = "tests/layout.test.js",
                    Additions = 17, Deletions = 2, State = CompletedStatus
                },
                new("tool", "Read package.json", start.AddSeconds(45))
                {
                    Id = Guid.NewGuid().ToString(), Operation = "read", Path = "package.json", State = CompletedStatus
                },
                new("tool", "Ran layout tests", start.AddSeconds(73))
                {
                    Id = CheckId, Operation = "check", Command = "npm test -- layout.test.js", State = CompletedStatus, HasDetail = true
                }
            ], start.AddSeconds(75), InputTokens: 95421, OutputTokens: 810)
            {
                Context = new(39000, 128000, 8000, 120000, "estimated", start.AddSeconds(74))
            };

            paneOpen = false;
            var selected = detail!;
            var turn = new CodeTurn(selected.Title, selected.Message!, selected.Model) { Activity = tools, ReasoningEffort = "high" };
            var session = selected with { Version = 5, History = [turn], UpdatedAt = DateTimeOffset.UtcNow, ReasoningEffort = "high" };
            var running = tools with
            {
                Status = "running", FinishedAt = null, Context = tools.Context with { Accuracy = "measured" },
                Entries = [.. tools.Entries[..^1], tools.Entries[^1] with { State = "running", HasDetail = false }]
            };
            Accept(session with { Version = 4, State = "running", History = [turn with { Activity = running, Summary = "" }], Review = null,
                Attempt = "tool-run", Message = null });
            UpdateControls();
            Ensure(ContextMeter.Visibility == Visibility.Visible);
            await Task.Delay(200);
            InvokeButton(Descendants<Button>(CurrentRun).Single(button => button.Name == "ToolGroupButton" &&
                button.Visibility == Visibility.Visible));
            await CaptureAsync("activity-running", ElementTheme.Dark);
            await CaptureContextAsync("activity-context-measured", "33%");
            Ensure(Find(EditId, "OpenFile").Visibility == Visibility.Collapsed);
            Ensure(!Find(CheckId, "ToolButton").IsHitTestVisible && fixture.DetailReads == 0);
            InvokeButton(Descendants<Button>(CurrentRun).Single(button => button.Name == "ToolGroupButton" &&
                button.Visibility == Visibility.Visible));
            await Task.Delay(150);
            Accept(session);
            UpdateControls();
            Ensure(ContextMeter.Visibility == Visibility.Visible);
            await CaptureAsync("activity-group", ElementTheme.Dark);
            await CaptureContextAsync("activity-context");
            var toolsButton = Descendants<Button>(CurrentRun).Single(button => button.Name == "ToolGroupButton"
                && button.Visibility == Visibility.Visible);
            InvokeButton(toolsButton);
            await Task.Delay(200);
            Ensure(fixture.DetailReads == 0);
            InvokeButton(Find(EditId, "ToolButton"));
            await WaitForAsync(() => Descendants<ChangesView>(CurrentRun).Any(view => view.RowCount == 7));
            Ensure(fixture.DetailReads == 1);
            await CaptureAsync("activity-edit", ElementTheme.Dark);
            await VerifyCopyAsync(CapturedPatch[(CapturedPatch.IndexOf('\n') + 1)..],
                Descendants<Button>(CurrentRun).Single(button => button.Name == "CopyPatch"));
            InvokeButton(Find(CheckId, "ToolButton"));
            await WaitForAsync(() => Descendants<TextBlock>(CurrentRun).Any(block => block.Text == CapturedOutput));
            Ensure(fixture.DetailReads == 2);
            var activity = tools with { Entries = [.. tools.Entries, new("progress", "All checks passed.", DateTimeOffset.UtcNow)] };
            Accept(session with { Version = 6, History = [turn with { Activity = activity }] });
            await CaptureAsync("activity-output", ElementTheme.Light);
            Ensure(fixture.DetailReads == 2 && Descendants<ChangesView>(CurrentRun).Single().RowCount == 7 &&
                Descendants<TextBlock>(CurrentRun).Any(block => block.Text == CapturedOutput));
            await VerifyCopyAsync(tools.Entries[^1].Command!, Find(CheckId, "CopyCommand"));
            await VerifyCopyAsync(CapturedOutput, Descendants<Button>(CurrentRun).Single(button => button.Name == "CopyOutput"));
            var scale = Frame.XamlRoot.RasterizationScale;
            AppWindow.ResizeClient(new((int)(410 * scale), (int)(760 * scale)));
            await Task.Delay(200);
            await CaptureAsync("activity-narrow", ElementTheme.Dark);
            Ensure(Conversation.ScrollableWidth == 0 && ContextMeter.ActualWidth > 0);
            Ensure(Generation.ActualWidth > 92 && Generation.ActualWidth <= ComposerFields.ActualWidth);
            await CaptureContextAsync("activity-context-narrow");
            await CaptureAsync("activity-narrow-light", ElementTheme.Light);
            await CaptureContextAsync("activity-context-light");
            AppWindow.ResizeClient(new((int)(1380 * scale), (int)(920 * scale)));
            await Task.Delay(450);
            Ensure(Find(EditId, "OpenFile").Visibility == Visibility.Visible);
            InvokeButton(Find(EditId, "OpenFile"));
            await WaitForAsync(() => !busy && opened?.Path == "src/main.js" && Editor.Visibility == Visibility.Visible);
            await CaptureAsync("activity-file", ElementTheme.Dark);
            Accept(session with { Version = 7, History = [turn, new("Next", "")] });
            Ensure(ContextMeter.Visibility == Visibility.Collapsed);
            Ensure(AutomationProperties.GetName((Button)ContextMeter.FindName("Trigger")).Length == 0);
        }
        finally { await DisconnectAsync(); }

        Task CaptureContextAsync(string name, string percentLabel = "≈33%") =>
            VerifyContextAsync(ContextMeter, name, "Context window", percentLabel, 39000, 120000);

        Button Find(string id, string name) => Descendants<Button>(CurrentRun).Single(button =>
            button.Name == name && button.DataContext is ToolActivity row && row.Entry.Id == id);

        static async Task WaitForAsync(Func<bool> check)
        {
            for (var tick = 0; tick < 45; tick++)
            {
                await Task.Delay(60);
                if (check()) return;
            }
            throw new TimeoutException("Activity disclosure");
        }
    }
}
#endif
