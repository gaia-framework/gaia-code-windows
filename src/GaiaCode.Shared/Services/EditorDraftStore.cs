using System.Security.Cryptography;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace GaiaCode.Services;

public interface IEditorDraftProtector
{
    Task<byte[]> ProtectAsync(byte[] data);
    Task<byte[]> UnprotectAsync(byte[] data);
}

public sealed record EditorScope
{
    private EditorScope(string id) => Id = id;

    internal string Id { get; }

    public static EditorScope? Create(string endpoint, string? account)
    {
        if (account is not { Length: 64 } || !account.All(char.IsAsciiHexDigit) ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.Query != "" || uri.Fragment != "" || !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback))
            return null;

        return new EditorScope(Hash("code-editor-v1", uri.AbsoluteUri.TrimEnd('/'), account));
    }

    internal static string Hash(params string[] values) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(values)));

    public EditorFile? File(string session, string? target, string path) =>
        string.IsNullOrWhiteSpace(session) || string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(path)
            ? null : new EditorFile(this, Hash(Id, session, target, path));

    public EditorFile? Questions(string session, string? target) =>
        string.IsNullOrWhiteSpace(session) || string.IsNullOrWhiteSpace(target)
            ? null : new EditorFile(this, Hash("code-questions-v1", Id, session, target));
}

public sealed record EditorFile
{
    internal EditorFile(EditorScope scope, string key) => (Scope, Key) = (scope, key);

    public EditorScope Scope { get; }
    public string Key { get; }

    public EditorDraft Capture(CodeFile file, string text, string? mergeRevision, DateTimeOffset now) =>
        new(Key, file.Revision, EditorScope.Hash(file.Content), text, mergeRevision, now);
}

public sealed record EditorDraft(string Key, string Revision, string BaseHash, string Text,
    string? MergeRevision, DateTimeOffset SavedAt)
{
    public bool Matches(CodeFile original) =>
        original.Revision == Revision && EditorScope.Hash(original.Content) == BaseHash;
}

/// <summary>Only encrypted records reach disk. Server authorization is checked by the workbench before reads.</summary>
public sealed class EditorDraftStore(string root, IEditorDraftProtector protector)
{
    private const int MaxBytes = 24 * 1024 * 1024;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private readonly SemaphoreSlim gate = new(1, 1);

    private string Folder(EditorScope scope) => Path.Combine(root, scope.Id);
    private string Filename(EditorFile file) => Path.Combine(Folder(file.Scope), file.Key + ".draft");

    private static void VerifyDirectory(string folder)
    {
        if (Directory.Exists(folder) && File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Draft storage cannot use linked directories.");
    }

    private void Check(EditorScope scope)
    {
        VerifyDirectory(root);
        VerifyDirectory(Folder(scope));
    }

    public async Task StoreAsync(EditorFile file, EditorDraft draft, CancellationToken cancellation = default)
    {
        if (draft.Key != file.Key || draft.Text.Length > 3_500_000)
            throw new InvalidDataException("Invalid or oversized draft.");

        await gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            var plain = JsonSerializer.SerializeToUtf8Bytes(draft);
            byte[] bytes;
            try
            {
                bytes = await protector.ProtectAsync(plain).ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }

            cancellation.ThrowIfCancellationRequested();
            if (bytes.Length is 0 or > MaxBytes)
                throw new InvalidDataException("Invalid encrypted draft.");

            Check(file.Scope);
            Directory.CreateDirectory(Folder(file.Scope));
            var final = Filename(file);
            var temp = final + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    8192, FileOptions.Asynchronous | FileOptions.WriteThrough))
                    await stream.WriteAsync(bytes, cancellation).ConfigureAwait(false);

                cancellation.ThrowIfCancellationRequested();
                File.Move(temp, final, overwrite: true);
            }
            finally
            {
                File.Delete(temp);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<EditorDraft?> ReadAsync(EditorFile file, DateTimeOffset now)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Check(file.Scope);
            var info = new FileInfo(Filename(file));
            if (!info.Exists)
                return null;

            if (info.Length is 0 or > MaxBytes || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Invalid draft file.");

            var bytes = await File.ReadAllBytesAsync(info.FullName).ConfigureAwait(false);
            var plain = await protector.UnprotectAsync(bytes).ConfigureAwait(false);
            try
            {
                var draft = JsonSerializer.Deserialize<EditorDraft>(plain);
                if (draft == null || draft.Key != file.Key || draft.Text == null ||
                    string.IsNullOrEmpty(draft.Revision) || string.IsNullOrEmpty(draft.BaseHash))
                    throw new InvalidDataException("Invalid draft record.");

                if (draft.SavedAt <= now && now - draft.SavedAt < Retention)
                    return draft;

                info.Delete();
                return null;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task RemoveAsync(EditorFile file)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Check(file.Scope);
            if (Directory.Exists(Folder(file.Scope)))
                File.Delete(Filename(file));
        }
        finally
        {
            gate.Release();
        }
    }

    // A protected draft can outlive an open tab, a task switch or the entire process.
    // Check the account folder before explicit sign-out without opening other files.
    public async Task<bool> HasDraftsAsync(EditorScope scope, EditorFile? excluding = null)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Check(scope);
            var folder = Folder(scope);
            if (!Directory.Exists(folder)) return false;

            foreach (var path in Directory.EnumerateFiles(folder, "*.draft"))
            {
                var key = Path.GetFileNameWithoutExtension(path);
                if (key.Length == 64 && key.All(char.IsAsciiHexDigit) && key != excluding?.Key)
                    return true;
            }
            return false;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task ForgetAsync(EditorScope scope)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Check(scope);
            if (!Directory.Exists(Folder(scope)))
                return;

            foreach (var path in Directory.EnumerateFiles(Folder(scope), "*.draft*"))
            {
                var name = Path.GetFileName(path);
                if (name.Length < 70 || !name[..64].All(char.IsAsciiHexDigit))
                    continue;

                if (name[64..] == ".draft" ||
                    name.Length == 107 && name[64..71] == ".draft." && name[71..103].All(char.IsAsciiHexDigit)
                    && name[103..] == ".tmp")
                    File.Delete(path);
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
