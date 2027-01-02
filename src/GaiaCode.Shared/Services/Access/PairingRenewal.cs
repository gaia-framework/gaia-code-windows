namespace GaiaCode.Services;

/// <summary>Only refresh active pairings. Polls never count as user input.</summary>
public sealed class PairingRenewal
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private DateTimeOffset? threshold;
    private DateTimeOffset lastInput;
    private int retries;

    public bool RecentInput(DateTimeOffset now) => now - lastInput <= Window;

    public void RecordInput(DateTimeOffset now) => lastInput = now;

    public void Schedule(DateTimeOffset now, DateTimeOffset expiry, bool renewable)
    {
        retries = 0;
        var halfLife = (expiry - now) / 2;
        var leadTime = halfLife < Window ? halfLife : Window;
        threshold = renewable && leadTime > TimeSpan.Zero ? expiry - leadTime : null;
    }

    public void Interrupted(DateTimeOffset now, DateTimeOffset expiry)
    {
        // A reconnect can race a lost renewal response. Never retry a workspace operation here.
        var delay = TimeSpan.FromSeconds(Math.Min(60, 5 << Math.Min(retries++, 4)));
        threshold = now + delay < expiry ? now + delay : null;
    }

    public bool TryBegin(DateTimeOffset now, DateTimeOffset expiry, bool foreground, bool running)
    {
        if (!foreground || threshold == null || now < threshold || now >= expiry ||
            !running && now - lastInput > Window) return false;

        // Hold this slot until the request completes or schedules a bounded retry.
        threshold = null;
        return true;
    }
}
