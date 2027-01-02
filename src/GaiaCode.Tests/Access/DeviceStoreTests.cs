using GaiaCode.Services;
using Xunit;
using System.Security.Cryptography;
using System.Text;

namespace GaiaCode.Tests.Access;

public sealed class DeviceStoreTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("gaia-code-devices-");
    private readonly TestProtection protection = new();

    private sealed class TestProtection : IEditorDraftProtector
    {
        public bool Locked { get; set; }
        public Task<byte[]> ProtectAsync(byte[] data) => Task.FromResult(data.Reverse().ToArray());
        public Task<byte[]> UnprotectAsync(byte[] data) => Locked
            ? throw new CryptographicException("Locked")
            : Task.FromResult(data.Reverse().ToArray());
    }

    private static DeviceRegistration Registration => new(new Uri("https://qa.invalid/api/v1"), Guid.NewGuid(),
        false, new string('a', 64), new string('b', 64), "revocation-only", null, DateTimeOffset.UtcNow,
        new DeviceBookmark("synthetic", "calendar", "Do not submit this draft", "note.md"));

    [Fact]
    public async Task RestartPreservesScopedBookmarkAndCannotConflateServerOrAccount()
    {
        var current = Registration;
        await new DeviceStore(root.FullName, protection).SaveAsync(current);

        var bytes = await File.ReadAllBytesAsync(Assert.Single(root.GetFiles()).FullName);
        Assert.DoesNotContain(current.RemovalSignature, Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        Assert.DoesNotContain(current.Bookmark!.Prompt, Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        var reopened = new DeviceStore(root.FullName, protection);
        protection.Locked = true;
        await Assert.ThrowsAsync<CryptographicException>(() => reopened.LoadAsync());
        protection.Locked = false;
        var restored = Assert.IsType<DeviceRegistration>(await reopened.LoadAsync());
        Assert.Equal(current, restored);
        Assert.True(restored.Matches(new Uri("https://qa.invalid/api/v1/"), current.Scope));
        Assert.False(restored.Matches(new Uri("https://qa.invalid/other/api/v1"), current.Scope));
        Assert.False(restored.Matches(current.Endpoint, new string('c', 64)));
    }

    [Fact]
    public async Task OfflineForgetKeepsOnlyTheRevocationAndNeverDeletesANewRegistration()
    {
        var store = new DeviceStore(root.FullName, protection);
        var old = Registration;
        await store.SaveAsync(old);
        await store.RemoveAsync(old, true);
        Assert.Null(await store.LoadAsync());
        await Assert.ThrowsAsync<HttpRequestException>(() => store.DeliverAsync(_ => throw new HttpRequestException()));
        var replacement = Registration with { Id = new string('c', 64) };
        await store.SaveAsync(replacement);
        Assert.False(await store.UpdateAsync(old));
        await store.RemoveAsync(old, true);
        int deliveries = 0;
        await store.DeliverAsync(request =>
        {
            Assert.Equal(new DeviceRemoval(old.Endpoint, old.Id, old.RemovalSignature), request);
            deliveries++;
            return Task.CompletedTask;
        });
        await store.DeliverAsync(_ => throw new InvalidOperationException());
        Assert.Equal(1, deliveries);
        Assert.Equal(replacement, await store.LoadAsync());
    }

    [Theory]
    [InlineData(59)]
    [InlineData(61)]
    [InlineData(480)]
    [InlineData(720)]
    [InlineData(1440)]
    [InlineData(2880)]
    public void PollsCannotRenewInactiveDevice(int minutes)
    {
        var now = DateTimeOffset.UnixEpoch;
        var lease = new PairingRenewal();
        lease.RecordInput(now);
        Assert.False(lease.RecentInput(now.AddMinutes(minutes)));
        lease.RecordInput(now.AddMinutes(minutes));
        Assert.True(lease.RecentInput(now.AddMinutes(minutes)));
    }

    public void Dispose() => root.Delete(recursive: true);
}
