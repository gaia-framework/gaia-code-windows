using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;

namespace GaiaCode.Services;

public static class SnapshotReader
{
    private const int MaxBytes = 2 * 1024 * 1024;

    public static async Task<CodeSession> ReadAsync(Stream stream)
    {
        if (stream.Length > MaxBytes)
            throw new InvalidDataException();

        var bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes);
        var session = JsonSerializer.Deserialize<CodeSession>(bytes, GaiaJson.Options);
        if (session is not { Version: > 0 } || string.IsNullOrWhiteSpace(session.Repository)
            || string.IsNullOrWhiteSpace(session.Title) || session.Review?.Checks?.Length > 200)
            throw new InvalidDataException();

        return session;
    }
}
