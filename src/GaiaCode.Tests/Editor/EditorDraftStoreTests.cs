using System.Security.Cryptography;
using System.Text;
using Gaia.Sdk.Code;
using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Editor;

public sealed class EditorDraftStoreTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("GaiaEditorDraftTests-");
    private static readonly CodeFile Original = new("src/secret.cs", "base text", "rev1");
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static EditorScope Scope => EditorScope.Create("https://server.test/api/v1", new string('a', 64))!;
    private static EditorFile FileKey => Scope.File("task", "repository", Original.Path)!;
    private readonly TestProtection protector = new();
    private EditorDraftStore Store => new(root.FullName, protector);

    private sealed class TestProtection : IEditorDraftProtector
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);

        public Task<byte[]> ProtectAsync(byte[] data)
        {
            var result = new byte[data.Length + 28];
            RandomNumberGenerator.Fill(result.AsSpan(0, 12));
            using var cipher = new AesGcm(key, 16);
            cipher.Encrypt(result.AsSpan(0, 12), data, result.AsSpan(28), result.AsSpan(12, 16));
            return Task.FromResult(result);
        }

        public Task<byte[]> UnprotectAsync(byte[] data)
        {
            var result = new byte[data.Length - 28];
            using var cipher = new AesGcm(key, 16);
            cipher.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), result);
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task NewInstanceRecoversOnlyExactScopeAndDoesNotExposeNamesOrContents()
    {
        var saved = FileKey.Capture(Original, "unsaved text", "merge123", Now);
        await Store.StoreAsync(FileKey, saved);
        var path = Assert.Single(root.EnumerateFiles("*", SearchOption.AllDirectories));
        Assert.DoesNotContain("secret.cs", path.FullName);
        Assert.DoesNotContain("unsaved text", Encoding.UTF8.GetString(await File.ReadAllBytesAsync(path.FullName)));
        Assert.Equal(saved, await Store.ReadAsync(FileKey, Now));
        Assert.True(saved.Matches(Original));
        Assert.False(saved.Matches(Original with { Revision = "rev2" }));
        Assert.False(saved.Matches(Original with { Content = "changed" }));

        var server = EditorScope.Create("https://server2.test/api/v1", new string('a', 64))!;
        var account = EditorScope.Create("https://server.test/api/v1", new string('b', 64))!;
        foreach (var other in new[]
        {
            server.File("task", "repository", Original.Path),
            account.File("task", "repository", Original.Path),
            Scope.File("other", "repository", Original.Path),
            Scope.File("task", "other", Original.Path),
            Scope.File("task", "repository", "other.cs")
        })
        {
            Assert.Null(await Store.ReadAsync(other!, Now));
        }
    }

    [Fact]
    public async Task RejectsMovedCiphertextAndWrongWindowsUser()
    {
        await Store.StoreAsync(FileKey, FileKey.Capture(Original, "private", null, Now));
        var other = Scope.File("task", "repository", "other.cs")!;
        var path = Assert.Single(root.EnumerateFiles("*", SearchOption.AllDirectories));
        path.CopyTo(Path.Combine(path.DirectoryName!, other.Key + ".draft"));
        await Assert.ThrowsAsync<InvalidDataException>(() => Store.ReadAsync(other, Now));
        var another = new EditorDraftStore(root.FullName, new TestProtection());
        await Assert.ThrowsAnyAsync<CryptographicException>(() => another.ReadAsync(FileKey, Now));
    }

    [Fact]
    public async Task CancelledWriteKeepsOldRecordAndExpiredDraftCannotReturn()
    {
        var record = FileKey.Capture(Original, "original", null, Now);
        await Store.StoreAsync(FileKey, record);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.StoreAsync(FileKey,
            record with { Text = "partial" }, new CancellationToken(true)));
        Assert.Equal(record, await Store.ReadAsync(FileKey, Now));
        Assert.Null(await Store.ReadAsync(FileKey, Now.AddDays(7)));
        Assert.Empty(root.EnumerateFiles("*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DiscardAndRevocationDoNotRemoveOtherAccounts()
    {
        var other = EditorScope.Create("https://server.test/api/v1", new string('b', 64))!
            .File("task", "repository", Original.Path)!;
        var record = FileKey.Capture(Original, "draft", null, Now);
        await Store.StoreAsync(FileKey, record);
        await Store.RemoveAsync(FileKey);
        Assert.Null(await Store.ReadAsync(FileKey, Now));

        await Store.StoreAsync(FileKey, record);
        await Store.StoreAsync(other, other.Capture(Original, "other", null, Now));
        var path = Assert.Single(root.EnumerateFiles(FileKey.Key + ".draft", SearchOption.AllDirectories));
        var temp = path.FullName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var unrelated = path.FullName + ".old";
        path.CopyTo(temp);
        path.CopyTo(unrelated);
        await Store.ForgetAsync(Scope);
        Assert.False(File.Exists(temp));
        Assert.True(File.Exists(unrelated));
        Assert.Null(await Store.ReadAsync(FileKey, Now));
        Assert.Equal("other", (await Store.ReadAsync(other, Now))!.Text);
    }

    [Fact]
    public async Task ManyDraftsSurviveRestartAndIndependentRemoval()
    {
        var writer = Store;
        var keys = Enumerable.Range(0, 48)
            .Select(i => Scope.File("task", "repository", $"src/{i}/Program.cs")!)
            .ToArray();

        Assert.False(await writer.HasDraftsAsync(Scope));
        foreach (var file in keys)
            await writer.StoreAsync(file, file.Capture(Original, $"changes for {file.Key}", null, Now));

        var reopened = Store;
        var otherAccount = EditorScope.Create("https://server.test/api/v1", new string('b', 64))!;
        Assert.False(await reopened.HasDraftsAsync(otherAccount));
        Assert.True(await reopened.HasDraftsAsync(Scope, keys[0]));
        foreach (var file in keys.Skip(1).Reverse())
        {
            var draft = await reopened.ReadAsync(file, Now.AddHours(1));
            Assert.Equal($"changes for {file.Key}", draft?.Text);
            await reopened.RemoveAsync(file);
        }

        Assert.False(await reopened.HasDraftsAsync(Scope, keys[0]));
        Assert.True(await reopened.HasDraftsAsync(Scope));
        await reopened.ForgetAsync(Scope);
        Assert.False(await reopened.HasDraftsAsync(Scope));
    }

    [Fact]
    public void UnknownAccountOrRepositoryCannotEnableStorage()
    {
        Assert.Null(EditorScope.Create("https://server.test/api/v1", null));
        Assert.Null(EditorScope.Create("https://server.test/api/v1", "invalid"));
        Assert.Null(EditorScope.Create("http://server.test/api/v1", new string('a', 64)));
        Assert.Null(Scope.File("task", null, Original.Path));
    }

    public void Dispose() => root.Delete(recursive: true);
}
