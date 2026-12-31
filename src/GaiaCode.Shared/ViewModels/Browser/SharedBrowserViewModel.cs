using GaiaCode.Models;
using GaiaCode.Services;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Net;

namespace GaiaCode.ViewModels;

/// <summary>One visible view of a server-owned browser. Dismissing it never stops the remote session.</summary>
public sealed class SharedBrowserViewModel(IBrowserLink link) : IDisposable
{
    private readonly SemaphoreSlim transport = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? reading;
    private bool disposed;

    public event Action? Changed;

    public CodeBrowserTarget[] Targets { get; private set; } = [];

    public CodeBrowserSession? Session { get; private set; }

    public bool Busy { get; private set; }

    public bool Paused { get; private set; }

    public bool NeedsRefresh { get; private set; }

    public string Notice { get; private set; } = "";

    public bool WorkspaceReady { get; private set; }

    public static Uri? ChromeListing(string? id) =>
        id is { Length: 32 } && id.All(letter => letter is >= 'a' and <= 'p')
            ? new UriBuilder(Uri.UriSchemeHttps, "chromewebstore.google.com") { Path = $"/detail/{id}" }.Uri
            : null;

    public void UpdateTask(CodeSession task)
    {
        var ready = task is { State: "review", Review: not null };
        if (disposed || WorkspaceReady == ready) return;

        WorkspaceReady = ready;
        if (Session == null) Changed?.Invoke();
    }

    public bool CanOpen(CodeBrowserTarget? target, string? address) =>
        !disposed && !Busy && !NeedsRefresh && Session == null && target != null && Targets.Contains(target) &&
        (target.Kind != "workspace" || WorkspaceReady) && target.AllowsAddress(address);

    public bool CanSend(string operation) => !disposed && !Busy && !NeedsRefresh &&
        (!Paused || operation is "close" or "takeover") && Session?.Allows(operation) is true &&
        (Session.Kind != "chrome" || operation is not ("closeTab" or "newTab"));

    public CodeBrowserTarget? CurrentTarget => Targets.FirstOrDefault(item => item.Id == Session?.TargetId);

    public Task<bool> RefreshAsync()
    {
        if (disposed || Busy) return Task.FromResult(false);

        Paused = false;
        return ExecuteAsync(async token =>
        {
            var catalog = await link.DiscoverAsync(token);
            if (token.IsCancellationRequested) return;
            Targets = catalog.Targets;
            Session = catalog.Session;
        });
    }

    public Task<bool> OpenAsync(CodeBrowserTarget target, string? address, BrowserViewport size)
    {
        if (!CanOpen(target, address)) return Task.FromResult(false);

        return ExecuteAsync(async token =>
        {
            var next = await link.OpenAsync(target, address, size, token);
            if (!token.IsCancellationRequested) Session = next;
        });
    }

    public Task<bool> SendAsync(CodeBrowserCommand command)
    {
        if (!CanSend(command.Op) || Session is not { } source ||
            command.Op is "navigate" or "newTab" && CurrentTarget is { Kind: "workspace" or "private" } target &&
            !target.AllowsAddress(command.Address))
            return Task.FromResult(false);

        return ExecuteAsync(async token =>
        {
            if (command.Op == "close")
            {
                await CloseAsync(source, token);
                return;
            }

            var next = await link.SendAsync(source, command, token);
            if (!token.IsCancellationRequested)
                Session = Paused ? next with { Jpeg = null } : next;
        }, source, command.Op);
    }

    private async Task CloseAsync(CodeBrowserSession source, CancellationToken token)
    {
        await link.StopAsync(source, token);
        if (token.IsCancellationRequested) return;
        Session = null;
        Paused = false;
        if (source.Kind == "chrome")
        {
            // Stop consumes the desktop's offer. The same desktop ID may
            // reappear only after a new share is explicitly discovered.
            Targets = Targets.Where(item => item.Id != source.TargetId).ToArray();
            Notice = "Sharing ended. To reconnect, share tabs in Chrome and refresh destinations.";
        }
    }

    public void Pause()
    {
        if (disposed || Busy || Session == null) return;

        Paused = true;
        reading?.Cancel();
        Session = Session with { Jpeg = null };
        Changed?.Invoke();
    }

    public async Task PollAsync()
    {
        if (disposed || Busy || Paused || NeedsRefresh || Session is not { } source ||
            !await transport.WaitAsync(0, lifetime.Token))
            return;

        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        reading = operation;
        try
        {
            var next = await link.SendAsync(source, new("read"), operation.Token);
            if (!operation.IsCancellationRequested)
                Session = next;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!operation.IsCancellationRequested)
                await RecoverAsync(error, operation.Token);
        }
        finally
        {
            reading = null;
            transport.Release();
            if (!disposed && !operation.IsCancellationRequested) Changed?.Invoke();
        }
    }

    private async Task<bool> ExecuteAsync(Func<CancellationToken, Task> action, CodeBrowserSession? source = null,
        string? operation = null)
    {
        if (disposed || Busy) return false;

        Busy = true;
        Notice = "";
        var token = lifetime.Token;
        var acquired = false;
        try
        {
            Changed?.Invoke();
            await transport.WaitAsync(token);
            acquired = true;

            // Input belongs to a page. Taking back control and stopping apply across page changes.
            if (disposed || source != null && NeedsRefresh) return false;
            if (source != null && !MatchesSession(source, operation))
            {
                Notice = "The browser changed. Check the current page before trying again.";
                return false;
            }

            await action(token);
            NeedsRefresh = false;
            return !disposed;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!disposed) await RecoverAsync(error, token);
            return false;
        }
        finally
        {
            Busy = false;
            if (acquired) transport.Release();
            if (!disposed) Changed?.Invoke();
        }
    }

    private bool MatchesSession(CodeBrowserSession source, string? operation) =>
        Session is { } current && source.Id == current.Id && source.Version == current.Version &&
        source.Controller == current.Controller &&
        (operation is "close" or "takeover" || SamePage(source, current, operation));

    private static bool SamePage(CodeBrowserSession previous, CodeBrowserSession next, string? operation)
    {
        if (previous.Address != next.Address ||
            previous.Tabs.FirstOrDefault(tab => tab.Active)?.Id != next.Tabs.FirstOrDefault(tab => tab.Active)?.Id)
            return false;

        return operation switch
        {
            "click" or "scroll" => previous.Width == next.Width && previous.Height == next.Height,
            "release" when previous.Kind == "chrome" =>
                previous.Tabs.Select(tab => tab.Id).SequenceEqual(next.Tabs.Select(tab => tab.Id)),
            _ => true
        };
    }

    private async Task RecoverAsync(Exception error, CancellationToken token)
    {
        var status = Status(error);
        var opening = Session == null;
        if (status is HttpStatusCode.Conflict or HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            try
            {
                await RediscoverAsync(status.Value, opening, token);
                return;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                if (token.IsCancellationRequested) return;
                status = Status(failure);
            }
        }

        NeedsRefresh = true;
        Notice = status switch
        {
            HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized =>
                "Access denied. Check your permissions and reconnect.",
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                "The browser declined that action. Refresh and check the address or input.",
            HttpStatusCode.TooManyRequests => "Browser busy. Wait a moment, then refresh.",
            HttpStatusCode.ServiceUnavailable when opening =>
                "Couldn’t start the browser. Check the saved file or site, then refresh.",
            _ => "Browser connection interrupted. Refresh to check the current state."
        };

        if (status is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            Targets = [];
            Session = null;
        }
        else if (Session != null)
            Session = Session with { Jpeg = null };
    }

    private async Task RediscoverAsync(HttpStatusCode status, bool opening, CancellationToken token)
    {
        // Resolve stale ownership and removed sessions without replaying a click or keystroke.
        var catalog = await link.DiscoverAsync(token);
        if (token.IsCancellationRequested) return;
        Targets = catalog.Targets;
        Session = catalog.Session;
        if (Session != null && Paused) Session = Session with { Jpeg = null };
        if (Session == null) Paused = false;
        NeedsRefresh = false;
        Notice = Session switch
        {
            not null => "Browser changed. Check who has control before trying again.",
            null when opening && status == HttpStatusCode.Conflict =>
                "Couldn’t open a browser. Wait for the current turn to finish or close another connection.",
            _ => "Browser closed. Check the last action before reopening."
        };
    }

    private static HttpStatusCode? Status(Exception exception) => exception switch
    {
        GaiaApiException api => api.StatusCode,
        HttpRequestException request => request.StatusCode,
        _ => null
    };

    public void Dispose()
    {
        if (disposed) return;

        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        Changed = null;
        Session = null;
        Targets = [];
    }
}
