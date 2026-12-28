using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Access;

public class RecoveryTests
{
    [Fact]
    public void ReadRetriesBackOffAndResetOnSuccess()
    {
        var retry = new ReadRetry();
        Assert.False(retry.Pending);
        foreach (int delay in new[] { 3000, 6000, 12000, 24000, 30000, 30000 })
        {
            retry.Fail(100);
            Assert.False(retry.Due(99 + delay));
            Assert.True(retry.Due(100 + delay));
        }
        retry.Reset();
        Assert.False(retry.Due(100_000));
        retry.Fail(0);
        Assert.True(retry.Due(3000));
    }
}
