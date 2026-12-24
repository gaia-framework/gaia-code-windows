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

    private bool SupportsShell => CanUseTerminal && detail?.TargetId is { } targetId &&
        access?.Targets?.Any(target => target.Id == targetId && target.Shell) == true;

    private void UpdateTerminal()
    {
        var enabled = SupportsShell;
        var active = enabled && shell != null && shellSession == detail?.Id;
        var input = active && !uncertain && !busy && !sending && !requiresRefresh;
        TerminalHint.Text = enabled
            ? "Five-minute shell in an isolated copy. No network. Files are discarded when the shell ends."
            : "Runs once in an isolated workspace. No network. Output is limited and the command stops after 30 seconds.";
        ShellActions.Visibility = ShellState.Visibility = Show(enabled);
        Interrupt.IsEnabled = input;
        EndShell.IsEnabled = active && !sending && !busy;
        OpenShell.IsEnabled = !sending && !busy && !requiresRefresh;
        OpenShell.Content = active || uncertain ? "Reconnect" : "Open shell";
        Execute.Content = enabled ? "Send" : "Run…";
        Command.PlaceholderText = enabled ? "Type a line and press Enter" : "Enter a command";
        if (enabled)
        {
            Execute.IsEnabled = input;
            Command.IsEnabled = active && !busy && !uncertain;
        }

        if (active && paneOpen && View.SelectedItem?.Text == "Terminal" && !uncertain && !closed)
            shellTimer.Start();
        else
            shellTimer.Stop();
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

    private async void PollConsole(object? sender, object args)
    {
        if (shell == null || reading || sending || busy || connection == null || !SupportsShell || uncertain) return;
        var expected = shell;
        reading = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var next = await connection.ReadShellAsync(shellSession!, expected, timeout.Token);
            if (!sending && ReferenceEquals(expected, shell)) ShowShell(next);
        }
        catch (Exception error) when (IsTransportError(error))
        {
            if (!sending && ReferenceEquals(expected, shell)) await HandleShellErrorAsync(error);
        }
        finally
        {
            reading = false;
        }
    }

    private async Task ConsoleOperationAsync(string op, string? line = null)
    {
        if (busy || sending || connection == null || detail == null || !SupportsShell) return;
        if (op != "open" && (shell == null || shellSession != detail.Id)) return;
        if (op is "line" or "interrupt" && (uncertain || requiresRefresh)) return;

        var current = connection;
        var id = detail.Id;
        var active = shell;
        sending = true;
        UpdateTerminal();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            if (op == "close")
            {
                await current.CloseShellAsync(id, active!, timeout.Token);
                ClearShell();
                ShellState.Text = "Shell ended. The isolated copy was discarded.";
                return;
            }

            if (op == "line") Command.Text = "";
            CodeShell result = op switch
            {
                "open" => await current.OpenShellAsync(id, detail.Version, timeout.Token),
                "line" => await current.SendLineAsync(id, active!, line!, timeout.Token),
                "interrupt" => await current.InterruptShellAsync(id, active!, timeout.Token),
                _ => throw new ArgumentException("Unknown shell operation.", nameof(op))
            };

            if (current != connection || id != detail?.Id || closed) return;
            uncertain = false;
            shellSession = id;
            ShowShell(result);
            Command.Focus(FocusState.Programmatic);
        }
        catch (Exception error) when (IsTransportError(error))
        {
            if (current == connection && id == detail?.Id)
                await HandleShellErrorAsync(error);
        }
        finally
        {
            sending = false;
            if (!closed) UpdateTerminal();
        }
    }

    private void ShowShell(CodeShell next)
    {
        shell = next;
        ShellState.Text = $"Connected · Snapshot {next.Revision[..Math.Min(10, next.Revision.Length)]} · Latest 32 KB";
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

    private async Task HandleShellErrorAsync(Exception error)
    {
        if (error is GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
            or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
        {
            ClearShell();
            if (error is GaiaApiException { StatusCode: HttpStatusCode.Forbidden }) await DisconnectAsync();
            else await ExpireAsync();
            return;
        }

        uncertain = true;
        ShellState.Text = error is GaiaApiException { StatusCode: HttpStatusCode.Conflict }
            ? "The shell is busy or expired. Reconnect to check its state."
            : "Connection interrupted. Reconnect to check the output. Input will not be repeated.";
        UpdateTerminal();
    }

    private void ClearShell()
    {
        shellTimer.Stop();
        shell = null;
        shellSession = null;
        uncertain = false;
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
