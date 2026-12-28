using GaiaCode.Models;
using Gaia.Sdk.Code;

namespace GaiaCode.Services;

public interface IBrowserLink
{
    Task<CodeBrowserCatalog> DiscoverAsync(CancellationToken token);

    Task<CodeBrowserSession> OpenAsync(CodeBrowserTarget target, string? address,
        BrowserViewport size, CancellationToken token);

    Task<CodeBrowserSession> SendAsync(CodeBrowserSession current, CodeBrowserCommand command,
        CancellationToken token);

    Task StopAsync(CodeBrowserSession current, CancellationToken token);
}

public sealed class BrowserLink(CodeConnection peer, string taskId) : IBrowserLink
{
    public Task<CodeBrowserCatalog> DiscoverAsync(CancellationToken token) =>
        peer.ListBrowserTargetsAsync(taskId, token);

    public Task<CodeBrowserSession> OpenAsync(CodeBrowserTarget target, string? address,
        BrowserViewport size, CancellationToken token) =>
        peer.OpenBrowserAsync(taskId, target, address, size.Width, size.Height, token);

    public Task<CodeBrowserSession> SendAsync(CodeBrowserSession current, CodeBrowserCommand command,
        CancellationToken token) => peer.ControlBrowserAsync(taskId, current, command, token);

    public Task StopAsync(CodeBrowserSession current, CancellationToken token) =>
        peer.CloseBrowserAsync(taskId, current, token);
}
