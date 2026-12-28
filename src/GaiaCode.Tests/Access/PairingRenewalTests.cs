using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Access;

public sealed class PairingRenewalTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 25, 12, 30, 0, TimeSpan.Zero);

    [Fact]
    public void PairingOnlyRenewsOnceNearExpiryWhenActiveAndAdvertised()
    {
        var pairing = new PairingRenewal();
        var expiry = Start.AddHours(1);
        pairing.Schedule(Start, expiry, true);
        Assert.False(pairing.TryBegin(Start.AddMinutes(54), expiry, true, true));
        Assert.False(pairing.TryBegin(Start.AddMinutes(55), expiry, false, true));
        Assert.False(pairing.TryBegin(Start.AddMinutes(55), expiry, true, false));
        pairing.RecordInput(Start.AddMinutes(55));
        Assert.True(pairing.TryBegin(Start.AddMinutes(56), expiry, true, false));
        Assert.False(pairing.TryBegin(Start.AddMinutes(57), expiry, true, true));
        pairing.Schedule(Start, expiry, false);
        Assert.False(pairing.TryBegin(Start.AddMinutes(59), expiry, true, true));
        pairing.Schedule(Start, Start.AddMinutes(4), true);
        Assert.False(pairing.TryBegin(Start.AddSeconds(95), Start.AddMinutes(4), true, true));
        Assert.True(pairing.TryBegin(Start.AddMinutes(2), Start.AddMinutes(4), true, true));
        pairing.Schedule(Start, expiry, true);
        Assert.False(pairing.TryBegin(expiry, expiry, true, true));
    }

    [Fact]
    public void InterruptedRenewalBacksOffAndNeverRefreshesExpiredAccess()
    {
        var now = DateTimeOffset.UtcNow;
        var expiry = now.AddMinutes(1);
        var pairing = new PairingRenewal();
        pairing.Schedule(now, expiry, true);
        Assert.True(pairing.TryBegin(now.AddSeconds(30), expiry, true, true));
        pairing.Interrupted(now.AddSeconds(30), expiry);
        Assert.False(pairing.TryBegin(now.AddSeconds(33), expiry, true, true));
        Assert.True(pairing.TryBegin(now.AddSeconds(35), expiry, true, true));
        pairing.Interrupted(now.AddSeconds(35), expiry);
        Assert.False(pairing.TryBegin(now.AddSeconds(42), expiry, true, true));
        Assert.False(pairing.TryBegin(now.AddSeconds(46), expiry, false, true));
        Assert.True(pairing.TryBegin(now.AddSeconds(46), expiry, true, true));
        pairing.Interrupted(now.AddSeconds(46), expiry);
        Assert.False(pairing.TryBegin(expiry, expiry, true, true));
    }
}
