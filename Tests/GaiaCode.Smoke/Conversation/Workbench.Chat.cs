using System.Diagnostics;
using System.Text.Json;
using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string ReminderSession = "three";

    private sealed partial class ToolsFixture
    {
        public bool WithChat { get; init; }
        public List<string> ChatReads { get; } = [];
        public List<string> ChatWrites { get; } = [];

        private static CodeSession Conversation(string id) => new(id, id switch
        {
            "one" => "Choose a calendar layout",
            "two" => "Organize recurring meetings",
            _ => "Plan calendar reminders"
        }, "Chat", "", "GAIA", "gpt-5.4", "review", 1, DateTimeOffset.UtcNow, TargetId: "@chat",
            History: [new("How could reminders work?", "Start with a per-event reminder and a time zone.")])
        {
            ChatOnly = true,
            SuggestedTargetId = "managed"
        };

        private object ChatReply(string method, string route, JsonElement payload)
        {
            if (method == "GET")
            {
                ChatReads.Add(route);
                return route switch
                {
                    SessionsPath => new CodeSessionList([Conversation("one"), Conversation("two")]),
                    SessionsPath + "/one" => Conversation("one"),
                    SessionsPath + "/two" => Conversation("two"),
                    _ => throw new InvalidOperationException("Unexpected read for a session outside the paired account.")
                };
            }

            Ensure(method == "POST" && payload.GetProperty("requestId").GetGuid() != Guid.Empty);
            ChatWrites.Add(route);
            if (route == SessionsPath)
            {
                Ensure(payload.GetProperty("chatOnly").GetBoolean());
                Ensure(payload.EnumerateObject().All(item => item.Name is "requestId" or "prompt" or "chatOnly" or "model" or "reasoningEffort"));
                return Conversation(ReminderSession);
            }

            Ensure(route == SessionsPath + "/" + ReminderSession + "/turns" && payload.GetProperty("targetId").GetString() == "managed");
            Ensure(!payload.TryGetProperty("chatOnly", out _) && payload.GetProperty("version").GetInt64() == 1);
            var chat = Conversation(ReminderSession);
            return chat with
            {
                ChatOnly = false, Version = 2, TargetId = "managed", Repository = "Calendar", Host = "Managed",
                Branch = "feature/reminders", SuggestedTargetId = null,
                Review = new CodeReview("abc123", "", false, [new("Calendar", "passed", "All tests passed")]),
                History = [.. chat.History ?? throw new InvalidDataException("Missing chat history."),
                    new("Find the reminder code.", "See calendar/reminders.ts.")]
            };
        }
    }

    internal async Task VerifyChatHandoffAsync(string? requested)
    {
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1120, 850));
        AppWindow.Show(false);
        await AwaitVoiceAsync(() => Frame.IsLoaded, "Load chat");
        ArgumentNullException.ThrowIfNull(requested);
        Ensure(requested == "two");
        await ReceiveSessionAsync(requested);
        Ensure(connection == null && pendingLink == "two");
        if (SmokeCapture) await CaptureAsync("link-pair", ElementTheme.Dark);

        using var fixture = new ToolsFixture { WithChat = true };
        var server = fixture.Start();
        await GuardedAsync(() => ConnectAsync(server, FixtureToken));
        Ensure(detail?.Id == "two" && pendingLink == null);
        await ReceiveSessionAsync("not-listed");
        Ensure(detail?.Id == "two" && !fixture.ChatReads.Any(route => route.EndsWith("/not-listed", StringComparison.Ordinal)));

        await VerifyWarmActivationAsync();
        Ensure(connection != null && fixture.ChatWrites.Count == 0);

        InvokeButton(Create);
        await AwaitVoiceAsync(() => detail == null && !busy, "Open chat composer");
        Ensure(RepositoryRow.Visibility == Visibility.Collapsed && BranchOptions.Visibility == Visibility.Collapsed);
        Prompt.Text = "How could reminders work?";
        await AwaitVoiceAsync(() => Send.IsEnabled, "Ready to chat");
        if (SmokeCapture) await CaptureAsync("start-chat", ElementTheme.Dark);
        InvokeButton(Send);
        await AwaitVoiceAsync(() => detail?.Id == ReminderSession && !busy, "Start without a checkout");
        Ensure(RepositoryRow.Visibility == Visibility.Collapsed && Target.SelectedItem == null &&
            CheckCard.Visibility == Visibility.Collapsed);
        if (SmokeCapture) await CaptureAsync("suggested-repo", ElementTheme.Dark);

        InvokeButton(UseRepository);
        await AwaitVoiceAsync(() => RepositoryRow.Visibility == Visibility.Visible, "Show available repositories");
        Prompt.Text = "Find the reminder code.";
        Ensure(!Send.IsEnabled);
        Target.SelectedIndex = 0;
        Target.IsDropDownOpen = false;
        await AwaitVoiceAsync(() => Send.IsEnabled, "Explicit repository");
        if (SmokeCapture) await CaptureAsync("attach-repo", ElementTheme.Dark);
        InvokeButton(Send);
        await AwaitVoiceAsync(() => detail is { Id: ReminderSession, Version: 2 } && !busy, "Attach repository");
        Ensure(StartPanel.Visibility == Visibility.Collapsed && detail?.History?.Length == 2 && fixture.ChatWrites.Count == 2);
        if (SmokeCapture) await CaptureAsync("attached", ElementTheme.Dark);
        timer.Stop();
        connection?.Dispose();
        connection = null;
    }

    private async Task VerifyWarmActivationAsync()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate this process.");
        var launch = new ProcessStartInfo(exe, "--open-session \"gaia-code://session/one\"")
        {
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        using var child = Process.Start(launch) ?? throw new InvalidOperationException("Cannot launch the second process.");
        await AwaitVoiceAsync(() => child.HasExited && detail?.Id == "one" && !busy, "Receive redirected session", 45);
    }
}
