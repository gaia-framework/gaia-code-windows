using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;
using GaiaCode.Services;
using System.Text.Json;

namespace GaiaCode.ViewModels;

public sealed record SpeechPreferences(int Theme = 0, CodeSpeechSelection? Read = null, CodeSpeechSelection? Call = null,
    string? CodingModel = null);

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

public sealed record SpeechProvider(string Id)
{
    public string Label => Id.ToLowerInvariant() switch
    {
        "openai" => "OpenAI",
        "azure" => "Azure",
        "xai" => "xAI",
        "google" => "Google",
        "vertex" => "Vertex AI",
        "meta" => "Meta",
        "elevenlabs" => "ElevenLabs",
        _ => Id
    };
}

public sealed partial class SpeechPicker : ObservableObject
{
    private readonly CodeSpeechModel[] catalog;

    public SpeechProvider[] Providers { get; }

    public bool Available => Providers.Length != 0;

    [ObservableProperty]
    public partial SpeechProvider? Provider { get; set; }

    [ObservableProperty]
    public partial CodeSpeechModel[] Models { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Voices))]
    public partial CodeSpeechModel? Model { get; set; }

    [ObservableProperty]
    public partial CodeVoice? Voice { get; set; }

    public CodeVoice[] Voices => Model?.Voices ?? [];

    public SpeechPicker(CodeSpeechModel[] models, CodeSpeechSelection? saved)
    {
        catalog = models;
        Providers = models.Select(row => row.Provider).Distinct().Select(id => new SpeechProvider(id)).ToArray();
        if (saved == null)
        {
            Provider = Providers.FirstOrDefault();
            return;
        }

        // Do not send a transcript to a substitute provider after a catalog change.
        Provider = Providers.FirstOrDefault(item => item.Id == saved.Provider);
        Model = Models.FirstOrDefault(row => row.Model == saved.Model);
        Voice = Voices.FirstOrDefault(item => item.Id == saved.Voice);
    }

    partial void OnProviderChanged(SpeechProvider? value)
    {
        Models = catalog.Where(item => item.Provider == value?.Id).ToArray();
        Model = Models.FirstOrDefault();
    }

    partial void OnModelChanged(CodeSpeechModel? value)
    {
        Voice = value?.Voices.FirstOrDefault(item => item.Id == value.DefaultVoice) ?? value?.Voices.FirstOrDefault();
    }

    public CodeSpeechSelection? Choice => Model != null && Models.Contains(Model) && Voice != null && Voices.Contains(Voice)
        ? new(Model.Provider, Model.Model, Voice.Id) : null;
}

public sealed class SpeechSettings(CodeSpeechCatalog catalog, SpeechPreferences saved)
{
    public SpeechPicker Read { get; } = new(catalog.Tts, saved.Read);

    public SpeechPicker Call { get; } = new(catalog.Calls, saved.Call);

    public int Theme { get; set; } = saved.Theme is 1 or 2 ? saved.Theme : 0;

    public string? CodingModel { get; set; } = saved.CodingModel;

    public SpeechPreferences Selected => new(Theme, Read.Choice ?? saved.Read, Call.Choice ?? saved.Call, CodingModel);
}
