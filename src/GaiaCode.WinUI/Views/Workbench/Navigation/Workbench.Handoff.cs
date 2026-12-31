using Gaia.Sdk.Code;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private string? pendingLink;

    internal async Task ReceiveSessionAsync(string id)
    {
        if (closed || closing || !CodeSessionLinks.ValidId(id)) return;
#if !GAIA_SMOKE
        ShowFromTray();
#endif
        if (busy || polling)
        {
            Warn("Finish the current action, then open the session link again.");
            return;
        }

        if (connection is not { } peer)
        {
            pendingLink = id;
            PairHeader.Text = "Connect to open the shared session";
            Warn("Pair with the server that shared this session. The link contains no server address or sign-in details.");
            return;
        }

        await GuardedAsync(async () =>
        {
            var list = await peer.Sessions.ListAsync();
            if (!closed && connection == peer) await OpenListedSessionAsync(id, list);
        });
    }

    private async Task OpenListedSessionAsync(string id, CodeSession[] listed)
    {
        if (access is not { CanReview: true } || !listed.Any(session => session.Id == id))
        {
            Warn("This session isn’t available to the paired account. Check the server and session with the sender.");
            return;
        }

        if (detail?.Id != id && await MayLeaveAsync()) await OpenAsync(id);
    }
}
