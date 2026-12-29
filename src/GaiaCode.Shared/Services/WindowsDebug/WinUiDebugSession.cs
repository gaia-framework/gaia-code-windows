using System.Diagnostics;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace GaiaCode.Services.WindowsDebug;

public sealed record WinUiFrame(int Id, string Name, int Line, WinUiSource? Source)
{
    public string Caption => Source == null ? Name : $"{Name}  ·  {Source.Name}:{Line}";
}

public sealed record WinUiStop(string Reason, int Thread, WinUiFrame[] Frames);

public sealed record WinUiVariable(string Name, string Value, int Reference)
{
    public string Caption => $"{Name} = {Value}";
}

/// <summary>One user-approved desktop build. No PID, socket, shell command or argument can be supplied by a caller.</summary>
public sealed class WinUiDebugSession(WinUiBuild build, string archive) : IAsyncDisposable
{
    private Process? owned;
    private DebugProtocol? protocol;
    private readonly System.Threading.Lock shutdownGate = new();
    private Task shutdown = Task.CompletedTask;
    private bool attached;
    private bool disposed;

    public bool IsConnected => protocol != null;
    public bool OwnsRunningApp => owned is { HasExited: false };
    public event Action<WinUiStop>? Paused;
    public event Action? Resumed;
    public event Action? AppExited;
    public event Action<string>? Ended;
    public event Action<string>? Output;

    public void StartApp()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsConnected || !shutdown.IsCompleted || OwnsRunningApp)
            throw new InvalidOperationException("An app is already running.");

        using var lease = build.LockAndVerify();
        var info = new ProcessStartInfo(build.Executable)
        {
            WorkingDirectory = Path.GetDirectoryName(build.Executable)!,
            UseShellExecute = false
        };
        NetCoreAdapter.Sanitize(info);

        owned?.Dispose();
        owned = Process.Start(info) ?? throw new InvalidOperationException("The app could not be started.");
        _ = owned.SafeHandle;
        owned.Exited += (_, _) => AppExited?.Invoke();
        owned.EnableRaisingEvents = true;
    }

    public async Task ConnectAsync(bool attach, WinUiSource source, int[] lines,
        IEnumerable<KeyValuePair<WinUiSource, int[]>>? additional = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsConnected || !shutdown.IsCompleted || attach != OwnsRunningApp)
            throw new InvalidOperationException("Choose launch for a new app, or attach to the app you started here.");

        Validate(source, lines);
        using var lease = build.LockAndVerify();
        var peer = new DebugProtocol(archive);
        protocol = peer;
        attached = attach;
        try
        {
            await peer.SendAsync("initialize", new
            {
                adapterID = "coreclr",
                clientID = "gaia-code-windows",
                pathFormat = "path",
                linesStartAt1 = true,
                columnsStartAt1 = true,
                supportsRunInTerminalRequest = false,
                supportsVariableType = true
            });

            if (attach)
            {
                if (owned == null || owned.HasExited || !string.Equals(owned.MainModule?.FileName, build.Executable,
                    StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The app is no longer available for attachment.");

                await peer.SendAsync("attach", new { processId = owned.Id, justMyCode = true });
            }
            else
            {
                await peer.SendAsync("launch", new
                {
                    program = build.Executable,
                    cwd = Path.GetDirectoryName(build.Executable),
                    console = "internalConsole",
                    stopAtEntry = false,
                    justMyCode = true
                });
            }

            await SetBreakpointsAsync(source, lines);
            foreach (var pair in additional ?? [])
                await SetBreakpointsAsync(pair.Key, pair.Value);

            await peer.SendAsync("configurationDone", new { });
            _ = ObserveAsync(peer);
        }
        catch
        {
            await DisconnectAsync();
            throw;
        }
    }

    private DebugProtocol Peer => protocol ?? throw new InvalidOperationException("Open the debugger first.");

    private void Validate(WinUiSource source, int[] lines)
    {
        if (!build.Sources.Contains(source) || !CodeDebugRequest.ValidLines(lines))
            throw new ArgumentException("Choose a source file and valid lines from this build.");

        var text = source.ReadLines();
        if (lines.Any(line => line > text.Length))
            throw new ArgumentException("Select a line in the current file.");
    }

    public async Task<int[]> SetBreakpointsAsync(WinUiSource source, int[] lines)
    {
        Validate(source, lines);
        var body = await Peer.SendAsync("setBreakpoints", new
        {
            source = new { path = source.Path, name = source.Name },
            breakpoints = lines.Select(line => new { line }),
            sourceModified = false
        });

        return body.GetProperty("breakpoints").EnumerateArray()
            .Where(point => point.GetProperty("verified").GetBoolean() && point.TryGetProperty("line", out _))
            .Select(point => point.GetProperty("line").GetInt32()).ToArray();
    }

    public Task StepAsync(string action, int thread)
    {
        if (action is not ("next" or "stepIn" or "stepOut" or "continue") || thread <= 0)
            throw new ArgumentException("Choose a valid step while paused.");

        return Peer.SendAsync(action, new { threadId = thread });
    }

    public async Task PauseAsync()
    {
        var peer = Peer;
        var threads = await peer.SendAsync("threads", new { });
        var available = threads.GetProperty("threads");
        if (available.GetArrayLength() == 0)
            throw new InvalidOperationException("No running thread is available to pause.");

        int threadId = available[0].GetProperty("id").GetInt32();
        await peer.SendAsync("pause", new { threadId });
    }

    private async Task<WinUiStop> InspectAsync(DebugProtocol peer, JsonElement body)
    {
        int threadId = body.GetProperty("threadId").GetInt32();
        var trace = await peer.SendAsync("stackTrace", new { threadId, startFrame = 0, levels = 48 });
        var frames = trace.GetProperty("stackFrames").EnumerateArray().Take(48).Select(frame =>
        {
            var path = frame.TryGetProperty("source", out var source) && source.TryGetProperty("path", out var file)
                ? file.GetString() : null;
            var local = build.Sources.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
            return new WinUiFrame(frame.GetProperty("id").GetInt32(), frame.GetProperty("name").GetString() ?? "",
                frame.GetProperty("line").GetInt32(), local);
        }).ToArray();

        return new(body.GetProperty("reason").GetString() ?? "Paused", threadId, frames);
    }

    public async Task<WinUiVariable[]> LocalsAsync(WinUiFrame frame)
    {
        var body = await Peer.SendAsync("scopes", new { frameId = frame.Id });
        var result = new List<WinUiVariable>();
        foreach (var scope in body.GetProperty("scopes").EnumerateArray())
        {
            if (scope.TryGetProperty("expensive", out var expensive) && expensive.GetBoolean())
                continue;

            int reference = scope.GetProperty("variablesReference").GetInt32();
            if (reference > 0)
                result.AddRange(await VariablesAsync(reference));
        }

        return result.ToArray();
    }

    public async Task<WinUiVariable[]> VariablesAsync(int reference)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reference);
        var body = await Peer.SendAsync("variables", new { variablesReference = reference, start = 0, count = 80 });
        return body.GetProperty("variables").EnumerateArray().Take(80).Select(item =>
            new WinUiVariable(item.GetProperty("name").GetString() ?? "", item.GetProperty("value").GetString() ?? "",
                item.GetProperty("variablesReference").GetInt32())).ToArray();
    }

    private async Task ObserveAsync(DebugProtocol peer)
    {
        var reason = "Program ended.";
        try
        {
            await foreach (var update in peer.Events.ReadAllAsync())
            {
                if (protocol != peer)
                    return;

                switch (update.GetProperty("event").GetString())
                {
                    case "stopped":
                        var stop = await InspectAsync(peer, update.GetProperty("body"));
                        if (protocol == peer)
                            Paused?.Invoke(stop);
                        break;

                    case "continued":
                        Resumed?.Invoke();
                        break;

                    case "output":
                        Output?.Invoke(update.GetProperty("body").GetProperty("output").GetString() ?? "");
                        break;

                    case "exited":
                    case "terminated":
                        return;
                }
            }
        }
        catch (Exception error)
        {
            reason = $"Debugger disconnected. {error.Message}";
        }
        finally
        {
            if (protocol == peer)
            {
                await DisconnectAsync();
                Ended?.Invoke(reason);
            }
        }
    }

    public ValueTask DisconnectAsync()
    {
        lock (shutdownGate)
        {
            if (Interlocked.Exchange(ref protocol, null) is { } peer)
                shutdown = DisconnectPeerAsync(peer, attached);

            return new ValueTask(shutdown);
        }
    }

    private static async Task DisconnectPeerAsync(DebugProtocol peer, bool attached)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await peer.SendAsync("disconnect", new { terminateDebuggee = !attached }, timeout.Token);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or InvalidOperationException)
        {
            // The process may have exited before its disconnect acknowledgement.
        }
        finally
        {
            await peer.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        await DisconnectAsync();
        owned?.Dispose();
        owned = null;
    }
}
