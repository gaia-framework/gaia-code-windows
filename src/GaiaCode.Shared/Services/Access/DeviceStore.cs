using System.Security.Cryptography;
using System.Text.Json;

namespace GaiaCode.Services;

public sealed record DeviceBookmark(string? TaskId, string? Target, string Prompt, string? File);

public sealed record DeviceRegistration(Uri Endpoint, Guid Handle, bool Hardware, string Id, string Scope,
    string RemovalSignature, string? VerificationCode, DateTimeOffset PendingUntil, DeviceBookmark? Bookmark = null)
{
    public bool Matches(Uri endpoint, string? draftScope) =>
        Endpoint.AbsoluteUri.TrimEnd('/') == endpoint.AbsoluteUri.TrimEnd('/') && Scope == draftScope;

    public override string ToString() => "GAIA Code PC registration";
}

public sealed record DeviceRemoval(Uri Endpoint, string Id, string Signature)
{
    public override string ToString() => "Pending device removal";
}

/// <summary>Atomic per-user metadata. No access tokens, private keys or Assistant credentials.</summary>
public sealed class DeviceStore(string root, IEditorDraftProtector protection)
{
    private readonly SemaphoreSlim writes = new(1, 1);
    private string Current => Path.Combine(root, "device.v1");
    private string Removal(string id) => Path.Combine(root, EditorScope.Hash("remove", id) + ".remove");

    public async Task<DeviceRegistration?> LoadAsync()
    {
        if (!File.Exists(Current)) return null;
        var device = await ReadAsync<DeviceRegistration>(Current);
        if (device.Endpoint == null || EditorScope.Create(device.Endpoint.AbsoluteUri, device.Scope) == null ||
            device.Id is not { Length: 64 } || !device.Id.All(char.IsAsciiHexDigit) || device.Handle == Guid.Empty ||
            string.IsNullOrWhiteSpace(device.RemovalSignature)) throw new InvalidDataException();

        // A crash after preparing removal must never re-enable the old registration.
        return File.Exists(Removal(device.Id)) ? null : device;
    }

    public async Task SaveAsync(DeviceRegistration registration)
    {
        await writes.WaitAsync();
        try
        {
            await WriteAsync(Current, registration);
        }
        finally
        {
            writes.Release();
        }
    }

    public async Task<bool> UpdateAsync(DeviceRegistration registration)
    {
        await writes.WaitAsync();
        try
        {
            var current = await LoadAsync();
            if (current == null || current.Id != registration.Id || current.Handle != registration.Handle ||
                current.Endpoint != registration.Endpoint) return false;
            await WriteAsync(Current, registration);
            return true;
        }
        finally
        {
            writes.Release();
        }
    }

    public async Task RemoveAsync(DeviceRegistration registration, bool notifyServer)
    {
        await writes.WaitAsync();
        try
        {
            if (notifyServer)
                await WriteAsync(Removal(registration.Id), new DeviceRemoval(registration.Endpoint,
                    registration.Id, registration.RemovalSignature));
            if (File.Exists(Current) && (await ReadAsync<DeviceRegistration>(Current)).Id == registration.Id)
                File.Delete(Current);
        }
        finally
        {
            writes.Release();
        }
    }

    public async Task DeliverAsync(Func<DeviceRemoval, Task> deliver)
    {
        if (!Directory.Exists(root)) return;
        foreach (string path in Directory.EnumerateFiles(root, "*.remove"))
        {
            var request = await ReadAsync<DeviceRemoval>(path);
            await deliver(request);
            File.Delete(path);
        }
    }

    private async Task<T> ReadAsync<T>(string path)
    {
        var data = await protection.UnprotectAsync(await File.ReadAllBytesAsync(path));
        try
        {
            return JsonSerializer.Deserialize<T>(data) ?? throw new InvalidDataException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data);
        }
    }

    private async Task WriteAsync<T>(string path, T record)
    {
        Directory.CreateDirectory(root);
        var source = JsonSerializer.SerializeToUtf8Bytes(record);
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllBytesAsync(temp, await protection.ProtectAsync(source));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(source);
            File.Delete(temp);
        }
    }
}
