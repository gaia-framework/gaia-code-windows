using Gaia.Sdk.Code;

namespace GaiaCode.Models;

public sealed record SpeechPreferences(int Theme = 0, CodeSpeechSelection? Read = null, CodeSpeechSelection? Call = null,
    string? CodingModel = null);
