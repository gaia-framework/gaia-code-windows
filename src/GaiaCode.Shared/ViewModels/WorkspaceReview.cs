using Gaia.Sdk.Code;

namespace GaiaCode.ViewModels;

public sealed record SavedRevision(string Value, string Caption)
{
    public static SavedRevision[] For(CodeSession session) => session.SavedRevisions.Select(value =>
    {
        string label = value == session.Review?.Revision ? "Review" : value == session.Review?.Base ? "Base" :
            value == session.CommitSha ? "Commit" : $"Checkpoint {Array.IndexOf(session.Checkpoints ?? [], value) + 1}";
        return new SavedRevision(value, $"{label} · {value[..Math.Min(10, value.Length)]}");
    }).ToArray();
}

public static class MergeResolution
{
    // Match the server's labeled markers. A plain "=======" line can be valid Markdown.
    public static bool HasMarkers(string text)
    {
        foreach (var line in text.AsSpan().EnumerateLines())
            if (line is "<<<<<<< Current" or ">>>>>>> Incoming" or "||||||| Base") return true;
        return false;
    }
}
