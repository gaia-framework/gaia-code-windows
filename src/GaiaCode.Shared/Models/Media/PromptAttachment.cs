using Gaia.Sdk.Code;

namespace GaiaCode.Models;

/// <summary>Owns a local source until its turn is accepted. Uploads start only on Send or Queue.</summary>
public sealed record PromptAttachment(CodeAttachment File, Func<CancellationToken, Task<Stream>> OpenRead)
{
    public const string SupportedFormats =
        "Choose a JPEG, PNG or WebP image, MP3, WAV, M4A, Ogg or WebM audio file, or MP4 video.";
}
