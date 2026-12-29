using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private const string FixtureDebugOperation = "debug";
    private const string BrowserAdapter = "browser";

    private sealed partial class ToolsFixture
    {
        private CodeDebugSnapshot? snapshot;

        public List<string> DebugActions { get; } = [];

        public bool Applied { get; private set; }

        public bool DebugOnly { get; set; }
        public string? BrowserJpeg { get; set; }
        public string? RejectAfter { get; set; }

        private object ShellReply(JsonElement payload)
        {
            var operation = payload.GetProperty("op").GetString();
            if (operation == "close")
            {
                snapshot = null;
                return new { closed = true };
            }

            Ensure(operation is "open" or "read" or FixtureDebugOperation);
            if (BrowserJpeg != null)
            {
                if (operation == FixtureDebugOperation)
                {
                    Ensure(payload.GetProperty("sequence").GetInt64() == DebugActions.Count);
                    DebugActions.Add(payload.GetProperty("action").GetString()!);
                    snapshot = new("running", BrowserAdapter, "index.html", "", [], [], []) { Screenshot = BrowserJpeg };
                }
                return new CodeShell(BrowserAdapter, "e85d7204e1a3", DebugActions.Count, "")
                {
                    Adapters = [new(BrowserAdapter, "Chromium", [".html"], [BrowserAdapter, "browserInput"], ["run"])],
                    Dap = true,
                    DebugOnly = true,
                    Debug = snapshot
                };
            }
            if (operation == FixtureDebugOperation)
            {
                Ensure(payload.GetProperty("id").GetString() == "lease");
                Ensure(payload.GetProperty("sequence").GetInt64() == DebugActions.Count);
                Ensure(!payload.TryGetProperty("line", out _));
                var action = payload.GetProperty("action").GetString()!;
                DebugActions.Add(action);
                var state = action switch
                {
                    "start" => "starting",
                    "continue" => "running",
                    "stop" => "ended",
                    _ => "paused"
                };
                var points = payload.TryGetProperty("lines", out var lines)
                    ? lines.Deserialize<int[]>()!
                    : snapshot!.Breakpoints;

                snapshot = new(state, "node", FixtureScript, "Rendering calendar…", points,
                    [new("renderCalendar", FixtureScript, 2, 1), new("start", "src/entry.js", 6, 2)],
                    [new("gap", "10"), new("viewport", "390"), new("style", "object", 20)], 2, "breakpoint")
                {
                    FrameId = 1,
                    ThreadId = 9,
                    Threads = [new(9, "Calendar"), new(10, "Worker")],
                    Points = points.Select(line => new CodeDebugPoint(FixtureScript, line)).ToArray(),
                    Watches = [new("layout.width", "374")],
                    Expanded = [new("padding", "16")]
                };
            }
            else if (operation == "read" && snapshot?.State == "starting")
            {
                snapshot = snapshot with { State = "paused" };
            }

            return new CodeShell("lease", "e85d7204e1a3", DebugActions.Count, "shell transcript")
            {
                Adapters = [
                    new("node", "Node.js", [".js", ".ts"], ["variables", "watches", "conditional", "exceptions", "threads"], ["run", "test"]),
                    new("python", "Python", [".py"], ["watches"], ["run"])
                ],
                DebugOnly = DebugOnly,
                Dap = true,
                Debug = snapshot
            };
        }

        private object RebaseReply(JsonElement payload)
        {
            var initial = new CodeRebasePreview("e85d7204e1a3", "cffa0206a628", "935fb8250627", 2, false,
                [new("layout", "text", [FixtureScript]), new("icon", "binary", ["assets/calendar.png"])]);

            if (!payload.TryGetProperty("apply", out var apply))
                return initial;

            var choices = payload.GetProperty("choices").GetArrayLength();
            Ensure(choices is 2 or 3);
            if (apply.GetBoolean())
            {
                Ensure(choices == 3);
                Applied = true;
                return task with { Version = 5 };
            }

            return choices == 2
                ? initial with { Conflicts = [new("rename", "rename", ["old.ts", "new.ts"])] }
                : initial with { Ready = true, Conflicts = [] };
        }
    }

    private async Task VerifyRebaseAsync(ToolsFixture fixture)
    {
        var api = connection!.Sessions;
        var session = detail!;
        var caps = access!;
        Ensure(RebaseBranch.Visibility == Visibility.Visible);

        var model = new RebaseViewModel(await api.PreviewRebaseAsync(caps, session));
        var dialog = RebaseDialog(session, model);
        var shown = dialog.ShowAsync();
        var body = (StackPanel)((ScrollViewer)dialog.Content).Content;
        var choices = body.Children.OfType<ComboBox>().ToArray();
        Ensure(!dialog.IsPrimaryButtonEnabled);
        choices[0].SelectedIndex = 0;
        Ensure(!dialog.IsPrimaryButtonEnabled);
        choices[1].SelectedIndex = 1;
        Ensure(dialog.IsPrimaryButtonEnabled);
        await CaptureAsync("workspace-rebase", ElementTheme.Light, dialog);
        dialog.Hide();
        await shown;

        model.Advance(await api.ResolveRebaseAsync(caps, session, Guid.NewGuid(), model.Preview, model.Choices));
        Ensure(!model.Complete && model.Choices.Length == 2);
        model.Choose("rename", "task");
        model.Advance(await api.ResolveRebaseAsync(caps, session, Guid.NewGuid(), model.Preview, model.Choices));
        Ensure(model.Preview.Ready && !fixture.Applied);

        dialog = RebaseDialog(session, model);
        shown = dialog.ShowAsync();
        await CaptureAsync("workspace-apply", ElementTheme.Light, dialog);
        dialog.Hide();
        await shown;
        Ensure(!fixture.Applied);
        await api.ApplyRebaseAsync(caps, session, Guid.NewGuid(), model.Preview, model.Choices);
        Ensure(fixture.Applied);
    }

    private async Task VerifyDebuggerAsync(ToolsFixture fixture)
    {
        await ConsoleOperationAsync("open");
        Ensure(shell != null && DebuggerToggle.Visibility == Visibility.Visible);
        DebuggerToggle.IsChecked = true;
        UpdateTerminal();
        var model = DebugPanel.Model;
        model.Script = FixtureScript;
        model.Lines = "2, 4";
        Command.Text = "unsent command";

        async Task Send(string action)
        {
            await ConsoleOperationAsync(FixtureDebugOperation, debug: model.Request(action));
            Ensure(fixture.DebugActions[^1] == action);
        }

        await Send("start");
        ShowShell(await connection!.ReadShellAsync(detail!.Id, shell!));
        Ensure(model.Paused && model.Location.Contains("Line 2"));
        Ensure(model.Frames.Contains("renderCalendar") && model.Variables.Contains("gap = 10"));
        Ensure(model.Advanced && model.Offers("conditional"));
        model.Lines = "2, 8";
        model.Conditions = "gap > 6;";
        await Send("breakpoints");
        model.Expression = "layout.width";
        await Send("watch");
        await Send("restart");
        foreach (var request in new CodeDebugRequest[]
        {
            new("frame") { FrameId = 2 },
            new("thread") { ThreadId = 9 },
            new("exceptions") { Enabled = true },
            new("expand") { Reference = 20 }
        })
        {
            await ConsoleOperationAsync(FixtureDebugOperation, debug: request);
            Ensure(fixture.DebugActions[^1] == request.Action);
        }

        await Send("stepIn");
        await Send("next");
        await Send("stepOut");
        await Send("continue");
        Ensure(model.Running && model.Variables.Length == 0);
        await Send("pause");
        Ensure(Command.Text == "unsent command" && model.Paused);
        await CaptureAsync("workspace-debugger", ElementTheme.Dark);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 560, 720));
        await CaptureAsync("workspace-narrow", ElementTheme.Light);
        await Send("stop");
        Ensure(!model.Active);
        await ConsoleOperationAsync("close");
        Ensure(shell == null && model.Snapshot == null);

        var target = access!.Targets!.Single() with { Local = true, AgentDebug = false };
        access = access with { Targets = [target] };
        fixture.DebugOnly = true;
        Render();
        Ensure(!CanUseTerminal && LocalDebugger && TerminalTab.Header is "Debugger");
        Ensure(AgentDebug.Visibility == Visibility.Collapsed);
        Ensure(WorkspaceExtensions.Visibility == Visibility.Collapsed);
        Ensure(RebaseBranch.Visibility == Visibility.Collapsed);
        await ConsoleOperationAsync("open");
        Ensure(shell?.DebugOnly is true && DebugPanel.Visibility == Visibility.Visible);
        Ensure(ShellInput.Visibility == Visibility.Collapsed && Interrupt.Visibility == Visibility.Collapsed);
        await CaptureAsync("workspace-local-debugger", ElementTheme.Light);
        await ConsoleOperationAsync("close");
        Ensure(shell == null);
    }
}
