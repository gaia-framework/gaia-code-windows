using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using System.Net;
using System.Text.Json;
using Windows.System;
using Windows.UI.Core;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private readonly DispatcherTimer shellTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string? shellSession;
    private CodeShell? shell;
    private bool sending;
    private bool reading;
    private bool uncertain;
    private bool waitingForFrame;
    private bool unconfirmedInput;

    private bool LocalDebugger => access?.CanUseLocalDebugger(detail) == true;

    private bool SupportsShell => LocalDebugger || CanUseTerminal && detail?.TargetId is { } targetId &&
        access?.Targets?.Any(target => target.Id == targetId && target.Shell) == true;

    private void UpdateTerminal()
    {
        var enabled = SupportsShell;
        var active = enabled && shell != null && shellSession == detail?.Id;
        var input = active && !uncertain && !busy && !sending && !requiresRefresh;
        var dap = active && shell?.AvailableAdapters.Length > 0;
        var debugOnly = LocalDebugger || shell?.DebugOnly == true;
        var debuggerOpen = dap && (debugOnly || DebuggerToggle.IsChecked == true);
        DebuggerToggle.Visibility = Show(dap && !debugOnly);
        Interrupt.Visibility = Show(!debugOnly && active);
        DebugPanel.Visibility = Show(debuggerOpen);
        DebugPanel.SetPreviewVisible(debuggerOpen && !uncertain && paneOpen && View.SelectedItem == TerminalTab);
        ShellTranscript.Visibility = ShellInput.Visibility = Show(!debuggerOpen && !debugOnly);
        DebugPanel.IsEnabled = input;
        WorkspaceExtensions.Visibility = Show(access?.AvailableExtensions(detail).Length > 0);
        WorkspaceExtensions.IsEnabled = !dirty && !busy && !sending && !requiresRefresh;
        RebaseBranch.IsEnabled = !dirty && !busy && !sending && !requiresRefresh && !stale;
        TerminalHint.Text = (LocalDebugger, debugOnly, enabled) switch
        {
            (true, _, _) => "Isolated debugger only. Commands in your local checkout are disabled.",
            (_, true, _) => "An isolated debugger copy is active. Choose End debugger to open a command shell.",
            (_, _, true) => "Isolated shell. No external network. Files are discarded when the shell ends.",
            _ => "Runs once in an isolated workspace. No network. Output is limited and the command stops after 30 seconds."
        };
        ShellActions.Visibility = ShellState.Visibility = Show(enabled);
        Interrupt.IsEnabled = input;
        EndShell.Visibility = Show(active);
        ShellSessionActions.Visibility = Show(active);
        EndShell.IsEnabled = active && !sending && !busy;
        OpenShell.IsEnabled = !sending && !busy && !requiresRefresh;
        if (uncertain && sending)
            OpenShell.Content = "Connecting…";
        else if (active || uncertain)
            OpenShell.Content = "Reconnect";
        else
            OpenShell.Content = debugOnly ? "Open debugger" : "Open shell";
        EndShell.Content = debugOnly ? "End debugger" : "End shell";
        Execute.Content = enabled ? "Send" : "Run…";
        Command.PlaceholderText = enabled ? "Type a line and press Enter" : "Enter a command";
        if (enabled)
        {
            Execute.IsEnabled = input;
            Command.IsEnabled = active && !busy && !uncertain;
        }

        UpdateApp();
        bool renewableApp = View.SelectedItem == AppTab && Browser.Open && shell?.IdleTimeoutSeconds > 0;
        if (active && paneOpen && (View.SelectedItem == TerminalTab || LiveRefresh || StartingApp || renewableApp) &&
            !uncertain && !closed)
            shellTimer.Start();
        else
            shellTimer.Stop();
    }

    private void FitShellActions(object sender, SizeChangedEventArgs args)
    {
        ShellActions.Orientation = args.NewSize.Width < 430
            ? Microsoft.UI.Xaml.Controls.Orientation.Vertical
            : Microsoft.UI.Xaml.Controls.Orientation.Horizontal;
    }

    private async void OpenConsole(object sender, RoutedEventArgs args)
        => await ConsoleOperationAsync("open");

    private async void CloseConsole(object sender, RoutedEventArgs args)
        => await ConsoleOperationAsync("close");

    private async void BreakConsole(object sender, RoutedEventArgs args)
        => await ConsoleOperationAsync("interrupt");

    private async void OnCommandKey(object sender, KeyRoutedEventArgs args)
    {
        if (!SupportsShell) return;
        if (args.Key == VirtualKey.Enter)
        {
            args.Handled = true;
            await SubmitLineAsync();
        }
        else if (args.Key == VirtualKey.C && Command.SelectionLength == 0 &&
            InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down))
        {
            args.Handled = true;
            await ConsoleOperationAsync("interrupt");
        }
    }

    private async Task SubmitLineAsync()
    {
        if (Command.Text.Any(char.IsControl))
        {
            Warn("Send a single line without control characters.");
            return;
        }

        await ConsoleOperationAsync("line", Command.Text);
    }

    private void PollConsole(object? sender, object args) =>
        Observe(PollConsoleAsync(), "Couldn’t refresh the terminal.");

    private async Task PollConsoleAsync()
    {
        if (shell == null || reading || sending || busy || connection == null || !SupportsShell || uncertain ||
            !PanelVisible) return;
        if (View.SelectedItem == AppTab)
        {
            if (pendingFrame != null || requiresRefresh) return;
            QueueAppResize();
            if (LiveRefresh && !viewportTimer.IsEnabled)
            {
                pendingFrame = ConsoleOperationAsync("debug", debug: new("capture"), automatic: true);
                try { await pendingFrame; }
                finally { pendingFrame = null; }
                return;
            }

            // A visible, paused preview should not need to download a new frame to stay usable.
            if (!StartingApp && (shell.IdleTimeoutSeconds is not > 0 ||
                Environment.TickCount64 - lastShellRead < Math.Clamp(shell.IdleTimeoutSeconds.Value / 2, 1, 60) * 1000L))
                return;
        }

        var expected = shell;
        reading = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var next = await connection.ReadShellAsync(shellSession!, expected, timeout.Token);
            if (!closed && !sending && !uncertain && ReferenceEquals(expected, shell)) ShowShell(next);
        }
        catch (Exception error) when (IsTransportError(error))
        {
            if (!closed && !sending && !uncertain && ReferenceEquals(expected, shell))
                await HandleShellErrorAsync(error, "read");
        }
        finally
        {
            reading = false;
        }
    }

    private void ToggleDebugger(object sender, RoutedEventArgs args)
    {
        UpdateTerminal();
    }

    private void DebugRequested(CodeDebugRequest request) =>
        Observe(ConsoleOperationAsync("debug", debug: request), "Couldn’t confirm the debugger action.");

    private async Task ConsoleOperationAsync(string op, string? line = null, CodeDebugRequest? debug = null,
        bool automatic = false)
    {
        // A capture advances the same sequence as input. Keep at most one gesture waiting,
        // and never apply coordinates or text to a different frame or a different task.
        if (!automatic && pendingFrame is { } pending)
        {
            if (waitingForFrame) return;
            var expected = shell?.Id;
            var session = detail?.Id;
            var tab = View.SelectedItem;
            var frame = shell?.Debug?.Screenshot;
            waitingForFrame = true;
            try { await pending; }
            finally { waitingForFrame = false; }

            if (closed || expected != shell?.Id || session != detail?.Id || tab != View.SelectedItem || !paneOpen)
                return;
            if (!uncertain && debug?.Action is ("click" or "browserInput") && frame != shell?.Debug?.Screenshot)
            {
                Warn("The page changed before your input was sent. Check the new view and try again.");
                return;
            }
        }

        if (closed || busy || sending || connection == null || detail == null || !SupportsShell)
            return;
        if (op != "open" && (shell == null || shellSession != detail.Id))
            return;
        if (op is "line" or "interrupt" or "debug" && (uncertain || requiresRefresh))
            return;
        if (op is "line" or "interrupt" && (LocalDebugger || shell?.DebugOnly == true))
            return;
        if (op == "debug" && (debug == null || shell?.Dap != true))
            return;

        var current = connection;
        var id = detail.Id;
        var active = shell;
        bool Current() => current == connection && id == detail?.Id && !closed && ReferenceEquals(active, shell);
        if (!automatic)
        {
            sending = true;
            UpdateTerminal();
        }
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(debug?.Action == "start" ? 120 : 20));
            if (op == "close")
            {
                await current.CloseShellAsync(id, active!, timeout.Token);
                if (!Current()) return;
                ClearShell();
                ShellState.Text = "Shell ended. The isolated copy was discarded.";
                return;
            }

            if (op == "line")
                Command.Text = "";

            CodeShell result = op switch
            {
                "debug" => await current.DebugAsync(id, active!, debug!, timeout.Token),
                "open" when View.SelectedItem == AppTab => await current.OpenDebugShellAsync(id, detail.Version, timeout.Token),
                "open" => await current.OpenShellAsync(id, detail.Version, timeout.Token),
                "line" => await current.SendLineAsync(id, active!, line!, timeout.Token),
                "interrupt" => await current.InterruptShellAsync(id, active!, timeout.Token),
                _ => throw new ArgumentException("Unknown shell operation.", nameof(op))
            };

            if (!Current()) return;
            if (op == "open" && uncertain)
            {
                // The guest may have applied the gesture before losing the response. The
                // last JPEG in its snapshot can predate that gesture. Capture, never replay.
                if (result.Id == active?.Id && result.Sequence < active.Sequence)
                    throw new JsonException("The reconnect returned an older shell snapshot.");
                if (result.Debug is { Runtime: "browser", State: "running" } &&
                    result.AvailableAdapters.Any(adapter => adapter.Id == "browser" && adapter.Offers("browser")))
                {
                    result = await current.DebugAsync(id, result, new("capture"), timeout.Token);
                    if (!Current()) return;
                    if (result.Debug is { State: "running", Screenshot: null or "" })
                        throw new JsonException("The browser did not return a fresh image.");
                }
            }
            uncertain = false;
            unconfirmedInput = false;
            if (debug is { Operation: "text" } && debug.Text == AppText.Text)
                AppText.Text = "";
            shellSession = id;
            ShowShell(result);
            if (!automatic && View.SelectedItem == TerminalTab && DebugPanel.Visibility != Visibility.Visible)
                Command.Focus(FocusState.Programmatic);
        }
        catch (Exception error) when (IsTransportError(error))
        {
            if (Current()) await HandleShellErrorAsync(error, op, debug);
        }
        finally
        {
            if (!automatic) sending = false;
            if (!closed) UpdateTerminal();
        }
    }

    private void ShowShell(CodeShell next)
    {
        lastShellRead = Environment.TickCount64;
        shell = next;
        if (next.Dap && View.SelectedItem != AppTab)
            DebugPanel.ShowSnapshot(next, $"{pairedEndpoint}\n{shellSession}");
        else if (!next.Dap)
            DebugPanel.Reset();

        UpdateTerminal();
        ShellState.Text = $"Connected · Snapshot {next.Revision[..Math.Min(10, next.Revision.Length)]}";
        if (next.DebugOnly && next.AvailableAdapters.Length == 0)
            ShellState.Text = "No debugger is available for this workspace.";
        if (Output.Text == next.Output) return;
        bool atBottom = Transcript.ScrollableHeight - Transcript.VerticalOffset < 24;
        Output.Text = next.Output;
        if (atBottom)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!closed) Transcript.ChangeView(null, Transcript.ScrollableHeight, null, true);
            });
    }

    private static bool IsTransportError(Exception error) => error is HttpRequestException or JsonException
        or GaiaApiException or OperationCanceledException or ArgumentException;

    private async Task HandleShellErrorAsync(Exception error, string op, CodeDebugRequest? debug = null)
    {
        if (error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
            or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
        {
            ClearShell();
            if (error is GaiaApiException { StatusCode: HttpStatusCode.Forbidden }) await DisconnectAsync();
            else await ExpireAsync();
            return;
        }

        if (!uncertain && error is GaiaApiException { StatusCode: HttpStatusCode.UnprocessableEntity })
        {
            ShellState.Text = "The debugger rejected that setting. Check the path, lines and selected adapter.";
            if (View.SelectedItem == AppTab)
            {
                AppAuto.IsChecked = false;
                Warn("The app request was rejected. Check the HTML path, browser support and snapshot.");
            }
            if (shell != null && shell.Dap)
                DebugPanel.ShowSnapshot(shell, $"{pairedEndpoint}\n{shellSession}");

            return;
        }

        uncertain = true;
        unconfirmedInput |= op is "line" or "interrupt" ||
            op == "debug" && debug is not ({ Action: "capture" } or { Operation: "resize" });
        if (debug is { Operation: "text" } && debug.Text == AppText.Text)
            AppText.Text = "";
        ShellState.Text = error switch
        {
            _ when unconfirmedInput => "The last action may have completed. Reconnect to check the result. Nothing will be resent.",
            GaiaApiException { StatusCode: HttpStatusCode.Conflict } => "This copy is busy or expired. Reconnect to check its state.",
            _ when Browser.Open => "The page could not refresh. Reconnect to get a new preview.",
            _ => "Connection interrupted. Reconnect to check the workspace."
        };
        UpdateTerminal();
    }

    private void ClearShell()
    {
        shellTimer.Stop();
        shell = null;
        shellSession = null;
        DebuggerToggle.IsChecked = false;
        DebugPanel.Reset();
        ResetApp();
        uncertain = false;
        unconfirmedInput = false;
        Output.Text = ShellState.Text = Command.Text = "";
    }

    private async Task ReleaseShellAsync()
    {
        var previous = shell;
        var id = shellSession;
        ClearShell();
        if (previous == null || id == null || connection == null) return;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await connection.CloseShellAsync(id, previous, timeout.Token);
        }
        catch (Exception error) when (IsTransportError(error))
        {
            Warn("Couldn’t confirm shell closure. The sandbox expires automatically.");
        }
    }
}
