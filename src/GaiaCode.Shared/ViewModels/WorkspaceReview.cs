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
    // Excerpts are for display only. The editable choice must always be the entire file.
    public static string? Conflicts(string text)
    {
        var excerpts = new System.Text.StringBuilder();
        var lineNumber = 0;
        bool inside = false;
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            lineNumber++;
            if (line is "<<<<<<< Current")
            {
                if (inside) return null;
                if (excerpts.Length > 0) excerpts.AppendLine().AppendLine();
                excerpts.AppendLine($"Line {lineNumber}");
                inside = true;
            }

            if (!inside) continue;
            excerpts.Append(line);
            if (line is ">>>>>>> Incoming") inside = false;
            else excerpts.AppendLine();
        }
        return inside || excerpts.Length == 0 ? null : excerpts.ToString();
    }

    // Match the server's labeled markers. A plain "=======" line can be valid Markdown.
    public static bool HasMarkers(string text)
    {
        foreach (var line in text.AsSpan().EnumerateLines())
            if (line is "<<<<<<< Current" or ">>>>>>> Incoming" or "||||||| Base") return true;
        return false;
    }
}
