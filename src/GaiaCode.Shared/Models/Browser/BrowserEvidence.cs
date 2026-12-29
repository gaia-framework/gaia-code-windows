using System.Text.Json;

namespace GaiaCode.Models;

public sealed record BrowserEvidence(string Title, string Viewport, int Width, int Content, int MissingAlt, byte[]? Jpeg)
{
    public static BrowserEvidence? Parse(string output)
    {
        if (output.Length > 1_000_000 || !output.AsSpan().TrimStart().StartsWith("{")) return null;
        try
        {
            using var document = JsonDocument.Parse(output);
            var report = document.RootElement;
            string? Field(string key) => report.TryGetProperty(key, out var value) &&
                value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            int Number(string key) => report.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out int n) ? n : -1;
            var viewport = Field("viewport");
            var title = Field("title");
            var width = Number("width");
            var content = Number("content");
            var missing = Number("missingAlt");
            if (viewport is not ("desktop" or "phone" or "tablet") || title == null || width <= 0 || content < 0 ||
                missing < 0 || Field("url") is not string url || !url.StartsWith("file:///work/", StringComparison.Ordinal) ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.AbsolutePath.StartsWith("/work/", StringComparison.Ordinal))
                return null;
            return new BrowserEvidence(title, viewport, width, content, missing, DecodeJpeg(Field("jpeg")));
        }
        catch (JsonException) { return null; }
    }

    private static byte[]? DecodeJpeg(string? encoded)
    {
        if (encoded == null || !encoded.StartsWith("/9j/", StringComparison.Ordinal)) return null;
        var buffer = new byte[encoded.Length];
        if (!Convert.TryFromBase64String(encoded, buffer, out var length) || length <= 4 ||
            buffer[length - 2] != 0xff || buffer[length - 1] != 0xd9) return null;
        return buffer[..length];
    }
}
