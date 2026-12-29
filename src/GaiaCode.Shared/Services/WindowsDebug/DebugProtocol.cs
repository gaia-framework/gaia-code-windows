using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace GaiaCode.Services.WindowsDebug;

/// <summary>Private stdio transport. Only adapter events and responses are accepted.</summary>
internal sealed class DebugProtocol : IAsyncDisposable
{
    private readonly Process adapter;
    private readonly DirectoryInfo tools;
    private readonly Stream output;
    private readonly Stream input;
    private readonly SemaphoreSlim write = new(1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> pending = new();
    private readonly Channel<JsonElement> events = Channel.CreateBounded<JsonElement>(128);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task read;
    private readonly Task drain;
    private int sequence;

    public ChannelReader<JsonElement> Events => events.Reader;

    public DebugProtocol(string archive)
    {
        tools = NetCoreAdapter.Extract(archive);
        try
        {
            adapter = Process.Start(NetCoreAdapter.StartInfo(tools)) ?? throw new IOException("Debugger unavailable.");
            output = adapter.StandardOutput.BaseStream;
            input = adapter.StandardInput.BaseStream;
            drain = DrainErrorsAsync(adapter.StandardError.BaseStream, lifetime.Token);
            read = ReadAsync();
        }
        catch
        {
            NetCoreAdapter.Clean(tools);
            throw;
        }
    }

    public async Task<JsonElement> SendAsync(string command, object arguments, CancellationToken token = default)
    {
        var seq = Interlocked.Increment(ref sequence);
        var message = JsonSerializer.SerializeToUtf8Bytes(new { seq, type = "request", command, arguments });
        var header = Encoding.ASCII.GetBytes($"Content-Length: {message.Length}\r\n\r\n");
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        pending[seq] = completion;
        try
        {
            await write.WaitAsync(timeout.Token).ConfigureAwait(false);
            try
            {
                await input.WriteAsync(header, timeout.Token).ConfigureAwait(false);
                await input.WriteAsync(message, timeout.Token).ConfigureAwait(false);
                await input.FlushAsync(timeout.Token).ConfigureAwait(false);
            }
            finally
            {
                write.Release();
            }

            return await completion.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            pending.TryRemove(seq, out _);
        }
    }

    private static async Task DrainErrorsAsync(Stream errors, CancellationToken token)
    {
        try
        {
            await errors.CopyToAsync(Stream.Null, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The transport closed while waiting for the next diagnostic.
        }
        catch (IOException) when (token.IsCancellationRequested)
        {
            // The adapter may close its end of the pipe during shutdown.
        }
    }

    private async Task ReadAsync()
    {
        Exception? failure = null;
        try
        {
            var header = new byte[512];
            while (!lifetime.IsCancellationRequested)
            {
                var message = await ReadPacketAsync(header).ConfigureAwait(false);
                await DispatchAsync(message).ConfigureAwait(false);
            }
        }
        catch (Exception error)
        {
            failure = error;
        }
        finally
        {
            events.Writer.TryComplete(failure);
            foreach (var item in pending.Values)
                item.TrySetException(failure ?? new EndOfStreamException());

            await lifetime.CancelAsync().ConfigureAwait(false);
        }
    }

    private async Task<JsonElement> ReadPacketAsync(byte[] header)
    {
        int length = 0;
        do
        {
            if (length >= header.Length)
                throw new InvalidDataException("Oversized debugger header.");

            await output.ReadExactlyAsync(header.AsMemory(length++, 1), lifetime.Token).ConfigureAwait(false);
        } while (!header.AsSpan(0, length).EndsWith("\r\n\r\n"u8));

        var body = new byte[PacketSize(Encoding.ASCII.GetString(header, 0, length))];
        await output.ReadExactlyAsync(body, lifetime.Token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private async Task DispatchAsync(JsonElement message)
    {
        switch (message.GetProperty("type").GetString())
        {
            case "event":
                var name = message.GetProperty("event").GetString();
                if (name == "output")
                    events.Writer.TryWrite(message);
                else if (name is "stopped" or "terminated" or "exited" or "continued")
                    await events.Writer.WriteAsync(message, lifetime.Token).ConfigureAwait(false);
                break;

            case "response":
                CompleteRequest(message);
                break;

            default:
                throw new InvalidDataException("Reverse debugger requests are unsupported.");
        }
    }

    private void CompleteRequest(JsonElement message)
    {
        if (pending.TryRemove(message.GetProperty("request_seq").GetInt32(), out var completion))
        {
            if (message.GetProperty("success").GetBoolean())
                completion.TrySetResult(message.TryGetProperty("body", out var value) ? value : default);
            else
                completion.TrySetException(new InvalidOperationException(
                    message.TryGetProperty("message", out var reason) ? reason.ToString() : "Debugger request failed."));
        }
    }

    internal static int PacketSize(string header)
    {
        const string prefix = "Content-Length:";
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(header.AsSpan(prefix.Length).Trim(), out int value) || value is < 1 or > 8_388_608)
            throw new InvalidDataException("Invalid debugger message length.");

        return value;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            await input.DisposeAsync().ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await adapter.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!adapter.HasExited)
                    adapter.Kill();

                // The graceful exit deadline has already expired. Bound the forced exit separately.
                using var forcedExit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await adapter.WaitForExitAsync(forcedExit.Token).ConfigureAwait(false);
            }

            await Task.WhenAll(read, drain).ConfigureAwait(false);
        }
        finally
        {
            adapter.Dispose();
            lifetime.Dispose();
            write.Dispose();
            await NetCoreAdapter.CleanAfterExitAsync(tools).ConfigureAwait(false);
        }
    }
}
