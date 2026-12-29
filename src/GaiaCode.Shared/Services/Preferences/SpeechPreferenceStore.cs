using GaiaCode.Models;
using System.Text.Json;

namespace GaiaCode.Services;

/// <summary>Device preferences contain only option identifiers. Account, endpoint and tokens never enter the file.</summary>
public sealed class SpeechPreferenceStore(string folder)
{
    private string? PathFor(string endpoint, string? account)
    {
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(endpoint))
            return null;

        string scope = EditorScope.Hash("code-speech-v1", endpoint.TrimEnd('/'), account);
        return Path.Combine(folder, scope + ".json");
    }

    public SpeechPreferences Load(string endpoint, string? account)
    {
        if (PathFor(endpoint, account) is not { } path)
            return new();

        try
        {
            return JsonSerializer.Deserialize<SpeechPreferences>(File.ReadAllBytes(path)) ?? new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public bool Save(string endpoint, string? account, SpeechPreferences preferences)
    {
        if (PathFor(endpoint, account) is not { } path)
            return false;

        try
        {
            Directory.CreateDirectory(folder);
            string temporary = path + ".new";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(preferences));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
